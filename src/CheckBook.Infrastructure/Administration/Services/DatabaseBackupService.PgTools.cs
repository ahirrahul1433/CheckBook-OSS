using CheckBook.Application.Administration.Exceptions;
using CheckBook.Domain.Audit;
using CheckBook.Domain.Common;
using CheckBook.Domain.Common.Exceptions;
using CheckBook.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using Npgsql;
using System;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

namespace CheckBook.Infrastructure.Administration.Services
{
    public partial class DatabaseBackupService
    {
        private async Task RunPgDumpCustomAsync(string pgDumpPath, NpgsqlConnectionStringBuilder connBuilder, string outputPath)
        {
            var psi = new ProcessStartInfo
            {
                FileName = pgDumpPath,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
                CreateNoWindow = true
            };
            psi.ArgumentList.Add("--format=custom");
            psi.ArgumentList.Add("--no-owner");
            psi.ArgumentList.Add("--no-privileges");
            psi.ArgumentList.Add("-h");
            psi.ArgumentList.Add(connBuilder.Host ?? "localhost");
            psi.ArgumentList.Add("-p");
            psi.ArgumentList.Add((connBuilder.Port > 0 ? connBuilder.Port : 5432).ToString(CultureInfo.InvariantCulture));
            psi.ArgumentList.Add("-U");
            psi.ArgumentList.Add(connBuilder.Username ?? "postgres");
            psi.ArgumentList.Add("-d");
            psi.ArgumentList.Add(connBuilder.Database!);
            psi.ArgumentList.Add("-f");
            psi.ArgumentList.Add(outputPath);

            ApplyPgEnvironment(psi, connBuilder);

            var (exitCode, _, stderr) = await RunProcessAsync(psi);
            if (exitCode != 0 || !File.Exists(outputPath))
            {
                TryDeleteFile(outputPath);
                string safeErr = RedactSecret(stderr, connBuilder.Password);
                _logger.LogError("pg_dump failed for database {Database} (exit {ExitCode}): {Error}",
                    connBuilder.Database, exitCode, safeErr);

                if (safeErr.Contains("server version", StringComparison.OrdinalIgnoreCase) ||
                    safeErr.Contains("version mismatch", StringComparison.OrdinalIgnoreCase))
                {
                    throw new BackupToolUnavailableException(
                        "Database backup aborted due to PostgreSQL client/server version mismatch. Install PostgreSQL 16+ client tools (postgresql-client-16) and retry.");
                }

                throw new InvalidOperationException(
                    $"Database backup failed (exit code {exitCode}). Verify PostgreSQL direct connectivity and credentials.");
            }
        }

        private async Task RunPgRestoreAsync(
            NpgsqlConnectionStringBuilder connBuilder,
            string dumpFilePath,
            string sourceDisplayName,
            string safetyBackupName)
        {
            string pgRestorePath = LocatePostgresTool("pg_restore");

            var psi = new ProcessStartInfo
            {
                FileName = pgRestorePath,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
                CreateNoWindow = true
            };
            psi.ArgumentList.Add("--clean");
            psi.ArgumentList.Add("--if-exists");
            psi.ArgumentList.Add("--no-owner");
            psi.ArgumentList.Add("--no-privileges");
            psi.ArgumentList.Add("--single-transaction");
            psi.ArgumentList.Add("--exit-on-error");
            psi.ArgumentList.Add("-h");
            psi.ArgumentList.Add(connBuilder.Host ?? "localhost");
            psi.ArgumentList.Add("-p");
            psi.ArgumentList.Add((connBuilder.Port > 0 ? connBuilder.Port : 5432).ToString(CultureInfo.InvariantCulture));
            psi.ArgumentList.Add("-U");
            psi.ArgumentList.Add(connBuilder.Username ?? "postgres");
            psi.ArgumentList.Add("-d");
            psi.ArgumentList.Add(connBuilder.Database!);
            psi.ArgumentList.Add(dumpFilePath);

            ApplyPgEnvironment(psi, connBuilder);

            var (exitCode, _, stderr) = await RunProcessAsync(psi);
            if (exitCode != 0)
            {
                string safeErr = RedactSecret(stderr, connBuilder.Password);
                _logger.LogError("pg_restore failed for {FileName} with exit code {ExitCode}: {Error}",
                    sourceDisplayName, exitCode, safeErr);
                throw new InvalidOperationException(
                    $"Database restore failed (exit code {exitCode}). Safety backup preserved as {safetyBackupName}.");
            }
        }

