using CheckBook.Application.Accounting.DTOs;
using CheckBook.Application.Accounting.Interfaces;
using CheckBook.Application.Common.Interfaces;
using CheckBook.Application.Reports.Accounting.Interfaces;
using CheckBook.Application.Reports.Taxation.Interfaces;
using CheckBook.Domain.Accounting;
using CheckBook.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace CheckBook.Infrastructure.Accounting.Services
{
    public partial class ZeroCaComplianceService(
        ApplicationDbContext context,
        ISequenceService sequenceService,
        IProfitAndLossService profitAndLossService,
        IGstReportService gstReportService) : IZeroCaComplianceService
    {
        private readonly ApplicationDbContext _context = context;
        private readonly ISequenceService _sequenceService = sequenceService;
        private readonly IProfitAndLossService _profitAndLossService = profitAndLossService;
        private readonly IGstReportService _gstReportService = gstReportService;

        private static readonly string[] BlockedItcKeywords =
        [
            "food", "restaurant", "hotel", "car repair", "personal",
            "club", "gift", "catering", "alcohol", "beverages", "health club"
        ];

        public async Task<List<FixedAssetDto>> GetFixedAssetsAsync(int companyId, CancellationToken ct = default)
        {
            var assets = await _context.FixedAssets
                .AsNoTracking()
                .Where(a => a.CompanyId == companyId && a.IsActive)
                .OrderByDescending(a => a.PurchaseDate)
                .ThenBy(a => a.Id)
                .ToListAsync(ct);

            return assets.Select(MapAsset).ToList();
        }

        public async Task<FixedAssetDto> CreateFixedAssetAsync(
            int companyId,
            FixedAssetCreateDto dto,
            string username,
            CancellationToken ct = default)
        {
            if (string.IsNullOrWhiteSpace(dto.AssetName))
                throw new ArgumentException("Asset Name is required.");
            if (dto.PurchaseCost <= 0)
                throw new ArgumentException("Purchase Cost must be greater than 0.");

            var normalizedBlock = NormalizeBlock(dto.AssetBlock);
            var rate = (dto.DepreciationRate.HasValue && dto.DepreciationRate.Value > 0)
                ? Math.Round(dto.DepreciationRate.Value, 2)
                : ResolveBlockRate(normalizedBlock);

            var purchaseUtc = ToUtcDate(dto.PurchaseDate);
            var asset = new FixedAsset
            {
                CompanyId = companyId,
                AssetName = dto.AssetName.Trim(),
                AssetBlock = normalizedBlock,
                DepreciationRate = rate,
                PurchaseDate = purchaseUtc,
                PurchaseCost = Math.Round(dto.PurchaseCost, 2, MidpointRounding.AwayFromZero),
                AccumulatedDepreciation = 0m,
                WrittenDownValue = Math.Round(dto.PurchaseCost, 2, MidpointRounding.AwayFromZero),
                IsActive = true,
                CreatedAt = DateTime.UtcNow,
                UpdatedAt = DateTime.UtcNow,
            };

            _context.FixedAssets.Add(asset);

            if (dto.PostAccountingEntry)
            {
                var fy = await ResolveFinancialYearAsync(companyId, dto.FinancialYearId, purchaseUtc, ct);
                if (fy.IsClosed)
                    throw new InvalidOperationException("Cannot post fixed asset purchase into a closed Financial Year.");

                var fixedAssetAccount = await GetOrCreateSystemAccountAsync(
                    companyId, "AST005", "Fixed Assets", "Fixed Assets", AccountNature.Debit, ct);

                Account? creditAccount = null;
                if (dto.PaidFromAccountId.HasValue && dto.PaidFromAccountId.Value > 0)
                {
                    creditAccount = await _context.Accounts
                        .FirstOrDefaultAsync(a => a.CompanyId == companyId && a.Id == dto.PaidFromAccountId.Value && a.IsActive, ct);
                }
                creditAccount ??= await _context.Accounts
                    .FirstOrDefaultAsync(a => a.CompanyId == companyId && a.IsActive &&
                        (a.AccountGroup.Contains("Bank") || a.AccountName.Contains("Bank") ||
                         a.AccountGroup.Contains("Cash") || a.AccountName.Contains("Cash")), ct);
                creditAccount ??= await GetOrCreateSystemAccountAsync(
                    companyId, "AST001", "Cash", "Cash-in-hand", AccountNature.Debit, ct);

                var voucherDate = ClampDateToFy(purchaseUtc, fy);
                var voucherNo = await _sequenceService.GetNextDocumentNumberAsync(companyId, fy.Id, "JV", fy.YearName);

                var journal = new Journal
                {
                    CompanyId = companyId,
                    FinancialYearId = fy.Id,
                    VoucherDate = voucherDate,
                    VoucherType = "Journal",
                    VoucherNo = voucherNo,
                    Narration = $"Fixed Asset Purchase: {asset.AssetName} ({asset.AssetBlock})",
                    Status = JournalStatus.Posted,
                    IsAutoGenerated = true,
                    CreatedBy = username,
                    Lines =
                    [
                        new JournalLine
                        {
                            CompanyId = companyId,
                            AccountId = fixedAssetAccount.Id,
                            Debit = asset.PurchaseCost,
                            Credit = 0m,
                            Remarks = $"Capitalized {asset.AssetName}",
                        },
                        new JournalLine
                        {
                            CompanyId = companyId,
                            AccountId = creditAccount.Id,
                            Debit = 0m,
                            Credit = asset.PurchaseCost,
                            Remarks = $"Paid for {asset.AssetName}",
                        },
                    ]
                };
                _context.Journals.Add(journal);
            }

            await _context.SaveChangesAsync(ct);
            return MapAsset(asset);
        }

        public async Task<bool> DeleteFixedAssetAsync(int companyId, int id, CancellationToken ct = default)
        {
            var asset = await _context.FixedAssets
                .FirstOrDefaultAsync(a => a.CompanyId == companyId && a.Id == id && a.IsActive, ct);
            if (asset == null) return false;

            asset.IsActive = false;
            asset.UpdatedAt = DateTime.UtcNow;
            await _context.SaveChangesAsync(ct);
            return true;
        }

        public async Task<DepreciationPostingResultDto> PostDepreciationAsync(
            int companyId,
            int? financialYearId,
            string username,
            CancellationToken ct = default)
        {
            var fy = await ResolveFinancialYearAsync(companyId, financialYearId, null, ct);
            if (fy.IsClosed)
                throw new InvalidOperationException("Cannot post depreciation to a closed Financial Year.");

            var assets = await _context.FixedAssets
                .Where(a => a.CompanyId == companyId && a.IsActive && a.PurchaseDate <= fy.EndDate && a.WrittenDownValue > 0)
                .OrderBy(a => a.Id)
                .ToListAsync(ct);

            var lines = new List<FixedAssetDepreciationLineDto>();
            decimal totalDep = 0m;
            var halfYearCutoff = new DateTime(fy.StartDate.Year, 10, 4, 0, 0, 0, DateTimeKind.Utc);

            foreach (var asset in assets)
            {
                bool isHalfYear = asset.PurchaseDate >= fy.StartDate
                    && asset.PurchaseDate <= fy.EndDate
                    && asset.PurchaseDate >= halfYearCutoff;

                decimal baseRate = asset.DepreciationRate > 0
                    ? asset.DepreciationRate
                    : ResolveBlockRate(asset.AssetBlock);

                decimal appliedRate = isHalfYear ? Math.Round(baseRate * 0.5m, 2, MidpointRounding.AwayFromZero) : baseRate;
                decimal openingWdv = asset.WrittenDownValue;
                decimal depAmount = Math.Round(openingWdv * appliedRate / 100m, 2, MidpointRounding.AwayFromZero);
                depAmount = Math.Min(depAmount, openingWdv);

                if (depAmount <= 0) continue;

                asset.AccumulatedDepreciation = Math.Round(asset.AccumulatedDepreciation + depAmount, 2, MidpointRounding.AwayFromZero);
                asset.WrittenDownValue = Math.Round(openingWdv - depAmount, 2, MidpointRounding.AwayFromZero);
                asset.UpdatedAt = DateTime.UtcNow;
                totalDep += depAmount;

                lines.Add(new FixedAssetDepreciationLineDto
                {
                    FixedAssetId = asset.Id,
                    AssetName = asset.AssetName,
                    AssetBlock = asset.AssetBlock,
                    PurchaseDate = asset.PurchaseDate,
                    OpeningWdv = openingWdv,
                    AppliedRatePercent = appliedRate,
                    IsHalfYearRate = isHalfYear,
                    DepreciationAmount = depAmount,
                    ClosingWdv = asset.WrittenDownValue,
                });
            }

            if (totalDep <= 0)
            {
                return new DepreciationPostingResultDto
                {
                    FinancialYearId = fy.Id,
                    FinancialYearName = fy.YearName,
                    AssetsProcessed = 0,
                    TotalDepreciationPosted = 0m,
                    Lines = lines,
                };
            }

            var depExpenseAcc = await GetOrCreateSystemAccountAsync(
                companyId, "EXP_DEP", "Depreciation Expense", "Indirect Expenses", AccountNature.Debit, ct);
            var accDepAcc = await GetOrCreateSystemAccountAsync(
                companyId, "AST_ACCDEP", "Accumulated Depreciation", "Fixed Assets", AccountNature.Credit, ct);

            var voucherNo = await _sequenceService.GetNextDocumentNumberAsync(companyId, fy.Id, "JV", fy.YearName);
            var voucherDate = DateTime.SpecifyKind(fy.EndDate.Date, DateTimeKind.Utc);
            if (DateTime.UtcNow.Date >= fy.StartDate.Date && DateTime.UtcNow.Date <= fy.EndDate.Date)
            {
                voucherDate = DateTime.SpecifyKind(DateTime.UtcNow.Date, DateTimeKind.Utc);
            }

            var journal = new Journal
            {
                CompanyId = companyId,
                FinancialYearId = fy.Id,
                VoucherDate = voucherDate,
                VoucherType = "Journal",
                VoucherNo = voucherNo,
                Narration = $"WDV Depreciation for FY {fy.YearName} ({lines.Count} asset(s))",
                Status = JournalStatus.Posted,
                IsAutoGenerated = true,
                CreatedBy = username,
                Lines =
                [
                    new JournalLine
                    {
                        CompanyId = companyId,
                        AccountId = depExpenseAcc.Id,
                        Debit = totalDep,
                        Credit = 0m,
                        Remarks = $"FY {fy.YearName} WDV Depreciation Expense",
                    },
                    new JournalLine
                    {
                        CompanyId = companyId,
                        AccountId = accDepAcc.Id,
                        Debit = 0m,
                        Credit = totalDep,
                        Remarks = $"FY {fy.YearName} Accumulated Depreciation",
                    },
                ]
            };

            _context.Journals.Add(journal);
            await _context.SaveChangesAsync(ct);

            return new DepreciationPostingResultDto
            {
                FinancialYearId = fy.Id,
                FinancialYearName = fy.YearName,
                AssetsProcessed = lines.Count,
                TotalDepreciationPosted = totalDep,
                JournalId = journal.Id,
                VoucherNo = journal.VoucherNo,
                Lines = lines,
            };
        }

        private async Task<FinancialYear> ResolveFinancialYearAsync(
            int companyId,
            int? financialYearId,
            DateTime? coveringDate,
            CancellationToken ct)
        {
            FinancialYear? fy = null;
            if (financialYearId.HasValue && financialYearId.Value > 0)
            {
                fy = await _context.FinancialYears
                    .FirstOrDefaultAsync(f => f.CompanyId == companyId && f.Id == financialYearId.Value, ct);
            }
            if (fy == null && coveringDate.HasValue)
            {
                fy = await _context.FinancialYears
                    .FirstOrDefaultAsync(f => f.CompanyId == companyId && f.StartDate <= coveringDate.Value && f.EndDate >= coveringDate.Value, ct);
            }
            fy ??= await _context.FinancialYears
                .OrderByDescending(f => f.IsCurrent)
                .ThenByDescending(f => f.StartDate)
                .FirstOrDefaultAsync(f => f.CompanyId == companyId, ct);

            return fy ?? throw new InvalidOperationException("No Financial Year found for this company.");
        }

        private async Task<Account> GetOrCreateSystemAccountAsync(
            int companyId,
            string preferredCode,
            string accountName,
            string accountGroup,
            AccountNature nature,
            CancellationToken ct)
        {
            var existing = await _context.Accounts
                .FirstOrDefaultAsync(a => a.CompanyId == companyId
                    && (a.AccountName.ToLower() == accountName.ToLower() || a.AccountCode == preferredCode), ct);
            if (existing != null) return existing;

            var acc = new Account
            {
                CompanyId = companyId,
                AccountCode = preferredCode,
                AccountName = accountName,
                AccountGroup = accountGroup,
                Nature = nature,
                IsSystem = true,
                IsActive = true,
            };
            _context.Accounts.Add(acc);
            await _context.SaveChangesAsync(ct);
            return acc;
        }

        private static bool IsCashAccount(Account? acc)
        {
            if (acc == null) return false;
            var grp = acc.AccountGroup ?? string.Empty;
            var name = acc.AccountName ?? string.Empty;
            return grp.Contains("cash", StringComparison.OrdinalIgnoreCase)
                || name.Equals("Cash", StringComparison.OrdinalIgnoreCase)
                || name.Contains("cash-in-hand", StringComparison.OrdinalIgnoreCase)
                || name.Contains("petty cash", StringComparison.OrdinalIgnoreCase);
        }

        private static string NormalizeBlock(string? block)
        {
            var b = (block ?? string.Empty).Trim().ToLowerInvariant();
            if (b.Contains("comp") || b.Contains("40")) return "Computers40";
            if (b.Contains("furn")) return "Furniture10";
            if (b.Contains("build")) return "Buildings10";
            return "PlantMachinery15";
        }

        private static decimal ResolveBlockRate(string block) => block switch
        {
            "Computers40" => 40m,
            "Furniture10" => 10m,
            "Buildings10" => 10m,
            _ => 15m,
        };

        private static DateTime ToUtcDate(DateTime dt)
            => DateTime.SpecifyKind(dt.Date, DateTimeKind.Utc);

        private static DateTime ClampDateToFy(DateTime dt, FinancialYear fy)
        {
            if (dt < fy.StartDate) return DateTime.SpecifyKind(fy.StartDate, DateTimeKind.Utc);
            if (dt > fy.EndDate) return DateTime.SpecifyKind(fy.EndDate, DateTimeKind.Utc);
            return dt;
        }

        private static FixedAssetDto MapAsset(FixedAsset a) => new()
        {
            Id = a.Id,
            CompanyId = a.CompanyId,
            AssetName = a.AssetName,
            AssetBlock = a.AssetBlock,
            DepreciationRate = a.DepreciationRate,
            PurchaseDate = a.PurchaseDate,
            PurchaseCost = a.PurchaseCost,
            AccumulatedDepreciation = a.AccumulatedDepreciation,
            WrittenDownValue = a.WrittenDownValue,
            CreatedAt = a.CreatedAt,
        };
    }
}
