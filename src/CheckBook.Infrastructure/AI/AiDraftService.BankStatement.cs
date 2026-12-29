using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using CheckBook.Application.AI.DTOs;
using CheckBook.Application.Accounting.DTOs;
using CheckBook.Domain.AI;
using CheckBook.Domain.Common.Exceptions;
using CheckBook.Domain.Sales;
using Microsoft.EntityFrameworkCore;

namespace CheckBook.Infrastructure.AI
{
    public partial class AiDraftService
    {
        private sealed class ParsedStatementRow
        {
            public DateTime? Date { get; set; }
            public string Narration { get; set; } = string.Empty;
            public decimal Debit { get; set; }
            public decimal Credit { get; set; }
            public string? Reference { get; set; }
        }

        public async Task<BankStatementIngestResponseDto> IngestBankStatementAsync(
            BankStatementIngestDto dto,
            int companyId,
            string username,
            CancellationToken ct = default)
        {
            if (dto.FileBytes == null || dto.FileBytes.Length == 0)
                throw new BusinessException("Bank statement file is required.");
            if (dto.FileBytes.Length > MaxMediaSizeBytes)
                throw new BusinessException("Bank statement file exceeds maximum size of 15 MB.");

            var ext = Path.GetExtension(dto.FileName ?? string.Empty).ToLowerInvariant();
            List<ParsedStatementRow> rows;

            if (ext == ".csv" || dto.MimeType.Contains("csv", StringComparison.OrdinalIgnoreCase))
            {
                rows = ParseBankStatementCsv(dto.FileBytes);
            }
            else if (ext == ".pdf" || dto.MimeType.Equals("application/pdf", StringComparison.OrdinalIgnoreCase))
            {
                rows = await ParseBankStatementPdfWithAiAsync(companyId, dto.FileBytes, ct);
            }
            else
            {
                throw new BusinessException("Unsupported bank statement format. Upload a .csv or .pdf file.");
            }

            if (rows.Count == 0)
                throw new BusinessException("No valid transaction rows found in bank statement.");

            var parties = await _context.Parties
                .AsNoTracking()
                .Where(p => p.CompanyId == companyId && p.IsActive)
                .ToListAsync(ct);

            var unpaidInvoices = await _context.Invoices
                .AsNoTracking()
                .Where(i => i.CompanyId == companyId && !i.IsCancelled && i.NetAmount > 0)
                .OrderByDescending(i => i.InvoiceDate)
                .Take(500)
                .ToListAsync(ct);

            var bankAccount = await ResolveBankAccountAsync(companyId, ct);
            var existingHashes = (await _context.AiDraftSuggestions
                .AsNoTracking()
                .Where(x => x.CompanyId == companyId)
                .Select(x => x.SourceHash)
                .ToListAsync(ct))
                .ToHashSet();

            var createdDrafts = new List<AiDraftSuggestion>();
            int duplicateCount = 0;
            int ambiguousCount = 0;

            foreach (var row in rows)
            {
                bool isCredit = row.Credit > 0 && row.Debit <= 0;
                bool isDebit = row.Debit > 0 && row.Credit <= 0;
                if (!isCredit && !isDebit) continue;

                decimal amount = decimal.Round(isCredit ? row.Credit : row.Debit, 2, MidpointRounding.AwayFromZero);
                var voucherDate = DateTime.SpecifyKind((row.Date ?? DateTime.UtcNow).Date, DateTimeKind.Utc);
                var dateKey = voucherDate.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
                var normNarration = BankSmsParser.NormalizeText(row.Narration);
                var refNo = string.IsNullOrWhiteSpace(row.Reference) ? null : row.Reference.Trim();

                var hashInput = $"STMT|{dateKey}|{normNarration}|{row.Debit:F2}|{row.Credit:F2}|{refNo ?? ""}";
                var sourceHash = BankSmsParser.ComputeSha256Hex(hashInput);

                if (existingHashes.Contains(sourceHash))
                {
                    duplicateCount++;
                    continue;
                }
                existingHashes.Add(sourceHash);

                var previewText = string.IsNullOrWhiteSpace(normNarration)
                    ? $"{dateKey} {(isCredit ? "CR" : "DR")} {amount:N2}"
                    : normNarration;
                if (previewText.Length > 500) previewText = previewText[..500];

                var (matchedParty, matchedInvoice) = MatchPartyAndInvoice(
                    parties, unpaidInvoices, normNarration, amount, isCredit);

                var fy = await ResolveFinancialYearAsync(companyId, voucherDate, ct);
                if (matchedParty == null || bankAccount == null || fy == null)
                {
                    ambiguousCount++;
                    var reason = matchedParty == null
                        ? "No matching party found"
                        : bankAccount == null
                            ? "Bank account (AST002) not found"
                            : "No open Financial Year covers the statement date";
                    var amb = new AiDraftSuggestion
                    {
                        CompanyId = companyId,
                        SourceType = AiDraftSourceType.BankSms,
                        TargetType = AiDraftTargetType.AmbiguousReview,
                        Status = AiDraftStatus.PendingReview,
                        SourceHash = sourceHash,
                        BankAccountHint = bankAccount?.AccountCode,
                        ExternalReference = refNo,
                        SourcePreview = previewText,
                        Summary = $"Bank Statement ({dateKey}): {(isCredit ? "Credit" : "Debit")} {amount:N2} — {reason}.",
                        PayloadJson = "{}",
                        ConfidenceScore = 0.25m,
                        MatchedPartyId = matchedParty?.Id,
                        WasEdited = false,
                        CreatedAt = DateTime.UtcNow,
                        CreatedBy = username
                    };
                    _context.AiDraftSuggestions.Add(amb);
                    createdDrafts.Add(amb);
                    continue;
                }

                if (voucherDate < fy.StartDate || voucherDate > fy.EndDate)
                    voucherDate = DateTime.SpecifyKind(fy.StartDate, DateTimeKind.Utc);

                var voucherType = isCredit ? "Receipt" : "Payment";
                var invHint = matchedInvoice != null ? $" [Inv: {matchedInvoice.InvoiceNo}]" : "";
                var refHint = refNo != null ? $" (Ref: {refNo})" : "";

                var voucherDto = new VoucherCreateUpdateDto
                {
                    CompanyId = companyId,
                    FinancialYearId = fy.Id,
                    VoucherDate = voucherDate,
                    VoucherType = voucherType,
                    Narration = $"AI Bank Recon {voucherType}: {matchedParty.PartyName}{invHint}{refHint}",
                    Status = "Draft",
                    InstrumentType = "BankTransfer",
                    InstrumentNo = refNo,
                    InstrumentDate = voucherDate,
                    Lines = isCredit
                        ? new List<VoucherLineDto>
                        {
                            new() { AccountId = bankAccount.Id, Debit = amount, Credit = 0, Remarks = "Bank Statement Credit (AI Recon)" },
                            new() { AccountId = matchedParty.AccountId, Debit = 0, Credit = amount, Remarks = $"From {matchedParty.PartyName}{invHint}" }
                        }
                        : new List<VoucherLineDto>
                        {
                            new() { AccountId = matchedParty.AccountId, Debit = amount, Credit = 0, Remarks = $"To {matchedParty.PartyName}{invHint}" },
                            new() { AccountId = bankAccount.Id, Debit = 0, Credit = amount, Remarks = "Bank Statement Debit (AI Recon)" }
                        }
                };

                await ValidateVoucherPayloadAsync(voucherDto, companyId, ct);

                var draft = new AiDraftSuggestion
                {
                    CompanyId = companyId,
                    SourceType = AiDraftSourceType.BankSms,
                    TargetType = isCredit ? AiDraftTargetType.ReceiptVoucher : AiDraftTargetType.PaymentVoucher,
                    Status = AiDraftStatus.PendingReview,
                    SourceHash = sourceHash,
                    BankAccountHint = bankAccount.AccountCode,
                    ExternalReference = refNo,
                    SourcePreview = previewText,
                    Summary = $"{voucherType} of {amount:N2} {(isCredit ? "from" : "to")} {matchedParty.PartyName}{invHint}{refHint}",
                    PayloadJson = JsonSerializer.Serialize(voucherDto),
                    ConfidenceScore = matchedInvoice != null ? 0.92m : 0.78m,
                    MatchedPartyId = matchedParty.Id,
                    WasEdited = false,
                    CreatedAt = DateTime.UtcNow,
                    CreatedBy = username
                };
                _context.AiDraftSuggestions.Add(draft);
                createdDrafts.Add(draft);
            }

            if (createdDrafts.Count > 0)
            {
                await _context.SaveChangesAsync(ct);
            }

            return new BankStatementIngestResponseDto
            {
                CreatedCount = createdDrafts.Count,
                DuplicateCount = duplicateCount,
                AmbiguousCount = ambiguousCount,
                Drafts = createdDrafts.Select(MapToDto).ToList()
            };
        }

