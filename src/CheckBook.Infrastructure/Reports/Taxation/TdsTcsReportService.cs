using CheckBook.Application.Reports.Taxation.DTOs;
using CheckBook.Application.Reports.Taxation.Interfaces;
using CheckBook.Domain.Accounting;
using CheckBook.Domain.Sales;
using CheckBook.Infrastructure.Persistence;
using ClosedXML.Excel;
using Microsoft.EntityFrameworkCore;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace CheckBook.Infrastructure.Reports.Taxation
{
    public class TdsTcsReportService(ApplicationDbContext context) : ITdsTcsReportService
    {
        private readonly ApplicationDbContext _context = context;

        private const decimal Threshold194Q = 5_000_000m;
        private const decimal Threshold206C = 5_000_000m;
        private const decimal Threshold194CSingle = 30_000m;
        private const decimal Threshold194CAggregate = 100_000m;
        private const decimal Threshold194J = 30_000m;

        private static readonly string[] Keywords194J =
        [
            "194j", "professional", "consult", "legal", "audit", "chartered",
            "technical", "architect", "advocate", "medical", "retainer", "fees"
        ];

        private static readonly string[] Keywords194C =
        [
            "194c", "contract", "transport", "freight", "labour", "labor",
            "cartage", "coolie", "hamali", "courier", "job work", "jobwork",
            "security", "catering", "printing", "cleaning", "maintenance"
        ];

        public async Task<TdsTcsSummaryDto> GetTdsTcsSummaryAsync(
            int companyId,
            DateTime? fromDate = null,
            DateTime? toDate = null,
            CancellationToken ct = default)
        {
            var (fromUtc, toUtc) = await ResolveDateRangeAsync(companyId, fromDate, toDate, ct);
            var toExclusiveUtc = toUtc.AddDays(1);

            var parties = await _context.Parties
                .AsNoTracking()
                .Where(p => p.CompanyId == companyId)
                .ToListAsync(ct);
            var partyById = parties.ToDictionary(p => p.Id);
            var partyByAccountId = parties
                .Where(p => p.AccountId > 0)
                .GroupBy(p => p.AccountId)
                .ToDictionary(g => g.Key, g => g.First());

            var invoices = await _context.Invoices
                .AsNoTracking()
                .Include(i => i.Items)
                .Where(i => i.CompanyId == companyId &&
                            !i.IsCancelled &&
                            i.InvoiceDate >= fromUtc &&
                            i.InvoiceDate < toExclusiveUtc)
                .ToListAsync(ct);

            var rows = new List<TdsTcsPartyRowDto>();

            // 1. Section 194Q: Purchase of Goods exceeding ₹50,00,000
            var purchasesByParty = new Dictionary<int, decimal>();
            foreach (var inv in invoices.Where(i => i.InvoiceType == "Purchase" || i.InvoiceType == "PurchaseReturn"))
            {
                decimal taxable = inv.Items is { Count: > 0 }
                    ? inv.Items.Sum(it => it.TaxableAmount > 0m ? it.TaxableAmount : (it.Quantity * it.Rate) - it.Discount)
                    : (inv.GrossAmount - inv.DiscountAmount);
                decimal signed = inv.InvoiceType == "PurchaseReturn" ? -taxable : taxable;
                purchasesByParty[inv.PartyId] = purchasesByParty.GetValueOrDefault(inv.PartyId) + signed;
            }

            foreach (var kv in purchasesByParty)
            {
                decimal cumulative = Round2(Math.Max(0m, kv.Value));
                if (cumulative <= 0m) continue;
                partyById.TryGetValue(kv.Key, out var party);
                string pan = NormalizePan(party?.PAN);
                bool hasPan = !string.IsNullOrWhiteSpace(pan);
                decimal rate = hasPan ? 0.1m : 5.0m;
                bool triggered = cumulative > Threshold194Q;
                decimal excess = triggered ? Round2(cumulative - Threshold194Q) : 0m;
                decimal estTax = triggered ? Round2(excess * rate / 100m) : 0m;

                rows.Add(new TdsTcsPartyRowDto
                {
                    PartyId = party?.Id ?? kv.Key,
                    AccountId = party?.AccountId ?? 0,
                    PartyName = party?.PartyName ?? $"Supplier #{kv.Key}",
                    PAN = pan,
                    Section = "194Q",
                    CumulativeAmount = cumulative,
                    ThresholdAmount = Threshold194Q,
                    TaxableExcess = excess,
                    ApplicableRate = rate,
                    EstimatedTax = estTax,
                    Status = !triggered ? "BelowThreshold" : (hasPan ? "ActionRequired" : "MissingPanRisk")
                });
            }

            // 2. Section 206C(1H): TCS on Sale of Goods exceeding ₹50,00,000
            var salesByParty = new Dictionary<int, decimal>();
            foreach (var inv in invoices.Where(i => i.InvoiceType == "Sales" || i.InvoiceType == "SalesReturn"))
            {
                decimal taxable = inv.Items is { Count: > 0 }
                    ? inv.Items.Sum(it => it.TaxableAmount > 0m ? it.TaxableAmount : (it.Quantity * it.Rate) - it.Discount)
                    : (inv.GrossAmount - inv.DiscountAmount);
                decimal signed = inv.InvoiceType == "SalesReturn" ? -taxable : taxable;
                salesByParty[inv.PartyId] = salesByParty.GetValueOrDefault(inv.PartyId) + signed;
            }

            foreach (var kv in salesByParty)
            {
                decimal cumulative = Round2(Math.Max(0m, kv.Value));
                if (cumulative <= 0m) continue;
                partyById.TryGetValue(kv.Key, out var party);
                string pan = NormalizePan(party?.PAN);
                bool hasPan = !string.IsNullOrWhiteSpace(pan);
                decimal rate = hasPan ? 0.1m : 1.0m;
                bool triggered = cumulative > Threshold206C;
                decimal excess = triggered ? Round2(cumulative - Threshold206C) : 0m;
                decimal estTax = triggered ? Round2(excess * rate / 100m) : 0m;

                rows.Add(new TdsTcsPartyRowDto
                {
                    PartyId = party?.Id ?? kv.Key,
                    AccountId = party?.AccountId ?? 0,
                    PartyName = party?.PartyName ?? $"Customer #{kv.Key}",
                    PAN = pan,
                    Section = "206C(1H)",
                    CumulativeAmount = cumulative,
                    ThresholdAmount = Threshold206C,
                    TaxableExcess = excess,
                    ApplicableRate = rate,
                    EstimatedTax = estTax,
                    Status = !triggered ? "BelowThreshold" : (hasPan ? "ActionRequired" : "MissingPanRisk")
                });
            }

            // 3 & 4. Sections 194C & 194J from Posted Expense / Payment / Journal vouchers
            var expenseJournals = await _context.Journals
                .AsNoTracking()
                .Include(j => j.Lines!)
                .ThenInclude(l => l.Account)
                .Where(j => j.CompanyId == companyId &&
                            j.Status == JournalStatus.Posted &&
                            !j.IsReversal &&
                            j.VoucherDate >= fromUtc &&
                            j.VoucherDate < toExclusiveUtc &&
                            j.VoucherType != "Sales" &&
                            j.VoucherType != "Purchase" &&
                            j.VoucherType != "SalesReturn" &&
                            j.VoucherType != "PurchaseReturn" &&
                            j.VoucherType != "Opening")
                .ToListAsync(ct);

            var buckets194 = new Dictionary<(string Section, int KeyId), ExpenseTdsAccumulator>();

            foreach (var journal in expenseJournals)
            {
                var lines = journal.Lines?.ToList() ?? [];
                if (lines.Count == 0) continue;

                // Resolve linked party on the voucher if any line belongs to a party account
                Party? voucherParty = lines
                    .Select(l => partyByAccountId.TryGetValue(l.AccountId, out var p) ? p : null)
                    .FirstOrDefault(p => p != null);

                foreach (var dl in lines.Where(l => l.Debit > 0m))
                {
                    string acctName = dl.Account?.AccountName ?? string.Empty;
                    string acctGroup = dl.Account?.AccountGroup ?? string.Empty;
                    string combinedText = $"{acctName} {journal.Narration} {dl.Remarks}".ToLowerInvariant();

                    // Skip Cash/Bank contra debits
                    if (acctGroup is "Cash-in-hand" or "Bank Accounts") continue;

                    string? section = null;
                    if (ContainsAny(combinedText, Keywords194J))
                        section = "194J";
                    else if (ContainsAny(combinedText, Keywords194C))
                        section = "194C";

                    if (section == null) continue;

                    var lineParty = partyByAccountId.TryGetValue(dl.AccountId, out var lp) ? lp : voucherParty;
                    int keyId = lineParty != null ? lineParty.Id : -dl.AccountId;
                    string displayName = lineParty?.PartyName ?? acctName;
                    string pan = NormalizePan(lineParty?.PAN);
                    int accountId = lineParty?.AccountId ?? dl.AccountId;
                    int partyId = lineParty?.Id ?? 0;

                    if (!buckets194.TryGetValue((section, keyId), out var acc))
                    {
                        acc = new ExpenseTdsAccumulator(partyId, accountId, displayName, pan);
                        buckets194[(section, keyId)] = acc;
                    }
                    acc.Cumulative += dl.Debit;
                    if (dl.Debit > acc.SingleMax) acc.SingleMax = dl.Debit;
                }
            }

            foreach (var ((section, _), acc) in buckets194)
            {
                decimal cumulative = Round2(acc.Cumulative);
                if (cumulative <= 0m) continue;
                bool hasPan = !string.IsNullOrWhiteSpace(acc.Pan);

                if (section == "194C")
                {
                    bool triggered = acc.SingleMax > Threshold194CSingle || cumulative > Threshold194CAggregate;
                    decimal threshold = (acc.SingleMax > Threshold194CSingle && cumulative <= Threshold194CAggregate)
                        ? Threshold194CSingle
                        : Threshold194CAggregate;
                    bool isIndiv = hasPan && acc.Pan.Length >= 4 && (acc.Pan[3] == 'P' || acc.Pan[3] == 'H');
                    decimal rate = !hasPan ? 20.0m : (isIndiv ? 1.0m : 2.0m);
                    decimal taxable = triggered ? cumulative : 0m;
                    decimal estTax = triggered ? Round2(taxable * rate / 100m) : 0m;

                    rows.Add(new TdsTcsPartyRowDto
                    {
                        PartyId = acc.PartyId,
                        AccountId = acc.AccountId,
                        PartyName = acc.DisplayName,
                        PAN = acc.Pan,
                        Section = "194C",
                        CumulativeAmount = cumulative,
                        ThresholdAmount = threshold,
                        TaxableExcess = taxable,
                        ApplicableRate = rate,
                        EstimatedTax = estTax,
                        Status = !triggered ? "BelowThreshold" : (hasPan ? "ActionRequired" : "MissingPanRisk")
                    });
                }
                else // 194J
                {
                    bool triggered = cumulative > Threshold194J;
                    decimal rate = !hasPan ? 20.0m : 10.0m;
                    decimal taxable = triggered ? cumulative : 0m;
                    decimal estTax = triggered ? Round2(taxable * rate / 100m) : 0m;

                    rows.Add(new TdsTcsPartyRowDto
                    {
                        PartyId = acc.PartyId,
                        AccountId = acc.AccountId,
                        PartyName = acc.DisplayName,
                        PAN = acc.Pan,
                        Section = "194J",
                        CumulativeAmount = cumulative,
                        ThresholdAmount = Threshold194J,
                        TaxableExcess = taxable,
                        ApplicableRate = rate,
                        EstimatedTax = estTax,
                        Status = !triggered ? "BelowThreshold" : (hasPan ? "ActionRequired" : "MissingPanRisk")
                    });
                }
            }

            var orderedRows = rows
                .OrderByDescending(r => r.Status != "BelowThreshold")
                .ThenByDescending(r => r.Status == "MissingPanRisk")
                .ThenByDescending(r => r.EstimatedTax)
                .ThenByDescending(r => r.CumulativeAmount)
                .ThenBy(r => r.PartyName)
                .ToList();

            var sectionSpecs = new (string Section, string Desc, decimal Threshold, decimal Rate)[]
            {
                ("194Q", "TDS on Purchase of Goods (> ₹50L)", Threshold194Q, 0.1m),
                ("194C", "TDS on Contractors & Transport (> ₹30K/₹1L)", Threshold194CAggregate, 2.0m),
                ("194J", "TDS on Professional / Technical Fees (> ₹30K)", Threshold194J, 10.0m),
                ("206C(1H)", "TCS on Sale of Goods (> ₹50L)", Threshold206C, 0.1m)
            };

            var sections = sectionSpecs.Select(spec =>
            {
                var secRows = orderedRows.Where(r => r.Section == spec.Section).ToList();
                return new TdsTcsSectionSummaryDto
                {
                    Section = spec.Section,
                    Description = spec.Desc,
                    ThresholdAmount = spec.Threshold,
                    DefaultRate = spec.Rate,
                    PartyCount = secRows.Count,
                    ActionRequiredCount = secRows.Count(r => r.Status == "ActionRequired" || r.Status == "MissingPanRisk"),
                    MissingPanCount = secRows.Count(r => r.Status == "MissingPanRisk"),
                    TotalCumulativeAmount = Round2(secRows.Sum(r => r.CumulativeAmount)),
                    TotalTaxableExcess = Round2(secRows.Sum(r => r.TaxableExcess)),
                    TotalEstimatedTax = Round2(secRows.Sum(r => r.EstimatedTax))
                };
            }).ToList();

            return new TdsTcsSummaryDto
            {
                CompanyId = companyId,
                FromDate = fromUtc,
                ToDate = toUtc,
                ActionRequiredCount = orderedRows.Count(r => r.Status == "ActionRequired" || r.Status == "MissingPanRisk"),
                MissingPanRiskCount = orderedRows.Count(r => r.Status == "MissingPanRisk"),
                TotalEstimatedTax = Round2(orderedRows.Sum(r => r.EstimatedTax)),
                Sections = sections,
                Rows = orderedRows
            };
        }

        public async Task<GstExportFileDto> ExportTdsTcsExcelAsync(
            int companyId,
            DateTime? fromDate = null,
            DateTime? toDate = null,
            CancellationToken ct = default)
        {
            var summary = await GetTdsTcsSummaryAsync(companyId, fromDate, toDate, ct);
            var company = await _context.Companies.AsNoTracking().FirstOrDefaultAsync(c => c.Id == companyId, ct);

            using var workbook = new XLWorkbook();

            var wsSummary = workbook.Worksheets.Add("TDS TCS Summary");
            wsSummary.Cell(1, 1).Value = "CheckBook ERP — Statutory TDS / TCS Compliance Report";
            wsSummary.Cell(1, 1).Style.Font.Bold = true;
            wsSummary.Cell(1, 1).Style.Font.FontSize = 13;
            wsSummary.Cell(3, 1).Value = "Company";
            wsSummary.Cell(3, 2).Value = company?.CompanyName ?? $"Company #{companyId}";
            wsSummary.Cell(4, 1).Value = "Period";
            wsSummary.Cell(4, 2).Value = $"{summary.FromDate:dd-MMM-yyyy} to {summary.ToDate:dd-MMM-yyyy}";

            WriteHeaderRow(wsSummary, 6, ["Section", "Description", "Threshold", "Parties", "Action Required", "Missing PAN", "Cumulative Value", "Taxable Value", "Estimated Tax"]);
            int r = 7;
            foreach (var sec in summary.Sections)
            {
                wsSummary.Cell(r, 1).Value = sec.Section;
                wsSummary.Cell(r, 2).Value = sec.Description;
                wsSummary.Cell(r, 3).Value = sec.ThresholdAmount;
                wsSummary.Cell(r, 4).Value = sec.PartyCount;
                wsSummary.Cell(r, 5).Value = sec.ActionRequiredCount;
                wsSummary.Cell(r, 6).Value = sec.MissingPanCount;
                wsSummary.Cell(r, 7).Value = sec.TotalCumulativeAmount;
                wsSummary.Cell(r, 8).Value = sec.TotalTaxableExcess;
                wsSummary.Cell(r, 9).Value = sec.TotalEstimatedTax;
                r++;
            }
            if (summary.Sections.Count > 0)
            {
                wsSummary.Range(7, 3, r - 1, 3).Style.NumberFormat.Format = "#,##0.00";
                wsSummary.Range(7, 7, r - 1, 9).Style.NumberFormat.Format = "#,##0.00";
            }
            wsSummary.Columns().AdjustToContents();

            var wsDetails = workbook.Worksheets.Add("Party Compliance");
            WriteHeaderRow(wsDetails, 1, ["Section", "Party / Ledger", "PAN", "Cumulative Amount", "Threshold", "Taxable Excess / Base", "Rate %", "Estimated Tax", "Status"]);
            int dr = 2;
            foreach (var row in summary.Rows)
            {
                wsDetails.Cell(dr, 1).Value = row.Section;
                wsDetails.Cell(dr, 2).Value = row.PartyName;
                wsDetails.Cell(dr, 3).Value = string.IsNullOrWhiteSpace(row.PAN) ? "MISSING" : row.PAN;
                wsDetails.Cell(dr, 4).Value = row.CumulativeAmount;
                wsDetails.Cell(dr, 5).Value = row.ThresholdAmount;
                wsDetails.Cell(dr, 6).Value = row.TaxableExcess;
                wsDetails.Cell(dr, 7).Value = row.ApplicableRate;
                wsDetails.Cell(dr, 8).Value = row.EstimatedTax;
                wsDetails.Cell(dr, 9).Value = row.Status;
                dr++;
            }
            if (summary.Rows.Count > 0)
            {
                wsDetails.Range(2, 4, dr - 1, 8).Style.NumberFormat.Format = "#,##0.00";
            }
            wsDetails.Columns().AdjustToContents();

            using var ms = new MemoryStream();
            workbook.SaveAs(ms);
            return new GstExportFileDto
            {
                Content = ms.ToArray(),
                ContentType = "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet",
                FileName = "TDS_TCS_Summary.xlsx"
            };
        }

        private async Task<(DateTime FromUtc, DateTime ToUtc)> ResolveDateRangeAsync(
            int companyId,
            DateTime? fromDate,
            DateTime? toDate,
            CancellationToken ct = default)
        {
            if (fromDate.HasValue && toDate.HasValue)
            {
                var f = DateTime.SpecifyKind(fromDate.Value.Date, DateTimeKind.Utc);
                var t = DateTime.SpecifyKind(toDate.Value.Date, DateTimeKind.Utc);
                return f <= t ? (f, t) : (t, f);
            }

            var fy = await _context.FinancialYears
                .AsNoTracking()
                .Where(f => f.CompanyId == companyId && f.IsCurrent)
                .FirstOrDefaultAsync(ct)
                ?? await _context.FinancialYears
                    .AsNoTracking()
                    .Where(f => f.CompanyId == companyId && !f.IsClosed)
                    .OrderByDescending(f => f.StartDate)
                    .FirstOrDefaultAsync(ct)
                ?? await _context.FinancialYears
                    .AsNoTracking()
                    .Where(f => f.CompanyId == companyId)
                    .OrderByDescending(f => f.StartDate)
                    .FirstOrDefaultAsync(ct);

            if (fy != null)
            {
                return (
                    DateTime.SpecifyKind(fy.StartDate.Date, DateTimeKind.Utc),
                    DateTime.SpecifyKind(fy.EndDate.Date, DateTimeKind.Utc)
                );
            }

            var now = DateTime.UtcNow.Date;
            int fyStartYear = now.Month >= 4 ? now.Year : now.Year - 1;
            return (
                DateTime.SpecifyKind(new DateTime(fyStartYear, 4, 1), DateTimeKind.Utc),
                DateTime.SpecifyKind(new DateTime(fyStartYear + 1, 3, 31), DateTimeKind.Utc)
            );
        }

        private static bool ContainsAny(string haystack, string[] needles)
            => needles.Any(n => haystack.Contains(n, StringComparison.OrdinalIgnoreCase));

        private static string NormalizePan(string? pan)
            => string.IsNullOrWhiteSpace(pan) ? string.Empty : pan.Trim().ToUpperInvariant();

        private static decimal Round2(decimal value)
            => Math.Round(value, 2, MidpointRounding.AwayFromZero);

        private static void WriteHeaderRow(IXLWorksheet ws, int row, string[] headers)
        {
            for (int i = 0; i < headers.Length; i++)
            {
                var cell = ws.Cell(row, i + 1);
                cell.Value = headers[i];
                cell.Style.Font.Bold = true;
                cell.Style.Fill.BackgroundColor = XLColor.FromHtml("#E2E8F0");
                cell.Style.Border.BottomBorder = XLBorderStyleValues.Thin;
            }
        }

        private sealed class ExpenseTdsAccumulator(int partyId, int accountId, string displayName, string pan)
        {
            public int PartyId { get; } = partyId;
            public int AccountId { get; } = accountId;
            public string DisplayName { get; } = displayName;
            public string Pan { get; } = pan;
            public decimal Cumulative { get; set; }
            public decimal SingleMax { get; set; }
        }
    }
}
