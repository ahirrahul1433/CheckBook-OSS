using CheckBook.Application.Common.Interfaces;
using CheckBook.Domain.Common;
using CheckBook.Infrastructure.Authentication;
using CheckBook.Infrastructure.Persistence;
using CheckBook.Tests.Safety;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Npgsql;
using System;
using System.IO;

namespace CheckBook.Tests.Integration
{
    /// <summary>
    /// Base class for integration tests that run against an isolated PostgreSQL test database.
    /// 
    /// Why PostgreSQL and not SQLite:
    /// - ApplicationDbContext configures PostgreSQL-specific xmin row version on 8 entities
    /// - Composite foreign keys with nullable CompanyId behave differently on SQLite
    /// - Production uses Npgsql; only PostgreSQL tests prove real security invariants
    /// 
    /// Always targets the isolated checkbook_db_test database so live data is never polluted.
    /// </summary>
    public abstract class PostgreSQLIntegrationTestBase
    {
        private static readonly object _initLock = new();
        private static bool _initialized;
        private static long _companyIdSequence =
            (DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() % 500_000_000L) + 10_000_000L;

        protected static int GenerateUniqueCompanyId() =>
            (int)System.Threading.Interlocked.Increment(ref _companyIdSequence);

        protected readonly string _connectionString;
        static PostgreSQLIntegrationTestBase()
        {
            EnsureTestDatabaseMigrated();
        }

        internal static void EnsureTestDatabaseMigrated()
        {
            if (_initialized) return;

            lock (_initLock)
            {
                if (_initialized) return;

                var connectionString = TestDatabaseGuard.AssertIsolatedTestDatabase(ResolveConnectionString());
                EnsureDatabaseExists(connectionString);

                var options = new DbContextOptionsBuilder<ApplicationDbContext>()
                    .UseNpgsql(connectionString)
                    .Options;

                using var context = new ApplicationDbContext(options, new ExecutionContextImpl());
                DisambiguateLegacyTestDuplicatesBeforeBatch3IndexMigration(context, connectionString);
                DisambiguateLegacyDuplicateUserNamesBeforeV13Migration(context, connectionString);
                DisambiguateLegacyDuplicateOpenPosShiftsBeforeV141Migration(context);
                context.Database.Migrate();

                // Keep identity sequences aligned above any explicit-ID rows seeded by adversarial tests in checkbook_db_test
                context.Database.ExecuteSqlRaw("""
                    SELECT setval(pg_get_serial_sequence('"Accounts"', 'Id'), GREATEST((SELECT COALESCE(MAX("Id"), 1) FROM "Accounts"), 1));
                    SELECT setval(pg_get_serial_sequence('"Companies"', 'Id'), GREATEST((SELECT COALESCE(MAX("Id"), 1) FROM "Companies"), 1));
                    SELECT setval(pg_get_serial_sequence('"Parties"', 'Id'), GREATEST((SELECT COALESCE(MAX("Id"), 1) FROM "Parties"), 1));
                    SELECT setval(pg_get_serial_sequence('"Products"', 'Id'), GREATEST((SELECT COALESCE(MAX("Id"), 1) FROM "Products"), 1));
                    SELECT setval(pg_get_serial_sequence('"Invoices"', 'Id'), GREATEST((SELECT COALESCE(MAX("Id"), 1) FROM "Invoices"), 1));
                    """);

                _initialized = true;
            }
        }

        protected PostgreSQLIntegrationTestBase()
        {
            EnsureTestDatabaseMigrated();
            _connectionString = TestDatabaseGuard.AssertIsolatedTestDatabase(ResolveConnectionString());
        }

        internal static string ResolveConnectionString()
        {
            var testConn = Environment.GetEnvironmentVariable("CHECKBOOK_TEST_CONNECTION");
            if (string.IsNullOrWhiteSpace(testConn) ||
                testConn.Contains("__OVERRIDDEN_BY_ENV__", StringComparison.Ordinal))
            {
                throw new InvalidOperationException(
                    "CHECKBOOK_TEST_CONNECTION environment variable must be explicitly set to a local loopback PostgreSQL connection targeting checkbook_db_test. Refusing fallback to appsettings or UserSecrets.");
            }

            return TestDatabaseGuard.AssertIsolatedTestDatabase(testConn);
        }

