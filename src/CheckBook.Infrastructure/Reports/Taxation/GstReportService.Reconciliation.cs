using CheckBook.Application.Reports.Taxation.DTOs;
using ClosedXML.Excel;
using Microsoft.EntityFrameworkCore;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading.Tasks;

namespace CheckBook.Infrastructure.Reports.Taxation
{
    public partial class GstReportService
    {
        private const string FuzzyMatchNote = "Matched by GSTIN + Amount (Inv No differs)";

        public async Task<Gstr2bReconciliationDto> ReconcileGstr2bAsync(int companyId, int year, int month, string gstr2bJson)
        {
            ValidatePeriod(year, month);
            if (string.IsNullOrWhiteSpace(gstr2bJson))
                throw new ArgumentException("GSTR-2B JSON payload cannot be empty.", nameof(gstr2bJson));

            var gstr2bEntries = ParseGstr2bEntries(gstr2bJson);

            var (monthStart, nextMonthStart) = GetUtcMonthRange(year, month);
            var purchaseInvoices = await _context.Invoices
                .AsNoTracking()
                .Include(i => i.Party)
                .Include(i => i.AdditionalCharges)
                .Include(i => i.Items)
                .Where(i => i.CompanyId == companyId
                    && !i.IsCancelled
                    && (i.InvoiceType == "Purchase" || i.InvoiceType == "PurchaseReturn")
                    && i.InvoiceDate >= monthStart
                    && i.InvoiceDate < nextMonthStart)
                .OrderBy(i => i.InvoiceDate)
                .ThenBy(i => i.InvoiceNo)
                .ToListAsync();

            var registeredBooks = purchaseInvoices
                .Where(i => i.Party != null && !string.IsNullOrWhiteSpace(i.Party.GSTIN))
                .Select(inv =>
                {
                    bool isPurchaseReturn = inv.InvoiceType == "PurchaseReturn";
                    string docType = isPurchaseReturn ? "CDNR" : "B2B";
                    decimal sign = isPurchaseReturn ? -1m : 1m;

                    string gstin = NormalizeGstin(inv.Party!.GSTIN);
                    string? supplierInv = ExtractSupplierInvoiceRef(inv.Remarks);
                    string displayNo = !string.IsNullOrWhiteSpace(supplierInv) ? supplierInv! : inv.InvoiceNo;
                    var candidateKeys = new List<string>();
                    if (!string.IsNullOrWhiteSpace(supplierInv))
                    {
                        var normSup = NormalizeInvoiceNo(supplierInv);
                        if (!string.IsNullOrEmpty(normSup)) candidateKeys.Add(normSup);
                    }
                    var normInv = NormalizeInvoiceNo(inv.InvoiceNo);
                    if (!string.IsNullOrEmpty(normInv) && !candidateKeys.Contains(normInv))
                        candidateKeys.Add(normInv);

                    decimal taxable = Round2(ComputeInvoiceTaxable(inv) * sign);
                    var (invCgst, invSgst, invIgst, _) = GetInvoiceTaxes(inv);
                    decimal cgst = Round2(invCgst * sign);
                    decimal sgst = Round2(invSgst * sign);
                    decimal igst = Round2(invIgst * sign);
                    decimal totalTax = Round2(cgst + sgst + igst);
                    if (totalTax == 0m && inv.TaxAmount > 0m)
                        totalTax = Round2(inv.TaxAmount * sign);

                    return new BookReconItem(
                        inv,
                        docType,
                        gstin,
                        inv.Party?.PartyName ?? string.Empty,
                        displayNo,
                        candidateKeys,
                        taxable,
                        cgst,
                        sgst,
                        igst,
                        totalTax);
                })
                .ToList();

            var matched2bIndices = new HashSet<int>();
            var bookRows = new Gstr2bReconciliationRowDto?[registeredBooks.Count];

            // Pass 1: Exact match on (SupplierGstin, DocumentType, NormalizedInvoiceNo)
            for (int bIdx = 0; bIdx < registeredBooks.Count; bIdx++)
            {
                var b = registeredBooks[bIdx];
                int matchIdx = -1;
                foreach (var key in b.CandidateKeys)
                {
                    for (int i = 0; i < gstr2bEntries.Count; i++)
                    {
                        if (matched2bIndices.Contains(i)) continue;
                        var g = gstr2bEntries[i];
                        if (g.SupplierGstin == b.Gstin &&
                            g.DocumentType == b.DocumentType &&
                            g.NormalizedInvoiceNo == key)
                        {
                            matchIdx = i;
                            break;
                        }
                    }
                    if (matchIdx >= 0) break;
                }

                if (matchIdx >= 0)
                {
                    matched2bIndices.Add(matchIdx);
                    var g = gstr2bEntries[matchIdx];
                    decimal taxableDiff = Round2(b.Taxable - g.Taxable);
                    decimal taxDiff = Round2(b.TotalTax - g.TotalTax);
                    bool isMatched = Math.Abs(taxableDiff) <= 1.00m && Math.Abs(taxDiff) <= 1.00m;

                    bookRows[bIdx] = BuildMatchedRow(
                        b,
                        g,
                        isMatched ? "Matched" : "AmountMismatch",
                        taxableDiff,
                        taxDiff,
                        matchNote: null);
                }
            }

            // Pass 2: Fuzzy match for still-unmatched books rows vs unmatched 2B entries
            // by (SupplierGstin, DocumentType, Taxable & TotalTax within 1.00, Date within 15 days if parseable)
            for (int bIdx = 0; bIdx < registeredBooks.Count; bIdx++)
            {
                if (bookRows[bIdx] != null) continue;
                var b = registeredBooks[bIdx];
                int fuzzyIdx = -1;

                for (int i = 0; i < gstr2bEntries.Count; i++)
                {
                    if (matched2bIndices.Contains(i)) continue;
                    var g = gstr2bEntries[i];
                    if (g.SupplierGstin != b.Gstin || g.DocumentType != b.DocumentType)
                        continue;

                    if (Math.Abs(b.Taxable - g.Taxable) > 1.00m || Math.Abs(b.TotalTax - g.TotalTax) > 1.00m)
                        continue;

                    if (TryParseGstr2bDate(g.InvoiceDate, out var gDate) &&
                        Math.Abs((b.Invoice.InvoiceDate.Date - gDate.Date).TotalDays) > 15)
                        continue;

                    fuzzyIdx = i;
                    break;
                }

                if (fuzzyIdx >= 0)
                {
                    matched2bIndices.Add(fuzzyIdx);
                    var g = gstr2bEntries[fuzzyIdx];
                    decimal taxableDiff = Round2(b.Taxable - g.Taxable);
                    decimal taxDiff = Round2(b.TotalTax - g.TotalTax);
                    bookRows[bIdx] = BuildMatchedRow(
                        b,
                        g,
                        "Matched",
                        taxableDiff,
                        taxDiff,
                        matchNote: FuzzyMatchNote);
                }
                else
                {
                    bookRows[bIdx] = new Gstr2bReconciliationRowDto
                    {
                        Status = "MissingIn2B",
                        DocumentType = b.DocumentType,
                        SupplierGstin = b.Gstin,
                        SupplierName = b.SupplierName,
                        InvoiceNo = b.DisplayNo,
                        Gstr2bInvoiceNo = null,
                        InvoiceDate = b.Invoice.InvoiceDate.ToString("yyyy-MM-dd"),
                        BooksInvoiceId = b.Invoice.Id,
                        BooksTaxable = b.Taxable,
                        BooksCgst = b.Cgst,
                        BooksSgst = b.Sgst,
                        BooksIgst = b.Igst,
                        BooksTotalTax = b.TotalTax,
                        Gstr2bTaxable = 0m,
                        Gstr2bCgst = 0m,
                        Gstr2bSgst = 0m,
                        Gstr2bIgst = 0m,
                        Gstr2bTotalTax = 0m,
                        TaxableDifference = b.Taxable,
                        TaxDifference = b.TotalTax,
                        ImsAction = b.Invoice.ImsAction ?? "Pending"
                    };
                }
            }

            var rows = new List<Gstr2bReconciliationRowDto>(registeredBooks.Count + gstr2bEntries.Count);
            foreach (var row in bookRows)
            {
                if (row != null) rows.Add(row);
            }

            for (int i = 0; i < gstr2bEntries.Count; i++)
            {
                if (matched2bIndices.Contains(i)) continue;
                var g = gstr2bEntries[i];
                rows.Add(new Gstr2bReconciliationRowDto
                {
                    Status = "MissingInBooks",
                    DocumentType = g.DocumentType,
                    SupplierGstin = g.SupplierGstin,
                    SupplierName = g.SupplierName,
                    InvoiceNo = g.InvoiceNo,
                    Gstr2bInvoiceNo = g.InvoiceNo,
                    InvoiceDate = g.InvoiceDate,
                    BooksInvoiceId = null,
                    BooksTaxable = 0m,
                    BooksCgst = 0m,
                    BooksSgst = 0m,
                    BooksIgst = 0m,
                    BooksTotalTax = 0m,
                    Gstr2bTaxable = g.Taxable,
                    Gstr2bCgst = g.Cgst,
                    Gstr2bSgst = g.Sgst,
                    Gstr2bIgst = g.Igst,
                    Gstr2bTotalTax = g.TotalTax,
                    TaxableDifference = Round2(-g.Taxable),
                    TaxDifference = Round2(-g.TotalTax)
                });
            }

            decimal totalBooksTaxable = Round2(rows.Sum(r => r.BooksTaxable));
            decimal totalBooksItc = Round2(rows.Sum(r => r.BooksTotalTax));
            decimal total2bTaxable = Round2(rows.Sum(r => r.Gstr2bTaxable));
            decimal total2bItc = Round2(rows.Sum(r => r.Gstr2bTotalTax));
            decimal atRiskItc = Round2(
                rows.Where(r => r.Status == "MissingIn2B").Sum(r => r.BooksTotalTax) +
                rows.Where(r => r.Status == "AmountMismatch" && r.BooksTotalTax > r.Gstr2bTotalTax)
                    .Sum(r => r.BooksTotalTax - r.Gstr2bTotalTax));

            return new Gstr2bReconciliationDto
            {
                Year = year,
                Month = month,
                MatchedCount = rows.Count(r => r.Status == "Matched"),
                AmountMismatchCount = rows.Count(r => r.Status == "AmountMismatch"),
                MissingIn2BCount = rows.Count(r => r.Status == "MissingIn2B"),
                MissingInBooksCount = rows.Count(r => r.Status == "MissingInBooks"),
                TotalBooksTaxable = totalBooksTaxable,
                TotalBooksItc = totalBooksItc,
                TotalGstr2bTaxable = total2bTaxable,
                TotalGstr2bItc = total2bItc,
                AtRiskItc = atRiskItc,
                Rows = rows
            };
        }

