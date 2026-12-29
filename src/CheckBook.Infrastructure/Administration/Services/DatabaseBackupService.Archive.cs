using CheckBook.Application.Administration.DTOs;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using Npgsql;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading.Tasks;

namespace CheckBook.Infrastructure.Administration.Services
{
    public partial class DatabaseBackupService
    {
        private const long MaxDumpEntryBytes = 512L * 1024 * 1024;
        private const long MaxMetadataEntryBytes = 10L * 1024 * 1024;
        private const long MaxTotalArchiveBytes = 1024L * 1024 * 1024;

        private static bool IsUnsafeArchiveEntryName(string? entryName)
        {
            if (string.IsNullOrWhiteSpace(entryName)) return true;
            if (entryName.StartsWith('/') || entryName.StartsWith('\\')) return true;
            if (entryName.Contains('\\')) return true;
            if (Path.IsPathRooted(entryName)) return true;
            var segments = entryName.Split('/', StringSplitOptions.RemoveEmptyEntries);
            return segments.Any(s => s == "." || s == "..");
        }

        private static async Task<long> CopyBoundedAsync(
            Stream source,
            Stream destination,
            long maxBytes,
            string entryName)
        {
            byte[] buffer = new byte[81920];
            long totalRead = 0;
            int read;
            while ((read = await source.ReadAsync(buffer.AsMemory(0, buffer.Length))) > 0)
            {
                totalRead += read;
                if (totalRead > maxBytes)
                    throw new InvalidOperationException($"Archive entry '{entryName}' exceeds maximum allowed uncompressed size ({maxBytes} bytes).");
                await destination.WriteAsync(buffer.AsMemory(0, read));
            }
            return totalRead;
        }

        private static async Task<byte[]> ReadBoundedBytesAsync(Stream source, long maxBytes, string entryName)
        {
            using var ms = new MemoryStream();
            await CopyBoundedAsync(source, ms, maxBytes, entryName);
            return ms.ToArray();
        }

        private static async Task<(string HexHash, long BytesRead)> ComputeBoundedSha256Async(
            Stream source,
            long maxEntryBytes,
            long remainingArchiveBudget,
            string entryName)
        {
            long limit = Math.Min(maxEntryBytes, remainingArchiveBudget);
            using var hasher = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
            byte[] buffer = new byte[81920];
            long totalRead = 0;
            int read;
            while ((read = await source.ReadAsync(buffer.AsMemory(0, buffer.Length))) > 0)
            {
                totalRead += read;
                if (totalRead > limit)
                    throw new InvalidOperationException($"Archive entry '{entryName}' exceeds maximum allowed uncompressed size.");
                hasher.AppendData(buffer, 0, read);
            }
            return (Convert.ToHexStringLower(hasher.GetHashAndReset()), totalRead);
        }

