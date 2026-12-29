using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;
using CheckBook.Application.Masters.DTOs;
using UglyToad.PdfPig;
using UglyToad.PdfPig.Content;

namespace CheckBook.Infrastructure.Masters.Services
{
    public static class StructuredBillPdfParser
    {
        private static readonly Regex MultiSpaceRegex = new(@"\s{2,}", RegexOptions.Compiled);
        private static readonly Regex BillNoRegex = new(@"(?:Bill|Invoice)\s*No\.?\s*:?\s*([A-Za-z0-9/\-_]+)", RegexOptions.IgnoreCase | RegexOptions.Compiled);
        private static readonly Regex DateRegex = new(@"Date\s*:?\s*(\d{1,2}[\/\-]\d{1,2}[\/\-]\d{2,4})", RegexOptions.IgnoreCase | RegexOptions.Compiled);
        private static readonly Regex SrLineRegex = new(@"^\s*(\d{1,4})\s+(.+)$", RegexOptions.Compiled);
        private static readonly Regex HsnRegex = new(@"^\d{4,8}$", RegexOptions.Compiled);
        private static readonly HashSet<string> KnownUnits = new(StringComparer.OrdinalIgnoreCase)
        {
            "PCS", "PC", "NOS", "NO", "BOX", "BOXES", "KG", "KGS", "LTR", "LTRS",
            "TIN", "TINS", "BAG", "BAGS", "PKT", "PKTS", "UNIT", "UNITS", "BTL", "BTLS", "CASE", "CASES"
        };

        public static List<PurchaseBillImportDto> Parse(byte[] pdfBytes, string? ownCompanyName = null)
        {
            if (pdfBytes == null || pdfBytes.Length == 0)
                return new List<PurchaseBillImportDto>();

            var mergedBills = new Dictionary<string, PurchaseBillImportDto>(StringComparer.OrdinalIgnoreCase);
            var orderedKeys = new List<string>();

            using var document = PdfDocument.Open(pdfBytes);
            string? lastSupplier = null;
            string? lastBillNo = null;
            DateTime lastBillDate = DateTime.UtcNow.Date;

            foreach (var page in document.GetPages())
            {
                var lines = ExtractVisualLines(page);
                if (lines.Count == 0) continue;

                var (supplier, billNo, billDate, pageGrandTotal) = ExtractPageHeaderAndTotal(lines, ownCompanyName);

                supplier = string.IsNullOrWhiteSpace(supplier) ? (lastSupplier ?? "Unknown Supplier") : supplier;
                billNo = string.IsNullOrWhiteSpace(billNo) ? (lastBillNo ?? $"PDF-{page.Number}") : billNo;
                var effectiveDate = billDate ?? lastBillDate;

                lastSupplier = supplier;
                lastBillNo = billNo;
                lastBillDate = effectiveDate;

                var items = ExtractPageItems(lines);

                var key = $"{NormalizeKey(supplier)}|{NormalizeKey(billNo)}|{effectiveDate:yyyy-MM-dd}";
                if (!mergedBills.TryGetValue(key, out var bill))
                {
                    bill = new PurchaseBillImportDto
                    {
                        SupplierName = CollapseSpaces(supplier),
                        BillNo = billNo.Trim(),
                        BillDate = effectiveDate,
                        GrandTotal = pageGrandTotal
                    };
                    mergedBills[key] = bill;
                    orderedKeys.Add(key);
                }
                else if (pageGrandTotal > 0m)
                {
                    bill.GrandTotal = pageGrandTotal;
                }

                bill.Items.AddRange(items);
            }

            var result = new List<PurchaseBillImportDto>(orderedKeys.Count);
            foreach (var key in orderedKeys)
            {
                var b = mergedBills[key];
                if (b.GrandTotal <= 0m && b.Items.Count > 0)
                {
                    b.GrandTotal = b.Items.Sum(i => i.NetAmount);
                }
                result.Add(b);
            }

            return result;
        }

        private sealed record VisualLine(string Text, IReadOnlyList<Word> Words);

