using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using CheckBook.Application.AI;
using CheckBook.Application.Inventory.DTOs;
using CheckBook.Application.Masters.DTOs;
using CheckBook.Application.Sales.DTOs;
using CheckBook.Domain.Accounting;
using CheckBook.Domain.Common.Exceptions;
using CheckBook.Domain.Inventory;
using CheckBook.Domain.Masters;
using CheckBook.Domain.Sales;
using CheckBook.Infrastructure.Accounting.Services;
using CheckBook.Infrastructure.Masters.Services;
using CheckBook.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Moq;
using Xunit;

namespace CheckBook.Tests.Unit
{
    public class V21BulkImportAndOpeningBalanceTests
    {
        private static ApplicationDbContext CreateDbContext()
        {
            var options = new DbContextOptionsBuilder<ApplicationDbContext>()
                .UseInMemoryDatabase(databaseName: Guid.NewGuid().ToString())
                .ConfigureWarnings(w => w.Ignore(InMemoryEventId.TransactionIgnoredWarning))
                .Options;

            return new ApplicationDbContext(options, new MockCurrentUserService());
        }

        private static async Task<(FinancialYear Fy, Warehouse Wh)> SeedCompanyContextAsync(
            ApplicationDbContext db,
            int companyId = 1)
        {
            var fy = new FinancialYear
            {
                CompanyId = companyId,
                YearName = "2026-2027",
                StartDate = new DateTime(2026, 4, 1, 0, 0, 0, DateTimeKind.Utc),
                EndDate = new DateTime(2027, 3, 31, 0, 0, 0, DateTimeKind.Utc),
                IsCurrent = true,
                IsClosed = false
            };
            var wh = new Warehouse
            {
                CompanyId = companyId,
                WarehouseCode = "MAIN",
                WarehouseName = "Main Warehouse",
                IsActive = true
            };
            db.FinancialYears.Add(fy);
            db.Warehouses.Add(wh);
            db.AccountGroups.AddRange(
                new AccountGroup { CompanyId = companyId, GroupName = "Sundry Debtors", Nature = "Asset", IsActive = true },
                new AccountGroup { CompanyId = companyId, GroupName = "Sundry Creditors", Nature = "Liability", IsActive = true },
                new AccountGroup { CompanyId = companyId, GroupName = "Bank Accounts", Nature = "Asset", IsActive = true },
                new AccountGroup { CompanyId = companyId, GroupName = "Capital Account", Nature = "Liability", IsActive = true }
            );
            await db.SaveChangesAsync();
            return (fy, wh);
        }

        private static BulkImportService CreateBulkImportService(ApplicationDbContext db)
        {
            var obService = new OpeningBalancePostingService(db);
            var accountService = new AccountService(db, openingBalancePostingService: obService);
            var partyService = new PartyService(db, obService);
            var productService = new ProductService(db);
            var aiMock = new Mock<IAiModelProvider>();
            return new BulkImportService(
                db,
                productService,
                partyService,
                aiMock.Object,
                logger: null,
                accountService: accountService,
                openingBalancePostingService: obService);
        }

        [Fact]
        public async Task OpeningBalancePostingService_Unifies_Single_OpeningBalanceEquity_Across_Party_And_Account()
        {
            await using var db = CreateDbContext();
            await SeedCompanyContextAsync(db);

            var obService = new OpeningBalancePostingService(db);
            var partyService = new PartyService(db, obService);
            var accountService = new AccountService(db, openingBalancePostingService: obService);

            await partyService.CreatePartyAsync(new PartyCreateDto
            {
                CompanyId = 1,
                PartyName = "Alpha Traders",
                PartyType = "Customer",
                OpeningBalance = 10000m,
                OpeningBalanceType = "Dr"
            }, "tester");

            await accountService.CreateAccountAsync(new Account
            {
                CompanyId = 1,
                AccountCode = "BNK-01",
                AccountName = "HDFC Current",
                AccountGroup = "Bank Accounts",
                Nature = AccountNature.Debit,
                OpeningBalance = 25000m,
                OpeningBalanceType = "Dr",
                IsActive = true
            });

            var equityAccounts = await db.Accounts
                .Where(a => a.CompanyId == 1 &&
                            (a.AccountCode == "EQ-OBE" ||
                             a.AccountCode == "EQT-OB" ||
                             a.AccountName == "Opening Balance Equity"))
                .ToListAsync();

            Assert.Single(equityAccounts);
            Assert.Equal("EQ-OBE", equityAccounts[0].AccountCode);
        }

