using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Xunit;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using CheckBook.Domain.Sales;
using CheckBook.Domain.Inventory;
using CheckBook.Domain.Accounting;
using CheckBook.Domain.Masters;
using CheckBook.Infrastructure.Persistence;
using CheckBook.Infrastructure.Dashboard.Services;
using CheckBook.Infrastructure.Accounting.Services;
using Moq;

namespace CheckBook.Tests.Unit.Services.Dashboard
{
    public class DashboardServiceTests : IDisposable
    {
        private readonly ApplicationDbContext _context;
        private readonly DashboardService _dashboardService;
        private readonly Mock<CheckBook.Application.Common.Interfaces.IExecutionContext> _mockExecutionContext;

        public DashboardServiceTests()
        {
            var options = new DbContextOptionsBuilder<ApplicationDbContext>()
                .UseInMemoryDatabase(databaseName: Guid.NewGuid().ToString())
                .ConfigureWarnings(w => w.Ignore(Microsoft.EntityFrameworkCore.Diagnostics.InMemoryEventId.TransactionIgnoredWarning))
                .Options;

            _mockExecutionContext = new Mock<CheckBook.Application.Common.Interfaces.IExecutionContext>();
            _mockExecutionContext.Setup(m => m.TenantId).Returns(1);
            _mockExecutionContext.Setup(m => m.Username).Returns("testuser");
            _mockExecutionContext.Setup(m => m.Role).Returns("Admin");

            _context = new ApplicationDbContext(options, _mockExecutionContext.Object);
            
            _context.FinancialYears.Add(new CheckBook.Domain.Accounting.FinancialYear 
            { 
                Id = 1, CompanyId = 1, IsCurrent = true, 
                StartDate = new DateTime(2025, 4, 1, 0, 0, 0, DateTimeKind.Utc), 
                EndDate = new DateTime(2027, 3, 31, 0, 0, 0, DateTimeKind.Utc) 
            });
            _context.SaveChanges();

            var outstandingService = new CheckBook.Infrastructure.Accounting.Services.OutstandingService(_context);
            _dashboardService = new DashboardService(_context, outstandingService);
        }

        public void Dispose()
        {
            _context.Database.EnsureDeleted();
            _context.Dispose();
        }

        [Fact]
        public async Task GetDashboardInitAsync_ShouldIsolateCompanyAndFy()
        {
            _mockExecutionContext.Setup(m => m.TenantId).Returns(1);

            //, CompanyId = 1, IsCurrent = true, StartDate = new DateTime(2025, 4, 1, 0, 0, 0, DateTimeKind.Utc), EndDate = new DateTime(2026, 3, 31, 0, 0, 0, DateTimeKind.Utc) });

            _context.Invoices.AddRange(
                new Invoice { Id = 1, CompanyId = 1, FinancialYearId = 1, InvoiceType = "Sales", InvoiceDate = new DateTime(2026, 1, 15, 0, 0, 0, DateTimeKind.Utc), NetAmount = 100, IsCancelled = false },
                new Invoice { Id = 3, CompanyId = 1, FinancialYearId = 2, InvoiceType = "Sales", InvoiceDate = new DateTime(2026, 1, 15, 0, 0, 0, DateTimeKind.Utc), NetAmount = 400, IsCancelled = false }
            );
            await _context.SaveChangesAsync();
            _context.ChangeTracker.Clear();

            _mockExecutionContext.Setup(m => m.TenantId).Returns(2);
            _context.Invoices.Add(
                new Invoice { Id = 2, CompanyId = 2, FinancialYearId = 1, InvoiceType = "Sales", InvoiceDate = new DateTime(2026, 1, 15, 0, 0, 0, DateTimeKind.Utc), NetAmount = 200, IsCancelled = false }
            );
            await _context.SaveChangesAsync();

            _mockExecutionContext.Setup(m => m.TenantId).Returns(1);
            var result = await _dashboardService.GetDashboardInitAsync(1, new DateTime(2026, 1, 15, 0, 0, 0, DateTimeKind.Utc));
            
            Assert.Equal(100m, result.Kpis.TodaysSales);
            Assert.Equal(100m, result.Kpis.MonthlySales);
        }