        public async Task<GstExportFileDto> ExportGstr2bReconciliationExcelAsync(int companyId, int year, int month, string gstr2bJson)
        {
            var recon = await ReconcileGstr2bAsync(companyId, year, month, gstr2bJson);

            using var workbook = new XLWorkbook();

            // 1. Summary Sheet
            var wsSummary = workbook.Worksheets.Add("Summary");
            wsSummary.Cell(1, 1).Value = "GSTR-2B Reconciliation Summary";
            wsSummary.Cell(1, 1).Style.Font.Bold = true;
            wsSummary.Cell(1, 1).Style.Font.FontSize = 14;

            WriteHeaderRow(wsSummary, 3, new[] { "Metric", "Value" });
            var summaryRows = new (string Label, object Value, bool IsCurrency)[]
            {
                ("Period", $"{year}-{month:00}", false),
                ("Matched Count", recon.MatchedCount, false),
                ("Mismatch Count", recon.AmountMismatchCount, false),
                ("Missing in 2B Count", recon.MissingIn2BCount, false),
                ("Missing in Books Count", recon.MissingInBooksCount, false),
                ("Total Books Taxable", recon.TotalBooksTaxable, true),
                ("Total Books ITC", recon.TotalBooksItc, true),
                ("Total 2B Taxable", recon.TotalGstr2bTaxable, true),
                ("Total 2B ITC", recon.TotalGstr2bItc, true),
                ("At-Risk ITC", recon.AtRiskItc, true)
            };

            for (int i = 0; i < summaryRows.Length; i++)
            {
                int rowNum = 4 + i;
                wsSummary.Cell(rowNum, 1).Value = summaryRows[i].Label;
                var valCell = wsSummary.Cell(rowNum, 2);
                switch (summaryRows[i].Value)
                {
                    case int intVal:
                        valCell.Value = intVal;
                        break;
                    case decimal decVal:
                        valCell.Value = Round2(decVal);
                        if (summaryRows[i].IsCurrency)
                            valCell.Style.NumberFormat.Format = "#,##0.00";
                        break;
                    default:
                        valCell.Value = summaryRows[i].Value?.ToString() ?? string.Empty;
                        break;
                }
            }
            wsSummary.Columns().AdjustToContents();

            // 2. All Rows Sheet
            var wsAll = workbook.Worksheets.Add("All Rows");
            PopulateReconciliationRowsSheet(wsAll, recon.Rows);

            // 3. Action Required Sheet
            var actionRows = recon.Rows
                .Where(r => r.Status == "AmountMismatch" || r.Status == "MissingIn2B" || r.Status == "MissingInBooks")
                .ToList();
            var wsAction = workbook.Worksheets.Add("Action Required");
            PopulateReconciliationRowsSheet(wsAction, actionRows);

            using var ms = new MemoryStream();
            workbook.SaveAs(ms);

            return new GstExportFileDto
            {
                Content = ms.ToArray(),
                ContentType = "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet",
                FileName = $"GSTR2B_Recon_{year}_{month:00}.xlsx"
            };
        }