        [Fact]
        public async Task BulkImport_MigrationMode_Requires_OpeningDate_And_Validates_FY()
        {
            await using var db = CreateDbContext();
            await SeedCompanyContextAsync(db);
            var svc = CreateBulkImportService(db);

            var reqMissingDate = new BulkImportCommitRequestDto
            {
                EntityType = "Customer",
                MigrationMode = true,
                AtomicAllOrNothing = true,
                Rows =
                [
                    new BulkImportRowDto
                    {
                        RowNumber = 2,
                        OriginalRowNumber = 2,
                        PartyName = "Beta Corp",
                        OpeningBalance = 5000m,
                        OpeningBalanceType = "Dr"
                    }
                ]
            };

            await Assert.ThrowsAsync<ValidationException>(() =>
                svc.CommitAsync(1, "admin", reqMissingDate));

            var reqOutOfFy = new BulkImportCommitRequestDto
            {
                EntityType = "Customer",
                MigrationMode = true,
                AtomicAllOrNothing = true,
                OpeningDate = new DateTime(2025, 1, 1, 0, 0, 0, DateTimeKind.Utc),
                Rows = reqMissingDate.Rows
            };

            await Assert.ThrowsAsync<ValidationException>(() =>
                svc.CommitAsync(1, "admin", reqOutOfFy));
        }

        [Fact]
        public async Task BulkImport_StrictNumericParsing_Rejects_Invalid_Amounts()
        {
            await using var db = CreateDbContext();
            await SeedCompanyContextAsync(db);
            var svc = CreateBulkImportService(db);

            var csv = new StringBuilder()
                .AppendLine("PartyName,City,OpeningBalance,DrCr")
                .AppendLine("Invalid Amount Co,Surat,ABC123,Dr")
                .ToString();

            var parsed = await svc.ParseAsync(
                1,
                "Customer",
                Encoding.UTF8.GetBytes(csv),
                "customers.csv",
                "text/csv");

            Assert.Single(parsed.Rows);
            Assert.NotEmpty(parsed.Rows[0].ValidationErrors);
            Assert.Contains(parsed.Rows[0].ValidationErrors, e => e.Contains("Invalid Opening Balance", StringComparison.OrdinalIgnoreCase));
        }

        [Fact]
        public async Task BulkImport_Creates_PartyAlias_Without_Overwriting_ContactPerson_And_Flags_Gstin_Review()
        {
            await using var db = CreateDbContext();
            await SeedCompanyContextAsync(db);
            var svc = CreateBulkImportService(db);

            var csv = new StringBuilder()
                .AppendLine("PartyName,Trader Name,ContactPerson,GSTIN,MobileNo,Area,Pincode,PAN,OpeningBalance,DrCr")
                .AppendLine("Shree Ganesh Enterprises,Ganesh Old Name,Ramesh Bhai,24ABCDE1234F1Z5,9876543210,Ring Road,395002,ABCDE1234F,15000,Dr")
                .ToString();

            var parsed = await svc.ParseAsync(1, "Customer", Encoding.UTF8.GetBytes(csv), "parties.csv", "text/csv");
            Assert.Single(parsed.Rows);
            Assert.Equal(2, parsed.Rows[0].OriginalRowNumber);
            Assert.Equal("Ganesh Old Name", parsed.Rows[0].AliasName);
            Assert.Equal("Ramesh Bhai", parsed.Rows[0].ContactPerson);
            Assert.Equal("Ring Road", parsed.Rows[0].Area);
            Assert.Equal("395002", parsed.Rows[0].Pincode);
            Assert.Equal("ABCDE1234F", parsed.Rows[0].PAN);

            var commitRes = await svc.CommitAsync(1, "admin", new BulkImportCommitRequestDto
            {
                EntityType = "Customer",
                MigrationMode = true,
                AtomicAllOrNothing = true,
                OpeningDate = new DateTime(2026, 4, 1, 0, 0, 0, DateTimeKind.Utc),
                IdempotencyKey = "batch-alias-1",
                Rows = parsed.Rows
            });

            Assert.Equal(1, commitRes.ImportedCount);
            var party = await db.Parties.FirstAsync(p => p.PartyName == "Shree Ganesh Enterprises");
            Assert.Equal("Ramesh Bhai", party.ContactPerson);
            Assert.Equal("Ring Road", party.Area);

            var alias = await db.PartyAliases.FirstOrDefaultAsync(a => a.PartyId == party.Id);
            Assert.NotNull(alias);
            Assert.Equal("Ganesh Old Name", alias!.AliasName);

            // Second parse with different name but same GSTIN flags PotentialDuplicateReview (never auto-merged)
            var csvReview = new StringBuilder()
                .AppendLine("PartyName,GSTIN,MobileNo")
                .AppendLine("Ganesh New Branch,24ABCDE1234F1Z5,9999999999")
                .ToString();
            var parsedReview = await svc.ParseAsync(1, "Customer", Encoding.UTF8.GetBytes(csvReview), "review.csv", "text/csv");
            Assert.True(parsedReview.Rows[0].NeedsReview);
            Assert.Equal("PotentialDuplicateReview", parsedReview.Rows[0].MatchStatus);
            Assert.False(parsedReview.Rows[0].IsDuplicate);
        }

