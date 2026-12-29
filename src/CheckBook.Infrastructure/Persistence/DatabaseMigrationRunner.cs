using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using CheckBook.Domain.Common;
using CheckBook.Infrastructure.Authentication;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using Npgsql;

namespace CheckBook.Infrastructure.Persistence
{
    /// <summary>
    /// Applies pending EF Core migrations under a PostgreSQL session advisory lock
    /// using an unpooled direct connection when available, failing startup if any migration fails.
    /// </summary>
    public static class DatabaseMigrationRunner
    {
        // Deterministic 64-bit advisory lock ID for CheckBook ERP schema migrations
        public const long MigrationAdvisoryLockKey = 8472910456123987L;

        public static async Task ApplyPendingMigrationsIfEnabledAsync(
            ApplicationDbContext db,
            IConfiguration configuration,
            bool isDevelopment,
            ILogger logger,
            CancellationToken cancellationToken = default)
        {
            ArgumentNullException.ThrowIfNull(db);
            ArgumentNullException.ThrowIfNull(configuration);
            ArgumentNullException.ThrowIfNull(logger);

            if (!db.Database.IsRelational())
            {
                return;
            }

            if (!DatabaseConnectionResolver.ShouldRunMigrationsOnStartup(configuration, isDevelopment))
            {
                logger.LogInformation("Startup database migrations are disabled (RUN_MIGRATIONS_ON_STARTUP=false).");
                return;
            }

            string? directConnectionString = null;
            if (!string.IsNullOrWhiteSpace(configuration["DATABASE_URL_UNPOOLED"]) ||
                !string.IsNullOrWhiteSpace(configuration["DATABASE_URL"]) ||
                !string.IsNullOrWhiteSpace(configuration.GetConnectionString("DefaultConnection")))
            {
                directConnectionString = DatabaseConnectionResolver.ResolveDirectConnectionString(configuration);
            }
            else
            {
                directConnectionString = db.Database.GetConnectionString();
            }

            if (string.IsNullOrWhiteSpace(directConnectionString))
            {
                throw new InvalidOperationException("Cannot run migrations: database connection string is missing.");
            }

            if (DatabaseConnectionResolver.IsPoolerConnection(directConnectionString))
            {
                logger.LogWarning(
                    "Migration connection appears to target a '-pooler' hostname. Configure DATABASE_URL_UNPOOLED with Neon's direct endpoint for reliable session advisory locks.");
            }

            await using var lockConnection = new NpgsqlConnection(directConnectionString);
            await lockConnection.OpenAsync(cancellationToken);

            var migrationOptions = new DbContextOptionsBuilder<ApplicationDbContext>()
                .UseNpgsql(directConnectionString)
                .Options;
            var migrationExecContext = new ExecutionContextImpl();
            migrationExecContext.Initialize(null, 0, ActorType.System, "SystemMigrator", Roles.SuperAdmin, true);
            await using var migrationDb = new ApplicationDbContext(migrationOptions, migrationExecContext);

            await AcquireAdvisoryLockAsync(lockConnection, cancellationToken);
            try
            {
                var pending = (await migrationDb.Database.GetPendingMigrationsAsync(cancellationToken)).ToList();
                if (pending.Count > 0)
                {
                    logger.LogInformation("Applying {Count} pending database migrations...", pending.Count);
                    await migrationDb.Database.MigrateAsync(cancellationToken);
                    logger.LogInformation("Database migrations applied successfully.");
                }
                else
                {
                    logger.LogInformation("Database migrations up to date.");
                }
            }
            catch (Exception ex)
            {
                logger.LogCritical(ex, "Database migration failed during startup. Refusing to start with an inconsistent schema.");
                throw;
            }
            finally
            {
                await ReleaseAdvisoryLockSafeAsync(lockConnection, logger);
            }
        }

        private static async Task AcquireAdvisoryLockAsync(NpgsqlConnection connection, CancellationToken cancellationToken)
        {
            await using var cmd = connection.CreateCommand();
            cmd.CommandText = "SELECT pg_advisory_lock(@lockKey);";
            cmd.Parameters.AddWithValue("lockKey", MigrationAdvisoryLockKey);
            await cmd.ExecuteNonQueryAsync(cancellationToken);
        }

        private static async Task ReleaseAdvisoryLockSafeAsync(NpgsqlConnection connection, ILogger logger)
        {
            try
            {
                await using var cmd = connection.CreateCommand();
                cmd.CommandText = "SELECT pg_advisory_unlock(@lockKey);";
                cmd.Parameters.AddWithValue("lockKey", MigrationAdvisoryLockKey);
                await cmd.ExecuteNonQueryAsync();
            }
            catch (Exception ex)
            {
                logger.LogWarning(ex, "Failed to release PostgreSQL migration advisory lock explicitly; connection closure will release it.");
            }
        }
    }
}