        [Fact]
        public async Task GetDashboardInitAsync_ShouldCalculateMetricsCorrectly()
        {
            int cid = 1, fy = 1;
            var bizDate = new DateTime(2026, 5, 10, 0, 0, 0, DateTimeKind.Utc);
            
            var party = new Party { Id = 10, CompanyId = cid, PartyType = "Customer" };
            var partyAcc = new Account { Id = 10, CompanyId = cid, AccountName = "Customer", AccountGroup = "Sundry Debtors" };
            _context.Parties.Add(party);
            _context.Accounts.Add(partyAcc);

            _context.Invoices.Add(new Invoice { Id = 1, CompanyId = cid, FinancialYearId = fy, PartyId = 10, Party = party, InvoiceType = "Sales", InvoiceDate = bizDate, NetAmount = 1500, IsCancelled = false });
            _context.Invoices.Add(new Invoice { Id = 2, CompanyId = cid, FinancialYearId = fy, PartyId = 10, Party = party, InvoiceType = "Sales", InvoiceDate = bizDate.AddDays(-1), NetAmount = 2000, IsCancelled = false });
            _context.Invoices.Add(new Invoice { Id = 3, CompanyId = cid, FinancialYearId = fy, PartyId = 10, Party = party, InvoiceType = "Sales", InvoiceDate = bizDate, NetAmount = 500, IsCancelled = true });
            _context.Invoices.Add(new Invoice { Id = 4, CompanyId = cid, FinancialYearId = fy, PartyId = 10, Party = party, InvoiceType = "Purchase", InvoiceDate = bizDate.AddDays(-5), NetAmount = 3000, IsCancelled = false });
            
            _context.Invoices.Add(new Invoice { Id = 10, CompanyId = cid, FinancialYearId = fy, PartyId = 10, Party = party, InvoiceType = "Sales", InvoiceDate = bizDate.AddDays(-35), NetAmount = 100, IsCancelled = false });
            _context.Invoices.Add(new Invoice { Id = 11, CompanyId = cid, FinancialYearId = fy, PartyId = 10, Party = party, InvoiceType = "Sales", InvoiceDate = bizDate.AddDays(-40), NetAmount = 100, IsCancelled = false });

            // Original Journals to establish Outstanding amounts
            var jo1 = new Journal { Id = 301, CompanyId = cid, FinancialYearId = fy, Status = JournalStatus.Posted, VoucherDate = bizDate };
            jo1.Lines = new List<JournalLine> {
                new JournalLine { Id = 201, InvoiceId = 1, Debit = 1500, Journal = jo1, AccountId = 10 },
                new JournalLine { Id = 202, Credit = 1500, Journal = jo1, AccountId = 10 }
            };
            var jo2 = new Journal { Id = 302, CompanyId = cid, FinancialYearId = fy, Status = JournalStatus.Posted, VoucherDate = bizDate.AddDays(-1) };
            jo2.Lines = new List<JournalLine> {
                new JournalLine { Id = 203, InvoiceId = 2, Debit = 2000, Journal = jo2, AccountId = 10 },
                new JournalLine { Id = 204, Credit = 2000, Journal = jo2, AccountId = 10 }
            };
            var jo4 = new Journal { Id = 304, CompanyId = cid, FinancialYearId = fy, Status = JournalStatus.Posted, VoucherDate = bizDate.AddDays(-5) };
            jo4.Lines = new List<JournalLine> {
                new JournalLine { Id = 207, InvoiceId = 4, Credit = 3000, Journal = jo4, AccountId = 10 },
                new JournalLine { Id = 208, Debit = 3000, Journal = jo4, AccountId = 10 }
            };
            var jo10 = new Journal { Id = 310, CompanyId = cid, FinancialYearId = fy, Status = JournalStatus.Posted, VoucherDate = bizDate.AddDays(-35) };
            jo10.Lines = new List<JournalLine> {
                new JournalLine { Id = 210, InvoiceId = 10, Debit = 100, Journal = jo10, AccountId = 10 },
                new JournalLine { Id = 211, Credit = 100, Journal = jo10, AccountId = 10 }
            };
            var jo11 = new Journal { Id = 311, CompanyId = cid, FinancialYearId = fy, Status = JournalStatus.Posted, VoucherDate = bizDate.AddDays(-40) };
            jo11.Lines = new List<JournalLine> {
                new JournalLine { Id = 212, InvoiceId = 11, Debit = 100, Journal = jo11, AccountId = 10 },
                new JournalLine { Id = 213, Credit = 100, Journal = jo11, AccountId = 10 }
            };
            _context.Journals.AddRange(jo1, jo2, jo4, jo10, jo11);

            var j1 = new Journal { Id = 201, CompanyId = cid, FinancialYearId = fy, Status = JournalStatus.Posted, VoucherDate = bizDate };
            j1.Lines = new List<JournalLine> {
                new JournalLine { Id = 101, InvoiceId = 1, Credit = 500, Journal = j1, AccountId = 10 },
                new JournalLine { Id = 103, Debit = 500, Journal = j1, AccountId = 10 } // Balance
            };
            
            var j2 = new Journal { Id = 202, CompanyId = cid, FinancialYearId = fy, Status = JournalStatus.Posted, VoucherDate = bizDate.AddDays(-5) };
            j2.Lines = new List<JournalLine> {
                new JournalLine { Id = 102, InvoiceId = 4, Debit = 1000, Journal = j2, AccountId = 10 },
                new JournalLine { Id = 104, Credit = 1000, Journal = j2, AccountId = 10 } // Balance
            };
            
            _context.Journals.Add(j1);
            _context.Journals.Add(j2);

            _context.InventoryLayers.Add(new InventoryLayer { Id = 1, CompanyId = cid, FinancialYearId = fy, ProductId = 1, RemainingQty = 10, CostPrice = 50, IsCancelled = false });
            _context.InventoryLayers.Add(new InventoryLayer { Id = 2, CompanyId = cid, FinancialYearId = fy, ProductId = 1, RemainingQty = 5, CostPrice = 60, IsCancelled = false });

            _context.Products.Add(new Product { Id = 1, CompanyId = cid, IsStockItem = true, IsActive = true, CurrentStock = 5, ReorderLevel = 10 });
            _context.Products.Add(new Product { Id = 2, CompanyId = cid, IsStockItem = true, IsActive = true, CurrentStock = 20, ReorderLevel = 10 });

            await _context.SaveChangesAsync();

            var result = await _dashboardService.GetDashboardInitAsync(cid, bizDate);

            Assert.Equal(1500m, result.Kpis.TodaysSales);
            Assert.Equal(3500m, result.Kpis.MonthlySales);
            Assert.Equal(3200m, result.Kpis.Receivable);
            Assert.Equal(2000m, result.Kpis.Payable);
            Assert.Equal(800m, result.Kpis.StockValue);
            Assert.Equal(1, result.PendingActions.LowStock);
            Assert.Single(result.InventoryAlerts);
            Assert.Equal(3, result.PendingActions.OverdueReceivables);
        }

