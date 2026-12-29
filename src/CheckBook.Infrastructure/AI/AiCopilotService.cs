using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using CheckBook.Application.AI;
using CheckBook.Application.AI.DTOs;
using CheckBook.Application.Accounting.Interfaces;
using CheckBook.Application.Dashboard.Interfaces;
using CheckBook.Application.Masters.Interfaces;
using CheckBook.Application.Reports.Accounting.Interfaces;
using CheckBook.Application.Reports.Inventory.Interfaces;
using CheckBook.Application.Reports.Purchase.Interfaces;
using CheckBook.Application.Reports.Sales.Interfaces;
using CheckBook.Application.Reports.Taxation.Interfaces;
using CheckBook.Domain.AI;
using CheckBook.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace CheckBook.Infrastructure.AI
{
    public class AiCopilotService : IAiCopilotService
    {
        private readonly IDashboardService _dashboardService;
        private readonly IOutstandingService _outstandingService;
        private readonly IExpiringStockService _expiringStockService;
        private readonly ITrialBalanceService _trialBalanceService;
        private readonly ISalesReportService _salesReportService;
        private readonly IPurchaseReportService _purchaseReportService;
        private readonly IGstReportService _gstReportService;
        private readonly IBankReconciliationService _bankReconService;
        private readonly IAiDraftService _aiDraftService;
        private readonly IFinancialYearAdminService _fyAdminService;
        private readonly IAiModelProvider _aiProvider;
        private readonly ApplicationDbContext? _context;

        public AiCopilotService(
            IDashboardService dashboardService,
            IOutstandingService outstandingService,
            IExpiringStockService expiringStockService,
            ITrialBalanceService trialBalanceService,
            ISalesReportService salesReportService,
            IPurchaseReportService purchaseReportService,
            IGstReportService gstReportService,
            IBankReconciliationService bankReconService,
            IAiDraftService aiDraftService,
            IFinancialYearAdminService fyAdminService,
            IAiModelProvider aiProvider,
            ApplicationDbContext? context = null)
        {
            _dashboardService = dashboardService;
            _outstandingService = outstandingService;
            _expiringStockService = expiringStockService;
            _trialBalanceService = trialBalanceService;
            _salesReportService = salesReportService;
            _purchaseReportService = purchaseReportService;
            _gstReportService = gstReportService;
            _bankReconService = bankReconService;
            _aiDraftService = aiDraftService;
            _fyAdminService = fyAdminService;
            _aiProvider = aiProvider;
            _context = context;
        }

        public async Task<AiInsightsResponseDto> GetInsightsAsync(
            int companyId,
            DateTime businessDate,
            CancellationToken ct = default)
        {
            var dateUtc = DateTime.SpecifyKind(businessDate.Date, DateTimeKind.Utc);
            var init = await _dashboardService.GetDashboardInitAsync(companyId, dateUtc);
            var expiring = (await _expiringStockService.GetExpiringStockAsync(companyId, 30)).ToList();
            var customerOutstanding = await _outstandingService.GetCustomerOutstandingAsync(companyId, asOfDate: dateUtc, outstandingOnly: true);
            var pendingDrafts = await _aiDraftService.GetDraftsAsync(companyId, AiDraftStatus.PendingReview, null, ct);

            var overdue30 = customerOutstanding
                .Where(o => (dateUtc - o.InvoiceDate.Date).TotalDays > 30 && o.OutstandingAmount > 0)
                .ToList();

            var insights = new List<AiInsightItemDto>();

            if (overdue30.Count > 0)
            {
                var overdueTotal = overdue30.Sum(o => o.OutstandingAmount);
                insights.Add(new AiInsightItemDto
                {
                    Category = "Receivables",
                    Severity = "High",
                    Title = $"{overdue30.Count} overdue customer invoice(s) (>30 days)",
                    Detail = $"Total overdue receivable is {overdueTotal:N2} across {overdue30.Count} invoice(s).",
                    ActionRoute = "/reports/outstanding"
                });
            }

            if (expiring.Count > 0)
            {
                var expiredOrUrgent = expiring.Count(e => e.DaysLeft <= 7);
                insights.Add(new AiInsightItemDto
                {
                    Category = "InventoryExpiry",
                    Severity = expiredOrUrgent > 0 ? "High" : "Medium",
                    Title = $"{expiring.Count} batch(es) expiring within 30 days",
                    Detail = $"{expiredOrUrgent} batch(es) expire within 7 days. Nearest: {expiring.OrderBy(e => e.DaysLeft).First().ProductName}.",
                    ActionRoute = "/reports/expiring-stock"
                });
            }

            if (init.InventoryAlerts.Count > 0)
            {
                insights.Add(new AiInsightItemDto
                {
                    Category = "LowStock",
                    Severity = "Medium",
                    Title = $"{init.InventoryAlerts.Count} product(s) below reorder level",
                    Detail = $"Top alert: {init.InventoryAlerts[0].ProductName} (Stock: {init.InventoryAlerts[0].CurrentStock:N2}, Reorder: {init.InventoryAlerts[0].ReorderLevel:N2}).",
                    ActionRoute = "/reports/reorder-level"
                });
            }

            if (init.PendingActions.PendingChequesCount > 0)
            {
                insights.Add(new AiInsightItemDto
                {
                    Category = "BankReconciliation",
                    Severity = "Medium",
                    Title = $"{init.PendingActions.PendingChequesCount} pending cheque(s) to reconcile",
                    Detail = $"Bank balance is {init.Kpis.BankBalance:N2}; {init.PendingActions.PendingChequesCount} instrument(s) await clearing.",
                    ActionRoute = "/accounting/bank-reconciliation"
                });
            }

            if (pendingDrafts.Count > 0)
            {
                insights.Add(new AiInsightItemDto
                {
                    Category = "AiDraftInbox",
                    Severity = "Info",
                    Title = $"{pendingDrafts.Count} AI draft(s) awaiting review",
                    Detail = $"Review and approve or reject {pendingDrafts.Count} pending AI suggestion(s) in the inbox.",
                    ActionRoute = "/ai/drafts"
                });
            }

            if (init.PendingActions.UnpostedVouchers > 0)
            {
                insights.Add(new AiInsightItemDto
                {
                    Category = "Accounting",
                    Severity = "Info",
                    Title = $"{init.PendingActions.UnpostedVouchers} unposted draft voucher(s)",
                    Detail = "Draft vouchers exist that have not yet been posted to the general ledger.",
                    ActionRoute = "/accounting/vouchers"
                });
            }

            return new AiInsightsResponseDto
            {
                Insights = insights,
                PendingDraftsCount = pendingDrafts.Count,
                GeneratedAtUtc = DateTime.UtcNow
            };
        }

        public async Task<AiAskResponseDto> AskAsync(
            AiAskRequestDto dto,
            int companyId,
            DateTime businessDate,
            CancellationToken ct = default)
        {
            var q = (dto.Question ?? string.Empty).Trim();
            var qLower = q.ToLowerInvariant();
            var dateUtc = DateTime.SpecifyKind((dto.BusinessDate ?? businessDate).Date, DateTimeKind.Utc);
            var monthStart = new DateTime(dateUtc.Year, dateUtc.Month, 1, 0, 0, 0, DateTimeKind.Utc);

            var facts = new Dictionary<string, object?>();
            var citations = new List<string>();
            var verifiedLinks = new List<AiVerificationLinkDto>();
            var summaryLines = new List<string>();

            bool askSales = ContainsAny(qLower, "sale", "sales", "revenue", "becho", "turnover");
            bool askPurchase = ContainsAny(qLower, "purchase", "buy", "kharidi", "supplier bill");
            bool askOutstanding = ContainsAny(qLower, "receivable", "payable", "outstanding", "due", "overdue", "lena", "dena", "udhari");
            bool askCashBank = ContainsAny(qLower, "cash", "bank", "cheque", "check", "rokad", "reconcil");
            bool askStock = ContainsAny(qLower, "stock", "stoke", "stok", "qty", "quantity", "inventory", "expir", "batch", "reorder", "maal", "item", "product", "ketlo", "ketlu");
            bool askProfit = ContainsAny(qLower, "profit", "loss", "trial", "p&l", "nafo", "khot");
            bool askGst = ContainsAny(qLower, "gst", "tax", "gstr", "itc");
            bool askDrafts = ContainsAny(qLower, "draft", "inbox", "pending review", "ai ", "sms", "audio");

            var matchedProducts = new List<MatchedProductFact>();
            if (_context != null && !string.IsNullOrWhiteSpace(q))
            {
                var activeProducts = await _context.Products
                    .AsNoTracking()
                    .Where(p => p.CompanyId == companyId && p.IsActive)
                    .Select(p => new
                    {
                        p.ProductCode,
                        p.ProductName,
                        p.CurrentStock,
                        p.Unit,
                        p.SalePrice,
                        p.PurchasePrice
                    })
                    .ToListAsync(ct);

                matchedProducts = activeProducts
                    .Select(p =>
                    {
                        var name = p.ProductName?.Trim() ?? string.Empty;
                        var code = p.ProductCode?.Trim() ?? string.Empty;
                        bool nameMatch = name.Length > 0 && q.Contains(name, StringComparison.OrdinalIgnoreCase);
                        bool codeMatch = code.Length > 0 && q.Contains(code, StringComparison.OrdinalIgnoreCase);
                        int matchScore = Math.Max(nameMatch ? name.Length : 0, codeMatch ? code.Length : 0);
                        return new { Product = p, Name = name, Code = code, MatchScore = matchScore };
                    })
                    .Where(x => x.MatchScore > 0)
                    .OrderByDescending(x => x.MatchScore)
                    .ThenBy(x => x.Name, StringComparer.OrdinalIgnoreCase)
                    .Take(5)
                    .Select(x => new MatchedProductFact(
                        x.Code,
                        x.Name,
                        x.Product.CurrentStock,
                        string.IsNullOrWhiteSpace(x.Product.Unit) ? "PCS" : x.Product.Unit.Trim(),
                        x.Product.SalePrice,
                        x.Product.PurchasePrice))
                    .ToList();

                if (matchedProducts.Count > 0)
                {
                    askStock = true;
                }
            }

            bool anySpecific = askSales || askPurchase || askOutstanding || askCashBank || askStock || askProfit || askGst || askDrafts;
            if (!anySpecific)
            {
                askSales = true;
                askOutstanding = true;
                askCashBank = true;
                askDrafts = true;
            }

            if (askSales || askPurchase || askOutstanding || askCashBank || askStock || askProfit)
            {
                var init = await _dashboardService.GetDashboardInitAsync(companyId, dateUtc);
                citations.Add("IDashboardService.GetDashboardInitAsync");

                if (askSales)
                {
                    var salesSummary = (await _salesReportService.GetSalesSummaryAsync(companyId, monthStart, dateUtc)).ToList();
                    citations.Add("ISalesReportService.GetSalesSummaryAsync");
                    var monthNetSales = salesSummary.Sum(s => s.TotalNetAmount);
                    facts["todaysSales"] = init.Kpis.TodaysSales;
                    facts["monthlySales"] = init.Kpis.MonthlySales;
                    facts["mtdNetSales"] = monthNetSales;
                    summaryLines.Add(FormattableString.Invariant($"Today's sales: {init.Kpis.TodaysSales:N2}; Monthly sales: {init.Kpis.MonthlySales:N2} (MTD report net: {monthNetSales:N2})."));
                    verifiedLinks.Add(new AiVerificationLinkDto { Label = "Verify Sales Summary", RouteKey = "reports:sales" });
                }

                if (askPurchase)
                {
                    var purchSummary = (await _purchaseReportService.GetPurchaseSummaryAsync(companyId, monthStart, dateUtc)).ToList();
                    citations.Add("IPurchaseReportService.GetPurchaseSummaryAsync");
                    var monthNetPurch = purchSummary.Sum(p => p.TotalNetAmount);
                    facts["mtdNetPurchase"] = monthNetPurch;
                    facts["mtdPurchaseInvoices"] = purchSummary.Sum(p => p.InvoiceCount);
                    summaryLines.Add(FormattableString.Invariant($"MTD net purchases: {monthNetPurch:N2} across {purchSummary.Sum(p => p.InvoiceCount)} invoice(s)."));
                    verifiedLinks.Add(new AiVerificationLinkDto { Label = "Verify Purchases", RouteKey = "purchases" });
                }

                if (askOutstanding)
                {
                    var custOut = await _outstandingService.GetCustomerOutstandingAsync(companyId, asOfDate: dateUtc, outstandingOnly: true);
                    var suppOut = await _outstandingService.GetSupplierOutstandingAsync(companyId, asOfDate: dateUtc, outstandingOnly: true);
                    citations.Add("IOutstandingService.GetCustomerOutstandingAsync");
                    citations.Add("IOutstandingService.GetSupplierOutstandingAsync");

                    var totalCust = custOut.Sum(x => x.OutstandingAmount);
                    var totalSupp = suppOut.Sum(x => x.OutstandingAmount);
                    var overdue30 = custOut.Where(x => (dateUtc - x.InvoiceDate.Date).TotalDays > 30).Sum(x => x.OutstandingAmount);
                    facts["receivableTotal"] = totalCust;
                    facts["receivableOverdue30Days"] = overdue30;
                    facts["payableTotal"] = totalSupp;
                    summaryLines.Add(FormattableString.Invariant($"Receivables: {totalCust:N2} (Overdue >30d: {overdue30:N2}); Payables: {totalSupp:N2}."));
                    verifiedLinks.Add(new AiVerificationLinkDto { Label = "Verify Outstanding", RouteKey = "reports:outstanding" });
                }

                if (askCashBank)
                {
                    var pendingCheques = (await _bankReconService.GetPendingChequesAsync(companyId)).ToList();
                    citations.Add("IBankReconciliationService.GetPendingChequesAsync");
                    facts["cashBalance"] = init.Kpis.CashBalance;
                    facts["bankBalance"] = init.Kpis.BankBalance;
                    facts["pendingChequesCount"] = pendingCheques.Count;
                    summaryLines.Add(FormattableString.Invariant($"Cash balance: {init.Kpis.CashBalance:N2}; Bank balance: {init.Kpis.BankBalance:N2}; Pending cheques: {pendingCheques.Count}."));
                    verifiedLinks.Add(new AiVerificationLinkDto { Label = "Verify Cheques & Bank", RouteKey = "vouchers:cheques" });
                }

                if (askStock)
                {
                    var expiring = (await _expiringStockService.GetExpiringStockAsync(companyId, 30)).ToList();
                    citations.Add("IExpiringStockService.GetExpiringStockAsync");
                    facts["stockValue"] = init.Kpis.StockValue;
                    facts["lowStockCount"] = init.InventoryAlerts.Count;
                    facts["expiringWithin30DaysCount"] = expiring.Count;

                    if (matchedProducts.Count > 0)
                    {
                        citations.Add("ApplicationDbContext.Products");
                        facts["matchedProducts"] = matchedProducts;
                        var productLines = matchedProducts.Select(p =>
                        {
                            var codePart = string.IsNullOrWhiteSpace(p.ProductCode) ? string.Empty : $" ({p.ProductCode})";
                            return FormattableString.Invariant(
                                $"{p.ProductName}{codePart}: Current Stock {p.CurrentStock:N2} {p.Unit} (Sale {p.SalePrice:N2}, Purchase {p.PurchasePrice:N2}).");
                        }).ToList();
                        summaryLines.InsertRange(0, productLines);
                    }

                    summaryLines.Add(FormattableString.Invariant($"Stock value: {init.Kpis.StockValue:N2}; Low stock alerts: {init.InventoryAlerts.Count}; Expiring within 30 days: {expiring.Count}."));
                    verifiedLinks.Add(new AiVerificationLinkDto { Label = "Verify Inventory", RouteKey = "inventory" });
                }

                if (askProfit)
                {
                    facts["netProfit"] = init.Kpis.NetProfit;
                    var fys = (await _fyAdminService.GetFinancialYearsAsync(companyId)).ToList();
                    var activeFy = fys.FirstOrDefault(f => f.IsCurrent) ?? fys.FirstOrDefault();
                    if (activeFy != null)
                    {
                        var tb = await _trialBalanceService.GetTrialBalanceAsync(companyId, activeFy.Id, dateUtc);
                        citations.Add("ITrialBalanceService.GetTrialBalanceAsync");
                        facts["trialBalanceAccountsCount"] = tb.Count;
                        facts["trialBalanceTotalDebit"] = tb.Sum(r => r.ClosingDebit ?? 0m);
                        facts["trialBalanceTotalCredit"] = tb.Sum(r => r.ClosingCredit ?? 0m);
                    }
                    summaryLines.Add(FormattableString.Invariant($"Net profit: {init.Kpis.NetProfit:N2}."));
                    verifiedLinks.Add(new AiVerificationLinkDto { Label = "Verify Ledger / P&L", RouteKey = "reports:ledger" });
                }
            }

            if (askGst)
            {
                var gstr1 = await _gstReportService.GetGstr1SummaryAsync(companyId, dateUtc.Year, dateUtc.Month);
                var gstr3b = await _gstReportService.GetGstr3bSummaryAsync(companyId, dateUtc.Year, dateUtc.Month);
                citations.Add("IGstReportService.GetGstr1SummaryAsync");
                citations.Add("IGstReportService.GetGstr3bSummaryAsync");
                var gstr1TotalTax = gstr1.TotalCGST + gstr1.TotalSGST + gstr1.TotalIGST;
                var outwardTax = gstr3b.OutwardCGST + gstr3b.OutwardSGST + gstr3b.OutwardIGST;
                var eligibleItc = gstr3b.EligibleItcCGST + gstr3b.EligibleItcSGST + gstr3b.EligibleItcIGST;
                var netPayable = Math.Max(0, outwardTax - eligibleItc);
                facts["gstr1TotalTaxable"] = gstr1.TotalTaxableValue;
                facts["gstr1TotalTax"] = gstr1TotalTax;
                facts["gstr3bNetPayable"] = netPayable;
                summaryLines.Add($"GST ({dateUtc:yyyy-MM}): GSTR-1 taxable {gstr1.TotalTaxableValue:N2}, tax {gstr1TotalTax:N2}; GSTR-3B net payable {netPayable:N2}.");
                verifiedLinks.Add(new AiVerificationLinkDto { Label = "Verify GST Summary", RouteKey = "reports:gst" });
            }

            if (askDrafts)
            {
                var pendingDrafts = await _aiDraftService.GetDraftsAsync(companyId, AiDraftStatus.PendingReview, null, ct);
                citations.Add("IAiDraftService.GetDraftsAsync");
                facts["pendingAiDraftsCount"] = pendingDrafts.Count;
                summaryLines.Add($"Pending AI drafts awaiting review: {pendingDrafts.Count}.");
                verifiedLinks.Add(new AiVerificationLinkDto { Label = "Open AI Draft Inbox", RouteKey = "ai_inbox" });
            }

            var groundedJson = JsonSerializer.Serialize(facts);
            var deterministicAnswer = string.Join(" ", summaryLines);
            var providerUsed = "Deterministic";
            var finalAnswer = deterministicAnswer;

            try
            {
                var lang = ResolveAllowedLanguage(dto.Language);
                var systemPrompt = $"You are a strict ERP CFO Copilot. Summarize ONLY the provided JSON facts in {lang}. Never invent, estimate, or alter any number.";
                var userPrompt = $"Question: {q}\nVerified ERP Facts JSON: {groundedJson}";
                var aiText = await _aiProvider.GenerateTextAsync(systemPrompt, userPrompt, ct);
                if (!string.IsNullOrWhiteSpace(aiText))
                {
                    finalAnswer = aiText.Trim();
                    providerUsed = _aiProvider.ProviderName;
                }
            }
            catch
            {
                // Clean deterministic fallback when AI provider is offline or disabled
            }

            return new AiAskResponseDto
            {
                Answer = finalAnswer,
                GroundedFactsJson = groundedJson,
                ProviderUsed = providerUsed,
                Citations = citations.Distinct().ToList(),
                VerifiedLinks = verifiedLinks
                    .GroupBy(l => l.RouteKey)
                    .Select(g => g.First())
                    .ToList()
            };
        }

        public async Task<IReadOnlyList<AiAnomalyAlertDto>> GetAnomaliesAsync(
            int companyId,
            CancellationToken ct = default)
        {
            var alerts = new List<AiAnomalyAlertDto>();
            if (_context == null) return alerts;

            // 1. Potential duplicate supplier purchase bills (same Party + same NetAmount within 7 days)
            var recentPurchases = await _context.Invoices
                .AsNoTracking()
                .Include(i => i.Party)
                .Where(i => i.CompanyId == companyId && !i.IsCancelled && i.InvoiceType == "Purchase" && i.NetAmount > 0)
                .OrderByDescending(i => i.InvoiceDate)
                .Take(250)
                .ToListAsync(ct);

            foreach (var grp in recentPurchases.GroupBy(i => new { i.PartyId, i.NetAmount }))
            {
                var ordered = grp.OrderBy(i => i.InvoiceDate).ToList();
                for (int idx = 1; idx < ordered.Count; idx++)
                {
                    if ((ordered[idx].InvoiceDate.Date - ordered[idx - 1].InvoiceDate.Date).TotalDays <= 7)
                    {
                        var partyName = ordered[idx].Party?.PartyName ?? $"Party #{grp.Key.PartyId}";
                        alerts.Add(new AiAnomalyAlertDto
                        {
                            Severity = "High",
                            Category = "DuplicatePurchase",
                            Title = $"Potential duplicate purchase: {partyName}",
                            Description = $"Bills {ordered[idx - 1].InvoiceNo} and {ordered[idx].InvoiceNo} both total {grp.Key.NetAmount:N2} within 7 days.",
                            TargetRoute = "purchases"
                        });
                        break;
                    }
                }
            }

            // 2. Back-dated posted vouchers/invoices (CreatedAt.Date - VoucherDate/InvoiceDate > 7 days)
            var backdatedInvoices = await _context.Invoices
                .AsNoTracking()
                .Where(i => i.CompanyId == companyId && !i.IsCancelled)
                .OrderByDescending(i => i.CreatedAt)
                .Take(200)
                .ToListAsync(ct);

            var backdatedInvCount = backdatedInvoices.Count(i => (i.CreatedAt.Date - i.InvoiceDate.Date).TotalDays > 7);
            if (backdatedInvCount > 0)
            {
                alerts.Add(new AiAnomalyAlertDto
                {
                    Severity = "Medium",
                    Category = "BackdatedEntry",
                    Title = $"{backdatedInvCount} back-dated invoice(s) (>7 days)",
                    Description = "One or more invoices were entered more than 7 days after their invoice date.",
                    TargetRoute = "reports:daybook"
                });
            }

            var backdatedVouchers = await _context.Journals
                .AsNoTracking()
                .Where(j => j.CompanyId == companyId && j.Status == CheckBook.Domain.Accounting.JournalStatus.Posted)
                .OrderByDescending(j => j.CreatedAt)
                .Take(200)
                .ToListAsync(ct);

            var backdatedVoucherCount = backdatedVouchers.Count(j => (j.CreatedAt.Date - j.VoucherDate.Date).TotalDays > 7);
            if (backdatedVoucherCount > 0)
            {
                alerts.Add(new AiAnomalyAlertDto
                {
                    Severity = "Medium",
                    Category = "BackdatedVoucher",
                    Title = $"{backdatedVoucherCount} back-dated posted voucher(s) (>7 days)",
                    Description = "One or more posted vouchers were created more than 7 days after their voucher date.",
                    TargetRoute = "vouchers"
                });
            }

            // 3. Negative stock products
            var negStock = await _context.Products
                .AsNoTracking()
                .Where(p => p.CompanyId == companyId && p.IsActive && p.IsStockItem && p.CurrentStock < 0)
                .ToListAsync(ct);

            foreach (var p in negStock.Take(5))
            {
                alerts.Add(new AiAnomalyAlertDto
                {
                    Severity = "High",
                    Category = "NegativeStock",
                    Title = $"Negative stock: {p.ProductName}",
                    Description = $"Current stock is {p.CurrentStock:N2} {p.Unit}. Reconcile inward/outward entries.",
                    TargetRoute = "inventory"
                });
            }

            // 4. Unusual high-value expense/payment outliers (> 3x average of that account's recent posted entries when >= 3 entries exist)
            var recentExpenseLines = await _context.JournalLines
                .AsNoTracking()
                .Include(l => l.Journal)
                .Include(l => l.Account)
                .Where(l => l.CompanyId == companyId
                    && l.Journal != null
                    && l.Journal.Status == CheckBook.Domain.Accounting.JournalStatus.Posted
                    && l.Debit > 0
                    && l.Account != null
                    && l.Account.AccountGroup.Contains("Expense"))
                .OrderByDescending(l => l.Journal!.VoucherDate)
                .Take(300)
                .ToListAsync(ct);

            foreach (var grp in recentExpenseLines.GroupBy(l => new { l.AccountId, Name = l.Account!.AccountName }))
            {
                var entries = grp.ToList();
                if (entries.Count < 3) continue;
                var avg = entries.Average(x => x.Debit);
                if (avg <= 0) continue;
                var maxEntry = entries.OrderByDescending(x => x.Debit).First();
                if (maxEntry.Debit > avg * 3m)
                {
                    alerts.Add(new AiAnomalyAlertDto
                    {
                        Severity = "Medium",
                        Category = "ExpenseOutlier",
                        Title = $"High-value expense outlier: {grp.Key.Name}",
                        Description = $"Entry of {maxEntry.Debit:N2} is >3x the recent average ({avg:N2}) for this account.",
                        TargetRoute = "reports:ledger"
                    });
                }
            }

            return alerts;
        }

        internal static string ResolveAllowedLanguage(string? raw)
        {
            if (string.IsNullOrWhiteSpace(raw)) return "English";
            return raw.Trim().ToLowerInvariant() switch
            {
                "en" or "english" => "English",
                "gu" or "gujarati" => "Gujarati",
                "hi" or "hindi" => "Hindi",
                "hinglish" => "Hinglish",
                "gujlish" => "Gujlish",
                _ => "English"
            };
        }

        private static bool ContainsAny(string haystack, params string[] needles)
            => needles.Any(n => haystack.Contains(n, StringComparison.OrdinalIgnoreCase));

        private sealed record MatchedProductFact(
            string ProductCode,
            string ProductName,
            decimal CurrentStock,
            string Unit,
            decimal SalePrice,
            decimal PurchasePrice);
    }
}
