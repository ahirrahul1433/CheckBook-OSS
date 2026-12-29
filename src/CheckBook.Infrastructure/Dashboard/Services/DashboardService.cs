using CheckBook.Application.Dashboard.DTOs;
using CheckBook.Application.Dashboard.Interfaces;
using CheckBook.Domain.Accounting;
using CheckBook.Domain.Sales;
using CheckBook.Infrastructure.Common.Helpers;
using CheckBook.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;

namespace CheckBook.Infrastructure.Dashboard.Services
{
    public class DashboardService : IDashboardService
    {
        private readonly ApplicationDbContext _context;
        private readonly CheckBook.Application.Accounting.Interfaces.IOutstandingService _outstandingService;

        public DashboardService(ApplicationDbContext context, CheckBook.Application.Accounting.Interfaces.IOutstandingService outstandingService)
        {
            _context = context;
            _outstandingService = outstandingService;
        }

        private async Task<List<int>> GetPnLAccountIdsAsync(int companyId)
        {
            var groupMap = (await _context.AccountGroups
                .AsNoTracking()
                .Where(g => g.CompanyId == companyId)
                .Select(g => new { g.GroupName, g.Nature, g.ParentGroupName })
                .ToListAsync())
                .GroupBy(g => g.GroupName, StringComparer.OrdinalIgnoreCase)
                .ToDictionary(g => g.Key, g => (g.First().Nature, g.First().ParentGroupName), StringComparer.OrdinalIgnoreCase);

            var accounts = await _context.Accounts
                .AsNoTracking()
                .Where(a => a.CompanyId == companyId && a.IsActive)
                .Select(a => new { a.Id, a.AccountGroup })
                .ToListAsync();

            return accounts
                .Where(a =>
                {
                    groupMap.TryGetValue(a.AccountGroup ?? string.Empty, out var info);
                    return AccountingGroupHelper.IsPnLGroup(a.AccountGroup, info.Nature, info.ParentGroupName);
                })
                .Select(a => a.Id)
                .ToList();
        }

        private async Task<int> ResolveFinancialYearIdAsync(int companyId, DateTime businessDate)
        {
            var dateUtc = DateTime.SpecifyKind(businessDate.Date, DateTimeKind.Utc);
            
            var currentFy = await _context.FinancialYears.FirstOrDefaultAsync(fy => fy.CompanyId == companyId && fy.IsCurrent);
            if (currentFy != null) return currentFy.Id;

            var validFys = await _context.FinancialYears
                .Where(fy => fy.CompanyId == companyId && !fy.IsClosed && fy.StartDate <= dateUtc && fy.EndDate >= dateUtc)
                .ToListAsync();

            if (validFys.Count == 0)
            {
                throw new InvalidOperationException("No Open Financial Year found for the given business date.");
            }
            if (validFys.Count > 1)
            {
                throw new InvalidOperationException("Multiple Open Financial Years found for the given business date. Please mark one as IsCurrent.");
            }
            
            return validFys.Single().Id;
        }

