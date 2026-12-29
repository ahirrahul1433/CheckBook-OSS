using CheckBook.Application.Reports.Accounting.DTOs;
using CheckBook.Application.Reports.Accounting.Interfaces;
using CheckBook.Application.Accounting.DTOs;
using CheckBook.Application.Accounting.Interfaces;
using CheckBook.Application.Sales.DTOs;
using CheckBook.Application.Sales.Interfaces;
using CheckBook.Application.Inventory.DTOs;
using CheckBook.Application.Inventory.Interfaces;
using CheckBook.Application.Common.Interfaces;
using CheckBook.Infrastructure.Common.Helpers;
using CheckBook.Infrastructure.Persistence;

using CheckBook.Domain.Accounting;
using CheckBook.Domain.Sales;
using CheckBook.Domain.Inventory;
using CheckBook.Domain.Masters;
using Microsoft.EntityFrameworkCore;

namespace CheckBook.Infrastructure.Accounting.Services
{

    public class LedgerService(ApplicationDbContext dbContext) : ILedgerService
    {
        private readonly ApplicationDbContext _dbContext = dbContext;

        public async Task<LedgerReportDto> GetLedgerAsync(int companyId, int financialYearId, int accountId, DateTime? fromDate = null, DateTime? toDate = null)
        {
            // 1. Validations
            var fy = await _dbContext.FinancialYears.FindAsync(financialYearId) 
                     ?? throw new ArgumentException("Invalid Financial Year");
                     
            if (fy.CompanyId != companyId) 
                throw new UnauthorizedAccessException("Financial Year does not belong to the selected company.");
                
            var fyStartUtc = UtcDateRange.ToUtcStart(fy.StartDate);
            var fyEndUtc = UtcDateRange.ToUtcEnd(fy.EndDate);
            var fromUtc = UtcDateRange.ToUtcStart(fromDate ?? fy.StartDate);
            var toUtc = UtcDateRange.ToUtcEnd(toDate ?? fy.EndDate);

            if (fromUtc > toUtc)
                throw new ArgumentException("FromDate cannot be greater than ToDate.");

            if (fromUtc < fyStartUtc || toUtc > fyEndUtc)
                throw new ArgumentException("Date range must be within the financial year.");

            var account = await _dbContext.Accounts.AsNoTracking()
                .FirstOrDefaultAsync(a => a.Id == accountId && a.CompanyId == companyId)
                ?? throw new ArgumentException("Account not found or does not belong to the company.");

            // 2. Single Database Query for all relevant lines up to ToDate
            var allLines = await _dbContext.JournalLines.IgnoreQueryFilters()
                .AsNoTracking()
                .Include(jl => jl.Journal)
                .Where(jl => jl.AccountId == accountId &&
                             jl.Journal!.CompanyId == companyId &&
                             jl.Journal.FinancialYearId == financialYearId &&
                             (jl.Journal.Status == JournalStatus.Posted || jl.Journal.Status == JournalStatus.Reversed) &&
                             jl.Journal.VoucherDate <= toUtc)
                .OrderBy(jl => jl.Journal!.VoucherDate)
                .ThenBy(jl => jl.Journal!.VoucherNo)
                .ThenBy(jl => jl.Journal!.Id)
                .ToListAsync();

            decimal opDebit = 0;
            decimal opCredit = 0;
            
            var periodLines = new List<JournalLine>();

            // 3. Separate Opening and Period in-memory (using approved Trial Balance accounting rules)
            foreach (var line in allLines)
            {
                if (line.Journal!.VoucherDate < fromUtc || line.Journal.IsOpening)
                {
                    opDebit += line.Debit;
                    opCredit += line.Credit;
                }
                else if (line.Journal.VoucherDate >= fromUtc && line.Journal.VoucherDate <= toUtc && !line.Journal.IsOpening)
                {
                    periodLines.Add(line);
                }
            }

            // Universal Net Balance logic
            decimal runningBalance = opDebit - opCredit;

            string GetBalanceType(decimal balance)
            {
                // Strict Net Balance Accounting Logic
                return balance >= 0 ? "Dr" : "Cr";
            }

            var report = new LedgerReportDto
            {
                AccountId = account.Id,
                AccountName = account.AccountName,
                OpeningBalance = Math.Abs(runningBalance),
                OpeningBalanceType = GetBalanceType(runningBalance),
                Transactions = new List<LedgerRowDto>()
            };

            decimal totalDebit = 0;
            decimal totalCredit = 0;

            var ledgerJournalIds = periodLines.Select(e => e.JournalId).Distinct().ToList();
            var invoiceByJournal = ledgerJournalIds.Count > 0
                ? (await _dbContext.Invoices.AsNoTracking()
                    .Where(i => i.CompanyId == companyId && i.JournalId != null && ledgerJournalIds.Contains(i.JournalId.Value))
                    .Select(i => new { JournalId = i.JournalId!.Value, i.Id })
                    .ToListAsync())
                    .GroupBy(x => x.JournalId).ToDictionary(g => g.Key, g => g.First().Id)
                : new Dictionary<int, int>();

            // 4. Running Balance and Transactions processing
            foreach (var entry in periodLines)
            {
                totalDebit += entry.Debit;
                totalCredit += entry.Credit;
                
                runningBalance += entry.Debit;
                runningBalance -= entry.Credit;

                int? sourceInvoiceId = entry.InvoiceId;
                if (!sourceInvoiceId.HasValue && entry.Journal != null && invoiceByJournal.TryGetValue(entry.Journal.Id, out var invId))
                    sourceInvoiceId = invId;

                report.Transactions.Add(new LedgerRowDto
                {
                    Date = entry.Journal!.VoucherDate,
                      VoucherNo = entry.Journal!.VoucherNo ?? string.Empty,
                      VoucherType = entry.Journal.VoucherType ?? string.Empty,
                      Particulars = !string.IsNullOrWhiteSpace(entry.Remarks) ? entry.Remarks : (entry.Journal.Narration ?? string.Empty),
                      Debit = entry.Debit,
                      Credit = entry.Credit,
                    RunningBalance = Math.Abs(runningBalance),
                    BalanceType = GetBalanceType(runningBalance),
                    JournalId = entry.Journal.Id,
                    SourceInvoiceId = sourceInvoiceId,
                    IsAutoGenerated = entry.Journal.IsAutoGenerated
                });
            }

            report.TotalDebit = totalDebit;
            report.TotalCredit = totalCredit;
            report.ClosingBalance = Math.Abs(runningBalance);
            report.ClosingBalanceType = GetBalanceType(runningBalance);

            // Empty Ledger requirement is naturally fulfilled here. 
            // If allLines is empty, report.Transactions remains empty collection, no exceptions thrown.

            return report;
        }
    }
}











