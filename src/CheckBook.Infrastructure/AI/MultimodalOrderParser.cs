using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.Extensions.Logging;

namespace CheckBook.Infrastructure.AI
{
    internal sealed record ExtractedOrderLine(
        string ProductHint,
        decimal Quantity,
        decimal? Rate = null,
        decimal? Discount = null,
        string? BatchNo = null,
        DateTime? ExpiryDateUtc = null);

    internal sealed record ExtractedOrderPayload(
        bool IsOrder,
        string? PartyHint,
        string? PartyGstin,
        string? BillNo,
        DateTime? BillDateUtc,
        string? Summary,
        List<ExtractedOrderLine> Items);

    internal static class MultimodalOrderParser
    {
        private static readonly Regex QtyBeforeProductRegex = new(
            @"(?:^|[,;\n])\s*(\d+(?:\.\d+)?)\s*(?:pcs|pc|nos|no|kg|kgs|ltr|ltrs|box|boxes|pkt|pkts|units|unit|x)?\s+([A-Za-z][A-Za-z0-9\s\-\.\(\)]{1,60}?)(?=\s*(?:[,;\n]|$))",
            RegexOptions.IgnoreCase | RegexOptions.Compiled);

        private static readonly Regex ProductBeforeQtyRegex = new(
            @"([A-Za-z][A-Za-z0-9\s\-\.\(\)]{1,60}?)\s*[-–xX:\*]\s*(\d+(?:\.\d+)?)\s*(?:pcs|pc|nos|no|kg|kgs|ltr|ltrs|box|boxes|pkt|pkts|units|unit)?(?=\s*(?:[,;\n]|$))",
            RegexOptions.IgnoreCase | RegexOptions.Compiled);

        public static string NormalizeLast10Digits(string? phone)
        {
            if (string.IsNullOrWhiteSpace(phone)) return string.Empty;
            var digits = new string(phone.Where(char.IsDigit).ToArray());
            if (digits.Length >= 10) return digits[^10..];
            return digits;
        }

        public static string ComputeBytesSha256Hex(byte[] bytes, string? suffix = null)
        {
            using var sha = SHA256.Create();
            sha.TransformBlock(bytes, 0, bytes.Length, null, 0);
            if (!string.IsNullOrEmpty(suffix))
            {
                var suffixBytes = Encoding.UTF8.GetBytes($":{suffix}");
                sha.TransformFinalBlock(suffixBytes, 0, suffixBytes.Length);
            }
            else
            {
                sha.TransformFinalBlock(Array.Empty<byte>(), 0, 0);
            }
            return Convert.ToHexString(sha.Hash!).ToLowerInvariant();
        }

        public static string NormalizeMimeType(string? mimeType)
        {
            if (string.IsNullOrWhiteSpace(mimeType)) return string.Empty;
            var semi = mimeType.IndexOf(';');
            var clean = semi >= 0 ? mimeType[..semi] : mimeType;
            return clean.Trim().ToLowerInvariant();
        }

