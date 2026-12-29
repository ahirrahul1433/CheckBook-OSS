using System;
using Npgsql;

namespace CheckBook.Tests.Safety
{
    /// <summary>
    /// Enforces that PostgreSQL integration tests exclusively target the isolated test database
    /// and never execute migrations, seeds, or destructive operations against live checkbook_db.
    /// </summary>
    public static class TestDatabaseGuard
    {
        public const string RequiredTestDatabaseName = "checkbook_db_test";

        private static readonly string[] AllowedLoopbackHosts =
        {
            "localhost",
            "127.0.0.1",
            "::1",
            "[::1]"
        };

        public static string AssertIsolatedTestDatabase(string? connectionString)
        {
            if (string.IsNullOrWhiteSpace(connectionString))
            {
                throw new InvalidOperationException(
                    $"SAFETY GUARD BLOCKED: Test database connection string is empty. Integration tests must target '{RequiredTestDatabaseName}'.");
            }

            NpgsqlConnectionStringBuilder builder;
            try
            {
                builder = new NpgsqlConnectionStringBuilder(connectionString);
            }
            catch (Exception ex)
            {
                throw new InvalidOperationException(
                    $"SAFETY GUARD BLOCKED: Test database connection string could not be parsed ({ex.GetType().Name}). Integration tests must target '{RequiredTestDatabaseName}'.");
            }

            var resolvedHost = builder.Host?.Trim();
            bool isLoopbackHost = false;
            foreach (var allowed in AllowedLoopbackHosts)
            {
                if (string.Equals(resolvedHost, allowed, StringComparison.OrdinalIgnoreCase))
                {
                    isLoopbackHost = true;
                    break;
                }
            }

            if (!isLoopbackHost)
            {
                throw new InvalidOperationException(
                    $"SAFETY GUARD BLOCKED: Refusing to run integration tests against non-loopback host '{resolvedHost ?? "<empty>"}'. Only local loopback hosts targeting '{RequiredTestDatabaseName}' are permitted.");
            }

            var resolvedDatabase = builder.Database?.Trim();
            if (!string.Equals(resolvedDatabase, RequiredTestDatabaseName, StringComparison.OrdinalIgnoreCase))
            {
                throw new InvalidOperationException(
                    $"SAFETY GUARD BLOCKED: Refusing to run integration tests against database '{resolvedDatabase ?? "<empty>"}'. Only '{RequiredTestDatabaseName}' is permitted.");
            }

            return builder.ConnectionString;
        }
    }
}
