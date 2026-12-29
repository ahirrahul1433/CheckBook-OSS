using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using CheckBook.Application.Accounting.DTOs;
using CheckBook.Application.Accounting.Interfaces;
using CheckBook.Domain.Accounting;
using CheckBook.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace CheckBook.Infrastructure.Accounting.Services
{
    public class BankReconciliationService(ApplicationDbContext context) : IBankReconciliationService
    {
        private readonly ApplicationDbContext _context = context;

        public async Task<IEnumerable<PendingChequeDto>> GetPendingChequesAsync(int companyId, int? bankAccountId = null)
        {
            var query = _context.Journals
                .AsNoTracking()
                .Include(j => j.Lines)
                .Where(j => j.CompanyId == companyId &&
                            j.Status == JournalStatus.Posted &&
                            !j.IsReversal &&
                            j.InstrumentType == "Cheque" &&
                            !j.IsReconciled);

            if (bankAccountId.HasValue)
            {
                query = query.Where(j => j.Lines!.Any(l => l.AccountId == bankAccountId.Value));
            }

            var journals = await query
                .OrderBy(j => j.InstrumentDate ?? j.VoucherDate)
                .ThenBy(j => j.Id)
                .ToListAsync();

            return journals.Select(j => new PendingChequeDto
            {
                JournalId = j.Id,
                VoucherNo = j.VoucherNo,
                VoucherType = j.VoucherType,
                VoucherDate = j.VoucherDate,
                Narration = j.Narration,
                InstrumentNo = j.InstrumentNo,
                InstrumentDate = j.InstrumentDate,
                Amount = j.Lines?.Sum(l => l.Debit) ?? 0m
            }).ToList();
        }

        public async Task ReconcileVoucherAsync(int journalId, int companyId, DateTime clearingDate)
        {
            var journal = await _context.Journals.FirstOrDefaultAsync(j => j.Id == journalId);
            if (journal == null)
                throw new KeyNotFoundException("Voucher not found.");
            if (journal.CompanyId != companyId)
                throw new UnauthorizedAccessException("Cannot access voucher from another company.");
            if (journal.Status != JournalStatus.Posted)
                throw new InvalidOperationException("Only Posted vouchers can be reconciled.");

            journal.ClearingDate = DateTime.SpecifyKind(clearingDate, DateTimeKind.Utc);
            journal.IsReconciled = true;
            journal.UpdatedAt = DateTime.UtcNow;

            await _context.SaveChangesAsync();
        }
    }
}