        private static List<VisualLine> ExtractVisualLines(Page page)
        {
            var words = page.GetWords().ToList();
            if (words.Count == 0) return new List<VisualLine>();

            // Sort top-to-bottom (descending Bottom), then left-to-right (ascending Left)
            var sorted = words
                .OrderByDescending(w => w.BoundingBox.Bottom)
                .ThenBy(w => w.BoundingBox.Left)
                .ToList();

            var lineGroups = new List<(double Y, List<Word> Words)>();
            foreach (var w in sorted)
            {
                var y = w.BoundingBox.Bottom;
                var matched = false;
                for (int i = lineGroups.Count - 1; i >= 0 && i >= lineGroups.Count - 5; i--)
                {
                    if (Math.Abs(lineGroups[i].Y - y) <= 3.0)
                    {
                        lineGroups[i].Words.Add(w);
                        matched = true;
                        break;
                    }
                }
                if (!matched)
                {
                    lineGroups.Add((y, new List<Word> { w }));
                }
            }

            var result = new List<VisualLine>(lineGroups.Count);
            foreach (var grp in lineGroups.OrderByDescending(g => g.Y))
            {
                var orderedWords = grp.Words.OrderBy(w => w.BoundingBox.Left).ToList();
                var text = CollapseSpaces(string.Join(" ", orderedWords.Select(w => w.Text)));
                if (!string.IsNullOrWhiteSpace(text))
                    result.Add(new VisualLine(text, orderedWords));
            }
            return result;
        }

        private static (string? Supplier, string? BillNo, DateTime? BillDate, decimal GrandTotal) ExtractPageHeaderAndTotal(List<VisualLine> lines, string? ownCompanyName = null)
        {
            return ExtractPageHeaderAndTotalFromText(lines.Select(l => l.Text).ToList(), ownCompanyName);
        }

        public static (string? Supplier, string? BillNo, DateTime? BillDate, decimal GrandTotal) ExtractPageHeaderAndTotalFromText(IReadOnlyList<string> lines, string? ownCompanyName = null)
        {
            string? supplier = null;
            string? billNo = null;
            DateTime? billDate = null;
            decimal grandTotal = 0m;

            for (int i = 0; i < lines.Count; i++)
            {
                var line = lines[i];

                if (billNo == null)
                {
                    var mBill = BillNoRegex.Match(line);
                    if (mBill.Success)
                        billNo = mBill.Groups[1].Value.Trim();
                }

                if (billDate == null)
                {
                    var mDate = DateRegex.Match(line);
                    if (mDate.Success && TryParseIndianDate(mDate.Groups[1].Value, out var dt))
                        billDate = dt;
                }

                if (supplier == null && line.Contains("M/s", StringComparison.OrdinalIgnoreCase))
                {
                    var idx = line.IndexOf("M/s", StringComparison.OrdinalIgnoreCase);
                    var after = CleanPartyName(line[idx..], stripMs: true);

                    string? candidate = !string.IsNullOrWhiteSpace(after) ? after : null;
                    if (candidate == null && i > 0)
                    {
                        var prev = CleanPartyName(lines[i - 1], stripMs: false);
                        if (!string.IsNullOrWhiteSpace(prev) && !prev.Contains("INVOICE", StringComparison.OrdinalIgnoreCase))
                            candidate = prev;
                    }

                    if (!string.IsNullOrWhiteSpace(candidate))
                    {
                        if (MatchesOwnCompany(candidate, ownCompanyName))
                        {
                            supplier = ExtractTopHeaderSupplier(lines, ownCompanyName);
                        }
                        else
                        {
                            supplier = candidate;
                        }
                    }
                }

                if (line.Contains("Grand Total", StringComparison.OrdinalIgnoreCase) ||
                    line.Contains("Bill Amount", StringComparison.OrdinalIgnoreCase))
                {
                    var lastNum = ExtractLastDecimal(line);
                    if (lastNum > 0m)
                        grandTotal = lastNum;
                }
            }

            supplier ??= ExtractTopHeaderSupplier(lines, ownCompanyName);

            return (supplier, billNo, billDate, grandTotal);
        }

