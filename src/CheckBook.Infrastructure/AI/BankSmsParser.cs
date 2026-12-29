using System;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;

namespace CheckBook.Infrastructure.AI
{
    public sealed record BankSmsParseResult(
        bool IsAmbiguous,
        string? AmbiguityReason,
        bool? IsCredit,
        decimal? Amount,
        string? ExternalReference,
        string? BankAccountHint,
        string? PartyHint,
        string? InstrumentType,
        DateTime? TransactionDateUtc,
        decimal ConfidenceScore);

    internal static class BankSmsParser
    {
        private static readonly (Regex Pattern, string Reason)[] SafetyFilters =
        {
            (new Regex(@"\b(self\s*transfer|own\s*account|between\s*your\s*accounts|transfer\s*to\s*self|self\s*a\/c)\b", RegexOptions.IgnoreCase | RegexOptions.Compiled), "Self-Account Transfer"),
            (new Regex(@"\b(reversal|reversed|chargeback|rev\/|auto[-\s]*rev)\b", RegexOptions.IgnoreCase | RegexOptions.Compiled), "Transaction Reversal"),
            (new Regex(@"\b(refund|refunded|cashback|cash\s*back)\b", RegexOptions.IgnoreCase | RegexOptions.Compiled), "Refund / Cashback"),
            (new Regex(@"\b(failed|declined|unsuccessful|bounced|dishonoured|dishonored|insufficient\s*funds|txn\s*failed)\b", RegexOptions.IgnoreCase | RegexOptions.Compiled), "Failed / Declined Transaction"),
            (new Regex(@"\b(bank\s*charges|sms\s*charges|annual\s*fee|maintenance\s*fee|service\s*charge|folio\s*charge|penalty|minimum\s*balance\s*charge|atm\s*fee)\b", RegexOptions.IgnoreCase | RegexOptions.Compiled), "Bank Charges / Fee"),
            (new Regex(@"\b(interest\s*credited|int\.?\s*pd|savings\s*interest|int\.?\s*credit|quarterly\s*interest)\b", RegexOptions.IgnoreCase | RegexOptions.Compiled), "Interest Credit")
        };

        private static readonly Regex AmountRegex = new(@"(?:rs\.?|inr|₹)\s*([0-9][0-9,]*(?:\.[0-9]{1,2})?)", RegexOptions.IgnoreCase | RegexOptions.Compiled);
        private static readonly Regex CreditRegex = new(@"\b(credited|cr\.?|received|recd|deposited)\b", RegexOptions.IgnoreCase | RegexOptions.Compiled);
        private static readonly Regex DebitRegex = new(@"\b(debited|dr\.?|paid|sent|withdrawn|spent)\b", RegexOptions.IgnoreCase | RegexOptions.Compiled);
        private static readonly Regex UtrRegex = new(@"(?:utr|rrn|ref(?:erence)?\s*(?:no\.?|number|#|:)?)\s*[:\-]?\s*([A-Za-z0-9]{6,32})", RegexOptions.IgnoreCase | RegexOptions.Compiled);
        private static readonly Regex ModeRefRegex = new(@"\b(upi|imps|neft|rtgs)[\/\-]([A-Za-z0-9]{6,32})\b", RegexOptions.IgnoreCase | RegexOptions.Compiled);
        private static readonly Regex AccountHintRegex = new(@"(?:(?:a\/c|acct|account|ac)\s*(?:no\.?)?\s*[xX\*]*|[xX\*]{2,})([0-9]{4})\b", RegexOptions.IgnoreCase | RegexOptions.Compiled);
        private static readonly Regex PartyFromRegex = new(@"(?:\bfrom\b|\bby\b)\s+([A-Za-z0-9\s&\.\-_@]+?)(?=\s+(?:on|via|ref|utr|rrn|upi|imps|neft|rtgs|avl|bal)\b|\.|,|$)", RegexOptions.IgnoreCase | RegexOptions.Compiled);
        private static readonly Regex PartyToRegex = new(@"(?:\bto\b|\btowards\b)\s+([A-Za-z0-9\s&\.\-_@]+?)(?=\s+(?:on|via|ref|utr|rrn|upi|imps|neft|rtgs|avl|bal)\b|\.|,|$)", RegexOptions.IgnoreCase | RegexOptions.Compiled);
        private static readonly Regex VpaRegex = new(@"([A-Za-z0-9\.\-_]+@[A-Za-z0-9]+)", RegexOptions.Compiled);
        private static readonly Regex DateRegex = new(@"(\d{4}-\d{2}-\d{2}|\d{1,2}[-\/]\d{1,2}[-\/]\d{2,4}|\d{1,2}[-\s][A-Za-z]{3}[-\s]\d{2,4})", RegexOptions.Compiled);

        public static string NormalizeText(string rawText)
        {
            if (string.IsNullOrWhiteSpace(rawText)) return string.Empty;
            return Regex.Replace(rawText.Trim(), @"\s+", " ");
        }

        public static string ComputeSha256Hex(string normalizedText)
        {
            var bytes = SHA256.HashData(Encoding.UTF8.GetBytes(normalizedText));
            return Convert.ToHexString(bytes).ToLowerInvariant();
        }

