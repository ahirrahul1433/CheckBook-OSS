using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using CheckBook.Application.AI;
using CheckBook.Application.AI.DTOs;
using CheckBook.Application.Accounting.DTOs;
using CheckBook.Domain.AI;
using CheckBook.Domain.Accounting;
using CheckBook.Domain.Common.Exceptions;
using CheckBook.Domain.Inventory;
using CheckBook.Domain.Sales;
using Microsoft.EntityFrameworkCore;

namespace CheckBook.Infrastructure.AI
{
    public partial class AiDraftService
    {
        private async Task EnforceExternalReferenceUniquenessAsync(int companyId, string externalRef, CancellationToken ct)
        {
            if (await _context.AiDraftSuggestions.AnyAsync(x => x.CompanyId == companyId && x.ExternalReference == externalRef, ct))
            {
                throw new BusinessException($"Duplicate reference: UTR/Ref '{externalRef}' already exists in AI Draft Inbox.");
            }

            if (await _context.Journals.AnyAsync(j => j.CompanyId == companyId && j.InstrumentNo == externalRef && j.Status != JournalStatus.Reversed, ct))
            {
                throw new BusinessException($"Duplicate reference: UTR/Ref '{externalRef}' is already recorded in ledger.");
            }
        }

        private async Task ValidateVoucherPayloadAsync(VoucherCreateUpdateDto dto, int companyId, CancellationToken ct)
        {
            if (dto.Lines == null || dto.Lines.Count < 2)
                throw new BusinessException("Voucher must have at least 2 lines.");

            if (dto.Lines.Any(l => l.Debit < 0 || l.Credit < 0))
                throw new BusinessException("Voucher line amounts cannot be negative.");

            var totalDebit = dto.Lines.Sum(l => l.Debit);
            var totalCredit = dto.Lines.Sum(l => l.Credit);
            if (totalDebit != totalCredit || totalDebit <= 0)
                throw new BusinessException($"Voucher must be balanced and non-zero (Debit={totalDebit}, Credit={totalCredit}).");

            var fy = await _context.FinancialYears
                .AsNoTracking()
                .FirstOrDefaultAsync(f => f.Id == dto.FinancialYearId && f.CompanyId == companyId, ct);
            if (fy == null || fy.IsClosed)
                throw new BusinessException("Invalid or closed Financial Year for this company.");

            var accountIds = dto.Lines.Select(l => l.AccountId).Distinct().ToList();
            var validAccountCount = await _context.Accounts
                .CountAsync(a => a.CompanyId == companyId && a.IsActive && accountIds.Contains(a.Id), ct);

            if (validAccountCount != accountIds.Count)
                throw new BusinessException("One or more accounts do not exist or do not belong to this company.");
        }

        private async Task<Account?> ResolveBankAccountAsync(int companyId, CancellationToken ct)
        {
            return await _context.Accounts
                .AsNoTracking()
                .Where(a => a.CompanyId == companyId && a.IsActive)
                .OrderByDescending(a => a.AccountCode == "AST002")
                .ThenBy(a => a.Id)
                .FirstOrDefaultAsync(a => a.AccountCode == "AST002" || a.AccountName.Contains("Bank"), ct);
        }

        private async Task<(Party? Party, int? AccountId)> ResolvePartyAndAccountAsync(
            int companyId,
            string? partyHint,
            bool isCredit,
            CancellationToken ct)
        {
            Party? matched = null;
            if (!string.IsNullOrWhiteSpace(partyHint))
            {
                var parties = await _context.Parties
                    .AsNoTracking()
                    .Where(p => p.CompanyId == companyId && p.IsActive)
                    .ToListAsync(ct);

                var hintLower = partyHint.Trim().ToLowerInvariant();
                var tokens = hintLower.Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

                matched = parties
                    .Select(p => new
                    {
                        Party = p,
                        Score = ScorePartyMatch(p.PartyName, hintLower, tokens)
                    })
                    .Where(x => x.Score > 0)
                    .OrderByDescending(x => x.Score)
                    .Select(x => x.Party)
                    .FirstOrDefault();
            }

            if (matched != null)
                return (matched, matched.AccountId);

            var fallbackCode = isCredit ? "AST004" : "LIA001";
            var fallbackAccount = await _context.Accounts
                .AsNoTracking()
                .FirstOrDefaultAsync(a => a.CompanyId == companyId && a.IsActive && a.AccountCode == fallbackCode, ct);

            return (null, fallbackAccount?.Id);
        }