        private static void PopulateReconciliationRowsSheet(IXLWorksheet ws, IReadOnlyList<Gstr2bReconciliationRowDto> rows)
        {
            WriteHeaderRow(ws, 1, new[]
            {
                "Status",
                "Doc Type",
                "Supplier GSTIN",
                "Supplier Name",
                "Books Inv No",
                "2B Inv No",
                "Date",
                "Books Taxable",
                "Books Tax",
                "2B Taxable",
                "2B Tax",
                "Tax Diff",
                "IMS Action",
                "Match Note"
            });

            int r = 2;
            foreach (var item in rows)
            {
                ws.Cell(r, 1).Value = item.Status;
                ws.Cell(r, 2).Value = item.DocumentType;
                ws.Cell(r, 3).Value = item.SupplierGstin;
                ws.Cell(r, 4).Value = item.SupplierName;
                ws.Cell(r, 5).Value = item.BooksInvoiceId.HasValue ? item.InvoiceNo : string.Empty;
                ws.Cell(r, 6).Value = item.Gstr2bInvoiceNo ?? string.Empty;
                ws.Cell(r, 7).Value = item.InvoiceDate ?? string.Empty;
                ws.Cell(r, 8).Value = Round2(item.BooksTaxable);
                ws.Cell(r, 9).Value = Round2(item.BooksTotalTax);
                ws.Cell(r, 10).Value = Round2(item.Gstr2bTaxable);
                ws.Cell(r, 11).Value = Round2(item.Gstr2bTotalTax);
                ws.Cell(r, 12).Value = Round2(item.TaxDifference);
                ws.Cell(r, 13).Value = item.ImsAction;
                ws.Cell(r, 14).Value = item.MatchNote ?? string.Empty;
                r++;
            }

            if (r > 2)
                ws.Range(2, 8, r - 1, 12).Style.NumberFormat.Format = "#,##0.00";
            ws.Columns().AdjustToContents();
        }

