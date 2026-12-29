using CheckBook.API.Controllers.Administration;
using CheckBook.Application.Administration.DTOs;
using CheckBook.Application.Administration.Interfaces;
using CheckBook.Application.Common.Interfaces;
using CheckBook.Domain.Administration;
using CheckBook.Domain.Common;
using CheckBook.Domain.Common.Exceptions;
using CheckBook.Infrastructure.Administration.Services;
using CheckBook.Infrastructure.Persistence;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Xunit;

namespace CheckBook.Tests.Unit
{
    public class V16ACloudBackupTests
    {
        private sealed class StubHttpMessageHandler(Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> handler)
            : HttpMessageHandler
        {
            private readonly Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> _handler = handler;

            protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
                => _handler(request, cancellationToken);
        }

        private static string GenerateBase64Key()
        {
            var bytes = new byte[32];
            RandomNumberGenerator.Fill(bytes);
            return Convert.ToBase64String(bytes);
        }

        private sealed class TestExecutionContext : IExecutionContext
        {
            public int? TenantId { get; private set; }
            public int? ActorId { get; private set; } = 1;
            public ActorType Type { get; private set; } = ActorType.User;
            public string Username { get; private set; } = "superadmin";
            public string Role { get; private set; } = Roles.SuperAdmin;
            public bool IsAuthenticated { get; private set; } = true;

            public void Initialize(int? tenantId, int? actorId, ActorType actorType, string username, string role, bool isAuthenticated)
            {
                TenantId = tenantId;
                ActorId = actorId;
                Type = actorType;
                Username = username;
                Role = role;
                IsAuthenticated = isAuthenticated;
            }
        }

        private static ApplicationDbContext CreateInMemoryDb()
        {
            var options = new DbContextOptionsBuilder<ApplicationDbContext>()
                .UseInMemoryDatabase(Guid.NewGuid().ToString("N"))
                .ConfigureWarnings(w => w.Ignore(InMemoryEventId.TransactionIgnoredWarning))
                .Options;

            return new ApplicationDbContext(options, new TestExecutionContext());
        }

        private static IDataProtectionProvider CreateEphemeralDataProtection()
        {
            var services = new ServiceCollection();
            services.AddDataProtection();
            return services.BuildServiceProvider().GetRequiredService<IDataProtectionProvider>();
        }

        private static IConfiguration BuildCloudConfig(
            string? encryptionKey = null,
            string? cronSecret = null,
            Dictionary<string, string?>? extra = null)
        {
            var dict = new Dictionary<string, string?>
            {
                ["GoogleDrive:ClientId"] = "test-client-id.apps.googleusercontent.com",
                ["GoogleDrive:ClientSecret"] = "test-client-secret",
                ["GoogleDrive:RedirectUri"] = "https://erp.example.com/api/backup/cloud/oauth/callback"
            };

            if (encryptionKey != null)
            {
                dict["Backup:EncryptionKey"] = encryptionKey;
            }
            if (cronSecret != null)
            {
                dict["Backup:CronSecret"] = cronSecret;
            }
            if (extra != null)
            {
                foreach (var kv in extra)
                {
                    dict[kv.Key] = kv.Value;
                }
            }

            return new ConfigurationBuilder().AddInMemoryCollection(dict).Build();
        }

        [Fact]
        public void EfCoreModel_HasZeroPendingModelChanges_AfterV16AGoogleDriveBackupMigration()
        {
            var options = new DbContextOptionsBuilder<ApplicationDbContext>()
                .UseNpgsql("Host=localhost;Database=checkbook_design_test;Username=postgres;Password=postgres")
                .Options;

            using var db = new ApplicationDbContext(options, new TestExecutionContext());

            Assert.False(db.Database.HasPendingModelChanges());
        }

        [Fact]
        public async Task BackupEncryptionService_RoundTripsBytesAndStreams_WithCbkEnc01Envelope()
        {
            var config = BuildCloudConfig(encryptionKey: GenerateBase64Key());
            var svc = new BackupEncryptionService(config);

            Assert.True(svc.IsKeyConfigured());

            byte[] original = Encoding.UTF8.GetBytes("PK\x03\x04dummy-zip-backup-payload-for-checkbook-erp");
            byte[] encrypted = await svc.EncryptAsync(original);

            Assert.True(encrypted.Length == BackupEncryptionService.HeaderSize + original.Length);
            Assert.Equal("CBKENC01", Encoding.ASCII.GetString(encrypted, 0, 8));

            byte[] decrypted = await svc.DecryptAsync(encrypted);
            Assert.Equal(original, decrypted);

            await using var plainStream = new MemoryStream(original);
            byte[] encryptedFromStream = await svc.EncryptAsync(plainStream);
            await using var encStream = new MemoryStream(encryptedFromStream);
            byte[] decryptedFromStream = await svc.DecryptAsync(encStream);
            Assert.Equal(original, decryptedFromStream);
        }

        [Fact]
        public async Task BackupEncryptionService_RejectsTamperedCiphertext_AndWrongKey_AndInvalidMagic()
        {
            string key1 = GenerateBase64Key();
            string key2 = GenerateBase64Key();
            var svc1 = new BackupEncryptionService(BuildCloudConfig(encryptionKey: key1));
            var svc2 = new BackupEncryptionService(BuildCloudConfig(encryptionKey: key2));

            byte[] original = Encoding.UTF8.GetBytes("sensitive-pg-dump-content-v16a");
            byte[] encrypted = await svc1.EncryptAsync(original);

            // Tamper with ciphertext byte
            byte[] tamperedCipher = (byte[])encrypted.Clone();
            tamperedCipher[^1] ^= 0xFF;
            var ex1 = await Assert.ThrowsAsync<BusinessException>(() => svc1.DecryptAsync(tamperedCipher));
            Assert.Equal("BACKUP_DECRYPTION_FAILED", ex1.ErrorCode);

            // Tamper with GCM tag
            byte[] tamperedTag = (byte[])encrypted.Clone();
            tamperedTag[20] ^= 0xAA;
            var ex2 = await Assert.ThrowsAsync<BusinessException>(() => svc1.DecryptAsync(tamperedTag));
            Assert.Equal("BACKUP_DECRYPTION_FAILED", ex2.ErrorCode);

            // Wrong decryption key
            var ex3 = await Assert.ThrowsAsync<BusinessException>(() => svc2.DecryptAsync(encrypted));
            Assert.Equal("BACKUP_DECRYPTION_FAILED", ex3.ErrorCode);

            // Invalid magic header
            byte[] badMagic = (byte[])encrypted.Clone();
            badMagic[0] = (byte)'X';
            var ex4 = await Assert.ThrowsAsync<BusinessException>(() => svc1.DecryptAsync(badMagic));
            Assert.Equal("BACKUP_INVALID_MAGIC", ex4.ErrorCode);
        }

