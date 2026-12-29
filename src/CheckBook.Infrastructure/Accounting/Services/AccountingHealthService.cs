using CheckBook.Application.Accounting.DTOs;
using CheckBook.Application.Accounting.Interfaces;
using CheckBook.Domain.AI;
using CheckBook.Domain.Accounting;
using CheckBook.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace CheckBook.Infrastructure.Accounting.Services
{
    public class AccountingHealthService(ApplicationDbContext context) : IAccountingHealthService
    {
        private readonly ApplicationDbContext _context = context;

        public async Task<AccountingHealthReportDto> RunHealthCheckAsync(
            int companyId,
            DateTime? asOfDate = null,
            CancellationToken ct = default)
        {
            var effectiveAsOf = DateTime.SpecifyKind((asOfDate ?? DateTime.UtcNow).Date, DateTimeKind.Utc);
            var checks = new List<HealthCheckCardDto>
            {
                await CheckDuplicatePurchaseBillsAsync(companyId, effectiveAsOf, ct),
                await CheckNegativeStockAsync(companyId, ct),
                await CheckExpiringBatchesAsync(companyId, effectiveAsOf, ct),
                await CheckUnpostedAiDraftsAsync(companyId, ct),
                await CheckCreditLimitOverrunsAsync(companyId, effectiveAsOf, ct),
            };

            int totalIssues = checks.Sum(c => c.IssueCount);
            int score = ComputeHealthScore(checks);

            return new AccountingHealthReportDto
            {
                CompanyId = companyId,
                AsOfDate = effectiveAsOf,
                HealthScore = score,
                TotalIssues = totalIssues,
                Checks = checks
            };
        }

        private async Task<HealthCheckCardDto> CheckDuplicatePurchaseBillsAsync(int companyId, DateTime asOfDate, CancellationToken ct)
        {
            var purchases = await _context.Invoices
                .AsNoTracking()
                .Include(i => i.Party)
                .Where(i => i.CompanyId == companyId
                    && !i.IsCancelled
                    && i.InvoiceType == "Purchase"
                    && i.InvoiceDate.Date <= asOfDate.Date)
                .OrderBy(i => i.InvoiceDate)
                .ThenBy(i => i.Id)
                .ToListAsync(ct);

            var flaggedIds = new HashSet<int>();
            var items = new List<HealthCheckItemDto>();

            // 1. Same Party + same NetAmount (>0) within 3 days
            foreach (var grp in purchases.Where(i => i.NetAmount > 0).GroupBy(i => new { i.PartyId, i.NetAmount }))
            {
                var ordered = grp.OrderBy(i => i.InvoiceDate).ThenBy(i => i.Id).ToList();
                for (int idx = 1; idx < ordered.Count; idx++)
                {
                    var prev = ordered[idx - 1];
                    var curr = ordered[idx];
                    if ((curr.InvoiceDate.Date - prev.InvoiceDate.Date).TotalDays <= 3 && flaggedIds.Add(curr.Id))
                    {
                        var partyName = curr.Party?.PartyName ?? $"Party #{curr.PartyId}";
                        items.Add(new HealthCheckItemDto
                        {
                            EntityId = curr.Id,
                            Label = $"{curr.InvoiceNo} ({partyName})",
                            Detail = $"Matches {prev.InvoiceNo} ({prev.InvoiceDate:yyyy-MM-dd}) for Rs.{curr.NetAmount:N2} within 3 days.",
                            Amount = Math.Round(curr.NetAmount, 2),
                            RouteKey = "purchases"
                        });
                    }
                }
            }

            // 2. Same Party + same normalized Supplier Bill Reference in Remarks
            var withSupplierRef = purchases
                .Select(p => new { Invoice = p, Ref = ExtractSupplierInvoiceRef(p.Remarks) })
                .Where(x => !string.IsNullOrWhiteSpace(x.Ref))
                .ToList();

            foreach (var grp in withSupplierRef.GroupBy(x => new { x.Invoice.PartyId, NormRef = x.Ref!.Trim().ToUpperInvariant() }))
            {
                var ordered = grp.Select(x => x.Invoice).OrderBy(i => i.InvoiceDate).ThenBy(i => i.Id).ToList();
                for (int idx = 1; idx < ordered.Count; idx++)
                {
                    var prev = ordered[idx - 1];
                    var curr = ordered[idx];
                    if (flaggedIds.Add(curr.Id))
                    {
                        var partyName = curr.Party?.PartyName ?? $"Party #{curr.PartyId}";
                        items.Add(new HealthCheckItemDto
                        {
                            EntityId = curr.Id,
                            Label = $"{curr.InvoiceNo} ({partyName})",
                            Detail = $"Duplicate supplier bill ref '{grp.Key.NormRef}' (also on {prev.InvoiceNo}).",
                            Amount = Math.Round(curr.NetAmount, 2),
                            RouteKey = "purchases"
                        });
                    }
                }
            }

            return new HealthCheckCardDto
            {
                Key = "duplicate_purchases",
                Title = "Duplicate Purchase Bills",
                Severity = items.Count == 0 ? "Ok" : "Critical",
                IssueCount = items.Count,
                Summary = items.Count == 0
                    ? "No duplicate supplier bills detected."
                    : $"{items.Count} potential duplicate purchase bill(s) found.",
                Items = items
            };
        }

        private async Task<HealthCheckCardDto> CheckNegativeStockAsync(int companyId, CancellationToken ct)
        {
            var negProducts = await _context.Products
                .AsNoTracking()
                .Where(p => p.CompanyId == companyId && p.IsActive && p.IsStockItem && p.CurrentStock < 0)
                .OrderBy(p => p.CurrentStock)
                .ToListAsync(ct);

            var items = negProducts.Select(p => new HealthCheckItemDto
            {
                EntityId = p.Id,
                Label = p.ProductName,
                Detail = $"Code: {p.ProductCode} | Stock: {p.CurrentStock:N2} {p.Unit}",
                Amount = Math.Round(p.CurrentStock, 2),
                RouteKey = "inventory"
            }).ToList();

            return new HealthCheckCardDto
            {
                Key = "negative_stock",
                Title = "Negative Stock Items",
                Severity = items.Count == 0 ? "Ok" : "Critical",
                IssueCount = items.Count,
                Summary = items.Count == 0
                    ? "All active stock items have non-negative stock."
                    : $"{items.Count} active product(s) have negative stock.",
                Items = items
            };
        }

        private async Task<HealthCheckCardDto> CheckExpiringBatchesAsync(int companyId, DateTime asOfDate, CancellationToken ct)
        {
            var cutoff = DateTime.SpecifyKind(asOfDate.AddDays(30).Date, DateTimeKind.Utc);
            var layers = await _context.InventoryLayers
                .AsNoTracking()
                .Include(l => l.Product)
                .Where(l => l.CompanyId == companyId
                    && !l.IsCancelled
                    && l.RemainingQty > 0
                    && l.ExpiryDate != null
                    && l.ExpiryDate.Value.Date <= cutoff)
                .OrderBy(l => l.ExpiryDate)
                .ToListAsync(ct);

            bool anyExpired = layers.Any(l => l.ExpiryDate!.Value.Date <= asOfDate.Date);
            var items = layers.Select(l =>
            {
                var exp = l.ExpiryDate!.Value.Date;
                int daysLeft = (int)(exp - asOfDate.Date).TotalDays;
                string statusText = daysLeft < 0 ? $"Expired {-daysLeft}d ago" : (daysLeft == 0 ? "Expires today" : $"Expires in {daysLeft}d");
                return new HealthCheckItemDto
                {
                    EntityId = l.ProductId,
                    Label = $"{l.Product?.ProductName ?? $"Product #{l.ProductId}"} (Batch {l.BatchNo ?? "N/A"})",
                    Detail = $"Qty: {l.RemainingQty:N2} | {statusText} ({exp:yyyy-MM-dd})",
                    Amount = Math.Round(l.RemainingQty * l.CostPrice, 2),
                    RouteKey = "inventory:expiring"
                };
            }).ToList();

            return new HealthCheckCardDto
            {
                Key = "expiring_batches",
                Title = "Expiring Batches (Next 30 Days)",
                Severity = items.Count == 0 ? "Ok" : (anyExpired ? "Critical" : "Warning"),
                IssueCount = items.Count,
                Summary = items.Count == 0
                    ? "No stock batches expiring in the next 30 days."
                    : $"{items.Count} batch(es) expired or expiring within 30 days.",
                Items = items
            };
        }

        private async Task<HealthCheckCardDto> CheckUnpostedAiDraftsAsync(int companyId, CancellationToken ct)
        {
            var pendingDrafts = await _context.AiDraftSuggestions
                .AsNoTracking()
                .Where(d => d.CompanyId == companyId && d.Status == AiDraftStatus.PendingReview)
                .OrderByDescending(d => d.CreatedAt)
                .ToListAsync(ct);

            var items = pendingDrafts.Select(d => new HealthCheckItemDto
            {
                EntityId = d.Id,
                Label = string.IsNullOrWhiteSpace(d.Summary) ? $"AI Draft #{d.Id}" : d.Summary,
                Detail = $"{d.TargetType} | Confidence {(d.ConfidenceScore * 100m):F0}%",
                Amount = null,
                RouteKey = "ai_inbox"
            }).ToList();

            return new HealthCheckCardDto
            {
                Key = "unposted_ai_drafts",
                Title = "Unposted AI Drafts",
                Severity = items.Count == 0 ? "Ok" : "Warning",
                IssueCount = items.Count,
                Summary = items.Count == 0
                    ? "No pending AI drafts awaiting review."
                    : $"{items.Count} AI draft suggestion(s) pending review.",
                Items = items
            };
        }

        private async Task<HealthCheckCardDto> CheckCreditLimitOverrunsAsync(int companyId, DateTime asOfDate, CancellationToken ct)
        {
            var customers = await _context.Parties
                .AsNoTracking()
                .Where(p => p.CompanyId == companyId
                    && p.IsActive
                    && p.CreditLimit > 0
                    && (p.PartyType == "Customer" || p.PartyType == "Both"))
                .ToListAsync(ct);

            var items = new List<HealthCheckItemDto>();
            if (customers.Count > 0)
            {
                var accountIds = customers.Select(c => c.AccountId).Distinct().ToList();
                var balances = await _context.JournalLines
                    .AsNoTracking()
                    .Where(jl => jl.Journal != null
                        && jl.Journal.CompanyId == companyId
                        && (jl.Journal.Status == JournalStatus.Posted || jl.Journal.Status == JournalStatus.Reversed)
                        && jl.Journal.VoucherDate.Date <= asOfDate.Date
                        && accountIds.Contains(jl.AccountId))
                    .GroupBy(jl => jl.AccountId)
                    .Select(g => new
                    {
                        AccountId = g.Key,
                        Net = (g.Sum(x => (decimal?)x.Debit) ?? 0m) - (g.Sum(x => (decimal?)x.Credit) ?? 0m)
                    })
                    .ToDictionaryAsync(x => x.AccountId, x => x.Net, ct);

                foreach (var c in customers.OrderBy(c => c.PartyName))
                {
                    decimal net = balances.TryGetValue(c.AccountId, out var val) ? val : 0m;
                    if (net > c.CreditLimit)
                    {
                        decimal excess = Math.Round(net - c.CreditLimit, 2);
                        items.Add(new HealthCheckItemDto
                        {
                            EntityId = c.Id,
                            Label = c.PartyName,
                            Detail = $"Balance Rs.{net:N2} exceeds credit limit Rs.{c.CreditLimit:N2} (Excess: Rs.{excess:N2}).",
                            Amount = Math.Round(net, 2),
                            RouteKey = "reports:outstanding"
                        });
                    }
                }
            }

            return new HealthCheckCardDto
            {
                Key = "credit_limit_overruns",
                Title = "Credit Limit Overruns",
                Severity = items.Count == 0 ? "Ok" : "Warning",
                IssueCount = items.Count,
                Summary = items.Count == 0
                    ? "All customers are within their credit limits."
                    : $"{items.Count} customer(s) exceed their credit limit.",
                Items = items
            };
        }

        private static int ComputeHealthScore(List<HealthCheckCardDto> checks)
        {
            int score = 100;
            foreach (var check in checks)
            {
                if (check.IssueCount <= 0) continue;
                if (check.Severity == "Critical")
                {
                    score -= Math.Min(30, 20 + (check.IssueCount - 1) * 3);
                }
                else if (check.Severity == "Warning")
                {
                    score -= Math.Min(20, 10 + (check.IssueCount - 1) * 2);
                }
            }
            return Math.Clamp(score, 0, 100);
        }

        private static string? ExtractSupplierInvoiceRef(string? remarks)
        {
            if (string.IsNullOrWhiteSpace(remarks)) return null;
            foreach (var part in remarks.Split('|', StringSplitOptions.RemoveEmptyEntries))
            {
                var p = part.Trim();
                if (p.StartsWith("Supplier Inv:", StringComparison.OrdinalIgnoreCase))
                {
                    var val = p["Supplier Inv:".Length..].Trim();
                    if (!string.IsNullOrWhiteSpace(val)) return val;
                }
            }
            return null;
        }
    }
}