        private static Gstr2bReconciliationRowDto BuildMatchedRow(
            BookReconItem b,
            Gstr2bEntry g,
            string status,
            decimal taxableDiff,
            decimal taxDiff,
            string? matchNote)
        {
            return new Gstr2bReconciliationRowDto
            {
                Status = status,
                DocumentType = b.DocumentType,
                SupplierGstin = b.Gstin,
                SupplierName = !string.IsNullOrWhiteSpace(b.SupplierName) ? b.SupplierName : g.SupplierName,
                InvoiceNo = b.DisplayNo,
                Gstr2bInvoiceNo = g.InvoiceNo,
                InvoiceDate = b.Invoice.InvoiceDate.ToString("yyyy-MM-dd"),
                BooksInvoiceId = b.Invoice.Id,
                BooksTaxable = b.Taxable,
                BooksCgst = b.Cgst,
                BooksSgst = b.Sgst,
                BooksIgst = b.Igst,
                BooksTotalTax = b.TotalTax,
                Gstr2bTaxable = g.Taxable,
                Gstr2bCgst = g.Cgst,
                Gstr2bSgst = g.Sgst,
                Gstr2bIgst = g.Igst,
                Gstr2bTotalTax = g.TotalTax,
                TaxableDifference = taxableDiff,
                TaxDifference = taxDiff,
                ImsAction = b.Invoice.ImsAction ?? "Pending",
                MatchNote = matchNote
            };
        }

