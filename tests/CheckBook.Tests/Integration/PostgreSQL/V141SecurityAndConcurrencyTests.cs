using System;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Threading.Tasks;
using CheckBook.Application.Sales.DTOs;
using CheckBook.Domain.Accounting;
using CheckBook.Domain.Common;
using CheckBook.Domain.Common.Exceptions;
using CheckBook.Domain.Inventory;
using CheckBook.Domain.Masters;
using CheckBook.Domain.Sales;
using CheckBook.Infrastructure.Administration.Services;
using CheckBook.Infrastructure.Persistence;
using CheckBook.Infrastructure.Persistence.Services;
using CheckBook.Infrastructure.Sales.Services;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using Npgsql;
using Xunit;

namespace CheckBook.Tests.Integration.PostgreSQL
{
    [Trait("Category", "Integration")]
    [Trait("Category", "PostgreSQL")]
    public class V141SecurityAndConcurrencyTests : PostgreSQLIntegrationTestBase
    {
        [Fact]
        public async Task F04_TradeOrderAndRecurringInvoice_CompositeWarehouseFk_EnforcedByPostgreSQL()
        {
            int companyA = GenerateUniqueCompanyId();
            int companyB = GenerateUniqueCompanyId();

            var ctxA = CreateExecutionContext(companyA, role: Roles.SuperAdmin);
            await using var db = GetDbContext(ctxA);

            db.Companies.AddRange(
                new Company { Id = companyA, CompanyCode = $"A{companyA % 100000}", CompanyName = "Co A", StateCode = "24", IsActive = true },
                new Company { Id = companyB, CompanyCode = $"B{companyB % 100000}", CompanyName = "Co B", StateCode = "24", IsActive = true });
            var fyA = new FinancialYear
            {
                CompanyId = companyA,
                YearName = "2026-27",
                StartDate = new DateTime(2026, 4, 1, 0, 0, 0, DateTimeKind.Utc),
                EndDate = new DateTime(2027, 3, 31, 0, 0, 0, DateTimeKind.Utc),
                IsCurrent = true
            };
            db.FinancialYears.Add(fyA);
            var whB = new Warehouse { CompanyId = companyB, WarehouseCode = "WHB", WarehouseName = "Wh B", IsActive = true };
            var accA = new Account { CompanyId = companyA, AccountCode = "CUSTA", AccountName = "Cust A", AccountGroup = "Sundry Debtors", IsActive = true };
            db.Warehouses.Add(whB);
            db.Accounts.Add(accA);
            await db.SaveChangesAsync();

            var partyA = new Party { CompanyId = companyA, PartyName = "Buyer A", AccountId = accA.Id, StateCode = "24", IsActive = true };
            db.Parties.Add(partyA);
            await db.SaveChangesAsync();

            // Direct EF insert bypassing service validation must be rejected by composite FK FK_TradeOrders_Warehouses_WarehouseId_CompanyId
            db.TradeOrders.Add(new TradeOrder
            {
                CompanyId = companyA,
                FinancialYearId = fyA.Id,
                OrderType = "SalesOrder",
                OrderNo = $"SO-{companyA}",
                OrderDate = new DateTime(2026, 5, 1, 0, 0, 0, DateTimeKind.Utc),
                PartyId = partyA.Id,
                WarehouseId = whB.Id,
                Status = "Draft"
            });
            var orderFkEx = await Assert.ThrowsAsync<DbUpdateException>(() => db.SaveChangesAsync());
            Assert.IsType<PostgresException>(orderFkEx.InnerException);
            db.ChangeTracker.Clear();

            // Direct SQL check on RecurringInvoices CK_RecurringInvoices_WarehouseCompany MATCH SIMPLE bypass
            await using var conn = new NpgsqlConnection(_connectionString);
            await conn.OpenAsync();
            await using var cmd = new NpgsqlCommand(
                "INSERT INTO \"RecurringInvoices\" (\"CompanyId\", \"CreatedAt\", \"Frequency\", \"IsActive\", \"IsTaxInclusive\", \"ItemsJson\", \"NextRunDate\", \"PartyId\", \"TemplateName\", \"WarehouseId\") " +
                "VALUES (NULL, NOW(), 'Monthly', true, false, '[]', NOW(), @pid, 'NullTenantTest', @whId)",
                conn);
            cmd.Parameters.AddWithValue("pid", partyA.Id);
            cmd.Parameters.AddWithValue("whId", whB.Id);
            var pgEx = await Assert.ThrowsAsync<PostgresException>(() => cmd.ExecuteNonQueryAsync());
            Assert.Equal(PostgresErrorCodes.CheckViolation, pgEx.SqlState);
        }

