using CheckBook.Application.Reports.Accounting.DTOs;
using CheckBook.Application.Reports.Accounting.Interfaces;
using CheckBook.Domain.Accounting;
using CheckBook.Infrastructure.Common.Helpers;
using CheckBook.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace CheckBook.Infrastructure.Accounting.Services
{
    public class BalanceSheetService : IBalanceSheetService
    {
        private readonly ITrialBalanceService _trialBalanceService;
        private readonly IProfitAndLossService _profitAndLossService;
        private readonly ApplicationDbContext? _context;

        [Microsoft.Extensions.DependencyInjection.ActivatorUtilitiesConstructor]
        public BalanceSheetService(
            ITrialBalanceService trialBalanceService,
            IProfitAndLossService profitAndLossService,
            ApplicationDbContext context)
        {
            _trialBalanceService = trialBalanceService;
            _profitAndLossService = profitAndLossService;
            _context = context;
        }

        public BalanceSheetService(
            ITrialBalanceService trialBalanceService,
            IProfitAndLossService profitAndLossService)
        {
            _trialBalanceService = trialBalanceService;
            _profitAndLossService = profitAndLossService;
        }

        public async Task<BalanceSheetReportDto> GetBalanceSheetAsync(int companyId, int financialYearId, DateTime? asOfDate = null, CancellationToken ct = default)
        {
            var tb = (await _trialBalanceService.GetTrialBalanceAsync(companyId, financialYearId, asOfDate)).ToList();
            var pl = await _profitAndLossService.GetProfitAndLossAsync(companyId, financialYearId, null, asOfDate);
            var groupMap = await LoadAccountGroupMapAsync(companyId, ct);

            var report = new BalanceSheetReportDto();

            var assetGroups = new Dictionary<string, BalanceSheetGroupDto>
            {
                { "Fixed Assets", new BalanceSheetGroupDto { GroupName = "Fixed Assets" } },
                { "Cash & Bank", new BalanceSheetGroupDto { GroupName = "Cash & Bank" } },
                { "Loans & Advances", new BalanceSheetGroupDto { GroupName = "Loans & Advances" } },
                { "Current Assets", new BalanceSheetGroupDto { GroupName = "Current Assets" } }
            };

            var liabilityGroups = new Dictionary<string, BalanceSheetGroupDto>
            {
                { "Capital Account", new BalanceSheetGroupDto { GroupName = "Capital Account" } },
                { "Reserves & Surplus", new BalanceSheetGroupDto { GroupName = "Reserves & Surplus" } },
                { "Loans", new BalanceSheetGroupDto { GroupName = "Loans" } },
                { "Current Liabilities", new BalanceSheetGroupDto { GroupName = "Current Liabilities" } }
            };

            foreach (var row in tb)
            {
                groupMap.TryGetValue(row.AccountGroup ?? string.Empty, out var groupInfo);
                if (AccountingGroupHelper.IsPnLGroup(row.AccountGroup, groupInfo.Nature, groupInfo.ParentGroupName)) continue;

                string groupName = DetermineStandardGroup(row.AccountGroup ?? string.Empty, row.AccountName, row.AccountCode, groupInfo.Nature, out bool isAsset);
                decimal netDr = row.ClosingDebit ?? 0;
                decimal netCr = row.ClosingCredit ?? 0;
                decimal amount = isAsset ? (netDr - netCr) : (netCr - netDr);

                if (amount == 0) continue;

                var rowDto = new BalanceSheetAccountRowDto
                {
                    AccountId = row.AccountId,
                    AccountName = row.AccountName,
                    Amount = amount
                };

                if (isAsset)
                    assetGroups[groupName].Accounts.Add(rowDto);
                else
                    liabilityGroups[groupName].Accounts.Add(rowDto);
            }

            if (pl.NetProfit != 0 || pl.NetLoss != 0)
            {
                liabilityGroups["Reserves & Surplus"].Accounts.Add(new BalanceSheetAccountRowDto
                {
                    AccountId = -1,
                    AccountName = "Current Year Profit / (Loss)",
                    Amount = pl.NetProfit > 0 ? pl.NetProfit : -pl.NetLoss
                });
            }

            foreach (var kvp in assetGroups.Where(g => g.Value.Accounts.Any()))
            {
                kvp.Value.TotalAmount = kvp.Value.Accounts.Sum(a => a.Amount);
                report.Assets.Add(kvp.Value);
            }

            foreach (var kvp in liabilityGroups.Where(g => g.Value.Accounts.Any()))
            {
                kvp.Value.TotalAmount = kvp.Value.Accounts.Sum(a => a.Amount);
                report.Liabilities.Add(kvp.Value);
            }

            report.TotalAssets = report.Assets.Sum(g => g.TotalAmount);
            report.TotalLiabilities = report.Liabilities.Sum(g => g.TotalAmount);

            if (report.TotalAssets != report.TotalLiabilities)
            {
                throw new InvalidOperationException($"Balance Sheet does not balance! Assets: {report.TotalAssets}, Liabilities: {report.TotalLiabilities}");
            }

            return report;
        }

        public async Task<ScheduleIIIBalanceSheetDto> GetScheduleIIIBalanceSheetAsync(
            int companyId,
            int? financialYearId = null,
            DateTime? asOfDate = null,
            CancellationToken ct = default)
        {
            FinancialYear? fy = null;
            if (_context != null)
            {
                if (financialYearId.HasValue && financialYearId.Value > 0)
                {
                    fy = await _context.FinancialYears
                        .AsNoTracking()
                        .FirstOrDefaultAsync(f => f.CompanyId == companyId && f.Id == financialYearId.Value, ct);
                }
                else
                {
                    if (asOfDate.HasValue)
                    {
                        var targetDate = CheckBook.Infrastructure.Common.Helpers.UtcDateRange.DayStartUtc(
                            CheckBook.Infrastructure.Common.Helpers.UtcDateRange.ToUtcStart(asOfDate.Value));
                        fy = await _context.FinancialYears
                            .AsNoTracking()
                            .Where(f => f.CompanyId == companyId && f.StartDate.Date <= targetDate && f.EndDate.Date >= targetDate)
                            .FirstOrDefaultAsync(ct);
                    }
                    fy ??= await _context.FinancialYears
                        .AsNoTracking()
                        .Where(f => f.CompanyId == companyId)
                        .OrderByDescending(f => f.IsCurrent)
                        .ThenByDescending(f => f.StartDate)
                        .FirstOrDefaultAsync(ct);
                }
            }

            if (_context != null && fy == null)
            {
                throw new InvalidOperationException($"No Financial Year found for company {companyId}.");
            }

            int resolvedFyId = fy?.Id ?? financialYearId ?? throw new InvalidOperationException($"No Financial Year found for company {companyId}.");
            var resolvedAsOf = asOfDate ?? fy?.EndDate ?? DateTime.UtcNow;

            var tb = (await _trialBalanceService.GetTrialBalanceAsync(companyId, resolvedFyId, asOfDate)).ToList();
            var pl = await _profitAndLossService.GetProfitAndLossAsync(companyId, resolvedFyId, null, asOfDate);
            var groupMap = await LoadAccountGroupMapAsync(companyId, ct);

            var shareCapital = new List<BalanceSheetAccountRowDto>();
            var reserves = new List<BalanceSheetAccountRowDto>();
            var longTermBorrowings = new List<BalanceSheetAccountRowDto>();
            var tradePayables = new List<BalanceSheetAccountRowDto>();
            var dutiesAndTaxes = new List<BalanceSheetAccountRowDto>();
            var otherCurrentLiabilities = new List<BalanceSheetAccountRowDto>();

            var ppeNetWdv = new List<BalanceSheetAccountRowDto>();
            var inventories = new List<BalanceSheetAccountRowDto>();
            var tradeReceivables = new List<BalanceSheetAccountRowDto>();
            var cashAndBank = new List<BalanceSheetAccountRowDto>();
            var otherCurrentAssets = new List<BalanceSheetAccountRowDto>();

            foreach (var row in tb)
            {
                groupMap.TryGetValue(row.AccountGroup ?? string.Empty, out var groupInfo);
                if (AccountingGroupHelper.IsPnLGroup(row.AccountGroup, groupInfo.Nature, groupInfo.ParentGroupName)) continue;

                string stdGroup = DetermineStandardGroup(row.AccountGroup ?? string.Empty, row.AccountName, row.AccountCode, groupInfo.Nature, out bool isAsset);
                decimal netDr = row.ClosingDebit ?? 0;
                decimal netCr = row.ClosingCredit ?? 0;
                decimal amount = isAsset ? (netDr - netCr) : (netCr - netDr);
                if (amount == 0) continue;

                var item = new BalanceSheetAccountRowDto
                {
                    AccountId = row.AccountId,
                    AccountName = row.AccountName ?? string.Empty,
                    Amount = amount
                };

                var g = (row.AccountGroup ?? string.Empty).ToLowerInvariant();
                var n = (row.AccountName ?? string.Empty).ToLowerInvariant();

                if (isAsset)
                {
                    if (stdGroup == "Fixed Assets")
                        ppeNetWdv.Add(item);
                    else if (stdGroup == "Cash & Bank")
                        cashAndBank.Add(item);
                    else if (n.Contains("inventory") || n.Contains("stock") || g.Contains("stock"))
                        inventories.Add(item);
                    else if (g.Contains("debtor") || n.Contains("receivable") || n.Contains("debtor"))
                        tradeReceivables.Add(item);
                    else
                        otherCurrentAssets.Add(item);
                }
                else
                {
                    if (stdGroup == "Capital Account")
                        shareCapital.Add(item);
                    else if (stdGroup == "Reserves & Surplus")
                        reserves.Add(item);
                    else if (stdGroup == "Loans")
                        longTermBorrowings.Add(item);
                    else if (g.Contains("creditor") || n.Contains("payable") && !n.Contains("gst") && !n.Contains("tcs") && !n.Contains("tds"))
                        tradePayables.Add(item);
                    else if (g.Contains("duties") || g.Contains("tax") || n.Contains("gst") || n.Contains("cgst") || n.Contains("sgst") || n.Contains("igst") || n.Contains("cess") || n.Contains("tcs") || n.Contains("tds") || n.Contains("rcm"))
                        dutiesAndTaxes.Add(item);
                    else
                        otherCurrentLiabilities.Add(item);
                }
            }

            if (pl.NetProfit != 0 || pl.NetLoss != 0)
            {
                reserves.Add(new BalanceSheetAccountRowDto
                {
                    AccountId = -1,
                    AccountName = "Current Year Profit / (Loss)",
                    Amount = pl.NetProfit > 0 ? pl.NetProfit : -pl.NetLoss
                });
            }

            static ScheduleIIILineItemDto Line(string name, string noteNo, List<BalanceSheetAccountRowDto> accs) => new()
            {
                LineName = name,
                NoteNo = noteNo,
                Amount = accs.Sum(a => a.Amount),
                Accounts = accs
            };

            var shareholdersFunds = new ScheduleIIISectionGroupDto
            {
                Heading = "1. Shareholders' Funds",
                Items =
                [
                    Line("Share Capital", "1", shareCapital),
                    Line("Reserves & Surplus", "2", reserves)
                ]
            };
            shareholdersFunds.SubTotal = shareholdersFunds.Items.Sum(i => i.Amount);

            var nonCurrentLiab = new ScheduleIIISectionGroupDto
            {
                Heading = "2. Non-Current Liabilities",
                Items =
                [
                    Line("Long-Term Borrowings", "3", longTermBorrowings)
                ]
            };
            nonCurrentLiab.SubTotal = nonCurrentLiab.Items.Sum(i => i.Amount);

            var currentLiab = new ScheduleIIISectionGroupDto
            {
                Heading = "3. Current Liabilities",
                Items =
                [
                    Line("Trade Payables", "4", tradePayables),
                    Line("Duties & Taxes", "5", dutiesAndTaxes),
                    Line("Other Current Liabilities", "6", otherCurrentLiabilities)
                ]
            };
            currentLiab.SubTotal = currentLiab.Items.Sum(i => i.Amount);

            var nonCurrentAssets = new ScheduleIIISectionGroupDto
            {
                Heading = "1. Non-Current Assets",
                Items =
                [
                    Line("Property, Plant & Equipment (Net WDV)", "7", ppeNetWdv)
                ]
            };
            nonCurrentAssets.SubTotal = nonCurrentAssets.Items.Sum(i => i.Amount);

            var currentAssets = new ScheduleIIISectionGroupDto
            {
                Heading = "2. Current Assets",
                Items =
                [
                    Line("Inventories", "8", inventories),
                    Line("Trade Receivables", "9", tradeReceivables),
                    Line("Cash & Cash Equivalents", "10", cashAndBank),
                    Line("Other Current Assets", "11", otherCurrentAssets)
                ]
            };
            currentAssets.SubTotal = currentAssets.Items.Sum(i => i.Amount);

            var eqAndLiab = new List<ScheduleIIISectionGroupDto> { shareholdersFunds, nonCurrentLiab, currentLiab };
            var assets = new List<ScheduleIIISectionGroupDto> { nonCurrentAssets, currentAssets };

            return new ScheduleIIIBalanceSheetDto
            {
                CompanyId = companyId,
                FinancialYearId = resolvedFyId,
                FinancialYearName = fy?.YearName ?? string.Empty,
                AsOfDate = resolvedAsOf,
                EquityAndLiabilities = eqAndLiab,
                TotalEquityAndLiabilities = eqAndLiab.Sum(g => g.SubTotal),
                Assets = assets,
                TotalAssets = assets.Sum(g => g.SubTotal)
            };
        }

        private async Task<Dictionary<string, (string Nature, string ParentGroupName)>> LoadAccountGroupMapAsync(int companyId, CancellationToken ct)
        {
            if (_context == null)
                return new Dictionary<string, (string Nature, string ParentGroupName)>(StringComparer.OrdinalIgnoreCase);

            var groups = await _context.AccountGroups
                .AsNoTracking()
                .Where(g => g.CompanyId == companyId)
                .Select(g => new { g.GroupName, g.Nature, g.ParentGroupName })
                .ToListAsync(ct);

            return groups
                .GroupBy(g => g.GroupName, StringComparer.OrdinalIgnoreCase)
                .ToDictionary(g => g.Key, g => (g.First().Nature, g.First().ParentGroupName), StringComparer.OrdinalIgnoreCase);
        }

        private static string DetermineStandardGroup(string? rawGroup, string? accountName, string? accountCode, string? groupNature, out bool isAsset)
        {
            var lower = (rawGroup ?? string.Empty).ToLowerInvariant();
            var nameLower = (accountName ?? string.Empty).ToLowerInvariant();
            var codeUpper = (accountCode ?? string.Empty).Trim().ToUpperInvariant();
            var natureLower = (groupNature ?? string.Empty).Trim().ToLowerInvariant();

            bool isTaxLiabilityGroup = lower.Contains("duties") || lower.Contains("tax");
            if (codeUpper == "AST010" || codeUpper == "AST011" ||
                (!isTaxLiabilityGroup && natureLower != "liability" && natureLower != "equity" && (
                    codeUpper == "AST006" || codeUpper == "AST007" || codeUpper == "AST008" || codeUpper == "AST009" ||
                    nameLower.Contains("input gst") || nameLower.Contains("gst input") ||
                    nameLower.Contains("input cgst") || nameLower.Contains("input sgst") ||
                    nameLower.Contains("input igst") || nameLower.Contains("gst cess") ||
                    nameLower.Contains("itc"))))
            {
                isAsset = true;
                return "Current Assets";
            }

            // Explicit Liability / Equity / Creditor / Loan / Overdraft / Duties / Tax checks MUST run
            // BEFORE Cash/Bank/Fixed Asset name heuristics so e.g. "Bank Overdraft", "Cash Credit",
            // "HDFC Bank Loan", or creditor "Computer World" are never misclassified as Assets.
            if (lower.Contains("capital") || lower.Contains("drawing"))
            {
                isAsset = false;
                return "Capital Account";
            }
            if (lower.Contains("reserve") || lower.Contains("surplus") || lower.Contains("equity") || natureLower == "equity")
            {
                isAsset = false;
                return "Reserves & Surplus";
            }

            bool isExplicitLiabilityGroup =
                natureLower == "liability" ||
                lower.Contains("liabilit") ||
                lower.Contains("creditor") ||
                lower.Contains("duties") ||
                lower.Contains("tax") ||
                lower.Contains("payable") ||
                lower.Contains("overdraft") ||
                lower.Contains("cash credit") ||
                (lower.Contains("loan") && !lower.Contains("asset") && !lower.Contains("advance"));

            bool isLiabilityByName =
                nameLower.Contains("overdraft") ||
                nameLower.Contains("cash credit") ||
                nameLower.Contains("bank loan");

            if (isExplicitLiabilityGroup || isLiabilityByName)
            {
                isAsset = false;
                if (lower.Contains("loan") || lower.Contains("borrowing") || lower.Contains("overdraft") || lower.Contains("cash credit") ||
                    nameLower.Contains("loan") || nameLower.Contains("overdraft") || nameLower.Contains("cash credit"))
                {
                    return "Loans";
                }
                return "Current Liabilities";
            }

            if (lower.Contains("cash") || lower.Contains("bank") ||
                (natureLower != "liability" && natureLower != "equity" && (nameLower.Contains("cash") || nameLower.Contains("bank"))))
            {
                isAsset = true;
                return "Cash & Bank";
            }
            if (lower.Contains("advance") || (lower.Contains("loan") && lower.Contains("asset")))
            {
                isAsset = true;
                return "Loans & Advances";
            }
            if (lower.Contains("debtor") || lower.Contains("current asset") || lower.Contains("stock") ||
                nameLower.Contains("inventory") || nameLower.Contains("receivable"))
            {
                isAsset = true;
                return "Current Assets";
            }

            if (lower.Contains("fixed") || lower.Contains("ppe") ||
                nameLower.Contains("fixed asset") || nameLower.Contains("ppe") ||
                nameLower.Contains("property") || nameLower.Contains("machinery") ||
                nameLower.Contains("equipment") || nameLower.Contains("furniture") ||
                nameLower.Contains("vehicle") || nameLower.Contains("building") ||
                nameLower.Contains("land") || nameLower.Contains("computer") ||
                nameLower.Contains("accumulated depreciation"))
            {
                isAsset = true;
                return "Fixed Assets";
            }

            isAsset = true;
            return "Current Assets";
        }
    }
}
