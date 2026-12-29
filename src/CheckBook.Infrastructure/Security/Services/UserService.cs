using CheckBook.Domain.Common;
using CheckBook.Domain.Inventory;
using CheckBook.Domain.Sales;
using CheckBook.Domain.Security;
using CheckBook.Domain.Masters;
using CheckBook.Domain.Accounting;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.EntityFrameworkCore;
using CheckBook.Infrastructure.Persistence;
using CheckBook.Application.Security.DTOs;
using CheckBook.Application.Security.Interfaces;
using CheckBook.Application.Common.Interfaces;
using CheckBook.Domain.Common.Exceptions;
using CheckBook.Infrastructure.Authentication;

namespace CheckBook.Infrastructure.Security.Services
{
    public class UserService : IUserService
    {
        private readonly ApplicationDbContext _context;
        private readonly ICurrentUserService _currentUserService;
        private readonly IAuthValidationCache? _authValidationCache;

        public UserService(
            ApplicationDbContext context,
            ICurrentUserService currentUserService,
            IAuthValidationCache? authValidationCache = null)
        {
            _context = context;
            _currentUserService = currentUserService;
            _authValidationCache = authValidationCache;
        }

        private static string CanonicalizeRole(string? role)
        {
            if (!Roles.TryNormalize(role, out var canonicalRole))
            {
                throw new ValidationException(
                    $"Invalid role '{role}'. Allowed roles: {string.Join(", ", Roles.All)}.");
            }
            return canonicalRole;
        }

        private void ValidateRoleEscalation(string requestedRole)
        {
            var currentUserRole = _currentUserService.Role;
            if (currentUserRole == Roles.Admin && (requestedRole == Roles.SuperAdmin || requestedRole == Roles.Admin))
            {
                throw new BusinessException("Admins cannot create or update other Admins or SuperAdmins.");
            }
        }

        private void EnsureCanManageTargetUser(User targetUser, string actionDescription)
        {
            if (_currentUserService.Role != Roles.SuperAdmin &&
                (targetUser.Role == Roles.SuperAdmin || targetUser.Role == Roles.Admin))
            {
                throw new UnauthorizedAccessException($"Only SuperAdmin can {actionDescription} an Admin or SuperAdmin user.");
            }
        }

        private async Task EnsureLastAdminNotLockedOut(int? companyId, int updatingUserId, string newRole)
        {
            if (newRole != Roles.Admin && newRole != Roles.SuperAdmin)
            {
                var otherAdminsCount = await _context.Users
                    .CountAsync(u => u.CompanyId == companyId && u.IsActive && u.Id != updatingUserId && (u.Role == Roles.Admin || u.Role == Roles.SuperAdmin));

                if (otherAdminsCount == 0)
                {
                    throw new BusinessException("Cannot modify or delete the last Admin of the company.");
                }
            }
        }

        public async Task<IEnumerable<UserDto>> GetUsersAsync()
        {
            var query = _context.Users.Where(u => u.IsActive);
            
            if (_currentUserService.Role != Roles.SuperAdmin)
            {
                query = query.Where(u => u.CompanyId == _currentUserService.CompanyId);
            }

            return await query
                .Select(u => new UserDto
                {
                    Id = u.Id,
                    CompanyId = u.CompanyId,
                    FullName = u.FullName,
                    UserName = u.UserName,
                    Role = u.Role,
                    IsActive = u.IsActive
                })
                .ToListAsync();
        }

        public async Task<UserDto?> GetUserAsync(int id)
        {
            var user = await _context.Users
                .FirstOrDefaultAsync(u => u.Id == id && u.IsActive);

            if (user == null)
                return null;

            if (_currentUserService.Role != Roles.SuperAdmin && user.CompanyId != _currentUserService.CompanyId)
                throw new UnauthorizedAccessException();

            return new UserDto
            {
                Id = user.Id,
                CompanyId = user.CompanyId,
                FullName = user.FullName,
                UserName = user.UserName,
                Role = user.Role,
                IsActive = user.IsActive
            };
        }

        public async Task<UserDto> CreateUserAsync(UserCreateDto dto)
        {
            var canonicalRole = CanonicalizeRole(dto.Role);
            dto.Role = canonicalRole;
            ValidateRoleEscalation(canonicalRole);

            if (string.IsNullOrWhiteSpace(dto.Password) || dto.Password.Length < 8)
            {
                throw new ValidationException("Password must be at least 8 characters long.");
            }

            var trimmedUserName = (dto.UserName ?? string.Empty).Trim();
            if (string.IsNullOrWhiteSpace(trimmedUserName))
            {
                throw new BusinessException("Username is required.");
            }

            var trimmedFullName = (dto.FullName ?? string.Empty).Trim();

            if (_currentUserService.Role != Roles.SuperAdmin)
            {
                dto.CompanyId = _currentUserService.CompanyId;
            }

            var normalizedLower = trimmedUserName.ToLowerInvariant();
            if (await _context.Users.IgnoreQueryFilters().AnyAsync(u => u.IsActive && u.UserName.Trim().ToLower() == normalizedLower))
            {
                throw new BusinessException("Username already exists. Please choose another.", "DUPLICATE_USERNAME", 409);
            }

            var companyExists = await _context.Companies.AnyAsync(c => c.Id == dto.CompanyId);
            if (!companyExists)
            {
                throw new BusinessException("Invalid CompanyId.");
            }

            var user = new User
            {
                CompanyId = dto.CompanyId,
                FullName = trimmedFullName,
                UserName = trimmedUserName,
                PasswordHash = BCrypt.Net.BCrypt.HashPassword(dto.Password),
                Role = dto.Role,
                IsActive = true,
                CreatedAt = DateTime.UtcNow
            };

            _context.Users.Add(user);
            await _context.SaveChangesAsync();

            return new UserDto
            {
                Id = user.Id,
                CompanyId = user.CompanyId,
                FullName = user.FullName,
                UserName = user.UserName,
                Role = user.Role,
                IsActive = user.IsActive
            };
        }

