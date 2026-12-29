using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using CheckBook.Application.Accounting.Interfaces;
using CheckBook.Domain.Accounting;
using CheckBook.Domain.Common.Exceptions;
using CheckBook.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace CheckBook.Infrastructure.Accounting.Services
{
    public class OpeningBalancePostingService(ApplicationDbContext context) : IOpeningBalancePostingService
    {
        private readonly ApplicationDbContext _context = context;

        public NormalizedOpeningBalance NormalizeOpeningBalance(
            decimal amount,
            string? explicitDrCr,
            AccountNature accountNature)
        {
            string baseType;
            if (!string.IsNullOrWhiteSpace(explicitDrCr))
            {
                var trimmed = explicitDrCr.Trim();
                if (string.Equals(trimmed, "Dr", StringComparison.OrdinalIgnoreCase))
                {
                    baseType = "Dr";
                }
                else if (string.Equals(trimmed, "Cr", StringComparison.OrdinalIgnoreCase))
                {
                    baseType = "Cr";
                }
                else
                {
                    throw new ValidationException(
                        $"Invalid opening balance type '{explicitDrCr}'. Expected 'Dr' or 'Cr'.");
                }
            }
            else
            {
                baseType = accountNature == AccountNature.Credit ? "Cr" : "Dr";
            }

            if (amount == 0m)
            {
                return new NormalizedOpeningBalance(0m, baseType, baseType == "Dr");
            }

            var absAmount = Math.Abs(amount);
            var isDebit = amount > 0m ? baseType == "Dr" : baseType != "Dr";
            return new NormalizedOpeningBalance(absAmount, isDebit ? "Dr" : "Cr", isDebit);
        }

        public async Task<(FinancialYear? FinancialYear, DateTime UtcEffectiveDate)> ValidateOpeningDateAsync(
            int companyId,
            DateTime? openingDate,
            bool requireExplicitDate,
            CancellationToken ct = default)
        {
            if (requireExplicitDate && !openingDate.HasValue)
            {
                throw new ValidationException("Opening balance date is required in Migration Mode.");
            }

            var fy = await _context.FinancialYears
                .Where(f => f.CompanyId == companyId && !f.IsClosed)
                .OrderByDescending(f => f.IsCurrent)
                .ThenByDescending(f => f.StartDate)
                .FirstOrDefaultAsync(ct);

            if (fy == null)
            {
                if (requireExplicitDate || openingDate.HasValue)
                {
                    throw new ValidationException(
                        "No open financial year found to validate the opening balance date.");
                }
                return (null, default);
            }

            var effectiveDate = openingDate?.Date ?? fy.StartDate.Date;
            if (effectiveDate < fy.StartDate.Date || effectiveDate > fy.EndDate.Date)
            {
                throw new ValidationException(
                    $"Opening balance date ({effectiveDate:dd/MM/yyyy}) must fall within the active financial year ({fy.StartDate:dd/MM/yyyy} to {fy.EndDate:dd/MM/yyyy}).");
            }

            return (fy, DateTime.SpecifyKind(effectiveDate, DateTimeKind.Utc));
        }

        public async Task<Account> GetOrCreateOpeningBalanceEquityAccountAsync(
            int companyId,
            CancellationToken ct = default)
        {
            var equityAccount = await _context.Accounts
                .Where(a => a.CompanyId == companyId && a.IsActive &&
                    (a.AccountCode == "EQ-OBE" ||
                     a.AccountCode == "EQT-OB" ||
                     a.AccountName == "Opening Balance Equity"))
                .OrderBy(a => a.AccountCode == "EQ-OBE" ? 0 : a.AccountCode == "EQT-OB" ? 1 : 2)
                .FirstOrDefaultAsync(ct);

            if (equityAccount != null)
            {
                return equityAccount;
            }

            equityAccount = new Account
            {
                CompanyId = companyId,
                AccountCode = "EQ-OBE",
                AccountName = "Opening Balance Equity",
                AccountGroup = "Equity",
                Nature = AccountNature.Credit,
                IsSystem = true,
                IsActive = true,
                CreatedAt = DateTime.UtcNow
            };
            _context.Accounts.Add(equityAccount);
            await _context.SaveChangesAsync(ct);
            return equityAccount;
        }

        public async Task<OpeningBalancePostingResult> SyncOpeningBalanceAsync(
            OpeningBalancePostingRequest request,
            CancellationToken ct = default)
        {
            var prefix = $"{request.BaseVoucherNo}-";
            var existingPostedOb = await _context.Journals
                .Include(j => j.Lines)
                .Where(j =>
                    j.CompanyId == request.CompanyId &&
                    j.IsOpening &&
                    j.Status == JournalStatus.Posted &&
                    !j.IsReversal &&
                    (j.VoucherNo == request.BaseVoucherNo || j.VoucherNo.StartsWith(prefix)))
                .OrderByDescending(j => j.Id)
                .FirstOrDefaultAsync(ct);

            var normalized = NormalizeOpeningBalance(
                request.OpeningBalance,
                request.OpeningBalanceType,
                request.AccountNature);

            if (normalized.Amount == 0m && existingPostedOb == null)
            {
                return new OpeningBalancePostingResult(0m, 0m, null, null);
            }

            decimal targetSignedNet = normalized.Amount == 0m
                ? 0m
                : (normalized.IsDebit ? normalized.Amount : -normalized.Amount);

            decimal currentSignedNet = 0m;
            if (existingPostedOb != null)
            {
                var existingLine = existingPostedOb.Lines?
                    .FirstOrDefault(l => l.AccountId == request.TargetAccountId);
                currentSignedNet = (existingLine?.Debit ?? 0m) - (existingLine?.Credit ?? 0m);
            }

            FinancialYear? fy = null;
            DateTime utcEffectiveDate = default;
            bool dateChanged = false;

            if (normalized.Amount > 0m)
            {
                (fy, utcEffectiveDate) = await ValidateOpeningDateAsync(
                    request.CompanyId,
                    request.OpeningDate,
                    request.RequireExplicitOpeningDate,
                    ct);

                if (fy != null && existingPostedOb != null)
                {
                    dateChanged = existingPostedOb.VoucherDate.Date != utcEffectiveDate.Date;
                }
            }

            if (currentSignedNet == targetSignedNet && !dateChanged)
            {
                return new OpeningBalancePostingResult(0m, 0m, existingPostedOb?.Id, existingPostedOb?.FinancialYearId);
            }

            if (existingPostedOb != null)
            {
                existingPostedOb.Status = JournalStatus.Reversed;
                existingPostedOb.UpdatedAt = DateTime.UtcNow;
                if (!string.IsNullOrWhiteSpace(request.Username))
                {
                    existingPostedOb.UpdatedBy = request.Username;
                }

                var reversalJournal = new Journal
                {
                    CompanyId = request.CompanyId,
                    FinancialYearId = existingPostedOb.FinancialYearId,
                    VoucherType = existingPostedOb.VoucherType,
                    VoucherNo = $"{existingPostedOb.VoucherNo}-REV",
                    VoucherDate = existingPostedOb.VoucherDate,
                    Status = JournalStatus.Posted,
                    IsOpening = true,
                    IsAutoGenerated = true,
                    IsReversal = true,
                    ReversedJournalId = existingPostedOb.Id,
                    ReversalReason = request.ReversalReason,
                    Narration = $"Reversal of {existingPostedOb.VoucherNo} for {request.TargetName}",
                    CreatedAt = DateTime.UtcNow,
                    CreatedBy = request.Username,
                    Lines = existingPostedOb.Lines!.Select(l => new JournalLine
                    {
                        CompanyId = request.CompanyId,
                        AccountId = l.AccountId,
                        Debit = l.Credit,
                        Credit = l.Debit,
                        Remarks = $"Reversal of opening balance for {request.TargetName}"
                    }).ToList()
                };

                _context.Journals.Add(reversalJournal);
            }

            if (normalized.Amount == 0m || fy == null)
            {
                if (existingPostedOb != null)
                {
                    await _context.SaveChangesAsync(ct);
                }
                return new OpeningBalancePostingResult(0m, 0m, null, fy?.Id);
            }

            var equityAccount = await GetOrCreateOpeningBalanceEquityAccountAsync(request.CompanyId, ct);
            if (equityAccount.Id == request.TargetAccountId)
            {
                if (existingPostedOb != null)
                {
                    await _context.SaveChangesAsync(ct);
                }
                return new OpeningBalancePostingResult(0m, 0m, null, fy.Id);
            }

            var existingCount = await _context.Journals.CountAsync(j =>
                j.CompanyId == request.CompanyId &&
                j.IsOpening &&
                (j.VoucherNo == request.BaseVoucherNo || j.VoucherNo.StartsWith(prefix)), ct);

            var newVoucherNo = existingCount == 0
                ? request.BaseVoucherNo
                : $"{request.BaseVoucherNo}-V{existingCount + 1}";

            var debitAmt = normalized.IsDebit ? normalized.Amount : 0m;
            var creditAmt = normalized.IsDebit ? 0m : normalized.Amount;

            var journal = new Journal
            {
                CompanyId = request.CompanyId,
                FinancialYearId = fy.Id,
                VoucherType = "Opening",
                VoucherNo = newVoucherNo,
                VoucherDate = utcEffectiveDate,
                Status = JournalStatus.Posted,
                IsOpening = true,
                IsAutoGenerated = true,
                Narration = $"Opening balance for {request.TargetName}",
                CreatedAt = DateTime.UtcNow,
                CreatedBy = request.Username,
                Lines = new List<JournalLine>
                {
                    new JournalLine
                    {
                        CompanyId = request.CompanyId,
                        AccountId = request.TargetAccountId,
                        Debit = debitAmt,
                        Credit = creditAmt,
                        Remarks = $"Opening balance for {request.TargetName}"
                    },
                    new JournalLine
                    {
                        CompanyId = request.CompanyId,
                        AccountId = equityAccount.Id,
                        Debit = creditAmt,
                        Credit = debitAmt,
                        Remarks = $"Opening balance offset for {request.TargetName}"
                    }
                }
            };

            _context.Journals.Add(journal);
            await _context.SaveChangesAsync(ct);

            return new OpeningBalancePostingResult(debitAmt, creditAmt, journal.Id, fy.Id);
        }
    }
}
