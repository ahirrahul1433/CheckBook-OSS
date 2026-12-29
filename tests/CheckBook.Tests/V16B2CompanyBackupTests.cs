using CheckBook.API.Controllers.Administration;
using CheckBook.Application.Administration.DTOs;
using CheckBook.Application.Common.Interfaces;
using CheckBook.Domain.Accounting;
using CheckBook.Domain.AI;
using CheckBook.Domain.Audit;
using CheckBook.Domain.Common;
using CheckBook.Domain.Common.Exceptions;
using CheckBook.Domain.Inventory;
using CheckBook.Domain.Masters;
using CheckBook.Domain.Sales;
using CheckBook.Domain.Security;
using CheckBook.Domain.Taxation;
using CheckBook.Infrastructure.Administration.Services;
using CheckBook.Infrastructure.Persistence;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using Xunit;

namespace CheckBook.Tests
{
    public class V16B2CompanyBackupTests
    {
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

        private sealed class StubCurrentUserService(int companyId, string role, string username = "tester") : ICurrentUserService
        {
            public int CompanyId => companyId;
            public string Username => username;
            public string Role => role;
        }

        private static ApplicationDbContext CreateInMemoryDb(
            string dbName,
            TestExecutionContext? exec = null)
        {
            var options = new DbContextOptionsBuilder<ApplicationDbContext>()
                .UseInMemoryDatabase(dbName)
                .ConfigureWarnings(w => w.Ignore(InMemoryEventId.TransactionIgnoredWarning))
                .Options;

            return new ApplicationDbContext(options, exec ?? new TestExecutionContext());
        }

