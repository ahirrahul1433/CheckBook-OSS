using CheckBook.Application.Accounting.DTOs;
using CheckBook.Application.Accounting.Interfaces;
using CheckBook.Domain.Accounting;
using CheckBook.Domain.Audit;
using CheckBook.Domain.Common;
using CheckBook.Domain.Common.Exceptions;
using CheckBook.Domain.Sales;
using CheckBook.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using UglyToad.PdfPig;

namespace CheckBook.Infrastructure.Accounting.Services
{
    public class BankStatementReconService(
        ApplicationDbContext context,
        IVoucherService voucherService) : IBankStatementReconService
    {
        private readonly ApplicationDbContext _context = context;
        private readonly IVoucherService _voucherService = voucherService;

        private sealed record ParsedStmtLine(
            DateTime TxnDate,
            string Narration,
            string? Reference,
            decimal Debit,
            decimal Credit,
            decimal? Balance);

        public async Task<BankStatementReconPreviewDto> ImportStatementAsync(
            BankStatementImportRequestDto dto,
            int companyId,
            CancellationToken ct = default)
        {
            if (dto.BankAccountId <= 0)
                throw new ValidationException("BankAccountId is required.");
            if (string.IsNullOrWhiteSpace(dto.ContentBase64))
                throw new ValidationException("File content is required.");

            var bankAccount = await _context.Accounts
                .AsNoTracking()
                .FirstOrDefaultAsync(a => a.Id == dto.BankAccountId && a.CompanyId == companyId && a.IsActive, ct);
            if (bankAccount == null)
                throw new KeyNotFoundException("Selected bank account was not found in this company.");

            byte[] fileBytes = DecodeBase64(dto.ContentBase64);
            if (fileBytes.Length == 0)
                throw new ValidationException("Uploaded bank statement file is empty.");

            var ext = Path.GetExtension(dto.FileName ?? string.Empty).ToLowerInvariant();
            List<ParsedStmtLine> parsedLines = ext == ".pdf"
                ? ParsePdfStatement(fileBytes)
                : (ext == ".csv" || string.IsNullOrEmpty(ext))
                    ? ParseCsvStatement(fileBytes)
                    : throw new BusinessException($"Unsupported file format '{ext}'. Upload a .csv or .pdf bank statement.");

            if (parsedLines.Count == 0)
                throw new BusinessException("No valid transaction lines could be extracted from the bank statement.");

            // Load unreconciled posted vouchers touching this bank account
            var unreconciledJournals = await _context.Journals
                .AsNoTracking()
                .Include(j => j.Lines)
                .Where(j => j.CompanyId == companyId
                    && j.Status == JournalStatus.Posted
                    && !j.IsReversal
                    && !j.IsReconciled
                    && j.Lines!.Any(l => l.AccountId == bankAccount.Id))
                .OrderBy(j => j.VoucherDate)
                .ToListAsync(ct);

            // Load active parties and accounts
            var parties = await _context.Parties
                .AsNoTracking()
                .Include(p => p.Account)
                .Where(p => p.CompanyId == companyId && p.IsActive)
                .ToListAsync(ct);

            var expenseAccounts = await _context.Accounts
                .AsNoTracking()
                .Where(a => a.CompanyId == companyId && a.IsActive &&
                    (a.AccountGroup.Contains("Expense") || a.Nature == AccountNature.Debit))
                .ToListAsync(ct);

            // Load open (unpaid) Sales and Purchase invoices
            var openInvoices = await LoadOpenInvoicesAsync(companyId, ct);

            var matchedJournalIds = new HashSet<int>();
            var reconLines = new List<BankStatementReconLineDto>(parsedLines.Count);

            for (int idx = 0; idx < parsedLines.Count; idx++)
            {
                var line = parsedLines[idx];
                bool isDeposit = line.Credit > 0m && line.Debit == 0m;
                decimal amount = isDeposit ? line.Credit : line.Debit;

                var item = new BankStatementReconLineDto
                {
                    LineIndex = idx,
                    TxnDate = line.TxnDate,
                    Narration = line.Narration,
                    Reference = line.Reference,
                    Debit = line.Debit,
                    Credit = line.Credit,
                    Balance = line.Balance,
                    MatchStatus = "Unmatched",
                    ConfidenceScore = 0m,
                    MatchReason = "No automatic match found — select an account manually"
                };

                // 1. Check unreconciled posted vouchers touching bankAccount (±5 days, amount within ₹0.01)
                Journal? matchedVoucher = null;
                foreach (var j in unreconciledJournals)
                {
                    if (matchedJournalIds.Contains(j.Id)) continue;
                    if (Math.Abs((line.TxnDate.Date - j.VoucherDate.Date).TotalDays) > 5) continue;

                    var bankLines = j.Lines!.Where(l => l.AccountId == bankAccount.Id).ToList();
                    decimal bankDr = bankLines.Sum(l => l.Debit);
                    decimal bankCr = bankLines.Sum(l => l.Credit);

                    bool sideAndAmountMatch = isDeposit
                        ? Math.Abs(bankDr - amount) <= 0.01m && bankDr > 0m
                        : Math.Abs(bankCr - amount) <= 0.01m && bankCr > 0m;

                    if (sideAndAmountMatch)
                    {
                        matchedVoucher = j;
                        break;
                    }
                }

                if (matchedVoucher != null)
                {
                    matchedJournalIds.Add(matchedVoucher.Id);
                    item.MatchStatus = "MatchedVoucher";
                    item.MatchedJournalId = matchedVoucher.Id;
                    item.MatchedVoucherNo = matchedVoucher.VoucherNo;
                    item.ConfidenceScore = 0.98m;
                    item.MatchReason = $"Matches posted voucher {matchedVoucher.VoucherNo} ({matchedVoucher.VoucherDate:yyyy-MM-dd})";
                    reconLines.Add(item);
                    continue;
                }

                // 2. Match against Parties, Open Invoices, or Expense Accounts
                if (isDeposit)
                {
                    var (party, inv, score, reason) = MatchPartyOrInvoice(
                        parties.Where(p => p.PartyType is "Customer" or "Both").ToList(),
                        openInvoices.Where(o => o.Invoice.InvoiceType == "Sales").ToList(),
                        line.Narration,
                        amount);

                    if (party != null)
                    {
                        item.MatchStatus = "SuggestedReceipt";
                        item.SuggestedPartyId = party.Id;
                        item.SuggestedPartyName = party.PartyName;
                        item.SuggestedAccountId = party.AccountId;
                        item.SuggestedAccountName = party.Account?.AccountName ?? party.PartyName;
                        item.SuggestedInvoiceId = inv?.Invoice.Id;
                        item.SuggestedInvoiceNo = inv?.Invoice.InvoiceNo;
                        item.ConfidenceScore = score;
                        item.MatchReason = reason;
                    }
                }
                else
                {
                    var (party, inv, score, reason) = MatchPartyOrInvoice(
                        parties.Where(p => p.PartyType is "Supplier" or "Both").ToList(),
                        openInvoices.Where(o => o.Invoice.InvoiceType == "Purchase").ToList(),
                        line.Narration,
                        amount);

                    if (party != null)
                    {
                        item.MatchStatus = "SuggestedPayment";
                        item.SuggestedPartyId = party.Id;
                        item.SuggestedPartyName = party.PartyName;
                        item.SuggestedAccountId = party.AccountId;
                        item.SuggestedAccountName = party.Account?.AccountName ?? party.PartyName;
                        item.SuggestedInvoiceId = inv?.Invoice.Id;
                        item.SuggestedInvoiceNo = inv?.Invoice.InvoiceNo;
                        item.ConfidenceScore = score;
                        item.MatchReason = reason;
                    }
                    else
                    {
                        var matchedExpense = MatchExpenseAccount(expenseAccounts, bankAccount.Id, line.Narration);
                        if (matchedExpense != null)
                        {
                            item.MatchStatus = "SuggestedPayment";
                            item.SuggestedAccountId = matchedExpense.Id;
                            item.SuggestedAccountName = matchedExpense.AccountName;
                            item.ConfidenceScore = 0.70m;
                            item.MatchReason = $"Narration matches expense account '{matchedExpense.AccountName}'";
                        }
                    }
                }

                reconLines.Add(item);
            }

            return new BankStatementReconPreviewDto
            {
                BankAccountId = bankAccount.Id,
                BankAccountName = bankAccount.AccountName,
                TotalLines = reconLines.Count,
                MatchedVouchers = reconLines.Count(l => l.MatchStatus == "MatchedVoucher"),
                SuggestedReceipts = reconLines.Count(l => l.MatchStatus == "SuggestedReceipt"),
                SuggestedPayments = reconLines.Count(l => l.MatchStatus == "SuggestedPayment"),
                Unmatched = reconLines.Count(l => l.MatchStatus == "Unmatched"),
                Lines = reconLines
            };
        }

        public async Task<BankStatementCommitResponseDto> CommitMatchesAsync(
            BankStatementCommitRequestDto dto,
            int companyId,
            string username,
            CancellationToken ct = default)
        {
            if (dto.BankAccountId <= 0)
                throw new ValidationException("BankAccountId is required.");
            if (dto.Items == null || dto.Items.Count == 0)
                throw new ValidationException("No reconciliation items selected.");

            var bankAccount = await _context.Accounts
                .AsNoTracking()
                .FirstOrDefaultAsync(a => a.Id == dto.BankAccountId && a.CompanyId == companyId && a.IsActive, ct);
            if (bankAccount == null)
                throw new KeyNotFoundException("Selected bank account was not found in this company.");

            var financialYears = await _context.FinancialYears
                .AsNoTracking()
                .Where(f => f.CompanyId == companyId && !f.IsClosed)
                .OrderByDescending(f => f.IsCurrent)
                .ThenByDescending(f => f.StartDate)
                .ToListAsync(ct);

            if (financialYears.Count == 0)
                throw new InvalidOperationException("No active Financial Year found for this company.");

            var openInvoices = (await LoadOpenInvoicesAsync(companyId, ct))
                .ToDictionary(x => x.Invoice.Id, x => x);

            var ownsTransaction = _context.Database.CurrentTransaction == null;
            using var transaction = ownsTransaction ? await _context.Database.BeginTransactionAsync(ct) : null;
            try
            {
                int reconciledCount = 0;
                int vouchersCreatedCount = 0;

                foreach (var item in dto.Items)
                {
                    var txnDateUtc = DateTime.SpecifyKind(item.TxnDate.Date, DateTimeKind.Utc);

                    if (string.Equals(item.MatchStatus, "MatchedVoucher", StringComparison.OrdinalIgnoreCase) &&
                        item.MatchedJournalId.HasValue)
                    {
                        var journal = await _context.Journals
                            .FirstOrDefaultAsync(j => j.Id == item.MatchedJournalId.Value && j.CompanyId == companyId, ct);
                        if (journal == null)
                            throw new KeyNotFoundException($"Voucher #{item.MatchedJournalId.Value} not found.");
                        if (journal.Status != JournalStatus.Posted)
                            throw new InvalidOperationException($"Voucher {journal.VoucherNo} is not Posted.");

                        if (!journal.IsReconciled)
                        {
                            journal.IsReconciled = true;
                            journal.ClearingDate = txnDateUtc;
                            journal.UpdatedAt = DateTime.UtcNow;
                            await _context.SaveChangesAsync(ct);
                            reconciledCount++;
                        }
                        continue;
                    }

                    if (!item.SelectedAccountId.HasValue || item.SelectedAccountId.Value <= 0)
                        continue;

                    bool isDeposit = item.Credit > 0m && item.Debit == 0m;
                    decimal amount = Math.Round(isDeposit ? item.Credit : item.Debit, 2, MidpointRounding.AwayFromZero);
                    if (amount <= 0m) continue;

                    var fy = financialYears.FirstOrDefault(f => txnDateUtc >= f.StartDate.Date && txnDateUtc <= f.EndDate.Date)
                             ?? financialYears[0];
                    DateTime effectiveDate = (txnDateUtc >= fy.StartDate.Date && txnDateUtc <= fy.EndDate.Date)
                        ? txnDateUtc
                        : DateTime.SpecifyKind(fy.StartDate.Date, DateTimeKind.Utc);

                    int? allocInvoiceId = null;
                    if (item.SelectedInvoiceId.HasValue &&
                        openInvoices.TryGetValue(item.SelectedInvoiceId.Value, out var openInv) &&
                        openInv.PartyAccountId == item.SelectedAccountId.Value &&
                        openInv.Outstanding >= amount)
                    {
                        allocInvoiceId = openInv.Invoice.Id;
                        openInv.Outstanding -= amount;
                    }

                    var voucherDto = new VoucherCreateUpdateDto
                    {
                        CompanyId = companyId,
                        FinancialYearId = fy.Id,
                        VoucherDate = effectiveDate,
                        VoucherType = isDeposit ? "Receipt" : "Payment",
                        Narration = string.IsNullOrWhiteSpace(item.Narration)
                            ? $"Bank Statement {(isDeposit ? "Receipt" : "Payment")}"
                            : item.Narration.Trim(),
                        Status = "Draft",
                        InstrumentType = "BankTransfer",
                        InstrumentNo = string.IsNullOrWhiteSpace(item.Reference) ? null : item.Reference.Trim(),
                        InstrumentDate = effectiveDate,
                        Lines = isDeposit
                            ? new List<VoucherLineDto>
                            {
                                new() { AccountId = bankAccount.Id, Debit = amount, Credit = 0m, Remarks = "Bank Statement Credit" },
                                new() { AccountId = item.SelectedAccountId.Value, InvoiceId = allocInvoiceId, Debit = 0m, Credit = amount, Remarks = item.Narration }
                            }
                            : new List<VoucherLineDto>
                            {
                                new() { AccountId = item.SelectedAccountId.Value, InvoiceId = allocInvoiceId, Debit = amount, Credit = 0m, Remarks = item.Narration },
                                new() { AccountId = bankAccount.Id, Debit = 0m, Credit = amount, Remarks = "Bank Statement Debit" }
                            }
                    };

                    var created = await _voucherService.CreateVoucherAsync(voucherDto, username);
                    var posted = await _voucherService.PostVoucherAsync(created.Id, companyId, username);

                    var createdJournal = await _context.Journals.FirstOrDefaultAsync(j => j.Id == posted.Id && j.CompanyId == companyId, ct);
                    if (createdJournal != null)
                    {
                        createdJournal.IsReconciled = true;
                        createdJournal.ClearingDate = effectiveDate;
                        createdJournal.UpdatedAt = DateTime.UtcNow;
                        await _context.SaveChangesAsync(ct);
                    }

                    vouchersCreatedCount++;
                }

                _context.AuditLogs.Add(new AuditLog
                {
                    CompanyId = companyId,
                    Username = username,
                    ActorId = username,
                    ActorType = ActorType.User,
                    Action = "BankStatementCommitMatches",
                    EntityType = nameof(Account),
                    EntityId = bankAccount.Id,
                    NewValues = $"{{\"ReconciledCount\":{reconciledCount},\"VouchersCreatedCount\":{vouchersCreatedCount}}}",
                    Timestamp = DateTime.UtcNow
                });
                await _context.SaveChangesAsync(ct);

                if (transaction != null)
                    await transaction.CommitAsync(ct);

                return new BankStatementCommitResponseDto
                {
                    ReconciledCount = reconciledCount,
                    VouchersCreatedCount = vouchersCreatedCount
                };
            }
            catch
            {
                if (transaction != null)
                    await transaction.RollbackAsync(ct);
                throw;
            }
        }

        private sealed class OpenInvoiceEntry
        {
            public Invoice Invoice { get; init; } = null!;
            public int PartyAccountId { get; init; }
            public decimal Outstanding { get; set; }
        }

        private async Task<List<OpenInvoiceEntry>> LoadOpenInvoicesAsync(int companyId, CancellationToken ct)
        {
            var invoices = await _context.Invoices
                .AsNoTracking()
                .Include(i => i.Party)
                .Where(i => i.CompanyId == companyId
                    && !i.IsCancelled
                    && (i.InvoiceType == "Sales" || i.InvoiceType == "Purchase"))
                .OrderByDescending(i => i.InvoiceDate)
                .Take(500)
                .ToListAsync(ct);

            if (invoices.Count == 0) return new List<OpenInvoiceEntry>();

            var invoiceIds = invoices.Select(i => i.Id).ToList();
            var lines = await _context.JournalLines
                .AsNoTracking()
                .Include(jl => jl.Journal)
                .Where(jl => jl.Journal != null
                    && jl.Journal.CompanyId == companyId
                    && (jl.Journal.Status == JournalStatus.Posted || jl.Journal.Status == JournalStatus.Reversed)
                    && jl.InvoiceId != null
                    && invoiceIds.Contains(jl.InvoiceId.Value))
                .ToListAsync(ct);

            var grouped = lines.GroupBy(l => l.InvoiceId!.Value).ToDictionary(
                g => g.Key,
                g => (Debit: g.Sum(x => x.Debit), Credit: g.Sum(x => x.Credit)));

            var result = new List<OpenInvoiceEntry>();
            foreach (var inv in invoices)
            {
                if (inv.Party == null) continue;
                decimal dr = grouped.TryGetValue(inv.Id, out var t) ? t.Debit : 0m;
                decimal cr = grouped.TryGetValue(inv.Id, out t) ? t.Credit : 0m;
                decimal outstanding = inv.InvoiceType == "Sales" ? (dr - cr) : (cr - dr);
                if (outstanding > 0.01m)
                {
                    result.Add(new OpenInvoiceEntry
                    {
                        Invoice = inv,
                        PartyAccountId = inv.Party.AccountId,
                        Outstanding = Math.Round(outstanding, 2)
                    });
                }
            }
            return result;
        }

        private static (Party? Party, OpenInvoiceEntry? Invoice, decimal Score, string Reason) MatchPartyOrInvoice(
            List<Party> parties,
            List<OpenInvoiceEntry> openInvoices,
            string narration,
            decimal amount)
        {
            var narLower = (narration ?? string.Empty).ToLowerInvariant();
            var digitsOnly = new string((narration ?? string.Empty).Where(char.IsDigit).ToArray());

            // 1. Invoice number explicitly mentioned in narration
            foreach (var open in openInvoices)
            {
                var invNo = (open.Invoice.InvoiceNo ?? string.Empty).Trim();
                if (invNo.Length >= 3 && narLower.Contains(invNo.ToLowerInvariant(), StringComparison.Ordinal))
                {
                    var p = parties.FirstOrDefault(x => x.Id == open.Invoice.PartyId);
                    if (p != null)
                    {
                        return (p, open, 0.96m, $"Narration references open invoice {invNo}");
                    }
                }
            }

            // 2. Party matched by mobile or name in narration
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

            if (matchedParty != null)
            {
                var matchingInv = openInvoices.FirstOrDefault(o =>
                    o.Invoice.PartyId == matchedParty.Id &&
                    Math.Abs(o.Outstanding - amount) <= 1.00m);
                if (matchingInv != null)
                {
                    return (matchedParty, matchingInv, 0.95m,
                        $"Matches {matchedParty.PartyName} & open invoice {matchingInv.Invoice.InvoiceNo}");
                }

                var anyOpenInv = openInvoices.FirstOrDefault(o => o.Invoice.PartyId == matchedParty.Id);
                return (matchedParty, anyOpenInv, 0.78m,
                    $"Narration matches party '{matchedParty.PartyName}'");
            }

            // 3. Unique open invoice exact amount match
            var exactAmountMatches = openInvoices
                .Where(o => Math.Abs(o.Outstanding - amount) <= 0.01m)
                .ToList();
            if (exactAmountMatches.Count == 1)
            {
                var single = exactAmountMatches[0];
                var party = parties.FirstOrDefault(p => p.Id == single.Invoice.PartyId);
                if (party != null)
                {
                    return (party, single, 0.85m,
                        $"Exact amount matches open invoice {single.Invoice.InvoiceNo} ({party.PartyName})");
                }
            }

            return (null, null, 0m, string.Empty);
        }

        private static Account? MatchExpenseAccount(List<Account> accounts, int bankAccountId, string narration)
        {
            var narLower = (narration ?? string.Empty).ToLowerInvariant();
            if (string.IsNullOrWhiteSpace(narLower)) return null;

            foreach (var acc in accounts)
            {
                if (acc.Id == bankAccountId) continue;
                var name = (acc.AccountName ?? string.Empty).Trim().ToLowerInvariant();
                if (name.Length >= 4 && narLower.Contains(name, StringComparison.Ordinal))
                    return acc;
            }
            return null;
        }

        private const int MaxStatementFileBytes = 15 * 1024 * 1024;

        private static byte[] DecodeBase64(string raw)
        {
            var cleaned = raw.Trim();
            int commaIdx = cleaned.IndexOf(',');
            if (cleaned.StartsWith("data:", StringComparison.OrdinalIgnoreCase) && commaIdx >= 0)
            {
                cleaned = cleaned[(commaIdx + 1)..];
            }

            // Pre-check base64 length BEFORE allocating decoded buffer to reject oversized payloads early.
            int maxEncodedChars = ((MaxStatementFileBytes + 2) / 3) * 4;
            if (cleaned.Length > maxEncodedChars)
            {
                throw new ValidationException("Bank statement file exceeds maximum allowed size of 15 MB.");
            }

            byte[] decoded;
            try
            {
                decoded = Convert.FromBase64String(cleaned);
            }
            catch (FormatException ex)
            {
                throw new ValidationException($"Invalid base64 file content: {ex.Message}");
            }

            if (decoded.Length > MaxStatementFileBytes)
            {
                throw new ValidationException("Bank statement file exceeds maximum allowed size of 15 MB.");
            }

            return decoded;
        }

        private static List<ParsedStmtLine> ParseCsvStatement(byte[] bytes)
        {
            var text = Encoding.UTF8.GetString(bytes);
            var rawLines = text.Split(new[] { "\r\n", "\n", "\r" }, StringSplitOptions.RemoveEmptyEntries);
            if (rawLines.Length < 2) return new List<ParsedStmtLine>();

            int headerRowIdx = -1;
            List<string> headers = new();
            int dateIdx = -1, narIdx = -1, debitIdx = -1, creditIdx = -1, balIdx = -1, refIdx = -1;

            int scanLimit = Math.Min(15, rawLines.Length);
            for (int r = 0; r < scanLimit; r++)
            {
                var cols = SplitCsvLine(rawLines[r]).Select(h => h.Trim().ToLowerInvariant()).ToList();
                int d = FindHeader(cols, "txn date", "transaction date", "value date", "date");
                int n = FindHeader(cols, "description", "narration", "particulars", "remarks", "details");
                int dr = FindHeader(cols, "withdrawal", "debit", "dr", "withdrawal amt", "debit amount");
                int cr = FindHeader(cols, "deposit", "credit", "cr", "deposit amt", "credit amount");
                if (d >= 0 && (n >= 0 || dr >= 0 || cr >= 0))
                {
                    headerRowIdx = r;
                    headers = cols;
                    dateIdx = d;
                    narIdx = n;
                    debitIdx = dr;
                    creditIdx = cr;
                    balIdx = FindHeader(cols, "closing balance", "balance", "bal");
                    refIdx = FindHeader(cols, "utr", "ref no", "reference", "cheque", "chq no", "ref");
                    break;
                }
            }

            if (headerRowIdx < 0)
                throw new BusinessException("CSV must include Date and Description/Narration with Debit/Withdrawal or Credit/Deposit columns.");

            var result = new List<ParsedStmtLine>();
            for (int i = headerRowIdx + 1; i < rawLines.Length; i++)
            {
                var cols = SplitCsvLine(rawLines[i]);
                if (cols.Count == 0) continue;

                string GetCol(int idx) => (idx >= 0 && idx < cols.Count) ? cols[idx].Trim() : string.Empty;

                if (!TryParseBankDate(GetCol(dateIdx), out var txnDate))
                    continue;

                decimal debit = ParseAmount(GetCol(debitIdx));
                decimal credit = ParseAmount(GetCol(creditIdx));
                if (debit == 0m && credit == 0m) continue;

                decimal? balance = balIdx >= 0 && !string.IsNullOrWhiteSpace(GetCol(balIdx))
                    ? ParseAmountNullable(GetCol(balIdx))
                    : null;

                var narration = GetCol(narIdx);
                var refNo = GetCol(refIdx);

                result.Add(new ParsedStmtLine(
                    txnDate,
                    narration,
                    string.IsNullOrWhiteSpace(refNo) ? null : refNo,
                    debit,
                    credit,
                    balance));
            }

            return result;
        }

        private static List<ParsedStmtLine> ParsePdfStatement(byte[] bytes)
        {
            var result = new List<ParsedStmtLine>();
            using var document = PdfDocument.Open(bytes);

            var lineDateRegex = new Regex(@"^(\d{1,2}[\/\-](?:\d{1,2}|[A-Za-z]{3})[\/\-]\d{2,4}|\d{4}-\d{2}-\d{2})\s+(.+)$", RegexOptions.Compiled);
            var amountRegex = new Regex(@"(?<!\d)-?[\d,]+\.\d{2}(?!\d)", RegexOptions.Compiled);

            decimal? prevBalance = null;

            foreach (var page in document.GetPages())
            {
                var words = page.GetWords().ToList();
                var visualLines = words
                    .GroupBy(w => Math.Round(w.BoundingBox.Bottom / 3.0) * 3.0)
                    .OrderByDescending(g => g.Key)
                    .Select(g => string.Join(" ", g.OrderBy(w => w.BoundingBox.Left).Select(w => w.Text)))
                    .ToList();

                foreach (var rawLine in visualLines)
                {
                    var m = lineDateRegex.Match(rawLine.Trim());
                    if (!m.Success) continue;
                    if (!TryParseBankDate(m.Groups[1].Value, out var txnDate)) continue;

                    var body = m.Groups[2].Value.Trim();
                    var amtMatches = amountRegex.Matches(body);
                    if (amtMatches.Count == 0) continue;

                    var amounts = amtMatches
                        .Select(am => decimal.TryParse(am.Value.Replace(",", ""), NumberStyles.Any, CultureInfo.InvariantCulture, out var v) ? v : 0m)
                        .ToList();

                    string narration = body[..amtMatches[0].Index].Trim();
                    decimal debit = 0m;
                    decimal credit = 0m;
                    decimal? balance = null;

                    if (amounts.Count >= 3)
                    {
                        debit = Math.Abs(amounts[^3]);
                        credit = Math.Abs(amounts[^2]);
                        balance = amounts[^1];
                    }
                    else if (amounts.Count == 2)
                    {
                        decimal txnAmt = Math.Abs(amounts[0]);
                        decimal currBal = amounts[1];
                        balance = currBal;

                        if (prevBalance.HasValue)
                        {
                            if (currBal >= prevBalance.Value) credit = txnAmt;
                            else debit = txnAmt;
                        }
                        else if (body.Contains("CR", StringComparison.OrdinalIgnoreCase) ||
                                 body.Contains("DEP", StringComparison.OrdinalIgnoreCase))
                        {
                            credit = txnAmt;
                        }
                        else
                        {
                            debit = txnAmt;
                        }
                    }
                    else
                    {
                        decimal txnAmt = Math.Abs(amounts[0]);
                        if (body.Contains("CR", StringComparison.OrdinalIgnoreCase)) credit = txnAmt;
                        else debit = txnAmt;
                    }

                    if (balance.HasValue) prevBalance = balance.Value;
                    if (debit == 0m && credit == 0m) continue;

                    result.Add(new ParsedStmtLine(txnDate, narration, null, debit, credit, balance));
                }
            }

            return result;
        }

        private static bool TryParseBankDate(string raw, out DateTime utcDate)
        {
            utcDate = default;
            if (string.IsNullOrWhiteSpace(raw)) return false;
            var s = raw.Trim();
            var formats = new[]
            {
                "yyyy-MM-dd", "dd/MM/yyyy", "d/M/yyyy", "dd-MM-yyyy", "d-M-yyyy",
                "dd-MMM-yyyy", "dd/MMM/yyyy", "dd MMM yyyy", "dd/MM/yy", "dd-MM-yy", "MM/dd/yyyy"
            };
            if (DateTime.TryParseExact(s, formats, CultureInfo.InvariantCulture, DateTimeStyles.None, out var dt) ||
                DateTime.TryParse(s, CultureInfo.InvariantCulture, DateTimeStyles.None, out dt))
            {
                utcDate = DateTime.SpecifyKind(dt.Date, DateTimeKind.Utc);
                return true;
            }
            return false;
        }

        private static decimal ParseAmount(string s) => ParseAmountNullable(s) ?? 0m;

        private static decimal? ParseAmountNullable(string s)
        {
            if (string.IsNullOrWhiteSpace(s) || s.Trim() == "-") return null;
            var cleaned = s.Replace(",", "").Replace("₹", "").Replace("INR", "", StringComparison.OrdinalIgnoreCase).Trim();
            return decimal.TryParse(cleaned, NumberStyles.Any, CultureInfo.InvariantCulture, out var v) ? Math.Abs(v) : null;
        }

        private static int FindHeader(List<string> headers, params string[] candidates)
        {
            foreach (var cand in candidates)
            {
                for (int i = 0; i < headers.Count; i++)
                {
                    if (headers[i] == cand || headers[i].Contains(cand, StringComparison.OrdinalIgnoreCase))
                        return i;
                }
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
    }
}
