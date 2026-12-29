using CheckBook.API.Configuration;
using CheckBook.Application.Common.Interfaces;
using CheckBook.Domain.Common;
using CheckBook.Infrastructure.Authentication;
using CheckBook.Infrastructure.Persistence;
using CheckBook.Infrastructure.Security.Services;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.AspNetCore.ResponseCompression;
using Microsoft.EntityFrameworkCore;
using Microsoft.IdentityModel.Tokens;
using System.IO.Compression;
using System.Security.Claims;
using System.Text;
using System.Text.Json.Serialization;
using System.Threading.RateLimiting;

namespace CheckBook.API.Extensions
{
    public static class ApiServiceExtensions
    {
        public static IServiceCollection AddCheckBookApiServices(
            this IServiceCollection services,
            IConfiguration configuration,
            IHostEnvironment environment)
        {
            services.Configure<ForwardedHeadersOptions>(options =>
                RenderServerConfiguration.ConfigureForwardedHeaders(options, configuration));

            services.AddHttpContextAccessor();
            services.AddScoped<ICurrentUserService, CurrentUserService>();

            DataProtectionConfiguration.Configure(services, configuration, environment);

            var rateLimitingEnabled = configuration.GetValue<bool?>("RateLimiting:Enabled") ?? true;
            var globalPermitLimit = configuration.GetValue<int?>("RateLimiting:GlobalPermitLimit") ?? 200;
            var authSensitivePermitLimit = configuration.GetValue<int?>("RateLimiting:AuthSensitivePermitLimit") ?? 30;

            services.AddRateLimiter(options =>
            {
                options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
                options.GlobalLimiter = PartitionedRateLimiter.Create<HttpContext, string>(httpContext =>
                {
                    if (!rateLimitingEnabled)
                    {
                        return RateLimitPartition.GetNoLimiter("disabled");
                    }

                    var path = httpContext.Request.Path.Value ?? string.Empty;
                    if (path.StartsWith("/health", StringComparison.OrdinalIgnoreCase))
                    {
                        return RateLimitPartition.GetNoLimiter("health");
                    }

                    var userId = httpContext.User?.FindFirst(ClaimTypes.NameIdentifier)?.Value;
                    var remoteIp = httpContext.Connection.RemoteIpAddress?.ToString() ?? "unknown";
                    var partitionKey = !string.IsNullOrWhiteSpace(userId) ? $"user:{userId}" : $"ip:{remoteIp}";

                    return RateLimitPartition.GetFixedWindowLimiter(partitionKey, _ => new FixedWindowRateLimiterOptions
                    {
                        PermitLimit = globalPermitLimit,
                        Window = TimeSpan.FromMinutes(1),
                        QueueLimit = 0,
                        AutoReplenishment = true
                    });
                });

                options.AddPolicy("login", httpContext =>
                {
                    if (!rateLimitingEnabled)
                    {
                        return RateLimitPartition.GetNoLimiter("disabled");
                    }

                    var remoteIp = httpContext.Connection.RemoteIpAddress?.ToString() ?? "unknown";
                    return RateLimitPartition.GetFixedWindowLimiter(remoteIp, _ => new FixedWindowRateLimiterOptions
                    {
                        PermitLimit = 10,
                        Window = TimeSpan.FromMinutes(1),
                        QueueLimit = 0,
                        AutoReplenishment = true
                    });
                });

                options.AddPolicy("auth-sensitive", httpContext =>
                {
                    if (!rateLimitingEnabled)
                    {
                        return RateLimitPartition.GetNoLimiter("disabled");
                    }

                    var userId = httpContext.User?.FindFirst(ClaimTypes.NameIdentifier)?.Value;
                    var remoteIp = httpContext.Connection.RemoteIpAddress?.ToString() ?? "unknown";
                    var partitionKey = !string.IsNullOrWhiteSpace(userId) ? $"auth-user:{userId}" : $"auth-ip:{remoteIp}";

                    return RateLimitPartition.GetFixedWindowLimiter(partitionKey, _ => new FixedWindowRateLimiterOptions
                    {
                        PermitLimit = authSensitivePermitLimit,
                        Window = TimeSpan.FromMinutes(1),
                        QueueLimit = 0,
                        AutoReplenishment = true
                    });
                });
            });

            services.AddResponseCompression(options =>
            {
                options.EnableForHttps = true;
                options.Providers.Add<BrotliCompressionProvider>();
                options.Providers.Add<GzipCompressionProvider>();
                options.MimeTypes = ResponseCompressionDefaults.MimeTypes
                    .Where(m => !string.Equals(m, "application/json", StringComparison.OrdinalIgnoreCase) &&
                                !string.Equals(m, "text/json", StringComparison.OrdinalIgnoreCase))
                    .Concat(
                    [
                        "application/javascript",
                        "text/javascript",
                        "application/wasm",
                        "text/css",
                        "text/html",
                        "image/svg+xml",
                        "image/x-icon",
                        "text/plain",
                        "application/xml",
                        "text/xml"
                    ])
                    .Distinct(StringComparer.OrdinalIgnoreCase);
            });
            services.Configure<BrotliCompressionProviderOptions>(options =>
                options.Level = CompressionLevel.Fastest);
            services.Configure<GzipCompressionProviderOptions>(options =>
                options.Level = CompressionLevel.Fastest);

            services.AddHealthChecks()
                .AddCheck<DatabaseReadinessHealthCheck>("database", tags: ["ready"]);

            var allowedOrigins = configuration.GetSection("Cors:AllowedOrigins").Get<string[]>() ?? Array.Empty<string>();
            var allowDevLocalhost = allowedOrigins.Length == 0 && environment.IsDevelopment();
            services.AddCors(options =>
            {
                options.AddPolicy("AllowFrontend", policy =>
                {
                    if (allowDevLocalhost)
                    {
                        policy.SetIsOriginAllowed(origin =>
                            Uri.TryCreate(origin, UriKind.Absolute, out var uri) &&
                            uri.Scheme == Uri.UriSchemeHttp &&
                            (uri.Host.Equals("localhost", StringComparison.OrdinalIgnoreCase) ||
                             uri.Host.Equals("127.0.0.1", StringComparison.OrdinalIgnoreCase)))
                              .AllowAnyHeader()
                              .AllowAnyMethod()
                              .WithExposedHeaders("X-Total-Count", "X-Page", "X-Page-Size", "X-Has-More");
                    }
                    else if (allowedOrigins.Length > 0)
                    {
                        policy.WithOrigins(allowedOrigins)
                              .AllowAnyHeader()
                              .AllowAnyMethod()
                              .WithExposedHeaders("X-Total-Count", "X-Page", "X-Page-Size", "X-Has-More");
                    }
                });
            });

            services.AddControllers(options =>
                options.Filters.Add<ValidateQueryDatesFilter>())
                .AddJsonOptions(options =>
                {
                    options.JsonSerializerOptions.ReferenceHandler =
                        ReferenceHandler.IgnoreCycles;
                });

            services.AddEndpointsApiExplorer();
            services.AddSwaggerGen(c =>
            {
                c.SwaggerDoc("v1", new Microsoft.OpenApi.OpenApiInfo { Title = "Check Book API", Version = "v1" });
            });

            return services;
        }

