using System;
using System.Threading;
using System.Threading.Tasks;
using CheckBook.Domain.Common;
using CheckBook.Domain.Security;
using CheckBook.Infrastructure.Authentication;
using CheckBook.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using Npgsql;

namespace CheckBook.Infrastructure.Security.Services
{
    /// <summary>
    /// Idempotent first-time SuperAdmin bootstrap for genuinely empty cloud databases.
    /// Runs only when BOOTSTRAP_ADMIN_ENABLED=true, never overwrites existing users,
    /// requires a strong secret password (>= 24 chars) via BOOTSTRAP_ADMIN_PASSWORD,
    /// and serializes concurrent startups using a PostgreSQL advisory lock.
    /// </summary>
    public static class AdminBootstrapService
    {
        public const long BootstrapAdvisoryLockKey = 8472910456123988L;
        public const int MinimumBootstrapPasswordLength = 24;
        public const string DefaultBootstrapUsername = "superadmin";
        public const string DefaultBootstrapFullName = "System SuperAdmin";

        public static async Task<bool> BootstrapSuperAdminIfEnabledAsync(
            DbContextOptions<ApplicationDbContext> dbOptions,
            IConfiguration configuration,
            ILogger logger,
            CancellationToken cancellationToken = default)
        {
            ArgumentNullException.ThrowIfNull(dbOptions);
            ArgumentNullException.ThrowIfNull(configuration);
            ArgumentNullException.ThrowIfNull(logger);

            if (!IsBootstrapEnabled(configuration))
            {
                return false;
            }

            var execContext = new ExecutionContextImpl();
            execContext.Initialize(
                tenantId: null,
                actorId: 0,
                type: ActorType.System,
                username: "SystemBootstrap",
                role: Roles.SuperAdmin,
                isAuthenticated: true);

            await using var db = new ApplicationDbContext(dbOptions, execContext);

            if (db.Database.IsRelational())
            {
                string? connStr = null;
                if (!string.IsNullOrWhiteSpace(configuration["DATABASE_URL_UNPOOLED"]) ||
                    !string.IsNullOrWhiteSpace(configuration["DATABASE_URL"]) ||
                    !string.IsNullOrWhiteSpace(configuration.GetConnectionString("DirectConnection")) ||
                    !string.IsNullOrWhiteSpace(configuration.GetConnectionString("DefaultConnection")))
                {
                    connStr = DatabaseConnectionResolver.ResolveDirectConnectionString(configuration);
                }

                connStr ??= db.Database.GetConnectionString();
                if (string.IsNullOrWhiteSpace(connStr))
                {
                    throw new InvalidOperationException("Cannot run SuperAdmin bootstrap without a relational connection string.");
                }

                await using var lockConn = new NpgsqlConnection(connStr);
                await lockConn.OpenAsync(cancellationToken);
                await AcquireAdvisoryLockAsync(lockConn, cancellationToken);
                try
                {
                    return await CreateSuperAdminIfNoUsersExistAsync(db, configuration, logger, cancellationToken);
                }
                finally
                {
                    await ReleaseAdvisoryLockSafeAsync(lockConn, logger);
                }
            }

            return await CreateSuperAdminIfNoUsersExistAsync(db, configuration, logger, cancellationToken);
        }

        private static async Task<bool> CreateSuperAdminIfNoUsersExistAsync(
            ApplicationDbContext db,
            IConfiguration configuration,
            ILogger logger,
            CancellationToken cancellationToken)
        {
            // Ignore global query filters so inactive or tenant-scoped users are also counted.
            var hasAnyUsers = await db.Users
                .IgnoreQueryFilters()
                .AnyAsync(cancellationToken);

            if (hasAnyUsers)
            {
                logger.LogInformation("SuperAdmin bootstrap skipped: database already contains users.");
                return false;
            }

            var password = configuration["BOOTSTRAP_ADMIN_PASSWORD"];
            if (string.IsNullOrWhiteSpace(password))
            {
                throw new InvalidOperationException(
                    "BOOTSTRAP_ADMIN_ENABLED is true and the database has no users, but BOOTSTRAP_ADMIN_PASSWORD is not configured.");
            }

            if (password.Length < MinimumBootstrapPasswordLength)
            {
                throw new InvalidOperationException(
                    $"BOOTSTRAP_ADMIN_PASSWORD must be at least {MinimumBootstrapPasswordLength} characters long.");
            }

            var username = configuration["BOOTSTRAP_ADMIN_USERNAME"];
            username = string.IsNullOrWhiteSpace(username) ? DefaultBootstrapUsername : username.Trim();

            var fullName = configuration["BOOTSTRAP_ADMIN_FULLNAME"];
            fullName = string.IsNullOrWhiteSpace(fullName) ? DefaultBootstrapFullName : fullName.Trim();

            var superAdmin = new User
            {
                CompanyId = null,
                FullName = fullName,
                UserName = username,
                PasswordHash = BCrypt.Net.BCrypt.HashPassword(password),
                Role = Roles.SuperAdmin,
                IsActive = true,
                CreatedAt = DateTime.UtcNow
            };

            db.Users.Add(superAdmin);
            await db.SaveChangesAsync(cancellationToken);

            logger.LogInformation(
                "Bootstrapped initial SuperAdmin account '{Username}'. Change this password immediately after first login.",
                superAdmin.UserName);
            return true;
        }

        public static bool IsBootstrapEnabled(IConfiguration configuration)
        {
            var raw = configuration["BOOTSTRAP_ADMIN_ENABLED"];
            if (string.IsNullOrWhiteSpace(raw))
            {
                return false;
            }

            var normalized = raw.Trim();
            if (string.Equals(normalized, "true", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(normalized, "1", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(normalized, "yes", StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }

            if (string.Equals(normalized, "false", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(normalized, "0", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(normalized, "no", StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }

            throw new InvalidOperationException(
                $"Invalid BOOTSTRAP_ADMIN_ENABLED value '{normalized}'. Expected true or false.");
        }

        private static async Task AcquireAdvisoryLockAsync(NpgsqlConnection connection, CancellationToken cancellationToken)
        {
            await using var cmd = connection.CreateCommand();
            cmd.CommandText = "SELECT pg_advisory_lock(@lockKey);";
            cmd.Parameters.AddWithValue("lockKey", BootstrapAdvisoryLockKey);
            await cmd.ExecuteNonQueryAsync(cancellationToken);
        }

        private static async Task ReleaseAdvisoryLockSafeAsync(NpgsqlConnection connection, ILogger logger)
        {
            try
            {
                await using var cmd = connection.CreateCommand();
                cmd.CommandText = "SELECT pg_advisory_unlock(@lockKey);";
                cmd.Parameters.AddWithValue("lockKey", BootstrapAdvisoryLockKey);
                await cmd.ExecuteNonQueryAsync();
            }
            catch (Exception ex)
            {
                logger.LogWarning(ex, "Failed to release PostgreSQL bootstrap advisory lock explicitly; connection closure will release it.");
            }
        }
    }
}