        internal static string NormalizeInvoiceNo(string? raw)
        {
            if (string.IsNullOrWhiteSpace(raw)) return string.Empty;
            var upper = raw.Trim().ToUpperInvariant();
            var matches = Regex.Matches(upper, @"[A-Z]+|[0-9]+");
            if (matches.Count == 0) return string.Empty;

            var parts = new List<string>(matches.Count);
            foreach (Match m in matches)
            {
                var token = m.Value;
                if (char.IsDigit(token[0]))
                {
                    var trimmed = token.TrimStart('0');
                    parts.Add(trimmed.Length == 0 ? "0" : trimmed);
                }
                else
                {
                    parts.Add(token);
                }
            }
            return string.Join("-", parts);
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

        private static bool TryParseGstr2bDate(string? rawDate, out DateTime parsed)
        {
            parsed = default;
            if (string.IsNullOrWhiteSpace(rawDate)) return false;

            string trimmed = rawDate.Trim();
            string[] formats = { "dd-MM-yyyy", "yyyy-MM-dd", "dd/MM/yyyy", "MM/dd/yyyy" };
            if (DateTime.TryParseExact(trimmed, formats, CultureInfo.InvariantCulture, DateTimeStyles.None, out parsed))
                return true;

            return DateTime.TryParse(trimmed, CultureInfo.InvariantCulture, DateTimeStyles.None, out parsed);
        }

        private sealed record BookReconItem(
            Domain.Sales.Invoice Invoice,
            string DocumentType,
            string Gstin,
            string SupplierName,
            string DisplayNo,
            List<string> CandidateKeys,
            decimal Taxable,
            decimal Cgst,
            decimal Sgst,
            decimal Igst,
            decimal TotalTax);

        private sealed record Gstr2bEntry(
            string DocumentType,
            string SupplierGstin,
            string SupplierName,
            string InvoiceNo,
            string NormalizedInvoiceNo,
            string? InvoiceDate,
            decimal Taxable,
            decimal Cgst,
            decimal Sgst,
            decimal Igst,
            decimal TotalTax);

        private static List<Gstr2bEntry> ParseGstr2bEntries(string gstr2bJson)
        {
            JsonDocument doc;
            try
            {
                doc = JsonDocument.Parse(gstr2bJson);
            }
            catch (JsonException ex)
            {
                throw new ArgumentException($"Invalid GSTR-2B JSON format: {ex.Message}", nameof(gstr2bJson));
            }

            using (doc)
            {
                var root = doc.RootElement;
                if (root.ValueKind != JsonValueKind.Object)
                    throw new ArgumentException("GSTR-2B JSON root must be a JSON object.", nameof(gstr2bJson));

                var entries = new List<Gstr2bEntry>();

                if (TryFindSectionArray(root, "b2b", out var b2bArray))
                    ParseB2bArray(b2bArray, entries);

                if (TryFindSectionArray(root, "cdnr", out var cdnrArray))
                    ParseCdnrArray(cdnrArray, entries);

                return entries;
            }
        }

        private static bool TryFindSectionArray(JsonElement root, string sectionName, out JsonElement sectionArray)
        {
            sectionArray = default;

            if (TryGetPropertyCI(root, "data", out var dataEl) && dataEl.ValueKind == JsonValueKind.Object)
            {
                if (TryGetPropertyCI(dataEl, "docdata", out var docDataEl) && docDataEl.ValueKind == JsonValueKind.Object &&
                    TryGetPropertyCI(docDataEl, sectionName, out sectionArray) && sectionArray.ValueKind == JsonValueKind.Array)
                {
                    return true;
                }
                if (TryGetPropertyCI(dataEl, sectionName, out sectionArray) && sectionArray.ValueKind == JsonValueKind.Array)
                {
                    return true;
                }
            }

            if (TryGetPropertyCI(root, "docdata", out var topDocData) && topDocData.ValueKind == JsonValueKind.Object &&
                TryGetPropertyCI(topDocData, sectionName, out sectionArray) && sectionArray.ValueKind == JsonValueKind.Array)
            {
                return true;
            }

            if (TryGetPropertyCI(root, sectionName, out sectionArray) && sectionArray.ValueKind == JsonValueKind.Array)
            {
                return true;
            }

            return false;
        }

        private static void ParseB2bArray(JsonElement b2bArray, List<Gstr2bEntry> entries)
        {
            foreach (var supplierEl in b2bArray.EnumerateArray())
            {
                if (supplierEl.ValueKind != JsonValueKind.Object) continue;
                string ctin = NormalizeGstin(GetStringCI(supplierEl, "ctin"));
                string trdnm = GetStringCI(supplierEl, "trdnm");

                if (!TryGetPropertyCI(supplierEl, "inv", out var invArray) || invArray.ValueKind != JsonValueKind.Array)
                    continue;

                foreach (var invEl in invArray.EnumerateArray())
                {
                    if (invEl.ValueKind != JsonValueKind.Object) continue;
                    string inum = GetStringCI(invEl, "inum").Trim();
                    string dt = GetStringCI(invEl, "dt").Trim();

                    var (txval, cgst, sgst, igst) = ExtractTaxAmounts(invEl);
                    decimal totalTax = Round2(cgst + sgst + igst);

                    entries.Add(new Gstr2bEntry(
                        "B2B",
                        ctin,
                        trdnm,
                        inum,
                        NormalizeInvoiceNo(inum),
                        string.IsNullOrWhiteSpace(dt) ? null : dt,
                        txval,
                        cgst,
                        sgst,
                        igst,
                        totalTax));
                }
            }
        }

        private static void ParseCdnrArray(JsonElement cdnrArray, List<Gstr2bEntry> entries)
        {
            foreach (var supplierEl in cdnrArray.EnumerateArray())
            {
                if (supplierEl.ValueKind != JsonValueKind.Object) continue;
                string ctin = NormalizeGstin(GetStringCI(supplierEl, "ctin"));
                string trdnm = GetStringCI(supplierEl, "trdnm");

                if (!TryGetPropertyCI(supplierEl, "nt", out var ntArray) || ntArray.ValueKind != JsonValueKind.Array)
                    continue;

                foreach (var ntEl in ntArray.EnumerateArray())
                {
                    if (ntEl.ValueKind != JsonValueKind.Object) continue;
                    string ntnum = GetStringCI(ntEl, "ntnum").Trim();
                    string dt = GetStringCI(ntEl, "dt").Trim();
                    string ntty = GetStringCI(ntEl, "ntty").Trim();
                    decimal sign = string.Equals(ntty, "C", StringComparison.OrdinalIgnoreCase) ? -1m : 1m;

                    var (txval, cgst, sgst, igst) = ExtractTaxAmounts(ntEl);
                    txval = Round2(txval * sign);
                    cgst = Round2(cgst * sign);
                    sgst = Round2(sgst * sign);
                    igst = Round2(igst * sign);
                    decimal totalTax = Round2(cgst + sgst + igst);

                    entries.Add(new Gstr2bEntry(
                        "CDNR",
                        ctin,
                        trdnm,
                        ntnum,
                        NormalizeInvoiceNo(ntnum),
                        string.IsNullOrWhiteSpace(dt) ? null : dt,
                        txval,
                        cgst,
                        sgst,
                        igst,
                        totalTax));
                }
            }
        }

        private static (decimal Txval, decimal Cgst, decimal Sgst, decimal Igst) ExtractTaxAmounts(JsonElement docEl)
        {
            decimal txval = GetDecimalCI(docEl, "txval");
            decimal cgst = GetDecimalCI(docEl, "cgst");
            decimal sgst = GetDecimalCI(docEl, "sgst");
            decimal igst = GetDecimalCI(docEl, "igst");

            // Support nested items array fallback if header tax fields are absent
            if (txval == 0m && cgst == 0m && sgst == 0m && igst == 0m &&
                (TryGetPropertyCI(docEl, "items", out var itemsEl) || TryGetPropertyCI(docEl, "itms", out itemsEl)) &&
                itemsEl.ValueKind == JsonValueKind.Array)
            {
                foreach (var itemEl in itemsEl.EnumerateArray())
                {
                    if (itemEl.ValueKind != JsonValueKind.Object) continue;
                    var detEl = TryGetPropertyCI(itemEl, "itm_det", out var d) && d.ValueKind == JsonValueKind.Object ? d : itemEl;
                    txval += GetDecimalCI(detEl, "txval");
                    cgst += GetDecimalCI(detEl, "cgst") + GetDecimalCI(detEl, "camt");
                    sgst += GetDecimalCI(detEl, "sgst") + GetDecimalCI(detEl, "samt");
                    igst += GetDecimalCI(detEl, "igst") + GetDecimalCI(detEl, "iamt");
                }
            }

            return (Round2(txval), Round2(cgst), Round2(sgst), Round2(igst));
        }

        private static bool TryGetPropertyCI(JsonElement obj, string name, out JsonElement value)
        {
            if (obj.ValueKind == JsonValueKind.Object)
            {
                if (obj.TryGetProperty(name, out value)) return true;
                foreach (var prop in obj.EnumerateObject())
                {
                    if (string.Equals(prop.Name, name, StringComparison.OrdinalIgnoreCase))
                    {
                        value = prop.Value;
                        return true;
                    }
                }
            }
            value = default;
            return false;
        }

        private static string GetStringCI(JsonElement obj, string name)
        {
            if (!TryGetPropertyCI(obj, name, out var el)) return string.Empty;
            return el.ValueKind == JsonValueKind.String ? (el.GetString() ?? string.Empty) : el.ToString();
        }

        private static decimal GetDecimalCI(JsonElement obj, string name)
        {
            if (!TryGetPropertyCI(obj, name, out var el)) return 0m;
            if (el.ValueKind == JsonValueKind.Number && el.TryGetDecimal(out var num)) return num;
            if (el.ValueKind == JsonValueKind.String && decimal.TryParse(el.GetString(), out var parsed)) return parsed;
            return 0m;
        }
    }
}