        private static void DisambiguateLegacyTestDuplicatesBeforeBatch3IndexMigration(
            ApplicationDbContext context,
            string connectionString)
        {
            TestDatabaseGuard.AssertIsolatedTestDatabase(connectionString);
            if (!context.Database.GetPendingMigrations().Contains("20261205180000_Batch3AuditTickAndNumberingSeries"))
                return;

            context.Database.ExecuteSqlRaw("""
                DO $$
                BEGIN
                    IF to_regclass('public."Journals"') IS NOT NULL THEN
                        WITH ranked AS (
                            SELECT "Id",
                                   ROW_NUMBER() OVER (PARTITION BY "CompanyId", "FinancialYearId", "VoucherType", "VoucherNo" ORDER BY "Id") AS rn
                            FROM "Journals"
                            WHERE "Status" = 1 AND "IsReversal" = false AND "IsOpening" = false AND "VoucherNo" <> '' AND "VoucherNo" <> 'DRAFT'
                        )
                        UPDATE "Journals" j
                        SET "VoucherNo" = LEFT(j."VoucherNo", 35) || '-T' || j."Id"::text
                        FROM ranked r
                        WHERE j."Id" = r."Id" AND r.rn > 1;
                    END IF;

                    IF to_regclass('public."Invoices"') IS NOT NULL THEN
                        WITH ranked AS (
                            SELECT "Id",
                                   ROW_NUMBER() OVER (PARTITION BY "CompanyId", "FinancialYearId", "InvoiceType", "InvoiceNo" ORDER BY "Id") AS rn
                            FROM "Invoices"
                            WHERE "IsCancelled" = false AND "InvoiceNo" <> ''
                        )
                        UPDATE "Invoices" i
                        SET "InvoiceNo" = LEFT(i."InvoiceNo", 35) || '-T' || i."Id"::text
                        FROM ranked r
                        WHERE i."Id" = r."Id" AND r.rn > 1;
                    END IF;

                    IF to_regclass('public."Products"') IS NOT NULL THEN
                        WITH ranked AS (
                            SELECT "Id",
                                   ROW_NUMBER() OVER (PARTITION BY "CompanyId", "ProductCode" ORDER BY "Id") AS rn
                            FROM "Products"
                            WHERE "IsActive" = true AND "ProductCode" <> ''
                        )
                        UPDATE "Products" p
                        SET "ProductCode" = LEFT(p."ProductCode", 35) || '-T' || p."Id"::text
                        FROM ranked r
                        WHERE p."Id" = r."Id" AND r.rn > 1;
                    END IF;

                    IF to_regclass('public."Accounts"') IS NOT NULL THEN
                        WITH ranked AS (
                            SELECT "Id",
                                   ROW_NUMBER() OVER (PARTITION BY "CompanyId", "AccountCode" ORDER BY "Id") AS rn
                            FROM "Accounts"
                            WHERE "IsActive" = true AND "AccountCode" <> ''
                        )
                        UPDATE "Accounts" a
                        SET "AccountCode" = LEFT(a."AccountCode", 35) || '-T' || a."Id"::text
                        FROM ranked r
                        WHERE a."Id" = r."Id" AND r.rn > 1;
                    END IF;
                END $$;
                """);
        }

        private static void DisambiguateLegacyDuplicateUserNamesBeforeV13Migration(
            ApplicationDbContext context,
            string connectionString)
        {
            TestDatabaseGuard.AssertIsolatedTestDatabase(connectionString);
            if (!context.Database.GetPendingMigrations().Contains("20261205220000_V13SecurityTokenVersionAndIndexes"))
                return;

            context.Database.ExecuteSqlRaw("""
                DO $$
                BEGIN
                    IF to_regclass('public."Users"') IS NOT NULL THEN
                        WITH ranked AS (
                            SELECT "Id",
                                   ROW_NUMBER() OVER (PARTITION BY LOWER(BTRIM("UserName")) ORDER BY "Id") AS rn
                            FROM "Users"
                            WHERE "IsActive" = true
                        )
                        UPDATE "Users" u
                        SET "UserName" = BTRIM(u."UserName") || '-t' || u."Id"::text
                        FROM ranked r
                        WHERE u."Id" = r."Id" AND r.rn > 1;
                    END IF;
                END $$;
                """);
        }