        [Fact]
        public async Task NetProfit_ShouldReconcileWithProfitAndLossService()
        {
            int cid = 1, fy = 1;
            var bizDate = new DateTime(2026, 12, 31, 0, 0, 0, DateTimeKind.Utc);
            
            var a1 = new Account { Id = 1, CompanyId = cid, AccountName = "Sales", AccountGroup = "Direct Incomes" };
            var a2 = new Account { Id = 2, CompanyId = cid, AccountName = "Purchase", AccountGroup = "Direct Expenses" };
            var a3 = new Account { Id = 3, CompanyId = cid, AccountName = "Other Income", AccountGroup = "Indirect Incomes" };
            var a4 = new Account { Id = 4, CompanyId = cid, AccountName = "Rent", AccountGroup = "Indirect Expenses" };
            var a5 = new Account { Id = 5, CompanyId = cid, AccountName = "Bank", AccountGroup = "Assets" };
            
            _context.Accounts.AddRange(a1, a2, a3, a4, a5);

            var j = new Journal 
            { 
                Id = 1, CompanyId = cid, FinancialYearId = fy, Status = JournalStatus.Posted, VoucherDate = bizDate
            };
            j.Lines = new List<JournalLine>
            {
                new JournalLine { AccountId = 1, Account = a1, Credit = 5000, Journal = j },
                new JournalLine { AccountId = 2, Account = a2, Debit = 2000, Journal = j },
                new JournalLine { AccountId = 3, Account = a3, Credit = 500, Journal = j },
                new JournalLine { AccountId = 4, Account = a4, Debit = 1000, Journal = j },
                new JournalLine { AccountId = 5, Account = a5, Debit = 2500, Journal = j }
            };
            _context.Journals.Add(j);

            await _context.SaveChangesAsync();

            var result = await _dashboardService.GetDashboardInitAsync(cid, bizDate);
            Assert.Equal(2500m, result.Kpis.NetProfit);

            var tbService = new TrialBalanceService(_context);
            var pnlService = new ProfitAndLossService(tbService);
            var authPnl = await pnlService.GetProfitAndLossAsync(cid, fy, null, bizDate);

            Assert.Equal(authPnl.NetProfit, result.Kpis.NetProfit);
        }