        public static string? NormalizeReference(string? reference)
        {
            if (string.IsNullOrWhiteSpace(reference)) return null;
            var cleaned = reference.Trim().ToUpperInvariant();
            return cleaned.Length > 128 ? cleaned[..128] : cleaned;
        }

        public static BankSmsParseResult Parse(string rawText, DateTime? fallbackDateUtc = null)
        {
            var text = NormalizeText(rawText);

            foreach (var (pattern, reason) in SafetyFilters)
            {
                if (pattern.IsMatch(text))
                {
                    return new BankSmsParseResult(
                        IsAmbiguous: true,
                        AmbiguityReason: reason,
                        IsCredit: null,
                        Amount: null,
                        ExternalReference: ExtractReference(text, out _),
                        BankAccountHint: ExtractAccountHint(text),
                        PartyHint: null,
                        InstrumentType: null,
                        TransactionDateUtc: ExtractDateUtc(text) ?? fallbackDateUtc,
                        ConfidenceScore: 0.0m);
                }
            }

            decimal? amount = null;
            var amtMatch = AmountRegex.Match(text);
            if (amtMatch.Success &&
                decimal.TryParse(amtMatch.Groups[1].Value.Replace(",", ""), NumberStyles.Number, CultureInfo.InvariantCulture, out var parsedAmt) &&
                parsedAmt > 0)
            {
                amount = parsedAmt;
            }

            bool hasCredit = CreditRegex.IsMatch(text);
            bool hasDebit = DebitRegex.IsMatch(text);
            bool? isCredit = (hasCredit, hasDebit) switch
            {
                (true, false) => true,
                (false, true) => false,
                _ => null
            };

            var extRef = ExtractReference(text, out var instrumentType);
            var accountHint = ExtractAccountHint(text);
            var partyHint = ExtractPartyHint(text, isCredit);
            var txDate = ExtractDateUtc(text) ?? fallbackDateUtc;

            decimal confidence = 0.0m;
            if (amount.HasValue && isCredit.HasValue)
            {
                confidence = 0.75m;
                if (!string.IsNullOrWhiteSpace(extRef)) confidence += 0.15m;
                if (!string.IsNullOrWhiteSpace(partyHint)) confidence += 0.05m;
                if (!string.IsNullOrWhiteSpace(accountHint)) confidence += 0.05m;
            }

            return new BankSmsParseResult(
                IsAmbiguous: false,
                AmbiguityReason: null,
                IsCredit: isCredit,
                Amount: amount,
                ExternalReference: extRef,
                BankAccountHint: accountHint,
                PartyHint: partyHint,
                InstrumentType: instrumentType ?? (text.Contains("UPI", StringComparison.OrdinalIgnoreCase) ? "UPI" : "BankTransfer"),
                TransactionDateUtc: txDate,
                ConfidenceScore: Math.Min(confidence, 1.0m));
        }

        private static string? ExtractReference(string text, out string? instrumentType)
        {
            instrumentType = null;
            var utrMatch = UtrRegex.Match(text);
            if (utrMatch.Success)
            {
                instrumentType = text.Contains("UPI", StringComparison.OrdinalIgnoreCase) ? "UPI"
                    : text.Contains("IMPS", StringComparison.OrdinalIgnoreCase) ? "IMPS"
                    : text.Contains("NEFT", StringComparison.OrdinalIgnoreCase) ? "NEFT"
                    : text.Contains("RTGS", StringComparison.OrdinalIgnoreCase) ? "RTGS"
                    : "BankTransfer";
                return NormalizeReference(utrMatch.Groups[1].Value);
            }

            var modeMatch = ModeRefRegex.Match(text);
            if (modeMatch.Success)
            {
                instrumentType = modeMatch.Groups[1].Value.ToUpperInvariant();
                return NormalizeReference(modeMatch.Groups[2].Value);
            }

            return null;
        }

        private static string? ExtractAccountHint(string text)
        {
            var m = AccountHintRegex.Match(text);
            return m.Success ? m.Groups[1].Value : null;
        }

        private static string? ExtractPartyHint(string text, bool? isCredit)
        {
            if (isCredit == true)
            {
                var m = PartyFromRegex.Match(text);
                if (m.Success) return m.Groups[1].Value.Trim();
            }
            else if (isCredit == false)
            {
                var m = PartyToRegex.Match(text);
                if (m.Success) return m.Groups[1].Value.Trim();
            }

            var vpa = VpaRegex.Match(text);
            return vpa.Success ? vpa.Groups[1].Value.Trim() : null;
        }

        private static DateTime? ExtractDateUtc(string text)
        {
            var m = DateRegex.Match(text);
            if (!m.Success) return null;

            string[] formats =
            {
                "yyyy-MM-dd", "dd-MM-yyyy", "dd/MM/yyyy", "dd-MM-yy", "dd/MM/yy",
                "dd-MMM-yyyy", "dd-MMM-yy", "dd MMM yyyy", "dd MMM yy"
            };

            if (DateTime.TryParseExact(m.Groups[1].Value, formats, CultureInfo.InvariantCulture, DateTimeStyles.None, out var dt))
            {
                return DateTime.SpecifyKind(dt.Date, DateTimeKind.Utc);
            }

            return null;
        }
    }
}