        private static (Party? Party, Invoice? Invoice) MatchPartyAndInvoice(
            List<Party> parties,
            List<Invoice> invoices,
            string narration,
            decimal amount,
            bool isCredit)
        {
            var narLower = narration.ToLowerInvariant();
            var digitsOnly = new string(narration.Where(char.IsDigit).ToArray());

            Party? matchedParty = null;
            foreach (var p in parties)
            {
                var mobileDigits = new string((p.MobileNo ?? string.Empty).Where(char.IsDigit).ToArray());
                if (mobileDigits.Length >= 10)
                {
                    var last10 = mobileDigits[^10..];
                    if (digitsOnly.Contains(last10, StringComparison.Ordinal))
                    {
                        matchedParty = p;
                        break;
                    }
                }

                var pName = (p.PartyName ?? string.Empty).Trim().ToLowerInvariant();
                if (pName.Length >= 3 && narLower.Contains(pName, StringComparison.Ordinal))
                {
                    matchedParty = p;
                    break;
                }

                var tokens = pName.Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                    .Where(t => t.Length >= 4)
                    .ToList();
                if (tokens.Count > 0 && tokens.Any(t => narLower.Contains(t, StringComparison.Ordinal)))
                {
                    matchedParty = p;
                    break;
                }
            }

            var expectedInvType = isCredit ? "Sales" : "Purchase";
            Invoice? matchedInvoice = null;
            if (matchedParty != null)
            {
                matchedInvoice = invoices.FirstOrDefault(i =>
                    i.PartyId == matchedParty.Id &&
                    i.InvoiceType == expectedInvType &&
                    Math.Abs(i.NetAmount - amount) <= 1.0m);
            }
            else
            {
                var amountMatches = invoices
                    .Where(i => i.InvoiceType == expectedInvType && Math.Abs(i.NetAmount - amount) <= 0.01m)
                    .ToList();
                if (amountMatches.Count == 1)
                {
                    matchedInvoice = amountMatches[0];
                    matchedParty = parties.FirstOrDefault(p => p.Id == matchedInvoice.PartyId);
                }
            }

            return (matchedParty, matchedInvoice);
        }

