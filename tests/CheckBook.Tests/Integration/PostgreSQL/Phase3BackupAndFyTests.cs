using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Security.Claims;
using System.Text;
using System.Text.Json;
using System.Threading.Tasks;
using CheckBook.API.Controllers.Administration;
using CheckBook.Application.Administration.DTOs;
using CheckBook.Domain.Accounting;
using CheckBook.Domain.Common;
using CheckBook.Domain.Masters;
using CheckBook.Infrastructure.Administration.Services;
using CheckBook.Infrastructure.Masters.Services;
using CheckBook.Infrastructure.Persistence;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;
using Npgsql;
using Xunit;

namespace CheckBook.Tests.Integration.PostgreSQL
{
    [Trait("Category", "Integration")]
    [Trait("Category", "PostgreSQL")]
    public class Phase3BackupAndFyTests : PostgreSQLIntegrationTestBase
    {
        private DatabaseBackupService CreateBackupService(
            ApplicationDbContext db,
            string backupDir,
            Dictionary<string, string?>? extraConfig = null)
        {
            var settings = new Dictionary<string, string?>
            {
                ["ConnectionStrings:DefaultConnection"] = _connectionString,
                ["Backup:Directory"] = backupDir
            };
            if (extraConfig != null)
            {
                foreach (var kv in extraConfig)
                {
                    settings[kv.Key] = kv.Value;
                }
            }

            var config = new ConfigurationBuilder()
                .AddInMemoryCollection(settings)
                .Build();

            return new DatabaseBackupService(
                db,
                config,
                NullLogger<DatabaseBackupService>.Instance,
                backupDir);
        }

        private static ClaimsPrincipal BuildPrincipal(int companyId, string role = Roles.SuperAdmin, string username = "tester")
        {
            var claims = new[]
            {
                new Claim(ClaimTypes.NameIdentifier, "1"),
                new Claim(ClaimTypes.Name, username),
                new Claim(ClaimTypes.Role, role),
                new Claim("CompanyId", companyId.ToString())
            };
            return new ClaimsPrincipal(new ClaimsIdentity(claims, "TestAuth"));
        }

        [Fact]
        public async Task DatabaseBackupService_RejectsPathTraversal_AndListsZipSqlAndBackupFilesRecursively()
        {
            var tempDir = Path.Combine(Path.GetTempPath(), $"cb_backup_unit_{Guid.NewGuid():N}");
            Directory.CreateDirectory(tempDir);
            try
            {
                var ctx = CreateExecutionContext(1);
                using var db = GetDbContext(ctx);
                var svc = CreateBackupService(db, tempDir);

                Assert.Throws<ArgumentException>(() => svc.ValidateAndResolvePath("../secret.sql"));
                Assert.Throws<ArgumentException>(() => svc.ValidateAndResolvePath("..\\secret.sql"));
                Assert.Throws<ArgumentException>(() => svc.ValidateAndResolvePath("sub/file.sql"));
                Assert.Throws<ArgumentException>(() => svc.ValidateAndResolvePath("ALL/../../evil.zip"));
                Assert.Throws<ArgumentException>(() => svc.ValidateAndResolvePath("/etc/passwd.zip"));
                Assert.Throws<ArgumentException>(() => svc.ValidateAndResolvePath("C:\\evil.zip"));
                Assert.Throws<ArgumentException>(() => svc.ValidateAndResolvePath("malware.exe"));
                Assert.Throws<ArgumentException>(() => svc.ValidateAndResolvePath(""));

                var nestedZipDir = Path.Combine(tempDir, "ALL", "2026", "12");
                Directory.CreateDirectory(nestedZipDir);
                await File.WriteAllBytesAsync(Path.Combine(nestedZipDir, "ALL-05.zip"), new byte[] { 0x50, 0x4B });
                await File.WriteAllTextAsync(Path.Combine(tempDir, "valid_a.sql"), "-- sql");
                await File.WriteAllTextAsync(Path.Combine(tempDir, "valid_b.backup"), "backup");
                await File.WriteAllTextAsync(Path.Combine(tempDir, "ignored.txt"), "text");
                await File.WriteAllTextAsync(Path.Combine(nestedZipDir, "ALL-05.zip.tmp"), "partial");

                var listed = await svc.ListBackupsAsync();
                Assert.Equal(3, listed.Count);
                Assert.Contains(listed, f => f.FileName == "ALL/2026/12/ALL-05.zip" && f.Format == "zip" && f.CompanyCode == "ALL");
                Assert.Contains(listed, f => f.FileName == "valid_a.sql" && f.Format == "sql");
                Assert.Contains(listed, f => f.FileName == "valid_b.backup" && f.Format == "backup");
                Assert.DoesNotContain(listed, f => f.FileName.Contains("ignored.txt"));
                Assert.DoesNotContain(listed, f => f.FileName.EndsWith(".tmp"));

                var controller = new BackupController(svc)
                {
                    ControllerContext = new ControllerContext
                    {
                        HttpContext = new DefaultHttpContext { User = BuildPrincipal(1) }
                    }
                };
                Assert.IsType<BadRequestObjectResult>(await controller.DownloadBackup("evil.exe"));
                Assert.IsType<NotFoundObjectResult>(await controller.DownloadBackup("missing.sql"));
                Assert.IsType<NotFoundObjectResult>(await controller.DownloadBackupByQuery("ALL/2026/12/MISSING.zip"));
                var restoreRes = await controller.RestoreBackup(
                    new BackupRestoreRequestDto { FileName = "valid_a.sql", ConfirmOverwrite = false });
                Assert.IsType<BadRequestObjectResult>(restoreRes.Result);
            }
            finally
            {
                if (Directory.Exists(tempDir))
                    Directory.Delete(tempDir, recursive: true);
            }
        }