        private static string CleanPartyName(string raw, bool stripMs)
        {
            var s = raw.Trim();
            if (stripMs)
                s = Regex.Replace(s, @"^M/s\.?\s*:?\s*", "", RegexOptions.IgnoreCase).Trim();
            s = Regex.Replace(s, @"\b(?:Bill|Invoice)\s*No\.?.*$", "", RegexOptions.IgnoreCase).Trim();
            s = Regex.Replace(s, @"\bDate\s*:.*$", "", RegexOptions.IgnoreCase).Trim();
            return s;
        }

        private static bool MatchesOwnCompany(string candidate, string? ownCompanyName)
        {
            if (string.IsNullOrWhiteSpace(ownCompanyName) || string.IsNullOrWhiteSpace(candidate))
                return false;
            var a = Regex.Replace(candidate.ToLowerInvariant(), @"[^a-z0-9]", "");
            var b = Regex.Replace(ownCompanyName.ToLowerInvariant(), @"[^a-z0-9]", "");
            return a.Length >= 4 && b.Length >= 4 && (a.Contains(b) || b.Contains(a));
        }

        private static string? ExtractTopHeaderSupplier(IReadOnlyList<string> lines, string? ownCompanyName)
        {
            int limit = Math.Min(lines.Count, 10);
            for (int i = 0; i < limit; i++)
            {
                var cleaned = CleanPartyName(lines[i], stripMs: false);
                if (string.IsNullOrWhiteSpace(cleaned) || cleaned.Length < 3) continue;
                var upper = cleaned.ToUpperInvariant();
                if (upper == "TAX INVOICE" || upper == "INVOICE" || upper == "BILL OF SUPPLY" ||
                    upper == "CASH MEMO" || upper.StartsWith("ORIGINAL FOR") ||
                    upper.StartsWith("GSTIN") || upper.StartsWith("PAN") ||
                    upper.StartsWith("M/S") || upper.StartsWith("BILL TO") ||
                    upper.StartsWith("SHIP TO") || upper.StartsWith("PHONE") ||
                    upper.StartsWith("MOB") || upper.StartsWith("EMAIL") ||
                    upper.StartsWith("PRODUCT") || upper.StartsWith("PARTICULARS") ||
                    upper.StartsWith("SR") || upper.StartsWith("DATE"))
                    continue;
                if (MatchesOwnCompany(cleaned, ownCompanyName))
                    continue;
                return cleaned;
            }
            return null;
        }

