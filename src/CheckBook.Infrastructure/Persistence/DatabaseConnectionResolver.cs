using System;
using System.Collections.Generic;
using Microsoft.Extensions.Configuration;
using Npgsql;

namespace CheckBook.Infrastructure.Persistence
{
    /// <summary>
    /// Resolves and normalizes PostgreSQL connection strings across local Development
    /// (DefaultConnection) and cloud Production (DATABASE_URL URI or DefaultConnection),
    /// while keeping certificate validation enabled and never leaking credentials.
    /// </summary>
    public static class DatabaseConnectionResolver
    {
        private static readonly IReadOnlyDictionary<string, string> QueryKeyAliases =
            new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                ["connect_timeout"] = "Timeout",
                ["application_name"] = "Application Name",
                ["sslrootcert"] = "Root Certificate",
                ["sslcert"] = "SSL Certificate",
                ["sslkey"] = "SSL Key",
                ["target_session_attrs"] = "Target Session Attributes"
            };

        public static string ResolveConnectionString(IConfiguration configuration)
        {
            ArgumentNullException.ThrowIfNull(configuration);

            var databaseUrl = configuration["DATABASE_URL"];
            if (!string.IsNullOrWhiteSpace(databaseUrl))
            {
                return NormalizeConnectionString(databaseUrl);
            }

            var defaultConnection = configuration.GetConnectionString("DefaultConnection");
            if (!string.IsNullOrWhiteSpace(defaultConnection) &&
                !ContainsPlaceholder(defaultConnection))
            {
                return NormalizeConnectionString(defaultConnection);
            }

            var postgresConn = TryBuildFromPostgresEnv(configuration);
            if (!string.IsNullOrWhiteSpace(postgresConn))
            {
                return NormalizeConnectionString(postgresConn);
            }

            if (!string.IsNullOrWhiteSpace(defaultConnection))
            {
                return NormalizeConnectionString(defaultConnection);
            }

            throw new InvalidOperationException(
                "No PostgreSQL connection string is configured. Set DATABASE_URL, ConnectionStrings:DefaultConnection, or POSTGRES_DB/POSTGRES_USER/POSTGRES_PASSWORD.");
        }

        private static bool ContainsPlaceholder(string value) =>
            value.Contains("__OVERRIDDEN_BY_ENV__", StringComparison.Ordinal) ||
            value.Contains("CHANGE_ME", StringComparison.OrdinalIgnoreCase);

        private static string? TryBuildFromPostgresEnv(IConfiguration configuration)
        {
            var password = configuration["POSTGRES_PASSWORD"] ?? Environment.GetEnvironmentVariable("POSTGRES_PASSWORD");
            if (string.IsNullOrWhiteSpace(password) || ContainsPlaceholder(password))
            {
                return null;
            }

            var host = configuration["POSTGRES_HOST"] ?? Environment.GetEnvironmentVariable("POSTGRES_HOST");
            var portRaw = configuration["POSTGRES_PORT"] ?? Environment.GetEnvironmentVariable("POSTGRES_PORT");
            var db = configuration["POSTGRES_DB"] ?? Environment.GetEnvironmentVariable("POSTGRES_DB");
            var user = configuration["POSTGRES_USER"] ?? Environment.GetEnvironmentVariable("POSTGRES_USER");

            var builder = new NpgsqlConnectionStringBuilder
            {
                Host = string.IsNullOrWhiteSpace(host) ? "localhost" : host.Trim(),
                Port = int.TryParse(portRaw, out var p) && p > 0 ? p : 5432,
                Database = string.IsNullOrWhiteSpace(db) ? "checkbook_db" : db.Trim(),
                Username = string.IsNullOrWhiteSpace(user) ? "checkbook_user" : user.Trim(),
                Password = password
            };
            return builder.ConnectionString;
        }

        /// <summary>
        /// Resolves the direct (unpooled) connection string for session-level operations
        /// such as advisory-locked EF Core migrations and pg_dump/psql backups.
        /// Checks DATABASE_URL_UNPOOLED first, falling back to DATABASE_URL, then DefaultConnection.
        /// </summary>
        public static string ResolveDirectConnectionString(IConfiguration configuration)
        {
            ArgumentNullException.ThrowIfNull(configuration);

            var unpooledUrl = configuration["DATABASE_URL_UNPOOLED"];
            if (!string.IsNullOrWhiteSpace(unpooledUrl))
            {
                return NormalizeConnectionString(unpooledUrl);
            }

            return ResolveConnectionString(configuration);
        }