        private static int ScorePartyMatch(string partyName, string hintLower, string[] tokens)
        {
            if (string.IsNullOrWhiteSpace(partyName)) return 0;
            var nameLower = partyName.Trim().ToLowerInvariant();
            if (nameLower == hintLower) return 100;
            if (nameLower.Contains(hintLower) || hintLower.Contains(nameLower)) return 80;

            int overlap = tokens.Count(t => t.Length >= 3 && nameLower.Contains(t));
            return overlap * 20;
        }

        private async Task<FinancialYear?> ResolveFinancialYearAsync(int companyId, DateTime voucherDate, CancellationToken ct)
        {
            var matching = await _context.FinancialYears
                .AsNoTracking()
                .Where(f => f.CompanyId == companyId && !f.IsClosed && f.StartDate <= voucherDate && f.EndDate >= voucherDate)
                .FirstOrDefaultAsync(ct);

            if (matching != null) return matching;

            return await _context.FinancialYears
                .AsNoTracking()
                .Where(f => f.CompanyId == companyId && !f.IsClosed)
                .OrderByDescending(f => f.EndDate)
                .FirstOrDefaultAsync(ct);
        }

        private async Task<Party?> ResolveOrderPartyAsync(int companyId, string? callerPhone, string? partyHint, CancellationToken ct)
        {
            var parties = await _context.Parties
                .AsNoTracking()
                .Where(p => p.CompanyId == companyId && p.IsActive)
                .ToListAsync(ct);

            var normalizedPhone = MultimodalOrderParser.NormalizeLast10Digits(callerPhone);
            if (!string.IsNullOrEmpty(normalizedPhone))
            {
                var byPhone = parties.FirstOrDefault(p =>
                    MultimodalOrderParser.NormalizeLast10Digits(p.MobileNo) == normalizedPhone);
                if (byPhone != null) return byPhone;
            }

            if (!string.IsNullOrWhiteSpace(partyHint))
            {
                var hintLower = partyHint.Trim().ToLowerInvariant();
                var tokens = hintLower.Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
                return parties
                    .Select(p => new { Party = p, Score = ScorePartyMatch(p.PartyName, hintLower, tokens) })
                    .Where(x => x.Score > 0)
                    .OrderByDescending(x => x.Score)
                    .Select(x => x.Party)
                    .FirstOrDefault();
            }

            return null;
        }

        private async Task<Party?> ResolveSupplierAsync(int companyId, string? gstin, string? supplierName, CancellationToken ct)
        {
            var suppliers = await _context.Parties
                .AsNoTracking()
                .Where(p => p.CompanyId == companyId && p.IsActive &&
                            (p.PartyType == "Supplier" || p.PartyType == "Both"))
                .ToListAsync(ct);

            if (!string.IsNullOrWhiteSpace(gstin))
            {
                var cleanGstin = gstin.Trim().ToUpperInvariant();
                var byGstin = suppliers.FirstOrDefault(p =>
                    !string.IsNullOrWhiteSpace(p.GSTIN) &&
                    p.GSTIN.Trim().Equals(cleanGstin, StringComparison.OrdinalIgnoreCase));
                if (byGstin != null) return byGstin;
            }

            if (!string.IsNullOrWhiteSpace(supplierName))
            {
                var hintLower = supplierName.Trim().ToLowerInvariant();
                var tokens = hintLower.Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
                return suppliers
                    .Select(p => new { Party = p, Score = ScorePartyMatch(p.PartyName, hintLower, tokens) })
                    .Where(x => x.Score > 0)
                    .OrderByDescending(x => x.Score)
                    .Select(x => x.Party)
                    .FirstOrDefault();
            }

            return null;
        }