        [Fact]
        public async Task DatabaseBackupService_CreatesVerifiedRollingZipWithAttachmentsManifestAndChecksums_StrictlyFromTestDatabase()
        {
            var builder = new NpgsqlConnectionStringBuilder(_connectionString);
            Assert.EndsWith("_Test", builder.Database ?? "", StringComparison.OrdinalIgnoreCase);

            int companyId = GenerateUniqueCompanyId();
            string companyCode = $"ME{companyId % 100000}";
            byte[] attachmentPayload = Encoding.UTF8.GetBytes("%PDF-1.4\n%Test Attachment Payload\n");

            var ctx = CreateExecutionContext(companyId);
            using var db = GetDbContext(ctx);
            db.Companies.Add(new Company
            {
                Id = companyId,
                CompanyName = $"Backup Test Co {companyId}",
                CompanyCode = companyCode,
                StateCode = "24",
                IsActive = true
            });
            await db.SaveChangesAsync();

            db.DocumentAttachments.Add(new DocumentAttachment
            {
                CompanyId = companyId,
                EntityType = "Invoice",
                EntityId = 42,
                FileName = "sample_invoice.pdf",
                StoredFileName = $"{Guid.NewGuid():N}.pdf",
                ContentType = "application/pdf",
                SizeBytes = attachmentPayload.LongLength,
                FileContent = attachmentPayload,
                UploadedBy = "backup-tester",
                UploadedAtUtc = DateTime.UtcNow
            });
            await db.SaveChangesAsync();

            var tempDir = Path.Combine(Path.GetTempPath(), $"cb_backup_live_{Guid.NewGuid():N}");
            Directory.CreateDirectory(tempDir);
            try
            {
                var svc = CreateBackupService(db, tempDir);

                var created = await svc.CreateBackupAsync(companyId, "backup-tester");
                DateTime istNow = TimeZoneInfo.ConvertTimeFromUtc(DateTime.UtcNow, DatabaseBackupService.ResolveIstTimeZone());
                string expectedRel = $"{companyCode}/{istNow:yyyy}/{istNow:MM}/{companyCode}-{istNow:dd}.zip";
                Assert.Equal(expectedRel, created.FileName);
                Assert.Equal("zip", created.Format);
                Assert.Equal(companyCode, created.CompanyCode);
                Assert.True(created.SizeBytes > 0);

                string fullZipPath = svc.ValidateAndResolvePath(created.FileName);
                Assert.True(File.Exists(fullZipPath));
                Assert.Empty(Directory.GetFiles(tempDir, "*.tmp", SearchOption.AllDirectories));

                // Inspect archive contents directly
                using (var archive = ZipFile.OpenRead(fullZipPath))
                {
                    var dumpEntry = archive.GetEntry("database.dump");
                    Assert.NotNull(dumpEntry);
                    Assert.True(dumpEntry!.Length > 16);
                    await using (var dumpStream = dumpEntry.Open())
                    {
                        byte[] header = new byte[5];
                        int read = await dumpStream.ReadAsync(header);
                        Assert.Equal(5, read);
                        Assert.Equal("PGDMP", Encoding.ASCII.GetString(header));
                    }

                    var manifestEntry = archive.GetEntry("manifest.json");
                    Assert.NotNull(manifestEntry);
                    await using (var ms = manifestEntry!.Open())
                    {
                        var manifest = await JsonSerializer.DeserializeAsync<BackupManifestDto>(ms, new JsonSerializerOptions { PropertyNameCaseInsensitive = true });
                        Assert.NotNull(manifest);
                        Assert.Equal(companyCode, manifest!.CompanyCode);
                        Assert.Equal(companyId, manifest.CompanyId);
                        Assert.Equal(builder.Database, manifest.DatabaseName);
                        Assert.False(string.IsNullOrWhiteSpace(manifest.CreatedAtIst));
                        Assert.False(string.IsNullOrWhiteSpace(manifest.PgDumpVersion));
                        Assert.Equal(1, manifest.AttachmentCount);
                        Assert.Equal("backup-tester", manifest.CreatedBy);
                        Assert.DoesNotContain("Password", await new StreamReader(archive.GetEntry("manifest.json")!.Open()).ReadToEndAsync(), StringComparison.OrdinalIgnoreCase);
                    }

                    var attachmentEntry = archive.Entries.FirstOrDefault(e =>
                        e.FullName.StartsWith($"attachments/{companyId}/Invoice/42/", StringComparison.Ordinal) &&
                        e.FullName.EndsWith("_sample_invoice.pdf", StringComparison.Ordinal));
                    Assert.NotNull(attachmentEntry);
                    await using (var attStream = attachmentEntry!.Open())
                    using (var attMs = new MemoryStream())
                    {
                        await attStream.CopyToAsync(attMs);
                        Assert.Equal(attachmentPayload, attMs.ToArray());
                    }

                    var sumsEntry = archive.GetEntry("SHA256SUMS.txt");
                    Assert.NotNull(sumsEntry);
                    string sumsContent = await new StreamReader(sumsEntry!.Open()).ReadToEndAsync();
                    Assert.Contains("database.dump", sumsContent);
                    Assert.Contains("manifest.json", sumsContent);
                    Assert.Contains(attachmentEntry.FullName, sumsContent);
                }

                // Download & Verify PASS
                var (content, resolvedName, contentType) = await svc.GetBackupFileAsync(created.FileName);
                Assert.Equal(Path.GetFileName(expectedRel), resolvedName);
                Assert.Equal("application/zip", contentType);
                Assert.Equal(created.SizeBytes, content.Length);

                var verifyPass = await svc.VerifyBackupAsync(created.FileName);
                Assert.True(verifyPass.IsValid);
                Assert.True(verifyPass.HasChecksums);
                Assert.Equal(3, verifyPass.VerifiedFilesCount);
                Assert.Empty(verifyPass.Errors);

                // Atomic overwrite on second run leaves 0 .tmp files
                var second = await svc.CreateBackupAsync(companyId, "backup-tester-2");
                Assert.Equal(expectedRel, second.FileName);
                Assert.Empty(Directory.GetFiles(tempDir, "*.tmp", SearchOption.AllDirectories));

                // Tamper test: modify manifest.json inside a copied ZIP -> Verify MUST fail and Restore MUST reject before pg_restore
                string tamperedRel = $"{companyCode}/{istNow:yyyy}/{istNow:MM}/TAMPERED.zip";
                string tamperedPath = svc.ValidateAndResolvePath(tamperedRel);
                File.Copy(fullZipPath, tamperedPath, overwrite: true);
                using (var editZip = ZipFile.Open(tamperedPath, ZipArchiveMode.Update))
                {
                    var entry = editZip.GetEntry("manifest.json")!;
                    await using var s = entry.Open();
                    s.Position = 0;
                    byte[] tamperBytes = Encoding.UTF8.GetBytes("{\"tampered\":true}");
                    await s.WriteAsync(tamperBytes);
                    s.SetLength(tamperBytes.Length);
                }

                var verifyFail = await svc.VerifyBackupAsync(tamperedRel);
                Assert.False(verifyFail.IsValid);
                Assert.Contains(verifyFail.Errors, e => e.Contains("SHA-256 mismatch", StringComparison.OrdinalIgnoreCase));

                await Assert.ThrowsAsync<InvalidOperationException>(() =>
                    svc.RestoreBackupAsync(tamperedRel, confirmOverwrite: true, companyId, "attacker"));

                // Retention pruning test
                string oldRel = $"{companyCode}/2025/01/{companyCode}-01.zip";
                string oldPath = svc.ValidateAndResolvePath(oldRel);
                Directory.CreateDirectory(Path.GetDirectoryName(oldPath)!);
                File.Copy(fullZipPath, oldPath, overwrite: true);
                File.SetLastWriteTimeUtc(oldPath, DateTime.UtcNow.AddDays(-35));

                int pruned = await svc.PruneExpiredBackupsAsync(30);
                Assert.Equal(1, pruned);
                Assert.False(File.Exists(oldPath));
                Assert.True(File.Exists(fullZipPath));

                var auditEntry = await db.AuditLogs
                    .AsNoTracking()
                    .Where(a => a.Action == "Backup Database" && a.EntityType == "DatabaseBackup" && a.Username == "backup-tester")
                    .OrderByDescending(a => a.Timestamp)
                    .FirstOrDefaultAsync();
                Assert.NotNull(auditEntry);
            }
            finally
            {
                if (Directory.Exists(tempDir))
                    Directory.Delete(tempDir, recursive: true);
            }
        }