        [Fact]
        public async Task BulkImport_Account_And_IdempotencyKey_Prevents_Duplicate_Commit()
        {
            await using var db = CreateDbContext();
            await SeedCompanyContextAsync(db);
            var svc = CreateBulkImportService(db);

            var csv = new StringBuilder()
                .AppendLine("AccountName,AccountCode,AccountGroup,OpeningBalance,DrCr")
                .AppendLine("Petty Cash,CASH-01,Bank Accounts,5000,Dr")
                .AppendLine("Owner Capital,CAP-01,Capital Account,5000,Cr")
                .ToString();

            var parsed = await svc.ParseAsync(1, "Account", Encoding.UTF8.GetBytes(csv), "accounts.csv", "text/csv");
            Assert.Equal(2, parsed.Rows.Count);

            var request = new BulkImportCommitRequestDto
            {
                EntityType = "Account",
                MigrationMode = true,
                AtomicAllOrNothing = true,
                OpeningDate = new DateTime(2026, 4, 1, 0, 0, 0, DateTimeKind.Utc),
                FileName = "accounts.csv",
                IdempotencyKey = "idem-acc-001",
                Rows = parsed.Rows
            };

            var first = await svc.CommitAsync(1, "admin", request);
            Assert.Equal(2, first.ImportedCount);
            Assert.NotNull(first.ReconciliationSummary);
            Assert.Equal(5000m, first.ReconciliationSummary!.TotalOpeningDebit);
            Assert.Equal(5000m, first.ReconciliationSummary.TotalOpeningCredit);
            Assert.Equal(0m, first.ReconciliationSummary.BalanceDifference);

            // Second commit with same IdempotencyKey returns cached batch without creating duplicates
            var second = await svc.CommitAsync(1, "admin", request);
            Assert.Equal(2, second.ImportedCount);
            Assert.Equal(first.ReconciliationSummary.BatchId, second.ReconciliationSummary!.BatchId);
            Assert.Equal(1, await db.ImportBatches.CountAsync(b => b.CompanyId == 1 && b.IdempotencyKey == "idem-acc-001"));
        }

        [Fact]
        public async Task BulkImport_AtomicAllOrNothing_Throws_On_Any_Error()
        {
            await using var db = CreateDbContext();
            await SeedCompanyContextAsync(db);
            var svc = CreateBulkImportService(db);

            var req = new BulkImportCommitRequestDto
            {
                EntityType = "Account",
                AtomicAllOrNothing = true,
                Rows =
                [
                    new BulkImportRowDto
                    {
                        RowNumber = 2,
                        OriginalRowNumber = 2,
                        AccountName = "Valid Cash",
                        AccountGroup = "Bank Accounts",
                        OpeningBalance = 1000m
                    },
                    new BulkImportRowDto
                    {
                        RowNumber = 3,
                        OriginalRowNumber = 3,
                        AccountName = "Bad Group Account",
                        AccountGroup = "NonExistentGroup",
                        OpeningBalance = 1000m
                    }
                ]
            };

            await Assert.ThrowsAsync<ValidationException>(() => svc.CommitAsync(1, "admin", req));
            Assert.Empty(await db.ImportBatches.ToListAsync());
        }

        [Fact]
        public async Task ProductService_OpeningStock_Requires_Active_FY_And_Warehouse()
        {
            await using var db = CreateDbContext();
            var productService = new ProductService(db);

            // Missing FY -> throws ValidationException
            await Assert.ThrowsAsync<ValidationException>(() => productService.CreateProductAsync(new ProductCreateDto
            {
                ProductName = "Item 1",
                ProductCode = "ITM-1",
                IsStockItem = true,
                OpeningStock = 10m,
                PurchasePrice = 100m,
                SalePrice = 120m
            }, 1));

            // Add FY without Warehouse -> throws ValidationException
            db.FinancialYears.Add(new FinancialYear
            {
                CompanyId = 1,
                YearName = "2026-2027",
                StartDate = new DateTime(2026, 4, 1, 0, 0, 0, DateTimeKind.Utc),
                EndDate = new DateTime(2027, 3, 31, 0, 0, 0, DateTimeKind.Utc),
                IsCurrent = true,
                IsClosed = false
            });
            await db.SaveChangesAsync();

            await Assert.ThrowsAsync<ValidationException>(() => productService.CreateProductAsync(new ProductCreateDto
            {
                ProductName = "Item 1",
                ProductCode = "ITM-1",
                IsStockItem = true,
                OpeningStock = 10m,
                PurchasePrice = 100m,
                SalePrice = 120m
            }, 1));
        }
    }
}