        public async Task<DashboardInitDto> GetDashboardInitAsync(int companyId, DateTime businessDate)
        {
            var init = new DashboardInitDto();
            int financialYearId = await ResolveFinancialYearIdAsync(companyId, businessDate);

            // 1. KPI Aggregation (Optimized scalar queries)
            // Ensure DateTime parameters are UTC to satisfy Npgsql strict timestamp with time zone requirements
            var startOfMonth = DateTime.SpecifyKind(new DateTime(businessDate.Year, businessDate.Month, 1), DateTimeKind.Utc);
            var today = DateTime.SpecifyKind(businessDate.Date, DateTimeKind.Utc);

            // Sales (Posted invoices only: !IsCancelled)
            var salesQuery = _context.Invoices
                .Where(i => i.CompanyId == companyId && i.FinancialYearId == financialYearId && i.InvoiceType == "Sales" && !i.IsCancelled);

            init.Kpis.TodaysSales = await salesQuery
                .Where(i => i.InvoiceDate.Date == today)
                .SumAsync(i => (decimal?)i.NetAmount) ?? 0m;

            init.Kpis.MonthlySales = await salesQuery
                .Where(i => i.InvoiceDate.Date >= startOfMonth && i.InvoiceDate.Date <= today)
                .SumAsync(i => (decimal?)i.NetAmount) ?? 0m;

            // Receivable / Payable (Using authoritative OutstandingService + Opening Balance Journals)
            var outCust = await _outstandingService.GetCustomerOutstandingAsync(companyId, asOfDate: today, outstandingOnly: true);
            init.Kpis.Receivable = outCust.Sum(o => o.OutstandingAmount);

            var outSupp = await _outstandingService.GetSupplierOutstandingAsync(companyId, asOfDate: today, outstandingOnly: true);
            init.Kpis.Payable = outSupp.Sum(o => o.OutstandingAmount);

            var coveredOpeningAccountIds = outCust
                .Concat(outSupp)
                .Where(o => o.InvoiceType == "OpeningBalance" && o.AccountId > 0)
                .Select(o => o.AccountId)
                .Distinct()
                .ToList();

            var allCompanyGroups = await _context.AccountGroups
                .AsNoTracking()
                .Where(g => g.CompanyId == companyId && g.IsActive)
                .Select(g => new { g.GroupName, g.ParentGroupName })
                .ToListAsync();

            var debtorGroupSet = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "Sundry Debtors" };
            var creditorGroupSet = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "Sundry Creditors" };
            bool expandedGroups;
            do
            {
                expandedGroups = false;
                foreach (var g in allCompanyGroups)
                {
                    if (!string.IsNullOrWhiteSpace(g.ParentGroupName))
                    {
                        if (debtorGroupSet.Contains(g.ParentGroupName) && debtorGroupSet.Add(g.GroupName))
                            expandedGroups = true;
                        if (creditorGroupSet.Contains(g.ParentGroupName) && creditorGroupSet.Add(g.GroupName))
                            expandedGroups = true;
                    }
                }
            } while (expandedGroups);

            var debtorGroupList = debtorGroupSet.ToList();
            var creditorGroupList = creditorGroupSet.ToList();

            var debtorOpeningByAccount = await _context.JournalLines
                .Where(jl => jl.Journal != null &&
                             jl.Journal.CompanyId == companyId &&
                             jl.Journal.FinancialYearId == financialYearId &&
                             (jl.Journal.Status == JournalStatus.Posted || jl.Journal.Status == JournalStatus.Reversed) &&
                             jl.Journal.VoucherType == "Opening" &&
                             !coveredOpeningAccountIds.Contains(jl.AccountId) &&
                             jl.Account != null &&
                             jl.Account.IsActive &&
                             jl.Account.AccountGroup != null &&
                             debtorGroupList.Contains(jl.Account.AccountGroup))
                .GroupBy(jl => jl.AccountId)
                .Select(g => (g.Sum(x => (decimal?)x.Debit) ?? 0m) - (g.Sum(x => (decimal?)x.Credit) ?? 0m))
                .ToListAsync();

            foreach (var net in debtorOpeningByAccount)
            {
                if (net > 0m) init.Kpis.Receivable += net;
                else if (net < 0m) init.Kpis.Payable += Math.Abs(net);
            }

            var creditorOpeningByAccount = await _context.JournalLines
                .Where(jl => jl.Journal != null &&
                             jl.Journal.CompanyId == companyId &&
                             jl.Journal.FinancialYearId == financialYearId &&
                             (jl.Journal.Status == JournalStatus.Posted || jl.Journal.Status == JournalStatus.Reversed) &&
                             jl.Journal.VoucherType == "Opening" &&
                             !coveredOpeningAccountIds.Contains(jl.AccountId) &&
                             jl.Account != null &&
                             jl.Account.IsActive &&
                             jl.Account.AccountGroup != null &&
                             creditorGroupList.Contains(jl.Account.AccountGroup))
                .GroupBy(jl => jl.AccountId)
                .Select(g => (g.Sum(x => (decimal?)x.Credit) ?? 0m) - (g.Sum(x => (decimal?)x.Debit) ?? 0m))
                .ToListAsync();