        [Fact]
        public async Task F05_PosShift_PartialUniqueIndex_BlocksDuplicateOpenShift_AndAllowsReopenAfterClose()
        {
            int companyId = GenerateUniqueCompanyId();
            var ctx = CreateExecutionContext(companyId, role: Roles.Admin);
            await using var db = GetDbContext(ctx);

            db.Companies.Add(new Company { Id = companyId, CompanyCode = $"P{companyId % 100000}", CompanyName = "POS Co", StateCode = "24", IsActive = true });
            await db.SaveChangesAsync();

            var posSvc = new PosService(db, new Mock<Application.Sales.Interfaces.IInvoiceService>().Object, new Mock<Application.Accounting.Interfaces.IVoucherService>().Object);
            var first = await posSvc.OpenShiftAsync(companyId, "cashier1", new OpenShiftRequestDto { OpeningCash = 500m });
            Assert.Equal("Open", first.Status);

            // Second direct DB insert bypasses PosService precheck and proves partial unique index IX_PosShifts_CompanyId_OpenUnique enforces atomicity
            db.PosShifts.Add(new PosShift
            {
                CompanyId = companyId,
                CashierUserName = "cashier2",
                OpenedAtUtc = DateTime.UtcNow,
                OpeningCash = 200m,
                ExpectedCash = 200m,
                Status = "Open"
            });
            var dupEx = await Assert.ThrowsAsync<DbUpdateException>(() => db.SaveChangesAsync());
            var pgEx = Assert.IsType<PostgresException>(dupEx.InnerException);
            Assert.Equal(PostgresErrorCodes.UniqueViolation, pgEx.SqlState);
            db.ChangeTracker.Clear();

            // Close first shift -> opening another shift must now succeed cleanly
            await posSvc.CloseShiftAsync(companyId, "cashier1", new CloseShiftRequestDto { ActualCash = 500m });
            var second = await posSvc.OpenShiftAsync(companyId, "cashier2", new OpenShiftRequestDto { OpeningCash = 300m });
            Assert.Equal("Open", second.Status);
        }

        [Fact]
        public async Task F07_F12_BackupAdvisoryLockBlocksConcurrentCaller_AndStreamsAttachmentsIntoVerifiedZip()
        {
            int companyId = GenerateUniqueCompanyId();
            var ctx = CreateExecutionContext(companyId, role: Roles.SuperAdmin);
            await using var db = GetDbContext(ctx);

            db.Companies.Add(new Company { Id = companyId, CompanyCode = $"BK{companyId % 100000}", CompanyName = "Backup Co", StateCode = "24", IsActive = true });
            await db.SaveChangesAsync();

            byte[] pdfPayload = Encoding.UTF8.GetBytes("%PDF-1.4\n%StreamingTest");
            db.DocumentAttachments.Add(new DocumentAttachment
            {
                CompanyId = companyId,
                EntityType = "Invoice",
                EntityId = 1,
                FileName = "streamed.pdf",
                StoredFileName = $"{Guid.NewGuid():N}.pdf",
                ContentType = "application/pdf",
                SizeBytes = pdfPayload.LongLength,
                FileContent = pdfPayload,
                UploadedBy = "tester",
                UploadedAtUtc = DateTime.UtcNow
            });
            await db.SaveChangesAsync();

            string tempDir = Path.Combine(Path.GetTempPath(), $"v141_bk_{Guid.NewGuid():N}");
            Directory.CreateDirectory(tempDir);
            try
            {
                var config = new ConfigurationBuilder()
                    .AddInMemoryCollection(
                    [
                        new("ConnectionStrings:DefaultConnection", _connectionString),
                        new("Backup:Directory", tempDir),
                        new("Backup:RetentionDays", "30")
                    ])
                    .Build();

                var svc = new DatabaseBackupService(db, config, NullLogger<DatabaseBackupService>.Instance, tempDir);

                // Hold PostgreSQL advisory lock from a competing session -> CreateBackupAsync must throw 409 BusinessException
                await using (var competingConn = new NpgsqlConnection(_connectionString))
                {
                    await competingConn.OpenAsync();
                    await using var lockCmd = new NpgsqlCommand("SELECT pg_try_advisory_lock(@k)", competingConn);
                    lockCmd.Parameters.AddWithValue("k", DatabaseBackupService.PgBackupAdvisoryLockKey);
                    Assert.True((bool)(await lockCmd.ExecuteScalarAsync())!);

                    var busyEx = await Assert.ThrowsAsync<BusinessException>(() =>
                        svc.CreateBackupAsync(companyId, "tester"));
                    Assert.Equal(409, busyEx.HttpStatusCode);
                    Assert.Equal("BACKUP_IN_PROGRESS", busyEx.ErrorCode);
                    Assert.Contains("already in progress", busyEx.Message, StringComparison.OrdinalIgnoreCase);

                    await using var unlockCmd = new NpgsqlCommand("SELECT pg_advisory_unlock(@k)", competingConn);
                    unlockCmd.Parameters.AddWithValue("k", DatabaseBackupService.PgBackupAdvisoryLockKey);
                    await unlockCmd.ExecuteScalarAsync();
                }

                // After advisory lock released -> streaming backup creates verified ZIP cleanly
                var created = await svc.CreateBackupAsync(companyId, "tester");
                string fullZip = Path.Combine(tempDir, created.FileName.Replace('/', Path.DirectorySeparatorChar));
                Assert.True(File.Exists(fullZip));

                var verified = await svc.VerifyBackupAsync(created.FileName);
                Assert.True(verified.IsValid);

                using var zip = ZipFile.OpenRead(fullZip);
                var manifestEntry = zip.GetEntry("manifest.json");
                Assert.NotNull(manifestEntry);
                using var reader = new StreamReader(manifestEntry!.Open());
                using var manifestDoc = JsonDocument.Parse(await reader.ReadToEndAsync());
                Assert.True(manifestDoc.RootElement.GetProperty("attachmentCount").GetInt32() >= 1);
            }
            finally
            {
                if (Directory.Exists(tempDir))
                    Directory.Delete(tempDir, recursive: true);
            }
        }
    }
}