        [Fact]
        public async Task BackupEncryptionService_FailsClosed_WhenKeyIsMissingOrInvalid()
        {
            var missingSvc = new BackupEncryptionService(BuildCloudConfig(encryptionKey: null));
            Assert.False(missingSvc.IsKeyConfigured());
            var exMissing = await Assert.ThrowsAsync<BusinessException>(() => missingSvc.EncryptAsync(new byte[] { 1, 2, 3 }));
            Assert.Equal("BACKUP_ENCRYPTION_KEY_MISSING", exMissing.ErrorCode);

            var shortKey = Convert.ToBase64String(new byte[16]); // 128-bit instead of 256-bit
            var shortSvc = new BackupEncryptionService(BuildCloudConfig(encryptionKey: shortKey));
            Assert.False(shortSvc.IsKeyConfigured());
            var exShort = await Assert.ThrowsAsync<BusinessException>(() => shortSvc.EncryptAsync(new byte[] { 1, 2, 3 }));
            Assert.Equal("BACKUP_ENCRYPTION_KEY_INVALID", exShort.ErrorCode);

            var notBase64Svc = new BackupEncryptionService(BuildCloudConfig(encryptionKey: "not-valid-base64!!!"));
            Assert.False(notBase64Svc.IsKeyConfigured());
            var exFormat = await Assert.ThrowsAsync<BusinessException>(() => notBase64Svc.EncryptAsync(new byte[] { 1, 2, 3 }));
            Assert.Equal("BACKUP_ENCRYPTION_KEY_INVALID", exFormat.ErrorCode);
        }

        [Fact]
        public void SelectFilesToPrune_RetainsLast7Daily_4WeeklyIsoWeeks_12MonthlyYyyyMm_AndPrunesOlder()
        {
            // Construct a dataset spanning 15 months with extra weekly and daily backups:
            // - Months: 2025-10 through 2026-12 (15 distinct YYYY-MM months)
            // - Plus 6 consecutive Mondays in late 2026 (6 distinct ISO weeks)
            // - Plus 10 consecutive days ending 2026-12-08
            var anchor = new DateTime(2026, 12, 8, 18, 15, 0, DateTimeKind.Utc);
            var records = new List<CloudBackupRecord>();
            int id = 1;

            // 10 daily backups: Dec 8 down to Nov 29 (2026)
            for (int d = 0; d < 10; d++)
            {
                records.Add(new CloudBackupRecord
                {
                    Id = id++,
                    FileName = $"daily_{d}.cbk.enc",
                    DriveFileId = $"df_daily_{d}",
                    Status = "Success",
                    CreatedAtUtc = anchor.AddDays(-d)
                });
            }

            // 6 weekly backups on earlier Mondays (weeks before Nov 29)
            // Nov 23, Nov 16, Nov 9, Nov 2, Oct 26, Oct 19 (all in 2026)
            var firstOlderMonday = new DateTime(2026, 11, 23, 18, 15, 0, DateTimeKind.Utc);
            for (int w = 0; w < 6; w++)
            {
                records.Add(new CloudBackupRecord
                {
                    Id = id++,
                    FileName = $"weekly_{w}.cbk.enc",
                    DriveFileId = $"df_weekly_{w}",
                    Status = "Success",
                    CreatedAtUtc = firstOlderMonday.AddDays(-7 * w)
                });
            }

            // 2 extra backups in the same older ISO week (Nov 17 & Nov 18, same ISO week as Nov 16) -> should be pruned
            records.Add(new CloudBackupRecord
            {
                Id = id++,
                FileName = "same_old_week_extra_1.cbk.enc",
                DriveFileId = "df_same_week_1",
                Status = "Success",
                CreatedAtUtc = new DateTime(2026, 11, 17, 18, 15, 0, DateTimeKind.Utc)
            });
            records.Add(new CloudBackupRecord
            {
                Id = id++,
                FileName = "same_old_week_extra_2.cbk.enc",
                DriveFileId = "df_same_week_2",
                Status = "Success",
                CreatedAtUtc = new DateTime(2026, 11, 18, 18, 15, 0, DateTimeKind.Utc)
            });

            // Monthly backups going back 15 months (from 2026-09 back to 2025-10)
            // Already have 2026-12, 2026-11, 2026-10 above (3 months).
            // Add 2026-09 down to 2025-10 (12 more months => total 15 months: 2026-12 .. 2025-10).
            for (int m = 3; m < 15; m++)
            {
                var dt = new DateTime(2026, 12, 15, 18, 15, 0, DateTimeKind.Utc).AddMonths(-m);
                records.Add(new CloudBackupRecord
                {
                    Id = id++,
                    FileName = $"monthly_{dt:yyyy-MM}.cbk.enc",
                    DriveFileId = $"df_monthly_{dt:yyyy-MM}",
                    Status = "Success",
                    CreatedAtUtc = dt
                });
            }

            // Add an already pruned record and a failed record (must be ignored by SelectFilesToPrune)
            records.Add(new CloudBackupRecord { Id = id++, FileName = "already_pruned.cbk.enc", Status = "Pruned", CreatedAtUtc = anchor.AddYears(-3) });
            records.Add(new CloudBackupRecord { Id = id++, FileName = "failed.cbk.enc", Status = "Failed", CreatedAtUtc = anchor.AddYears(-3) });

            var toPrune = CloudBackupService.SelectFilesToPrune(records, dailyRetention: 7, weeklyRetention: 4, monthlyRetention: 12);
            var prunedNames = toPrune.Select(r => r.FileName).ToHashSet();

            // Daily 0..6 (newest 7) must be kept
            for (int d = 0; d < 7; d++)
            {
                Assert.DoesNotContain($"daily_{d}.cbk.enc", prunedNames);
            }

            // Latest 4 ISO weeks are:
            // Week of Dec 8 (daily_0..daily_1), Week of Nov 30 (daily_2..daily_8), Week of Nov 23 (daily_9 & weekly_0), Week of Nov 16 (same_old_week_extra_2 is newest in that ISO week!)
            Assert.DoesNotContain("daily_9.cbk.enc", prunedNames); // representative of Nov 23 ISO week (Nov 29 is Sunday of Nov 23-29 ISO week)
            Assert.DoesNotContain("same_old_week_extra_2.cbk.enc", prunedNames); // newest in Nov 16-22 ISO week
            Assert.Contains("same_old_week_extra_1.cbk.enc", prunedNames);
            Assert.Contains("weekly_1.cbk.enc", prunedNames); // Nov 16 superseded by Nov 18 in same ISO week

            // 12 most recent YYYY-MM months are 2026-12 through 2026-01 (kept); 2025-12, 2025-11, 2025-10 (3 oldest months) are pruned
            Assert.DoesNotContain("monthly_2026-01.cbk.enc", prunedNames);
            Assert.DoesNotContain("monthly_2026-09.cbk.enc", prunedNames);
            Assert.Contains("monthly_2025-12.cbk.enc", prunedNames);
            Assert.Contains("monthly_2025-11.cbk.enc", prunedNames);
            Assert.Contains("monthly_2025-10.cbk.enc", prunedNames);

            // Ignored statuses never appear in prune output
            Assert.DoesNotContain("already_pruned.cbk.enc", prunedNames);
            Assert.DoesNotContain("failed.cbk.enc", prunedNames);
        }