        private async Task<BackupFileDto> CreateRollingZipBackupInternalAsync(int? companyId, string username, bool isPreRestore)
        {
            var connBuilder = ParseConnectionString();
            string pgDumpPath = LocatePostgresTool("pg_dump");
            string pgDumpVersion = await ValidatePgDumpCompatibilityAsync(pgDumpPath, connBuilder);

            DateTime utcNow = DateTime.UtcNow;
            DateTime istNow = TimeZoneInfo.ConvertTimeFromUtc(utcNow, ResolveIstTimeZone());

            string safeCompanyCode = await ResolveSafeCompanyCodeAsync(companyId);
            string yyyy = istNow.ToString("yyyy", CultureInfo.InvariantCulture);
            string mm = istNow.ToString("MM", CultureInfo.InvariantCulture);
            string dd = istNow.ToString("dd", CultureInfo.InvariantCulture);

            string relativePath = isPreRestore
                ? $"{safeCompanyCode}/PreRestore/{safeCompanyCode}-PreRestore-{istNow:yyyyMMdd_HHmmss}_{Guid.NewGuid().ToString("N")[..6]}.zip"
                : $"{safeCompanyCode}/{yyyy}/{mm}/{safeCompanyCode}-{dd}.zip";

            string targetFullPath = ValidateAndResolvePath(relativePath);
            string targetDir = Path.GetDirectoryName(targetFullPath)
                ?? throw new InvalidOperationException("Failed to resolve backup target directory.");
            Directory.CreateDirectory(targetDir);

            string tmpZipPath = $"{targetFullPath}.{Guid.NewGuid():N}.tmp";
            string stagingDir = Path.Combine(Path.GetTempPath(), $"cb_dump_{Guid.NewGuid():N}");
            Directory.CreateDirectory(stagingDir);
            string stagingDumpPath = Path.Combine(stagingDir, "database.dump");

            try
            {
                // 1. Create custom-format database dump using direct (unpooled) PostgreSQL connection
                await RunPgDumpCustomAsync(pgDumpPath, connBuilder, stagingDumpPath);

                // 2. Query ONLY lightweight attachment metadata (exclude FileContent bytes from RAM).
                var attachmentsQuery = _context.DocumentAttachments
                    .IgnoreQueryFilters()
                    .AsNoTracking()
                    .Where(a => a.CompanyId == null ||
                                _context.Companies.IgnoreQueryFilters().Any(c => c.Id == a.CompanyId && c.IsActive));
                if (companyId.HasValue && companyId.Value > 0)
                {
                    attachmentsQuery = attachmentsQuery.Where(a => a.CompanyId == companyId.Value);
                }

                var attachmentMeta = await attachmentsQuery
                    .OrderBy(a => a.Id)
                    .Select(a => new
                    {
                        a.Id,
                        a.CompanyId,
                        a.EntityType,
                        a.EntityId,
                        a.FileName,
                        a.StoredFileName,
                        HasDbContent = a.FileContent != null && a.FileContent.Length > 0
                    })
                    .ToListAsync();

                // 3. Stream database.dump + attachments one-by-one into temporary ZIP while computing SHA256SUMS,
                // then write manifest.json after streaming so AttachmentCount reflects actual archived items.
                var checksums = new SortedDictionary<string, string>(StringComparer.Ordinal);
                int exportedCount = 0;
                string manifestCreatedBy = string.IsNullOrWhiteSpace(username) ? "System" : username.Trim();
                await using (var zipStream = new FileStream(tmpZipPath, FileMode.CreateNew, FileAccess.ReadWrite, FileShare.None))
                using (var archive = new ZipArchive(zipStream, ZipArchiveMode.Create, leaveOpen: false))
                {
                    // database.dump
                    checksums["database.dump"] = await AddFileToZipAndHashAsync(archive, "database.dump", stagingDumpPath);

                    // attachments/ streamed per item to avoid unbounded memory usage
                    foreach (var att in attachmentMeta)
                    {
                        string safeEntity = SanitizePathSegment(att.EntityType, "Document");
                        string safeAttFile = SanitizeAttachmentFileName(att.FileName);
                        string entryPath = $"attachments/{att.CompanyId ?? 0}/{safeEntity}/{att.EntityId}/{att.Id}_{safeAttFile}";

                        string? hash = await StreamAttachmentToZipAndHashAsync(
                            archive,
                            entryPath,
                            att.Id,
                            att.StoredFileName,
                            att.HasDbContent);

                        if (hash == null)
                        {
                            _logger.LogWarning("Skipping attachment #{AttachmentId} ({FileName}) during backup because content was not found.", att.Id, att.FileName);
                            continue;
                        }

                        checksums[entryPath] = hash;
                        exportedCount++;
                    }

                    if (exportedCount == 0)
                    {
                        archive.CreateEntry("attachments/");
                    }

                    // Build manifest.json after streaming so AttachmentCount matches exact archived count (zero credentials)
                    string latestMigration = await ResolveLatestMigrationAsync();
                    string appVersion = typeof(DatabaseBackupService).Assembly.GetName().Version?.ToString() ?? "1.1.0";
                    var createdAtIst = new DateTimeOffset(DateTime.SpecifyKind(istNow, DateTimeKind.Unspecified), TimeSpan.FromMinutes(330));

                    var manifest = new BackupManifestDto
                    {
                        Scope = "AllTenants",
                        CreatedAtUtc = utcNow,
                        CreatedAtIst = createdAtIst.ToString("O", CultureInfo.InvariantCulture),
                        AppVersion = appVersion,
                        CompanyCode = safeCompanyCode,
                        CompanyId = companyId,
                        DatabaseName = connBuilder.Database ?? "checkbook_db",
                        PgDumpVersion = pgDumpVersion,
                        AttachmentCount = exportedCount,
                        LatestMigration = latestMigration,
                        CreatedBy = manifestCreatedBy
                    };
                    byte[] manifestBytes = JsonSerializer.SerializeToUtf8Bytes(manifest, ManifestJsonOptions);

                    // manifest.json
                    checksums["manifest.json"] = await AddBytesToZipAndHashAsync(archive, "manifest.json", manifestBytes);

                    // SHA256SUMS.txt
                    var sumsBuilder = new StringBuilder();
                    foreach (var kvp in checksums)
                    {
                        sumsBuilder.Append(kvp.Value).Append("  ").Append(kvp.Key).Append('\n');
                    }
                    byte[] sumsBytes = Utf8NoBom.GetBytes(sumsBuilder.ToString());
                    var sumsEntry = archive.CreateEntry("SHA256SUMS.txt", CompressionLevel.Optimal);
                    await using var sumsStream = sumsEntry.Open();
                    await sumsStream.WriteAsync(sumsBytes);
                }

                // 5. MANDATORY verification before atomic replacement
                var verification = await VerifyZipArchiveInternalAsync(tmpZipPath, relativePath);
                if (!verification.IsValid)
                {
                    throw new InvalidOperationException(
                        $"Newly generated backup archive failed integrity verification: {string.Join("; ", verification.Errors)}");
                }

                // 6. Atomic replace target rolling ZIP file
                File.Move(tmpZipPath, targetFullPath, overwrite: true);

                var info = new FileInfo(targetFullPath);
                _logger.LogInformation(
                    "Created verified rolling ZIP backup {RelativePath} ({SizeBytes} bytes, {AttachmentCount} attachments) for {User}.",
                    relativePath, info.Length, exportedCount, manifestCreatedBy);

                return new BackupFileDto
                {
                    FileName = relativePath,
                    DisplayName = info.Name,
                    RelativePath = relativePath,
                    Format = "zip",
                    CompanyCode = safeCompanyCode,
                    SizeBytes = info.Length,
                    CreatedAtUtc = info.LastWriteTimeUtc
                };
            }
            finally
            {
                TryDeleteFile(tmpZipPath);
                TryDeleteDirectory(stagingDir);
            }
        }

