using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using CheckBook.Application.Common.Interfaces;
using CheckBook.Domain.Accounting;
using CheckBook.Domain.Common;
using CheckBook.Domain.Inventory;
using CheckBook.Domain.Masters;
using CheckBook.Domain.Sales;
using CheckBook.Infrastructure.Accounting.Services;
using CheckBook.Infrastructure.Audit;
using CheckBook.Infrastructure.Common.Helpers;
using CheckBook.Infrastructure.Common.Services;
using CheckBook.Infrastructure.Inventory.Reports.Services;
using CheckBook.Infrastructure.Inventory.Services;
using CheckBook.Infrastructure.Persistence;
using CheckBook.Infrastructure.Persistence.Services;
using CheckBook.Infrastructure.Purchase.Reports.Services;
using CheckBook.Infrastructure.Sales.Reports.Services;
using CheckBook.Infrastructure.Sales.Services;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Moq;
using Xunit;

namespace CheckBook.Tests.Unit.Services
{
    public class V144ReportAndLedgerAuditTests
    {
        private static ApplicationDbContext CreateDbContext(int tenantId = 1)
        {
            var options = new DbContextOptionsBuilder<ApplicationDbContext>()
                .UseInMemoryDatabase(databaseName: Guid.NewGuid().ToString())
                .ConfigureWarnings(w => w.Ignore(InMemoryEventId.TransactionIgnoredWarning))
                .Options;

            var ctx = new Mock<IExecutionContext>();
            ctx.Setup(c => c.TenantId).Returns(tenantId);
            ctx.Setup(c => c.Role).Returns(Roles.SuperAdmin);
            ctx.Setup(c => c.Username).Returns("auditor");

            return new ApplicationDbContext(options, ctx.Object);
        }

        [Fact]
        public void UtcDateRange_ToUtcStartAndEnd_CoversFullCalendarDay()
        {
            var d = new DateTime(2026, 12, 6, 0, 0, 0, DateTimeKind.Unspecified);
            var start = UtcDateRange.ToUtcStart(d);
            var end = UtcDateRange.ToUtcEnd(d);

            Assert.Equal(new DateTime(2026, 12, 6, 0, 0, 0, DateTimeKind.Utc), start);
            Assert.Equal(new DateTime(2026, 12, 6, 23, 59, 59, DateTimeKind.Utc).AddTicks(9_999_999), end);
        }

        [Fact]
        public async Task LedgerService_ExcludesDraftVouchers_AndIncludesPostedReversedPairs()
        {
            using var db = CreateDbContext();
            var fyStart = new DateTime(2026, 4, 1, 0, 0, 0, DateTimeKind.Utc);
            var fyEnd = new DateTime(2027, 3, 31, 0, 0, 0, DateTimeKind.Utc);
            db.FinancialYears.Add(new FinancialYear
            {
                Id = 1, CompanyId = 1, YearName = "2026-27", StartDate = fyStart, EndDate = fyEnd, IsCurrent = true
            });
            var cash = new Account { Id = 1, CompanyId = 1, AccountCode = "CASH", AccountName = "Cash", AccountGroup = "Cash-in-hand", IsActive = true };
            var sales = new Account { Id = 2, CompanyId = 1, AccountCode = "SALES", AccountName = "Sales", AccountGroup = "Direct Incomes", IsActive = true };
            db.Accounts.AddRange(cash, sales);

            db.Journals.AddRange(
                // Unposted Draft — must be excluded
                new Journal
                {
                    Id = 1, CompanyId = 1, FinancialYearId = 1, VoucherDate = new DateTime(2026, 4, 5, 0, 0, 0, DateTimeKind.Utc),
                    VoucherType = "Receipt", VoucherNo = "DR-1", Status = JournalStatus.Draft,
                    Lines = [new() { AccountId = 1, Debit = 5000m }, new() { AccountId = 2, Credit = 5000m }]
                },
                // Reversed original + Posted reversal pair — nets to 0
                new Journal
                {
                    Id = 2, CompanyId = 1, FinancialYearId = 1, VoucherDate = new DateTime(2026, 4, 6, 0, 0, 0, DateTimeKind.Utc),
                    VoucherType = "Receipt", VoucherNo = "RC-1", Status = JournalStatus.Reversed,
                    Lines = [new() { AccountId = 1, Debit = 1000m }, new() { AccountId = 2, Credit = 1000m }]
                },
                new Journal
                {
                    Id = 3, CompanyId = 1, FinancialYearId = 1, VoucherDate = new DateTime(2026, 4, 6, 0, 0, 0, DateTimeKind.Utc),
                    VoucherType = "Receipt", VoucherNo = "REV-1", Status = JournalStatus.Posted, IsReversal = true,
                    Lines = [new() { AccountId = 2, Debit = 1000m }, new() { AccountId = 1, Credit = 1000m }]
                },
                // Active Posted entry
                new Journal
                {
                    Id = 4, CompanyId = 1, FinancialYearId = 1, VoucherDate = new DateTime(2026, 4, 7, 0, 0, 0, DateTimeKind.Utc),
                    VoucherType = "Receipt", VoucherNo = "RC-2", Status = JournalStatus.Posted,
                    Lines = [new() { AccountId = 1, Debit = 300m }, new() { AccountId = 2, Credit = 300m }]
                });
            await db.SaveChangesAsync();

            var ledger = await new LedgerService(db).GetLedgerAsync(1, 1, 1, fyStart, fyEnd);

            Assert.DoesNotContain(ledger.Transactions, t => t.VoucherNo == "DR-1");
            Assert.Equal(1300m, ledger.TotalDebit);
            Assert.Equal(1000m, ledger.TotalCredit);
            Assert.Equal(300m, ledger.ClosingBalance);
            Assert.Equal("Dr", ledger.ClosingBalanceType);
        }