        [Fact]
        public async Task BackupController_MissingPgDump_ReturnsServiceUnavailableWithActionableMessage()
        {
            var tempDir = Path.Combine(Path.GetTempPath(), $"cb_missing_pg_{Guid.NewGuid():N}");
            var emptyBinDir = Path.Combine(tempDir, "empty_bin");
            Directory.CreateDirectory(emptyBinDir);
            try
            {
                var ctx = CreateExecutionContext(1);
                using var db = GetDbContext(ctx);
                var svc = CreateBackupService(db, tempDir, new Dictionary<string, string?>
                {
                    ["Backup:PostgresBinDirectory"] = emptyBinDir
                });

                var controller = new BackupController(svc)
                {
                    ControllerContext = new ControllerContext
                    {
                        HttpContext = new DefaultHttpContext { User = BuildPrincipal(1) }
                    }
                };

                var result = await controller.CreateBackup();
                var objResult = Assert.IsType<ObjectResult>(result.Result);
                Assert.Equal(StatusCodes.Status503ServiceUnavailable, objResult.StatusCode);
                string serialized = JsonSerializer.Serialize(objResult.Value);
                Assert.Contains("PG_TOOL_UNAVAILABLE", serialized);
                Assert.Contains("postgresql-client-16", serialized);
            }
            finally
            {
                if (Directory.Exists(tempDir))
                    Directory.Delete(tempDir, recursive: true);
            }
        }

