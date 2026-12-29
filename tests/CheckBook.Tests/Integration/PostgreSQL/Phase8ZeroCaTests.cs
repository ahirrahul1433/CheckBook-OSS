using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using CheckBook.Application.Accounting.DTOs;
using CheckBook.Application.Inventory.DTOs;
using CheckBook.Application.Masters.DTOs;
using CheckBook.Application.Sales.DTOs;
using CheckBook.Domain.Accounting;
using CheckBook.Domain.Common;
using CheckBook.Domain.Inventory;
using CheckBook.Domain.Masters;
using CheckBook.Domain.Taxation;
using CheckBook.Infrastructure.Accounting.Services;
using CheckBook.Infrastructure.Audit;
using CheckBook.Infrastructure.Common.Services;
using CheckBook.Infrastructure.Masters.Services;
using CheckBook.Infrastructure.Persistence;
using CheckBook.Infrastructure.Persistence.Services;
using CheckBook.Infrastructure.Reports.Taxation;
using CheckBook.Infrastructure.Sales.Services;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace CheckBook.Tests.Integration.PostgreSQL
{
    [Trait("Category", "Integration")]
    [Trait("Category", "PostgreSQL")]
    public class Phase8ZeroCaTests : PostgreSQLIntegrationTestBase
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

        private static async Task<(Company company, FinancialYear fy, Warehouse wh, Dictionary<string, Account> accounts)> SeedCompanyAsync(
            ApplicationDbContext db,
            int companyId,
            int fyStartYear = 2026)
        {
            var company = new Company
            {
                Id = companyId,
                CompanyName = $"Phase8 Co {companyId}",
                CompanyCode = $"P8{companyId}",
                GSTNo = "24AAAAA0000A1Z5",
                StateCode = "24",
                RegistrationType = RegistrationType.Regular,
                IsActive = true
            };
            db.Companies.Add(company);

            var fy = new FinancialYear
            {
                CompanyId = companyId,
                YearName = $"{fyStartYear}-{(fyStartYear + 1) % 100:00}",
                StartDate = new DateTime(fyStartYear, 4, 1, 0, 0, 0, DateTimeKind.Utc),
                EndDate = new DateTime(fyStartYear + 1, 3, 31, 0, 0, 0, DateTimeKind.Utc),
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

            var seeded = new[]
            {
                new Account { CompanyId = companyId, AccountCode = "AST001", AccountName = "Cash", AccountGroup = "Cash-in-hand", Nature = AccountNature.Debit, IsSystem = true, IsActive = true },
                new Account { CompanyId = companyId, AccountCode = "AST002", AccountName = "Bank Account", AccountGroup = "Bank Accounts", Nature = AccountNature.Debit, IsSystem = true, IsActive = true },
                new Account { CompanyId = companyId, AccountCode = "AST003", AccountName = "Inventory", AccountGroup = "Current Assets", Nature = AccountNature.Debit, IsSystem = true, IsActive = true },
                new Account { CompanyId = companyId, AccountCode = "AST005", AccountName = "Fixed Assets", AccountGroup = "Fixed Assets", Nature = AccountNature.Debit, IsSystem = true, IsActive = true },
                new Account { CompanyId = companyId, AccountCode = "AST007", AccountName = "Input CGST", AccountGroup = "Duties & Taxes", Nature = AccountNature.Debit, IsSystem = true, IsActive = true },
                new Account { CompanyId = companyId, AccountCode = "AST008", AccountName = "Input SGST", AccountGroup = "Duties & Taxes", Nature = AccountNature.Debit, IsSystem = true, IsActive = true },
                new Account { CompanyId = companyId, AccountCode = "AST009", AccountName = "Input IGST", AccountGroup = "Duties & Taxes", Nature = AccountNature.Debit, IsSystem = true, IsActive = true },
                new Account { CompanyId = companyId, AccountCode = "LIA005", AccountName = "Output CGST", AccountGroup = "Duties & Taxes", Nature = AccountNature.Credit, IsSystem = true, IsActive = true },
                new Account { CompanyId = companyId, AccountCode = "LIA006", AccountName = "Output SGST", AccountGroup = "Duties & Taxes", Nature = AccountNature.Credit, IsSystem = true, IsActive = true },
                new Account { CompanyId = companyId, AccountCode = "LIA007", AccountName = "Output IGST", AccountGroup = "Duties & Taxes", Nature = AccountNature.Credit, IsSystem = true, IsActive = true },
                new Account { CompanyId = companyId, AccountCode = "INC001", AccountName = "Sales", AccountGroup = "Direct Incomes", Nature = AccountNature.Credit, IsSystem = true, IsActive = true },
                new Account { CompanyId = companyId, AccountCode = "INC002", AccountName = "Sales Return", AccountGroup = "Direct Incomes", Nature = AccountNature.Credit, IsSystem = true, IsActive = true },
                new Account { CompanyId = companyId, AccountCode = "EXP001", AccountName = "Purchase", AccountGroup = "Direct Expenses", Nature = AccountNature.Debit, IsSystem = true, IsActive = true },
                new Account { CompanyId = companyId, AccountCode = "EXP002", AccountName = "Purchase Return", AccountGroup = "Direct Expenses", Nature = AccountNature.Debit, IsSystem = true, IsActive = true },
                new Account { CompanyId = companyId, AccountCode = "EXP003", AccountName = "Rent Expense", AccountGroup = "Indirect Expenses", Nature = AccountNature.Debit, IsSystem = false, IsActive = true },
                new Account { CompanyId = companyId, AccountCode = "EXP006", AccountName = "COGS", AccountGroup = "Direct Expenses", Nature = AccountNature.Debit, IsSystem = true, IsActive = true },
                new Account { CompanyId = companyId, AccountCode = "INC003", AccountName = "Round Off", AccountGroup = "Indirect Expenses", Nature = AccountNature.Debit, IsSystem = true, IsActive = true },
            };
            db.Accounts.AddRange(seeded);
            await db.SaveChangesAsync();

            return (company, fy, wh, seeded.ToDictionary(a => a.AccountCode, a => a));
        }

        private ZeroCaComplianceService BuildService(ApplicationDbContext db)
        {
            var seq = new SequenceService(db);
            var tb = new TrialBalanceService(db);
            var pnl = new ProfitAndLossService(tb);
            var gst = new GstReportService(db);
            return new ZeroCaComplianceService(db, seq, pnl, gst);
        }

        [Fact]
        public async Task Rule88aSetOff_ExhaustsIgstFirst_AndNeverOffsetsCgstAgainstSgst()
        {
            // Unit verification of exact Rule 88A cross-utilization:
            // Output: IGST 1000, CGST 800, SGST 800
            // Input:  IGST 1500, CGST 900, SGST 200
            // Expected:
            // 1) Input IGST 1500 -> Output IGST 1000 (left 500) -> Output CGST 500 (left 0; Out CGST remaining = 300)
            // 2) Input CGST 900 -> Output CGST 300 (left 600); Out IGST already 0 -> CANNOT offset Out SGST 800!
            // 3) Input SGST 200 -> Output SGST 200 -> Out SGST remaining = 600
            // Result: PMT-06 Cash IGST=0, CGST=0, SGST=600 (Total=600); CarryForward CGST=600
            var math = ZeroCaComplianceService.ComputeRule88aSetOff(
                outputIgst: 1000m,
                outputCgst: 800m,
                outputSgst: 800m,
                inputIgst: 1500m,
                inputCgst: 900m,
                inputSgst: 200m);

            Assert.Equal(0m, math.Pmt06CashIgst);
            Assert.Equal(0m, math.Pmt06CashCgst);
            Assert.Equal(600m, math.Pmt06CashSgst);
            Assert.Equal(600m, math.TotalPmt06CashPayable);
            Assert.Equal(600m, math.ClosingItcCarryForward);

            var sgstRow = math.Rows.First(r => r.TaxHead == "SGST");
            Assert.Equal(0m, sgstRow.PaidByCgst);
            Assert.Equal(200m, sgstRow.PaidBySgst);

            // End-to-end DB test of Guided GST Wizard (with Sec 17(5) blocked ITC scan)
            int companyId = await AllocateUniqueCompanyIdAsync();
            var ctx = CreateExecutionContext(companyId);
            using var db = GetDbContext(ctx);
            var (_, fy, _, _) = await SeedCompanyAsync(db, companyId);

            var partySvc = new PartyService(db);
            var customer = await partySvc.CreatePartyAsync(new PartyCreateDto
            {
                CompanyId = companyId,
                PartyName = "Gujarat Buyer",
                PartyType = "Customer",
                RegistrationType = RegistrationType.Regular,
                GSTIN = "24AABCU9603R1ZM",
                StateCode = "24"
            }, "tester");
            var supplier = await partySvc.CreatePartyAsync(new PartyCreateDto
            {
                CompanyId = companyId,
                PartyName = "Hotel Stay Supplier",
                PartyType = "Supplier",
                RegistrationType = RegistrationType.Regular,
                GSTIN = "24AABCS1429B1ZS",
                StateCode = "24"
            }, "tester");

            var prodSvc = new ProductService(db);
            int taxableProdId = await prodSvc.CreateProductAsync(new ProductCreateDto
            {
                CompanyId = companyId,
                ProductCode = "OIL-1",
                ProductName = "Groundnut Oil 15L",
                HSNCode = "1508",
                Unit = "TIN",
                PurchasePrice = 1000m,
                SalePrice = 2000m,
                GSTPercent = 18m,
                IsStockItem = true
            }, companyId);
            int hotelProdId = await prodSvc.CreateProductAsync(new ProductCreateDto
            {
                CompanyId = companyId,
                ProductCode = "HTL-1",
                ProductName = "Hotel Lunch & Catering",
                HSNCode = "9963",
                Unit = "NOS",
                PurchasePrice = 1000m,
                SalePrice = 1000m,
                GSTPercent = 18m,
                IsStockItem = false
            }, companyId);

            var invSvc = new InvoiceService(db, new SequenceService(db), new PeriodLockService(db), new AuditService(db));
            await invSvc.CreateInvoiceAsync(new InvoiceCreateDto
            {
                FinancialYearId = fy.Id,
                InvoiceType = "Purchase",
                InvoiceDate = new DateTime(2026, 5, 5, 0, 0, 0, DateTimeKind.Utc),
                PartyId = supplier.Id,
                Items =
                [
                    new InvoiceItemCreateDto { ProductId = taxableProdId, Quantity = 1, Rate = 1000m, GSTPercent = 18m, Amount = 1180m },
                    new InvoiceItemCreateDto { ProductId = hotelProdId, Quantity = 1, Rate = 1000m, GSTPercent = 18m, Amount = 1180m },
                ]
            }, companyId, "tester");

            await invSvc.CreateInvoiceAsync(new InvoiceCreateDto
            {
                FinancialYearId = fy.Id,
                InvoiceType = "Sales",
                InvoiceDate = new DateTime(2026, 5, 10, 0, 0, 0, DateTimeKind.Utc),
                PartyId = customer.Id,
                Items =
                [
                    new InvoiceItemCreateDto { ProductId = taxableProdId, Quantity = 1, Rate = 2000m, GSTPercent = 18m, Amount = 2360m }
                ]
            }, companyId, "tester");

            var svc = BuildService(db);
            var wiz = await svc.GetGstWizardAsync(companyId, 2026, 5);

            Assert.NotEmpty(wiz.BlockedItcFlags);
            Assert.Contains(wiz.BlockedItcFlags, f => f.MatchedKeyword == "hotel" && f.FlaggedTaxAmount == 180m);
            // Output GST = 360 (180 CGST + 180 SGST); Eligible ITC after excluding Sec 17(5) Hotel 180 = 180 (90 CGST + 90 SGST) -> Cash = 180
            Assert.Equal(90m, wiz.Rule88aSetOff.Pmt06CashCgst);
            Assert.Equal(90m, wiz.Rule88aSetOff.Pmt06CashSgst);
            Assert.Equal(180m, wiz.Rule88aSetOff.TotalPmt06CashPayable);
        }

        [Fact]
        public async Task NoticeShield_Detects_CashPayment40A3_And_CashReceipt269ST()
        {
            int companyId = await AllocateUniqueCompanyIdAsync();
            var ctx = CreateExecutionContext(companyId);
            using var db = GetDbContext(ctx);
            var (_, fy, _, accounts) = await SeedCompanyAsync(db, companyId);

            var custSvc = new PartyService(db);
            var party = await custSvc.CreatePartyAsync(new PartyCreateDto
            {
                CompanyId = companyId,
                PartyName = "Big Cash Customer",
                PartyType = "Customer",
                RegistrationType = RegistrationType.Unregistered,
                StateCode = "24"
            }, "tester");

            var partyAcc = await db.Accounts.FirstAsync(a => a.CompanyId == companyId && a.Id == party.AccountId);
            var cashAcc = accounts["AST001"];
            var rentAcc = accounts["EXP003"];

            var voucherSvc = new VoucherService(db, new SequenceService(db), new PeriodLockService(db));
            var payDate = new DateTime(2026, 6, 12, 0, 0, 0, DateTimeKind.Utc);

            // Rs.15,000 Cash Payment (> 10,000 -> Sec 40A(3))
            var payDraft = await voucherSvc.CreateVoucherAsync(new VoucherCreateUpdateDto
            {
                CompanyId = companyId,
                FinancialYearId = fy.Id,
                VoucherDate = payDate,
                VoucherType = "Payment",
                Narration = "Cash shop rent",
                InstrumentType = "Cash",
                Lines =
                [
                    new VoucherLineDto { AccountId = rentAcc.Id, Debit = 15000m, Credit = 0m, Remarks = "Rent" },
                    new VoucherLineDto { AccountId = cashAcc.Id, Debit = 0m, Credit = 15000m, Remarks = "Cash paid" }
                ]
            }, "tester");
            await voucherSvc.PostVoucherAsync(payDraft.Id, companyId, "tester");

            // Rs.2,50,000 Cash Receipt (>= 2,00,000 -> Sec 269ST)
            var recDraft = await voucherSvc.CreateVoucherAsync(new VoucherCreateUpdateDto
            {
                CompanyId = companyId,
                FinancialYearId = fy.Id,
                VoucherDate = payDate,
                VoucherType = "Receipt",
                Narration = "Large cash received",
                InstrumentType = "Cash",
                Lines =
                [
                    new VoucherLineDto { AccountId = cashAcc.Id, Debit = 250000m, Credit = 0m, Remarks = "Cash in" },
                    new VoucherLineDto { AccountId = partyAcc.Id, Debit = 0m, Credit = 250000m, Remarks = "From party" }
                ]
            }, "tester");
            await voucherSvc.PostVoucherAsync(recDraft.Id, companyId, "tester");

            var svc = BuildService(db);
            var shield = await svc.GetNoticeShieldAsync(
                companyId,
                new DateTime(2026, 6, 1, 0, 0, 0, DateTimeKind.Utc),
                new DateTime(2026, 6, 30, 0, 0, 0, DateTimeKind.Utc));

            Assert.Contains(shield.Alerts, a => a.Section == "Sec 40A(3)" && a.Amount == 15000m && a.Severity == "Critical");
            Assert.Contains(shield.Alerts, a => a.Section == "Sec 269ST" && a.Amount == 250000m && a.Severity == "Critical");
            Assert.Equal("Safe", shield.ThreeWayGstCheck.Status);
            Assert.Equal(0m, shield.ThreeWayGstCheck.Variance);
        }

        [Fact]
        public async Task FixedAssets_WdvDepreciation_AppliesHalfYearAfterOct4_AndPostsBalancedJournal()
        {
            int companyId = await AllocateUniqueCompanyIdAsync();
            var ctx = CreateExecutionContext(companyId);
            using var db = GetDbContext(ctx);
            var (_, fy, _, accounts) = await SeedCompanyAsync(db, companyId);

            var svc = BuildService(db);
            var mayAsset = await svc.CreateFixedAssetAsync(companyId, new FixedAssetCreateDto
            {
                AssetName = "Packaging Machine May",
                AssetBlock = "PlantMachinery15",
                PurchaseDate = new DateTime(2026, 5, 10, 0, 0, 0, DateTimeKind.Utc),
                PurchaseCost = 100000m,
                PostAccountingEntry = true,
                PaidFromAccountId = accounts["AST002"].Id,
                FinancialYearId = fy.Id
            }, "tester");

            var novAsset = await svc.CreateFixedAssetAsync(companyId, new FixedAssetCreateDto
            {
                AssetName = "Filling Machine Nov",
                AssetBlock = "PlantMachinery15",
                PurchaseDate = new DateTime(2026, 11, 15, 0, 0, 0, DateTimeKind.Utc),
                PurchaseCost = 100000m,
                PostAccountingEntry = false,
                FinancialYearId = fy.Id
            }, "tester");

            var result = await svc.PostDepreciationAsync(companyId, fy.Id, "tester");

            Assert.Equal(2, result.AssetsProcessed);
            Assert.Equal(22500m, result.TotalDepreciationPosted);
            Assert.NotNull(result.JournalId);

            var mayLine = result.Lines.Single(l => l.FixedAssetId == mayAsset.Id);
            Assert.False(mayLine.IsHalfYearRate);
            Assert.Equal(15m, mayLine.AppliedRatePercent);
            Assert.Equal(15000m, mayLine.DepreciationAmount);
            Assert.Equal(85000m, mayLine.ClosingWdv);

            var novLine = result.Lines.Single(l => l.FixedAssetId == novAsset.Id);
            Assert.True(novLine.IsHalfYearRate);
            Assert.Equal(7.5m, novLine.AppliedRatePercent);
            Assert.Equal(7500m, novLine.DepreciationAmount);
            Assert.Equal(92500m, novLine.ClosingWdv);

            var depJournal = await db.Journals
                .Include(j => j.Lines)
                .FirstAsync(j => j.Id == result.JournalId!.Value);
            Assert.Equal(JournalStatus.Posted, depJournal.Status);
            Assert.Equal(22500m, depJournal.Lines!.Sum(l => l.Debit));
            Assert.Equal(22500m, depJournal.Lines!.Sum(l => l.Credit));

            // Also verify calendar adapts dynamically
            var cal = await svc.GetTaxCalendarAsync(companyId, new DateTime(2026, 6, 10, 0, 0, 0, DateTimeKind.Utc));
            Assert.Contains(cal.Items, i => i.Title.Contains("GSTR-1"));
            Assert.Contains(cal.Items, i => i.Title.Contains("GSTR-3B"));
            Assert.Contains(cal.Items, i => i.Title.Contains("Advance Tax"));
        }

        [Fact]
        public async Task IncomeTaxOptimizer_Computes44Ad6PercentAnd8Percent_AndComparesOldVsNewRegime()
        {
            int companyId = await AllocateUniqueCompanyIdAsync();
            var ctx = CreateExecutionContext(companyId);
            using var db = GetDbContext(ctx);
            var (_, fy, _, _) = await SeedCompanyAsync(db, companyId);

            var partySvc = new PartyService(db);
            var customer = await partySvc.CreatePartyAsync(new PartyCreateDto
            {
                CompanyId = companyId,
                PartyName = "B2B Trade Buyer",
                PartyType = "Customer",
                RegistrationType = RegistrationType.Regular,
                GSTIN = "24AABCU9603R1ZM",
                StateCode = "24"
            }, "tester");

            var prodSvc = new ProductService(db);
            int prodId = await prodSvc.CreateProductAsync(new ProductCreateDto
            {
                CompanyId = companyId,
                ProductCode = "TRD-1",
                ProductName = "Wholesale Oil Crate",
                HSNCode = "1508",
                Unit = "BOX",
                PurchasePrice = 100m,
                SalePrice = 1000m,
                GSTPercent = 0m,
                IsStockItem = true
            }, companyId);

            var invSvc = new InvoiceService(db, new SequenceService(db), new PeriodLockService(db), new AuditService(db));
            // Purchase stock so FIFO COGS = 1,000,000 vs Sales 10,000,000 -> Book Profit ~ 9,000,000
            await invSvc.CreateInvoiceAsync(new InvoiceCreateDto
            {
                FinancialYearId = fy.Id,
                InvoiceType = "Purchase",
                InvoiceDate = new DateTime(2026, 4, 5, 0, 0, 0, DateTimeKind.Utc),
                PartyId = customer.Id,
                Items = [new InvoiceItemCreateDto { ProductId = prodId, Quantity = 10000, Rate = 100m, GSTPercent = 0m, Amount = 1000000m }]
            }, companyId, "tester");

            // Digital/Bank Credit Sale = Rs. 90,00,000
            await invSvc.CreateInvoiceAsync(new InvoiceCreateDto
            {
                FinancialYearId = fy.Id,
                InvoiceType = "Sales",
                InvoiceDate = new DateTime(2026, 5, 10, 0, 0, 0, DateTimeKind.Utc),
                PartyId = customer.Id,
                Remarks = "Credit",
                Items = [new InvoiceItemCreateDto { ProductId = prodId, Quantity = 9000, Rate = 1000m, GSTPercent = 0m, Amount = 9000000m }]
            }, companyId, "tester");

            // Cash Sale = Rs. 10,00,000
            await invSvc.CreateInvoiceAsync(new InvoiceCreateDto
            {
                FinancialYearId = fy.Id,
                InvoiceType = "Sales",
                InvoiceDate = new DateTime(2026, 6, 10, 0, 0, 0, DateTimeKind.Utc),
                PartyId = customer.Id,
                Remarks = "Cash",
                Items = [new InvoiceItemCreateDto { ProductId = prodId, Quantity = 1000, Rate = 1000m, GSTPercent = 0m, Amount = 1000000m }]
            }, companyId, "tester");

            var svc = BuildService(db);
            var opt = await svc.GetIncomeTaxOptimizerAsync(companyId, fy.Id, deductions80C: 150000m, deductions80D: 25000m);

            Assert.Equal(10000000m, opt.TotalTurnover);
            Assert.Equal(9000000m, opt.DigitalBankTurnover);
            Assert.Equal(1000000m, opt.CashTurnover);
            Assert.True(opt.Is44AdEligible);
            // Presumptive 44AD profit = 6% * 90,00,000 (5,40,000) + 8% * 10,00,000 (80,000) = 6,20,000
            Assert.Equal(620000m, opt.Presumptive44AdProfit);
            Assert.Equal(0m, opt.Tax44AdNewRegime); // Sec 87A rebate up to Rs.12L under New Regime!
            Assert.Equal("Section 44AD + New Regime", opt.RecommendedStrategy);
            Assert.Equal(0m, opt.LowestTaxPayable);
            Assert.Equal(4, opt.AdvanceTaxSchedule.Count);
        }
    }
}