        private static async Task SeedTwoCompaniesAsync(ApplicationDbContext db)
        {
            var compA = new Company
            {
                Id = 1,
                CompanyName = "Alpha Traders",
                CompanyCode = "ALPHA01",
                GSTNo = "24AAAAA0000A1Z5",
                StateCode = "24",
                City = "Rajkot",
                IsActive = true
            };
            var compB = new Company
            {
                Id = 2,
                CompanyName = "Beta Industries",
                CompanyCode = "BETA01",
                GSTNo = "27AABCB9999K1Z1",
                StateCode = "27",
                City = "Mumbai",
                IsActive = true
            };
            db.Companies.AddRange(compA, compB);

            db.Users.AddRange(
                new User { Id = 1, CompanyId = 1, FullName = "Alpha Admin", UserName = "alpha_admin", Role = Roles.Admin, PasswordHash = "hashA", IsActive = true },
                new User { Id = 2, CompanyId = 2, FullName = "Beta Admin", UserName = "beta_admin", Role = Roles.Admin, PasswordHash = "hashB", IsActive = true });

            var fyA = new FinancialYear
            {
                Id = 10,
                CompanyId = 1,
                YearName = "2026-27",
                StartDate = new DateTime(2026, 4, 1, 0, 0, 0, DateTimeKind.Utc),
                EndDate = new DateTime(2027, 3, 31, 0, 0, 0, DateTimeKind.Utc),
                IsCurrent = true
            };
            var fyB = new FinancialYear
            {
                Id = 20,
                CompanyId = 2,
                YearName = "2026-27",
                StartDate = new DateTime(2026, 4, 1, 0, 0, 0, DateTimeKind.Utc),
                EndDate = new DateTime(2027, 3, 31, 0, 0, 0, DateTimeKind.Utc),
                IsCurrent = true
            };
            db.FinancialYears.AddRange(fyA, fyB);

            db.AccountGroups.AddRange(
                new AccountGroup { Id = 100, CompanyId = 1, GroupName = "Sundry Debtors", Nature = "Asset", IsSystem = true, IsActive = true },
                new AccountGroup { Id = 200, CompanyId = 2, GroupName = "Sundry Debtors", Nature = "Asset", IsSystem = true, IsActive = true });

            var parentAccA = new Account
            {
                Id = 101,
                CompanyId = 1,
                AccountCode = "AST-ROOT",
                AccountName = "Current Assets",
                AccountGroup = "Assets",
                Nature = AccountNature.Debit,
                IsSystem = true,
                IsActive = true
            };
            var childCashA = new Account
            {
                Id = 102,
                CompanyId = 1,
                ParentAccountId = 101,
                AccountCode = "CASH-A",
                AccountName = "Alpha Cash",
                AccountGroup = "Assets",
                Nature = AccountNature.Debit,
                IsActive = true
            };
            var salesAccA = new Account
            {
                Id = 103,
                CompanyId = 1,
                AccountCode = "INC-SALES",
                AccountName = "Alpha Sales",
                AccountGroup = "Income",
                Nature = AccountNature.Credit,
                IsSystem = true,
                IsActive = true
            };
            var partyAccA = new Account
            {
                Id = 104,
                CompanyId = 1,
                AccountCode = "CUST-A1",
                AccountName = "Kiran Stores",
                AccountGroup = "Sundry Debtors",
                Nature = AccountNature.Debit,
                IsActive = true
            };
            var accB = new Account
            {
                Id = 201,
                CompanyId = 2,
                AccountCode = "CASH-B",
                AccountName = "Beta Cash",
                AccountGroup = "Assets",
                Nature = AccountNature.Debit,
                IsActive = true
            };
            db.Accounts.AddRange(parentAccA, childCashA, salesAccA, partyAccA, accB);

            db.Parties.AddRange(
                new Party { Id = 110, CompanyId = 1, AccountId = 104, PartyName = "Kiran Stores", PartyType = "Customer", StateCode = "24", IsActive = true },
                new Party { Id = 210, CompanyId = 2, AccountId = 201, PartyName = "Beta Customer", PartyType = "Customer", StateCode = "27", IsActive = true });

            db.Warehouses.AddRange(
                new Warehouse { Id = 120, CompanyId = 1, WarehouseCode = "MAIN-A", WarehouseName = "Alpha Main Warehouse", IsActive = true },
                new Warehouse { Id = 220, CompanyId = 2, WarehouseCode = "MAIN-B", WarehouseName = "Beta Main Warehouse", IsActive = true });

            db.ProductCategories.Add(new ProductCategory { Id = 130, CompanyId = 1, Name = "Edible Oils", IsActive = true });
            db.ProductGroups.Add(new ProductGroup { Id = 131, CompanyId = 1, Name = "1L Pouches", IsActive = true });

            db.Products.AddRange(
                new Product
                {
                    Id = 140,
                    CompanyId = 1,
                    ProductCode = "OIL-1L",
                    ProductName = "Groundnut Oil 1L",
                    Category = "Edible Oils",
                    ProductGroup = "1L Pouches",
                    Unit = "PCS",
                    SalePrice = 180m,
                    PurchasePrice = 150m,
                    GSTPercent = 5m,
                    CurrentStock = 10m,
                    IsActive = true
                },
                new Product
                {
                    Id = 240,
                    CompanyId = 2,
                    ProductCode = "BETA-ITEM",
                    ProductName = "Beta Exclusive Product",
                    Unit = "PCS",
                    SalePrice = 500m,
                    CurrentStock = 5m,
                    IsActive = true
                });

            db.DocumentSequences.Add(new DocumentSequence
            {
                Id = 150,
                CompanyId = 1,
                FinancialYearId = 10,
                DocumentType = "Sales",
                LastNumber = 1,
                Prefix = "INV"
            });

            db.CompanyAiSettings.Add(new CompanyAiSetting
            {
                Id = 160,
                CompanyId = 1,
                PrimaryProvider = AiProviderType.Gemini,
                AllowExternalProvider = true,
                EncryptedApiKey = "DO_NOT_EXPORT_SECRET_KEY",
                ModelName = "gemini-2.5-flash"
            });

            var saleJournalA = new Journal
            {
                Id = 170,
                CompanyId = 1,
                FinancialYearId = 10,
                VoucherDate = new DateTime(2026, 5, 1, 0, 0, 0, DateTimeKind.Utc),
                VoucherType = "Sales",
                VoucherNo = "INV-0001",
                Narration = "Sale to Kiran Stores",
                Status = JournalStatus.Posted,
                IsAutoGenerated = true
            };
            var journalB = new Journal
            {
                Id = 270,
                CompanyId = 2,
                FinancialYearId = 20,
                VoucherDate = new DateTime(2026, 5, 2, 0, 0, 0, DateTimeKind.Utc),
                VoucherType = "Receipt",
                VoucherNo = "RCPT-B1",
                Narration = "Beta Receipt",
                Status = JournalStatus.Posted,
                Lines = new List<JournalLine>
                {
                    new() { Id = 271, CompanyId = 2, AccountId = 201, Debit = 999m },
                    new() { Id = 272, CompanyId = 2, AccountId = 201, Credit = 999m }
                }
            };
            db.Journals.AddRange(saleJournalA, journalB);

            var invoiceA = new Invoice
            {
                Id = 180,
                CompanyId = 1,
                PartyId = 110,
                FinancialYearId = 10,
                WarehouseId = 120,
                JournalId = 170,
                InvoiceType = "Sales",
                InvoiceNo = "INV-0001",
                InvoiceDate = new DateTime(2026, 5, 1, 0, 0, 0, DateTimeKind.Utc),
                GrossAmount = 180m,
                NetAmount = 180m
            };
            db.Invoices.Add(invoiceA);

            db.JournalLines.AddRange(
                new JournalLine { Id = 171, CompanyId = 1, JournalId = 170, AccountId = 104, InvoiceId = 180, Debit = 180m },
                new JournalLine { Id = 172, CompanyId = 1, JournalId = 170, AccountId = 103, InvoiceId = 180, Credit = 180m });

            db.InvoiceItems.Add(new InvoiceItem
            {
                Id = 181,
                CompanyId = 1,
                InvoiceId = 180,
                ProductId = 140,
                Quantity = 1m,
                Rate = 180m,
                Amount = 180m
            });
            db.InvoiceCharges.Add(new InvoiceCharge
            {
                Id = 182,
                CompanyId = 1,
                InvoiceId = 180,
                ChargeName = "Freight",
                Amount = 0m
            });

            db.InventoryLayers.Add(new InventoryLayer
            {
                Id = 190,
                CompanyId = 1,
                ProductId = 140,
                FinancialYearId = 10,
                WarehouseId = 120,
                LayerDate = new DateTime(2026, 4, 15, 0, 0, 0, DateTimeKind.Utc),
                OriginalQty = 11m,
                RemainingQty = 10m,
                CostPrice = 150m
            });
            db.FIFOAllocations.Add(new FIFOAllocation
            {
                Id = 191,
                CompanyId = 1,
                SaleInvoiceItemId = 181,
                InventoryLayerId = 190,
                Quantity = 1m,
                CostPrice = 150m
            });

            db.DocumentAttachments.Add(new DocumentAttachment
            {
                Id = 195,
                CompanyId = 1,
                EntityType = "Invoice",
                EntityId = 180,
                FileName = "bill.pdf",
                StoredFileName = "bill_180.pdf",
                ContentType = "application/pdf",
                SizeBytes = 3,
                FileContent = new byte[] { 1, 2, 3 },
                UploadedBy = "alpha_admin"
            });

            await db.SaveChangesAsync();
        }