        [Fact]
        public async Task ReversedVoucherPair_NetsToZero_InBooks_PhaseB_AndOutstanding()
        {
            using var db = CreateDbContext();
            var fyStart = new DateTime(2026, 4, 1, 0, 0, 0, DateTimeKind.Utc);
            var fyEnd = new DateTime(2027, 3, 31, 0, 0, 0, DateTimeKind.Utc);
            db.FinancialYears.Add(new FinancialYear
            {
                Id = 1, CompanyId = 1, YearName = "2026-27", StartDate = fyStart, EndDate = fyEnd, IsCurrent = true
            });
            var cash = new Account { Id = 1, CompanyId = 1, AccountCode = "CASH", AccountName = "Main Cash", AccountGroup = "Cash-in-hand", IsActive = true };
            var custAcc = new Account { Id = 2, CompanyId = 1, AccountCode = "CUST", AccountName = "Customer Co", AccountGroup = "Sundry Debtors", IsActive = true };
            var salesAcc = new Account { Id = 3, CompanyId = 1, AccountCode = "SALE", AccountName = "Sales", AccountGroup = "Direct Incomes", IsActive = true };
            var party = new Party { Id = 1, CompanyId = 1, AccountId = 2, PartyName = "Customer Co", PartyType = "Customer", IsActive = true };
            var inv = new Invoice
            {
                Id = 1, CompanyId = 1, FinancialYearId = 1, PartyId = 1, Party = party,
                InvoiceType = "Sales", InvoiceNo = "INV-1", InvoiceDate = new DateTime(2026, 4, 5, 0, 0, 0, DateTimeKind.Utc),
                NetAmount = 1000m, IsCancelled = false
            };
            db.Accounts.AddRange(cash, custAcc, salesAcc);
            db.Parties.Add(party);
            db.Invoices.Add(inv);

            db.Journals.AddRange(
                // Original invoice posting
                new Journal
                {
                    Id = 1, CompanyId = 1, FinancialYearId = 1, VoucherDate = new DateTime(2026, 4, 5, 0, 0, 0, DateTimeKind.Utc),
                    VoucherType = "Sales", VoucherNo = "INV-1", Status = JournalStatus.Posted,
                    Lines = [new() { AccountId = 2, InvoiceId = 1, Debit = 1000m }, new() { AccountId = 3, Credit = 1000m }]
                },
                // Receipt 500 (later Reversed) + Reversal 500 (Posted)
                new Journal
                {
                    Id = 2, CompanyId = 1, FinancialYearId = 1, VoucherDate = new DateTime(2026, 4, 6, 0, 0, 0, DateTimeKind.Utc),
                    VoucherType = "Receipt", VoucherNo = "RCPT-1", Status = JournalStatus.Reversed,
                    Lines = [new() { AccountId = 1, Debit = 500m }, new() { AccountId = 2, InvoiceId = 1, Credit = 500m }]
                },
                new Journal
                {
                    Id = 3, CompanyId = 1, FinancialYearId = 1, VoucherDate = new DateTime(2026, 4, 6, 0, 0, 0, DateTimeKind.Utc),
                    VoucherType = "Receipt", VoucherNo = "REV-RCPT-1", Status = JournalStatus.Posted, IsReversal = true,
                    Lines = [new() { AccountId = 2, InvoiceId = 1, Debit = 500m }, new() { AccountId = 1, Credit = 500m }]
                });
            await db.SaveChangesAsync();

            var from = new DateTime(2026, 4, 1);
            var to = new DateTime(2026, 4, 30);

            var cashBook = await new BooksService(db).GetCashBookAsync(1, from, to, 1, 1);
            Assert.Equal(0m, cashBook.ClosingBalance);

            var phaseB = new PhaseBAccountingReportService(db);
            var acctLedger = await phaseB.GetAccountLedgerAsync(1, 1, from, to);
            Assert.NotNull(acctLedger);
            Assert.Equal(0m, acctLedger!.ClosingBalance);

            var ledgerList = await phaseB.GetLedgerListAsync(1, from, to, null, null);
            Assert.Equal(0m, ledgerList.Single(x => x.AccountId == 1).ClosingBalance);

            var outstanding = await new OutstandingService(db).GetCustomerOutstandingAsync(1, null, to);
            var row = Assert.Single(outstanding);
            Assert.Equal(1000m, row.OutstandingAmount);
        }

