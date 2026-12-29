using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using CheckBook.Application.Inventory.DTOs;
using CheckBook.Application.Sales.DTOs;
using CheckBook.Domain.Accounting;
using CheckBook.Domain.Inventory;
using CheckBook.Domain.Masters;
using CheckBook.Domain.Taxation;
using CheckBook.Infrastructure.Accounting.Services;
using CheckBook.Infrastructure.Masters.Services;
using CheckBook.Infrastructure.Persistence;
using CheckBook.Infrastructure.Persistence.Services;
using CheckBook.Infrastructure.Reports.Analytics;
using CheckBook.Infrastructure.Reports.Taxation;
using CheckBook.Infrastructure.Sales.Services;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace CheckBook.Tests.Integration.PostgreSQL
{
    [Trait("Category", "Integration")]
    [Trait("Category", "PostgreSQL")]
    public class Phase6TaxAndForecastTests : PostgreSQLIntegrationTestBase
    {
        private async Task<int> AllocateUniqueCompanyIdAsync()
        {
            var probeCtx = CreateExecutionContext(1);
            using var probeDb = GetDbContext(probeCtx);
            int candidate = new Random(Guid.NewGuid().GetHashCode()).Next(1000000, 9000000);
            while (await probeDb.Companies.IgnoreQueryFilters().AnyAsync(c => c.Id == candidate))
            {
                candidate++;
            }
            return candidate;
        }

        private static async Task<(Company company, FinancialYear fy, Warehouse wh, Account cashAcc)> SeedCompanyAsync(
            ApplicationDbContext db,
            int companyId)
        {
            var company = new Company
            {
                Id = companyId,
                CompanyName = $"Phase6 Co {companyId}",
                CompanyCode = $"P6{companyId}",
                GSTNo = "24AAAAA0000A1Z5",
                StateCode = "24",
                IsActive = true
            };
            db.Companies.Add(company);

            var now = DateTime.UtcNow;
            int fyStartYear = now.Month >= 4 ? now.Year : now.Year - 1;
            var fy = new FinancialYear
            {
                CompanyId = companyId,
                YearName = $"{fyStartYear}-{(fyStartYear + 1) % 100:D2}",
                StartDate = DateTime.SpecifyKind(new DateTime(fyStartYear, 4, 1), DateTimeKind.Utc),
                EndDate = DateTime.SpecifyKind(new DateTime(fyStartYear + 1, 3, 31), DateTimeKind.Utc),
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

            var cashAcc = new Account
            {
                CompanyId = companyId,
                AccountCode = "AST001",
                AccountName = "Cash",
                AccountGroup = "Cash-in-hand",
                IsSystem = true,
                IsActive = true
            };

            db.Accounts.AddRange(
                cashAcc,
                new Account { CompanyId = companyId, AccountCode = "AST002", AccountName = "Bank Account", AccountGroup = "Bank Accounts", IsSystem = true, IsActive = true },
                new Account { CompanyId = companyId, AccountCode = "INC001", AccountName = "Sales", AccountGroup = "Direct Incomes", IsSystem = true, IsActive = true },
                new Account { CompanyId = companyId, AccountCode = "INC002", AccountName = "Sales Return", AccountGroup = "Direct Incomes", IsSystem = true, IsActive = true },
                new Account { CompanyId = companyId, AccountCode = "EXP001", AccountName = "Purchase", AccountGroup = "Direct Expenses", IsSystem = true, IsActive = true },
                new Account { CompanyId = companyId, AccountCode = "EXP002", AccountName = "Purchase Return", AccountGroup = "Direct Expenses", IsSystem = true, IsActive = true },
                new Account { CompanyId = companyId, AccountCode = "AST003", AccountName = "Inventory", AccountGroup = "Current Assets", IsSystem = true, IsActive = true },
                new Account { CompanyId = companyId, AccountCode = "EXP006", AccountName = "COGS", AccountGroup = "Direct Expenses", IsSystem = true, IsActive = true },
                new Account { CompanyId = companyId, AccountCode = "AST007", AccountName = "Input CGST", AccountGroup = "Duties & Taxes", IsSystem = true, IsActive = true },
                new Account { CompanyId = companyId, AccountCode = "AST008", AccountName = "Input SGST", AccountGroup = "Duties & Taxes", IsSystem = true, IsActive = true },
                new Account { CompanyId = companyId, AccountCode = "AST009", AccountName = "Input IGST", AccountGroup = "Duties & Taxes", IsSystem = true, IsActive = true },
                new Account { CompanyId = companyId, AccountCode = "LIA005", AccountName = "Output CGST", AccountGroup = "Duties & Taxes", IsSystem = true, IsActive = true },
                new Account { CompanyId = companyId, AccountCode = "LIA006", AccountName = "Output SGST", AccountGroup = "Duties & Taxes", IsSystem = true, IsActive = true },
                new Account { CompanyId = companyId, AccountCode = "LIA007", AccountName = "Output IGST", AccountGroup = "Duties & Taxes", IsSystem = true, IsActive = true },
                new Account { CompanyId = companyId, AccountCode = "INC003", AccountName = "Round Off", AccountGroup = "Indirect Expenses", IsSystem = true, IsActive = true }
            );

            await db.SaveChangesAsync();
            return (company, fy, wh, cashAcc);
        }

        [Fact]
        public async Task TdsTcsReport_Detects194Q_ThresholdOverrun_MissingPanRisk_And_ExportsExcel()
        {
            int companyId = await AllocateUniqueCompanyIdAsync();
            var ctx = CreateExecutionContext(companyId);
            using var db = GetDbContext(ctx);
            var (_, fy, wh, _) = await SeedCompanyAsync(db, companyId);

            var partyService = new PartyService(db);
            var prodService = new ProductService(db);
            var seqService = new SequenceService(db);
            var invService = new InvoiceService(db, seqService, new PostgresFakePeriodLockService(), new CheckBook.Tests.Unit.Services.MockAuditService());

            var supplierWithPan = await partyService.CreatePartyAsync(new PartyCreateDto
            {
                CompanyId = companyId,
                PartyName = "Mega Dairy Suppliers",
                PartyType = "Supplier",
                State = "Gujarat",
                StateCode = "24",
                GSTIN = "24AABCM9999F1Z5",
                PAN = "AABCM9999F"
            }, "tester");

            var supplierNoPan = await partyService.CreatePartyAsync(new PartyCreateDto
            {
                CompanyId = companyId,
                PartyName = "Unverified Bulk Traders",
                PartyType = "Supplier",
                State = "Gujarat",
                StateCode = "24",
                RegistrationType = RegistrationType.Unregistered,
                GSTIN = "",
                PAN = ""
            }, "tester");

            int prodId = await prodService.CreateProductAsync(new ProductCreateDto
            {
                CompanyId = companyId,
                ProductCode = "BULK-MILK",
                ProductName = "Bulk Milk Solids",
                Unit = "PCS",
                PurchasePrice = 100000m,
                SalePrice = 120000m,
                GSTPercent = 0m,
                OpeningStock = 0m
            }, companyId);

            // 52,00,000 from supplierWithPan (> 50L -> 0.1% on 2,00,000 excess = 200)
            await invService.CreateInvoiceAsync(new InvoiceCreateDto
            {
                CompanyId = companyId,
                FinancialYearId = fy.Id,
                InvoiceType = "Purchase",
                InvoiceDate = fy.StartDate.AddDays(5),
                PartyId = supplierWithPan.Id,
                WarehouseId = wh.Id,
                Items = [new InvoiceItemCreateDto { ProductId = prodId, Quantity = 52m, Rate = 100000m, GSTPercent = 0m }]
            }, companyId, "tester");

            // 51,00,000 from supplierNoPan (> 50L without PAN -> 5% on 1,00,000 excess = 5,000, MissingPanRisk)
            await invService.CreateInvoiceAsync(new InvoiceCreateDto
            {
                CompanyId = companyId,
                FinancialYearId = fy.Id,
                InvoiceType = "Purchase",
                InvoiceDate = fy.StartDate.AddDays(10),
                PartyId = supplierNoPan.Id,
                WarehouseId = wh.Id,
                Items = [new InvoiceItemCreateDto { ProductId = prodId, Quantity = 51m, Rate = 100000m, GSTPercent = 0m }]
            }, companyId, "tester");

            var tdsService = new TdsTcsReportService(db);
            var summary = await tdsService.GetTdsTcsSummaryAsync(companyId);

            Assert.Equal(2, summary.ActionRequiredCount);
            Assert.Equal(1, summary.MissingPanRiskCount);
            Assert.Equal(5200m, summary.TotalEstimatedTax);

            var rowWithPan = Assert.Single(summary.Rows, r => r.PartyId == supplierWithPan.Id && r.Section == "194Q");
            Assert.Equal("ActionRequired", rowWithPan.Status);
            Assert.Equal(200000m, rowWithPan.TaxableExcess);
            Assert.Equal(0.1m, rowWithPan.ApplicableRate);
            Assert.Equal(200m, rowWithPan.EstimatedTax);

            var rowNoPan = Assert.Single(summary.Rows, r => r.PartyId == supplierNoPan.Id && r.Section == "194Q");
            Assert.Equal("MissingPanRisk", rowNoPan.Status);
            Assert.Equal(100000m, rowNoPan.TaxableExcess);
            Assert.Equal(5.0m, rowNoPan.ApplicableRate);
            Assert.Equal(5000m, rowNoPan.EstimatedTax);

            var excel = await tdsService.ExportTdsTcsExcelAsync(companyId);
            Assert.NotEmpty(excel.Content);
            Assert.Equal("TDS_TCS_Summary.xlsx", excel.FileName);
        }

        [Fact]
        public async Task Gstr9_AggregatesFyB2bB2cItcNetLiability_And_ExportsExcel()
        {
            int companyId = await AllocateUniqueCompanyIdAsync();
            var ctx = CreateExecutionContext(companyId);
            using var db = GetDbContext(ctx);
            var (_, fy, wh, _) = await SeedCompanyAsync(db, companyId);

            var partyService = new PartyService(db);
            var prodService = new ProductService(db);
            var seqService = new SequenceService(db);
            var invService = new InvoiceService(db, seqService, new PostgresFakePeriodLockService(), new CheckBook.Tests.Unit.Services.MockAuditService());

            var supplier = await partyService.CreatePartyAsync(new PartyCreateDto
            {
                CompanyId = companyId,
                PartyName = "Supplier GST",
                PartyType = "Supplier",
                State = "Gujarat",
                StateCode = "24",
                GSTIN = "24AABCS1234F1Z2",
                RegistrationType = RegistrationType.Regular
            }, "tester");

            var b2bCustomer = await partyService.CreatePartyAsync(new PartyCreateDto
            {
                CompanyId = companyId,
                PartyName = "Retail Chain Pvt Ltd",
                PartyType = "Customer",
                State = "Gujarat",
                StateCode = "24",
                GSTIN = "24AABCR1234F1Z9",
                RegistrationType = RegistrationType.Regular
            }, "tester");

            var b2cCustomer = await partyService.CreatePartyAsync(new PartyCreateDto
            {
                CompanyId = companyId,
                PartyName = "Walk-in Consumer",
                PartyType = "Customer",
                State = "Gujarat",
                StateCode = "24",
                GSTIN = "",
                RegistrationType = RegistrationType.Unregistered
            }, "tester");

            int prodId = await prodService.CreateProductAsync(new ProductCreateDto
            {
                CompanyId = companyId,
                ProductCode = "G9-GHEE",
                ProductName = "A2 Cow Ghee",
                HSNCode = "0405",
                Unit = "PCS",
                PurchasePrice = 80m,
                SalePrice = 500m,
                GSTPercent = 18m,
                OpeningStock = 0m
            }, companyId);

            // Purchase: 500 qty @ 80 = 40,000 taxable + 7,200 GST
            await invService.CreateInvoiceAsync(new InvoiceCreateDto
            {
                CompanyId = companyId,
                FinancialYearId = fy.Id,
                InvoiceType = "Purchase",
                InvoiceDate = fy.StartDate.AddDays(2),
                PartyId = supplier.Id,
                WarehouseId = wh.Id,
                Items = [new InvoiceItemCreateDto { ProductId = prodId, Quantity = 500m, Rate = 80m, GSTPercent = 18m, ItcEligibility = ItcEligibility.Eligible }]
            }, companyId, "tester");

            // B2B Sale: 200 qty @ 500 = 1,00,000 taxable + 18,000 GST
            await invService.CreateInvoiceAsync(new InvoiceCreateDto
            {
                CompanyId = companyId,
                FinancialYearId = fy.Id,
                InvoiceType = "Sales",
                InvoiceDate = fy.StartDate.AddDays(5),
                PartyId = b2bCustomer.Id,
                WarehouseId = wh.Id,
                Items = [new InvoiceItemCreateDto { ProductId = prodId, Quantity = 200m, Rate = 500m, GSTPercent = 18m }]
            }, companyId, "tester");

            // B2C Sale in next month: 100 qty @ 500 = 50,000 taxable + 9,000 GST
            await invService.CreateInvoiceAsync(new InvoiceCreateDto
            {
                CompanyId = companyId,
                FinancialYearId = fy.Id,
                InvoiceType = "Sales",
                InvoiceDate = fy.StartDate.AddMonths(1).AddDays(3),
                PartyId = b2cCustomer.Id,
                WarehouseId = wh.Id,
                Items = [new InvoiceItemCreateDto { ProductId = prodId, Quantity = 100m, Rate = 500m, GSTPercent = 18m }]
            }, companyId, "tester");

            var gstService = new GstReportService(db);
            var g9 = await gstService.GetGstr9SummaryAsync(companyId);

            Assert.Equal(100000m, g9.B2bTaxable);
            Assert.Equal(50000m, g9.B2cTaxable);
            Assert.Equal(150000m, g9.TotalOutwardTaxable);
            Assert.Equal(27000m, g9.TotalOutwardTax);
            Assert.Equal(7200m, g9.TotalItcAvailed);
            Assert.Equal(19800m, g9.TotalNetCashPayable);
            Assert.Equal(12, g9.MonthlyBreakdown.Count);
            Assert.NotEmpty(g9.HsnSummary);

            var excel = await gstService.ExportGstr9ExcelAsync(companyId);
            Assert.NotEmpty(excel.Content);
            Assert.Equal("GSTR9_Annual.xlsx", excel.FileName);
        }

        [Fact]
        public async Task ForecastAnalytics_ComputesVelocityReorderBoxesDeadStock_And_CashFlowBuckets()
        {
            int companyId = await AllocateUniqueCompanyIdAsync();
            var ctx = CreateExecutionContext(companyId);
            using var db = GetDbContext(ctx);
            var (_, fy, wh, _) = await SeedCompanyAsync(db, companyId);

            var partyService = new PartyService(db);
            var prodService = new ProductService(db);
            var seqService = new SequenceService(db);
            var invService = new InvoiceService(db, seqService, new PostgresFakePeriodLockService(), new CheckBook.Tests.Unit.Services.MockAuditService());

            var supplier = await partyService.CreatePartyAsync(new PartyCreateDto
            {
                CompanyId = companyId,
                PartyName = "Supplier Base",
                PartyType = "Supplier",
                State = "Gujarat",
                StateCode = "24"
            }, "tester");

            var customer = await partyService.CreatePartyAsync(new PartyCreateDto
            {
                CompanyId = companyId,
                PartyName = "Credit Buyer",
                PartyType = "Customer",
                State = "Gujarat",
                StateCode = "24",
                CreditDays = 10
            }, "tester");

            int fastProdId = await prodService.CreateProductAsync(new ProductCreateDto
            {
                CompanyId = companyId,
                ProductCode = "FAST-12",
                ProductName = "Fast Milk Pouch",
                Unit = "PCS",
                UnitsPerBox = 12m,
                PurchasePrice = 40m,
                SalePrice = 50m,
                GSTPercent = 0m,
                ReorderLevel = 20m
            }, companyId);

            int deadProdId = await prodService.CreateProductAsync(new ProductCreateDto
            {
                CompanyId = companyId,
                ProductCode = "DEAD-50",
                ProductName = "Slow Jar 500g",
                Unit = "PCS",
                UnitsPerBox = 1m,
                PurchasePrice = 200m,
                SalePrice = 250m,
                GSTPercent = 0m
            }, companyId);

            // Ensure purchase/sale fall within the current FY window
            DateTime purchaseDate = DateTime.UtcNow.AddDays(-20);
            if (purchaseDate < fy.StartDate) purchaseDate = fy.StartDate.AddDays(1);
            DateTime saleDate = DateTime.UtcNow.AddDays(-2);
            if (saleDate < fy.StartDate) saleDate = fy.StartDate.AddDays(2);

            await invService.CreateInvoiceAsync(new InvoiceCreateDto
            {
                CompanyId = companyId,
                FinancialYearId = fy.Id,
                InvoiceType = "Purchase",
                InvoiceDate = purchaseDate,
                PartyId = supplier.Id,
                WarehouseId = wh.Id,
                Items =
                [
                    new InvoiceItemCreateDto { ProductId = fastProdId, Quantity = 190m, Rate = 40m, GSTPercent = 0m },
                    new InvoiceItemCreateDto { ProductId = deadProdId, Quantity = 50m, Rate = 200m, GSTPercent = 0m }
                ]
            }, companyId, "tester");

            // Sell 180 of fastProd (leaves 10 remaining <= ReorderLevel 20 -> ReorderNow!)
            // Velocity = 180 / 90 = 2.0/day; Target 44 days = 88; Deficit = 78 -> 7 boxes * 12 = 84 pcs!
            await invService.CreateInvoiceAsync(new InvoiceCreateDto
            {
                CompanyId = companyId,
                FinancialYearId = fy.Id,
                InvoiceType = "Sales",
                InvoiceDate = saleDate,
                PartyId = customer.Id,
                WarehouseId = wh.Id,
                Items = [new InvoiceItemCreateDto { ProductId = fastProdId, Quantity = 180m, Rate = 50m, GSTPercent = 0m }]
            }, companyId, "tester");

            var outstandingService = new OutstandingService(db);
            var forecastService = new ForecastAnalyticsService(db, outstandingService);

            var demand = await forecastService.GetDemandForecastAsync(companyId, lookbackDays: 90, leadTimeDays: 14);
            Assert.Equal(1, demand.ReorderNowCount);
            Assert.Equal(1, demand.DeadStockCount);
            Assert.Equal(10000m, demand.DeadStockValue);

            var fastRow = Assert.Single(demand.Items, i => i.ProductId == fastProdId);
            Assert.Equal("ReorderNow", fastRow.Status);
            Assert.Equal(2.0m, fastRow.DailyVelocity);
            Assert.Equal(7, fastRow.SuggestedBoxes);
            Assert.Equal(84m, fastRow.SuggestedReorderQty);

            var cashflow = await forecastService.GetCashFlowForecastAsync(companyId, horizonDays: 90);
            Assert.Equal(3, cashflow.Buckets.Count);
            Assert.True(cashflow.TotalOpenReceivable >= 9000m);
            Assert.Contains(cashflow.Buckets, b => b.HorizonDays == 30 && b.ProjectedInflow > 0m);
        }
    }
}
