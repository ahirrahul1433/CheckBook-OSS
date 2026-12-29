using CheckBook.Application.Security.Interfaces;
using CheckBook.Application.Security.DTOs;
using CheckBook.Domain.Common.Exceptions;
using CheckBook.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Configuration;
using Microsoft.IdentityModel.Tokens;
using System;
using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Linq;
using CheckBook.Domain.Accounting;

namespace CheckBook.Infrastructure.Authentication
{
    public class AuthService(
        ApplicationDbContext context,
        IConfiguration configuration,
        IMemoryCache? memoryCache = null,
        IAuthValidationCache? authValidationCache = null) : IAuthService
    {
        private const int MaxFailedLoginAttempts = 5;
        private const int DefaultAccessTokenExpiryDays = 30;
        private const int DefaultRefreshTokenExpiryDays = 365;
        private static readonly TimeSpan LoginLockoutDuration = TimeSpan.FromMinutes(15);
        private static readonly TimeSpan RefreshGraceCacheDuration = TimeSpan.FromSeconds(60);
        private static readonly SemaphoreSlim[] RefreshStripedLocks = Enumerable
            .Range(0, 256)
            .Select(_ => new SemaphoreSlim(1, 1))
            .ToArray();

        private static readonly string DummyBcryptHash =
            BCrypt.Net.BCrypt.HashPassword("checkbook-dummy-timing-guard", workFactor: 11);

        private readonly ApplicationDbContext _context = context;
        private readonly IConfiguration _configuration = configuration;
        private readonly IMemoryCache _memoryCache = memoryCache ?? new MemoryCache(new MemoryCacheOptions());
        private readonly IAuthValidationCache? _authValidationCache = authValidationCache;

        public async Task<LoginResponseDto> LoginAsync(LoginDto dto)
        {
            var normalizedUserName = (dto.UserName ?? string.Empty).Trim();
            if (string.IsNullOrEmpty(normalizedUserName) || string.IsNullOrEmpty(dto.Password))
                throw new InvalidOperationException("Invalid Username or Password.");

            var normalizedLower = normalizedUserName.ToLowerInvariant();
            var failKey = $"auth:login:fail:{normalizedLower}";
            var lockKey = $"auth:login:lock:{normalizedLower}";

            if (_memoryCache.TryGetValue(lockKey, out _))
            {
                throw new BusinessException(
                    "Too many failed login attempts. Account is temporarily locked for 15 minutes.",
                    "ACCOUNT_LOCKED",
                    429);
            }

            var users = await _context.Users
                .AsNoTracking()
                .IgnoreQueryFilters()
                .Where(u => u.UserName.Trim().ToLower() == normalizedLower && u.IsActive)
                .ToListAsync();

            if (!users.Any())
            {
                BCrypt.Net.BCrypt.Verify(dto.Password, DummyBcryptHash);
                RecordFailedLoginAttempt(failKey, lockKey);
                throw new InvalidOperationException("Invalid Username or Password.");
            }

            if (users.Count > 1)
                throw new InvalidOperationException("Ambiguous username detected. Contact administrator.");

            var user = users.FirstOrDefault(u => BCrypt.Net.BCrypt.Verify(dto.Password, u.PasswordHash));

            if (user == null)
            {
                RecordFailedLoginAttempt(failKey, lockKey);
                throw new InvalidOperationException("Invalid Username or Password.");
            }

            _memoryCache.Remove(failKey);
            _memoryCache.Remove(lockKey);

            int initialCompanyId = user.CompanyId ?? 0;
            if (user.Role == CheckBook.Domain.Common.Roles.SuperAdmin && user.CompanyId.HasValue && user.CompanyId.Value > 0)
            {
                bool defaultCompanyActive = await _context.Companies
                    .IgnoreQueryFilters()
                    .AsNoTracking()
                    .AnyAsync(c => c.Id == user.CompanyId.Value && c.IsActive);

                if (!defaultCompanyActive)
                {
                    initialCompanyId = 0;
                }
            }

            var tokenString = GenerateJwtToken(user, initialCompanyId);
            var refreshTokenString = GenerateRefreshToken(user, initialCompanyId);

            return new LoginResponseDto
            {
                Message = "Login Successful!",
                Token = tokenString,
                RefreshToken = refreshTokenString,
                UserId = user.Id,
                CompanyId = initialCompanyId,
                FullName = user.FullName,
                UserName = user.UserName,
                Role = user.Role
            };
        }

        public async Task LogoutAsync(int userId)
        {
            var user = await _context.Users
                .IgnoreQueryFilters()
                .FirstOrDefaultAsync(u => u.Id == userId);

            if (user == null)
                return;

            user.TokenVersion++;
            await _context.SaveChangesAsync();
            _authValidationCache?.EvictUser(user.Id);
        }

        private void RecordFailedLoginAttempt(string failKey, string lockKey)
        {
            int attempts = _memoryCache.TryGetValue<int>(failKey, out var current) ? current + 1 : 1;
            if (attempts >= MaxFailedLoginAttempts)
            {
                _memoryCache.Set(lockKey, true, new MemoryCacheEntryOptions
                {
                    AbsoluteExpirationRelativeToNow = LoginLockoutDuration
                });
                _memoryCache.Remove(failKey);
                return;
            }

            _memoryCache.Set(failKey, attempts, new MemoryCacheEntryOptions
            {
                SlidingExpiration = LoginLockoutDuration
            });
        }

        public async Task<IEnumerable<CheckBook.Application.Masters.DTOs.CompanyDto>> GetAuthorizedCompaniesAsync(int userId)
        {
            var user = await _context.Users
                .IgnoreQueryFilters()
                .Include(u => u.Company)
                .FirstOrDefaultAsync(u => u.Id == userId);

            if (user == null || !user.IsActive)
            {
                throw new UnauthorizedAccessException("User account is inactive or unauthorized.");
            }

            if (user.Role == CheckBook.Domain.Common.Roles.SuperAdmin)
            {
                return await _context.Companies
                    .IgnoreQueryFilters()
                    .Where(c => c.IsActive)
                    .OrderBy(c => c.CompanyName)
                    .Select(c => new CheckBook.Application.Masters.DTOs.CompanyDto
                    {
                        Id = c.Id,
                        CompanyName = c.CompanyName,
                        RegistrationType = c.RegistrationType
                    })
                    .ToListAsync();
            }

            if (user.Company == null || !user.Company.IsActive)
            {
                return new List<CheckBook.Application.Masters.DTOs.CompanyDto>();
            }

            return new List<CheckBook.Application.Masters.DTOs.CompanyDto>
            {
                new CheckBook.Application.Masters.DTOs.CompanyDto
                {
                    Id = user.Company.Id,
                    CompanyName = user.Company.CompanyName,
                    RegistrationType = user.Company.RegistrationType
                }
            };
        }

        public async Task<CompanyContextResponseDto> GetCompanyContextAsync(int userId, int companyId)
        {
            var user = await _context.Users
                .IgnoreQueryFilters()
                .Include(u => u.Company)
                .FirstOrDefaultAsync(u => u.Id == userId);

            if (user == null || !user.IsActive)
            {
                throw new UnauthorizedAccessException("You are not authorized to access this company.");
            }

            CheckBook.Domain.Masters.Company? targetCompany = user.Role == CheckBook.Domain.Common.Roles.SuperAdmin
                ? await _context.Companies.IgnoreQueryFilters().FirstOrDefaultAsync(c => c.Id == companyId && c.IsActive)
                : (user.CompanyId == companyId ? user.Company : null);

            if (targetCompany == null || !targetCompany.IsActive)
            {
                throw new UnauthorizedAccessException("You are not authorized to access this company.");
            }

            var financialYears = await _context.FinancialYears
                .IgnoreQueryFilters()
                .Where(fy => fy.CompanyId == companyId)
                .ToListAsync();

            var explicitCurrent = financialYears.FirstOrDefault(fy => fy.IsCurrent);
            CheckBook.Domain.Accounting.FinancialYear? defaultFy = explicitCurrent;

            if (defaultFy == null)
            {
                var today = DateTime.UtcNow.Date;
                var openCoveringToday = financialYears
                    .Where(fy => !fy.IsClosed && fy.StartDate.Date <= today && fy.EndDate.Date >= today)
                    .ToList();

                if (openCoveringToday.Count == 1)
                {
                    defaultFy = openCoveringToday.First();
                }
                else if (financialYears.Count == 1 && !financialYears.First().IsClosed)
                {
                    defaultFy = financialYears.First();
                }
                else
                {
                    throw new InvalidOperationException("Unable to safely resolve a default Financial Year. Please ensure exactly one year is marked as current, or a single open year covers today's date.");
                }
            }

            var hasJwtKey = !string.IsNullOrWhiteSpace(_configuration["Jwt:Key"]);
            var scopedToken = hasJwtKey
                ? GenerateJwtToken(user, targetCompany.Id)
                : null;
            var scopedRefreshToken = hasJwtKey
                ? GenerateRefreshToken(user, targetCompany.Id)
                : null;

            return new CompanyContextResponseDto
            {
                Company = new CheckBook.Application.Masters.DTOs.CompanyDto
                {
                    Id = targetCompany.Id,
                    CompanyName = targetCompany.CompanyName,
                    RegistrationType = targetCompany.RegistrationType
                },
                FinancialYear = new CheckBook.Application.Accounting.DTOs.FinancialYearDto
                {
                    Id = defaultFy.Id,
                    YearName = defaultFy.YearName,
                    StartDate = defaultFy.StartDate,
                    EndDate = defaultFy.EndDate,
                    IsClosed = defaultFy.IsClosed,
                    IsCurrent = defaultFy.IsCurrent
                },
                AccessMode = defaultFy.IsClosed ? "ReadOnly" : "ReadWrite",
                Token = scopedToken,
                RefreshToken = scopedRefreshToken
            };
        }

        public async Task<RefreshTokenResponseDto> RefreshTokenAsync(
            RefreshTokenRequestDto dto,
            CancellationToken cancellationToken = default)
        {
            if (dto == null || string.IsNullOrWhiteSpace(dto.RefreshToken))
            {
                throw new UnauthorizedAccessException("Refresh token is required.");
            }

            var keyString = _configuration["Jwt:Key"];
            if (string.IsNullOrWhiteSpace(keyString))
            {
                throw new InvalidOperationException("JWT configuration error: 'Jwt:Key' is required and must not be empty.");
            }

            var issuer = _configuration["Jwt:Issuer"];
            var audience = _configuration["Jwt:Audience"];
            var validationParams = new TokenValidationParameters
            {
                ValidateIssuerSigningKey = true,
                IssuerSigningKey = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(keyString)),
                ValidateIssuer = !string.IsNullOrEmpty(issuer),
                ValidIssuer = issuer,
                ValidateAudience = !string.IsNullOrEmpty(audience),
                ValidAudience = audience,
                ValidateLifetime = true,
                ClockSkew = TimeSpan.FromSeconds(30)
            };

            ClaimsPrincipal principal;
            try
            {
                var tokenHandler = new JwtSecurityTokenHandler();
                principal = tokenHandler.ValidateToken(dto.RefreshToken.Trim(), validationParams, out var validatedToken);
                if (validatedToken is not JwtSecurityToken jwt ||
                    !string.Equals(jwt.Header.Alg, SecurityAlgorithms.HmacSha256, StringComparison.OrdinalIgnoreCase))
                {
                    throw new UnauthorizedAccessException("Invalid refresh token algorithm.");
                }
            }
            catch (SecurityTokenException ex)
            {
                throw new UnauthorizedAccessException("Invalid or expired refresh token.", ex);
            }

            var tokenType = principal.FindFirst("typ")?.Value;
            if (!string.Equals(tokenType, "refresh", StringComparison.Ordinal))
            {
                throw new UnauthorizedAccessException("Invalid token type for refresh.");
            }

            var userIdRaw = principal.FindFirst(ClaimTypes.NameIdentifier)?.Value
                ?? principal.FindFirst(JwtRegisteredClaimNames.NameId)?.Value;
            var tvRaw = principal.FindFirst("tv")?.Value;
            if (!int.TryParse(userIdRaw, out var userId) || !int.TryParse(tvRaw, out var tokenVersion))
            {
                throw new UnauthorizedAccessException("Refresh token is missing required claims.");
            }

            var tokenCompanyRaw = principal.FindFirst("CompanyId")?.Value;
            int tokenCompanyId = int.TryParse(tokenCompanyRaw, out var parsedCid) && parsedCid > 0 ? parsedCid : 0;
            int requestedCompanyId = dto.CompanyId.HasValue && dto.CompanyId.Value > 0
                ? dto.CompanyId.Value
                : tokenCompanyId;

            var jti = principal.FindFirst(JwtRegisteredClaimNames.Jti)?.Value;
            var tokenKeyMaterial = !string.IsNullOrWhiteSpace(jti)
                ? jti
                : Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(dto.RefreshToken.Trim())));
            var lockIndex = (tokenKeyMaterial.GetHashCode(StringComparison.Ordinal) & 0x7FFFFFFF) % RefreshStripedLocks.Length;
            var gate = RefreshStripedLocks[lockIndex];

            await gate.WaitAsync(cancellationToken);
            try
            {
                var user = await _context.Users
                    .AsNoTracking()
                    .IgnoreQueryFilters()
                    .FirstOrDefaultAsync(u => u.Id == userId, cancellationToken);

                if (user == null || !user.IsActive || user.TokenVersion != tokenVersion)
                {
                    throw new UnauthorizedAccessException("Session has been revoked or user is inactive.");
                }

                int effectiveCompanyId = 0;
                if (requestedCompanyId > 0)
                {
                    bool companyAuthorized = user.Role == CheckBook.Domain.Common.Roles.SuperAdmin
                        ? await _context.Companies.IgnoreQueryFilters().AsNoTracking()
                            .AnyAsync(c => c.Id == requestedCompanyId && c.IsActive, cancellationToken)
                        : (user.CompanyId == requestedCompanyId &&
                           await _context.Companies.IgnoreQueryFilters().AsNoTracking()
                               .AnyAsync(c => c.Id == requestedCompanyId && c.IsActive, cancellationToken));

                    if (!companyAuthorized)
                    {
                        throw new UnauthorizedAccessException("You are not authorized to access this company.");
                    }

                    effectiveCompanyId = requestedCompanyId;
                }
                else if (user.Role != CheckBook.Domain.Common.Roles.SuperAdmin && user.CompanyId.HasValue && user.CompanyId.Value > 0)
                {
                    effectiveCompanyId = user.CompanyId.Value;
                }

                var graceCacheKey = $"auth:refresh:{user.Id}:{user.TokenVersion}:{tokenKeyMaterial}:{effectiveCompanyId}";
                if (_memoryCache.TryGetValue<RefreshTokenResponseDto>(graceCacheKey, out var cachedResponse) &&
                    cachedResponse != null)
                {
                    return cachedResponse;
                }

                var newAccessToken = GenerateJwtToken(user, effectiveCompanyId);
                var newRefreshToken = GenerateRefreshToken(user, effectiveCompanyId);

                var response = new RefreshTokenResponseDto
                {
                    Token = newAccessToken,
                    RefreshToken = newRefreshToken,
                    UserId = user.Id,
                    CompanyId = effectiveCompanyId,
                    FullName = user.FullName,
                    UserName = user.UserName,
                    Role = user.Role
                };

                _memoryCache.Set(graceCacheKey, response, new MemoryCacheEntryOptions
                {
                    AbsoluteExpirationRelativeToNow = RefreshGraceCacheDuration
                });

                return response;
            }
            finally
            {
                gate.Release();
            }
        }

        private string GenerateJwtToken(CheckBook.Domain.Security.User user, int companyId)
        {
            var expiryHours = _configuration.GetValue<int?>("Jwt:AccessTokenExpiryHours");
            var expiryDays = _configuration.GetValue<int?>("Jwt:AccessTokenExpiryDays") ?? DefaultAccessTokenExpiryDays;
            if (expiryDays <= 0)
            {
                expiryDays = DefaultAccessTokenExpiryDays;
            }

            var lifetime = expiryHours.HasValue && expiryHours.Value > 0
                ? TimeSpan.FromHours(expiryHours.Value)
                : TimeSpan.FromDays(expiryDays);

            return CreateSignedJwt(user, companyId, tokenType: "access", lifetime: lifetime);
        }

        private string GenerateRefreshToken(CheckBook.Domain.Security.User user, int companyId)
        {
            var refreshDays = _configuration.GetValue<int?>("Jwt:RefreshTokenExpiryDays") ?? DefaultRefreshTokenExpiryDays;
            if (refreshDays <= 0)
            {
                refreshDays = DefaultRefreshTokenExpiryDays;
            }

            return CreateSignedJwt(user, companyId, tokenType: "refresh", lifetime: TimeSpan.FromDays(refreshDays));
        }

        private string CreateSignedJwt(
            CheckBook.Domain.Security.User user,
            int companyId,
            string tokenType,
            TimeSpan lifetime)
        {
            var tokenHandler = new JwtSecurityTokenHandler();
            var keyString = _configuration["Jwt:Key"];
            if (string.IsNullOrWhiteSpace(keyString))
            {
                throw new InvalidOperationException("JWT configuration error: 'Jwt:Key' is required and must not be empty.");
            }

            var key = Encoding.UTF8.GetBytes(keyString);

            var claims = new System.Collections.Generic.List<Claim>
            {
                new(ClaimTypes.NameIdentifier, user.Id.ToString()),
                new(ClaimTypes.Name, user.UserName),
                new(ClaimTypes.Role, user.Role),
                new("tv", user.TokenVersion.ToString()),
                new("CompanyId", companyId > 0 ? companyId.ToString() : string.Empty),
                new("typ", tokenType)
            };

            if (string.Equals(tokenType, "refresh", StringComparison.Ordinal))
            {
                claims.Add(new Claim(JwtRegisteredClaimNames.Jti, Guid.NewGuid().ToString("N")));
            }

            var tokenDescriptor = new SecurityTokenDescriptor
            {
                Subject = new ClaimsIdentity(claims),
                Expires = DateTime.UtcNow.Add(lifetime),
                SigningCredentials = new SigningCredentials(new SymmetricSecurityKey(key), SecurityAlgorithms.HmacSha256Signature)
            };

            if (!string.IsNullOrEmpty(_configuration["Jwt:Issuer"]))
                tokenDescriptor.Issuer = _configuration["Jwt:Issuer"];
            if (!string.IsNullOrEmpty(_configuration["Jwt:Audience"]))
                tokenDescriptor.Audience = _configuration["Jwt:Audience"];

            var token = tokenHandler.CreateToken(tokenDescriptor);
            return tokenHandler.WriteToken(token);
        }
    }
}
