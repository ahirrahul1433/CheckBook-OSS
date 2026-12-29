using CheckBook.Application.Sales.DTOs;
using CheckBook.Application.Sales.Interfaces;
using CheckBook.Domain.Accounting;
using CheckBook.Domain.Sales;
using CheckBook.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;

namespace CheckBook.Infrastructure.Sales.Services
{
    public class RecurringInvoiceService(
        ApplicationDbContext context,
        IInvoiceService invoiceService) : IRecurringInvoiceService
    {
        private readonly ApplicationDbContext _context = context;
        private readonly IInvoiceService _invoiceService = invoiceService;

        private static readonly JsonSerializerOptions JsonOptions = new()
        {
            PropertyNameCaseInsensitive = true
        };

        public async Task<List<RecurringInvoiceDto>> GetAllAsync(int companyId)
        {
            var rows = await _context.RecurringInvoices
                .AsNoTracking()
                .Include(r => r.Party)
                .Where(r => r.CompanyId == companyId && r.IsActive)
                .OrderBy(r => r.NextRunDate)
                .ThenBy(r => r.Id)
                .ToListAsync();

            return rows.Select(MapToDto).ToList();
        }

        public async Task<RecurringInvoiceDto> CreateAsync(int companyId, RecurringInvoiceCreateDto dto)
        {
            if (string.IsNullOrWhiteSpace(dto.TemplateName))
                throw new ArgumentException("TemplateName is required.");

            var party = await _context.Parties
                .FirstOrDefaultAsync(p => p.Id == dto.PartyId && p.CompanyId == companyId && p.IsActive);
            if (party == null)
                throw new KeyNotFoundException("Party not found or inactive.");

            if (dto.WarehouseId.HasValue)
            {
                bool warehouseValid = await _context.Warehouses.AnyAsync(w =>
                    w.Id == dto.WarehouseId.Value && w.CompanyId == companyId && w.IsActive);
                if (!warehouseValid)
                    throw new ArgumentException("Warehouse not found or inactive for this company.");
            }

            string normalizedFreq = NormalizeFrequency(dto.Frequency);

            string itemsJson;
            if (dto.Items != null && dto.Items.Count > 0)
            {
                itemsJson = JsonSerializer.Serialize(dto.Items);
            }
            else if (!string.IsNullOrWhiteSpace(dto.ItemsJson))
            {
                var parsed = JsonSerializer.Deserialize<List<InvoiceItemCreateDto>>(dto.ItemsJson, JsonOptions);
                if (parsed == null || parsed.Count == 0)
                    throw new ArgumentException("At least one item is required for a recurring invoice template.");
                itemsJson = dto.ItemsJson;
            }
            else
            {
                throw new ArgumentException("At least one item is required for a recurring invoice template.");
            }

            var nextRun = dto.NextRunDate.HasValue
                ? DateTime.SpecifyKind(dto.NextRunDate.Value, DateTimeKind.Utc)
                : DateTime.UtcNow;

            var entity = new RecurringInvoice
            {
                CompanyId = companyId,
                TemplateName = dto.TemplateName.Trim(),
                PartyId = dto.PartyId,
                WarehouseId = dto.WarehouseId,
                Frequency = normalizedFreq,
                NextRunDate = nextRun,
                ItemsJson = itemsJson,
                IsTaxInclusive = dto.IsTaxInclusive,
                IsActive = true,
                CreatedAt = DateTime.UtcNow
            };

            _context.RecurringInvoices.Add(entity);
            await _context.SaveChangesAsync();

            entity.Party = party;
            return MapToDto(entity);
        }

        public async Task DeleteAsync(int id, int companyId)
        {
            var entity = await _context.RecurringInvoices
                .FirstOrDefaultAsync(r => r.Id == id && r.CompanyId == companyId && r.IsActive);
            if (entity == null)
                throw new KeyNotFoundException("Recurring invoice template not found.");

            entity.IsActive = false;
            await _context.SaveChangesAsync();
        }

        public async Task<RecurringRunNowResponseDto> RunNowAsync(int id, int companyId, string username)
        {
            var ownsTransaction = _context.Database.CurrentTransaction == null;
            using var transaction = ownsTransaction ? await _context.Database.BeginTransactionAsync() : null;
            try
            {
                if (_context.Database.IsRelational())
                {
                    await _context.Database.ExecuteSqlInterpolatedAsync($@"
                        SELECT ""Id"" FROM ""RecurringInvoices""
                        WHERE ""Id"" = {id} AND ""CompanyId"" = {companyId} AND ""IsActive"" = TRUE
                        FOR UPDATE");
                }

                var entity = await _context.RecurringInvoices
                    .Include(r => r.Party)
                    .FirstOrDefaultAsync(r => r.Id == id && r.CompanyId == companyId && r.IsActive);
                if (entity == null)
                    throw new KeyNotFoundException("Recurring invoice template not found.");

                var now = DateTime.UtcNow;
                if (entity.LastRunDate.HasValue && (now - entity.LastRunDate.Value) < TimeSpan.FromSeconds(15))
                    throw new InvalidOperationException("This recurring invoice was just executed. Please wait a moment before running it again.");

                var items = JsonSerializer.Deserialize<List<InvoiceItemCreateDto>>(entity.ItemsJson, JsonOptions);
                if (items == null || items.Count == 0)
                    throw new InvalidOperationException("Recurring invoice template has no items.");

                var fy = await _context.FinancialYears
                    .Where(f => f.CompanyId == companyId && !f.IsClosed)
                    .OrderByDescending(f => f.IsCurrent)
                    .ThenByDescending(f => f.StartDate)
                    .FirstOrDefaultAsync();

                if (fy == null)
                    throw new InvalidOperationException("No active Financial Year found for this company.");

                var invoiceDate = ClampToFinancialYear(now, fy);

                var invoiceCreateDto = new InvoiceCreateDto
                {
                    CompanyId = companyId,
                    FinancialYearId = fy.Id,
                    WarehouseId = entity.WarehouseId,
                    PartyId = entity.PartyId,
                    InvoiceType = "Sales",
                    InvoiceDate = invoiceDate,
                    IsTaxInclusive = entity.IsTaxInclusive,
                    Remarks = $"Recurring Invoice: {entity.TemplateName}",
                    Items = items
                };

                int invoiceId = await _invoiceService.CreateInvoiceAsync(invoiceCreateDto, companyId, username, canOverridePrice: false);

                var invoice = await _context.Invoices
                    .Include(i => i.Party)
                    .Include(i => i.Items!).ThenInclude(it => it.Product)
                    .Include(i => i.AdditionalCharges)
                    .FirstOrDefaultAsync(i => i.Id == invoiceId && i.CompanyId == companyId);

                if (invoice == null)
                    throw new InvalidOperationException("Generated invoice could not be loaded.");

                entity.LastRunDate = now;
                entity.NextRunDate = AdvanceNextRunDate(entity.NextRunDate, entity.Frequency);

                await _context.SaveChangesAsync();

                if (transaction != null)
                    await transaction.CommitAsync();

                return new RecurringRunNowResponseDto
                {
                    Recurring = MapToDto(entity),
                    Invoice = MapInvoiceDto(invoice)
                };
            }
            catch
            {
                if (transaction != null)
                    await transaction.RollbackAsync();
                throw;
            }
        }

        private static string NormalizeFrequency(string? frequency)
        {
            if (string.Equals(frequency, "Quarterly", StringComparison.OrdinalIgnoreCase))
                return "Quarterly";
            if (string.Equals(frequency, "Yearly", StringComparison.OrdinalIgnoreCase))
                return "Yearly";
            return "Monthly";
        }

        private static DateTime AdvanceNextRunDate(DateTime current, string frequency)
        {
            var utc = DateTime.SpecifyKind(current, DateTimeKind.Utc);
            return frequency switch
            {
                "Quarterly" => utc.AddMonths(3),
                "Yearly" => utc.AddYears(1),
                _ => utc.AddMonths(1)
            };
        }

        private static DateTime ClampToFinancialYear(DateTime utcNow, FinancialYear fy)
        {
            if (utcNow < fy.StartDate) return fy.StartDate;
            if (utcNow > fy.EndDate) return fy.EndDate;
            return utcNow;
        }

        private static RecurringInvoiceDto MapToDto(RecurringInvoice r) => new()
        {
            Id = r.Id,
            CompanyId = r.CompanyId,
            TemplateName = r.TemplateName,
            PartyId = r.PartyId,
            PartyName = r.Party?.PartyName ?? string.Empty,
            WarehouseId = r.WarehouseId,
            Frequency = r.Frequency,
            NextRunDate = r.NextRunDate,
            LastRunDate = r.LastRunDate,
            ItemsJson = r.ItemsJson,
            IsTaxInclusive = r.IsTaxInclusive,
            IsActive = r.IsActive,
            CreatedAt = r.CreatedAt
        };

        private static InvoiceDto MapInvoiceDto(Invoice invoice) => new()
        {
            Id = invoice.Id,
            CompanyId = invoice.CompanyId,
            FinancialYearId = invoice.FinancialYearId,
            WarehouseId = invoice.WarehouseId,
            PartyId = invoice.PartyId,
            PartyName = invoice.Party?.PartyName ?? string.Empty,
            InvoiceType = invoice.InvoiceType,
            InvoiceNo = invoice.InvoiceNo,
            InvoiceDate = invoice.InvoiceDate,
            DueDate = invoice.DueDate,
            PlaceOfSupply = invoice.PlaceOfSupply,
            NoteReason = invoice.NoteReason,
            GstReconciliationStatus = invoice.GstReconciliationStatus,
            JournalId = invoice.JournalId,
            GrossAmount = invoice.GrossAmount,
            DiscountAmount = invoice.DiscountAmount,
            TaxAmount = invoice.TaxAmount,
            CGSTAmount = invoice.CGSTAmount,
            SGSTAmount = invoice.SGSTAmount,
            IGSTAmount = invoice.IGSTAmount,
            CessAmount = invoice.CessAmount,
            NetAmount = invoice.NetAmount,
            IsTaxInclusive = invoice.IsTaxInclusive,
            IsReverseCharge = invoice.IsReverseCharge,
            IsExportLut = invoice.IsExportLut,
            LutNumber = invoice.LutNumber,
            AdditionalChargesTotal = invoice.AdditionalChargesTotal,
            Irn = invoice.Irn,
            AckNo = invoice.AckNo,
            AckDate = invoice.AckDate,
            SignedQrCode = invoice.SignedQrCode,
            EInvoiceStatus = invoice.EInvoiceStatus,
            ImsAction = invoice.ImsAction,
            Remarks = invoice.Remarks,
            IsCancelled = invoice.IsCancelled,
            Items = invoice.Items?.Select(it => new InvoiceItemDto
            {
                Id = it.Id,
                ProductId = it.ProductId,
                ProductName = it.Product?.ProductName ?? string.Empty,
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
                Amount = it.Amount,
                IsPriceOverridden = it.IsPriceOverridden,
                OverrideReason = it.OverrideReason ?? string.Empty,
                OriginalInvoiceItemId = it.OriginalInvoiceItemId,
                BatchNo = it.BatchNo,
                MfgDate = it.MfgDate,
                ExpiryDate = it.ExpiryDate,
                ItcEligibility = it.ItcEligibility
            }).ToList() ?? new List<InvoiceItemDto>(),
            AdditionalCharges = invoice.AdditionalCharges?.Select(c => new InvoiceChargeDto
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
