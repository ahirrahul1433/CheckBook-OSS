using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using CheckBook.Application.AI;
using CheckBook.Application.Accounting.DTOs;
using CheckBook.Application.Inventory.DTOs;
using CheckBook.Application.Masters.DTOs;
using CheckBook.Application.Sales.DTOs;
using CheckBook.Domain.Accounting;
using CheckBook.Domain.Common.Exceptions;
using CheckBook.Domain.Inventory;
using CheckBook.Domain.Masters;
using CheckBook.Domain.Taxation;
using CheckBook.Infrastructure.Masters.Services;
using CheckBook.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Moq;
using Xunit;

namespace CheckBook.Tests.Unit
{
    public class V16U5BulkImportAndOpeningDateTests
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
            await db.SaveChangesAsync();
            return (fy, wh);
        }

        [Fact]
        public async Task BulkImport_FirmName_With_DrCr_Cr_Parses_And_Commits_Positive_OpeningBalance_With_Cr_Type()
        {
            using var db = CreateDbContext();
            await SeedCompanyContextAsync(db);

            var partyService = new PartyService(db);
            var productService = new ProductService(db);
            var aiMock = new Mock<IAiModelProvider>();
            var bulkImport = new BulkImportService(db, productService, partyService, aiMock.Object);

            var csv = new StringBuilder()
                .AppendLine("FirmName,City,OpeningBalance,DrCr")
                .AppendLine("Shree Ganesh Traders,Rajkot,15000,Cr")
                .AppendLine("Patel Agro Agency,Ahmedabad,8500,Dr")
                .ToString();

            var parsed = await bulkImport.ParseAsync(
                companyId: 1,
                entityType: "Customer",
                fileBytes: Encoding.UTF8.GetBytes(csv),
                fileName: "customers.csv",
                contentType: "text/csv");

            Assert.Equal(2, parsed.Rows.Count);
            Assert.Equal("Shree Ganesh Traders", parsed.Rows[0].PartyName);
            Assert.Equal(-15000m, parsed.Rows[0].OpeningBalance);
            Assert.Equal("Patel Agro Agency", parsed.Rows[1].PartyName);
            Assert.Equal(8500m, parsed.Rows[1].OpeningBalance);

            var commitRes = await bulkImport.CommitAsync(
                companyId: 1,
                username: "tester",
                new BulkImportCommitRequestDto
                {
                    EntityType = "Customer",
                    Rows = parsed.Rows
                });

            Assert.Equal(2, commitRes.ImportedCount);
            Assert.Equal(0, commitRes.SkippedCount);
            Assert.Empty(commitRes.Errors);

            var crParty = await db.Parties.FirstAsync(p => p.PartyName == "Shree Ganesh Traders");
            Assert.Equal(15000m, crParty.OpeningBalance);
            Assert.Equal("Cr", crParty.OpeningBalanceType);

            var crAccount = await db.Accounts.FindAsync(crParty.AccountId);
            Assert.NotNull(crAccount);
            Assert.Equal(15000m, crAccount!.OpeningBalance);
            Assert.Equal("Cr", crAccount.OpeningBalanceType);

            var crObLine = await db.JournalLines
                .Include(l => l.Journal)
                .FirstAsync(l => l.AccountId == crParty.AccountId && l.Journal!.IsOpening && l.Journal.Status == JournalStatus.Posted);
            Assert.Equal(0m, crObLine.Debit);
            Assert.Equal(15000m, crObLine.Credit);

            var drParty = await db.Parties.FirstAsync(p => p.PartyName == "Patel Agro Agency");
            Assert.Equal(8500m, drParty.OpeningBalance);
            Assert.Equal("Dr", drParty.OpeningBalanceType);
        }

        [Fact]
        public async Task Party_OpeningBalanceDate_Posts_On_Chosen_Date_And_Defaults_To_FyStart_When_Null()
        {
            using var db = CreateDbContext();
            var (fy, _) = await SeedCompanyContextAsync(db);
            var service = new PartyService(db);

            var customDate = new DateTime(2026, 7, 15, 0, 0, 0, DateTimeKind.Utc);
            var partyWithDate = await service.CreatePartyAsync(new PartyCreateDto
            {
                CompanyId = 1,
                PartyName = "Mid-Year Party",
                PartyType = "Customer",
                OpeningBalance = 12000m,
                OpeningBalanceType = "Dr",
                OpeningBalanceDate = customDate,
                RegistrationType = RegistrationType.Unregistered
            }, "tester");

            var customJournal = await db.Journals
                .FirstAsync(j => j.CompanyId == 1 && j.VoucherNo == $"OB-PTY-{partyWithDate.Id}" && j.Status == JournalStatus.Posted);
            Assert.Equal(customDate.Date, customJournal.VoucherDate.Date);
            Assert.Equal(DateTimeKind.Utc, customJournal.VoucherDate.Kind);

            // Updating to a new OpeningBalanceDate reverses the old journal and reposts on the new date
            var updatedDate = new DateTime(2026, 9, 1, 0, 0, 0, DateTimeKind.Utc);
            await service.UpdatePartyAsync(partyWithDate.Id, new PartyCreateDto
            {
                CompanyId = 1,
                PartyName = "Mid-Year Party",
                PartyType = "Customer",
                OpeningBalance = 12000m,
                OpeningBalanceType = "Dr",
                OpeningBalanceDate = updatedDate,
                RegistrationType = RegistrationType.Unregistered
            }, "tester");

            var reversedOld = await db.Journals.FindAsync(customJournal.Id);
            Assert.Equal(JournalStatus.Reversed, reversedOld!.Status);

            var reposted = await db.Journals
                .Where(j => j.CompanyId == 1 && j.IsOpening && !j.IsReversal && j.Status == JournalStatus.Posted && j.VoucherNo.StartsWith($"OB-PTY-{partyWithDate.Id}"))
                .SingleAsync();
            Assert.Equal(updatedDate.Date, reposted.VoucherDate.Date);

            // Null OpeningBalanceDate defaults to fy.StartDate
            var partyDefault = await service.CreatePartyAsync(new PartyCreateDto
            {
                CompanyId = 1,
                PartyName = "FY Start Party",
                PartyType = "Customer",
                OpeningBalance = 5000m,
                OpeningBalanceType = "Dr",
                OpeningBalanceDate = null,
                RegistrationType = RegistrationType.Unregistered
            }, "tester");

            var defaultJournal = await db.Journals
                .FirstAsync(j => j.CompanyId == 1 && j.VoucherNo == $"OB-PTY-{partyDefault.Id}" && j.Status == JournalStatus.Posted);
            Assert.Equal(fy.StartDate.Date, defaultJournal.VoucherDate.Date);

            // Out-of-FY OpeningBalanceDate throws ValidationException
            await Assert.ThrowsAsync<ValidationException>(() => service.CreatePartyAsync(new PartyCreateDto
            {
                CompanyId = 1,
                PartyName = "Out of FY Party",
                PartyType = "Customer",
                OpeningBalance = 1000m,
                OpeningBalanceType = "Dr",
                OpeningBalanceDate = new DateTime(2025, 12, 1, 0, 0, 0, DateTimeKind.Utc),
                RegistrationType = RegistrationType.Unregistered
            }, "tester"));
        }

        [Fact]
        public async Task Account_OpeningBalanceDate_Posts_On_Chosen_Date_And_Defaults_To_FyStart_When_Null()
        {
            using var db = CreateDbContext();
            var (fy, _) = await SeedCompanyContextAsync(db);
            var service = new AccountService(db);

            var chosenDate = new DateTime(2026, 6, 10, 0, 0, 0, DateTimeKind.Utc);
            var accCustom = new Account
            {
                CompanyId = 1,
                AccountCode = "ACC-C1",
                AccountName = "HDFC Bank",
                AccountGroup = "Bank Accounts",
                OpeningBalance = 50000m,
                OpeningBalanceType = "Dr",
                Nature = AccountNature.Debit,
                IsActive = true
            };
            await service.CreateAccountAsync(accCustom, chosenDate);

            var customJournal = await db.Journals
                .FirstAsync(j => j.CompanyId == 1 && j.VoucherNo == $"OB-ACC-{accCustom.Id}" && j.Status == JournalStatus.Posted);
            Assert.Equal(chosenDate.Date, customJournal.VoucherDate.Date);

            var newDate = new DateTime(2026, 8, 20, 0, 0, 0, DateTimeKind.Utc);
            await service.UpdateAccountAsync(accCustom, new AccountDto
            {
                Id = accCustom.Id,
                AccountCode = accCustom.AccountCode,
                AccountName = accCustom.AccountName,
                AccountGroup = accCustom.AccountGroup,
                IsActive = true,
                OpeningBalance = 50000m,
                OpeningBalanceType = "Dr"
            }, newDate);

            var oldAfterUpdate = await db.Journals.FindAsync(customJournal.Id);
            Assert.Equal(JournalStatus.Reversed, oldAfterUpdate!.Status);
            var latestAccJournal = await db.Journals
                .Where(j => j.CompanyId == 1 && j.IsOpening && !j.IsReversal && j.Status == JournalStatus.Posted && j.VoucherNo.StartsWith($"OB-ACC-{accCustom.Id}"))
                .SingleAsync();
            Assert.Equal(newDate.Date, latestAccJournal.VoucherDate.Date);

            var accDefault = new Account
            {
                CompanyId = 1,
                AccountCode = "ACC-D1",
                AccountName = "Cash in Hand",
                AccountGroup = "Cash-in-hand",
                OpeningBalance = 10000m,
                OpeningBalanceType = "Dr",
                Nature = AccountNature.Debit,
                IsActive = true
            };
            await service.CreateAccountAsync(accDefault);

            var defaultJournal = await db.Journals
                .FirstAsync(j => j.CompanyId == 1 && j.VoucherNo == $"OB-ACC-{accDefault.Id}" && j.Status == JournalStatus.Posted);
            Assert.Equal(fy.StartDate.Date, defaultJournal.VoucherDate.Date);
        }

        [Fact]
        public async Task Product_OpeningStockDate_Posts_Adjustment_And_Layer_On_Chosen_Date_And_Defaults_To_FyStart()
        {
            using var db = CreateDbContext();
            var (fy, _) = await SeedCompanyContextAsync(db);
            var service = new ProductService(db);

            var chosenStockDate = new DateTime(2026, 5, 18, 0, 0, 0, DateTimeKind.Utc);
            var customProdId = await service.CreateProductAsync(new ProductCreateDto
            {
                ProductCode = "PRD-CUST-1",
                ProductName = "Groundnut Oil 15L",
                PurchasePrice = 2000m,
                SalePrice = 2400m,
                GSTPercent = 5m,
                OpeningStock = 20m,
                OpeningStockDate = chosenStockDate,
                IsStockItem = true
            }, companyId: 1);

            var customAdj = await db.StockAdjustments.FirstAsync(a => a.AdjustmentNo == $"OB-PRD-{customProdId}");
            Assert.Equal(chosenStockDate.Date, customAdj.AdjustmentDate.Date);
            var customLayer = await db.InventoryLayers.FirstAsync(l => l.ProductId == customProdId);
            Assert.Equal(chosenStockDate.Date, customLayer.LayerDate.Date);

            var defaultProdId = await service.CreateProductAsync(new ProductCreateDto
            {
                ProductCode = "PRD-DEF-1",
                ProductName = "Cottonseed Oil 15L",
                PurchasePrice = 1800m,
                SalePrice = 2100m,
                GSTPercent = 5m,
                OpeningStock = 10m,
                OpeningStockDate = null,
                IsStockItem = true
            }, companyId: 1);

            var defaultAdj = await db.StockAdjustments.FirstAsync(a => a.AdjustmentNo == $"OB-PRD-{defaultProdId}");
            Assert.Equal(fy.StartDate.Date, defaultAdj.AdjustmentDate.Date);
            var defaultLayer = await db.InventoryLayers.FirstAsync(l => l.ProductId == defaultProdId);
            Assert.Equal(fy.StartDate.Date, defaultLayer.LayerDate.Date);

            await Assert.ThrowsAsync<ValidationException>(() => service.CreateProductAsync(new ProductCreateDto
            {
                ProductCode = "PRD-BAD-1",
                ProductName = "Out Of FY Item",
                PurchasePrice = 100m,
                SalePrice = 120m,
                GSTPercent = 5m,
                OpeningStock = 5m,
                OpeningStockDate = new DateTime(2028, 1, 1, 0, 0, 0, DateTimeKind.Utc),
                IsStockItem = true
            }, companyId: 1));
        }
    }
}
