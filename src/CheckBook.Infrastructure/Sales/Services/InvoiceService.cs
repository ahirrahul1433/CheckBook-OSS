using CheckBook.Application.Accounting.Interfaces;
using CheckBook.Application.Common.DTOs;
using CheckBook.Application.Common.Interfaces;
using CheckBook.Application.Inventory.DTOs;
using CheckBook.Application.Inventory.Interfaces;
using CheckBook.Application.Reports.Accounting.DTOs;
using CheckBook.Application.Reports.Accounting.Interfaces;
using CheckBook.Application.Sales.DTOs;
using CheckBook.Application.Sales.Interfaces;
using CheckBook.Domain.Common;
using CheckBook.Domain.Sales;
using CheckBook.Infrastructure.Common.Helpers;
using CheckBook.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;

namespace CheckBook.Infrastructure.Sales.Services
{
    public partial class InvoiceService(
        ApplicationDbContext context,
        ISequenceService sequenceService,
        IPeriodLockService periodLockService,
        IAuditService auditService) : IInvoiceService
    {
        private readonly ApplicationDbContext _context = context;
        private readonly ISequenceService _sequenceService = sequenceService;
        private readonly IPeriodLockService _periodLockService = periodLockService;
        private readonly IAuditService _auditService = auditService;

        public async Task<IEnumerable<InvoiceDto>> GetInvoicesAsync(
            int companyId,
            int? financialYearId = null,
            DateTime? fromDate = null,
            DateTime? toDate = null,
            int? page = null,
            int? pageSize = null,
            bool? onlyCancelled = null,
            string? invoiceType = null,
            bool summaryOnly = false)
        {
            var result = await GetInvoicesPagedAsync(
                companyId,
                financialYearId,
                fromDate,
                toDate,
                page,
                pageSize,
                onlyCancelled,
                invoiceType,
                summaryOnly);
            return result.Items;
        }

        public async Task<InvoicePageResult> GetInvoicesPagedAsync(
            int companyId,
            int? financialYearId = null,
            DateTime? fromDate = null,
            DateTime? toDate = null,
            int? page = null,
            int? pageSize = null,
            bool? onlyCancelled = null,
            string? invoiceType = null,
            bool summaryOnly = false)
        {
            IQueryable<Invoice> query = _context.Invoices.AsNoTracking();
            if (summaryOnly)
            {
                query = query.Include(i => i.Party);
            }
            else
            {
                query = query
                    .AsSplitQuery()
                    .Include(i => i.Party)
                    .Include(i => i.Items!).ThenInclude(it => it.Product)
                    .Include(i => i.AdditionalCharges);
            }

            query = query.Where(i => i.CompanyId == companyId);

            if (!string.IsNullOrWhiteSpace(invoiceType))
            {
                var parsedType = NormalizeInvoiceTypeFilter(invoiceType);
                query = query.Where(i => i.InvoiceType == parsedType);
            }

            if (onlyCancelled == true)
            {
                query = query.Where(i => i.IsCancelled);
            }
            else if (onlyCancelled == false)
            {
                query = query.Where(i => !i.IsCancelled);
            }

            if (financialYearId.HasValue && financialYearId.Value > 0)
            {
                query = query.Where(i => i.FinancialYearId == financialYearId.Value);
            }

            if (fromDate.HasValue)
            {
                var fromUtc = UtcDateRange.ToUtcStart(fromDate.Value);
                query = query.Where(i => i.InvoiceDate >= fromUtc);
            }

            if (toDate.HasValue)
            {
                var toUtc = UtcDateRange.ToUtcEnd(toDate.Value);
                query = query.Where(i => i.InvoiceDate <= toUtc);
            }

            query = query
                .OrderByDescending(i => i.InvoiceDate)
                .ThenByDescending(i => i.Id);

            int totalCount = await query.CountAsync();
            int safePage = Math.Max(1, page ?? 1);
            int safeSize = Math.Clamp(pageSize ?? 100, 1, 500);

            var invoices = await query
                .Skip((safePage - 1) * safeSize)
                .Take(safeSize)
                .ToListAsync();

            return new InvoicePageResult(
                invoices.Select(i => MapToDto(i, summaryOnly)).ToList(),
                totalCount,
                safePage,
                safeSize);
        }

        private static string NormalizeInvoiceTypeFilter(string rawType)
        {
            return rawType.Trim().ToLowerInvariant() switch
            {
                "sales" => "Sales",
                "purchase" => "Purchase",
                "salesreturn" or "sales_return" or "sales-return" => "SalesReturn",
                "purchasereturn" or "purchase_return" or "purchase-return" => "PurchaseReturn",
                _ => rawType.Trim()
            };
        }

        public async Task<InvoiceDetailsDto?> GetInvoiceDetailsAsync(int id, int companyId)
        {
            var invoice = await _context.Invoices
                .AsNoTracking()
                .AsSplitQuery()
                .Include(i => i.Company)
                .Include(i => i.Party)
                .Include(i => i.Items!).ThenInclude(it => it.Product)
                .Include(i => i.AdditionalCharges)
                .FirstOrDefaultAsync(i => i.Id == id && i.CompanyId == companyId);

            if (invoice == null) return null;

            return new InvoiceDetailsDto
            {
                Id = invoice.Id,
                JournalId = invoice.JournalId,
                PartyId = invoice.PartyId,
                FinancialYearId = invoice.FinancialYearId,
                WarehouseId = invoice.WarehouseId,
                InvoiceNo = invoice.InvoiceNo,
                DocumentNo = invoice.DocumentNo,
                InvoiceType = invoice.InvoiceType,
                InvoiceDate = invoice.InvoiceDate,
                DueDate = invoice.DueDate,
                IsCancelled = invoice.IsCancelled,
                CreatedBy = invoice.CreatedBy ?? string.Empty,
                IsAudited = invoice.IsAudited,
                AuditedBy = invoice.AuditedBy,
                AuditedAt = invoice.AuditedAt,
                LastAuditUnlockReason = invoice.LastAuditUnlockReason,
                RequiresReAudit = invoice.RequiresReAudit,
                Remarks = invoice.Remarks,
                IsTaxInclusive = invoice.IsTaxInclusive,
                IsReverseCharge = invoice.IsReverseCharge,
                IsExportLut = invoice.IsExportLut,
                LutNumber = invoice.LutNumber,
                AdditionalChargesTotal = invoice.AdditionalChargesTotal,
                GrossAmount = invoice.GrossAmount,
                DiscountAmount = invoice.DiscountAmount,
                CGSTAmount = invoice.CGSTAmount,
                SGSTAmount = invoice.SGSTAmount,
                IGSTAmount = invoice.IGSTAmount,
                CessAmount = invoice.CessAmount,
                TaxAmount = invoice.TaxAmount,
                NetAmount = invoice.NetAmount,
                Irn = invoice.Irn,
                AckNo = invoice.AckNo,
                AckDate = invoice.AckDate,
                SignedQrCode = invoice.SignedQrCode,
                EInvoiceStatus = invoice.EInvoiceStatus,
                ImsAction = invoice.ImsAction,
                TaxableAmount = invoice.Items != null && invoice.Items.Count > 0
                    ? invoice.Items.Sum(it => it.TaxableAmount)
                    : invoice.GrossAmount - invoice.DiscountAmount,

                Company = new InvoiceCompanyDto
                {
                    CompanyName = invoice.Company?.CompanyName ?? string.Empty,
                    Address = invoice.Company?.Address ?? string.Empty,
                    GSTNo = invoice.Company?.GSTNo ?? string.Empty,
                    StateCode = invoice.Company?.StateCode ?? string.Empty,
                    MobileNo = invoice.Company?.MobileNo ?? string.Empty,
                    Email = invoice.Company?.Email ?? string.Empty,
                    UpiId = invoice.Company?.UpiId
                },

                Party = new InvoicePartyDto
                {
                    PartyName = invoice.Party?.PartyName ?? string.Empty,
                    Address = invoice.Party?.Address ?? string.Empty,
                    GSTIN = invoice.Party?.GSTIN ?? string.Empty,
                    StateCode = invoice.Party?.StateCode ?? string.Empty,
                    State = invoice.Party?.State ?? string.Empty,
                    ContactPerson = invoice.Party?.ContactPerson ?? string.Empty
                },

                Items = invoice.Items?.Select(item => new InvoiceItemDetailsDto
                {
                    ProductId = item.ProductId,
                    OriginalInvoiceItemId = item.OriginalInvoiceItemId,
                    IsPriceOverridden = item.IsPriceOverridden,
                    OverrideReason = item.OverrideReason ?? "",
                    ProductName = item.Product?.ProductName ?? string.Empty,
                    HSNCode = item.Product?.HSNCode ?? string.Empty,
                    Unit = item.Product?.Unit ?? string.Empty,
                    Quantity = item.Quantity,
                    FreeQuantity = item.FreeQuantity,
                    Rate = item.Rate,
                    Discount = item.Discount,
                    TaxableAmount = item.TaxableAmount,
                    GSTPercent = item.GSTPercent,
                    CGSTAmount = item.CGSTAmount,
                    SGSTAmount = item.SGSTAmount,
                    IGSTAmount = item.IGSTAmount,
                    CessPercent = item.CessPercent,
                    CessAmount = item.CessAmount,
                    BatchNo = item.BatchNo,
                    MfgDate = item.MfgDate,
                    ExpiryDate = item.ExpiryDate,
                    Amount = item.Amount
                }).ToList() ?? [],
                AdditionalCharges = invoice.AdditionalCharges?.Select(c => new InvoiceChargeDto
                {
                    Id = c.Id,
                    ChargeName = c.ChargeName,
                    ChargeType = c.ChargeType,
                    Amount = c.Amount,
                    GSTPercent = c.GSTPercent,
                    TaxAmount = c.TaxAmount
                }).ToList() ?? []
            };
        }

        public async Task<LastRateDto?> GetLastRateAsync(int companyId, int partyId, int productId, string invoiceType)
        {
            return await _context.InvoiceItems
                .AsNoTracking()
                .Where(ii => ii.Invoice != null &&
                             ii.Invoice.CompanyId == companyId &&
                             !ii.Invoice.IsCancelled &&
                             ii.Invoice.PartyId == partyId &&
                             ii.ProductId == productId &&
                             ii.Invoice.InvoiceType == invoiceType)
                .OrderByDescending(ii => ii.Invoice!.InvoiceDate)
                .ThenByDescending(ii => ii.Invoice!.Id)
                .Select(ii => new LastRateDto
                {
                    Rate = ii.Rate,
                    GSTPercent = ii.GSTPercent,
                    InvoiceDate = ii.Invoice!.InvoiceDate,
                    InvoiceNumber = ii.Invoice.InvoiceNo
                })
                .FirstOrDefaultAsync();
        }

        private InvoiceDto MapToDto(Invoice i, bool summaryOnly = false) => new()
        {
            Id = i.Id,
            CompanyId = i.CompanyId,
            PartyId = i.PartyId,
            PartyName = i.Party?.PartyName ?? "",
            JournalId = i.JournalId ?? 0,
            InvoiceType = i.InvoiceType,
            InvoiceNo = i.InvoiceNo,
            DocumentNo = i.DocumentNo,
            InvoiceDate = i.InvoiceDate,
            DueDate = i.DueDate,
            GrossAmount = i.GrossAmount,
            DiscountAmount = i.DiscountAmount,
            TaxAmount = i.TaxAmount,
            CGSTAmount = i.CGSTAmount,
            SGSTAmount = i.SGSTAmount,
            IGSTAmount = i.IGSTAmount,
            CessAmount = i.CessAmount,
            NetAmount = i.NetAmount,
            IsTaxInclusive = i.IsTaxInclusive,
            IsReverseCharge = i.IsReverseCharge,
            IsExportLut = i.IsExportLut,
            LutNumber = i.LutNumber,
            AdditionalChargesTotal = i.AdditionalChargesTotal,
            Irn = i.Irn,
            AckNo = i.AckNo,
            AckDate = i.AckDate,
            SignedQrCode = i.SignedQrCode,
            EInvoiceStatus = i.EInvoiceStatus,
            ImsAction = i.ImsAction,
            Remarks = i.Remarks,
            IsCancelled = i.IsCancelled,
            CreatedBy = i.CreatedBy ?? string.Empty,
            IsAudited = i.IsAudited,
            AuditedBy = i.AuditedBy,
            AuditedAt = i.AuditedAt,
            LastAuditUnlockReason = i.LastAuditUnlockReason,
            RequiresReAudit = i.RequiresReAudit,
            Items = summaryOnly
                ? new List<InvoiceItemDto>()
                : i.Items?.Select(it => new InvoiceItemDto
                {
                    Id = it.Id,
                    ProductId = it.ProductId,
                    ProductName = it.Product?.ProductName ?? "",
                    Quantity = it.Quantity,
                    FreeQuantity = it.FreeQuantity,
                    Rate = it.Rate,
                    Discount = it.Discount,
                    GSTPercent = it.GSTPercent,
                    TaxableAmount = it.TaxableAmount,
                    CGSTAmount = it.CGSTAmount,
                    SGSTAmount = it.SGSTAmount,
                    IGSTAmount = it.IGSTAmount,
                    CessPercent = it.CessPercent,
                    CessAmount = it.CessAmount,
                    BatchNo = it.BatchNo,
                    MfgDate = it.MfgDate,
                    ExpiryDate = it.ExpiryDate,
                    Amount = it.Amount
                }).ToList() ?? new List<InvoiceItemDto>(),
            AdditionalCharges = summaryOnly
                ? new List<InvoiceChargeDto>()
                : i.AdditionalCharges?.Select(c => new InvoiceChargeDto
                {
                    Id = c.Id,
                    ChargeName = c.ChargeName,
                    ChargeType = c.ChargeType,
                    Amount = c.Amount,
                    GSTPercent = c.GSTPercent,
                    TaxAmount = c.TaxAmount
                }).ToList() ?? new List<InvoiceChargeDto>()
        };
    }
}