        [Fact]
        public async Task GetDashboardTrendAsync_ShouldAggregatePurchaseAndSalesCorrectly()
        {
            int cid = 1, fy = 1;
            var day1 = new DateTime(2026, 6, 1, 0, 0, 0, DateTimeKind.Utc);
            var day2 = new DateTime(2026, 6, 2, 0, 0, 0, DateTimeKind.Utc);

            _context.Invoices.AddRange(
                new Invoice { Id = 1, CompanyId = cid, FinancialYearId = fy, InvoiceType = "Sales", InvoiceDate = day1, NetAmount = 100, IsCancelled = false },
                new Invoice { Id = 2, CompanyId = cid, FinancialYearId = fy, InvoiceType = "Sales", InvoiceDate = day1, NetAmount = 200, IsCancelled = false },
                new Invoice { Id = 3, CompanyId = cid, FinancialYearId = fy, InvoiceType = "Purchase", InvoiceDate = day1, NetAmount = 150, IsCancelled = false },
                new Invoice { Id = 4, CompanyId = cid, FinancialYearId = fy, InvoiceType = "PurchaseReturn", InvoiceDate = day1, NetAmount = 50, IsCancelled = false },
                new Invoice { Id = 5, CompanyId = cid, FinancialYearId = fy, InvoiceType = "Sales", InvoiceDate = day2, NetAmount = 500, IsCancelled = false }
            );

            var a1 = new Account { Id = 101, CompanyId = cid, AccountName = "Sales", AccountGroup = "Direct Incomes" };
            var a2 = new Account { Id = 102, CompanyId = cid, AccountName = "Purchase", AccountGroup = "Direct Expenses" };
            var a3 = new Account { Id = 103, CompanyId = cid, AccountName = "Cash", AccountGroup = "Cash-in-hand" };
            _context.Accounts.AddRange(a1, a2, a3);

            var j1 = new Journal { Id = 301, CompanyId = cid, FinancialYearId = fy, Status = JournalStatus.Posted, VoucherDate = day1 };
            j1.Lines = new List<JournalLine> {
                new JournalLine { AccountId = 101, Account = a1, Credit = 300, Journal = j1 },
                new JournalLine { AccountId = 102, Account = a2, Debit = 100, Journal = j1 },
                new JournalLine { AccountId = 103, Account = a3, Debit = 200, Journal = j1 } // Balance (Asset)
            };
            
            var j2 = new Journal { Id = 302, CompanyId = cid, FinancialYearId = fy, Status = JournalStatus.Posted, VoucherDate = day2 };
            j2.Lines = new List<JournalLine> {
                new JournalLine { AccountId = 101, Account = a1, Credit = 500, Journal = j2 },
                new JournalLine { AccountId = 103, Account = a3, Debit = 500, Journal = j2 } // Balance (Asset)
            };
            _context.Journals.AddRange(j1, j2);

            await _context.SaveChangesAsync();

            var trends = await _dashboardService.GetDashboardTrendAsync(cid, day2, "Daily");
            var trendList = trends.ToList();

            Assert.Equal(2, trendList.Count);
            
            var t1 = trendList.First(x => x.Date == day1);
            Assert.Equal(300m, t1.SalesAmount);
            Assert.Equal(100m, t1.PurchaseAmount);
            Assert.Equal(200m, t1.ProfitAmount);

            var t2 = trendList.First(x => x.Date == day2);
            Assert.Equal(500m, t2.SalesAmount);
            Assert.Equal(0m, t2.PurchaseAmount);
            Assert.Equal(500m, t2.ProfitAmount);
        }
        [Fact]
        public async Task LowStock_ShouldUseStrictLessThanRule()
        {
            int cid = 1;
            var bizDate = new DateTime(2026, 5, 10, 0, 0, 0, DateTimeKind.Utc);
            
            _context.Products.Add(new Product { Id = 10, CompanyId = cid, IsStockItem = true, IsActive = true, CurrentStock = 5, ReorderLevel = 10 }); // Low
            _context.Products.Add(new Product { Id = 11, CompanyId = cid, IsStockItem = true, IsActive = true, CurrentStock = 10, ReorderLevel = 10 }); // Exact Reorder Level -> Not Low
            _context.Products.Add(new Product { Id = 12, CompanyId = cid, IsStockItem = true, IsActive = true, CurrentStock = 15, ReorderLevel = 10 }); // Safe
            
            await _context.SaveChangesAsync();

            var result = await _dashboardService.GetDashboardInitAsync(cid, bizDate);

            Assert.Equal(1, result.PendingActions.LowStock);
            Assert.Single(result.InventoryAlerts);
            Assert.Equal(10, result.InventoryAlerts[0].ProductId);
        }
    