        private async Task<BackupVerificationResultDto> VerifyZipArchiveInternalAsync(string zipPath, string displayRelativePath)
        {
            var errors = new List<string>();
            BackupManifestDto? manifest = null;
            int verifiedCount = 0;

            try
            {
                using var archive = ZipFile.OpenRead(zipPath);
                var entriesByName = new Dictionary<string, ZipArchiveEntry>(StringComparer.Ordinal);
                foreach (var entry in archive.Entries)
                {
                    if (entry.FullName.EndsWith('/') && entry.Length == 0)
                    {
                        if (IsUnsafeArchiveEntryName(entry.FullName.TrimEnd('/')))
                            errors.Add($"Unsafe archive entry path detected: '{entry.FullName}'.");
                        continue;
                    }

                    if (IsUnsafeArchiveEntryName(entry.FullName))
                    {
                        errors.Add($"Unsafe archive entry path detected: '{entry.FullName}'.");
                        continue;
                    }

                    if (!entriesByName.TryAdd(entry.FullName, entry))
                    {
                        errors.Add($"Duplicate ZIP entry detected: '{entry.FullName}'.");
                    }
                }

                if (!entriesByName.ContainsKey("database.dump"))
                    errors.Add("Missing required entry 'database.dump'.");
                if (!entriesByName.ContainsKey("manifest.json"))
                    errors.Add("Missing required entry 'manifest.json'.");
                if (!entriesByName.TryGetValue("SHA256SUMS.txt", out var sumsEntry))
                {
                    errors.Add("Missing required entry 'SHA256SUMS.txt'.");
                }
                else
                {
                    string sumsText;
                    long totalUncompressedBytes = 0;
                    await using (var s = sumsEntry.Open())
                    {
                        var sumsBytes = await ReadBoundedBytesAsync(s, MaxMetadataEntryBytes, "SHA256SUMS.txt");
                        totalUncompressedBytes += sumsBytes.Length;
                        sumsText = Utf8NoBom.GetString(sumsBytes);
                    }

                    var expectedHashes = new Dictionary<string, string>(StringComparer.Ordinal);
                    var lines = sumsText.Split('\n', StringSplitOptions.RemoveEmptyEntries);
                    foreach (var rawLine in lines)
                    {
                        var line = rawLine.TrimEnd('\r');
                        if (string.IsNullOrWhiteSpace(line)) continue;

                        var match = Regex.Match(line, @"^([a-fA-F0-9]{64})\s+(.+)$");
                        if (!match.Success)
                        {
                            errors.Add($"Malformed SHA256SUMS.txt entry: '{line}'.");
                            continue;
                        }

                        string expectedHex = match.Groups[1].Value.ToLowerInvariant();
                        string entryName = match.Groups[2].Value;
                        if (!expectedHashes.TryAdd(entryName, expectedHex))
                        {
                            errors.Add($"Duplicate checksum entry '{entryName}' in SHA256SUMS.txt.");
                        }
                    }

                    foreach (var fileKey in entriesByName.Keys)
                    {
                        if (fileKey == "SHA256SUMS.txt") continue;
                        if (!expectedHashes.ContainsKey(fileKey))
                        {
                            errors.Add($"Archive entry '{fileKey}' is not covered by SHA256SUMS.txt.");
                        }
                    }

                    foreach (var (entryName, expectedHex) in expectedHashes)
                    {
                        if (!entriesByName.TryGetValue(entryName, out var entry))
                        {
                            errors.Add($"Checksum entry '{entryName}' is missing from archive.");
                            continue;
                        }

                        long maxEntryCap = entryName == "manifest.json" ? MaxMetadataEntryBytes : MaxDumpEntryBytes;
                        long remainingBudget = Math.Max(0L, MaxTotalArchiveBytes - totalUncompressedBytes);
                        await using var entryStream = entry.Open();
                        var (actualHex, bytesRead) = await ComputeBoundedSha256Async(entryStream, maxEntryCap, remainingBudget, entryName);
                        totalUncompressedBytes += bytesRead;

                        if (!string.Equals(actualHex, expectedHex, StringComparison.OrdinalIgnoreCase))
                        {
                            errors.Add($"SHA-256 mismatch for '{entryName}'.");
                        }
                        else
                        {
                            verifiedCount++;
                        }
                    }
                }

                if (entriesByName.TryGetValue("database.dump", out var dumpEntry) && dumpEntry.Length == 0)
                {
                    errors.Add("'database.dump' is empty.");
                }

                if (entriesByName.TryGetValue("manifest.json", out var manifestEntry))
                {
                    try
                    {
                        await using var ms = manifestEntry.Open();
                        var manifestBytes = await ReadBoundedBytesAsync(ms, MaxMetadataEntryBytes, "manifest.json");
                        manifest = JsonSerializer.Deserialize<BackupManifestDto>(manifestBytes, ManifestJsonOptions);
                        if (manifest == null)
                        {
                            errors.Add("'manifest.json' deserialized to null.");
                        }
                    }
                    catch (Exception ex)
                    {
                        errors.Add($"Invalid 'manifest.json': {ex.Message}");
                    }
                }
            }
            catch (InvalidDataException)
            {
                errors.Add("Archive is corrupted or not a valid ZIP file.");
            }
            catch (Exception ex)
            {
                errors.Add($"Verification failed: {ex.Message}");
            }

            bool isValid = errors.Count == 0;
            return new BackupVerificationResultDto
            {
                IsValid = isValid,
                FileName = displayRelativePath,
                HasChecksums = true,
                VerifiedFilesCount = verifiedCount,
                Message = isValid
                    ? $"Verified {verifiedCount} archive file(s) against SHA256SUMS.txt."
                    : $"Integrity check failed: {string.Join(" ", errors)}",
                Errors = errors,
                Manifest = manifest
            };
        }

