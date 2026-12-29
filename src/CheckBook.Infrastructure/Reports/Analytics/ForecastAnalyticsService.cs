using CheckBook.Application.Accounting.Interfaces;
using CheckBook.Application.Reports.Analytics.DTOs;
using CheckBook.Application.Reports.Analytics.Interfaces;
using CheckBook.Domain.Accounting;
using CheckBook.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace CheckBook.Infrastructure.Reports.Analytics
{
    public class ForecastAnalyticsService(
        ApplicationDbContext context,
        IOutstandingService outstandingService) : IForecastAnalyticsService
    {
        private readonly ApplicationDbContext _context = context;
        private readonly IOutstandingService _outstandingService = outstandingService;

        public async Task<DemandForecastReportDto> GetDemandForecastAsync(
            int companyId,
            int lookbackDays = 90,
            int leadTimeDays = 14,
            CancellationToken ct = default)
        {
            int effectiveLookback = Math.Clamp(lookbackDays, 7, 365);
            int effectiveLeadTime = Math.Clamp(leadTimeDays, 1, 90);

            var todayUtc = DateTime.SpecifyKind(DateTime.UtcNow.Date, DateTimeKind.Utc);
            var lookbackStartUtc = todayUtc.AddDays(-effectiveLookback);
            var lookbackEndExclUtc = todayUtc.AddDays(2);
            var expiryCutoffUtc = todayUtc.AddDays(46);

            var products = await _context.Products
                .AsNoTracking()
                .Where(p => p.CompanyId == companyId && p.IsActive && p.IsStockItem)
                .OrderBy(p => p.ProductName)
                .ToListAsync(ct);

            var salesItems = await _context.InvoiceItems
                .AsNoTracking()
                .Include(it => it.Invoice)
                .Where(it => it.Invoice != null &&
                             it.Invoice.CompanyId == companyId &&
                             !it.Invoice.IsCancelled &&
                             (it.Invoice.InvoiceType == "Sales" || it.Invoice.InvoiceType == "SalesReturn") &&
                             it.Invoice.InvoiceDate >= lookbackStartUtc &&
                             it.Invoice.InvoiceDate < lookbackEndExclUtc)
                .Select(it => new
                {
                    it.ProductId,
                    it.Invoice!.InvoiceType,
                    it.Quantity
                })
                .ToListAsync(ct);

            var netSoldMap = salesItems
                .GroupBy(x => x.ProductId)
                .ToDictionary(
                    g => g.Key,
                    g => Math.Max(0m, g.Sum(x => x.InvoiceType == "SalesReturn" ? -x.Quantity : x.Quantity)));

            var activeLayers = await _context.InventoryLayers
                .AsNoTracking()
                .Where(l => l.CompanyId == companyId && !l.IsCancelled && l.RemainingQty > 0m)
                .Select(l => new
                {
                    l.ProductId,
                    l.RemainingQty,
                    l.CostPrice,
                    l.ExpiryDate
                })
                .ToListAsync(ct);

            var layerStatsMap = activeLayers
                .GroupBy(l => l.ProductId)
                .ToDictionary(
                    g => g.Key,
                    g => new
                    {
                        StockValue = g.Sum(x => x.RemainingQty * x.CostPrice),
                        ExpiringQty = g.Where(x => x.ExpiryDate.HasValue && x.ExpiryDate.Value < expiryCutoffUtc)
                                       .Sum(x => x.RemainingQty),
                        EarliestExpiry = g.Where(x => x.ExpiryDate.HasValue && x.ExpiryDate.Value < expiryCutoffUtc)
                                          .Select(x => x.ExpiryDate)
                                          .OrderBy(d => d)
                                          .FirstOrDefault()
                    });

            var items = new List<DemandForecastItemDto>(products.Count);

            foreach (var p in products)
            {
                decimal totalSold = netSoldMap.GetValueOrDefault(p.Id, 0m);
                decimal dailyVelocity = totalSold > 0m
                    ? Math.Round(totalSold / effectiveLookback, 4, MidpointRounding.AwayFromZero)
                    : 0m;

                decimal daysOfCover = dailyVelocity > 0m
                    ? Math.Round(Math.Max(0m, p.CurrentStock) / dailyVelocity, 1, MidpointRounding.AwayFromZero)
                    : 999m;

                layerStatsMap.TryGetValue(p.Id, out var ls);
                decimal stockValue = ls != null && ls.StockValue > 0m
                    ? Round2(ls.StockValue)
                    : Round2(Math.Max(0m, p.CurrentStock) * p.PurchasePrice);
                decimal expiringQty = Round2(ls?.ExpiringQty ?? 0m);
                DateTime? earliestExpiry = ls?.EarliestExpiry;

                string status;
                if ((dailyVelocity > 0m && daysOfCover <= effectiveLeadTime) ||
                    (p.ReorderLevel > 0m && p.CurrentStock <= p.ReorderLevel))
                {
                    status = "ReorderNow";
                }
                else if (dailyVelocity > 0m && daysOfCover <= 30m)
                {
                    status = "LowCover";
                }
                else if (expiringQty > 0m)
                {
                    status = "ExpiringSoon";
                }
                else if (totalSold == 0m && p.CurrentStock > 0m)
                {
                    status = "DeadStock";
                }
                else
                {
                    status = "Healthy";
                }

                decimal suggestedReorderQty = 0m;
                int suggestedBoxes = 0;

                if (status is "ReorderNow" or "LowCover")
                {
                    decimal targetStock = Math.Max(dailyVelocity * (30m + effectiveLeadTime), p.ReorderLevel * 2m);
                    decimal deficit = targetStock - p.CurrentStock;
                    if (deficit > 0m)
                    {
                        if (p.UnitsPerBox > 1m)
                        {
                            suggestedBoxes = (int)Math.Ceiling(deficit / p.UnitsPerBox);
                            suggestedReorderQty = Round2(suggestedBoxes * p.UnitsPerBox);
                        }
                        else
                        {
                            suggestedReorderQty = Math.Ceiling(deficit);
                            suggestedBoxes = (int)suggestedReorderQty;
                        }
                    }
                }

                items.Add(new DemandForecastItemDto
                {
                    ProductId = p.Id,
                    ProductCode = p.ProductCode,
                    ProductName = p.ProductName,
                    Category = p.Category,
                    Unit = string.IsNullOrWhiteSpace(p.Unit) ? "PCS" : p.Unit,
                    UnitsPerBox = p.UnitsPerBox > 0m ? p.UnitsPerBox : 1m,
                    CurrentStock = Round2(p.CurrentStock),
                    ReorderLevel = Round2(p.ReorderLevel),
                    PurchasePrice = Round2(p.PurchasePrice),
                    StockValue = stockValue,
                    TotalSoldInPeriod = Round2(totalSold),
                    DailyVelocity = dailyVelocity,
                    DaysOfCover = daysOfCover,
                    SuggestedReorderQty = suggestedReorderQty,
                    SuggestedBoxes = suggestedBoxes,
                    EstimatedOrderCost = Round2(suggestedReorderQty * p.PurchasePrice),
                    ExpiringQtyNext45Days = expiringQty,
                    EarliestExpiryDate = earliestExpiry,
                    Status = status
                });
            }

            var ordered = items
                .OrderBy(i => StatusRank(i.Status))
                .ThenBy(i => i.DaysOfCover)
                .ThenByDescending(i => i.StockValue)
                .ThenBy(i => i.ProductName)
                .ToList();

            return new DemandForecastReportDto
            {
                CompanyId = companyId,
                LookbackDays = effectiveLookback,
                LeadTimeDays = effectiveLeadTime,
                GeneratedAtUtc = DateTime.UtcNow,
                ReorderNowCount = ordered.Count(i => i.Status == "ReorderNow"),
                LowCoverCount = ordered.Count(i => i.Status == "LowCover"),
                DeadStockCount = ordered.Count(i => i.Status == "DeadStock"),
                DeadStockValue = Round2(ordered.Where(i => i.Status == "DeadStock").Sum(i => i.StockValue)),
                ExpiringSoonCount = ordered.Count(i => i.ExpiringQtyNext45Days > 0m || i.Status == "ExpiringSoon"),
                Items = ordered
            };
        }

        public async Task<CashFlowForecastDto> GetCashFlowForecastAsync(int companyId, int horizonDays = 90, CancellationToken ct = default)
        {
            int effectiveHorizon = Math.Clamp(horizonDays, 30, 180);
            var todayUtc = DateTime.SpecifyKind(DateTime.UtcNow.Date, DateTimeKind.Utc);
            var lookback90StartUtc = todayUtc.AddDays(-90);
            var lookback180StartUtc = todayUtc.AddDays(-180);

            // 1. Current Liquid Cash + Bank Balance
            var cashIds = await _context.Accounts
                .AsNoTracking()
                .Where(a => a.CompanyId == companyId &&
                    (a.AccountGroup == "Cash-in-hand" ||
                     a.AccountCode == "AST001" ||
                     (a.AccountCode != null && a.AccountCode.ToUpper() == "CASH")))
                .Select(a => a.Id)
                .ToListAsync(ct);

            var bankIds = await _context.Accounts
                .AsNoTracking()
                .Where(a => a.CompanyId == companyId &&
                    (a.AccountGroup == "Bank Accounts" ||
                     a.AccountCode == "AST002" ||
                     (a.AccountCode != null && a.AccountCode.ToUpper() == "BANK")))
                .Select(a => a.Id)
                .ToListAsync(ct);

            decimal cashBalance = cashIds.Count == 0
                ? 0m
                : await _context.JournalLines
                    .Where(jl => jl.Journal != null &&
                                 jl.Journal.CompanyId == companyId &&
                                 (jl.Journal.Status == JournalStatus.Posted || jl.Journal.Status == JournalStatus.Reversed) &&
                                 cashIds.Contains(jl.AccountId))
                    .SumAsync(jl => (decimal?)(jl.Debit - jl.Credit), ct) ?? 0m;

            decimal bankBalance = bankIds.Count == 0
                ? 0m
                : await _context.JournalLines
                    .Where(jl => jl.Journal != null &&
                                 jl.Journal.CompanyId == companyId &&
                                 (jl.Journal.Status == JournalStatus.Posted || jl.Journal.Status == JournalStatus.Reversed) &&
                                 bankIds.Contains(jl.AccountId))
                    .SumAsync(jl => (decimal?)(jl.Debit - jl.Credit), ct) ?? 0m;

            decimal liquidBalance = Round2(cashBalance + bankBalance);

            // 2. Average Monthly Operating Expenses over last 90 days (Direct + Indirect Expenses, excluding COGS / Purchase / Wastage)
            var excludedExpenseCodes = new[] { "EXP001", "EXP006", "EXP007", "EXP008" };
            var opex90 = await _context.JournalLines
                .AsNoTracking()
                .Where(jl => jl.Journal != null &&
                             jl.Journal.CompanyId == companyId &&
                             jl.Journal.Status == JournalStatus.Posted &&
                             !jl.Journal.IsReversal &&
                             jl.Journal.VoucherDate >= lookback90StartUtc &&
                             jl.Journal.VoucherType != "Purchase" &&
                             jl.Journal.VoucherType != "Sales" &&
                             jl.Account != null &&
                             (jl.Account.AccountGroup == "Direct Expenses" ||
                              jl.Account.AccountGroup == "Indirect Expenses" ||
                              jl.Account.AccountGroup == "Expenses") &&
                             !excludedExpenseCodes.Contains(jl.Account.AccountCode))
                .SumAsync(jl => (decimal?)(jl.Debit - jl.Credit), ct) ?? 0m;

            decimal avgMonthlyOpex = Round2(Math.Max(0m, opex90) / 3m);

            // 3. Historical Customer Payment Delay (Receipt/Journal settlement vs Sales invoice date)
            var recentSalesInvoices = await _context.Invoices
                .AsNoTracking()
                .Where(i => i.CompanyId == companyId &&
                            !i.IsCancelled &&
                            i.InvoiceType == "Sales" &&
                            i.InvoiceDate >= lookback180StartUtc)
                .Select(i => new { i.Id, i.PartyId, i.InvoiceDate, i.DueDate })
                .ToListAsync(ct);

            var salesInvIds = recentSalesInvoices.Select(i => i.Id).ToList();
            var settlementLines = salesInvIds.Count == 0
                ? []
                : await _context.JournalLines
                    .AsNoTracking()
                    .Where(jl => jl.InvoiceId.HasValue &&
                                 salesInvIds.Contains(jl.InvoiceId.Value) &&
                                 jl.Credit > 0m &&
                                 jl.Journal != null &&
                                 jl.Journal.CompanyId == companyId &&
                                 jl.Journal.Status == JournalStatus.Posted &&
                                 !jl.Journal.IsReversal &&
                                 jl.Journal.VoucherType != "Sales")
                    .Select(jl => new
                    {
                        InvoiceId = jl.InvoiceId!.Value,
                        jl.Journal!.VoucherDate
                    })
                    .ToListAsync(ct);

            var salesById = recentSalesInvoices.ToDictionary(i => i.Id);
            var customerAvgDelayMap = settlementLines
                .Where(sl => salesById.ContainsKey(sl.InvoiceId))
                .GroupBy(sl => salesById[sl.InvoiceId].PartyId)
                .ToDictionary(
                    g => g.Key,
                    g => (int)Math.Round(g.Average(sl =>
                        Math.Max(0, (sl.VoucherDate.Date - salesById[sl.InvoiceId].InvoiceDate.Date).TotalDays))));

            // 4. Open Customer Receivables & Supplier Payables
            var parties = await _context.Parties
                .AsNoTracking()
                .Where(p => p.CompanyId == companyId)
                .ToDictionaryAsync(p => p.Id, ct);

            var openReceivables = await _outstandingService.GetCustomerOutstandingAsync(companyId, outstandingOnly: true);
            var openPayables = await _outstandingService.GetSupplierOutstandingAsync(companyId, outstandingOnly: true);

            var allOpenIds = openReceivables.Select(o => o.InvoiceId)
                .Concat(openPayables.Select(o => o.InvoiceId))
                .Distinct()
                .ToList();

            var dueDateMap = allOpenIds.Count == 0
                ? new Dictionary<int, DateTime?>()
                : await _context.Invoices
                    .AsNoTracking()
                    .Where(i => allOpenIds.Contains(i.Id))
                    .ToDictionaryAsync(i => i.Id, i => i.DueDate, ct);

            // Compute projected inflows & outflows for 30, 60, 90 (or custom) horizons
            var horizons = new[] { 30, 60, 90 };
            var buckets = new List<CashFlowBucketDto>(horizons.Length);

            foreach (int h in horizons)
            {
                var cutoffDate = todayUtc.AddDays(h);
                decimal projInflow = 0m;
                decimal projOutflow = 0m;

                foreach (var rec in openReceivables.Where(r => r.OutstandingAmount > 0m))
                {
                    parties.TryGetValue(rec.PartyId, out var party);
                    int creditDays = party?.CreditDays > 0 ? party.CreditDays : 15;
                    dueDateMap.TryGetValue(rec.InvoiceId, out var dueDate);
                    DateTime baseDue = (dueDate ?? rec.InvoiceDate.AddDays(creditDays)).Date;
                    int histDelay = customerAvgDelayMap.GetValueOrDefault(rec.PartyId, creditDays);
                    int extraSlip = Math.Max(0, histDelay - creditDays);
                    DateTime expectedCollection = baseDue.AddDays(extraSlip);

                    if (expectedCollection <= cutoffDate.Date)
                    {
                        int overdueDays = Math.Max(0, (todayUtc.Date - baseDue).Days);
                        decimal weight = overdueDays > 90 ? 0.65m : (overdueDays > 60 ? 0.85m : 1.0m);
                        projInflow += rec.OutstandingAmount * weight;
                    }
                }

                foreach (var pay in openPayables.Where(p => p.OutstandingAmount > 0m))
                {
                    parties.TryGetValue(pay.PartyId, out var party);
                    int creditDays = party?.CreditDays > 0 ? party.CreditDays : 30;
                    dueDateMap.TryGetValue(pay.InvoiceId, out var dueDate);
                    DateTime baseDue = (dueDate ?? pay.InvoiceDate.AddDays(creditDays)).Date;

                    if (baseDue <= cutoffDate.Date)
                    {
                        projOutflow += pay.OutstandingAmount;
                    }
                }

                projOutflow += avgMonthlyOpex * (h / 30m);

                projInflow = Round2(projInflow);
                projOutflow = Round2(projOutflow);
                decimal net = Round2(projInflow - projOutflow);

                buckets.Add(new CashFlowBucketDto
                {
                    BucketLabel = $"{h} Days",
                    HorizonDays = h,
                    ProjectedInflow = projInflow,
                    ProjectedOutflow = projOutflow,
                    NetCashFlow = net,
                    ProjectedClosingBalance = Round2(liquidBalance + net)
                });
            }

            // 5. Top Late Payment Risk Customers
            var risks = new List<LatePaymentRiskCustomerDto>();
            foreach (var grp in openReceivables.Where(r => r.OutstandingAmount > 0m).GroupBy(r => r.PartyId))
            {
                parties.TryGetValue(grp.Key, out var party);
                int creditDays = party?.CreditDays > 0 ? party.CreditDays : 15;
                int avgDelay = customerAvgDelayMap.GetValueOrDefault(grp.Key, 0);

                decimal openBal = Round2(grp.Sum(x => x.OutstandingAmount));
                decimal overdueAmt = 0m;
                int oldestOverdue = 0;

                foreach (var bill in grp)
                {
                    dueDateMap.TryGetValue(bill.InvoiceId, out var dueDate);
                    DateTime due = (dueDate ?? bill.InvoiceDate.AddDays(creditDays)).Date;
                    int over = (todayUtc.Date - due).Days;
                    if (over > 0)
                    {
                        overdueAmt += bill.OutstandingAmount;
                        if (over > oldestOverdue) oldestOverdue = over;
                    }
                }

                overdueAmt = Round2(overdueAmt);
                int effectiveDelay = Math.Max(avgDelay, oldestOverdue);
                if (overdueAmt > 0m || effectiveDelay >= 15)
                {
                    risks.Add(new LatePaymentRiskCustomerDto
                    {
                        PartyId = grp.Key,
                        PartyName = party?.PartyName ?? $"Customer #{grp.Key}",
                        MobileNo = party?.MobileNo ?? string.Empty,
                        OpenBalance = openBal,
                        OverdueAmount = overdueAmt,
                        AverageDelayDays = effectiveDelay,
                        OldestOverdueDays = oldestOverdue,
                        RiskLevel = (oldestOverdue >= 30 || effectiveDelay >= 30) ? "High" : "Medium"
                    });
                }
            }

            var topRisks = risks
                .OrderByDescending(r => r.RiskLevel == "High")
                .ThenByDescending(r => r.OverdueAmount)
                .ThenByDescending(r => r.AverageDelayDays)
                .Take(10)
                .ToList();

            return new CashFlowForecastDto
            {
                CompanyId = companyId,
                HorizonDays = effectiveHorizon,
                CurrentCashBalance = Round2(cashBalance),
                CurrentBankBalance = Round2(bankBalance),
                CurrentLiquidBalance = liquidBalance,
                AvgMonthlyOperatingExpense = avgMonthlyOpex,
                TotalOpenReceivable = Round2(openReceivables.Sum(o => Math.Max(0m, o.OutstandingAmount))),
                TotalOpenPayable = Round2(openPayables.Sum(o => Math.Max(0m, o.OutstandingAmount))),
                Buckets = buckets,
                LatePaymentRisks = topRisks
            };
        }

        private static int StatusRank(string status) => status switch
        {
            "ReorderNow" => 0,
            "LowCover" => 1,
            "ExpiringSoon" => 2,
            "DeadStock" => 3,
            _ => 4
        };

        private static decimal Round2(decimal value)
            => Math.Round(value, 2, MidpointRounding.AwayFromZero);
    }
}