        [Fact]
        public async Task FYResolution_ZeroValidFY_ShouldThrow()
        {
            var options = new DbContextOptionsBuilder<ApplicationDbContext>()
                .UseInMemoryDatabase(databaseName: Guid.NewGuid().ToString())
                .ConfigureWarnings(x => x.Ignore(InMemoryEventId.TransactionIgnoredWarning))
                .Options;
            var ctx = new ApplicationDbContext(options, _mockExecutionContext.Object);
            var service = new DashboardService(ctx, new CheckBook.Infrastructure.Accounting.Services.OutstandingService(ctx));
            
            await Assert.ThrowsAsync<InvalidOperationException>(() => service.GetDashboardInitAsync(1, DateTime.UtcNow));
        }

        [Fact]
        public async Task FYResolution_ClosedFY_ShouldThrow()
        {
            var options = new DbContextOptionsBuilder<ApplicationDbContext>()
                .UseInMemoryDatabase(databaseName: Guid.NewGuid().ToString())
                .ConfigureWarnings(x => x.Ignore(InMemoryEventId.TransactionIgnoredWarning))
                .Options;
            var ctx = new ApplicationDbContext(options, _mockExecutionContext.Object);
            ctx.FinancialYears.Add(new FinancialYear { Id = 1, CompanyId = 1, StartDate = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc), EndDate = new DateTime(2026, 12, 31, 0, 0, 0, DateTimeKind.Utc), IsClosed = true });
            await ctx.SaveChangesAsync();
            var service = new DashboardService(ctx, new CheckBook.Infrastructure.Accounting.Services.OutstandingService(ctx));
            
            await Assert.ThrowsAsync<InvalidOperationException>(() => service.GetDashboardInitAsync(1, new DateTime(2026, 6, 1, 0, 0, 0, DateTimeKind.Utc)));
        }