        private async Task<List<(ExtractedOrderLine Line, Product Product)>?> ResolveProductsForLinesAsync(
            int companyId,
            List<ExtractedOrderLine> lines,
            CancellationToken ct)
        {
            var products = await _context.Products
                .AsNoTracking()
                .Where(p => p.CompanyId == companyId && p.IsActive)
                .ToListAsync(ct);

            var result = new List<(ExtractedOrderLine Line, Product Product)>();
            foreach (var line in lines)
            {
                var hintLower = line.ProductHint.Trim().ToLowerInvariant();
                var tokens = hintLower.Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

                var scored = products
                    .Select(p => new
                    {
                        Product = p,
                        Score = ScoreProductMatch(p, hintLower, tokens)
                    })
                    .Where(x => x.Score > 0)
                    .OrderByDescending(x => x.Score)
                    .ToList();

                if (scored.Count == 0)
                    return null;

                if (scored.Count > 1 && scored[0].Score == scored[1].Score)
                    return null;

                result.Add((line, scored[0].Product));
            }

            return result;
        }

        private static int ScoreProductMatch(Product product, string hintLower, string[] tokens)
        {
            var nameLower = product.ProductName.Trim().ToLowerInvariant();
            var codeLower = product.ProductCode.Trim().ToLowerInvariant();
            int best;
            if (nameLower == hintLower || (!string.IsNullOrEmpty(codeLower) && codeLower == hintLower))
                best = 100;
            else if (nameLower.Contains(hintLower) || hintLower.Contains(nameLower))
                best = 80;
            else
                best = tokens.Count(t => t.Length >= 3 && nameLower.Contains(t)) * 20;

            if (best < 100 && !string.IsNullOrWhiteSpace(product.Description))
            {
                foreach (var rawAlias in product.Description.Split('|', StringSplitOptions.RemoveEmptyEntries))
                {
                    var aliasLower = rawAlias.Trim().ToLowerInvariant();
                    if (string.IsNullOrEmpty(aliasLower)) continue;
                    int score = aliasLower == hintLower
                        ? 100
                        : (aliasLower.Contains(hintLower) || hintLower.Contains(aliasLower)
                            ? 80
                            : tokens.Count(t => t.Length >= 3 && aliasLower.Contains(t)) * 20);
                    if (score > best) best = score;
                    if (best == 100) break;
                }
            }

            return best;
        }

        private async Task<int?> ResolveDefaultWarehouseIdAsync(int companyId, CancellationToken ct)
        {
            var wh = await _context.Warehouses
                .AsNoTracking()
                .Where(w => w.CompanyId == companyId && w.IsActive)
                .OrderByDescending(w => w.WarehouseCode == "MAIN")
                .ThenBy(w => w.Id)
                .FirstOrDefaultAsync(ct);
            return wh?.Id;
        }

        private static AiDraftResponseDto MapToDto(AiDraftSuggestion x) => new()
        {
            Id = x.Id,
            CompanyId = x.CompanyId,
            SourceType = x.SourceType,
            TargetType = x.TargetType,
            Status = x.Status,
            SourceHash = x.SourceHash,
            BankAccountHint = x.BankAccountHint,
            ExternalReference = x.ExternalReference,
            SourcePreview = x.SourcePreview,
            Summary = x.Summary,
            PayloadJson = x.PayloadJson,
            ConfidenceScore = x.ConfidenceScore,
            MatchedPartyId = x.MatchedPartyId,
            WasEdited = x.WasEdited,
            RejectionReason = x.RejectionReason,
            CreatedEntityType = x.CreatedEntityType,
            CreatedEntityId = x.CreatedEntityId,
            CreatedAt = x.CreatedAt,
            CreatedBy = x.CreatedBy,
            ReviewedAt = x.ReviewedAt,
            ReviewedBy = x.ReviewedBy
        };
    }
}