        public static ExtractedOrderPayload ParseOrderTextDeterministic(string rawText)
        {
            var items = new List<ExtractedOrderLine>();
            var lines = rawText.Split(new[] { '\r', '\n', ',', ';' }, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

            foreach (var line in lines)
            {
                var m1 = QtyBeforeProductRegex.Match(line);
                if (m1.Success && decimal.TryParse(m1.Groups[1].Value, NumberStyles.Number, CultureInfo.InvariantCulture, out var q1) && q1 > 0)
                {
                    items.Add(new ExtractedOrderLine(m1.Groups[2].Value.Trim(), q1));
                    continue;
                }

                var m2 = ProductBeforeQtyRegex.Match(line);
                if (m2.Success && decimal.TryParse(m2.Groups[2].Value, NumberStyles.Number, CultureInfo.InvariantCulture, out var q2) && q2 > 0)
                {
                    items.Add(new ExtractedOrderLine(m2.Groups[1].Value.Trim(), q2));
                }
            }

            return new ExtractedOrderPayload(
                IsOrder: items.Count > 0,
                PartyHint: null,
                PartyGstin: null,
                BillNo: null,
                BillDateUtc: null,
                Summary: items.Count > 0 ? $"Order text with {items.Count} item(s)" : "Unrecognized order text",
                Items: items);
        }

        public static string ExtractJsonPayload(string raw, bool allowArray = false)
        {
            var cleaned = raw.Trim();
            if (cleaned.StartsWith("```", StringComparison.Ordinal))
            {
                var firstNewline = cleaned.IndexOf('\n');
                if (firstNewline >= 0) cleaned = cleaned[(firstNewline + 1)..];
                if (cleaned.EndsWith("```", StringComparison.Ordinal)) cleaned = cleaned[..^3];
                cleaned = cleaned.Trim();
            }

            int objStart = cleaned.IndexOf('{');
            int arrStart = allowArray ? cleaned.IndexOf('[') : -1;

            if (allowArray && arrStart >= 0 && (objStart < 0 || arrStart < objStart))
            {
                int arrEnd = cleaned.LastIndexOf(']');
                if (arrEnd > arrStart)
                    return cleaned[arrStart..(arrEnd + 1)];
            }

            if (objStart >= 0)
            {
                int objEnd = cleaned.LastIndexOf('}');
                if (objEnd > objStart)
                    return cleaned[objStart..(objEnd + 1)];
            }

            return cleaned;
        }

        public static string SanitizePreview(string? raw, int maxLength = 160)
        {
            if (string.IsNullOrWhiteSpace(raw)) return string.Empty;
            var singleLine = raw.Replace('\r', ' ').Replace('\n', ' ').Trim();
            return singleLine.Length > maxLength
                ? singleLine[..maxLength] + "..."
                : singleLine;
        }

        public static ExtractedOrderPayload? TryParseAiOrderJson(string? json, ILogger? logger = null)
        {
            if (string.IsNullOrWhiteSpace(json)) return null;

            try
            {
                var cleaned = ExtractJsonPayload(json, allowArray: false);
                using var doc = JsonDocument.Parse(cleaned);
                var root = doc.RootElement;

                string? partyHint = GetStringProp(root, "partyHint") ?? GetStringProp(root, "supplierName") ?? GetStringProp(root, "partyName");
                string? partyGstin = GetStringProp(root, "supplierGstin") ?? GetStringProp(root, "gstin");
                string? billNo = GetStringProp(root, "billNo") ?? GetStringProp(root, "invoiceNo");
                string? summary = GetStringProp(root, "summary");

                DateTime? billDate = null;
                var billDateStr = GetStringProp(root, "billDate") ?? GetStringProp(root, "invoiceDate");
                if (!string.IsNullOrWhiteSpace(billDateStr) &&
                    DateTime.TryParse(billDateStr, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out var parsedDt))
                {
                    billDate = DateTime.SpecifyKind(parsedDt.Date, DateTimeKind.Utc);
                }

                const decimal MaxOrderQuantity = 1_000_000m;
                const decimal MaxMonetaryValue = 100_000_000m;

                var items = new List<ExtractedOrderLine>();
                if (root.TryGetProperty("items", out var itemsProp) && itemsProp.ValueKind == JsonValueKind.Array)
                {
                    foreach (var el in itemsProp.EnumerateArray())
                    {
                        var name = GetStringProp(el, "productHint") ?? GetStringProp(el, "productName") ?? GetStringProp(el, "name");
                        if (string.IsNullOrWhiteSpace(name)) continue;

                        decimal qty = 0;
                        if (el.TryGetProperty("quantity", out var qProp) && qProp.TryGetDecimal(out var qVal)) qty = qVal;
                        else if (el.TryGetProperty("qty", out var q2Prop) && q2Prop.TryGetDecimal(out var q2Val)) qty = q2Val;
                        if (qty <= 0 || qty > MaxOrderQuantity) continue;

                        decimal? rate = el.TryGetProperty("rate", out var rProp) && rProp.TryGetDecimal(out var rVal) && rVal >= 0 && rVal <= MaxMonetaryValue
                            ? rVal
                            : null;
                        decimal? discount = el.TryGetProperty("discount", out var dProp) && dProp.TryGetDecimal(out var dVal) && dVal >= 0 && dVal <= MaxMonetaryValue
                            ? dVal
                            : null;
                        if (discount.HasValue && rate.HasValue && discount.Value > qty * rate.Value)
                            discount = null;

                        string? batchNo = GetStringProp(el, "batchNo");

                        DateTime? expiry = null;
                        var expStr = GetStringProp(el, "expiryDate");
                        if (!string.IsNullOrWhiteSpace(expStr) &&
                            DateTime.TryParse(expStr, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out var expDt))
                        {
                            expiry = DateTime.SpecifyKind(expDt.Date, DateTimeKind.Utc);
                        }

                        items.Add(new ExtractedOrderLine(name.Trim(), qty, rate, discount, batchNo, expiry));
                    }
                }

                bool isOrder = root.TryGetProperty("isOrder", out var isOrdProp)
                    ? isOrdProp.ValueKind == JsonValueKind.True
                    : items.Count > 0;

                return new ExtractedOrderPayload(isOrder, partyHint, partyGstin, billNo, billDate, summary, items);
            }
            catch (Exception ex)
            {
                logger?.LogWarning(ex, "Failed to parse AI order JSON. Preview: {Preview}", SanitizePreview(json));
                return null;
            }
        }

        private static string? GetStringProp(JsonElement el, string name)
        {
            if (el.TryGetProperty(name, out var prop) && prop.ValueKind == JsonValueKind.String)
                return prop.GetString();
            return null;
        }
    }
}