        [Fact]
        public async Task ProductLedgerService_ExcludesCancelledRows_AndComputesPriorOpeningBalance()
        {
            using var db = CreateDbContext();
            var wh = new Warehouse { Id = 1, CompanyId = 1, WarehouseCode = "MAIN", WarehouseName = "Main", IsActive = true };
            var prod = new Product { Id = 1, CompanyId = 1, ProductCode = "P1", ProductName = "Oil", IsStockItem = true, IsActive = true };
            var party = new Party { Id = 1, CompanyId = 1, PartyName = "Cust", PartyType = "Customer", IsActive = true };
            var activeSale = new Invoice
            {
                Id = 10, CompanyId = 1, FinancialYearId = 1, PartyId = 1, Party = party,
                InvoiceType = "Sales", InvoiceNo = "S-1", InvoiceDate = new DateTime(2026, 4, 3, 10, 0, 0, DateTimeKind.Utc),
                IsCancelled = false,
                Items = [new() { Id = 10, CompanyId = 1, ProductId = 1, Quantity = 3m, Rate = 100m }]
            };
            var cancelledSale = new Invoice
            {
                Id = 11, CompanyId = 1, FinancialYearId = 1, PartyId = 1, Party = party,
                InvoiceType = "Sales", InvoiceNo = "S-CANC", InvoiceDate = new DateTime(2026, 4, 12, 10, 0, 0, DateTimeKind.Utc),
                IsCancelled = true,
                Items = [new() { Id = 11, CompanyId = 1, ProductId = 1, Quantity = 4m, Rate = 100m }]
            };
            db.Warehouses.Add(wh);
            db.Products.Add(prod);
            db.Parties.Add(party);
            db.Invoices.AddRange(activeSale, cancelledSale);

            var priorLayer = new InventoryLayer
            {
                Id = 1, CompanyId = 1, FinancialYearId = 1, ProductId = 1, WarehouseId = 1,
                LayerDate = new DateTime(2026, 4, 2, 9, 0, 0, DateTimeKind.Utc), OriginalQty = 10m, RemainingQty = 7m, CostPrice = 50m, IsCancelled = false
            };
            var cancelledLayer = new InventoryLayer
            {
                Id = 2, CompanyId = 1, FinancialYearId = 1, ProductId = 1, WarehouseId = 1,
                LayerDate = new DateTime(2026, 4, 11, 9, 0, 0, DateTimeKind.Utc), OriginalQty = 99m, RemainingQty = 99m, CostPrice = 50m, IsCancelled = true
            };
            var periodLayer = new InventoryLayer
            {
                Id = 3, CompanyId = 1, FinancialYearId = 1, ProductId = 1, WarehouseId = 1,
                LayerDate = new DateTime(2026, 4, 10, 9, 0, 0, DateTimeKind.Utc), OriginalQty = 5m, RemainingQty = 5m, CostPrice = 60m, IsCancelled = false
            };
            db.InventoryLayers.AddRange(priorLayer, cancelledLayer, periodLayer);
            db.FIFOAllocations.AddRange(
                new FIFOAllocation { Id = 1, CompanyId = 1, InventoryLayerId = 1, SaleInvoiceItemId = 10, Quantity = 3m, CostPrice = 50m },
                new FIFOAllocation { Id = 2, CompanyId = 1, InventoryLayerId = 1, SaleInvoiceItemId = 11, Quantity = 4m, CostPrice = 50m });
            await db.SaveChangesAsync();

            var rows = (await new ProductLedgerService(db).GetProductLedgerAsync(
                1, 1, 1, new DateTime(2026, 4, 5), new DateTime(2026, 4, 15))).ToList();

            var entry = Assert.Single(rows);
            Assert.Equal("Opening", entry.DocumentType);
            Assert.Equal("Opening Stock", entry.Description);
            Assert.Equal(5m, entry.Inward);
            // Prior opening (10 - 3 = 7) + period inward (5) = 12
            Assert.Equal(12m, entry.Balance);
        }

