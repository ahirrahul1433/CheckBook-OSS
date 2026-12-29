using CheckBook.Application.Reports.Accounting.DTOs;
using CheckBook.Application.Reports.Accounting.Interfaces;
using CheckBook.Application.Accounting.DTOs;
using CheckBook.Application.Accounting.Interfaces;
using CheckBook.Application.Sales.DTOs;
using CheckBook.Application.Sales.Interfaces;
using CheckBook.Application.Inventory.DTOs;
using CheckBook.Application.Inventory.Interfaces;
using CheckBook.Application.Common.Interfaces;
using CheckBook.Domain.Accounting;
using CheckBook.Infrastructure.Persistence;

using Microsoft.EntityFrameworkCore;

namespace CheckBook.Infrastructure.Accounting.Services
{

    public class TrialBalanceService(ApplicationDbContext dbContext) : ITrialBalanceService
    {
        private readonly ApplicationDbContext _dbContext = dbContext;

        public async Task<List<TrialBalanceRowDto>> GetTrialBalanceAsync(int companyId, int financialYearId, DateTime? asOfDate = null)
        {
            var fy = await _dbContext.FinancialYears.FindAsync(financialYearId);
            if (fy == null) throw new ArgumentException("Invalid Financial Year");
            if (fy.CompanyId != companyId) throw new UnauthorizedAccessException("Cross-tenant access denied.");

            var fyStartUtc = CheckBook.Infrastructure.Common.Helpers.UtcDateRange.ToUtcStart(fy.StartDate);
            var fyEndUtc = CheckBook.Infrastructure.Common.Helpers.UtcDateRange.ToUtcEnd(fy.EndDate);
            var effectiveAsOf = asOfDate ?? fy.EndDate;
            var asOfEndUtc = CheckBook.Infrastructure.Common.Helpers.UtcDateRange.ToUtcEnd(effectiveAsOf);

            if (fyStartUtc > asOfEndUtc) throw new ArgumentException("FromDate cannot be greater than asOfDate.");
            if (asOfEndUtc < fyStartUtc || asOfEndUtc > fyEndUtc) throw new ArgumentException("Dates must be within the financial year.");

            // Performance Rule: Single Query Database-Side Aggregation
            var tbData = await _dbContext.JournalLines.IgnoreQueryFilters()
                .AsNoTracking()
                .Where(jl => jl.Journal!.CompanyId == companyId && 
                             jl.Journal.FinancialYearId == financialYearId && 
                             (jl.Journal.Status == JournalStatus.Posted || jl.Journal.Status == JournalStatus.Reversed) &&
                             jl.Journal.VoucherDate <= asOfEndUtc)
                .GroupBy(jl => new { jl.AccountId, jl.Account!.AccountCode, jl.Account.AccountName, jl.Account.AccountGroup })
                .Select(g => new 
                {
                    AccountId = g.Key.AccountId,
                    AccountCode = g.Key.AccountCode,
                    AccountName = g.Key.AccountName,
                    AccountGroup = g.Key.AccountGroup,
                    
                    OpeningDebit = g.Where(x => x.Journal!.VoucherDate < fyStartUtc || x.Journal.IsOpening).Sum(x => (decimal?)x.Debit) ?? 0m,
                    OpeningCredit = g.Where(x => x.Journal!.VoucherDate < fyStartUtc || x.Journal.IsOpening).Sum(x => (decimal?)x.Credit) ?? 0m,
                    
                    PeriodDebit = g.Where(x => x.Journal!.VoucherDate >= fyStartUtc && !x.Journal.IsOpening).Sum(x => (decimal?)x.Debit) ?? 0m,
                    PeriodCredit = g.Where(x => x.Journal!.VoucherDate >= fyStartUtc && !x.Journal.IsOpening).Sum(x => (decimal?)x.Credit) ?? 0m
                })
                .ToListAsync();

            var result = new List<TrialBalanceRowDto>();

            foreach(var item in tbData)
            {
                // Universal Net Balance Math
                decimal netOpening = item.OpeningDebit - item.OpeningCredit;
                decimal netClosing = netOpening + item.PeriodDebit - item.PeriodCredit;

                // Rule 3: Empty Accounts Exclusion
                if (netOpening == 0 && item.PeriodDebit == 0 && item.PeriodCredit == 0 && netClosing == 0)
                {
                    continue; // Exclude empty account
                }

                // Rule 1: Zero Balance Handling (null if 0)
                decimal? finalOpDebit = netOpening > 0 ? netOpening : null;
                decimal? finalOpCredit = netOpening < 0 ? Math.Abs(netOpening) : null;

                decimal? finalClDebit = netClosing > 0 ? netClosing : null;
                decimal? finalClCredit = netClosing < 0 ? Math.Abs(netClosing) : null;

                result.Add(new TrialBalanceRowDto
                {
                    AccountId = item.AccountId,
                    AccountCode = item.AccountCode,
                    AccountName = item.AccountName,
                    AccountGroup = item.AccountGroup,
                    
                    OpeningDebit = finalOpDebit,
                    OpeningCredit = finalOpCredit,
                    
                    // Rule 4: Gross Period Values Preserved
                    PeriodDebit = item.PeriodDebit,
                    PeriodCredit = item.PeriodCredit,
                    
                    ClosingDebit = finalClDebit,
                    ClosingCredit = finalClCredit
                });
            }

            return result.OrderBy(x => x.AccountName).ToList();
        }
    }
}