        private Task<int> PruneExpiredBackupsInternalAsync(int? retentionDaysOverride)
        {
            if (!Directory.Exists(_backupDirectory))
            {
                return Task.FromResult(0);
            }

            int configuredDays = retentionDaysOverride
                ?? _configuration.GetValue<int?>("Backup:RetentionDays")
                ?? DefaultRetentionDays;
            int retentionDays = Math.Max(1, configuredDays);
            DateTime cutoffUtc = DateTime.UtcNow.AddDays(-retentionDays);

            int deletedCount = 0;
            var baseDir = new DirectoryInfo(_backupDirectory);
            foreach (var file in baseDir.GetFiles("*.zip", SearchOption.AllDirectories))
            {
                if (file.LastWriteTimeUtc < cutoffUtc)
                {
                    try
                    {
                        file.Delete();
                        deletedCount++;
                    }
                    catch (Exception ex)
                    {
                        _logger.LogWarning(ex, "Failed to prune expired backup {FileName}.", file.Name);
                    }
                }
            }

            PruneEmptySubdirectories(baseDir);

            if (deletedCount > 0)
            {
                _logger.LogInformation("Pruned {DeletedCount} expired rolling backup(s) older than {RetentionDays} days.", deletedCount, retentionDays);
            }

            return Task.FromResult(deletedCount);
        }