        private async Task RunPsqlRestoreAsync(
            NpgsqlConnectionStringBuilder connBuilder,
            string sqlFilePath,
            string sourceDisplayName,
            string safetyBackupName)
        {
            string psqlPath = LocatePostgresTool("psql");

            var psi = new ProcessStartInfo
            {
                FileName = psqlPath,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
                CreateNoWindow = true
            };
            psi.ArgumentList.Add("--set");
            psi.ArgumentList.Add("ON_ERROR_STOP=1");
            psi.ArgumentList.Add("-h");
            psi.ArgumentList.Add(connBuilder.Host ?? "localhost");
            psi.ArgumentList.Add("-p");
            psi.ArgumentList.Add((connBuilder.Port > 0 ? connBuilder.Port : 5432).ToString(CultureInfo.InvariantCulture));
            psi.ArgumentList.Add("-U");
            psi.ArgumentList.Add(connBuilder.Username ?? "postgres");
            psi.ArgumentList.Add("-d");
            psi.ArgumentList.Add(connBuilder.Database!);
            psi.ArgumentList.Add("-f");
            psi.ArgumentList.Add(sqlFilePath);

            ApplyPgEnvironment(psi, connBuilder);

            var (exitCode, _, stderr) = await RunProcessAsync(psi);
            if (exitCode != 0)
            {
                string safeErr = RedactSecret(stderr, connBuilder.Password);
                _logger.LogError("psql restore failed for {FileName} with exit code {ExitCode}: {Error}",
                    sourceDisplayName, exitCode, safeErr);
                throw new InvalidOperationException(
                    $"Database restore failed (exit code {exitCode}). Safety backup preserved as {safetyBackupName}.");
            }
        }

        private async Task<string> ValidatePgDumpCompatibilityAsync(string pgDumpPath, NpgsqlConnectionStringBuilder connBuilder)
        {
            var psi = new ProcessStartInfo
            {
                FileName = pgDumpPath,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
                CreateNoWindow = true
            };
            psi.ArgumentList.Add("--version");

            var (exitCode, stdout, stderr) = await RunProcessAsync(psi);
            if (exitCode != 0 || string.IsNullOrWhiteSpace(stdout))
            {
                throw new BackupToolUnavailableException(
                    $"PostgreSQL client utility 'pg_dump' failed to execute (--version exited {exitCode}: {RedactSecret(stderr, connBuilder.Password)}). Install PostgreSQL 16+ client tools.");
            }

            string versionLine = stdout.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries).FirstOrDefault()?.Trim()
                ?? "pg_dump";
            int? clientMajor = ParsePgMajorVersion(versionLine);
            int? serverMajor = await TryGetServerMajorVersionAsync();

            if (clientMajor.HasValue && serverMajor.HasValue && clientMajor.Value < serverMajor.Value)
            {
                throw new BackupToolUnavailableException(
                    $"PostgreSQL client version mismatch: '{versionLine}' (v{clientMajor.Value}) is older than PostgreSQL server v{serverMajor.Value}. Install PostgreSQL {serverMajor.Value}+ client tools (postgresql-client-{serverMajor.Value}) and retry.");
            }

            return versionLine;
        }

        private async Task<int?> TryGetServerMajorVersionAsync()
        {
            try
            {
                if (!_context.Database.IsRelational()) return null;

                var conn = _context.Database.GetDbConnection();
                bool shouldClose = conn.State != System.Data.ConnectionState.Open;
                if (shouldClose) await conn.OpenAsync();
                try
                {
                    await using var cmd = conn.CreateCommand();
                    cmd.CommandText = "SELECT current_setting('server_version_num')";
                    var raw = (await cmd.ExecuteScalarAsync())?.ToString();
                    if (int.TryParse(raw, NumberStyles.Integer, CultureInfo.InvariantCulture, out int verNum) && verNum >= 10000)
                    {
                        return verNum / 10000;
                    }
                }
                finally
                {
                    if (shouldClose) await conn.CloseAsync();
                }
            }
            catch
            {
                // Ignore if querying server version is unavailable (let pg_dump validate directly)
            }

            return null;
        }

