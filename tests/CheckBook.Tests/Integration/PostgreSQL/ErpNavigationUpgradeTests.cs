using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using CheckBook.Application.Accounting.DTOs;
using CheckBook.Application.Inventory.DTOs;
using CheckBook.Application.Sales.DTOs;
using CheckBook.Domain.Accounting;
using CheckBook.Domain.Common.Exceptions;
using CheckBook.Domain.Inventory;
using CheckBook.Domain.Masters;
using CheckBook.Domain.Sales;
using CheckBook.Domain.Taxation;
using CheckBook.Infrastructure.Accounting.Services;
using CheckBook.Infrastructure.Masters.Services;
using CheckBook.Infrastructure.Persistence;
using CheckBook.Infrastructure.Sales.Reports.Services;
using CheckBook.Infrastructure.Sales.Services;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace CheckBook.Tests.Integration.PostgreSQL
{
    [Trait("Category", "Integration")]
    [Trait("Category", "PostgreSQL")]
    public class ErpNavigationUpgradeTests : PostgreSQLIntegrationTestBase
    {
        private static async Task<(Company company, FinancialYear fy, Warehouse wh)> SeedBasicCompanyAsync(ApplicationDbContext db, int companyId)
        {
            var company = new Company
            {
                Id = companyId,
                CompanyName = $"Test Co {companyId}",
                CompanyCode = $"TC{companyId}",
                StateCode = "24",
                IsActive = true
            };
            db.Companies.Add(company);

            var fy = new FinancialYear
            {
                CompanyId = companyId,
                YearName = "2026-27",
                StartDate = new DateTime(2026, 4, 1, 0, 0, 0, DateTimeKind.Utc),
                EndDate = new DateTime(2027, 3, 31, 0, 0, 0, DateTimeKind.Utc),
                IsCurrent = true,
                IsClosed = false
            };
            db.FinancialYears.Add(fy);

            var wh = new Warehouse
            {
                CompanyId = companyId,
                WarehouseCode = "MAIN",
                WarehouseName = "Main Warehouse",
                IsActive = true
            };
            db.Warehouses.Add(wh);

            var accounts = new[]
            {
                new Account { CompanyId = companyId, AccountCode = "INC001", AccountName = "Sales", AccountGroup = "Direct Incomes", IsSystem = true, IsActive = true },
                new Account { CompanyId = companyId, AccountCode = "EXP001", AccountName = "Purchase", AccountGroup = "Direct Expenses", IsSystem = true, IsActive = true },
                new Account { CompanyId = companyId, AccountCode = "AST003", AccountName = "Inventory", AccountGroup = "Current Assets", IsSystem = true, IsActive = true },
                new Account { CompanyId = companyId, AccountCode = "EXP006", AccountName = "COGS", AccountGroup = "Direct Expenses", IsSystem = true, IsActive = true },
                new Account { CompanyId = companyId, AccountCode = "LIA005", AccountName = "Output CGST", AccountGroup = "Duties & Taxes", IsSystem = true, IsActive = true },
                new Account { CompanyId = companyId, AccountCode = "LIA006", AccountName = "Output SGST", AccountGroup = "Duties & Taxes", IsSystem = true, IsActive = true },
                new Account { CompanyId = companyId, AccountCode = "LIA007", AccountName = "Output IGST", AccountGroup = "Duties & Taxes", IsSystem = true, IsActive = true },
                new Account { CompanyId = companyId, AccountCode = "INC003", AccountName = "Round Off", AccountGroup = "Indirect Expenses", IsSystem = true, IsActive = true },
                new Account { CompanyId = companyId, AccountCode = "EQT001", AccountName = "Capital", AccountGroup = "Capital Account", IsSystem = true, IsActive = true },
                new Account { CompanyId = companyId, AccountCode = "AST001", AccountName = "Cash in Hand", AccountGroup = "Cash-in-hand", IsSystem = true, IsActive = true },
            };
            db.Accounts.AddRange(accounts);
            await db.SaveChangesAsync();

            return (company, fy, wh);
        }

        [Fact]
        public async Task NegativeStockSale_BlockedWhenFalse_AllowedWhenTrue_AndReversedCleanly()
        {
            int companyId = GenerateUniqueCompanyId();
            var ctx = CreateExecutionContext(companyId);
            using var db = GetDbContext(ctx);

            var (_, fy, _) = await SeedBasicCompanyAsync(db, companyId);

            var partySvc = new PartyService(db);
            var customer = await partySvc.CreatePartyAsync(new PartyCreateDto
            {
                CompanyId = companyId,
                PartyName = "Kiran Traders",
                PartyType = "Customer",
                StateCode = "24"
            }, "tester");

            var productSvc = new ProductService(db);
            int productId = await productSvc.CreateProductAsync(new ProductCreateDto
            {
                CompanyId = companyId,
                ProductCode = "OIL-1L",
                ProductName = "Groundnut Oil 1L",
                PurchasePrice = 150,
                SalePrice = 180,
                GSTPercent = 5,
                OpeningStock = 2
            }, companyId);

            var seqSvc = new PostgresFakeSequenceService();
            var lockSvc = new PostgresFakePeriodLockService();
            var auditSvc = new CheckBook.Tests.Unit.Services.MockAuditService();
            var invoiceSvc = new InvoiceService(db, seqSvc, lockSvc, auditSvc);

            var blockedDto = new InvoiceCreateDto
            {
                CompanyId = companyId,
                FinancialYearId = fy.Id,
                InvoiceType = "Sales",
                InvoiceDate = DateTime.UtcNow,
                PartyId = customer.Id,
                AllowNegativeStock = false,
                Items = new List<InvoiceItemCreateDto>
                {
                    new() { ProductId = productId, Quantity = 5, Rate = 180, GSTPercent = 5 }
                }
            };

            await Assert.ThrowsAsync<InvalidOperationException>(() =>
                invoiceSvc.CreateInvoiceAsync(blockedDto, companyId, "tester"));

            // Now allow negative stock
            blockedDto.AllowNegativeStock = true;
            int invoiceId = await invoiceSvc.CreateInvoiceAsync(blockedDto, companyId, "tester");
            Assert.True(invoiceId > 0);

            var prodAfterSale = await db.Products.AsNoTracking().FirstAsync(p => p.Id == productId);
            Assert.Equal(-3m, prodAfterSale.CurrentStock);

            // Cancel and verify stock restores cleanly
            await invoiceSvc.CancelInvoiceAsync(invoiceId, companyId, "tester");
            var prodAfterCancel = await db.Products.AsNoTracking().FirstAsync(p => p.Id == productId);
            Assert.Equal(2m, prodAfterCancel.CurrentStock);
        }

        [Fact]
        public async Task UnifiedAccountParty_PersistsNewFields_AndAccountGroupCrudWorks()
        {
            int companyId = GenerateUniqueCompanyId();
            var ctx = CreateExecutionContext(companyId);
            using var db = GetDbContext(ctx);
            await SeedBasicCompanyAsync(db, companyId);

            var accSvc = new AccountService(db);
            var groups = (await accSvc.GetAccountGroupsAsync(companyId)).ToList();
            Assert.Equal(17, groups.Count);
            Assert.Contains(groups, g => g.GroupName == "Sales Accounts" && g.IsSystem);
            Assert.DoesNotContain(groups, g => g.GroupName == "Partner Remuneration");

            var customGroup = await accSvc.CreateAccountGroupAsync(companyId, new AccountGroupCreateUpdateDto
            {
                GroupName = "Majoor & Labour",
                Nature = "Expense",
                ParentGroupName = "Direct Expenses"
            });
            Assert.Equal("Majoor & Labour", customGroup.GroupName);

            var partySvc = new PartyService(db);
            var created = await partySvc.CreatePartyAsync(new PartyCreateDto
            {
                CompanyId = companyId,
                PartyName = "Patel Agro Firm",
                ContactPerson = "Ramesh Patel",
                PartyType = "Customer",
                AccountGroup = "Sundry Debtors",
                Area = "Gondal Road",
                City = "Rajkot",
                State = "Gujarat",
                PAN = "ABCDE1234F",
                OpeningBalance = 5000m,
                OpeningBalanceType = "Dr"
            }, "tester");

            Assert.Equal("ABCDE1234F", created.PAN);
            Assert.Equal("Gondal Road", created.Area);
            Assert.Equal("Sundry Debtors", created.AccountGroup);
            Assert.Equal("Dr", created.OpeningBalanceType);

            var linkedAcc = await db.Accounts.FindAsync(created.AccountId);
            Assert.NotNull(linkedAcc);
            Assert.Equal("Sundry Debtors", linkedAcc!.AccountGroup);

            await accSvc.DeleteAccountGroupAsync(customGroup.Id, companyId);
        }

        [Fact]
        public async Task FmcgProduct_PersistsNewFields_AndCategoryGroupCrudWorks()
        {
            int companyId = GenerateUniqueCompanyId();
            var ctx = CreateExecutionContext(companyId);
            using var db = GetDbContext(ctx);
            await SeedBasicCompanyAsync(db, companyId);

            var prodSvc = new ProductService(db);
            var cat = await prodSvc.CreateCategoryAsync(companyId, new ProductMasterNameDto { Name = "Edible Oils", Description = "FMCG Oils" });
            var grp = await prodSvc.CreateGroupAsync(companyId, new ProductMasterNameDto { Name = "1 Ltr Pouches", Description = "Standard Pack" });

            int productId = await prodSvc.CreateProductAsync(new ProductCreateDto
            {
                CompanyId = companyId,
                ProductCode = "SUN-1L",
                ProductName = "Sunflower Oil 1L",
                Category = cat.Name,
                ProductGroup = grp.Name,
                Unit = "BOX",
                UnitsPerBox = 12,
                VolumePerUnit = "1 LTR",
                MRP = 210m,
                PurchasePrice = 155m,
                SalePrice = 185m,
                GSTPercent = 5m,
                OpeningStock = 10m
            }, companyId);

            var fetched = await prodSvc.GetProductAsync(productId, companyId);
            Assert.NotNull(fetched);
            Assert.Equal("Edible Oils", fetched!.Category);
            Assert.Equal("1 Ltr Pouches", fetched.ProductGroup);
            Assert.Equal(12m, fetched.UnitsPerBox);
            Assert.Equal("1 LTR", fetched.VolumePerUnit);
            Assert.Equal(210m, fetched.MRP);
            Assert.Equal(10m, fetched.CurrentStock);

            // In-use category cannot be deleted
            await Assert.ThrowsAsync<BusinessException>(() => prodSvc.DeleteCategoryAsync(cat.Id, companyId));
        }

        [Fact]
        public async Task CreditNote_And_DebitNote_CreatePostReverse_WorkCleanly()
        {
            int companyId = GenerateUniqueCompanyId();
            var ctx = CreateExecutionContext(companyId);
            using var db = GetDbContext(ctx);
            var (_, fy, _) = await SeedBasicCompanyAsync(db, companyId);

            var partySvc = new PartyService(db);
            var party = await partySvc.CreatePartyAsync(new PartyCreateDto
            {
                CompanyId = companyId,
                PartyName = "Mehta Distributors",
                PartyType = "Customer"
            }, "tester");

            var salesAcc = await db.Accounts.FirstAsync(a => a.CompanyId == companyId && a.AccountCode == "INC001");
            var voucherSvc = new VoucherService(db, new PostgresFakeSequenceService(), new PostgresFakePeriodLockService());

            var cn = await voucherSvc.CreateVoucherAsync(new VoucherCreateUpdateDto
            {
                CompanyId = companyId,
                FinancialYearId = fy.Id,
                VoucherDate = DateTime.UtcNow,
                VoucherType = "CreditNote",
                Narration = "Rate diff credit note",
                Lines = new List<VoucherLineDto>
                {
                    new() { AccountId = salesAcc.Id, Debit = 500m, Credit = 0m },
                    new() { AccountId = party.AccountId, Debit = 0m, Credit = 500m }
                }
            }, "tester");
            var postedCn = await voucherSvc.PostVoucherAsync(cn.Id, companyId, "tester");
            Assert.Equal("Posted", postedCn.Status);

            var dn = await voucherSvc.CreateVoucherAsync(new VoucherCreateUpdateDto
            {
                CompanyId = companyId,
                FinancialYearId = fy.Id,
                VoucherDate = DateTime.UtcNow,
                VoucherType = "DebitNote",
                Narration = "Rate diff debit note",
                Lines = new List<VoucherLineDto>
                {
                    new() { AccountId = party.AccountId, Debit = 300m, Credit = 0m },
                    new() { AccountId = salesAcc.Id, Debit = 0m, Credit = 300m }
                }
            }, "tester");
            var postedDn = await voucherSvc.PostVoucherAsync(dn.Id, companyId, "tester");
            Assert.Equal("Posted", postedDn.Status);

            var reversed = await voucherSvc.ReverseVoucherAsync(postedDn.Id, "Entry mistake", null, companyId, "tester");
            Assert.Equal("Posted", reversed.Status);

            var origDn = await db.Journals.AsNoTracking().FirstAsync(j => j.Id == postedDn.Id);
            Assert.Equal(JournalStatus.Reversed, origDn.Status);
        }

        [Fact]
        public async Task RouteSheet_FiltersByArea_AggregatesBoxPcsLoading_AndComputesCollectionBalances()
        {
            int companyId = GenerateUniqueCompanyId();
            var ctx = CreateExecutionContext(companyId);
            using var db = GetDbContext(ctx);
            var (_, fy, _) = await SeedBasicCompanyAsync(db, companyId);

            var partySvc = new PartyService(db);
            var pGondal = await partySvc.CreatePartyAsync(new PartyCreateDto
            {
                CompanyId = companyId,
                PartyName = "Gondal Kirana",
                PartyType = "Customer",
                Area = "Gondal Road",
                StateCode = "24",
                OpeningBalance = 1000m,
                OpeningBalanceType = "Dr"
            }, "tester");

            var pKalawad = await partySvc.CreatePartyAsync(new PartyCreateDto
            {
                CompanyId = companyId,
                PartyName = "Kalawad Super",
                PartyType = "Customer",
                Area = "Kalawad Road",
                StateCode = "24"
            }, "tester");

            var prodSvc = new ProductService(db);
            int prodId = await prodSvc.CreateProductAsync(new ProductCreateDto
            {
                CompanyId = companyId,
                ProductCode = "OIL-BOX",
                ProductName = "Oil Pouch 1L",
                Unit = "PCS",
                UnitsPerBox = 12m,
                PurchasePrice = 100m,
                SalePrice = 120m,
                GSTPercent = 0m,
                OpeningStock = 50m
            }, companyId);

            var invSvc = new InvoiceService(
                db,
                new PostgresFakeSequenceService(),
                new PostgresFakePeriodLockService(),
                new CheckBook.Tests.Unit.Services.MockAuditService());

            await invSvc.CreateInvoiceAsync(new InvoiceCreateDto
            {
                CompanyId = companyId,
                FinancialYearId = fy.Id,
                InvoiceType = "Sales",
                InvoiceDate = DateTime.UtcNow,
                PartyId = pGondal.Id,
                AllowNegativeStock = true,
                Items = new List<InvoiceItemCreateDto>
                {
                    new() { ProductId = prodId, Quantity = 26m, Rate = 120m, GSTPercent = 0m }
                }
            }, companyId, "tester");

            var reportSvc = new SalesReportService(db);
            var sheet = await reportSvc.GetRouteSheetAsync(
                companyId,
                "Gondal Road",
                DateTime.UtcNow.AddDays(-1),
                DateTime.UtcNow.AddDays(1));

            Assert.Contains("Gondal Road", sheet.AvailableAreas);
            Assert.Contains("Kalawad Road", sheet.AvailableAreas);
            Assert.Single(sheet.LoadingItems);
            Assert.Equal(2, sheet.LoadingItems[0].TotalBoxes);
            Assert.Equal(2m, sheet.LoadingItems[0].RemainingPcs);
            Assert.Single(sheet.CollectionRows);
            Assert.Equal(pGondal.Id, sheet.CollectionRows[0].PartyId);
            Assert.Equal(1000m, sheet.CollectionRows[0].PreviousBalance);
            Assert.Equal(3120m, sheet.CollectionRows[0].PeriodSales);
            Assert.Equal(4120m, sheet.CollectionRows[0].TotalReceivable);
        }
    }
}