        [Fact]
        public async Task ProfitAndLossService_HonorsFromDatePeriodRange()
        {
            using var db = CreateDbContext();
            var fyStart = new DateTime(2026, 4, 1, 0, 0, 0, DateTimeKind.Utc);
            var fyEnd = new DateTime(2027, 3, 31, 0, 0, 0, DateTimeKind.Utc);
            db.FinancialYears.Add(new FinancialYear
            {
                Id = 1, CompanyId = 1, YearName = "2026-27", StartDate = fyStart, EndDate = fyEnd, IsCurrent = true
            });
            var cash = new Account { Id = 1, CompanyId = 1, AccountCode = "CASH", AccountName = "Cash", AccountGroup = "Cash-in-hand", IsActive = true };
            var sales = new Account { Id = 2, CompanyId = 1, AccountCode = "SALE", AccountName = "Sales", AccountGroup = "Direct Incomes", IsActive = true };
            var salary = new Account { Id = 3, CompanyId = 1, AccountCode = "SAL", AccountName = "Salary", AccountGroup = "Indirect Expenses", IsActive = true };
            db.Accounts.AddRange(cash, sales, salary);

            db.Journals.AddRange(
                // April
                new Journal
                {
                    Id = 1, CompanyId = 1, FinancialYearId = 1, VoucherDate = new DateTime(2026, 4, 10, 0, 0, 0, DateTimeKind.Utc),
                    VoucherType = "Sales", VoucherNo = "S-APR", Status = JournalStatus.Posted,
                    Lines = [new() { AccountId = 1, Debit = 1000m }, new() { AccountId = 2, Credit = 1000m }]
                },
                new Journal
                {
                    Id = 2, CompanyId = 1, FinancialYearId = 1, VoucherDate = new DateTime(2026, 4, 12, 0, 0, 0, DateTimeKind.Utc),
                    VoucherType = "Payment", VoucherNo = "P-APR", Status = JournalStatus.Posted,
                    Lines = [new() { AccountId = 3, Debit = 200m }, new() { AccountId = 1, Credit = 200m }]
                },
                // May
                new Journal
                {
                    Id = 3, CompanyId = 1, FinancialYearId = 1, VoucherDate = new DateTime(2026, 5, 10, 0, 0, 0, DateTimeKind.Utc),
                    VoucherType = "Sales", VoucherNo = "S-MAY", Status = JournalStatus.Posted,
                    Lines = [new() { AccountId = 1, Debit = 500m }, new() { AccountId = 2, Credit = 500m }]
                },
                new Journal
                {
                    Id = 4, CompanyId = 1, FinancialYearId = 1, VoucherDate = new DateTime(2026, 5, 15, 0, 0, 0, DateTimeKind.Utc),
                    VoucherType = "Payment", VoucherNo = "P-MAY", Status = JournalStatus.Posted,
                    Lines = [new() { AccountId = 3, Debit = 100m }, new() { AccountId = 1, Credit = 100m }]
                });
            await db.SaveChangesAsync();

            var pl = new ProfitAndLossService(new TrialBalanceService(db));
            var mayReport = await pl.GetProfitAndLossAsync(1, 1, new DateTime(2026, 5, 1), new DateTime(2026, 5, 31));

            Assert.Equal(500m, mayReport.TotalDirectIncome);
            Assert.Equal(100m, mayReport.TotalIndirectExpense);
            Assert.Equal(400m, mayReport.NetProfit);
        }

