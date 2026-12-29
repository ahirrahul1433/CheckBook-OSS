using CheckBook.Application.Accounting.DTOs;
using CheckBook.Domain.Accounting;
using Microsoft.EntityFrameworkCore;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace CheckBook.Infrastructure.Accounting.Services
{
    public partial class ZeroCaComplianceService
    {
        public async Task<NoticeShieldResponseDto> GetNoticeShieldAsync(
            int companyId,
            DateTime? fromDate = null,
            DateTime? toDate = null,
            CancellationToken ct = default)
        {
            var effectiveTo = toDate.HasValue
                ? ToUtcDate(toDate.Value).AddDays(1).AddTicks(-1)
                : DateTime.SpecifyKind(DateTime.UtcNow.Date.AddDays(1).AddTicks(-1), DateTimeKind.Utc);
            var effectiveFrom = fromDate.HasValue
                ? ToUtcDate(fromDate.Value)
                : DateTime.SpecifyKind(effectiveTo.Date.AddMonths(-3), DateTimeKind.Utc);

            var alerts = new List<NoticeAlertItemDto>();

            var journals = await _context.Journals
                .AsNoTracking()
                .Include(j => j.Lines!).ThenInclude(l => l.Account)
                .Where(j => j.CompanyId == companyId
                    && j.Status == JournalStatus.Posted
                    && j.VoucherDate >= effectiveFrom
                    && j.VoucherDate <= effectiveTo)
                .OrderByDescending(j => j.VoucherDate)
                .ToListAsync(ct);

            // 1. Section 40A(3): Same-day aggregate cash Payment > Rs.10,000
            var cashPayGroups = new Dictionary<(DateTime Day, int AccountId, string AccountName), (decimal Total, List<string> VoucherNos)>();
            foreach (var j in journals.Where(v => string.Equals(v.VoucherType, "Payment", StringComparison.OrdinalIgnoreCase)))
            {
                var lines = j.Lines ?? [];
                var cashCredit = lines.Where(l => l.Credit > 0 && IsCashAccount(l.Account)).Sum(l => l.Credit);
                if (cashCredit <= 0) continue;

                var debitLines = lines.Where(l => l.Debit > 0).ToList();
                decimal remainingCash = cashCredit;
                foreach (var dl in debitLines)
                {
                    if (remainingCash <= 0) break;
                    decimal portion = Math.Min(dl.Debit, remainingCash);
                    remainingCash -= portion;
                    var key = (j.VoucherDate.Date, dl.AccountId, dl.Account?.AccountName ?? $"Account #{dl.AccountId}");
                    if (!cashPayGroups.TryGetValue(key, out var entry))
                        entry = (0m, []);
                    entry.Total += portion;
                    if (!entry.VoucherNos.Contains(j.VoucherNo)) entry.VoucherNos.Add(j.VoucherNo);
                    cashPayGroups[key] = entry;
                }
            }

            foreach (var kv in cashPayGroups.Where(x => x.Value.Total > 10000m))
            {
                alerts.Add(new NoticeAlertItemDto
                {
                    Section = "Sec 40A(3)",
                    Severity = "Critical",
                    Title = $"Cash Payment Exceeds ₹10,000 Limit ({kv.Key.AccountName})",
                    Date = DateTime.SpecifyKind(kv.Key.Day, DateTimeKind.Utc),
                    PartyOrAccountName = kv.Key.AccountName,
                    Amount = Math.Round(kv.Value.Total, 2),
                    Threshold = 10000m,
                    DocumentNo = string.Join(", ", kv.Value.VoucherNos),
                    Message = $"Aggregate same-day cash payment of ₹{kv.Value.Total:N2} risks 100% expense disallowance u/s 40A(3). Pay via Bank/UPI.",
                });
            }

            // 2. Section 269ST: Single-day or aggregate cash Receipt >= Rs.2,00,000
            var cashReceiptGroups = new Dictionary<(int AccountId, string AccountName), (decimal Total, DateTime LatestDate, List<string> Docs)>();
            foreach (var j in journals.Where(v => string.Equals(v.VoucherType, "Receipt", StringComparison.OrdinalIgnoreCase)))
            {
                var lines = j.Lines ?? [];
                var cashDebit = lines.Where(l => l.Debit > 0 && IsCashAccount(l.Account)).Sum(l => l.Debit);
                if (cashDebit <= 0) continue;

                var creditLines = lines.Where(l => l.Credit > 0).ToList();
                decimal remainingCash = cashDebit;
                foreach (var cl in creditLines)
                {
                    if (remainingCash <= 0) break;
                    decimal portion = Math.Min(cl.Credit, remainingCash);
                    remainingCash -= portion;
                    var key = (cl.AccountId, cl.Account?.AccountName ?? $"Account #{cl.AccountId}");
                    if (!cashReceiptGroups.TryGetValue(key, out var entry))
                        entry = (0m, j.VoucherDate.Date, []);
                    entry.Total += portion;
                    if (j.VoucherDate.Date > entry.LatestDate) entry.LatestDate = j.VoucherDate.Date;
                    if (!entry.Docs.Contains(j.VoucherNo)) entry.Docs.Add(j.VoucherNo);
                    cashReceiptGroups[key] = entry;
                }
            }

            // Also include direct Cash Sales invoices where cash was collected on invoice
            var cashSales = await _context.Invoices
                .AsNoTracking()
                .Include(i => i.Party)
                .Where(i => i.CompanyId == companyId
                    && !i.IsCancelled
                    && i.InvoiceType == "Sales"
                    && i.InvoiceDate >= effectiveFrom
                    && i.InvoiceDate <= effectiveTo
                    && i.Remarks.ToLower().Contains("cash"))
                .ToListAsync(ct);

            foreach (var inv in cashSales)
            {
                int acctKey = inv.Party?.AccountId ?? inv.PartyId;
                string partyName = inv.Party?.PartyName ?? $"Party #{inv.PartyId}";
                var key = (acctKey, partyName);
                if (!cashReceiptGroups.TryGetValue(key, out var entry))
                    entry = (0m, inv.InvoiceDate.Date, []);
                entry.Total += inv.NetAmount;
                if (inv.InvoiceDate.Date > entry.LatestDate) entry.LatestDate = inv.InvoiceDate.Date;
                if (!entry.Docs.Contains(inv.InvoiceNo)) entry.Docs.Add(inv.InvoiceNo);
                cashReceiptGroups[key] = entry;
            }

            foreach (var kv in cashReceiptGroups.Where(x => x.Value.Total >= 200000m))
            {
                alerts.Add(new NoticeAlertItemDto
                {
                    Section = "Sec 269ST",
                    Severity = "Critical",
                    Title = $"Cash Receipt >= ₹2,00,000 ({kv.Key.AccountName})",
                    Date = DateTime.SpecifyKind(kv.Value.LatestDate, DateTimeKind.Utc),
                    PartyOrAccountName = kv.Key.AccountName,
                    Amount = Math.Round(kv.Value.Total, 2),
                    Threshold = 200000m,
                    DocumentNo = string.Join(", ", kv.Value.Docs),
                    Message = $"Aggregate cash receipt of ₹{kv.Value.Total:N2} risks 100% penalty u/s 269ST. Collect via NEFT/RTGS/UPI.",
                });
            }

            // 3. 3-Way GST Check (Sales Books vs GSTR-1 vs GSTR-3B) for target month
            int gstYear = effectiveTo.Year;
            int gstMonth = effectiveTo.Month;
            var monthStart = new DateTime(gstYear, gstMonth, 1, 0, 0, 0, DateTimeKind.Utc);
            var monthEnd = monthStart.AddMonths(1);

            var monthSalesInvoices = await _context.Invoices
                .AsNoTracking()
                .Where(i => i.CompanyId == companyId
                    && !i.IsCancelled
                    && (i.InvoiceType == "Sales" || i.InvoiceType == "SalesReturn")
                    && i.InvoiceDate >= monthStart
                    && i.InvoiceDate < monthEnd)
                .ToListAsync(ct);

            decimal salesBooksGst = Math.Round(
                monthSalesInvoices.Where(i => i.InvoiceType == "Sales").Sum(i => i.TaxAmount)
                - monthSalesInvoices.Where(i => i.InvoiceType == "SalesReturn").Sum(i => i.TaxAmount),
                2, MidpointRounding.AwayFromZero);

            var gstr1 = await _gstReportService.GetGstr1SummaryAsync(companyId, gstYear, gstMonth);
            var cdnr = await _gstReportService.GetCdnrReportAsync(companyId, gstYear, gstMonth);
            var srCdnrTax = cdnr.Where(c => c.NoteType == "Credit Note").Sum(c => c.CGSTAmount + c.SGSTAmount + c.IGSTAmount);
            decimal gstr1NetTax = Math.Round((gstr1.TotalCGST + gstr1.TotalSGST + gstr1.TotalIGST) - srCdnrTax, 2, MidpointRounding.AwayFromZero);

            var gstr3b = await _gstReportService.GetGstr3bSummaryAsync(companyId, gstYear, gstMonth);
            decimal gstr3bTax = Math.Round(gstr3b.OutwardCGST + gstr3b.OutwardSGST + gstr3b.OutwardIGST, 2, MidpointRounding.AwayFromZero);

            decimal maxTax = Math.Max(salesBooksGst, Math.Max(gstr1NetTax, gstr3bTax));
            decimal minTax = Math.Min(salesBooksGst, Math.Min(gstr1NetTax, gstr3bTax));
            decimal variance = Math.Round(maxTax - minTax, 2, MidpointRounding.AwayFromZero);

            var threeWay = new ThreeWayGstCheckDto
            {
                Year = gstYear,
                Month = gstMonth,
                SalesBooksGst = salesBooksGst,
                Gstr1OutwardTax = gstr1NetTax,
                Gstr3bOutwardTax = gstr3bTax,
                Variance = variance,
                Status = variance <= 0.01m ? "Safe" : "Mismatch",
                Message = variance <= 0.01m
                    ? "All 3 outward GST records match to ₹0.00 variance."
                    : $"Outward GST mismatch of ₹{variance:N2} detected between Sales Books, GSTR-1, and GSTR-3B."
            };

            if (variance > 0.01m)
            {
                alerts.Add(new NoticeAlertItemDto
                {
                    Section = "3-Way GST",
                    Severity = "Warning",
                    Title = "3-Way Outward GST Mismatch",
                    Date = DateTime.SpecifyKind(monthStart, DateTimeKind.Utc),
                    PartyOrAccountName = $"Period {gstMonth:00}/{gstYear}",
                    Amount = variance,
                    Threshold = 0m,
                    DocumentNo = "GSTR-1 vs GSTR-3B",
                    Message = threeWay.Message,
                });
            }

            return new NoticeShieldResponseDto
            {
                CompanyId = companyId,
                FromDate = effectiveFrom,
                ToDate = effectiveTo,
                CriticalCount = alerts.Count(a => a.Severity == "Critical"),
                WarningCount = alerts.Count(a => a.Severity == "Warning"),
                Alerts = alerts.OrderByDescending(a => a.Severity == "Critical").ThenByDescending(a => a.Date).ToList(),
                ThreeWayGstCheck = threeWay,
            };
        }

        public async Task<IncomeTaxOptimizerResponseDto> GetIncomeTaxOptimizerAsync(
            int companyId,
            int? financialYearId = null,
            decimal deductions80C = 0m,
            decimal deductions80D = 0m,
            CancellationToken ct = default)
        {
            var fy = await ResolveFinancialYearAsync(companyId, financialYearId, null, ct);

            var invoices = await _context.Invoices
                .AsNoTracking()
                .Include(i => i.Items)
                .Where(i => i.CompanyId == companyId
                    && !i.IsCancelled
                    && i.FinancialYearId == fy.Id
                    && (i.InvoiceType == "Sales" || i.InvoiceType == "SalesReturn"))
                .ToListAsync(ct);

            decimal salesTaxable = invoices
                .Where(i => i.InvoiceType == "Sales")
                .Sum(i => (i.Items != null && i.Items.Count > 0)
                    ? i.Items.Sum(it => it.TaxableAmount > 0 ? it.TaxableAmount : (it.Quantity * it.Rate) - it.Discount)
                    : (i.GrossAmount - i.DiscountAmount));
            decimal returnsTaxable = invoices
                .Where(i => i.InvoiceType == "SalesReturn")
                .Sum(i => (i.Items != null && i.Items.Count > 0)
                    ? i.Items.Sum(it => it.TaxableAmount > 0 ? it.TaxableAmount : (it.Quantity * it.Rate) - it.Discount)
                    : (i.GrossAmount - i.DiscountAmount));

            decimal totalTurnover = Math.Max(0m, Math.Round(salesTaxable - returnsTaxable, 2, MidpointRounding.AwayFromZero));

            // Determine Cash vs Digital/Bank turnover in the FY
            decimal cashInvoiceSales = invoices
                .Where(i => i.InvoiceType == "Sales" && i.Remarks.ToLower().Contains("cash"))
                .Sum(i => (i.Items != null && i.Items.Count > 0)
                    ? i.Items.Sum(it => it.TaxableAmount > 0 ? it.TaxableAmount : (it.Quantity * it.Rate) - it.Discount)
                    : (i.GrossAmount - i.DiscountAmount));

            var cashReceipts = await _context.JournalLines
                .AsNoTracking()
                .Include(l => l.Journal)
                .Include(l => l.Account)
                .Where(l => l.CompanyId == companyId
                    && l.Journal != null
                    && l.Journal.FinancialYearId == fy.Id
                    && l.Journal.Status == JournalStatus.Posted
                    && !l.Journal.IsReversal
                    && l.Journal.VoucherType == "Receipt"
                    && l.Debit > 0)
                .ToListAsync(ct);

            decimal cashReceiptVolume = cashReceipts.Where(l => IsCashAccount(l.Account)).Sum(l => l.Debit);
            decimal cashTurnover = Math.Min(totalTurnover, Math.Round(cashInvoiceSales + cashReceiptVolume, 2, MidpointRounding.AwayFromZero));
            decimal digitalTurnover = Math.Max(0m, Math.Round(totalTurnover - cashTurnover, 2, MidpointRounding.AwayFromZero));
            decimal cashSharePct = totalTurnover > 0
                ? Math.Round(cashTurnover * 100m / totalTurnover, 2, MidpointRounding.AwayFromZero)
                : 0m;

            var pnl = await _profitAndLossService.GetProfitAndLossAsync(companyId, fy.Id);
            decimal bookNetProfit = pnl.NetProfit > 0 ? pnl.NetProfit : -pnl.NetLoss;

            // Also include generic Income/Expenses group accounts if P&L returned 0 (e.g., AccountSeedService root groups)
            if (bookNetProfit == 0m)
            {
                var fyLines = await _context.JournalLines
                    .AsNoTracking()
                    .Include(l => l.Journal)
                    .Include(l => l.Account)
                    .Where(l => l.CompanyId == companyId
                        && l.Journal != null
                        && l.Journal.FinancialYearId == fy.Id
                        && (l.Journal.Status == JournalStatus.Posted || l.Journal.Status == JournalStatus.Reversed))
                    .ToListAsync(ct);

                decimal inc = fyLines
                    .Where(l => string.Equals(l.Account?.AccountGroup, "Income", StringComparison.OrdinalIgnoreCase))
                    .Sum(l => l.Credit - l.Debit);
                decimal exp = fyLines
                    .Where(l => string.Equals(l.Account?.AccountGroup, "Expenses", StringComparison.OrdinalIgnoreCase))
                    .Sum(l => l.Debit - l.Credit);
                if (inc != 0m || exp != 0m)
                    bookNetProfit = Math.Round(inc - exp, 2, MidpointRounding.AwayFromZero);
            }

            bool eligible44Ad = totalTurnover <= 20000000m || (totalTurnover <= 30000000m && cashSharePct <= 5m);
            string? ineligibilityReason = eligible44Ad
                ? null
                : $"Turnover ₹{totalTurnover:N0} exceeds ₹3 Cr (or ₹2 Cr when cash share {cashSharePct:0.##}% > 5%).";

            decimal presumptiveProfit = Math.Round((digitalTurnover * 0.06m) + (cashTurnover * 0.08m), 2, MidpointRounding.AwayFromZero);

            decimal capped80C = Math.Clamp(deductions80C, 0m, 150000m);
            decimal valid80D = Math.Max(0m, deductions80D);

            decimal regularProfitPositive = Math.Max(0m, bookNetProfit);
            decimal taxRegOld = ComputeOldRegimeTax(Math.Max(0m, regularProfitPositive - capped80C - valid80D));
            decimal taxRegNew = ComputeNewRegimeTax(regularProfitPositive);
            decimal tax44Old = eligible44Ad
                ? ComputeOldRegimeTax(Math.Max(0m, presumptiveProfit - capped80C - valid80D))
                : decimal.MaxValue;
            decimal tax44New = eligible44Ad
                ? ComputeNewRegimeTax(presumptiveProfit)
                : decimal.MaxValue;

            var candidates = new List<(string Label, decimal Tax)>
            {
                ("Regular Books + New Regime", taxRegNew),
                ("Regular Books + Old Regime", taxRegOld),
            };
            if (eligible44Ad)
            {
                candidates.Add(("Section 44AD + New Regime", tax44New));
                candidates.Add(("Section 44AD + Old Regime", tax44Old));
            }

            var best = candidates.OrderBy(c => c.Tax).First();
            decimal maxRegularTax = Math.Max(taxRegOld, taxRegNew);
            decimal taxSavings = Math.Round(Math.Max(0m, maxRegularTax - best.Tax), 2, MidpointRounding.AwayFromZero);

            var schedule = BuildAdvanceTaxSchedule(fy.StartDate.Year, best.Tax);

            return new IncomeTaxOptimizerResponseDto
            {
                CompanyId = companyId,
                FinancialYearId = fy.Id,
                FinancialYearName = fy.YearName,
                TotalTurnover = totalTurnover,
                DigitalBankTurnover = digitalTurnover,
                CashTurnover = cashTurnover,
                CashSharePercent = cashSharePct,
                BookNetProfit = bookNetProfit,
                Presumptive44AdProfit = presumptiveProfit,
                Is44AdEligible = eligible44Ad,
                IneligibilityReason = ineligibilityReason,
                Deductions80C = capped80C,
                Deductions80D = valid80D,
                TaxRegularOldRegime = taxRegOld,
                TaxRegularNewRegime = taxRegNew,
                Tax44AdOldRegime = eligible44Ad ? tax44Old : taxRegOld,
                Tax44AdNewRegime = eligible44Ad ? tax44New : taxRegNew,
                RecommendedStrategy = best.Label,
                LowestTaxPayable = best.Tax,
                TaxSavings = taxSavings,
                AdvanceTaxSchedule = schedule,
            };
        }

        private static decimal ComputeNewRegimeTax(decimal taxableIncome)
        {
            if (taxableIncome <= 1200000m) return 0m;

            decimal tax = 0m;
            decimal[] upper = [400000m, 800000m, 1200000m, 1600000m, 2000000m, 2400000m];
            decimal[] rates = [0.00m, 0.05m, 0.10m, 0.15m, 0.20m, 0.25m, 0.30m];

            decimal prev = 0m;
            for (int i = 0; i < upper.Length; i++)
            {
                if (taxableIncome > prev)
                {
                    var slice = Math.Min(taxableIncome, upper[i]) - prev;
                    tax += slice * rates[i];
                }
                prev = upper[i];
            }
            if (taxableIncome > prev)
            {
                tax += (taxableIncome - prev) * rates[^1];
            }

            // Marginal relief just above Rs. 12,00,000
            decimal excessAbove12L = taxableIncome - 1200000m;
            if (tax > excessAbove12L) tax = excessAbove12L;

            return Math.Round(tax * 1.04m, 2, MidpointRounding.AwayFromZero);
        }

        private static decimal ComputeOldRegimeTax(decimal taxableIncome)
        {
            if (taxableIncome <= 500000m) return 0m;

            decimal tax = 0m;
            if (taxableIncome > 250000m)
                tax += (Math.Min(taxableIncome, 500000m) - 250000m) * 0.05m;
            if (taxableIncome > 500000m)
                tax += (Math.Min(taxableIncome, 1000000m) - 500000m) * 0.20m;
            if (taxableIncome > 1000000m)
                tax += (taxableIncome - 1000000m) * 0.30m;

            return Math.Round(tax * 1.04m, 2, MidpointRounding.AwayFromZero);
        }

        private static List<AdvanceTaxInstallmentDto> BuildAdvanceTaxSchedule(int fyStartYear, decimal totalTax)
        {
            var specs = new (string Quarter, DateTime DueDate, decimal CumPct)[]
            {
                ("Q1", new DateTime(fyStartYear, 6, 15, 0, 0, 0, DateTimeKind.Utc), 15m),
                ("Q2", new DateTime(fyStartYear, 9, 15, 0, 0, 0, DateTimeKind.Utc), 45m),
                ("Q3", new DateTime(fyStartYear, 12, 15, 0, 0, 0, DateTimeKind.Utc), 75m),
                ("Q4", new DateTime(fyStartYear + 1, 3, 15, 0, 0, 0, DateTimeKind.Utc), 100m),
            };

            var list = new List<AdvanceTaxInstallmentDto>();
            decimal prevCum = 0m;
            foreach (var s in specs)
            {
                decimal cumTax = Math.Round(totalTax * s.CumPct / 100m, 2, MidpointRounding.AwayFromZero);
                decimal inst = Math.Round(cumTax - prevCum, 2, MidpointRounding.AwayFromZero);
                prevCum = cumTax;
                list.Add(new AdvanceTaxInstallmentDto
                {
                    Quarter = s.Quarter,
                    DueDate = s.DueDate,
                    CumulativePercent = s.CumPct,
                    CumulativeTaxDue = cumTax,
                    InstallmentAmount = inst,
                });
            }
            return list;
        }
    }
}