        private static int? ParsePgMajorVersion(string versionOutput)
        {
            var match = Regex.Match(versionOutput, @"(\d+)(?:\.\d+)?");
            return match.Success && int.TryParse(match.Groups[1].Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out int major)
                ? major
                : null;
        }

        private NpgsqlConnectionStringBuilder ParseConnectionString()
        {
            var connStr = DatabaseConnectionResolver.ResolveDirectConnectionString(_configuration);
            if (DatabaseConnectionResolver.IsPoolerConnection(connStr))
            {
                _logger.LogWarning(
                    "Backup/restore connection appears to target a '-pooler' hostname. Configure DATABASE_URL_UNPOOLED with Neon's direct endpoint for pg_dump and pg_restore.");
            }

            var builder = new NpgsqlConnectionStringBuilder(connStr);
            if (string.IsNullOrWhiteSpace(builder.Database))
            {
                throw new InvalidOperationException("Configured database name is missing.");
            }
            return builder;
        }

        private string LocatePostgresTool(string toolName)
        {
            string exeName = OperatingSystem.IsWindows() ? $"{toolName}.exe" : toolName;

            // Optional explicit bin directory override (also supports tests simulating missing pg_dump)
            string? configuredBinDir = _configuration["Backup:PostgresBinDirectory"];
            if (!string.IsNullOrWhiteSpace(configuredBinDir))
            {
                string explicitCandidate = Path.Combine(configuredBinDir, exeName);
                if (File.Exists(explicitCandidate))
                {
                    return explicitCandidate;
                }

                throw new BackupToolUnavailableException(
                    $"PostgreSQL client utility '{toolName}' was not found in configured Backup:PostgresBinDirectory. Install PostgreSQL 16+ client tools (postgresql-client-16).");
            }

            string? envPath = Environment.GetEnvironmentVariable("PATH");
            if (!string.IsNullOrWhiteSpace(envPath))
            {
                foreach (var dir in envPath.Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
                {
                    try
                    {
                        string candidate = Path.Combine(dir, exeName);
                        if (File.Exists(candidate)) return candidate;
                    }
                    catch
                    {
                        // Ignore malformed PATH entries
                    }
                }
            }

            if (OperatingSystem.IsWindows())
            {
                var roots = new[]
                {
                    Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),
                    Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86),
                    @"C:\Program Files"
                };

                foreach (var root in roots.Where(r => !string.IsNullOrWhiteSpace(r)).Distinct(StringComparer.OrdinalIgnoreCase))
                {
                    foreach (var ver in PgVersions)
                    {
                        string candidate = Path.Combine(root, "PostgreSQL", ver, "bin", exeName);
                        if (File.Exists(candidate)) return candidate;
                    }
                }
            }
            else
            {
                foreach (var ver in PgVersions)
                {
                    string candidate = $"/usr/lib/postgresql/{ver}/bin/{exeName}";
                    if (File.Exists(candidate)) return candidate;
                }
            }