        [Fact]
        public async Task InventoryReports_ExcludeCancelled_AndComputeClosingValue()
        {
            using var db = CreateDbContext();
            var prod = new Product { Id = 1, CompanyId = 1, ProductCode = "P1", ProductName = "Ghee", Unit = "TIN", IsStockItem = true, IsActive = true, CurrentStock = 6m };
            var party = new Party { Id = 1, CompanyId = 1, PartyName = "Buyer", PartyType = "Customer", IsActive = true };
            var saleActive = new Invoice
            {
                Id = 1, CompanyId = 1, FinancialYearId = 1, PartyId = 1, Party = party,
                InvoiceType = "Sales", InvoiceNo = "SI-1", InvoiceDate = new DateTime(2026, 4, 11, 0, 0, 0, DateTimeKind.Utc),
                IsCancelled = false,
                Items = [new() { Id = 1, CompanyId = 1, ProductId = 1, Product = prod, Quantity = 4m, Rate = 100m }]
            };
            var saleCancelled = new Invoice
            {
                Id = 2, CompanyId = 1, FinancialYearId = 1, PartyId = 1, Party = party,
                InvoiceType = "Sales", InvoiceNo = "SI-CANC", InvoiceDate = new DateTime(2026, 4, 11, 0, 0, 0, DateTimeKind.Utc),
                IsCancelled = true,
                Items = [new() { Id = 2, CompanyId = 1, ProductId = 1, Product = prod, Quantity = 2m, Rate = 100m }]
            };
            db.Products.Add(prod);
            db.Parties.Add(party);
            db.Invoices.AddRange(saleActive, saleCancelled);
            db.InventoryLayers.AddRange(
                new InventoryLayer { Id = 1, CompanyId = 1, FinancialYearId = 1, ProductId = 1, LayerDate = new DateTime(2026, 4, 10, 0, 0, 0, DateTimeKind.Utc), OriginalQty = 10m, RemainingQty = 6m, CostPrice = 50m, IsCancelled = false },
                new InventoryLayer { Id = 2, CompanyId = 1, FinancialYearId = 1, ProductId = 1, LayerDate = new DateTime(2026, 4, 10, 0, 0, 0, DateTimeKind.Utc), OriginalQty = 50m, RemainingQty = 50m, CostPrice = 99m, IsCancelled = true },
                new InventoryLayer { Id = 3, CompanyId = 2, FinancialYearId = 2, ProductId = 1, LayerDate = new DateTime(2026, 4, 10, 0, 0, 0, DateTimeKind.Utc), OriginalQty = 80m, RemainingQty = 80m, CostPrice = 99m, IsCancelled = false });
            db.FIFOAllocations.AddRange(
                new FIFOAllocation { Id = 1, CompanyId = 1, InventoryLayerId = 1, SaleInvoiceItemId = 1, Quantity = 4m, CostPrice = 50m },
                new FIFOAllocation { Id = 2, CompanyId = 1, InventoryLayerId = 1, SaleInvoiceItemId = 2, Quantity = 2m, CostPrice = 50m });
            await db.SaveChangesAsync();

            var from = new DateTime(2026, 4, 1);
            var to = new DateTime(2026, 4, 15);

            var stmt = Assert.Single(await new StockStatementService(db).GetStockStatementAsync(1, from, to));
            Assert.Equal(10m, stmt.InwardQty);
            Assert.Equal(4m, stmt.OutwardQty);
            Assert.Equal(6m, stmt.ClosingQty);
            Assert.Equal(300m, stmt.ClosingValue);

            var val = Assert.Single(await new StockValuationService(db).GetStockValuationAsync(1, to));
            Assert.Equal(300m, val.TotalValue);

            var gp = Assert.Single(await new ItemWiseGrossProfitService(db).GetItemWiseGrossProfitAsync(1, from, to));
            Assert.Equal(400m, gp.SaleValue);
            Assert.Equal(200m, gp.COGS);
            Assert.Equal(200m, gp.GrossProfit);
        }