        private static List<PurchaseBillImportItemDto> ExtractPageItems(List<VisualLine> lines)
        {
            var items = new List<PurchaseBillImportItemDto>();
            bool inTable = false;

            foreach (var vLine in lines)
            {
                var line = vLine.Text;
                if (!inTable)
                {
                    if ((line.Contains("Product", StringComparison.OrdinalIgnoreCase) ||
                         line.Contains("Particulars", StringComparison.OrdinalIgnoreCase) ||
                         line.Contains("Item", StringComparison.OrdinalIgnoreCase)) &&
                        (line.Contains("Qty", StringComparison.OrdinalIgnoreCase) ||
                         line.Contains("Rate", StringComparison.OrdinalIgnoreCase)))
                    {
                        inTable = true;
                    }
                    continue;
                }

                if (line.Contains("B/F ==>", StringComparison.OrdinalIgnoreCase) ||
                    line.Contains("C/F ==>", StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                if (line.StartsWith("Total", StringComparison.OrdinalIgnoreCase) ||
                    line.StartsWith("Grand Total", StringComparison.OrdinalIgnoreCase) ||
                    line.StartsWith("Bill Amount", StringComparison.OrdinalIgnoreCase) ||
                    (line.Contains("Total", StringComparison.OrdinalIgnoreCase) &&
                     line.Contains("GSTIN", StringComparison.OrdinalIgnoreCase)))
                {
                    break;
                }

                var mSr = SrLineRegex.Match(line);
                if (!mSr.Success)
                {
                    if (items.Count > 0 && IsWrappedContinuationLine(line))
                    {
                        items[^1].ProductName = CollapseSpaces($"{items[^1].ProductName} {line}");
                    }
                    continue;
                }

                // Words are already ordered in strict left-to-right X-coordinate order.
                var tokens = vLine.Words
                    .SelectMany(w => w.Text.Split(' ', StringSplitOptions.RemoveEmptyEntries))
                    .Where(t => t != "|")
                    .Skip(1) // Skip leading Sr number
                    .ToArray();

                var parsedItem = ParseItemTokens(tokens);
                if (parsedItem != null)
                    items.Add(parsedItem);
            }

            return items;
        }

        public static List<PurchaseBillImportItemDto> ExtractPageItemsFromText(IReadOnlyList<string> lines)
        {
            var items = new List<PurchaseBillImportItemDto>();
            bool inTable = false;

            foreach (var line in lines)
            {
                if (!inTable)
                {
                    if ((line.Contains("Product", StringComparison.OrdinalIgnoreCase) ||
                         line.Contains("Particulars", StringComparison.OrdinalIgnoreCase) ||
                         line.Contains("Item", StringComparison.OrdinalIgnoreCase)) &&
                        (line.Contains("Qty", StringComparison.OrdinalIgnoreCase) ||
                         line.Contains("Rate", StringComparison.OrdinalIgnoreCase)))
                    {
                        inTable = true;
                    }
                    continue;
                }

                if (line.Contains("B/F ==>", StringComparison.OrdinalIgnoreCase) ||
                    line.Contains("C/F ==>", StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                if (line.StartsWith("Total", StringComparison.OrdinalIgnoreCase) ||
                    line.StartsWith("Grand Total", StringComparison.OrdinalIgnoreCase) ||
                    line.StartsWith("Bill Amount", StringComparison.OrdinalIgnoreCase) ||
                    (line.Contains("Total", StringComparison.OrdinalIgnoreCase) &&
                     line.Contains("GSTIN", StringComparison.OrdinalIgnoreCase)))
                {
                    break;
                }

                var mSr = SrLineRegex.Match(line);
                if (!mSr.Success)
                {
                    if (items.Count > 0 && IsWrappedContinuationLine(line))
                    {
                        items[^1].ProductName = CollapseSpaces($"{items[^1].ProductName} {line}");
                    }
                    continue;
                }

                var tokens = line
                    .Split(' ', StringSplitOptions.RemoveEmptyEntries)
                    .Where(t => t != "|")
                    .Skip(1)
                    .ToArray();

                var parsedItem = ParseItemTokens(tokens);
                if (parsedItem != null)
                    items.Add(parsedItem);
            }

            return items;
        }

        public static bool IsWrappedContinuationLine(string line)
        {
            if (string.IsNullOrWhiteSpace(line)) return false;
            var trimmed = line.Trim();
            if (!trimmed.Any(char.IsLetter)) return false;
            var tokens = trimmed.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            if (tokens.Length == 0) return false;
            var lastClean = tokens[^1].Replace(",", "").Replace("%", "").Trim();
            if (decimal.TryParse(lastClean, NumberStyles.Any, CultureInfo.InvariantCulture, out _))
                return false;
            return true;
        }

        private static PurchaseBillImportItemDto? ParseItemTokens(string[] tokens)
        {
            if (tokens.Length < 3) return null;

            // Collect trailing numeric tokens in strict left-to-right X-coordinate order
            var trailingNums = new List<decimal>();
            int firstNumIdx = tokens.Length;
            for (int i = tokens.Length - 1; i >= 1; i--)
            {
                var clean = tokens[i].Replace(",", "").Replace("%", "").Trim();
                if (decimal.TryParse(clean, NumberStyles.Any, CultureInfo.InvariantCulture, out var val))
                {
                    trailingNums.Insert(0, val);
                    firstNumIdx = i;
                }
                else
                {
                    break;
                }
            }

            if (trailingNums.Count < 2 || firstNumIdx <= 0)
                return null;

            string hsn = string.Empty;
            int nameEndIdx = firstNumIdx;

            // Check optional Unit or HSN right before numeric columns
            if (nameEndIdx > 1 && KnownUnits.Contains(tokens[nameEndIdx - 1]))
            {
                nameEndIdx--;
            }
            if (nameEndIdx > 1 && HsnRegex.IsMatch(tokens[nameEndIdx - 1]))
            {
                hsn = tokens[nameEndIdx - 1];
                nameEndIdx--;
            }

            if (nameEndIdx <= 0) return null;
            var productName = string.Join(" ", tokens.Take(nameEndIdx));
            if (string.IsNullOrWhiteSpace(productName)) return null;

            static bool ApproxEqual(decimal a, decimal b)
                => Math.Abs(a - b) <= Math.Max(1.0m, b * 0.01m);

            decimal qty = 0m, rate = 0m, gst = 0m, net = 0m;
            int n = trailingNums.Count;

            // Strict left-to-right column mapping with math verification guard:
            // - Typical 4-number Debit Memo / non-GST row: [Qty, Rate, TaxableAmount, NetAmount]
            // - Typical 6-number GST row: [Qty, Rate, TaxableAmount, GstPercent, TaxAmount, NetAmount]
            if (n >= 4 && ApproxEqual(trailingNums[0] * trailingNums[1], trailingNums[2]))
            {
                qty = trailingNums[0];
                rate = trailingNums[1];
                var taxableAmount = trailingNums[2];
                net = trailingNums[^1];

                if (n >= 6 && trailingNums[3] >= 0m && trailingNums[3] <= 28m)
                {
                    gst = trailingNums[3];
                }
                else if (n == 5 && trailingNums[3] >= 0m && trailingNums[3] <= 28m)
                {
                    gst = trailingNums[3];
                }
                else
                {
                    gst = 0m;
                    if (net <= 0m)
                        net = taxableAmount;
                }
            }
            else if (n >= 3 && ApproxEqual(trailingNums[0] * trailingNums[1], trailingNums[^1]))
            {
                qty = trailingNums[0];
                rate = trailingNums[1];
                gst = 0m;
                net = trailingNums[^1];
            }
            else if (n >= 6 && trailingNums[^3] >= 0m && trailingNums[^3] <= 28m)
            {
                qty = trailingNums[^6];
                rate = trailingNums[^5];
                gst = trailingNums[^3];
                net = trailingNums[^1];
            }
            else if (n >= 5 && trailingNums[^2] >= 0m && trailingNums[^2] <= 28m)
            {
                qty = trailingNums[^5];
                rate = trailingNums[^4];
                gst = trailingNums[^2];
                net = trailingNums[^1];
            }
            else if (n >= 3)
            {
                qty = trailingNums[^3];
                rate = trailingNums[^2];
                gst = 0m;
                net = trailingNums[^1];
            }
            else // n == 2
            {
                qty = trailingNums[0];
                rate = trailingNums[1];
                gst = 0m;
                net = qty * rate;
            }

            if (qty <= 0m) return null;

            return new PurchaseBillImportItemDto
            {
                ProductName = CollapseSpaces(productName),
                HsnCode = hsn,
                Quantity = qty,
                FreeQuantity = 0m,
                Rate = rate,
                Discount = 0m,
                GstPercent = gst,
                NetAmount = net > 0m ? net : qty * rate
            };
        }

        private static decimal ExtractLastDecimal(string line)
        {
            var tokens = line.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            for (int i = tokens.Length - 1; i >= 0; i--)
            {
                var clean = tokens[i].Replace(",", "").Replace("₹", "").Trim();
                if (decimal.TryParse(clean, NumberStyles.Any, CultureInfo.InvariantCulture, out var val))
                    return val;
            }
            return 0m;
        }

        private static bool TryParseIndianDate(string raw, out DateTime dateUtc)
        {
            var formats = new[] { "dd/MM/yyyy", "d/M/yyyy", "dd-MM-yyyy", "d-M-yyyy", "dd/MM/yy", "dd-MM-yy" };
            if (DateTime.TryParseExact(raw.Trim(), formats, CultureInfo.InvariantCulture, DateTimeStyles.None, out var dt))
            {
                dateUtc = DateTime.SpecifyKind(dt.Date, DateTimeKind.Utc);
                return true;
            }
            dateUtc = default;
            return false;
        }

        private static string CollapseSpaces(string input)
            => MultiSpaceRegex.Replace(input.Trim(), " ");

        private static string NormalizeKey(string input)
            => CollapseSpaces(input).ToUpperInvariant();
    }
}