        private static void PruneEmptySubdirectories(DirectoryInfo root)
        {
            foreach (var sub in root.GetDirectories())
            {
                PruneEmptySubdirectories(sub);
                if (!sub.EnumerateFileSystemInfos().Any())
                {
                    try
                    {
                        sub.Delete();
                    }
                    catch
                    {
                        // Ignore cleanup failure
                    }
                }
            }
        }

        private async Task<string?> StreamAttachmentToZipAndHashAsync(
            ZipArchive archive,
            string entryPath,
            int attachmentId,
            string? storedFileName,
            bool hasDbContent)
        {
            if (hasDbContent)
            {
                bool isNpgsql = _context.Database.ProviderName?.Contains("Npgsql", StringComparison.OrdinalIgnoreCase) == true;
                if (isNpgsql)
                {
                    var connBuilder = ParseConnectionString();
                    await using var conn = new NpgsqlConnection(connBuilder.ConnectionString);
                    await conn.OpenAsync();
                    await using var cmd = new NpgsqlCommand(
                        "SELECT \"FileContent\" FROM \"DocumentAttachments\" WHERE \"Id\" = @id",
                        conn);
                    cmd.Parameters.AddWithValue("id", attachmentId);
                    await using var reader = await cmd.ExecuteReaderAsync(System.Data.CommandBehavior.SequentialAccess);
                    if (!await reader.ReadAsync() || await reader.IsDBNullAsync(0))
                        return null;

                    await using var src = reader.GetStream(0);
                    return await AddStreamToZipAndHashAsync(archive, entryPath, src);
                }

                byte[]? content = await _context.DocumentAttachments
                    .IgnoreQueryFilters()
                    .AsNoTracking()
                    .Where(a => a.Id == attachmentId)
                    .Select(a => a.FileContent)
                    .FirstOrDefaultAsync();

                if (content == null || content.Length == 0)
                    return null;

                return await AddBytesToZipAndHashAsync(archive, entryPath, content);
            }

            if (string.IsNullOrWhiteSpace(storedFileName) ||
                storedFileName.Contains("..", StringComparison.Ordinal) ||
                storedFileName.IndexOfAny(new[] { '/', '\\' }) >= 0)
            {
                return null;
            }

            string candidate = Path.GetFullPath(Path.Combine(_uploadsAttachmentsDir, storedFileName));
            string baseWithSep = _uploadsAttachmentsDir.EndsWith(Path.DirectorySeparatorChar)
                ? _uploadsAttachmentsDir
                : _uploadsAttachmentsDir + Path.DirectorySeparatorChar;

            if (!candidate.StartsWith(baseWithSep, StringComparison.OrdinalIgnoreCase) || !File.Exists(candidate))
            {
                return null;
            }

            return await AddFileToZipAndHashAsync(archive, entryPath, candidate);
        }

        private static async Task<string> AddFileToZipAndHashAsync(ZipArchive archive, string entryName, string sourceFilePath)
        {
            await using var src = new FileStream(sourceFilePath, FileMode.Open, FileAccess.Read, FileShare.Read);
            return await AddStreamToZipAndHashAsync(archive, entryName, src);
        }

        private static async Task<string> AddStreamToZipAndHashAsync(ZipArchive archive, string entryName, Stream src)
        {
            var entry = archive.CreateEntry(entryName, CompressionLevel.Optimal);
            using var hasher = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
            await using var dst = entry.Open();

            byte[] buffer = new byte[81920];
            int read;
            while ((read = await src.ReadAsync(buffer)) > 0)
            {
                hasher.AppendData(buffer, 0, read);
                await dst.WriteAsync(buffer.AsMemory(0, read));
            }

            return Convert.ToHexStringLower(hasher.GetHashAndReset());
        }

        private static async Task<string> AddBytesToZipAndHashAsync(ZipArchive archive, string entryName, byte[] data)
        {
            var entry = archive.CreateEntry(entryName, CompressionLevel.Optimal);
            await using var dst = entry.Open();
            await dst.WriteAsync(data);
            return Convert.ToHexStringLower(SHA256.HashData(data));
        }
    }
}