            foreach (var net in creditorOpeningByAccount)
            {
                if (net > 0m) init.Kpis.Payable += net;
                else if (net < 0m) init.Kpis.Receivable += Math.Abs(net);
            }

            // Cash and Bank
            var cashAccounts = await _context.Accounts
                .Where(a => a.CompanyId == companyId &&
                    (a.AccountGroup == "Cash-in-hand" ||
                     a.AccountCode == "AST001" ||
                     (a.AccountCode != null && a.AccountCode.ToUpper() == "CASH")))
                .Select(a => a.Id)
                .ToListAsync();
            var bankAccounts = await _context.Accounts
                .Where(a => a.CompanyId == companyId &&
                    (a.AccountGroup == "Bank Accounts" ||
                     a.AccountCode == "AST002" ||
                     (a.AccountCode != null && a.AccountCode.ToUpper() == "BANK")))
                .Select(a => a.Id)
                .ToListAsync();

            var cashDr = await _context.JournalLines.Where(jl => jl.Journal!.CompanyId == companyId && jl.Journal.FinancialYearId == financialYearId && (jl.Journal.Status == JournalStatus.Posted || jl.Journal.Status == JournalStatus.Reversed) && jl.Journal.VoucherDate.Date <= today && cashAccounts.Contains(jl.AccountId)).SumAsync(jl => (decimal?)jl.Debit) ?? 0m;
            var cashCr = await _context.JournalLines.Where(jl => jl.Journal!.CompanyId == companyId && jl.Journal.FinancialYearId == financialYearId && (jl.Journal.Status == JournalStatus.Posted || jl.Journal.Status == JournalStatus.Reversed) && jl.Journal.VoucherDate.Date <= today && cashAccounts.Contains(jl.AccountId)).SumAsync(jl => (decimal?)jl.Credit) ?? 0m;
            init.Kpis.CashBalance = cashDr - cashCr;

            var bankDr = await _context.JournalLines.Where(jl => jl.Journal!.CompanyId == companyId && jl.Journal.FinancialYearId == financialYearId && (jl.Journal.Status == JournalStatus.Posted || jl.Journal.Status == JournalStatus.Reversed) && jl.Journal.VoucherDate.Date <= today && bankAccounts.Contains(jl.AccountId)).SumAsync(jl => (decimal?)jl.Debit) ?? 0m;
            var bankCr = await _context.JournalLines.Where(jl => jl.Journal!.CompanyId == companyId && jl.Journal.FinancialYearId == financialYearId && (jl.Journal.Status == JournalStatus.Posted || jl.Journal.Status == JournalStatus.Reversed) && jl.Journal.VoucherDate.Date <= today && bankAccounts.Contains(jl.AccountId)).SumAsync(jl => (decimal?)jl.Credit) ?? 0m;
            init.Kpis.BankBalance = bankDr - bankCr;

            // H-04: Stock Value across all active company FIFO layers (aligned with Balance Sheet & Stock Statement)
            var stockLayers = await _context.InventoryLayers
                .AsNoTracking()
                .Where(il => il.CompanyId == companyId && !il.IsCancelled && il.RemainingQty > 0)
                .SumAsync(il => (decimal?)Math.Round(il.RemainingQty * il.CostPrice, 4)) ?? 0m;
            init.Kpis.StockValue = Math.Round(stockLayers, 2, MidpointRounding.AwayFromZero);

            // Net Profit (Authoritative P&L calculation: Incomes - Expenses)
            var pnlAccountIds = await GetPnLAccountIdsAsync(companyId);