        public static IServiceCollection AddCheckBookAuth(
            this IServiceCollection services,
            IConfiguration configuration,
            IHostEnvironment environment)
        {
            var jwtKey = JwtKeyValidator.ValidateAndGetKey(configuration["Jwt:Key"]);
            var key = Encoding.UTF8.GetBytes(jwtKey);

            services.AddAuthentication(options =>
            {
                options.DefaultAuthenticateScheme = JwtBearerDefaults.AuthenticationScheme;
                options.DefaultChallengeScheme = JwtBearerDefaults.AuthenticationScheme;
            })
            .AddJwtBearer(options =>
            {
                options.RequireHttpsMetadata = !environment.IsDevelopment();
                options.SaveToken = false;
                options.TokenValidationParameters = new TokenValidationParameters
                {
                    ValidateIssuerSigningKey = true,
                    IssuerSigningKey = new SymmetricSecurityKey(key),
                    ValidateIssuer = true,
                    ValidIssuer = configuration["Jwt:Issuer"],
                    ValidateAudience = true,
                    ValidAudience = configuration["Jwt:Audience"],
                    ClockSkew = TimeSpan.FromSeconds(30)
                };
                options.Events = new JwtBearerEvents
                {
                    OnTokenValidated = async context =>
                    {
                        var principal = context.Principal;
                        var tokenType = principal?.FindFirst("typ")?.Value;
                        if (string.Equals(tokenType, "refresh", StringComparison.OrdinalIgnoreCase))
                        {
                            context.Fail("Refresh tokens cannot be used as access tokens.");
                            return;
                        }

                        var userIdRaw = principal?.FindFirst(ClaimTypes.NameIdentifier)?.Value;
                        var tvRaw = principal?.FindFirst("tv")?.Value;
                        var roleClaim = principal?.FindFirst(ClaimTypes.Role)?.Value;

                        if (!int.TryParse(userIdRaw, out var userId) ||
                            !int.TryParse(tvRaw, out var tokenVersion) ||
                            string.IsNullOrWhiteSpace(roleClaim))
                        {
                            context.Fail("Token revoked or missing required security claims.");
                            return;
                        }

                        var companyIdClaim = principal?.FindFirst("CompanyId")?.Value;
                        int? claimCompanyId = null;
                        if (!string.IsNullOrWhiteSpace(companyIdClaim))
                        {
                            if (!int.TryParse(companyIdClaim, out var parsedCid) || parsedCid < 0)
                            {
                                context.Fail("Invalid CompanyId claim.");
                                return;
                            }

                            if (parsedCid > 0)
                            {
                                claimCompanyId = parsedCid;
                            }
                        }

                        var authCache = context.HttpContext.RequestServices.GetRequiredService<IAuthValidationCache>();
                        ApplicationDbContext? db = null;
                        ApplicationDbContext GetDb() =>
                            db ??= context.HttpContext.RequestServices.GetRequiredService<ApplicationDbContext>();

                        if (!authCache.TryGetUser(userId, out var authState) || authState == null)
                        {
                            authState = await GetDb().Users
                                .AsNoTracking()
                                .IgnoreQueryFilters()
                                .Where(u => u.Id == userId)
                                .Select(u => new CachedUserAuthSnapshot(
                                    u.IsActive,
                                    u.TokenVersion,
                                    u.Role,
                                    u.CompanyId))
                                .FirstOrDefaultAsync(context.HttpContext.RequestAborted);

                            if (authState != null && authState.IsActive)
                            {
                                authCache.SetUser(userId, authState);
                            }
                        }

                        if (authState == null ||
                            !authState.IsActive ||
                            authState.TokenVersion != tokenVersion ||
                            !string.Equals(authState.Role, roleClaim, StringComparison.Ordinal))
                        {
                            context.Fail("Token revoked or user status changed.");
                            return;
                        }

                        if (claimCompanyId.HasValue)
                        {
                            if (!string.Equals(authState.Role, Roles.SuperAdmin, StringComparison.Ordinal) &&
                                authState.CompanyId != claimCompanyId.Value)
                            {
                                context.Fail("Token company context no longer matches user.");
                                return;
                            }

                            if (!authCache.TryGetCompanyActive(claimCompanyId.Value, out var claimCompanyActive))
                            {
                                claimCompanyActive = await GetDb().Companies
                                    .AsNoTracking()
                                    .IgnoreQueryFilters()
                                    .AnyAsync(c => c.Id == claimCompanyId.Value && c.IsActive, context.HttpContext.RequestAborted);

                                if (claimCompanyActive)
                                {
                                    authCache.SetCompanyActive(claimCompanyId.Value, true);
                                }
                            }

                            if (!claimCompanyActive)
                            {
                                context.Fail("Company is inactive or no longer exists.");
                                return;
                            }
                        }
                    }
                };
            });

            services.AddAuthorization(options =>
            {
                options.AddPolicy("RequireSuperAdmin", policy => policy.RequireRole(Roles.SuperAdmin));
                options.AddPolicy("RequireAdmin", policy => policy.RequireRole(Roles.SuperAdmin, Roles.Admin));
                options.AddPolicy("RequireAccountant", policy => policy.RequireRole(Roles.SuperAdmin, Roles.Admin, Roles.Accountant));
                options.AddPolicy("RequireOperator", policy => policy.RequireRole(Roles.SuperAdmin, Roles.Admin, Roles.Accountant, Roles.Operator));
                options.AddPolicy("RequireViewer", policy => policy.RequireRole(Roles.SuperAdmin, Roles.Admin, Roles.Accountant, Roles.Operator, Roles.Viewer));
            });

            return services;
        }
    }
}