            throw new BackupToolUnavailableException(
                $"PostgreSQL client utility '{toolName}' is not installed or was not found on PATH. Install PostgreSQL 16+ client tools (postgresql-client-16) to enable backups and restores.");
        }

        private static void ApplyPgEnvironment(ProcessStartInfo psi, NpgsqlConnectionStringBuilder connBuilder)
        {
            if (!string.IsNullOrEmpty(connBuilder.Password))
            {
                psi.Environment["PGPASSWORD"] = connBuilder.Password;
            }

            psi.Environment["PGSSLMODE"] = connBuilder.SslMode switch
            {
                SslMode.Disable => "disable",
                SslMode.Allow => "allow",
                SslMode.Prefer => "prefer",
                SslMode.Require => "require",
                SslMode.VerifyCA => "verify-ca",
                SslMode.VerifyFull => "verify-full",
                _ => "prefer"
            };

            if (!string.IsNullOrWhiteSpace(connBuilder.RootCertificate))
            {
                psi.Environment["PGSSLROOTCERT"] = connBuilder.RootCertificate;
            }
        }

        private async Task<(int ExitCode, string StdOut, string StdErr)> RunProcessAsync(ProcessStartInfo psi)
        {
            int timeoutSeconds = Math.Max(30, _configuration.GetValue<int?>("Backup:ProcessTimeoutSeconds") ?? 300);
            using var proc = Process.Start(psi)
                ?? throw new InvalidOperationException($"Failed to start PostgreSQL process '{Path.GetFileName(psi.FileName)}'.");

            using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(timeoutSeconds));
            var stdoutTask = proc.StandardOutput.ReadToEndAsync(cts.Token);
            var stderrTask = proc.StandardError.ReadToEndAsync(cts.Token);
            try
            {
                await proc.WaitForExitAsync(cts.Token);
                var outputs = await Task.WhenAll(stdoutTask, stderrTask);
                return (proc.ExitCode, outputs[0], outputs[1]);
            }
            catch (OperationCanceledException)
            {
                try
                {
                    proc.Kill(entireProcessTree: true);
                }
                catch
                {
                    // Ignore process kill failures on timeout cleanup
                }
                throw new TimeoutException($"PostgreSQL utility '{Path.GetFileName(psi.FileName)}' exceeded configured timeout of {timeoutSeconds} seconds.");
            }
        }

        private static string RedactSecret(string text, string? secret)
        {
            if (string.IsNullOrEmpty(text) || string.IsNullOrEmpty(secret)) return text;
            return text.Replace(secret, "***", StringComparison.Ordinal);
        }

        private async Task RecordAuditLogAsync(int? companyId, string username, string action, object details)
        {
            AuditLog? auditEntry = null;
            try
            {
                auditEntry = new AuditLog
                {
                    CompanyId = companyId,
                    Username = string.IsNullOrWhiteSpace(username) ? "System" : username,
                    ActorId = string.IsNullOrWhiteSpace(username) ? "System" : username,
                    ActorType = ActorType.User,
                    Action = action,
                    EntityType = "DatabaseBackup",
                    EntityId = 0,
                    NewValues = JsonSerializer.Serialize(details),
                    Timestamp = DateTime.UtcNow
                };
                _context.AuditLogs.Add(auditEntry);
                await _context.SaveChangesAsync();
            }
            catch (Exception ex)
            {
                if (auditEntry != null)
                {
                    _context.Entry(auditEntry).State = EntityState.Detached;
                }
                _logger.LogWarning(ex, "Failed to record audit log for {Action}.", action);
            }
        }

        private async Task<IAsyncDisposable> AcquirePostgresAdvisoryLockAsync(NpgsqlConnectionStringBuilder baseBuilder)
        {
            var lockBuilder = new NpgsqlConnectionStringBuilder(baseBuilder.ConnectionString)
            {
                Pooling = false
            };
            var lockConn = new NpgsqlConnection(lockBuilder.ConnectionString);
            try
            {
                await lockConn.OpenAsync();
                await using var lockCmd = new NpgsqlCommand("SELECT pg_try_advisory_lock(@key)", lockConn);
                lockCmd.Parameters.AddWithValue("key", PgBackupAdvisoryLockKey);
                var acquired = await lockCmd.ExecuteScalarAsync() as bool? ?? false;
                if (!acquired)
                {
                    await lockConn.DisposeAsync();
                    throw new BusinessException(
                        "Another database backup or restore operation is already in progress on this database. Please retry once it completes.",
                        "BACKUP_IN_PROGRESS",
                        409);
                }

                return new PgAdvisoryLockHandle(lockConn, PgBackupAdvisoryLockKey, _logger);
            }
            catch
            {
                await lockConn.DisposeAsync();
                throw;
            }
        }

        private sealed class PgAdvisoryLockHandle(
            NpgsqlConnection connection,
            long lockKey,
            ILogger<DatabaseBackupService> logger) : IAsyncDisposable
        {
            public async ValueTask DisposeAsync()
            {
                try
                {
                    await using var unlockCmd = new NpgsqlCommand("SELECT pg_advisory_unlock(@key)", connection);
                    unlockCmd.Parameters.AddWithValue("key", lockKey);
                    await unlockCmd.ExecuteScalarAsync();
                }
                catch (Exception ex)
                {
                    logger.LogWarning(ex, "Failed to explicitly release PostgreSQL advisory lock {LockKey}; session close will release it.", lockKey);
                }
                finally
                {
                    await connection.DisposeAsync();
                }
            }
        }
    }
}