            var pnlLines = await _context.JournalLines
                .Where(jl => jl.Journal!.CompanyId == companyId && jl.Journal.FinancialYearId == financialYearId && (jl.Journal.Status == JournalStatus.Posted || jl.Journal.Status == JournalStatus.Reversed) && jl.Journal.VoucherDate.Date <= today && pnlAccountIds.Contains(jl.AccountId))
                .GroupBy(jl => 1)
                .Select(g => new {
                    TotalCr = g.Sum(x => (decimal?)x.Credit) ?? 0m,
                    TotalDr = g.Sum(x => (decimal?)x.Debit) ?? 0m
                })
                .FirstOrDefaultAsync();

            init.Kpis.NetProfit = (pnlLines?.TotalCr ?? 0m) - (pnlLines?.TotalDr ?? 0m);

            // 2. Pending Actions (Scalar queries)
            var unpostedVouchers = await _context.Journals
                .Where(j => j.CompanyId == companyId && j.FinancialYearId == financialYearId && j.Status == JournalStatus.Draft)
                .CountAsync();
            init.PendingActions.UnpostedVouchers = unpostedVouchers;

            // Overdue Receivables using exact Outstanding balance
            // Age = AgeingDate - InvoiceDate, where AgeingDate is businessDate.
            // A fully unpaid invoice with InvoiceDate = businessDate must NOT be overdue.
            // An unpaid invoice older than businessDate MUST be overdue.
            // M-01: Exclude OpeningBalance rows (InvoiceId == 0) from invoice overdue count
            init.PendingActions.OverdueReceivables = outCust.Count(o => o.InvoiceId > 0 && o.InvoiceDate.Date < today);

            // Low Stock (CurrentStock < ReorderLevel)
            var lowStockItems = await _context.Products
                .Where(p => p.CompanyId == companyId && p.IsActive && p.IsStockItem && p.CurrentStock < p.ReorderLevel)
                .Select(p => new DashboardInventoryAlertDto
                {
                    ProductId = p.Id,
                    ProductCode = p.ProductCode ?? "",
                    ProductName = p.ProductName,
                    CurrentStock = p.CurrentStock,
                    ReorderLevel = p.ReorderLevel
                })
                .ToListAsync();

            init.PendingActions.LowStock = lowStockItems.Count;
            init.InventoryAlerts = lowStockItems.Take(5).ToList();

            var expiryCutoff = today.AddDays(30);
            init.PendingActions.ExpiringStockCount = await _context.InventoryLayers
                .AsNoTracking()
                .CountAsync(l => l.CompanyId == companyId && !l.IsCancelled && l.RemainingQty > 0 && l.ExpiryDate != null && l.ExpiryDate <= expiryCutoff);

            init.PendingActions.PendingChequesCount = await _context.Journals
                .AsNoTracking()
                .CountAsync(j => j.CompanyId == companyId && j.Status == JournalStatus.Posted && !j.IsReversal && j.InstrumentType == "Cheque" && !j.IsReconciled);