        public async Task<bool> UpdateUserAsync(int id, UserUpdateDto dto)
        {
            var existingUser = await _context.Users
                .IgnoreQueryFilters()
                .FirstOrDefaultAsync(u => u.Id == id && u.IsActive);

            if (existingUser == null)
                return false;

            EnsureCanManageTargetUser(existingUser, "modify");

            if (_currentUserService.Role != Roles.SuperAdmin && existingUser.CompanyId != _currentUserService.CompanyId)
                throw new UnauthorizedAccessException();

            var canonicalRole = CanonicalizeRole(dto.Role);
            dto.Role = canonicalRole;
            ValidateRoleEscalation(canonicalRole);

            if (existingUser.Role == Roles.Admin || existingUser.Role == Roles.SuperAdmin)
            {
                await EnsureLastAdminNotLockedOut(existingUser.CompanyId, existingUser.Id, canonicalRole);
            }

            bool roleChanged = !string.Equals(existingUser.Role, canonicalRole, StringComparison.Ordinal);
            existingUser.FullName = (dto.FullName ?? string.Empty).Trim();
            existingUser.Role = canonicalRole;
            if (roleChanged)
            {
                existingUser.TokenVersion++;
            }

            await _context.SaveChangesAsync();
            _authValidationCache?.EvictUser(existingUser.Id);
            return true;
        }

        public async Task<bool> DeleteUserAsync(int id)
        {
            var user = await _context.Users
                .IgnoreQueryFilters()
                .FirstOrDefaultAsync(u => u.Id == id && u.IsActive);

            if (user == null)
                return false;

            EnsureCanManageTargetUser(user, "deactivate");

            if (_currentUserService.Role != Roles.SuperAdmin && user.CompanyId != _currentUserService.CompanyId)
                throw new UnauthorizedAccessException();

            if (user.Role == Roles.Admin || user.Role == Roles.SuperAdmin)
            {
                await EnsureLastAdminNotLockedOut(user.CompanyId, user.Id, "None");
            }

            user.IsActive = false;
            user.TokenVersion++;

            await _context.SaveChangesAsync();
            _authValidationCache?.EvictUser(user.Id);
            return true;
        }

        public async Task ChangePasswordAsync(int userId, int? companyId, string currentPassword, string newPassword)
        {
            if (string.IsNullOrWhiteSpace(newPassword) || newPassword.Length < 8)
                throw new ArgumentException("New password must be at least 8 characters long.");

            var user = await _context.Users.FirstOrDefaultAsync(u => u.Id == userId && u.IsActive);
            if (user == null)
                throw new KeyNotFoundException("User not found.");

            // Platform-wide SuperAdmin users have CompanyId == null and must be able to change
            // their own password both before and after selecting a company context, without
            // relaxing tenant isolation for any other user or allowing cross-user changes.
            var isSelfPlatformSuperAdmin =
                _currentUserService.Role == Roles.SuperAdmin &&
                user.Role == Roles.SuperAdmin &&
                user.CompanyId == null;

            if (!isSelfPlatformSuperAdmin)
            {
                if (!companyId.HasValue || companyId.Value <= 0 || user.CompanyId != companyId.Value)
                    throw new KeyNotFoundException("User not found.");
            }

            if (!BCrypt.Net.BCrypt.Verify(currentPassword, user.PasswordHash))
                throw new UnauthorizedAccessException("Current password is incorrect.");

            user.PasswordHash = BCrypt.Net.BCrypt.HashPassword(newPassword);
            user.TokenVersion++;

            await _context.SaveChangesAsync();
            _authValidationCache?.EvictUser(user.Id);
        }

        public async Task AdminResetPasswordAsync(int targetUserId, int companyId, string newPassword)
        {
            if (string.IsNullOrWhiteSpace(newPassword) || newPassword.Length < 8)
                throw new ArgumentException("New password must be at least 8 characters long.");

            var user = await _context.Users
                .IgnoreQueryFilters()
                .FirstOrDefaultAsync(u => u.Id == targetUserId && u.IsActive);
            if (user == null)
                throw new KeyNotFoundException("User not found.");

            EnsureCanManageTargetUser(user, "reset the password of");

            if (_currentUserService.Role != Roles.SuperAdmin && user.CompanyId != companyId)
                throw new UnauthorizedAccessException("Cross-tenant password reset denied.");

            user.PasswordHash = BCrypt.Net.BCrypt.HashPassword(newPassword);
            user.TokenVersion++;

            await _context.SaveChangesAsync();
            _authValidationCache?.EvictUser(user.Id);
        }
    }
}