        /// <summary>
        /// Applies connection pooling, TCP keepalive, connection timeout, and command timeout
        /// defaults unless explicitly overridden in the connection string.
        /// </summary>
        public static string ApplyResilienceDefaults(string connectionString)
        {
            var normalized = NormalizeConnectionString(connectionString);
            var explicitKeys = new System.Data.Common.DbConnectionStringBuilder
            {
                ConnectionString = normalized
            };
            var builder = new NpgsqlConnectionStringBuilder(normalized);

            if (!explicitKeys.ContainsKey("Keepalive") || builder.KeepAlive <= 0)
            {
                builder.KeepAlive = 30;
            }
            if (!explicitKeys.ContainsKey("Timeout"))
            {
                builder.Timeout = 15;
            }
            if (!explicitKeys.ContainsKey("Command Timeout"))
            {
                builder.CommandTimeout = 30;
            }
            if (!explicitKeys.ContainsKey("Pooling"))
            {
                builder.Pooling = true;
            }
            if (!explicitKeys.ContainsKey("Connection Idle Lifetime"))
            {
                builder.ConnectionIdleLifetime = 60;
            }
            if (!explicitKeys.ContainsKey("Connection Pruning Interval"))
            {
                builder.ConnectionPruningInterval = 10;
            }

            return builder.ConnectionString;
        }

        public static bool IsPoolerConnection(string? connectionString)
        {
            if (string.IsNullOrWhiteSpace(connectionString))
            {
                return false;
            }

            try
            {
                var builder = new NpgsqlConnectionStringBuilder(connectionString);
                return !string.IsNullOrWhiteSpace(builder.Host) &&
                    builder.Host.Contains("-pooler", StringComparison.OrdinalIgnoreCase);
            }
            catch
            {
                return false;
            }
        }

        public static string NormalizeConnectionString(string? rawConnectionString)
        {
            if (string.IsNullOrWhiteSpace(rawConnectionString))
            {
                throw new ArgumentException("PostgreSQL connection string cannot be empty.");
            }

            var trimmed = rawConnectionString.Trim();
            if (ContainsPlaceholder(trimmed))
            {
                throw new InvalidOperationException(
                    "Database connection string contains an unreplaced placeholder ('__OVERRIDDEN_BY_ENV__' or 'CHANGE_ME').");
            }

            if (trimmed.StartsWith("postgres://", StringComparison.OrdinalIgnoreCase) ||
                trimmed.StartsWith("postgresql://", StringComparison.OrdinalIgnoreCase))
            {
                return ParsePostgresUri(trimmed);
            }

            NpgsqlConnectionStringBuilder builder;
            try
            {
                builder = new NpgsqlConnectionStringBuilder(trimmed);
            }
            catch (Exception ex)
            {
                throw new ArgumentException($"Invalid PostgreSQL connection string ({ex.GetType().Name}).");
            }

            if (string.IsNullOrWhiteSpace(builder.Host))
            {
                throw new ArgumentException("PostgreSQL connection string must specify a Host.");
            }

            if (string.IsNullOrWhiteSpace(builder.Database))
            {
                throw new ArgumentException("PostgreSQL connection string must specify a Database.");
            }

            return builder.ConnectionString;
        }

        public static bool ShouldRunMigrationsOnStartup(IConfiguration configuration, bool isDevelopment)
        {
            ArgumentNullException.ThrowIfNull(configuration);

            var raw = configuration["RUN_MIGRATIONS_ON_STARTUP"]
                ?? configuration["Database:RunMigrationsOnStartup"];

            if (string.IsNullOrWhiteSpace(raw))
            {
                return isDevelopment;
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
                $"Invalid RUN_MIGRATIONS_ON_STARTUP value '{normalized}'. Expected true or false.");
        }