        [Fact]
        public async Task FinancialYearController_LockPeriod_AndCloseWithCarryForward_UpdatesDbCleanly()
        {
            var rnd = new Random(Guid.NewGuid().GetHashCode());
            int companyId = rnd.Next(1000000, 9999999);
            var ctx = CreateExecutionContext(companyId);
            using var db = GetDbContext(ctx);

            db.Companies.Add(new Company
            {
                Id = companyId,
                CompanyName = $"FY Co {companyId}",
                CompanyCode = $"FY{companyId}",
                StateCode = "24",
                IsActive = true
            });

            var fy1 = new FinancialYear
            {
                CompanyId = companyId,
                YearName = "Apr 2026 - Mar 2027",
                StartDate = new DateTime(2026, 4, 1, 0, 0, 0, DateTimeKind.Utc),
                EndDate = new DateTime(2027, 3, 31, 0, 0, 0, DateTimeKind.Utc),
                IsCurrent = true,
                IsClosed = false
            };
            var fy2 = new FinancialYear
            {
                CompanyId = companyId,
                YearName = "Apr 2027 - Mar 2028",
                StartDate = new DateTime(2027, 4, 1, 0, 0, 0, DateTimeKind.Utc),
                EndDate = new DateTime(2028, 3, 31, 0, 0, 0, DateTimeKind.Utc),
                IsCurrent = false,
                IsClosed = false
            };
            db.FinancialYears.AddRange(fy1, fy2);

            var cashAcc = new Account { CompanyId = companyId, AccountCode = "AST001", AccountName = "Cash in Hand", AccountGroup = "Current Assets", IsSystem = true, IsActive = true };
            var salesAcc = new Account { CompanyId = companyId, AccountCode = "INC001", AccountName = "Sales", AccountGroup = "Direct Incomes", IsSystem = true, IsActive = true };
            var eqAcc = new Account { CompanyId = companyId, AccountCode = "EQT003", AccountName = "Retained Earnings", AccountGroup = "Equity", IsSystem = true, IsActive = true };
            db.Accounts.AddRange(cashAcc, salesAcc, eqAcc);
            await db.SaveChangesAsync();

            db.Journals.Add(new Journal
            {
                CompanyId = companyId,
                FinancialYearId = fy1.Id,
                VoucherDate = new DateTime(2026, 5, 10, 0, 0, 0, DateTimeKind.Utc),
                VoucherType = "Receipt",
                VoucherNo = "RCP-FY-1",
                Status = JournalStatus.Posted,
                CreatedBy = "tester",
                Lines = new List<JournalLine>
                {
                    new() { CompanyId = companyId, AccountId = cashAcc.Id, Debit = 5000m, Credit = 0m },
                    new() { CompanyId = companyId, AccountId = salesAcc.Id, Debit = 0m, Credit = 5000m }
                }
            });
            await db.SaveChangesAsync();

            var adminSvc = new FinancialYearAdminService(db);
            var controller = new FinancialYearController(adminSvc)
            {
                ControllerContext = new ControllerContext
                {
                    HttpContext = new DefaultHttpContext { User = BuildPrincipal(companyId, Roles.Admin, "fy-admin") }
                }
            };

            var lockDate = new DateTime(2026, 12, 31, 0, 0, 0, DateTimeKind.Utc);
            var lockRes = await controller.UpdateLastLockedDate(fy1.Id, lockDate);
            Assert.IsType<OkObjectResult>(lockRes);

            var fyAfterLock = await db.FinancialYears.AsNoTracking().FirstAsync(f => f.Id == fy1.Id);
            Assert.Equal(lockDate, fyAfterLock.LastLockedDate);

            var closeRes = await controller.CloseFinancialYear(fy1.Id, fy2.Id);
            Assert.IsType<OkObjectResult>(closeRes);

            var fyAfterClose = await db.FinancialYears.AsNoTracking().FirstAsync(f => f.Id == fy1.Id);
            Assert.True(fyAfterClose.IsClosed);

            var openingJournal = await db.Journals
                .Include(j => j.Lines)
                .AsNoTracking()
                .FirstOrDefaultAsync(j => j.CompanyId == companyId && j.FinancialYearId == fy2.Id && j.IsOpening);
            Assert.NotNull(openingJournal);
            Assert.Contains(openingJournal!.Lines!, l => l.AccountId == cashAcc.Id && l.Debit == 5000m);
            Assert.Contains(openingJournal.Lines!, l => l.AccountId == eqAcc.Id && l.Credit == 5000m);
        }
    }
}
