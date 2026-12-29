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
using Microsoft.EntityFrameworkCore;

using System.Linq;

namespace CheckBook.Infrastructure.Accounting.Services
{

    public class ProfitAndLossService : IProfitAndLossService
    {
        private readonly ITrialBalanceService _trialBalanceService;
        private readonly ApplicationDbContext? _context;

        [Microsoft.Extensions.DependencyInjection.ActivatorUtilitiesConstructor]
        public ProfitAndLossService(ITrialBalanceService trialBalanceService, ApplicationDbContext context)
        {
            _trialBalanceService = trialBalanceService;
            _context = context;
        }

        public ProfitAndLossService(ITrialBalanceService trialBalanceService)
        {
            _trialBalanceService = trialBalanceService;
        }

        public async Task<ProfitAndLossReportDto> GetProfitAndLossAsync(int companyId, int financialYearId, DateTime? fromDate = null, DateTime? toDate = null)
        {
            if (fromDate.HasValue && toDate.HasValue &&
                UtcDateRange.ToUtcStart(fromDate.Value) > UtcDateRange.ToUtcEnd(toDate.Value))
            {
                throw new ArgumentException("FromDate cannot be greater than ToDate.");
            }

            // Fetch Trial Balance as of toDate using Universal Net Balance rules
            var tb = await _trialBalanceService.GetTrialBalanceAsync(companyId, financialYearId, toDate);

            var groupMap = _context == null
                ? new Dictionary<string, (string Nature, string ParentGroupName)>(StringComparer.OrdinalIgnoreCase)
                : (await _context.AccountGroups
                    .AsNoTracking()
                    .Where(g => g.CompanyId == companyId)
                    .Select(g => new { g.GroupName, g.Nature, g.ParentGroupName })
                    .ToListAsync())
                    .GroupBy(g => g.GroupName, StringComparer.OrdinalIgnoreCase)
                    .ToDictionary(g => g.Key, g => (g.First().Nature, g.First().ParentGroupName), StringComparer.OrdinalIgnoreCase);

            // When fromDate is after FY start, subtract Trial Balance as of (fromDate - 1 day) so P&L reflects only [fromDate..toDate].
            Dictionary<int, decimal>? priorNetDrByAccount = null;
            if (fromDate.HasValue)
            {
                var priorDay = UtcDateRange.ToUtcStart(fromDate.Value).AddDays(-1);
                try
                {
                    var tbPrior = await _trialBalanceService.GetTrialBalanceAsync(companyId, financialYearId, priorDay);
                    priorNetDrByAccount = tbPrior.ToDictionary(
                        r => r.AccountId,
                        r => (r.ClosingDebit ?? 0m) - (r.ClosingCredit ?? 0m));
                }
                catch (ArgumentException)
                {
                    // fromDate is at or before FY start; no prior-in-FY movements to subtract.
                    priorNetDrByAccount = null;
                }
            }

            var report = new ProfitAndLossReportDto();

            // Helper to map TB rows to P&L Group
            List<ProfitAndLossGroupDto> BuildBucketGroups(PnlBucket bucket, bool isIncome, string[] preferredOrder)
            {
                var bucketRows = tb
                    .Where(x =>
                    {
                        if (string.Equals(x.AccountCode, "INC001", StringComparison.OrdinalIgnoreCase))
                            return bucket == PnlBucket.DirectIncome;
                        if (string.Equals(x.AccountCode, "EXP001", StringComparison.OrdinalIgnoreCase) ||
                            string.Equals(x.AccountCode, "EXP006", StringComparison.OrdinalIgnoreCase))
                            return bucket == PnlBucket.DirectExpense;
                        groupMap.TryGetValue(x.AccountGroup ?? string.Empty, out var info);
                        return AccountingGroupHelper.ClassifyPnLGroup(x.AccountGroup, info.Nature, info.ParentGroupName) == bucket;
                    })
                    .ToList();

                var grouped = new Dictionary<string, ProfitAndLossGroupDto>(StringComparer.OrdinalIgnoreCase);
                foreach (var row in bucketRows)
                {
                    decimal netDrTo = (row.ClosingDebit ?? 0m) - (row.ClosingCredit ?? 0m);
                    decimal netDrPrior = priorNetDrByAccount != null && priorNetDrByAccount.TryGetValue(row.AccountId, out var p)
                        ? p
                        : 0m;
                    decimal periodNetDr = netDrTo - netDrPrior;
                    decimal amount = isIncome ? -periodNetDr : periodNetDr;

                    if (amount == 0) continue;

                    string grpKey = string.IsNullOrWhiteSpace(row.AccountGroup) ? bucket.ToString() : row.AccountGroup;
                    if (!grouped.TryGetValue(grpKey, out var groupDto))
                    {
                        groupDto = new ProfitAndLossGroupDto { GroupName = grpKey };
                        grouped[grpKey] = groupDto;
                    }

                    groupDto.Accounts.Add(new ProfitAndLossAccountRowDto
                    {
                        AccountId = row.AccountId,
                        AccountName = row.AccountName,
                        Amount = amount
                    });
                }

                var ordered = new List<ProfitAndLossGroupDto>();
                var added = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                foreach (var pref in preferredOrder)
                {
                    if (grouped.TryGetValue(pref, out var g))
                    {
                        g.TotalAmount = g.Accounts.Sum(a => a.Amount);
                        ordered.Add(g);
                        added.Add(pref);
                    }
                }
                foreach (var kvp in grouped.Where(kvp => !added.Contains(kvp.Key)).OrderBy(kvp => kvp.Key, StringComparer.OrdinalIgnoreCase))
                {
                    kvp.Value.TotalAmount = kvp.Value.Accounts.Sum(a => a.Amount);
                    ordered.Add(kvp.Value);
                }
                return ordered;
            }

            // 1. Direct Income & Expense (including Sales Accounts & Purchase Accounts)
            report.DirectIncomes.AddRange(BuildBucketGroups(PnlBucket.DirectIncome, isIncome: true, new[] { "Direct Incomes", "Sales Accounts", "Sales" }));
            report.DirectExpenses.AddRange(BuildBucketGroups(PnlBucket.DirectExpense, isIncome: false, new[] { "Direct Expenses", "Purchase Accounts", "Purchase" }));

            report.TotalDirectIncome = report.DirectIncomes.Sum(g => g.TotalAmount);
            report.TotalDirectExpense = report.DirectExpenses.Sum(g => g.TotalAmount);

            // Gross Profit/Loss Calculation
            decimal grossDiff = report.TotalDirectIncome - report.TotalDirectExpense;
            if (grossDiff >= 0)
            {
                report.GrossProfit = grossDiff;
            }
            else
            {
                report.GrossLoss = Math.Abs(grossDiff);
            }

            // 2. Indirect Income & Expense (including Partner Remuneration & any other P&L groups)
            report.IndirectIncomes.AddRange(BuildBucketGroups(PnlBucket.IndirectIncome, isIncome: true, new[] { "Indirect Incomes" }));
            report.IndirectExpenses.AddRange(BuildBucketGroups(PnlBucket.IndirectExpense, isIncome: false, new[] { "Indirect Expenses", "Partner Remuneration" }));

            report.TotalIndirectIncome = report.IndirectIncomes.Sum(g => g.TotalAmount);
            report.TotalIndirectExpense = report.IndirectExpenses.Sum(g => g.TotalAmount);

            // 3. Net Profit/Loss Calculation
            // Net Profit = (Gross Profit + Indirect Income) - (Gross Loss + Indirect Expense)
            decimal netDiff = (report.GrossProfit + report.TotalIndirectIncome) - (report.GrossLoss + report.TotalIndirectExpense);
            
            if (netDiff >= 0)
            {
                report.NetProfit = netDiff;
            }
            else
            {
                report.NetLoss = Math.Abs(netDiff);
            }

            return report;
        }
    }
}