        [Fact]
        public async Task GoogleDriveBackupClient_ParsesQuota_BuildsMinimalScopeUrl_AndUploadsMultipart()
        {
            string? capturedMultipartBody = null;
            string? capturedAuthHeader = null;

            var handler = new StubHttpMessageHandler(async (req, ct) =>
            {
                string url = req.RequestUri!.ToString();
                if (url.StartsWith("https://www.googleapis.com/drive/v3/about", StringComparison.Ordinal))
                {
                    capturedAuthHeader = req.Headers.Authorization?.ToString();
                    var json = JsonSerializer.Serialize(new
                    {
                        user = new { emailAddress = "owner@demotraders.example" },
                        storageQuota = new
                        {
                            limit = "16106127360",
                            usage = "1073741824",
                            usageInDrive = "536870912"
                        }
                    });
                    return new HttpResponseMessage(HttpStatusCode.OK)
                    {
                        Content = new StringContent(json, Encoding.UTF8, "application/json")
                    };
                }

                if (url.StartsWith("https://www.googleapis.com/upload/drive/v3/files", StringComparison.Ordinal))
                {
                    capturedMultipartBody = await req.Content!.ReadAsStringAsync(ct);
                    var json = JsonSerializer.Serialize(new
                    {
                        id = "drive-file-123",
                        name = "CheckBook_2026-12-08_234500.cbk.enc",
                        size = "512"
                    });
                    return new HttpResponseMessage(HttpStatusCode.OK)
                    {
                        Content = new StringContent(json, Encoding.UTF8, "application/json")
                    };
                }

                return new HttpResponseMessage(HttpStatusCode.NotFound);
            });

            var client = new GoogleDriveBackupClient(
                new HttpClient(handler),
                BuildCloudConfig(),
                NullLogger<GoogleDriveBackupClient>.Instance);

            string authUrl = client.BuildAuthorizationUrl("signed-csrf-state");
            Assert.Contains("https://accounts.google.com/o/oauth2/v2/auth?", authUrl);
            Assert.Contains("scope=https%3A%2F%2Fwww.googleapis.com%2Fauth%2Fdrive.file", authUrl);
            Assert.DoesNotContain("userinfo.email", authUrl);
            Assert.Contains("access_type=offline", authUrl);
            Assert.Contains("prompt=consent", authUrl);
            Assert.Contains("state=signed-csrf-state", authUrl);

            var about = await client.GetStorageQuotaAsync("ya29.test-access-token");
            Assert.Equal("Bearer ya29.test-access-token", capturedAuthHeader);
            Assert.Equal("owner@demotraders.example", about.EmailAddress);
            Assert.Equal(16106127360L, about.StorageQuota.LimitBytes);
            Assert.Equal(1073741824L, about.StorageQuota.UsageBytes);
            Assert.Equal(536870912L, about.StorageQuota.UsageInDriveBytes);

            byte[] encryptedPayload = Encoding.ASCII.GetBytes("CBKENC01_ENCRYPTED_PAYLOAD");
            var uploaded = await client.UploadEncryptedFileAsync(
                "ya29.test-access-token",
                "folder-abc",
                "CheckBook_2026-12-08_234500.cbk.enc",
                encryptedPayload);

            Assert.Equal("drive-file-123", uploaded.FileId);
            Assert.Equal(512L, uploaded.SizeBytes);
            Assert.NotNull(capturedMultipartBody);
            Assert.Contains("\"folder-abc\"", capturedMultipartBody);
            Assert.Contains("CBKENC01_ENCRYPTED_PAYLOAD", capturedMultipartBody);
        }

