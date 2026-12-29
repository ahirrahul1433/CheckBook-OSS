using CheckBook.Application.Administration.DTOs;
using CheckBook.Application.Administration.Interfaces;
using CheckBook.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using Npgsql;
using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace CheckBook.Infrastructure.Administration.Services
{
    public partial class DatabaseBackupService : IDatabaseBackupService
    {
        public const int DefaultRetentionDays = 30;

        private static readonly string[] AllowedExtensions = { ".zip", ".sql", ".backup" };
        private static readonly string[] PgVersions = { "16", "17", "18", "15", "14" };
        private static readonly UTF8Encoding Utf8NoBom = new(encoderShouldEmitUTF8Identifier: false);
        private static readonly JsonSerializerOptions ManifestJsonOptions = new()
        {
            PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
            PropertyNameCaseInsensitive = true,
            WriteIndented = true
        };
        internal const long PgBackupAdvisoryLockKey = 4_829_371_650_192_847_103L;
        private static readonly SemaphoreSlim BackupOperationLock = new(1, 1);

        private readonly ApplicationDbContext _context;
        private readonly IConfiguration _configuration;
        private readonly ILogger<DatabaseBackupService> _logger;
        private readonly string _backupDirectory;
        private readonly string _uploadsAttachmentsDir;

        public DatabaseBackupService(
            ApplicationDbContext context,
            IConfiguration configuration,
            ILogger<DatabaseBackupService> logger,
            string? contentRootPath = null)
        {
            _context = context;
            _configuration = configuration;
            _logger = logger;

            var root = string.IsNullOrWhiteSpace(contentRootPath)
                ? Directory.GetCurrentDirectory()
                : contentRootPath;
            var configuredDir = _configuration["Backup:Directory"];
            _backupDirectory = Path.GetFullPath(
                string.IsNullOrWhiteSpace(configuredDir)
                    ? Path.Combine(root, "Backups")
                    : configuredDir);
            _uploadsAttachmentsDir = Path.GetFullPath(Path.Combine(root, "Uploads", "Attachments"));
        }

        public string BackupDirectory => _backupDirectory;

        public Task<List<BackupFileDto>> ListBackupsAsync()
        {
            if (!Directory.Exists(_backupDirectory))
            {
                return Task.FromResult(new List<BackupFileDto>());
            }

            var baseFull = Path.GetFullPath(_backupDirectory);
            var files = new DirectoryInfo(baseFull)
                .GetFiles("*", SearchOption.AllDirectories)
                .Where(f => AllowedExtensions.Contains(f.Extension, StringComparer.OrdinalIgnoreCase))
                .Select(f =>
                {
                    string rel = Path.GetRelativePath(baseFull, f.FullName).Replace('\\', '/');
                    string ext = f.Extension.TrimStart('.').ToLowerInvariant();
                    string[] segments = rel.Split('/', StringSplitOptions.RemoveEmptyEntries);
                    string companyCode = segments.Length > 1 ? segments[0] : "Legacy";

                    return new BackupFileDto
                    {
                        FileName = rel,
                        DisplayName = f.Name,
                        RelativePath = rel,
                        Format = ext,
                        CompanyCode = companyCode,
                        SizeBytes = f.Length,
                        CreatedAtUtc = f.LastWriteTimeUtc
                    };
                })
                .OrderByDescending(f => f.CreatedAtUtc)
                .ThenBy(f => f.FileName, StringComparer.OrdinalIgnoreCase)
                .ToList();

            return Task.FromResult(files);
        }

        public async Task<BackupFileDto> CreateBackupAsync(int? companyId, string username)
        {
            await BackupOperationLock.WaitAsync();
            try
            {
                await using var pgLock = await AcquirePostgresAdvisoryLockAsync(ParseConnectionString());
                var created = await CreateRollingZipBackupInternalAsync(companyId, username, isPreRestore: false);
                await PruneExpiredBackupsInternalAsync(retentionDaysOverride: null);
                await RecordAuditLogAsync(
                    companyId,
                    username,
                    "Backup Database",
                    new { created.FileName, created.CompanyCode, created.Format, created.SizeBytes });
                return created;
            }
            finally
            {
                BackupOperationLock.Release();
            }
        }

        public (string FullPath, string FileName, string ContentType) ResolveBackupFileForDownload(string fileName)
        {
            string fullPath = ValidateAndResolvePath(fileName);
            if (!File.Exists(fullPath))
            {
                throw new FileNotFoundException("Requested backup file was not found.", fileName);
            }

            string ext = Path.GetExtension(fullPath).ToLowerInvariant();
            string contentType = ext switch
            {
                ".zip" => "application/zip",
                ".sql" => "application/sql",
                _ => "application/octet-stream"
            };

            return (fullPath, Path.GetFileName(fullPath), contentType);
        }

        public async Task<(byte[] Content, string FileName, string ContentType)> GetBackupFileAsync(string fileName)
        {
            var (fullPath, resolvedName, contentType) = ResolveBackupFileForDownload(fileName);
            var bytes = await File.ReadAllBytesAsync(fullPath);
            return (bytes, resolvedName, contentType);
        }

        public async Task<BackupVerificationResultDto> VerifyBackupAsync(string fileName)
        {
            string fullPath = ValidateAndResolvePath(fileName);
            if (!File.Exists(fullPath))
            {
                throw new FileNotFoundException("Requested backup file was not found.", fileName);
            }

            string normalizedName = NormalizeRelativeIdentifier(fullPath);
            if (fullPath.EndsWith(".zip", StringComparison.OrdinalIgnoreCase))
            {
                return await VerifyZipArchiveInternalAsync(fullPath, normalizedName);
            }

            var info = new FileInfo(fullPath);
            return new BackupVerificationResultDto
            {
                IsValid = info.Length > 0,
                FileName = normalizedName,
                HasChecksums = false,
                VerifiedFilesCount = info.Length > 0 ? 1 : 0,
                Message = info.Length > 0
                    ? "Legacy backup file is present and non-empty (no SHA-256 manifest in legacy format)."
                    : "Legacy backup file is empty.",
                Errors = info.Length > 0 ? new List<string>() : new List<string> { "Backup file is empty." }
            };
        }

        public async Task<BackupRestoreResultDto> RestoreBackupAsync(string fileName, bool confirmOverwrite, int? companyId, string username)
        {
            if (!confirmOverwrite)
            {
                throw new ArgumentException("Restore confirmation (confirmOverwrite = true) is required.");
            }

            string sourcePath = ValidateAndResolvePath(fileName);
            if (!File.Exists(sourcePath))
            {
                throw new FileNotFoundException("Requested backup file was not found.", fileName);
            }

            string ext = Path.GetExtension(sourcePath).ToLowerInvariant();
            if (ext != ".zip" && ext != ".backup")
            {
                throw new InvalidOperationException("Unverified plain .sql restore is disabled for security. Please restore a verified .zip backup archive.");
            }

            string normalizedSource = NormalizeRelativeIdentifier(sourcePath);
            return await RestoreFromResolvedPathInternalAsync(sourcePath, ext, normalizedSource, confirmOverwrite, companyId, username);
        }

        public async Task<BackupRestoreResultDto> RestoreFromBytesAsync(
            byte[] zipBytes,
            string sourceFileName,
            bool confirmOverwrite,
            int? companyId,
            string username)
        {
            if (!confirmOverwrite)
            {
                throw new ArgumentException("Restore confirmation (confirmOverwrite = true) is required.");
            }

            if (zipBytes == null || zipBytes.Length == 0)
            {
                throw new ArgumentException("Backup archive payload is empty.", nameof(zipBytes));
            }

            string safeDisplayName = string.IsNullOrWhiteSpace(sourceFileName)
                ? "cloud-backup.zip"
                : Path.GetFileName(sourceFileName.Trim());
            string tempZipPath = Path.Combine(Path.GetTempPath(), $"cb_cloud_restore_{Guid.NewGuid():N}.zip");

            try
            {
                await File.WriteAllBytesAsync(tempZipPath, zipBytes);
                return await RestoreFromResolvedPathInternalAsync(
                    tempZipPath,
                    ".zip",
                    safeDisplayName,
                    confirmOverwrite,
                    companyId,
                    username);
            }
            finally
            {
                TryDeleteFile(tempZipPath);
            }
        }

        private async Task<BackupRestoreResultDto> RestoreFromResolvedPathInternalAsync(
            string sourcePath,
            string ext,
            string normalizedSource,
            bool confirmOverwrite,
            int? companyId,
            string username)
        {
            if (!confirmOverwrite)
            {
                throw new ArgumentException("Restore confirmation (confirmOverwrite = true) is required.");
            }

            await BackupOperationLock.WaitAsync();
            string? stagingDir = null;
            try
            {
                var connBuilder = ParseConnectionString();
                await using var pgLock = await AcquirePostgresAdvisoryLockAsync(connBuilder);

                // Verify ZIP integrity (SHA256SUMS.txt + ZipArchive) INSIDE BackupOperationLock BEFORE creating safety snapshot or running pg_restore.
                if (sourcePath.EndsWith(".zip", StringComparison.OrdinalIgnoreCase))
                {
                    var verification = await VerifyZipArchiveInternalAsync(sourcePath, normalizedSource);
                    if (!verification.IsValid)
                    {
                        throw new InvalidOperationException(
                            $"Backup integrity verification failed for '{normalizedSource}': {string.Join("; ", verification.Errors)}");
                    }
                }

                // Mandatory pre-restore safety snapshot before altering database state.
                // Uses a dedicated PreRestore path so it never overwrites a same-day rolling ZIP being restored,
                // and uses the internal helper to bypass re-acquiring the advisory lock.
                var safetyBackup = await CreateRollingZipBackupInternalAsync(companyId, username, isPreRestore: true);

                if (ext == ".zip")
                {
                    stagingDir = Path.Combine(Path.GetTempPath(), $"cb_restore_{Guid.NewGuid():N}");
                    Directory.CreateDirectory(stagingDir);
                    string extractedDumpPath = Path.Combine(stagingDir, "database.dump");

                    using (var archive = ZipFile.OpenRead(sourcePath))
                    {
                        var dumpEntries = archive.Entries
                            .Where(e => string.Equals(e.FullName, "database.dump", StringComparison.Ordinal))
                            .ToList();
                        if (dumpEntries.Count != 1)
                            throw new InvalidOperationException("Archive must contain exactly one database.dump entry.");

                        await using var entryStream = dumpEntries[0].Open();
                        await using var fileStream = File.Create(extractedDumpPath);
                        await CopyBoundedAsync(entryStream, fileStream, MaxDumpEntryBytes, "database.dump");
                    }

                    await RunPgRestoreAsync(connBuilder, extractedDumpPath, normalizedSource, safetyBackup.FileName);
                }
                else if (ext == ".backup")
                {
                    await RunPgRestoreAsync(connBuilder, sourcePath, normalizedSource, safetyBackup.FileName);
                }
                else
                {
                    throw new InvalidOperationException("Unverified plain .sql restore is disabled for security. Please restore a verified .zip backup archive.");
                }

                NpgsqlConnection.ClearAllPools();

                await RecordAuditLogAsync(
                    companyId,
                    username,
                    "Restore Database",
                    new { RestoredFile = normalizedSource, SafetyBackupFile = safetyBackup.FileName });

                return new BackupRestoreResultDto
                {
                    RestoredFile = normalizedSource,
                    SafetyBackupFile = safetyBackup.FileName
                };
            }
            finally
            {
                BackupOperationLock.Release();
                TryDeleteDirectory(stagingDir);
            }
        }

        public async Task<int> PruneExpiredBackupsAsync(int? retentionDaysOverride = null)
        {
            await BackupOperationLock.WaitAsync();
            try
            {
                await using var pgLock = await AcquirePostgresAdvisoryLockAsync(ParseConnectionString());
                return await PruneExpiredBackupsInternalAsync(retentionDaysOverride);
            }
            finally
            {
                BackupOperationLock.Release();
            }
        }

        public string ValidateAndResolvePath(string fileName)
        {
            if (string.IsNullOrWhiteSpace(fileName))
            {
                throw new ArgumentException("Backup file name is required.", nameof(fileName));
            }

            if (fileName.Contains('\0') ||
                fileName.Contains('\\') ||
                fileName.Contains("..") ||
                fileName.Contains(':') ||
                fileName.StartsWith('/') ||
                fileName.StartsWith('~'))
            {
                throw new ArgumentException("Invalid backup file name.", nameof(fileName));
            }

            string[] segments = fileName.Split('/');
            if (segments.Any(s => string.IsNullOrWhiteSpace(s) || s == "." || s == ".."))
            {
                throw new ArgumentException("Invalid backup file path segment.", nameof(fileName));
            }

            char[] invalidFileChars = Path.GetInvalidFileNameChars();
            foreach (var seg in segments)
            {
                if (seg.IndexOfAny(invalidFileChars) >= 0)
                {
                    throw new ArgumentException("Invalid characters in backup file path.", nameof(fileName));
                }
            }

            string lastSegment = segments[^1];
            string ext = Path.GetExtension(lastSegment);
            if (!AllowedExtensions.Contains(ext, StringComparer.OrdinalIgnoreCase))
            {
                throw new ArgumentException("Unsupported backup file extension. Only .zip, .sql, and .backup are allowed.", nameof(fileName));
            }

            // Legacy .sql and .backup files are flat in the backup root; only .zip archives support nested rolling folders.
            if (!ext.Equals(".zip", StringComparison.OrdinalIgnoreCase) && segments.Length > 1)
            {
                throw new ArgumentException("Invalid backup file name.", nameof(fileName));
            }

            if (segments.Length > 4)
            {
                throw new ArgumentException("Backup path depth exceeds allowed structure.", nameof(fileName));
            }

            string baseFull = Path.GetFullPath(_backupDirectory);
            string combined = baseFull;
            foreach (var seg in segments)
            {
                combined = Path.Combine(combined, seg);
            }
            string targetFull = Path.GetFullPath(combined);
            string baseWithSep = baseFull.EndsWith(Path.DirectorySeparatorChar)
                ? baseFull
                : baseFull + Path.DirectorySeparatorChar;

            if (!targetFull.StartsWith(baseWithSep, StringComparison.OrdinalIgnoreCase))
            {
                throw new ArgumentException("Backup path escapes the configured backup directory.", nameof(fileName));
            }

            return targetFull;
        }

        private async Task<string> ResolveSafeCompanyCodeAsync(int? companyId)
        {
            if (!companyId.HasValue || companyId.Value <= 0)
            {
                return "ALL";
            }

            var company = await _context.Companies
                .IgnoreQueryFilters()
                .AsNoTracking()
                .Where(c => c.Id == companyId.Value)
                .Select(c => new { c.CompanyCode, c.CompanyName })
                .FirstOrDefaultAsync();

            string candidate = !string.IsNullOrWhiteSpace(company?.CompanyCode)
                ? company.CompanyCode
                : (!string.IsNullOrWhiteSpace(company?.CompanyName) ? company.CompanyName : $"COMP{companyId.Value}");

            return SanitizePathSegment(candidate, $"COMP{companyId.Value}").ToUpperInvariant();
        }

        private async Task<string> ResolveLatestMigrationAsync()
        {
            try
            {
                if (!_context.Database.IsRelational()) return "in-memory";
                var applied = await _context.Database.GetAppliedMigrationsAsync();
                return applied.LastOrDefault() ?? "none";
            }
            catch
            {
                return "unknown";
            }
        }

        private string NormalizeRelativeIdentifier(string fullPath)
        {
            return Path.GetRelativePath(Path.GetFullPath(_backupDirectory), fullPath).Replace('\\', '/');
        }

        public static TimeZoneInfo ResolveIstTimeZone()
        {
            foreach (var id in new[] { "Asia/Kolkata", "India Standard Time" })
            {
                try
                {
                    return TimeZoneInfo.FindSystemTimeZoneById(id);
                }
                catch (TimeZoneNotFoundException)
                {
                    // Try next timezone ID
                }
                catch (InvalidTimeZoneException)
                {
                    // Try next timezone ID
                }
            }

            return TimeZoneInfo.CreateCustomTimeZone("IST", TimeSpan.FromMinutes(330), "India Standard Time", "IST");
        }

        private static string SanitizePathSegment(string? value, string fallback)
        {
            if (string.IsNullOrWhiteSpace(value)) return fallback;

            var sb = new StringBuilder(value.Length);
            foreach (char ch in value.Trim())
            {
                sb.Append(char.IsLetterOrDigit(ch) || ch == '_' || ch == '-' ? ch : '_');
            }

            string cleaned = sb.ToString().Trim('_');
            if (string.IsNullOrWhiteSpace(cleaned) || cleaned == "." || cleaned == "..")
            {
                return fallback;
            }

            return cleaned.Length > 32 ? cleaned[..32] : cleaned;
        }

        private static string SanitizeAttachmentFileName(string? fileName)
        {
            if (string.IsNullOrWhiteSpace(fileName)) return "attachment.bin";
            string baseName = Path.GetFileName(fileName).Trim();
            var sb = new StringBuilder(baseName.Length);
            foreach (char ch in baseName)
            {
                sb.Append(char.IsLetterOrDigit(ch) || ch == '.' || ch == '_' || ch == '-' ? ch : '_');
            }
            string cleaned = sb.ToString().Trim('.');
            if (string.IsNullOrWhiteSpace(cleaned)) return "attachment.bin";
            return cleaned.Length > 100 ? cleaned[^100..] : cleaned;
        }

        private static void TryDeleteFile(string path)
        {
            try
            {
                if (File.Exists(path)) File.Delete(path);
            }
            catch
            {
                // Ignore cleanup failure
            }
        }

        private static void TryDeleteDirectory(string? path)
        {
            try
            {
                if (!string.IsNullOrWhiteSpace(path) && Directory.Exists(path))
                {
                    Directory.Delete(path, recursive: true);
                }
            }
            catch
            {
                // Ignore cleanup failure
            }
        }
    }
}