            return init;
        }

        public async Task<IEnumerable<DashboardTrendPointDto>> GetDashboardTrendAsync(int companyId, DateTime businessDate, string period = "Daily")
        {
            int financialYearId = await ResolveFinancialYearIdAsync(companyId, businessDate);

            var invoiceBase = _context.Invoices
                .Where(i => i.CompanyId == companyId && i.FinancialYearId == financialYearId && !i.IsCancelled);

            var pnlAccountIds = await GetPnLAccountIdsAsync(companyId);

            var pnlBase = _context.JournalLines
                .Where(jl => jl.Journal!.CompanyId == companyId && jl.Journal.FinancialYearId == financialYearId && (jl.Journal.Status == JournalStatus.Posted || jl.Journal.Status == JournalStatus.Reversed) && pnlAccountIds.Contains(jl.AccountId));

            // A Financial Year contains max 366 days.
            // Materializing DAILY aggregates before further grouping is completely safe and highly performant.
            var invStats = await invoiceBase
                .GroupBy(i => i.InvoiceDate.Date)
                .Select(g => new {
                    Date = g.Key,
                    Sales = g.Sum(i => i.InvoiceType == "Sales" ? (decimal?)i.NetAmount : 0m) ?? 0m,
                    Purchase = g.Sum(i => i.InvoiceType == "Purchase" ? (decimal?)i.NetAmount : 0m) ?? 0m,
                    PurchaseReturn = g.Sum(i => i.InvoiceType == "PurchaseReturn" ? (decimal?)i.NetAmount : 0m) ?? 0m
                })
                .ToListAsync();

            var pnlStats = await pnlBase
                .GroupBy(jl => jl.Journal!.VoucherDate.Date)
                .Select(g => new {
                    Date = g.Key,
                    Cr = g.Sum(jl => (decimal?)jl.Credit) ?? 0m,
                    Dr = g.Sum(jl => (decimal?)jl.Debit) ?? 0m
                })
                .ToListAsync();

            var allDates = invStats.Select(x => x.Date).Union(pnlStats.Select(x => x.Date)).Distinct().OrderBy(d => d).ToList();

            var result = new List<DashboardTrendPointDto>();

            // Helper to get group key based on period
            Func<DateTime, (DateTime Date, string Label)> getGroupKey = d =>
            {
                if (period == "Monthly") return (new DateTime(d.Year, d.Month, 1), d.ToString("MMM yyyy"));
                if (period == "Yearly") return (new DateTime(d.Year, 1, 1), d.Year.ToString());
                if (period == "Weekly")
                {
                    // standard week calculation
                    int diff = (7 + (d.DayOfWeek - DayOfWeek.Monday)) % 7;
                    var startOfWeek = d.AddDays(-diff).Date;
                    return (startOfWeek, $"Week of {startOfWeek:dd MMM}");
                }
                return (d.Date, d.ToString("dd MMM yyyy")); // Daily default
            };

            var groupedDates = allDates.GroupBy(d => getGroupKey(d));

            foreach (var group in groupedDates)
            {
                var groupDates = group.ToList();
                var matchingInvs = invStats.Where(x => groupDates.Contains(x.Date)).ToList();
                var matchingPnls = pnlStats.Where(x => groupDates.Contains(x.Date)).ToList();

                result.Add(new DashboardTrendPointDto
                {
                    Date = DateTime.SpecifyKind(group.Key.Date, DateTimeKind.Utc),
                    PeriodLabel = group.Key.Label,
                    SalesAmount = matchingInvs.Sum(x => x.Sales),
                    PurchaseAmount = matchingInvs.Sum(x => x.Purchase - x.PurchaseReturn),
                    ProfitAmount = matchingPnls.Sum(x => x.Cr - x.Dr)
                });
            }

            return result;
        }

        public async Task<DashboardWidgetsDto> GetDashboardWidgetsAsync(int companyId, DateTime businessDate, int days = 30)
        {
            var today = DateTime.SpecifyKind(businessDate.Date, DateTimeKind.Utc);
            var fromDate = today.AddDays(-days);

            var recentInvoices = await _context.Invoices
                .AsNoTracking()
                .Where(i => i.CompanyId == companyId && !i.IsCancelled && i.InvoiceDate.Date <= today)
                .OrderByDescending(i => i.InvoiceDate)
                .ThenByDescending(i => i.Id)
                .Take(10)
                .Select(i => new DashboardRecentTransactionDto
                {
                    Date = i.InvoiceDate,
                    VoucherNo = i.InvoiceNo,
                    Type = i.InvoiceType,
                    Narration = i.Remarks,
                    Amount = i.NetAmount,
                    Status = "Posted"
                })
                .ToListAsync();

            var recentJournals = await _context.Journals
                .AsNoTracking()
                .Include(j => j.Lines)
                .Where(j => j.CompanyId == companyId && j.Status == JournalStatus.Posted && !j.IsReversal && !j.IsAutoGenerated && j.VoucherDate.Date <= today)
                .OrderByDescending(j => j.VoucherDate)
                .ThenByDescending(j => j.Id)
                .Take(10)
                .ToListAsync();

            var journalTransactions = recentJournals.Select(j => new DashboardRecentTransactionDto
            {
                Date = j.VoucherDate,
                VoucherNo = j.VoucherNo,
                Type = j.VoucherType,
                Narration = j.Narration,
                Amount = j.Lines?.Sum(l => l.Debit) ?? 0m,
                Status = j.Status.ToString()
            });

            var recentTransactions = recentInvoices
                .Concat(journalTransactions)
                .OrderByDescending(t => t.Date)
                .Take(10)
                .ToList();

            var topCustomers = await _context.Invoices
                .AsNoTracking()
                .Where(i => i.CompanyId == companyId &&
                            i.InvoiceType == "Sales" &&
                            !i.IsCancelled &&
                            i.InvoiceDate.Date >= fromDate &&
                            i.InvoiceDate.Date <= today)
                .GroupBy(i => new { i.PartyId, i.Party!.PartyName })
                .Select(g => new DashboardTopCustomerDto
                {
                    PartyId = g.Key.PartyId,
                    PartyName = g.Key.PartyName,
                    TotalSales = g.Sum(i => i.NetAmount)
                })
                .OrderByDescending(x => x.TotalSales)
                .Take(5)
                .ToListAsync();

            var fastMovingProducts = await _context.InvoiceItems
                .AsNoTracking()
                .Where(it => it.Invoice!.CompanyId == companyId &&
                             it.Invoice.InvoiceType == "Sales" &&
                             !it.Invoice.IsCancelled &&
                             it.Invoice.InvoiceDate.Date >= fromDate &&
                             it.Invoice.InvoiceDate.Date <= today)
                .GroupBy(it => new { it.ProductId, it.Product!.ProductName })
                .Select(g => new DashboardFastMovingProductDto
                {
                    ProductId = g.Key.ProductId,
                    ProductName = g.Key.ProductName,
                    QuantitySold = g.Sum(it => it.Quantity)
                })
                .OrderByDescending(x => x.QuantitySold)
                .Take(5)
                .ToListAsync();

            var custOutstanding = (await _outstandingService.GetCustomerOutstandingAsync(companyId, asOfDate: today, outstandingOnly: true)).ToList();
            var suppOutstanding = (await _outstandingService.GetSupplierOutstandingAsync(companyId, asOfDate: today, outstandingOnly: true)).ToList();

            var outstandingInvoiceIds = custOutstanding.Select(o => o.InvoiceId)
                .Concat(suppOutstanding.Select(o => o.InvoiceId))
                .Where(id => id > 0)
                .Distinct()
                .ToList();

            var dueDatesByInvoiceId = outstandingInvoiceIds.Count == 0
                ? new Dictionary<int, DateTime?>()
                : await _context.Invoices
                    .AsNoTracking()
                    .Where(i => i.CompanyId == companyId && outstandingInvoiceIds.Contains(i.Id))
                    .ToDictionaryAsync(i => i.Id, i => i.DueDate);

            DashboardAgeingBucketsDto ComputeAgeing(IEnumerable<CheckBook.Application.Accounting.DTOs.OutstandingDto> items)
            {
                var buckets = new DashboardAgeingBucketsDto();
                foreach (var item in items)
                {
                    var refDate = (dueDatesByInvoiceId.TryGetValue(item.InvoiceId, out var dd) && dd.HasValue
                        ? dd.Value
                        : item.InvoiceDate).Date;
                    int age = Math.Max(0, (int)(today - refDate).TotalDays);
                    if (age <= 30) buckets.Bucket0To30 += item.OutstandingAmount;
                    else if (age <= 60) buckets.Bucket31To60 += item.OutstandingAmount;
                    else if (age <= 90) buckets.Bucket61To90 += item.OutstandingAmount;
                    else buckets.Bucket90Plus += item.OutstandingAmount;
                }
                return buckets;
            }

            return new DashboardWidgetsDto
            {
                RecentTransactions = recentTransactions,
                TopCustomers = topCustomers,
                FastMovingProducts = fastMovingProducts,
                ReceivableAgeing = ComputeAgeing(custOutstanding),
                PayableAgeing = ComputeAgeing(suppOutstanding)
            };
        }
    }
}