        [Fact]
        public async Task CloudBackupService_UploadsEncryptedBackup_AndTracksFailureAlerts()
        {
            using var db = CreateInMemoryDb();
            var dp = CreateEphemeralDataProtection();
            var protector = dp.CreateProtector(CloudBackupService.RefreshTokenProtectorPurpose);

            db.CloudBackupConfigs.Add(new CloudBackupConfig
            {
                Id = 1,
                IsConnected = true,
                Provider = "GoogleDrive",
                GoogleAccountEmail = "admin@demotraders.example",
                DriveFolderId = "folder-01",
                EncryptedRefreshToken = protector.Protect("1//mock-refresh-token"),
                AutoBackupEnabled = true
            });
            await db.SaveChangesAsync();

            var config = BuildCloudConfig(encryptionKey: GenerateBase64Key());
            var encryptionService = new BackupEncryptionService(config);

            byte[] zipBytes = Encoding.UTF8.GetBytes("PK\x03\x04mock-pg-dump-zip-archive-bytes");
            string expectedSha256 = Convert.ToHexStringLower(SHA256.HashData(zipBytes));

            var mockDbBackup = new Mock<IDatabaseBackupService>();
            mockDbBackup
                .Setup(s => s.CreateBackupAsync(null, It.IsAny<string>()))
                .ReturnsAsync(new BackupFileDto
                {
                    FileName = "ALL/2026/12/ALL-08.zip",
                    SizeBytes = zipBytes.Length
                });
            mockDbBackup
                .Setup(s => s.GetBackupFileAsync("ALL/2026/12/ALL-08.zip"))
                .ReturnsAsync((zipBytes, "ALL-08.zip", "application/zip"));

            bool shouldFailUpload = false;
            byte[]? uploadedBytesCaptured = null;

            var handler = new StubHttpMessageHandler(async (req, ct) =>
            {
                string url = req.RequestUri!.ToString();
                if (url == "https://oauth2.googleapis.com/token")
                {
                    return new HttpResponseMessage(HttpStatusCode.OK)
                    {
                        Content = new StringContent("{\"access_token\":\"ya29.fresh\",\"expires_in\":3600}", Encoding.UTF8, "application/json")
                    };
                }

                if (url.StartsWith("https://www.googleapis.com/upload/drive/v3/files", StringComparison.Ordinal))
                {
                    if (shouldFailUpload)
                    {
                        return new HttpResponseMessage(HttpStatusCode.InternalServerError)
                        {
                            Content = new StringContent("{\"error\":{\"message\":\"Drive quota exceeded\"}}", Encoding.UTF8, "application/json")
                        };
                    }

                    // Extract the binary part after CBKENC01 header from multipart payload
                    byte[] rawBody = await req.Content!.ReadAsByteArrayAsync(ct);
                    byte[] magic = Encoding.ASCII.GetBytes("CBKENC01");
                    int idx = rawBody.AsSpan().IndexOf(magic);
                    Assert.True(idx >= 0);
                    int endLen = BackupEncryptionService.HeaderSize + zipBytes.Length;
                    uploadedBytesCaptured = rawBody.AsSpan(idx, endLen).ToArray();

                    return new HttpResponseMessage(HttpStatusCode.OK)
                    {
                        Content = new StringContent("{\"id\":\"drv-999\",\"name\":\"CheckBook_test.cbk.enc\",\"size\":\"" + endLen + "\"}", Encoding.UTF8, "application/json")
                    };
                }

                return new HttpResponseMessage(HttpStatusCode.NotFound);
            });

            var driveClient = new GoogleDriveBackupClient(
                new HttpClient(handler),
                config,
                NullLogger<GoogleDriveBackupClient>.Instance);

            var cloudService = new CloudBackupService(
                db,
                mockDbBackup.Object,
                encryptionService,
                driveClient,
                dp,
                NullLogger<CloudBackupService>.Instance);

            // 1. Success run
            var successRecord = await cloudService.RunBackupAsync("Manual", "superadmin");
            Assert.Equal("Success", successRecord.Status);
            Assert.Equal("drv-999", successRecord.DriveFileId);
            Assert.Equal(expectedSha256, successRecord.Sha256Hash);
            Assert.NotNull(uploadedBytesCaptured);
            Assert.Equal(zipBytes, await encryptionService.DecryptAsync(uploadedBytesCaptured!));

            var cfgAfterSuccess = await db.CloudBackupConfigs.AsNoTracking().FirstAsync(c => c.Id == 1);
            Assert.Equal("Success", cfgAfterSuccess.LastRunStatus);
            Assert.Equal(0, cfgAfterSuccess.ConsecutiveFailures);
            Assert.Null(cfgAfterSuccess.LastErrorMessage);

            // 2. Failure alert run
            shouldFailUpload = true;
            var failEx = await Assert.ThrowsAsync<BusinessException>(() => cloudService.RunBackupAsync("Scheduled", "NightlyScheduler"));
            Assert.Equal("GOOGLE_DRIVE_API_ERROR", failEx.ErrorCode);

            var cfgAfterFail = await db.CloudBackupConfigs.AsNoTracking().FirstAsync(c => c.Id == 1);
            Assert.Equal("Failed", cfgAfterFail.LastRunStatus);
            Assert.Equal(1, cfgAfterFail.ConsecutiveFailures);
            Assert.Contains("Drive quota exceeded", cfgAfterFail.LastErrorMessage);

            var history = await cloudService.GetHistoryAsync();
            Assert.Equal(2, history.Count);
            Assert.Equal("Failed", history[0].Status);
            Assert.Equal("Success", history[1].Status);
            Assert.Contains(db.AuditLogs, a => a.Action == "Cloud Backup Uploaded" && a.EntityType == "CloudBackup");
            Assert.Contains(db.AuditLogs, a => a.Action == "Cloud Backup Failed" && a.EntityType == "CloudBackup");
        }