        [Fact]
        public async Task FYResolution_MultipleValidFY_ShouldThrow()
        {
            var options = new DbContextOptionsBuilder<ApplicationDbContext>()
                .UseInMemoryDatabase(databaseName: Guid.NewGuid().ToString())
                .ConfigureWarnings(x => x.Ignore(InMemoryEventId.TransactionIgnoredWarning))
                .Options;
            var ctx = new ApplicationDbContext(options, _mockExecutionContext.Object);
            ctx.FinancialYears.Add(new FinancialYear { Id = 1, CompanyId = 1, StartDate = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc), EndDate = new DateTime(2026, 12, 31, 0, 0, 0, DateTimeKind.Utc), IsClosed = false });
            ctx.FinancialYears.Add(new FinancialYear { Id = 2, CompanyId = 1, StartDate = new DateTime(2026, 6, 1, 0, 0, 0, DateTimeKind.Utc), EndDate = new DateTime(2027, 5, 31, 0, 0, 0, DateTimeKind.Utc), IsClosed = false });
            await ctx.SaveChangesAsync();
            var service = new DashboardService(ctx, new CheckBook.Infrastructure.Accounting.Services.OutstandingService(ctx));
            
            await Assert.ThrowsAsync<InvalidOperationException>(() => service.GetDashboardInitAsync(1, new DateTime(2026, 8, 1, 0, 0, 0, DateTimeKind.Utc)));
        }

        [Fact]
        public async Task OverdueReceivables_BoundaryTests_ShouldStrictlyFollowAgeingRule()
        {
            var options = new DbContextOptionsBuilder<ApplicationDbContext>()
                .UseInMemoryDatabase(databaseName: Guid.NewGuid().ToString())
                .ConfigureWarnings(x => x.Ignore(InMemoryEventId.TransactionIgnoredWarning))
                .Options;
            var ctx = new ApplicationDbContext(options, _mockExecutionContext.Object);
            var service = new DashboardService(ctx, new CheckBook.Infrastructure.Accounting.Services.OutstandingService(ctx));

            int cid = 1;
            var bizDate = new DateTime(2026, 5, 10, 0, 0, 0, DateTimeKind.Utc);
            ctx.FinancialYears.Add(new FinancialYear { Id = 1, CompanyId = cid, StartDate = bizDate.AddYears(-1), EndDate = bizDate.AddYears(1), IsCurrent = true });
            
            var party = new Party { Id = 1, CompanyId = cid, PartyType = "Customer" };
            ctx.Parties.Add(party);

            // 1. Same-day unpaid -> NOT overdue
            ctx.Invoices.Add(new Invoice { Id = 1, CompanyId = cid, FinancialYearId = 1, PartyId = 1, Party = party, InvoiceType = "Sales", InvoiceDate = bizDate, NetAmount = 100, IsCancelled = false });
            // 2. Previous-day unpaid -> OVERDUE
            ctx.Invoices.Add(new Invoice { Id = 2, CompanyId = cid, FinancialYearId = 1, PartyId = 1, Party = party, InvoiceType = "Sales", InvoiceDate = bizDate.AddDays(-1), NetAmount = 200, IsCancelled = false });
            // 3. Paid old invoice -> NOT overdue
            var i3 = new Invoice { Id = 3, CompanyId = cid, FinancialYearId = 1, PartyId = 1, Party = party, InvoiceType = "Sales", InvoiceDate = bizDate.AddDays(-10), NetAmount = 300, IsCancelled = false };
            ctx.Invoices.Add(i3);
            // 4. Partially paid old invoice -> OVERDUE
            var i4 = new Invoice { Id = 4, CompanyId = cid, FinancialYearId = 1, PartyId = 1, Party = party, InvoiceType = "Sales", InvoiceDate = bizDate.AddDays(-5), NetAmount = 400, IsCancelled = false };
            ctx.Invoices.Add(i4);
            // 5. Cancelled invoice -> NOT overdue
            ctx.Invoices.Add(new Invoice { Id = 5, CompanyId = cid, FinancialYearId = 1, PartyId = 1, Party = party, InvoiceType = "Sales", InvoiceDate = bizDate.AddDays(-2), NetAmount = 500, IsCancelled = true });
            // 6. Cross-company invoice -> NOT overdue
            ctx.Invoices.Add(new Invoice { Id = 6, CompanyId = 2, FinancialYearId = 1, PartyId = 1, Party = party, InvoiceType = "Sales", InvoiceDate = bizDate.AddDays(-2), NetAmount = 600, IsCancelled = false });

            var a1 = new Account { Id = 1, CompanyId = cid, AccountName = "Sales", AccountGroup = "Direct Incomes" };
            var a3 = new Account { Id = 3, CompanyId = cid, AccountName = "Bank", AccountGroup = "Bank Accounts" };
            ctx.Accounts.AddRange(a1, a3);

            var j1 = new Journal { Id = 1, CompanyId = cid, FinancialYearId = 1, Status = JournalStatus.Posted, VoucherDate = bizDate };
            j1.Lines = new List<JournalLine> {
                new JournalLine { AccountId = 1, Account = a1, Credit = 300, Journal = j1, InvoiceId = 3 },
                new JournalLine { AccountId = 3, Account = a3, Debit = 300, Journal = j1 }
            };
            var j2 = new Journal { Id = 2, CompanyId = cid, FinancialYearId = 1, Status = JournalStatus.Posted, VoucherDate = bizDate };
            j2.Lines = new List<JournalLine> {
                new JournalLine { AccountId = 1, Account = a1, Credit = 100, Journal = j2, InvoiceId = 4 },
                new JournalLine { AccountId = 3, Account = a3, Debit = 100, Journal = j2 }
            };
            ctx.Journals.AddRange(j1, j2);

            await ctx.SaveChangesAsync();

            var result = await service.GetDashboardInitAsync(cid, bizDate);

            // Only invoice 2 (200) and invoice 4 (partial 300) are overdue. Total count = 2.
            Assert.Equal(2, result.PendingActions.OverdueReceivables);
        }

        [Fact]
        public async Task TrendPeriods_ShouldRespectGroupingLabels()
        {
            var options = new DbContextOptionsBuilder<ApplicationDbContext>()
                .UseInMemoryDatabase(databaseName: Guid.NewGuid().ToString())
                .ConfigureWarnings(x => x.Ignore(InMemoryEventId.TransactionIgnoredWarning))
                .Options;
            var ctx = new ApplicationDbContext(options, _mockExecutionContext.Object);
            var service = new DashboardService(ctx, new CheckBook.Infrastructure.Accounting.Services.OutstandingService(ctx));

            int cid = 1;
            var bizDate = new DateTime(2026, 5, 10, 0, 0, 0, DateTimeKind.Utc);
            ctx.FinancialYears.Add(new FinancialYear { Id = 1, CompanyId = cid, StartDate = bizDate.AddYears(-1), EndDate = bizDate.AddYears(1), IsCurrent = true });
            
            ctx.Invoices.Add(new Invoice { Id = 1, CompanyId = cid, FinancialYearId = 1, InvoiceType = "Sales", InvoiceDate = bizDate, NetAmount = 100, IsCancelled = false });
            ctx.Invoices.Add(new Invoice { Id = 2, CompanyId = cid, FinancialYearId = 1, InvoiceType = "Sales", InvoiceDate = bizDate.AddDays(-1), NetAmount = 200, IsCancelled = false });
            ctx.Invoices.Add(new Invoice { Id = 3, CompanyId = cid, FinancialYearId = 1, InvoiceType = "Sales", InvoiceDate = bizDate.AddMonths(-1), NetAmount = 300, IsCancelled = false });
            
            await ctx.SaveChangesAsync();

            var daily = await service.GetDashboardTrendAsync(cid, bizDate, "Daily");
            Assert.Equal(3, daily.Count());
            Assert.Contains(daily, d => d.PeriodLabel == bizDate.ToString("dd MMM yyyy"));

            var monthly = await service.GetDashboardTrendAsync(cid, bizDate, "Monthly");
            Assert.Equal(2, monthly.Count()); // May and April
            Assert.Contains(monthly, d => d.PeriodLabel == bizDate.ToString("MMM yyyy"));

            var yearly = await service.GetDashboardTrendAsync(cid, bizDate, "Yearly");
            Assert.Single(yearly); // All in 2026
            Assert.Equal("2026", yearly.First().PeriodLabel);
        }

    }
}