        private static string ParsePostgresUri(string uriString)
        {
            if (!Uri.TryCreate(uriString, UriKind.Absolute, out var uri))
            {
                throw new ArgumentException("Malformed PostgreSQL connection URI.");
            }

            if (!string.Equals(uri.Scheme, "postgres", StringComparison.OrdinalIgnoreCase) &&
                !string.Equals(uri.Scheme, "postgresql", StringComparison.OrdinalIgnoreCase))
            {
                throw new ArgumentException("PostgreSQL URI must use postgres:// or postgresql:// scheme.");
            }

            if (string.IsNullOrWhiteSpace(uri.Host))
            {
                throw new ArgumentException("PostgreSQL connection URI must include a host.");
            }

            var rawPath = uri.AbsolutePath.Trim('/');
            if (string.IsNullOrWhiteSpace(rawPath) || rawPath.Contains('/'))
            {
                throw new ArgumentException("PostgreSQL connection URI must include a valid database name.");
            }

            var database = Uri.UnescapeDataString(rawPath);
            if (string.IsNullOrWhiteSpace(database))
            {
                throw new ArgumentException("PostgreSQL connection URI must include a valid database name.");
            }

            var builder = new NpgsqlConnectionStringBuilder
            {
                Host = uri.Host,
                Port = uri.Port > 0 ? uri.Port : 5432,
                Database = database
            };

            if (!string.IsNullOrEmpty(uri.UserInfo))
            {
                var userInfoParts = uri.UserInfo.Split(':', 2);
                var rawUser = userInfoParts[0];
                if (!string.IsNullOrEmpty(rawUser))
                {
                    builder.Username = Uri.UnescapeDataString(rawUser);
                }

                if (userInfoParts.Length == 2)
                {
                    builder.Password = Uri.UnescapeDataString(userInfoParts[1]);
                }
            }

            if (!string.IsNullOrEmpty(uri.Query))
            {
                ApplyUriQueryParameters(builder, uri.Query);
            }

            return builder.ConnectionString;
        }

        private static void ApplyUriQueryParameters(NpgsqlConnectionStringBuilder builder, string query)
        {
            var trimmedQuery = query.TrimStart('?');
            if (string.IsNullOrEmpty(trimmedQuery))
            {
                return;
            }

            foreach (var segment in trimmedQuery.Split('&', StringSplitOptions.RemoveEmptyEntries))
            {
                var kv = segment.Split('=', 2);
                var key = Uri.UnescapeDataString(kv[0]).Trim();
                if (string.IsNullOrEmpty(key))
                {
                    continue;
                }

                var value = kv.Length == 2 ? Uri.UnescapeDataString(kv[1]).Trim() : string.Empty;

                if (string.Equals(key, "sslmode", StringComparison.OrdinalIgnoreCase))
                {
                    builder.SslMode = ParseSslMode(value);
                    continue;
                }

                if (string.Equals(key, "channel_binding", StringComparison.OrdinalIgnoreCase))
                {
                    builder.ChannelBinding = ParseChannelBinding(value);
                    continue;
                }

                var targetKey = QueryKeyAliases.TryGetValue(key, out var mapped) ? mapped : key;
                try
                {
                    builder[targetKey] = value;
                }
                catch (Exception ex) when (ex is ArgumentException or KeyNotFoundException or FormatException)
                {
                    throw new ArgumentException($"Unsupported or invalid PostgreSQL URI parameter '{key}'.");
                }
            }
        }

        private static SslMode ParseSslMode(string value)
        {
            return value.ToLowerInvariant() switch
            {
                "disable" => SslMode.Disable,
                "allow" => SslMode.Allow,
                "prefer" => SslMode.Prefer,
                "require" => SslMode.Require,
                "verify-ca" => SslMode.VerifyCA,
                "verify-full" => SslMode.VerifyFull,
                _ => throw new ArgumentException($"Unsupported sslmode '{value}' in PostgreSQL connection URI.")
            };
        }

        private static ChannelBinding ParseChannelBinding(string value)
        {
            return value.ToLowerInvariant() switch
            {
                "disable" => ChannelBinding.Disable,
                "prefer" => ChannelBinding.Prefer,
                "require" => ChannelBinding.Require,
                _ => throw new ArgumentException($"Unsupported channel_binding '{value}' in PostgreSQL connection URI.")
            };
        }
    }
}