        [Fact]
        public async Task CloudBackupService_OAuthFlow_ValidatesCsrfState_AndProtectsRefreshTokenAtRest()
        {
            using var db = CreateInMemoryDb();
            var dp = CreateEphemeralDataProtection();
            var config = BuildCloudConfig(encryptionKey: GenerateBase64Key());

            var handler = new StubHttpMessageHandler((req, _) =>
            {
                string url = req.RequestUri!.ToString();
                if (url == "https://oauth2.googleapis.com/token")
                {
                    return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
                    {
                        Content = new StringContent(
                            "{\"access_token\":\"ya29.oauth-access\",\"refresh_token\":\"1//super-secret-refresh-token\",\"expires_in\":3600}",
                            Encoding.UTF8,
                            "application/json")
                    });
                }

                if (url.StartsWith("https://www.googleapis.com/drive/v3/about", StringComparison.Ordinal))
                {
                    return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
                    {
                        Content = new StringContent(
                            "{\"user\":{\"emailAddress\":\"ca@demotraders.example\"},\"storageQuota\":{\"limit\":\"16106127360\",\"usage\":\"1024\"}}",
                            Encoding.UTF8,
                            "application/json")
                    });
                }

                if (url.StartsWith("https://www.googleapis.com/drive/v3/files?q=", StringComparison.Ordinal))
                {
                    return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
                    {
                        Content = new StringContent("{\"files\":[{\"id\":\"folder-existing-1\",\"name\":\"CheckBook_ERP_Backups\"}]}", Encoding.UTF8, "application/json")
                    });
                }

                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.NotFound));
            });

            var driveClient = new GoogleDriveBackupClient(new HttpClient(handler), config, NullLogger<GoogleDriveBackupClient>.Instance);
            var cloudService = new CloudBackupService(
                db,
                new Mock<IDatabaseBackupService>().Object,
                new BackupEncryptionService(config),
                driveClient,
                dp,
                NullLogger<CloudBackupService>.Instance);

            var start = await cloudService.BuildOAuthStartUrlAsync("superadmin");
            var stateQuery = System.Web.HttpUtility.ParseQueryString(new Uri(start.AuthorizationUrl).Query)["state"]!;
            Assert.False(string.IsNullOrWhiteSpace(stateQuery));

            // Tampered state must be rejected
            var badStateEx = await Assert.ThrowsAsync<BusinessException>(() =>
                cloudService.CompleteOAuthCallbackAsync("auth-code-123", stateQuery + "tamper"));
            Assert.Equal("INVALID_OAUTH_STATE", badStateEx.ErrorCode);

            // Valid callback connects and encrypts refresh token (never plaintext in DB or AuditLogs)
            var callbackRes = await cloudService.CompleteOAuthCallbackAsync("auth-code-123", stateQuery);
            Assert.True(callbackRes.Connected);
            Assert.Equal("ca@demotraders.example", callbackRes.GoogleAccountEmail);
            Assert.Equal("folder-existing-1", callbackRes.DriveFolderId);

            var savedCfg = await db.CloudBackupConfigs.AsNoTracking().FirstAsync(c => c.Id == 1);
            Assert.True(savedCfg.IsConnected);
            Assert.NotNull(savedCfg.EncryptedRefreshToken);
            Assert.DoesNotContain("super-secret-refresh-token", savedCfg.EncryptedRefreshToken);
            Assert.DoesNotContain(db.AuditLogs, a => (a.NewValues ?? string.Empty).Contains("super-secret-refresh-token"));

            // Disconnect clears token and logs AuditLog
            await cloudService.DisconnectAsync("superadmin");
            var disconnectedCfg = await db.CloudBackupConfigs.AsNoTracking().FirstAsync(c => c.Id == 1);
            Assert.False(disconnectedCfg.IsConnected);
            Assert.Null(disconnectedCfg.EncryptedRefreshToken);
            Assert.Contains(db.AuditLogs, a => a.Action == "Disconnect Google Drive Backup");
        }

        [Fact]
        public async Task CloudBackupController_ScheduledRun_ValidatesCronSecret_ValidInvalidAndUnconfigured()
        {
            var mockCloudService = new Mock<ICloudBackupService>();
            mockCloudService
                .Setup(s => s.RunScheduledCronBackupAsync(It.IsAny<CancellationToken>()))
                .ReturnsAsync(new CloudBackupCronRunResultDto
                {
                    Executed = true,
                    Status = "Success",
                    Message = "Uploaded"
                });

            // 1. Unconfigured secret -> 401 even if header is sent
            var unconfiguredCtrl = new CloudBackupController(
                mockCloudService.Object,
                BuildCloudConfig(cronSecret: null))
            {
                ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext() }
            };
            unconfiguredCtrl.HttpContext.Request.Headers[CloudBackupController.CronSecretHeaderName] = "any-secret";
            var unconfiguredRes = await unconfiguredCtrl.ScheduledRun(CancellationToken.None);
            Assert.IsType<UnauthorizedObjectResult>(unconfiguredRes);

            // 2. Missing header -> 401
            var configuredConfig = BuildCloudConfig(cronSecret: "super-secret-cron-token-2026");
            var missingHeaderCtrl = new CloudBackupController(mockCloudService.Object, configuredConfig)
            {
                ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext() }
            };
            Assert.IsType<UnauthorizedObjectResult>(await missingHeaderCtrl.ScheduledRun(CancellationToken.None));

            // 3. Invalid header -> 401
            var invalidHeaderCtrl = new CloudBackupController(mockCloudService.Object, configuredConfig)
            {
                ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext() }
            };
            invalidHeaderCtrl.HttpContext.Request.Headers[CloudBackupController.CronSecretHeaderName] = "wrong-secret";
            Assert.IsType<UnauthorizedObjectResult>(await invalidHeaderCtrl.ScheduledRun(CancellationToken.None));

            // 4. Valid header -> 200 OK
            var validHeaderCtrl = new CloudBackupController(mockCloudService.Object, configuredConfig)
            {
                ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext() }
            };
            validHeaderCtrl.HttpContext.Request.Headers[CloudBackupController.CronSecretHeaderName] = "super-secret-cron-token-2026";
            var okResult = Assert.IsType<OkObjectResult>(await validHeaderCtrl.ScheduledRun(CancellationToken.None));
            var payload = Assert.IsType<CloudBackupCronRunResultDto>(okResult.Value);
            Assert.True(payload.Executed);
            Assert.Equal("Success", payload.Status);
        }

        [Fact]
        public async Task CloudBackupService_RestoreAsync_VerifiesSha256_AndDelegatesToDatabaseBackupService()
        {
            using var db = CreateInMemoryDb();
            var dp = CreateEphemeralDataProtection();
            var protector = dp.CreateProtector(CloudBackupService.RefreshTokenProtectorPurpose);
            var config = BuildCloudConfig(encryptionKey: GenerateBase64Key());
            var encryptionService = new BackupEncryptionService(config);

            byte[] zipBytes = Encoding.UTF8.GetBytes("PK\x03\x04valid-restore-zip-content");
            string validSha256 = Convert.ToHexStringLower(SHA256.HashData(zipBytes));
            byte[] encryptedZip = await encryptionService.EncryptAsync(zipBytes);

            db.CloudBackupConfigs.Add(new CloudBackupConfig
            {
                Id = 1,
                IsConnected = true,
                Provider = "GoogleDrive",
                DriveFolderId = "folder-01",
                EncryptedRefreshToken = protector.Protect("1//mock-refresh-token")
            });
            db.CloudBackupRecords.Add(new CloudBackupRecord
            {
                Id = 42,
                FileName = "CheckBook_2026-12-08_234500.cbk.enc",
                DriveFileId = "drv-restore-42",
                Sha256Hash = validSha256,
                EncryptedSizeBytes = encryptedZip.LongLength,
                Status = "Success",
                RetentionTier = "Daily",
                TriggeredBy = "Manual"
            });
            db.CloudBackupRecords.Add(new CloudBackupRecord
            {
                Id = 43,
                FileName = "CheckBook_bad_hash.cbk.enc",
                DriveFileId = "drv-restore-42",
                Sha256Hash = new string('0', 64),
                EncryptedSizeBytes = encryptedZip.LongLength,
                Status = "Success",
                RetentionTier = "Daily",
                TriggeredBy = "Manual"
            });
            await db.SaveChangesAsync();

            var handler = new StubHttpMessageHandler((req, _) =>
            {
                string url = req.RequestUri!.ToString();
                if (url == "https://oauth2.googleapis.com/token")
                {
                    return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
                    {
                        Content = new StringContent("{\"access_token\":\"ya29.restore\",\"expires_in\":3600}", Encoding.UTF8, "application/json")
                    });
                }

                if (url == "https://www.googleapis.com/drive/v3/files/drv-restore-42?alt=media")
                {
                    return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
                    {
                        Content = new ByteArrayContent(encryptedZip)
                    });
                }

                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.NotFound));
            });

            var mockDbBackup = new Mock<IDatabaseBackupService>();
            mockDbBackup
                .Setup(s => s.RestoreFromBytesAsync(
                    It.Is<byte[]>(b => b.SequenceEqual(zipBytes)),
                    "CheckBook_2026-12-08_234500.zip",
                    true,
                    null,
                    "superadmin"))
                .ReturnsAsync(new BackupRestoreResultDto
                {
                    RestoredFile = "CheckBook_2026-12-08_234500.zip",
                    SafetyBackupFile = "ALL/PreRestore/ALL-PreRestore-20261208.zip"
                });

            var cloudService = new CloudBackupService(
                db,
                mockDbBackup.Object,
                encryptionService,
                new GoogleDriveBackupClient(new HttpClient(handler), config, NullLogger<GoogleDriveBackupClient>.Instance),
                dp,
                NullLogger<CloudBackupService>.Instance);

            var res = await cloudService.RestoreAsync(42, confirmOverwrite: true, companyId: null, username: "superadmin");
            Assert.True(res.Sha256Verified);
            Assert.Equal("ALL/PreRestore/ALL-PreRestore-20261208.zip", res.SafetyBackupFile);
            mockDbBackup.VerifyAll();

            // Mismatched SHA-256 must fail closed BEFORE calling RestoreFromBytesAsync
            var hashEx = await Assert.ThrowsAsync<BusinessException>(() =>
                cloudService.RestoreAsync(43, confirmOverwrite: true, companyId: null, username: "superadmin"));
            Assert.Equal("BACKUP_HASH_MISMATCH", hashEx.ErrorCode);
        }

        [Fact]
        public async Task U14_PaginatedListing_ConflictDetection_FailClosedFolder_AndLocalOAuthPreservation()
        {
            await using var db = CreateInMemoryDb();
            var dp = CreateEphemeralDataProtection();
            var config = BuildCloudConfig(encryptionKey: GenerateBase64Key());
            var encryptionService = new BackupEncryptionService(config);

            string tempSyncDir = Path.Combine(Path.GetTempPath(), $"cb_u14_test_{Guid.NewGuid():N}");
            var syncState = LocalBackupSyncStateService.CreateForDirectory(tempSyncDir, deviceId: "home-pc", workspaceId: "ws-shared");

            byte[] plainZip = Encoding.UTF8.GetBytes("PK\x03\x04remote-u14-payload");
            string expectedSha = Convert.ToHexStringLower(SHA256.HashData(plainZip));
            byte[] encryptedPayload = await encryptionService.EncryptAsync(plainZip);
            DateTime remoteCreatedUtc = DateTime.UtcNow.AddMinutes(-1);
            DateTime localOlderUtc = DateTime.UtcNow.AddHours(-2);

            var protector = dp.CreateProtector(CloudBackupService.RefreshTokenProtectorPurpose);
            string homeProtectedRefresh = protector.Protect("rt_home_pc_secret");

            db.CloudBackupConfigs.Add(new CloudBackupConfig
            {
                Id = 1,
                IsConnected = true,
                GoogleAccountEmail = "home@example.com",
                DriveFolderId = "folder_verified_1",
                EncryptedRefreshToken = homeProtectedRefresh,
                LastBackupAtUtc = localOlderUtc,
                LastRunStatus = "Success"
            });
            await db.SaveChangesAsync();

            var handler = new StubHttpMessageHandler((req, _) =>
            {
                string url = req.RequestUri!.ToString();
                if (url.Contains("oauth2.googleapis.com/token"))
                {
                    return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
                    {
                        Content = new StringContent("{\"access_token\":\"at_u14\",\"expires_in\":3600}")
                    });
                }
                if (url.Contains("drive/v3/files") && !url.Contains("alt=media"))
                {
                    if (!url.Contains("pageToken=page2"))
                    {
                        string page1 = $$"""
                            {
                              "nextPageToken": "page2",
                              "files": [
                                {
                                  "id": "drive_older_p1",
                                  "name": "CheckBook_Older.cbk.enc",
                                  "size": "120",
                                  "createdTime": "{{localOlderUtc:O}}"
                                }
                              ]
                            }
                            """;
                        return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
                        {
                            Content = new StringContent(page1, Encoding.UTF8, "application/json")
                        });
                    }
                    else
                    {
                        string page2 = $$"""
                            {
                              "files": [
                                {
                                  "id": "drive_newest_p2",
                                  "name": "CheckBook_2026-12-11_213000.cbk.enc",
                                  "size": "{{encryptedPayload.Length}}",
                                  "createdTime": "{{remoteCreatedUtc:O}}",
                                  "appProperties": {
                                    "backupId": "bkp_office_99",
                                    "workspaceId": "ws-shared",
                                    "deviceId": "office-pc",
                                    "schemaVersion": "20261211_Initial",
                                    "backupCreatedAtUtc": "{{remoteCreatedUtc:O}}",
                                    "payloadSha256": "{{expectedSha}}"
                                  }
                                }
                              ]
                            }
                            """;
                        return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
                        {
                            Content = new StringContent(page2, Encoding.UTF8, "application/json")
                        });
                    }
                }
                if (url.Contains("drive/v3/files/drive_newest_p2?alt=media"))
                {
                    return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
                    {
                        Content = new ByteArrayContent(encryptedPayload)
                    });
                }
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.NotFound));
            });

            var mockDbBackup = new Mock<IDatabaseBackupService>(MockBehavior.Strict);
            mockDbBackup
                .Setup(x => x.RestoreFromBytesAsync(
                    It.Is<byte[]>(b => b.SequenceEqual(plainZip)),
                    "CheckBook_2026-12-11_213000.zip",
                    true,
                    null,
                    "superadmin"))
                .ReturnsAsync(new BackupRestoreResultDto
                {
                    RestoredFile = "CheckBook_2026-12-11_213000.zip",
                    SafetyBackupFile = "ALL/PreRestore/ALL-PreRestore-U14.zip"
                });

            var cloudService = new CloudBackupService(
                db,
                mockDbBackup.Object,
                encryptionService,
                new GoogleDriveBackupClient(new HttpClient(handler), config, NullLogger<GoogleDriveBackupClient>.Instance),
                dp,
                NullLogger<CloudBackupService>.Instance,
                syncState);

            // Simulate local unsynced write -> must detect conflict!
            syncState.MarkDirty();
            var conflictCheck = await cloudService.CheckSyncAsync();
            Assert.Equal("Conflict", conflictCheck.Status);
            Assert.True(conflictCheck.HasConflict);
            Assert.Equal("drive_newest_p2", conflictCheck.DriveFileId);

            // Blind restore without forceOverwriteConflict must fail closed with 409
            var conflictEx = await Assert.ThrowsAsync<BusinessException>(() =>
                cloudService.RestoreRemoteAsync("drive_newest_p2", confirmOverwrite: true, companyId: null, username: "superadmin"));
            Assert.Equal("SYNC_CONFLICT_DETECTED", conflictEx.ErrorCode);

            // File outside verified folder must fail closed
            var outsideEx = await Assert.ThrowsAsync<BusinessException>(() =>
                cloudService.RestoreRemoteAsync("untrusted_file_id", confirmOverwrite: true, companyId: null, username: "superadmin", forceOverwriteConflict: true));
            Assert.Equal("BACKUP_OUTSIDE_FOLDER", outsideEx.ErrorCode);

            // Forced restore succeeds, verifies SHA-256, preserves Home PC's local OAuth token
            var restoreRes = await cloudService.RestoreRemoteAsync(
                "drive_newest_p2",
                confirmOverwrite: true,
                companyId: null,
                username: "superadmin",
                forceOverwriteConflict: true);
            Assert.True(restoreRes.Sha256Verified);
            Assert.Equal("CheckBook_2026-12-11_213000.cbk.enc", restoreRes.RestoredFile);

            var cfgAfter = await db.CloudBackupConfigs.AsNoTracking().FirstAsync(c => c.Id == 1);
            Assert.Equal(homeProtectedRefresh, cfgAfter.EncryptedRefreshToken);
            Assert.Equal("bkp_office_99", syncState.LastSyncedBackupId);

            var afterCheck = await cloudService.CheckSyncAsync();
            Assert.Equal("UpToDate", afterCheck.Status);
            Assert.False(afterCheck.UpdateAvailable);

            try { Directory.Delete(tempSyncDir, true); } catch { }
        }

        [Fact]
        public async Task U14_ShutdownBackup_OfflineQueuesLocally_AndPendingRetryUploadsAndCleansUp()
        {
            await using var db = CreateInMemoryDb();
            var dp = CreateEphemeralDataProtection();
            var config = BuildCloudConfig(encryptionKey: GenerateBase64Key());
            var encryptionService = new BackupEncryptionService(config);

            string tempSyncDir = Path.Combine(Path.GetTempPath(), $"cb_u14_shutdown_{Guid.NewGuid():N}");
            var syncState = LocalBackupSyncStateService.CreateForDirectory(tempSyncDir, deviceId: "office-pc");

            var protector = dp.CreateProtector(CloudBackupService.RefreshTokenProtectorPurpose);
            db.CloudBackupConfigs.Add(new CloudBackupConfig
            {
                Id = 1,
                IsConnected = true,
                GoogleAccountEmail = "office@example.com",
                DriveFolderId = "folder_off_1",
                EncryptedRefreshToken = protector.Protect("rt_off_1")
            });
            await db.SaveChangesAsync();

            bool online = false;
            var handler = new StubHttpMessageHandler((req, _) =>
            {
                if (!online)
                {
                    throw new HttpRequestException("Simulated offline network.");
                }
                string url = req.RequestUri!.ToString();
                if (url.Contains("oauth2.googleapis.com/token"))
                {
                    return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
                    {
                        Content = new StringContent("{\"access_token\":\"at_retry\",\"expires_in\":3600}")
                    });
                }
                if (url.Contains("upload/drive/v3/files"))
                {
                    return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
                    {
                        Content = new StringContent("{\"id\":\"drive_retry_ok\",\"name\":\"CheckBook.cbk.enc\",\"size\":\"50\"}", Encoding.UTF8, "application/json")
                    });
                }
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.NotFound));
            });

            byte[] zipPayload = Encoding.UTF8.GetBytes("PK\x03\x04shutdown-zip");
            var mockDbBackup = new Mock<IDatabaseBackupService>(MockBehavior.Strict);
            mockDbBackup
                .Setup(x => x.CreateBackupAsync(null, "superadmin"))
                .ReturnsAsync(new BackupFileDto { FileName = "local_shutdown.zip", SizeBytes = zipPayload.Length });
            mockDbBackup
                .Setup(x => x.GetBackupFileAsync("local_shutdown.zip"))
                .ReturnsAsync((zipPayload, "local_shutdown.zip", "application/zip"));

            var cloudService = new CloudBackupService(
                db,
                mockDbBackup.Object,
                encryptionService,
                new GoogleDriveBackupClient(new HttpClient(handler), config, NullLogger<GoogleDriveBackupClient>.Instance),
                dp,
                NullLogger<CloudBackupService>.Instance,
                syncState);

            var offlineRes = await cloudService.RunShutdownBackupAsync("superadmin");
            Assert.Equal("QueuedOffline", offlineRes.Status);
            Assert.True(offlineRes.QueuedOffline);
            Assert.Equal(1, offlineRes.PendingUploadCount);
            Assert.True(File.Exists(offlineRes.LocalBackupPath));

            // Now come online and flush pending uploads
            online = true;
            int uploaded = await cloudService.ProcessPendingUploadsAsync("superadmin");
            Assert.Equal(1, uploaded);
            Assert.Empty(syncState.GetPendingUploads());
            Assert.False(File.Exists(offlineRes.LocalBackupPath));

            try { Directory.Delete(tempSyncDir, true); } catch { }
        }

        [Fact]
        public async Task U14_WorkspaceRecoveryKey_SharedAcrossTwoPcs_DecryptsSuccessfully()
        {
            string dirPc1 = Path.Combine(Path.GetTempPath(), $"cb_u14_pc1_{Guid.NewGuid():N}");
            string dirPc2 = Path.Combine(Path.GetTempPath(), $"cb_u14_pc2_{Guid.NewGuid():N}");
            var syncPc1 = LocalBackupSyncStateService.CreateForDirectory(dirPc1, deviceId: "home-pc");
            var syncPc2 = LocalBackupSyncStateService.CreateForDirectory(dirPc2, deviceId: "office-pc");

            var emptyCfg = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>()).Build();
            var encPc1 = new BackupEncryptionService(emptyCfg, syncPc1);
            var encPc2 = new BackupEncryptionService(emptyCfg, syncPc2);

            await using var db1 = CreateInMemoryDb();
            await using var db2 = CreateInMemoryDb();
            var dp = CreateEphemeralDataProtection();
            var dummyDrive = new Mock<IGoogleDriveBackupClient>().Object;
            var dummyDbBackup = new Mock<IDatabaseBackupService>().Object;

            var svc1 = new CloudBackupService(db1, dummyDbBackup, encPc1, dummyDrive, dp, NullLogger<CloudBackupService>.Instance, syncPc1);
            var svc2 = new CloudBackupService(db2, dummyDbBackup, encPc2, dummyDrive, dp, NullLogger<CloudBackupService>.Instance, syncPc2);

            var genStatus = await svc1.ProvisionWorkspaceKeyAsync(new WorkspaceKeyProvisionRequestDto { GenerateNew = true }, "superadmin");
            Assert.True(genStatus.IsConfigured);
            Assert.False(string.IsNullOrWhiteSpace(genStatus.GeneratedRecoveryKeyBase64));

            var impStatus = await svc2.ProvisionWorkspaceKeyAsync(
                new WorkspaceKeyProvisionRequestDto { RecoveryKeyBase64 = genStatus.GeneratedRecoveryKeyBase64 },
                "superadmin");
            Assert.True(impStatus.IsConfigured);
            Assert.Equal(genStatus.WorkspaceId, impStatus.WorkspaceId);

            byte[] secret = Encoding.UTF8.GetBytes("Cross-PC Accounting Backup Data");
            byte[] encrypted = await encPc1.EncryptAsync(secret);
            byte[] decrypted = await encPc2.DecryptAsync(encrypted);
            Assert.Equal(secret, decrypted);

            try { Directory.Delete(dirPc1, true); } catch { }
            try { Directory.Delete(dirPc2, true); } catch { }
        }

        [Fact]
        public async Task U14_WorkspaceMismatch_MissingSha256_DpapiPriority_AndDisconnectedShutdownLocalFallback()
        {
            string dir = Path.Combine(Path.GetTempPath(), $"cb_u14_sec_{Guid.NewGuid():N}");
            var syncState = LocalBackupSyncStateService.CreateForDirectory(dir, deviceId: "home-pc", workspaceId: "ws-alpha");

            // 1. DPAPI Workspace Recovery Key MUST take priority over configured key
            string configKey = GenerateBase64Key();
            string dpapiKey = GenerateBase64Key();
            syncState.SaveProtectedWorkspaceKey(dpapiKey, "ws-alpha");

            var encWithBoth = new BackupEncryptionService(BuildCloudConfig(encryptionKey: configKey), syncState);
            var encDpapiOnly = new BackupEncryptionService(BuildCloudConfig(encryptionKey: dpapiKey));
            byte[] sample = Encoding.UTF8.GetBytes("Priority-Test-Payload");
            byte[] cipher = await encWithBoth.EncryptAsync(sample);
            Assert.Equal(sample, await encDpapiOnly.DecryptAsync(cipher));

            // 2. Disconnected Google Drive shutdown backup MUST encrypt & enqueue to Pending Queue!
            await using var db = CreateInMemoryDb();
            var dp = CreateEphemeralDataProtection();
            byte[] disconnZip = Encoding.UTF8.GetBytes("PK\x03\x04disconnected-zip");
            var mockDbBackup = new Mock<IDatabaseBackupService>(MockBehavior.Strict);
            mockDbBackup
                .Setup(x => x.CreateBackupAsync(null, "cashier"))
                .ReturnsAsync(new BackupFileDto { FileName = "local_safety_only.zip", RelativePath = "ALL/local_safety_only.zip", SizeBytes = disconnZip.Length });
            mockDbBackup
                .Setup(x => x.GetBackupFileAsync("local_safety_only.zip"))
                .ReturnsAsync((disconnZip, "local_safety_only.zip", "application/zip"));

            var disconnectedSvc = new CloudBackupService(
                db,
                mockDbBackup.Object,
                encWithBoth,
                new Mock<IGoogleDriveBackupClient>().Object,
                dp,
                NullLogger<CloudBackupService>.Instance,
                syncState);

            var queuedRes = await disconnectedSvc.RunShutdownBackupAsync("cashier");
            Assert.Equal("QueuedOffline", queuedRes.Status);
            Assert.True(queuedRes.QueuedOffline);
            Assert.Equal(1, queuedRes.PendingUploadCount);
            Assert.True(File.Exists(queuedRes.LocalBackupPath));
            mockDbBackup.VerifyAll();

            // 2b. Key rotation MUST be blocked when key already exists unless ForceRotateExistingKey = true
            var rotEx = await Assert.ThrowsAsync<BusinessException>(() =>
                disconnectedSvc.ProvisionWorkspaceKeyAsync(new WorkspaceKeyProvisionRequestDto { GenerateNew = true }, "superadmin"));
            Assert.Equal("WORKSPACE_KEY_ROTATION_BLOCKED", rotEx.ErrorCode);

            // 3. WorkspaceMismatch & Missing SHA-256 fail closed
            var protector = dp.CreateProtector(CloudBackupService.RefreshTokenProtectorPurpose);
            db.CloudBackupConfigs.Add(new CloudBackupConfig
            {
                Id = 1,
                IsConnected = true,
                DriveFolderId = "folder_sec_1",
                EncryptedRefreshToken = protector.Protect("rt_sec_1")
            });
            await db.SaveChangesAsync();

            var handler = new StubHttpMessageHandler((req, _) =>
            {
                string url = req.RequestUri!.ToString();
                if (url.Contains("oauth2.googleapis.com/token"))
                {
                    return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
                    {
                        Content = new StringContent("{\"access_token\":\"at_sec\",\"expires_in\":3600}")
                    });
                }
                if (url.Contains("drive/v3/files"))
                {
                    string json = """
                        {
                          "files": [
                            {
                              "id": "drive_wrong_ws",
                              "name": "CheckBook_OtherWs.cbk.enc",
                              "size": "100",
                              "createdTime": "2026-12-11T12:00:00Z",
                              "appProperties": {
                                "workspaceId": "ws-other",
                                "payloadSha256": "deadbeef"
                              }
                            },
                            {
                              "id": "drive_no_sha",
                              "name": "CheckBook_NoSha.cbk.enc",
                              "size": "100",
                              "createdTime": "2026-12-11T11:00:00Z",
                              "appProperties": {
                                "workspaceId": "ws-alpha",
                                "schemaVersion": "20261211_Initial"
                              }
                            },
                            {
                              "id": "drive_no_schema",
                              "name": "CheckBook_NoSchema.cbk.enc",
                              "size": "100",
                              "createdTime": "2026-12-11T10:00:00Z",
                              "appProperties": {
                                "workspaceId": "ws-alpha",
                                "payloadSha256": "deadbeef"
                              }
                            }
                          ]
                        }
                        """;
                    return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
                    {
                        Content = new StringContent(json, Encoding.UTF8, "application/json")
                    });
                }
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.NotFound));
            });

            var secSvc = new CloudBackupService(
                db,
                new Mock<IDatabaseBackupService>().Object,
                encWithBoth,
                new GoogleDriveBackupClient(new HttpClient(handler), BuildCloudConfig(), NullLogger<GoogleDriveBackupClient>.Instance),
                dp,
                NullLogger<CloudBackupService>.Instance,
                syncState);

            var wsCheck = await secSvc.CheckSyncAsync();
            Assert.Equal("WorkspaceMismatch", wsCheck.Status);
            Assert.False(wsCheck.UpdateAvailable);

            var wsEx = await Assert.ThrowsAsync<BusinessException>(() =>
                secSvc.RestoreRemoteAsync("drive_wrong_ws", confirmOverwrite: true, companyId: null, username: "superadmin", forceOverwriteConflict: true));
            Assert.Equal("WORKSPACE_MISMATCH", wsEx.ErrorCode);

            // Pending upload alone MUST block restore without forceOverwriteConflict
            var pendingConflictEx = await Assert.ThrowsAsync<BusinessException>(() =>
                secSvc.RestoreRemoteAsync("drive_no_sha", confirmOverwrite: true, companyId: null, username: "superadmin", forceOverwriteConflict: false));
            Assert.Equal("SYNC_CONFLICT_DETECTED", pendingConflictEx.ErrorCode);

            var shaMissingEx = await Assert.ThrowsAsync<BusinessException>(() =>
                secSvc.RestoreRemoteAsync("drive_no_sha", confirmOverwrite: true, companyId: null, username: "superadmin", forceOverwriteConflict: true));
            Assert.Equal("BACKUP_HASH_MISSING", shaMissingEx.ErrorCode);

            var schemaMissingEx = await Assert.ThrowsAsync<BusinessException>(() =>
                secSvc.RestoreRemoteAsync("drive_no_schema", confirmOverwrite: true, companyId: null, username: "superadmin", forceOverwriteConflict: true));
            Assert.Equal("SCHEMA_METADATA_MISSING", schemaMissingEx.ErrorCode);

            try { Directory.Delete(dir, true); } catch { }
        }
    }
}
