using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using CheckBook.Application.Reports.Accounting.DTOs;
using CheckBook.Application.Reports.Accounting.Interfaces;
using CheckBook.Domain.Accounting;
using CheckBook.Infrastructure.Common.Helpers;
using CheckBook.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace CheckBook.Infrastructure.Accounting.Services
{
    public class PhaseBAccountingReportService(ApplicationDbContext context) : IPhaseBAccountingReportService
    {
        private readonly ApplicationDbContext _context = context;

        public async Task<List<AccountLedgerListItemDto>> GetLedgerListAsync(
            int companyId,
            DateTime? fromDate,
            DateTime? toDate,
            string? search,
            string? city,
            CancellationToken ct = default)
        {
            var fromUtc = fromDate.HasValue ? UtcDateRange.ToUtcStart(fromDate.Value) : (DateTime?)null;
            var toUtc = toDate.HasValue ? UtcDateRange.ToUtcEnd(toDate.Value) : (DateTime?)null;

            var accounts = await _context.Accounts
                .IgnoreQueryFilters()
                .AsNoTracking()
                .Where(a => a.CompanyId == companyId)
                .OrderBy(a => a.AccountName)
                .ToListAsync(ct);

            var partyCities = (await _context.Parties
                .IgnoreQueryFilters()
                .AsNoTracking()
                .Where(p => p.CompanyId == companyId)
                .OrderByDescending(p => p.IsActive)
                .Select(p => new { p.AccountId, p.City })
                .ToListAsync(ct))
                .GroupBy(p => p.AccountId)
                .ToDictionary(g => g.Key, g => g.Select(x => x.City).FirstOrDefault());

            var linesQuery = _context.JournalLines
                .AsNoTracking()
                .Where(jl => jl.Journal != null &&
                             jl.Journal.CompanyId == companyId &&
                             (jl.Journal.Status == JournalStatus.Posted || jl.Journal.Status == JournalStatus.Reversed));

            if (toUtc.HasValue)
            {
                linesQuery = linesQuery.Where(jl => jl.Journal!.VoucherDate <= toUtc.Value);
            }

            var lines = await linesQuery
                .Select(jl => new
                {
                    jl.AccountId,
                    jl.Debit,
                    jl.Credit,
                    jl.Journal!.VoucherDate,
                    jl.Journal.IsOpening
                })
                .ToListAsync(ct);

            var grouped = lines.GroupBy(l => l.AccountId).ToDictionary(g => g.Key, g => g.ToList());

            var result = new List<AccountLedgerListItemDto>(accounts.Count);
            foreach (var acc in accounts)
            {
                if (!acc.IsActive)
                {
                    if (!grouped.TryGetValue(acc.Id, out var inactiveLines) || !inactiveLines.Any(l => !l.IsOpening))
                    {
                        continue;
                    }
                }

                partyCities.TryGetValue(acc.Id, out var accCity);

                if (!string.IsNullOrWhiteSpace(city) &&
                    (accCity == null || !accCity.Contains(city.Trim(), StringComparison.OrdinalIgnoreCase)))
                {
                    continue;
                }

                if (!string.IsNullOrWhiteSpace(search))
                {
                    var q = search.Trim();
                    bool match = acc.AccountName.Contains(q, StringComparison.OrdinalIgnoreCase) ||
                                 acc.AccountCode.Contains(q, StringComparison.OrdinalIgnoreCase) ||
                                 acc.AccountGroup.Contains(q, StringComparison.OrdinalIgnoreCase) ||
                                 (accCity != null && accCity.Contains(q, StringComparison.OrdinalIgnoreCase));
                    if (!match) continue;
                }

                decimal opNet = 0m;
                decimal periodDr = 0m;
                decimal periodCr = 0m;

                if (grouped.TryGetValue(acc.Id, out var accLines))
                {
                    foreach (var l in accLines)
                    {
                        if (l.IsOpening || (fromUtc.HasValue && l.VoucherDate < fromUtc.Value))
                        {
                            opNet += l.Debit - l.Credit;
                        }
                        else
                        {
                            periodDr += l.Debit;
                            periodCr += l.Credit;
                        }
                    }
                }

                decimal closeNet = opNet + periodDr - periodCr;
                result.Add(new AccountLedgerListItemDto
                {
                    AccountId = acc.Id,
                    AccountCode = acc.AccountCode,
                    AccountName = acc.AccountName,
                    AccountGroup = acc.AccountGroup,
                    City = accCity,
                    OpeningBalance = Math.Abs(opNet),
                    OpeningType = opNet >= 0m ? "DB" : "CR",
                    PeriodDebit = periodDr,
                    PeriodCredit = periodCr,
                    ClosingBalance = Math.Abs(closeNet),
                    ClosingType = closeNet >= 0m ? "DB" : "CR"
                });
            }

            return result;
        }

        public async Task<AccountLedgerStatementDto?> GetAccountLedgerAsync(
            int companyId,
            int accountId,
            DateTime? fromDate,
            DateTime? toDate,
            CancellationToken ct = default)
        {
            var account = await _context.Accounts
                .IgnoreQueryFilters()
                .AsNoTracking()
                .FirstOrDefaultAsync(a => a.Id == accountId && a.CompanyId == companyId, ct);
            if (account == null)
                return null;

            var city = await _context.Parties
                .IgnoreQueryFilters()
                .AsNoTracking()
                .Where(p => p.CompanyId == companyId && p.AccountId == accountId)
                .OrderByDescending(p => p.IsActive)
                .Select(p => p.City)
                .FirstOrDefaultAsync(ct);

            var fromUtc = fromDate.HasValue ? UtcDateRange.ToUtcStart(fromDate.Value) : (DateTime?)null;
            var toUtc = toDate.HasValue ? UtcDateRange.ToUtcEnd(toDate.Value) : (DateTime?)null;

            var linesQuery = _context.JournalLines
                .AsNoTracking()
                .Include(jl => jl.Journal!)
                .Where(jl => jl.AccountId == accountId &&
                             jl.Journal != null &&
                             jl.Journal.CompanyId == companyId &&
                             (jl.Journal.Status == JournalStatus.Posted || jl.Journal.Status == JournalStatus.Reversed));

            if (toUtc.HasValue)
            {
                linesQuery = linesQuery.Where(jl => jl.Journal!.VoucherDate <= toUtc.Value);
            }

            var lines = await linesQuery
                .OrderBy(jl => jl.Journal!.VoucherDate)
                .ThenBy(jl => jl.Journal!.Id)
                .ThenBy(jl => jl.Id)
                .ToListAsync(ct);

            decimal opNet = 0m;
            var periodLines = new List<JournalLine>();
            foreach (var l in lines)
            {
                if (l.Journal!.IsOpening || (fromUtc.HasValue && l.Journal.VoucherDate < fromUtc.Value))
                {
                    opNet += l.Debit - l.Credit;
                }
                else
                {
                    periodLines.Add(l);
                }
            }

            var periodJournalIds = periodLines.Select(l => l.JournalId).Distinct().ToList();
            var contraMap = periodJournalIds.Count == 0
                ? new Dictionary<int, List<string>>()
                : (await _context.JournalLines
                    .AsNoTracking()
                    .Where(jl => periodJournalIds.Contains(jl.JournalId) &&
                                 jl.AccountId != accountId &&
                                 jl.Account != null)
                    .Select(jl => new { jl.JournalId, jl.Account!.AccountName })
                    .ToListAsync(ct))
                    .GroupBy(x => x.JournalId)
                    .ToDictionary(g => g.Key, g => g.Select(x => x.AccountName).Distinct().ToList());

            var invoiceByJournal = periodJournalIds.Count > 0
                ? (await _context.Invoices.AsNoTracking()
                    .Where(i => i.CompanyId == companyId && i.JournalId != null && periodJournalIds.Contains(i.JournalId.Value))
                    .Select(i => new { JournalId = i.JournalId!.Value, i.Id })
                    .ToListAsync(ct))
                    .GroupBy(x => x.JournalId).ToDictionary(g => g.Key, g => g.First().Id)
                : new Dictionary<int, int>();

            decimal running = opNet;
            var txns = new List<AccountLedgerTransactionDto>(periodLines.Count);
            foreach (var l in periodLines)
            {
                running += l.Debit - l.Credit;
                contraMap.TryGetValue(l.JournalId, out var contraNames);
                int? sourceInvoiceId = l.InvoiceId;
                if (!sourceInvoiceId.HasValue && invoiceByJournal.TryGetValue(l.JournalId, out var invId))
                    sourceInvoiceId = invId;

                txns.Add(new AccountLedgerTransactionDto
                {
                    JournalId = l.JournalId,
                    Date = l.Journal!.VoucherDate,
                    VoucherNo = l.Journal.VoucherNo,
                    VoucherType = l.Journal.VoucherType,
                    Particulars = contraNames != null && contraNames.Count > 0
                        ? string.Join(", ", contraNames)
                        : l.Journal.VoucherType,
                    Narration = string.IsNullOrWhiteSpace(l.Remarks) ? l.Journal.Narration : l.Remarks,
                    Debit = l.Debit,
                    Credit = l.Credit,
                    RunningBalance = Math.Abs(running),
                    RunningType = running >= 0m ? "DB" : "CR",
                    SourceInvoiceId = sourceInvoiceId,
                    IsAutoGenerated = l.Journal.IsAutoGenerated
                });
            }

            return new AccountLedgerStatementDto
            {
                AccountId = account.Id,
                AccountCode = account.AccountCode,
                AccountName = account.AccountName,
                AccountGroup = account.AccountGroup,
                City = city,
                OpeningBalance = Math.Abs(opNet),
                OpeningType = opNet >= 0m ? "DB" : "CR",
                ClosingBalance = Math.Abs(running),
                ClosingType = running >= 0m ? "DB" : "CR",
                Transactions = txns
            };
        }

        public async Task<FinancialStatementsDto> GetFinancialStatementsAsync(
            int companyId,
            DateTime? fromDate,
            DateTime? toDate,
            CancellationToken ct = default)
        {
            var fromUtc = fromDate.HasValue ? UtcDateRange.ToUtcStart(fromDate.Value) : (DateTime?)null;
            var toUtc = toDate.HasValue ? UtcDateRange.ToUtcEnd(toDate.Value) : (DateTime?)null;

            var allAccounts = await _context.Accounts
                .IgnoreQueryFilters()
                .AsNoTracking()
                .Where(a => a.CompanyId == companyId)
                .OrderBy(a => a.AccountName)
                .ToListAsync(ct);

            var allPostedQuery = _context.JournalLines
                .AsNoTracking()
                .Where(jl => jl.Journal != null &&
                             jl.Journal.CompanyId == companyId &&
                             (jl.Journal.Status == JournalStatus.Posted || jl.Journal.Status == JournalStatus.Reversed));

            if (toUtc.HasValue)
            {
                allPostedQuery = allPostedQuery.Where(jl => jl.Journal!.VoucherDate <= toUtc.Value);
            }

            var allLines = await allPostedQuery
                .Select(jl => new
                {
                    jl.AccountId,
                    jl.Debit,
                    jl.Credit,
                    jl.Journal!.VoucherDate,
                    jl.Journal.IsOpening
                })
                .ToListAsync(ct);

            var pnlPeriodTotals = allLines
                .Where(l => !fromUtc.HasValue || (!l.IsOpening && l.VoucherDate >= fromUtc.Value))
                .GroupBy(l => l.AccountId)
                .ToDictionary(g => g.Key, g => g.Sum(x => x.Debit - x.Credit));

            var bsCumulativeTotals = allLines
                .GroupBy(l => l.AccountId)
                .ToDictionary(g => g.Key, g => g.Sum(x => x.Debit - x.Credit));

            var accounts = allAccounts
                .Where(a => a.IsActive || bsCumulativeTotals.ContainsKey(a.Id))
                .ToList();

            var pnl = new TradingAndPnlStatementDto();
            var liabilityGroups = new Dictionary<string, BalanceSheetGroupStatementDto>(StringComparer.OrdinalIgnoreCase);
            var assetGroups = new Dictionary<string, BalanceSheetGroupStatementDto>(StringComparer.OrdinalIgnoreCase);

            static void AddToGroup(
                Dictionary<string, BalanceSheetGroupStatementDto> dict,
                string groupName,
                StatementLineDto line)
            {
                if (!dict.TryGetValue(groupName, out var grp))
                {
                    grp = new BalanceSheetGroupStatementDto { GroupName = groupName };
                    dict[groupName] = grp;
                }
                grp.Accounts.Add(line);
                grp.Total += line.Amount;
            }

            foreach (var acc in accounts)
            {
                var grp = acc.AccountGroup;
                var lower = grp.ToLowerInvariant();

                if (lower.Contains("income") ||
                    lower.Contains("expense") ||
                    lower.Contains("sales") ||
                    lower.Contains("purchase") ||
                    lower.Contains("remuneration"))
                {
                    pnlPeriodTotals.TryGetValue(acc.Id, out var net);
                    if (net == 0m) continue;

                    if ((lower.Contains("direct") && lower.Contains("expense")) || lower.Contains("purchase"))
                    {
                        pnl.DirectExpenses.Add(new StatementLineDto
                        {
                            AccountId = acc.Id,
                            AccountCode = acc.AccountCode,
                            AccountName = acc.AccountName,
                            AccountGroup = grp,
                            Amount = net
                        });
                    }
                    else if ((lower.Contains("direct") && lower.Contains("income")) || lower.Contains("sales"))
                    {
                        pnl.DirectIncomes.Add(new StatementLineDto
                        {
                            AccountId = acc.Id,
                            AccountCode = acc.AccountCode,
                            AccountName = acc.AccountName,
                            AccountGroup = grp,
                            Amount = -net
                        });
                    }
                    else if (lower.Contains("expense") || lower.Contains("remuneration"))
                    {
                        pnl.IndirectExpenses.Add(new StatementLineDto
                        {
                            AccountId = acc.Id,
                            AccountCode = acc.AccountCode,
                            AccountName = acc.AccountName,
                            AccountGroup = grp,
                            Amount = net
                        });
                    }
                    else
                    {
                        pnl.IndirectIncomes.Add(new StatementLineDto
                        {
                            AccountId = acc.Id,
                            AccountCode = acc.AccountCode,
                            AccountName = acc.AccountName,
                            AccountGroup = grp,
                            Amount = -net
                        });
                    }
                }
                else
                {
                    bsCumulativeTotals.TryGetValue(acc.Id, out var net);
                    if (net == 0m) continue;

                    bool isLiabilityGroup = lower.Contains("liabilit") ||
                                            lower.Contains("creditor") ||
                                            lower.Contains("capital") ||
                                            lower.Contains("drawing") ||
                                            lower.Contains("reserve") ||
                                            lower.Contains("surplus") ||
                                            lower.Contains("equity") ||
                                            lower.Contains("duties") ||
                                            lower.Contains("tax") ||
                                            (lower.Contains("loan") && !lower.Contains("advance"));

                    if (isLiabilityGroup)
                    {
                        AddToGroup(liabilityGroups, string.IsNullOrWhiteSpace(grp) ? "Liabilities" : grp, new StatementLineDto
                        {
                            AccountId = acc.Id,
                            AccountCode = acc.AccountCode,
                            AccountName = acc.AccountName,
                            AccountGroup = grp,
                            Amount = -net
                        });
                    }
                    else
                    {
                        AddToGroup(assetGroups, string.IsNullOrWhiteSpace(grp) ? "Assets" : grp, new StatementLineDto
                        {
                            AccountId = acc.Id,
                            AccountCode = acc.AccountCode,
                            AccountName = acc.AccountName,
                            AccountGroup = grp,
                            Amount = net
                        });
                    }
                }
            }

            var totalDirectInc = pnl.DirectIncomes.Sum(x => x.Amount);
            var totalDirectExp = pnl.DirectExpenses.Sum(x => x.Amount);
            pnl.GrossProfit = totalDirectInc - totalDirectExp;

            var totalIndirectInc = pnl.IndirectIncomes.Sum(x => x.Amount);
            var totalIndirectExp = pnl.IndirectExpenses.Sum(x => x.Amount);
            pnl.TotalIncome = totalDirectInc + totalIndirectInc;
            pnl.NetProfit = pnl.GrossProfit + totalIndirectInc - totalIndirectExp;
            pnl.NetProfitPercent = pnl.TotalIncome > 0m
                ? Math.Round((pnl.NetProfit / pnl.TotalIncome) * 100m, 2)
                : 0m;

            var stockInHand = Math.Round(await _context.InventoryLayers
                .AsNoTracking()
                .Where(il => il.CompanyId == companyId && !il.IsCancelled && il.RemainingQty > 0)
                .SumAsync(il => (decimal?)Math.Round(il.RemainingQty * il.CostPrice, 4), ct) ?? 0m, 2, MidpointRounding.AwayFromZero);

            // Compute cumulative Net Profit for Balance Sheet carry-over
            var pnlAccountIds = accounts
                .Where(a =>
                {
                    var l = a.AccountGroup.ToLowerInvariant();
                    return l.Contains("income") || l.Contains("expense") || l.Contains("sales") || l.Contains("purchase") || l.Contains("remuneration");
                })
                .Select(a => a.Id)
                .ToHashSet();

            var cumulativeNetProfit = allLines
                .Where(l => pnlAccountIds.Contains(l.AccountId))
                .Sum(l => l.Credit - l.Debit);

            var bs = new BalanceSheetStatementDto
            {
                Liabilities = liabilityGroups.Values.OrderBy(g => g.GroupName).ToList(),
                Assets = assetGroups.Values.OrderBy(g => g.GroupName).ToList(),
                StockInHand = stockInHand,
                NetProfit = cumulativeNetProfit
            };

            bs.TotalLiabilities = bs.Liabilities.Sum(g => g.Total) + cumulativeNetProfit;
            bs.TotalAssets = bs.Assets.Sum(g => g.Total);
            bs.IsBalanced = Math.Abs(bs.TotalLiabilities - bs.TotalAssets) < 0.01m;

            return new FinancialStatementsDto
            {
                TradingAndPnl = pnl,
                BalanceSheet = bs
            };
        }

        public async Task<List<DayBookRowDto>> GetDayBookAsync(
            int companyId,
            DateTime? fromDate,
            DateTime? toDate,
            string? voucherType,
            CancellationToken ct = default)
        {
            var fromUtc = fromDate.HasValue ? UtcDateRange.ToUtcStart(fromDate.Value) : (DateTime?)null;
            var toUtc = toDate.HasValue ? UtcDateRange.ToUtcEnd(toDate.Value) : (DateTime?)null;

            var query = _context.Journals
                .AsNoTracking()
                .Where(j => j.CompanyId == companyId &&
                            (j.Status == JournalStatus.Posted || j.Status == JournalStatus.Reversed));

            if (fromUtc.HasValue)
                query = query.Where(j => j.VoucherDate >= fromUtc.Value);
            if (toUtc.HasValue)
                query = query.Where(j => j.VoucherDate <= toUtc.Value);
            if (!string.IsNullOrWhiteSpace(voucherType))
            {
                var vtLower = voucherType.Trim().ToLower();
                query = query.Where(j => j.VoucherType.ToLower() == vtLower);
            }

            var projected = await query
                .OrderBy(j => j.VoucherDate)
                .ThenBy(j => j.Id)
                .Select(j => new
                {
                    j.Id,
                    j.VoucherDate,
                    j.VoucherType,
                    j.VoucherNo,
                    j.IsAutoGenerated,
                    InvoiceLineAccountName = j.Lines!
                        .Where(l => l.InvoiceId != null && l.Account != null)
                        .OrderBy(l => l.Id)
                        .Select(l => l.Account!.AccountName)
                        .FirstOrDefault(),
                    NonCashLineAccountName = j.Lines!
                        .Where(l => l.Account != null &&
                                    !l.Account.AccountGroup.ToLower().Contains("cash") &&
                                    !l.Account.AccountGroup.ToLower().Contains("bank"))
                        .OrderBy(l => l.Id)
                        .Select(l => l.Account!.AccountName)
                        .FirstOrDefault(),
                    FirstLineAccountName = j.Lines!
                        .Where(l => l.Account != null)
                        .OrderBy(l => l.Id)
                        .Select(l => l.Account!.AccountName)
                        .FirstOrDefault(),
                    InvoiceLineDebit = j.Lines!
                        .Where(l => l.InvoiceId != null)
                        .Select(l => (decimal?)l.Debit)
                        .Sum() ?? 0m,
                    InvoiceLineCredit = j.Lines!
                        .Where(l => l.InvoiceId != null)
                        .Select(l => (decimal?)l.Credit)
                        .Sum() ?? 0m,
                    TotalDebit = j.Lines!
                        .Select(l => (decimal?)l.Debit)
                        .Sum() ?? 0m,
                    TotalCredit = j.Lines!
                        .Select(l => (decimal?)l.Credit)
                        .Sum() ?? 0m,
                    LineInvoiceId = j.Lines!
                        .Where(l => l.InvoiceId != null)
                        .Select(l => l.InvoiceId)
                        .FirstOrDefault(),
                    LinkedInvoiceId = _context.Invoices
                        .Where(i => i.CompanyId == companyId && i.JournalId == j.Id)
                        .Select(i => (int?)i.Id)
                        .FirstOrDefault(),
                    LinkedInvoicePartyName = _context.Invoices
                        .Where(i => i.CompanyId == companyId && i.JournalId == j.Id && i.Party != null)
                        .Select(i => i.Party!.PartyName)
                        .FirstOrDefault()
                })
                .ToListAsync(ct);

            return projected.Select(x =>
            {
                var accountName = x.LinkedInvoicePartyName
                    ?? x.InvoiceLineAccountName
                    ?? x.NonCashLineAccountName
                    ?? x.FirstLineAccountName
                    ?? x.VoucherType;

                decimal credit = 0m;
                decimal debit = 0m;
                if (x.InvoiceLineDebit > 0m || x.InvoiceLineCredit > 0m)
                {
                    debit = x.InvoiceLineDebit;
                    credit = x.InvoiceLineCredit;
                }
                else
                {
                    var vt = x.VoucherType.Trim();
                    if (string.Equals(vt, "Receipt", StringComparison.OrdinalIgnoreCase) ||
                        string.Equals(vt, "Purchase", StringComparison.OrdinalIgnoreCase) ||
                        string.Equals(vt, "SalesReturn", StringComparison.OrdinalIgnoreCase) ||
                        string.Equals(vt, "CreditNote", StringComparison.OrdinalIgnoreCase))
                    {
                        credit = x.TotalCredit > 0m ? x.TotalCredit : x.TotalDebit;
                    }
                    else if (string.Equals(vt, "Payment", StringComparison.OrdinalIgnoreCase) ||
                             string.Equals(vt, "Sales", StringComparison.OrdinalIgnoreCase) ||
                             string.Equals(vt, "PurchaseReturn", StringComparison.OrdinalIgnoreCase) ||
                             string.Equals(vt, "DebitNote", StringComparison.OrdinalIgnoreCase))
                    {
                        debit = x.TotalDebit > 0m ? x.TotalDebit : x.TotalCredit;
                    }
                    else
                    {
                        debit = x.TotalDebit;
                        credit = x.TotalCredit;
                    }
                }

                return new DayBookRowDto
                {
                    JournalId = x.Id,
                    Date = x.VoucherDate,
                    VoucherType = x.VoucherType,
                    VoucherNo = x.VoucherNo,
                    AccountName = accountName,
                    Credit = credit,
                    Debit = debit,
                    SourceInvoiceId = x.LineInvoiceId ?? x.LinkedInvoiceId,
                    IsAutoGenerated = x.IsAutoGenerated
                };
            }).ToList();
        }
    }
}