        [Fact]
        public async Task SalesAndPurchaseReports_IncludeCessAmount_InTotalsAndTaxSummary()
        {
            using var db = CreateDbContext();
            var d = new DateTime(2026, 4, 10, 0, 0, 0, DateTimeKind.Utc);
            var cust = new Party { Id = 1, CompanyId = 1, PartyName = "Cust", PartyType = "Customer" };
            var supp = new Party { Id = 2, CompanyId = 1, PartyName = "Supp", PartyType = "Supplier" };
            db.Parties.AddRange(cust, supp);
            db.Invoices.AddRange(
                new Invoice
                {
                    Id = 1, CompanyId = 1, FinancialYearId = 1, PartyId = 1, Party = cust,
                    InvoiceType = "Sales", InvoiceNo = "S-1", InvoiceDate = d,
                    GrossAmount = 1000m, CGSTAmount = 90m, SGSTAmount = 90m, CessAmount = 25m, TaxAmount = 205m, NetAmount = 1205m
                },
                new Invoice
                {
                    Id = 2, CompanyId = 1, FinancialYearId = 1, PartyId = 2, Party = supp,
                    InvoiceType = "Purchase", InvoiceNo = "P-1", InvoiceDate = d,
                    GrossAmount = 500m, CGSTAmount = 45m, SGSTAmount = 45m, CessAmount = 15m, TaxAmount = 105m, NetAmount = 605m
                });
            await db.SaveChangesAsync();

            var salesSvc = new SalesReportService(db);
            var custSummary = Assert.Single(await salesSvc.GetCustomerWiseSalesAsync(1, d, d));
            Assert.Equal(205m, custSummary.TotalTaxAmount);
            var salesTax = (await salesSvc.GetTaxSummaryAsync(1, d, d)).ToList();
            Assert.Equal(25m, salesTax.Single(t => t.TaxType == "Cess").TotalTaxAmount);

            var purSvc = new PurchaseReportService(db);
            var suppSummary = Assert.Single(await purSvc.GetSupplierWisePurchaseAsync(1, d, d));
            Assert.Equal(105m, suppSummary.TotalTaxAmount);
            var purTax = (await purSvc.GetTaxSummaryAsync(1, d, d)).ToList();
            Assert.Equal(15m, purTax.Single(t => t.TaxType == "Cess").TotalTaxAmount);
        }

        [Fact]
        public async Task InvoiceService_OnlyCancelledFilter_ReturnsOnlyCancelledInvoices()
        {
            using var db = CreateDbContext();
            var party = new Party { Id = 1, CompanyId = 1, PartyName = "Buyer", PartyType = "Customer" };
            db.Parties.Add(party);
            db.Invoices.AddRange(
                new Invoice { Id = 1, CompanyId = 1, FinancialYearId = 1, PartyId = 1, Party = party, InvoiceType = "Sales", InvoiceNo = "ACT-1", InvoiceDate = DateTime.UtcNow, IsCancelled = false },
                new Invoice { Id = 2, CompanyId = 1, FinancialYearId = 1, PartyId = 1, Party = party, InvoiceType = "Sales", InvoiceNo = "CANC-1", InvoiceDate = DateTime.UtcNow, IsCancelled = true });
            await db.SaveChangesAsync();

            var invSvc = new InvoiceService(db, new MockSequenceService(), new MockPeriodLockService(), new MockAuditService());

            var cancelledOnly = await invSvc.GetInvoicesPagedAsync(1, onlyCancelled: true);
            Assert.Equal(1, cancelledOnly.TotalCount);
            Assert.Equal("CANC-1", Assert.Single(cancelledOnly.Items).InvoiceNo);

            var activeOnly = await invSvc.GetInvoicesPagedAsync(1, onlyCancelled: false);
            Assert.Equal(1, activeOnly.TotalCount);
            Assert.Equal("ACT-1", Assert.Single(activeOnly.Items).InvoiceNo);

            var all = await invSvc.GetInvoicesPagedAsync(1);
            Assert.Equal(2, all.TotalCount);
        }
    }
}