        private static List<ParsedStatementRow> ParseBankStatementCsv(byte[] bytes)
        {
            var text = Encoding.UTF8.GetString(bytes);
            var lines = text.Split(new[] { "\r\n", "\n", "\r" }, StringSplitOptions.RemoveEmptyEntries);
            if (lines.Length < 2) return new List<ParsedStatementRow>();

            var headers = SplitCsvLine(lines[0]).Select(h => h.Trim().ToLowerInvariant()).ToList();
            int dateIdx = FindHeader(headers, "date", "txn date", "transaction date", "value date");
            int narIdx = FindHeader(headers, "narration", "description", "particulars", "remarks", "details");
            int debitIdx = FindHeader(headers, "debit", "withdrawal", "dr", "withdrawal amt", "debit amount");
            int creditIdx = FindHeader(headers, "credit", "deposit", "cr", "deposit amt", "credit amount");
            int refIdx = FindHeader(headers, "ref", "utr", "reference", "cheque", "chq no", "ref no");

            if (narIdx < 0 && debitIdx < 0 && creditIdx < 0)
                throw new BusinessException("CSV must include Narration/Description and Debit/Credit columns.");

            var result = new List<ParsedStatementRow>();
            for (int i = 1; i < lines.Length; i++)
            {
                var cols = SplitCsvLine(lines[i]);
                if (cols.Count == 0) continue;

                string GetCol(int idx) => (idx >= 0 && idx < cols.Count) ? cols[idx].Trim() : string.Empty;

                DateTime? dt = null;
                var dateStr = GetCol(dateIdx);
                if (!string.IsNullOrWhiteSpace(dateStr) &&
                    DateTime.TryParse(dateStr, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var parsedDt))
                {
                    dt = parsedDt;
                }

                decimal ParseAmt(string s)
                {
                    var cleaned = s.Replace(",", "").Replace("₹", "").Replace("INR", "", StringComparison.OrdinalIgnoreCase).Trim();
                    return decimal.TryParse(cleaned, NumberStyles.Any, CultureInfo.InvariantCulture, out var v) ? Math.Abs(v) : 0m;
                }

                result.Add(new ParsedStatementRow
                {
                    Date = dt,
                    Narration = GetCol(narIdx),
                    Debit = ParseAmt(GetCol(debitIdx)),
                    Credit = ParseAmt(GetCol(creditIdx)),
                    Reference = GetCol(refIdx)
                });
            }

            return result;
        }