        private static void DisambiguateLegacyDuplicateOpenPosShiftsBeforeV141Migration(ApplicationDbContext context)
        {
            context.Database.ExecuteSqlRaw("""
                DO $$
                BEGIN
                    IF to_regclass('public."PosShifts"') IS NOT NULL THEN
                        WITH ranked AS (
                            SELECT "Id",
                                   ROW_NUMBER() OVER (PARTITION BY "CompanyId" ORDER BY "OpenedAtUtc" DESC, "Id" DESC) AS rn
                            FROM "PosShifts"
                            WHERE "Status" = 'Open'
                        )
                        UPDATE "PosShifts" s
                        SET "Status" = 'Closed',
                            "ClosedAtUtc" = COALESCE("ClosedAtUtc", NOW())
                        FROM ranked r
                        WHERE s."Id" = r."Id" AND r.rn > 1;
                    END IF;
                END $$;
                """);
        }

        private static void EnsureDatabaseExists(string connectionString)
        {
            TestDatabaseGuard.AssertIsolatedTestDatabase(connectionString);
            var targetBuilder = new NpgsqlConnectionStringBuilder(connectionString);
            var targetDb = targetBuilder.Database;
            if (string.IsNullOrWhiteSpace(targetDb))
                return;

            var adminBuilder = new NpgsqlConnectionStringBuilder(connectionString)
            {
                Database = "postgres"
            };

            using var conn = new NpgsqlConnection(adminBuilder.ConnectionString);
            conn.Open();

            using var checkCmd = conn.CreateCommand();
            checkCmd.CommandText = "SELECT 1 FROM pg_database WHERE datname = @dbName";
            checkCmd.Parameters.AddWithValue("dbName", targetDb);
            var exists = checkCmd.ExecuteScalar() != null;

            if (!exists)
            {
                var safeDbName = targetDb.Replace("\"", "\"\"");
                using var createCmd = conn.CreateCommand();
                createCmd.CommandText = $"CREATE DATABASE \"{safeDbName}\"";
                createCmd.ExecuteNonQuery();
            }
        }

        internal static string ResolveApiProjectPath()
        {
            var dir = new DirectoryInfo(AppContext.BaseDirectory);
            while (dir != null && !File.Exists(Path.Combine(dir.FullName, "CheckBook.sln")))
            {
                dir = dir.Parent;
            }

            if (dir == null)
                throw new DirectoryNotFoundException($"Could not locate CheckBook.sln walking up from {AppContext.BaseDirectory}");

            return Path.Combine(dir.FullName, "src", "CheckBook.API");
        }

        /// <summary>
        /// Creates an ApplicationDbContext using the real PostgreSQL connection
        /// with the specified execution context (tenant identity).
        /// </summary>
        protected ApplicationDbContext GetDbContext(IExecutionContext executionContext)
        {
            var options = new DbContextOptionsBuilder<ApplicationDbContext>()
                .UseNpgsql(_connectionString)
                .Options;

            return new ApplicationDbContext(options, executionContext);
        }

        /// <summary>
        /// Creates an ExecutionContextImpl initialized for the given tenant/actor.
        /// </summary>
        protected static ExecutionContextImpl CreateExecutionContext(
            int tenantId,
            int actorId = 1,
            ActorType type = ActorType.User,
            string username = "TestUser",
            string role = "Admin")
        {
            var ctx = new ExecutionContextImpl();
            ctx.Initialize(tenantId, actorId, type, username, role, true);
            return ctx;
        }

        /// <summary>
        /// Creates an uninitialized ExecutionContextImpl (no tenant set).
        /// </summary>
        protected static ExecutionContextImpl CreateUninitializedContext()
        {
            return new ExecutionContextImpl();
        }
    }
}