        [Fact]
        public async Task ExportCompanyZipAsync_ProducesValidArchiveWithSha256_ExcludesCompanyBAndSecrets()
        {
            string dbName = $"V16B2_Export_{Guid.NewGuid():N}";
            await using var db = CreateInMemoryDb(dbName);
            await SeedTwoCompaniesAsync(db);

            var service = new CompanyBackupService(db, new TestExecutionContext());
            var (zipBytes, fileName) = await service.ExportCompanyZipAsync(1, CancellationToken.None);

            Assert.Matches(new Regex(@"^Alpha_Traders_Backup_\d{8}_\d{6}\.zip$"), fileName);
            Assert.NotEmpty(zipBytes);

            using var ms = new MemoryStream(zipBytes);
            using var archive = new ZipArchive(ms, ZipArchiveMode.Read);

            var manifestEntry = archive.GetEntry("manifest.json");
            var dataEntry = archive.GetEntry("data.json");
            Assert.NotNull(manifestEntry);
            Assert.NotNull(dataEntry);

            byte[] dataBytes;
            await using (var ds = dataEntry!.Open())
            using (var dms = new MemoryStream())
            {
                await ds.CopyToAsync(dms);
                dataBytes = dms.ToArray();
            }

            string manifestJson;
            using (var mrs = new StreamReader(manifestEntry!.Open(), Encoding.UTF8))
            {
                manifestJson = await mrs.ReadToEndAsync();
            }

            var manifest = JsonSerializer.Deserialize<CompanyBackupManifestDto>(
                manifestJson,
                new JsonSerializerOptions { PropertyNameCaseInsensitive = true });

            Assert.NotNull(manifest);
            Assert.Equal("cbk-company-v1", manifest!.FormatVersion);
            Assert.Equal(1, manifest.SourceCompanyId);
            Assert.Equal("Alpha Traders", manifest.CompanyName);
            Assert.Equal("24AAAAA0000A1Z5", manifest.Gstin);
            Assert.Equal(Convert.ToHexStringLower(SHA256.HashData(dataBytes)), manifest.DataSha256);
            Assert.Equal(1, manifest.TableCounts["Companies"]);
            Assert.Equal(1, manifest.TableCounts["FinancialYears"]);
            Assert.Equal(4, manifest.TableCounts["Accounts"]);
            Assert.Equal(1, manifest.TableCounts["Products"]);
            Assert.Equal(1, manifest.TableCounts["Invoices"]);
            Assert.Equal(1, manifest.TableCounts["Journals"]);
            Assert.Equal(2, manifest.TableCounts["JournalLines"]);

            string dataText = Encoding.UTF8.GetString(dataBytes);
            Assert.Contains("Alpha Traders", dataText);
            Assert.Contains("Groundnut Oil 1L", dataText);
            Assert.DoesNotContain("Beta Industries", dataText);
            Assert.DoesNotContain("Beta Exclusive Product", dataText);
            Assert.DoesNotContain("DO_NOT_EXPORT_SECRET_KEY", dataText);
            Assert.DoesNotContain("hashA", dataText); // User PasswordHash excluded
            Assert.DoesNotContain("\"users\":", dataText, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("\"auditLogs\":", dataText, StringComparison.OrdinalIgnoreCase);

            var exportAudit = await db.AuditLogs.IgnoreQueryFilters()
                .FirstOrDefaultAsync(a => a.CompanyId == 1 && a.Action == "Export Company Backup");
            Assert.NotNull(exportAudit);
        }

        [Fact]
        public async Task RestoreAsNew_CreatesNewCompanyWithRemappedIds_AndLeavesExistingCompaniesUntouched()
        {
            string dbName = $"V16B2_RestoreNew_{Guid.NewGuid():N}";
            await using var db = CreateInMemoryDb(dbName);
            await SeedTwoCompaniesAsync(db);

            var service = new CompanyBackupService(db, new TestExecutionContext());
            var (zipBytes, _) = await service.ExportCompanyZipAsync(1, CancellationToken.None);

            await using var zipStream = new MemoryStream(zipBytes);
            var result = await service.RestoreCompanyZipAsync(
                zipStream,
                CompanyRestoreMode.RestoreAsNew,
                targetCompanyId: null,
                overrideCompanyName: null,
                CancellationToken.None);

            Assert.True(result.CompanyId > 2);
            Assert.Equal("Alpha Traders (Restored)", result.CompanyName);
            Assert.Equal(CompanyRestoreMode.RestoreAsNew, result.Mode);
            Assert.Equal(1, result.TableCounts["Invoices"]);
            Assert.True(result.TotalRecordsRestored >= 16);

            // Original Company A & Company B remain intact
            var compA = await db.Companies.IgnoreQueryFilters().AsNoTracking().FirstAsync(c => c.Id == 1);
            var compB = await db.Companies.IgnoreQueryFilters().AsNoTracking().FirstAsync(c => c.Id == 2);
            var compNew = await db.Companies.IgnoreQueryFilters().AsNoTracking().FirstAsync(c => c.Id == result.CompanyId);

            Assert.Equal("Alpha Traders", compA.CompanyName);
            Assert.Equal("Beta Industries", compB.CompanyName);
            Assert.NotEqual(compA.CompanyCode, compNew.CompanyCode);

            // Verify remapped relationships for the new company
            var newFy = await db.FinancialYears.IgnoreQueryFilters().SingleAsync(f => f.CompanyId == result.CompanyId);
            Assert.NotEqual(10, newFy.Id);
            Assert.Equal("2026-27", newFy.YearName);

            var newAccounts = await db.Accounts.IgnoreQueryFilters().Where(a => a.CompanyId == result.CompanyId).ToListAsync();
            Assert.Equal(4, newAccounts.Count);
            var newRootAcc = newAccounts.Single(a => a.AccountCode == "AST-ROOT");
            var newCashAcc = newAccounts.Single(a => a.AccountCode == "CASH-A");
            Assert.Equal(newRootAcc.Id, newCashAcc.ParentAccountId);
            Assert.NotEqual(101, newCashAcc.ParentAccountId);

            var newProduct = await db.Products.IgnoreQueryFilters().SingleAsync(p => p.CompanyId == result.CompanyId);
            Assert.Equal("Groundnut Oil 1L", newProduct.ProductName);
            Assert.NotEqual(140, newProduct.Id);

            var newInvoice = await db.Invoices.IgnoreQueryFilters().SingleAsync(i => i.CompanyId == result.CompanyId);
            var newJournal = await db.Journals.IgnoreQueryFilters().Include(j => j.Lines).SingleAsync(j => j.CompanyId == result.CompanyId);
            Assert.Equal(newJournal.Id, newInvoice.JournalId);
            Assert.Equal(newFy.Id, newInvoice.FinancialYearId);
            Assert.All(newJournal.Lines!, l =>
            {
                Assert.Equal(result.CompanyId, l.CompanyId);
                Assert.Equal(newInvoice.Id, l.InvoiceId);
            });

            var newAttachment = await db.DocumentAttachments.IgnoreQueryFilters().SingleAsync(a => a.CompanyId == result.CompanyId);
            Assert.Equal(newInvoice.Id, newAttachment.EntityId);

            var newAiSetting = await db.CompanyAiSettings.IgnoreQueryFilters().SingleAsync(s => s.CompanyId == result.CompanyId);
            Assert.Null(newAiSetting.EncryptedApiKey);

            // Company B untouched
            Assert.Equal(1, await db.Invoices.IgnoreQueryFilters().CountAsync(i => i.CompanyId == 1));
            Assert.Equal(0, await db.Invoices.IgnoreQueryFilters().CountAsync(i => i.CompanyId == 2));
            Assert.Equal(1, await db.Products.IgnoreQueryFilters().CountAsync(p => p.CompanyId == 2));
        }

        [Fact]
        public async Task RestoreCompanyZipAsync_TamperedDataJson_Throws400BusinessException_AndWritesNothing()
        {
            string dbName = $"V16B2_Tampered_{Guid.NewGuid():N}";
            await using var db = CreateInMemoryDb(dbName);
            await SeedTwoCompaniesAsync(db);

            var service = new CompanyBackupService(db, new TestExecutionContext());
            var (zipBytes, _) = await service.ExportCompanyZipAsync(1, CancellationToken.None);

            // Create a tampered copy of the ZIP modifying data.json without updating manifest.json
            byte[] tamperedZipBytes;
            using (var srcMs = new MemoryStream(zipBytes))
            using (var srcZip = new ZipArchive(srcMs, ZipArchiveMode.Read))
            using (var dstMs = new MemoryStream())
            {
                using (var dstZip = new ZipArchive(dstMs, ZipArchiveMode.Create, leaveOpen: true))
                {
                    foreach (var entry in srcZip.Entries)
                    {
                        var newEntry = dstZip.CreateEntry(entry.FullName);
                        await using var es = entry.Open();
                        await using var ds = newEntry.Open();
                        if (entry.FullName == "data.json")
                        {
                            using var sr = new StreamReader(es, Encoding.UTF8);
                            string original = await sr.ReadToEndAsync();
                            string tampered = original.Replace("Alpha Traders", "Hacked Traders", StringComparison.Ordinal);
                            byte[] tamperedBytes = Encoding.UTF8.GetBytes(tampered);
                            await ds.WriteAsync(tamperedBytes);
                        }
                        else
                        {
                            await es.CopyToAsync(ds);
                        }
                    }
                }
                tamperedZipBytes = dstMs.ToArray();
            }

            int companyCountBefore = await db.Companies.IgnoreQueryFilters().CountAsync();
            int productCountBefore = await db.Products.IgnoreQueryFilters().CountAsync();

            await using var tamperedStream = new MemoryStream(tamperedZipBytes);
            var ex = await Assert.ThrowsAsync<BusinessException>(() =>
                service.RestoreCompanyZipAsync(
                    tamperedStream,
                    CompanyRestoreMode.RestoreAsNew,
                    targetCompanyId: null,
                    overrideCompanyName: null,
                    CancellationToken.None));

            Assert.Equal(400, ex.HttpStatusCode);
            Assert.Equal("BACKUP_CHECKSUM_MISMATCH", ex.ErrorCode);
            Assert.Equal(companyCountBefore, await db.Companies.IgnoreQueryFilters().CountAsync());
            Assert.Equal(productCountBefore, await db.Products.IgnoreQueryFilters().CountAsync());
        }

        [Fact]
        public async Task OverwriteExisting_ReplacesOnlyTargetCompany_AndKeepsOtherCompaniesUntouched()
        {
            string dbName = $"V16B2_Overwrite_{Guid.NewGuid():N}";
            await using var db = CreateInMemoryDb(dbName);
            await SeedTwoCompaniesAsync(db);

            var service = new CompanyBackupService(db, new TestExecutionContext());
            var (zipBytes, _) = await service.ExportCompanyZipAsync(1, CancellationToken.None);

            // Mutate Company A after backup
            var compA = await db.Companies.IgnoreQueryFilters().FirstAsync(c => c.Id == 1);
            compA.CompanyName = "Alpha Mutated Temp";
            db.Products.Add(new Product
            {
                Id = 999,
                CompanyId = 1,
                ProductCode = "EXTRA-99",
                ProductName = "Temporary Extra Product",
                Unit = "PCS",
                SalePrice = 50m,
                IsActive = true
            });
            await db.SaveChangesAsync();
            db.ChangeTracker.Clear();

            Assert.Equal(2, await db.Products.IgnoreQueryFilters().CountAsync(p => p.CompanyId == 1));

            // Overwrite Company A with the snapshot
            await using var zipStream = new MemoryStream(zipBytes);
            var result = await service.RestoreCompanyZipAsync(
                zipStream,
                CompanyRestoreMode.OverwriteExisting,
                targetCompanyId: 1,
                overrideCompanyName: null,
                CancellationToken.None);

            Assert.Equal(1, result.CompanyId);
            Assert.Equal("Alpha Traders", result.CompanyName);
            Assert.Equal(CompanyRestoreMode.OverwriteExisting, result.Mode);

            var compAAfter = await db.Companies.IgnoreQueryFilters().AsNoTracking().FirstAsync(c => c.Id == 1);
            Assert.Equal("Alpha Traders", compAAfter.CompanyName);

            var compAProducts = await db.Products.IgnoreQueryFilters().AsNoTracking().Where(p => p.CompanyId == 1).ToListAsync();
            Assert.Single(compAProducts);
            Assert.Equal("OIL-1L", compAProducts[0].ProductCode);

            // Company B remains completely untouched
            var compB = await db.Companies.IgnoreQueryFilters().AsNoTracking().FirstAsync(c => c.Id == 2);
            var compBProd = await db.Products.IgnoreQueryFilters().AsNoTracking().SingleAsync(p => p.CompanyId == 2);
            var compBJournal = await db.Journals.IgnoreQueryFilters().Include(j => j.Lines).AsNoTracking().SingleAsync(j => j.CompanyId == 2);
            Assert.Equal("Beta Industries", compB.CompanyName);
            Assert.Equal("BETA-ITEM", compBProd.ProductCode);
            Assert.Equal("RCPT-B1", compBJournal.VoucherNo);
            Assert.Equal(2, compBJournal.Lines!.Count);
        }

        [Fact]
        public async Task Controller_EnforcesAuthorizationAndReturnsZipFile()
        {
            string dbName = $"V16B2_Ctrl_{Guid.NewGuid():N}";
            await using var db = CreateInMemoryDb(dbName);
            await SeedTwoCompaniesAsync(db);

            var service = new CompanyBackupService(db, new TestExecutionContext());

            // Admin of Company 2 cannot export Company 1
            var adminComp2Ctrl = new CompanyBackupController(
                service,
                new StubCurrentUserService(companyId: 2, role: Roles.Admin));
            var forbidResult = await adminComp2Ctrl.ExportCompanyBackup(1, CancellationToken.None);
            Assert.IsType<ForbidResult>(forbidResult);

            // Admin of Company 1 can export Company 1
            var adminComp1Ctrl = new CompanyBackupController(
                service,
                new StubCurrentUserService(companyId: 1, role: Roles.Admin));
            var okFile = await adminComp1Ctrl.ExportCompanyBackup(1, CancellationToken.None);
            var fileResult = Assert.IsType<FileContentResult>(okFile);
            Assert.Equal("application/zip", fileResult.ContentType);
            Assert.EndsWith(".zip", fileResult.FileDownloadName);
            Assert.NotEmpty(fileResult.FileContents);

            // Verify Restore endpoint requires RequireSuperAdmin
            var restoreMethod = typeof(CompanyBackupController).GetMethod(nameof(CompanyBackupController.RestoreCompanyBackup));
            Assert.NotNull(restoreMethod);
            var authAttr = restoreMethod!.GetCustomAttribute<AuthorizeAttribute>();
            Assert.NotNull(authAttr);
            Assert.Equal("RequireSuperAdmin", authAttr!.Policy);

            var reqLimitAttr = restoreMethod.GetCustomAttribute<RequestSizeLimitAttribute>();
            Assert.NotNull(reqLimitAttr);

            // Missing company returns 404
            var superAdminCtrl = new CompanyBackupController(
                service,
                new StubCurrentUserService(companyId: 1, role: Roles.SuperAdmin));
            var missingRes = await superAdminCtrl.ExportCompanyBackup(9999, CancellationToken.None);
            var objRes = Assert.IsType<ObjectResult>(missingRes);
            Assert.Equal(404, objRes.StatusCode);
        }
    }
}