        private static int FindHeader(List<string> headers, params string[] candidates)
        {
            for (int i = 0; i < headers.Count; i++)
            {
                var h = headers[i];
                if (candidates.Any(c => h == c || h.Contains(c, StringComparison.OrdinalIgnoreCase)))
                    return i;
            }
            return -1;
        }

        private static List<string> SplitCsvLine(string line)
        {
            var cols = new List<string>();
            var sb = new StringBuilder();
            bool inQuotes = false;
            for (int i = 0; i < line.Length; i++)
            {
                char ch = line[i];
                if (ch == '"')
                {
                    if (inQuotes && i + 1 < line.Length && line[i + 1] == '"')
                    {
                        sb.Append('"');
                        i++;
                    }
                    else
                    {
                        inQuotes = !inQuotes;
                    }
                }
                else if (ch == ',' && !inQuotes)
                {
                    cols.Add(sb.ToString());
                    sb.Clear();
                }
                else
                {
                    sb.Append(ch);
                }
            }
            cols.Add(sb.ToString());
            return cols;
        }

        private async Task<List<ParsedStatementRow>> ParseBankStatementPdfWithAiAsync(
            int companyId,
            byte[] fileBytes,
            CancellationToken ct)
        {
            var settings = await _context.CompanyAiSettings
                .AsNoTracking()
                .FirstOrDefaultAsync(x => x.CompanyId == companyId, ct);

            if (settings == null ||
                settings.PrimaryProvider == AiProviderType.Deterministic ||
                (!settings.AllowExternalProvider && settings.PrimaryProvider != AiProviderType.Ollama))
            {
                throw new BusinessException(
                    "PDF bank statement extraction requires an enabled AI provider (or local Ollama) in AI Settings.");
            }

            const string systemPrompt =
                """Extract all bank statement transactions as strict JSON: { "rows": [{ "date": "yyyy-MM-dd", "narration": string, "debit": number, "credit": number, "reference": string }] }. Return only valid JSON.""";

            var aiJson = await _aiProvider.GenerateMultimodalJsonAsync(
                systemPrompt,
                "Extract bank statement transactions.",
                fileBytes,
                "application/pdf",
                ct);

            if (string.IsNullOrWhiteSpace(aiJson))
                return new List<ParsedStatementRow>();

            try
            {
                using var doc = JsonDocument.Parse(aiJson);
                if (!doc.RootElement.TryGetProperty("rows", out var rowsEl) || rowsEl.ValueKind != JsonValueKind.Array)
                    return new List<ParsedStatementRow>();

                var list = new List<ParsedStatementRow>();
                foreach (var el in rowsEl.EnumerateArray())
                {
                    DateTime? dt = null;
                    if (el.TryGetProperty("date", out var dEl) && DateTime.TryParse(dEl.GetString(), out var pd))
                        dt = pd;
                    decimal debit = el.TryGetProperty("debit", out var dbEl) && dbEl.TryGetDecimal(out var dv) ? Math.Abs(dv) : 0m;
                    decimal credit = el.TryGetProperty("credit", out var crEl) && crEl.TryGetDecimal(out var cv) ? Math.Abs(cv) : 0m;
                    string narration = el.TryGetProperty("narration", out var nEl) ? (nEl.GetString() ?? "") : "";
                    string? reference = el.TryGetProperty("reference", out var rEl) ? rEl.GetString() : null;
                    list.Add(new ParsedStatementRow
                    {
                        Date = dt,
                        Narration = narration,
                        Debit = debit,
                        Credit = credit,
                        Reference = reference
                    });
                }
                return list;
            }
            catch
            {
                return new List<ParsedStatementRow>();
            }
        }
    }
}
