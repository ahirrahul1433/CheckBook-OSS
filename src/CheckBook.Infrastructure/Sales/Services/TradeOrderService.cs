using CheckBook.Application.Common.Interfaces;
using CheckBook.Application.Sales.DTOs;
using CheckBook.Application.Sales.Interfaces;
using CheckBook.Domain.Audit;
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
    public class TradeOrderService(
        ApplicationDbContext context,
        ISequenceService sequenceService,
        IInvoiceService invoiceService) : ITradeOrderService
    {
        private readonly ApplicationDbContext _context = context;
        private readonly ISequenceService _sequenceService = sequenceService;
        private readonly IInvoiceService _invoiceService = invoiceService;

        private static readonly HashSet<string> ValidOrderTypes = new(StringComparer.OrdinalIgnoreCase)
        {
            "Quotation", "SalesOrder", "DeliveryChallan", "PurchaseOrder", "GRN"
        };

        public async Task<IEnumerable<TradeOrderDto>> GetOrdersAsync(
            int companyId,
            string? orderType = null,
            string? status = null,
            bool includeCancelled = false)
        {
            var query = _context.TradeOrders
                .AsNoTracking()
                .Include(o => o.Party)
                .Include(o => o.Warehouse)
                .Include(o => o.ConvertedInvoice)
                .Include(o => o.Items!)
                    .ThenInclude(it => it.Product)
                .Where(o => o.CompanyId == companyId);

            if (!includeCancelled)
            {
                query = query.Where(o => !o.IsCancelled);
            }
            if (!string.IsNullOrWhiteSpace(orderType))
            {
                var normalizedType = NormalizeOrderType(orderType);
                query = query.Where(o => o.OrderType == normalizedType);
            }
            if (!string.IsNullOrWhiteSpace(status))
            {
                var st = status.Trim();
                query = query.Where(o => o.Status == st);
            }

            var orders = await query
                .OrderByDescending(o => o.OrderDate)
                .ThenByDescending(o => o.Id)
                .ToListAsync();

            return orders.Select(MapToDto).ToList();
        }

        public async Task<TradeOrderDto?> GetOrderAsync(int id, int companyId)
        {
            var order = await _context.TradeOrders
                .AsNoTracking()
                .Include(o => o.Party)
                .Include(o => o.Warehouse)
                .Include(o => o.ConvertedInvoice)
                .Include(o => o.Items!)
                    .ThenInclude(it => it.Product)
                .FirstOrDefaultAsync(o => o.Id == id && o.CompanyId == companyId);

            return order == null ? null : MapToDto(order);
        }

        public async Task<TradeOrderDto> CreateOrderAsync(TradeOrderCreateUpdateDto dto, int companyId, string username)
        {
            var orderType = NormalizeOrderType(dto.OrderType);
            ValidateOrderDto(dto, orderType);
            DateValidationHelper.ValidateRequiredDate(dto.OrderDate, "OrderDate");
            DateValidationHelper.ValidateOptionalDate(dto.ValidUntilDate, "ValidUntilDate");

            var fy = await ResolveFinancialYearAsync(companyId, dto.FinancialYearId);
            var party = await _context.Parties.FirstOrDefaultAsync(p => p.Id == dto.PartyId && p.CompanyId == companyId && p.IsActive);
            if (party == null) throw new ArgumentException("Party not found or does not belong to this company.");

            if (dto.WarehouseId.HasValue)
            {
                bool warehouseValid = await _context.Warehouses.AnyAsync(w =>
                    w.Id == dto.WarehouseId.Value && w.CompanyId == companyId && w.IsActive);
                if (!warehouseValid)
                    throw new ArgumentException("Warehouse not found or inactive for this company.");
            }

            var productIds = dto.Items.Select(i => i.ProductId).Distinct().ToList();
            var products = await _context.Products
                .Where(p => p.CompanyId == companyId && productIds.Contains(p.Id))
                .ToDictionaryAsync(p => p.Id);
            if (products.Count != productIds.Count)
                throw new ArgumentException("One or more products were not found in this company.");

            string prefixCode = GetSequenceDocType(orderType);
            string orderNo = !string.IsNullOrWhiteSpace(dto.OrderNo)
                ? dto.OrderNo.Trim()
                : await _sequenceService.GetNextDocumentNumberAsync(companyId, fy.Id, prefixCode, fy.YearName);

            if (!orderNo.StartsWith(prefixCode + "-", StringComparison.OrdinalIgnoreCase) && string.IsNullOrWhiteSpace(dto.OrderNo))
            {
                orderNo = $"{prefixCode}-{orderNo}";
            }

            var status = string.Equals(dto.Status?.Trim(), "Confirmed", StringComparison.OrdinalIgnoreCase)
                ? "Confirmed"
                : "Draft";

            var order = new TradeOrder
            {
                CompanyId = companyId,
                FinancialYearId = fy.Id,
                OrderType = orderType,
                OrderNo = orderNo,
                OrderDate = DateTime.SpecifyKind(dto.OrderDate, DateTimeKind.Utc),
                ValidUntilDate = dto.ValidUntilDate.HasValue
                    ? DateTime.SpecifyKind(dto.ValidUntilDate.Value, DateTimeKind.Utc)
                    : null,
                PartyId = party.Id,
                WarehouseId = dto.WarehouseId,
                Status = status,
                Notes = dto.Notes?.Trim() ?? string.Empty,
                CreatedAt = DateTime.UtcNow,
                CreatedBy = username,
                Items = new List<TradeOrderItem>()
            };

            PopulateItemsAndTotals(order, dto.Items, companyId);

            _context.TradeOrders.Add(order);
            await _context.SaveChangesAsync();

            return (await GetOrderAsync(order.Id, companyId))!;
        }

        public async Task<TradeOrderDto> UpdateOrderAsync(int id, TradeOrderCreateUpdateDto dto, int companyId, string username)
        {
            var existing = await _context.TradeOrders
                .Include(o => o.Items)
                .FirstOrDefaultAsync(o => o.Id == id && o.CompanyId == companyId);

            if (existing == null)
                throw new KeyNotFoundException($"Order #{id} not found.");
            if (existing.IsCancelled || string.Equals(existing.Status, "Cancelled", StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException("Cannot edit a cancelled order.");
            if (string.Equals(existing.Status, "Converted", StringComparison.OrdinalIgnoreCase) || existing.ConvertedInvoiceId.HasValue)
                throw new InvalidOperationException("Cannot edit an order that has already been converted to an invoice.");

            var orderType = NormalizeOrderType(dto.OrderType);
            ValidateOrderDto(dto, orderType);
            DateValidationHelper.ValidateRequiredDate(dto.OrderDate, "OrderDate");
            DateValidationHelper.ValidateOptionalDate(dto.ValidUntilDate, "ValidUntilDate");

            var party = await _context.Parties.FirstOrDefaultAsync(p => p.Id == dto.PartyId && p.CompanyId == companyId && p.IsActive);
            if (party == null) throw new ArgumentException("Party not found or does not belong to this company.");

            if (dto.WarehouseId.HasValue)
            {
                bool warehouseValid = await _context.Warehouses.AnyAsync(w =>
                    w.Id == dto.WarehouseId.Value && w.CompanyId == companyId && w.IsActive);
                if (!warehouseValid)
                    throw new ArgumentException("Warehouse not found or inactive for this company.");
            }

            var productIds = dto.Items.Select(i => i.ProductId).Distinct().ToList();
            var productsCount = await _context.Products.CountAsync(p => p.CompanyId == companyId && productIds.Contains(p.Id));
            if (productsCount != productIds.Count)
                throw new ArgumentException("One or more products were not found in this company.");

            existing.OrderType = orderType;
            if (!string.IsNullOrWhiteSpace(dto.OrderNo))
                existing.OrderNo = dto.OrderNo.Trim();
            existing.OrderDate = DateTime.SpecifyKind(dto.OrderDate, DateTimeKind.Utc);
            existing.ValidUntilDate = dto.ValidUntilDate.HasValue
                ? DateTime.SpecifyKind(dto.ValidUntilDate.Value, DateTimeKind.Utc)
                : null;
            existing.PartyId = party.Id;
            existing.WarehouseId = dto.WarehouseId;
            existing.Status = string.Equals(dto.Status?.Trim(), "Confirmed", StringComparison.OrdinalIgnoreCase)
                ? "Confirmed"
                : "Draft";
            existing.Notes = dto.Notes?.Trim() ?? string.Empty;
            existing.UpdatedAt = DateTime.UtcNow;

            if (existing.Items != null && existing.Items.Count > 0)
            {
                _context.TradeOrderItems.RemoveRange(existing.Items);
                existing.Items.Clear();
            }
            else
            {
                existing.Items = new List<TradeOrderItem>();
            }

            PopulateItemsAndTotals(existing, dto.Items, companyId);
            await _context.SaveChangesAsync();

            return (await GetOrderAsync(existing.Id, companyId))!;
        }

        public async Task CancelOrderAsync(int id, int companyId, string username)
        {
            var existing = await _context.TradeOrders
                .FirstOrDefaultAsync(o => o.Id == id && o.CompanyId == companyId);

            if (existing == null)
                throw new KeyNotFoundException($"Order #{id} not found.");
            if (existing.IsCancelled)
                throw new InvalidOperationException("Order is already cancelled.");
            if (string.Equals(existing.Status, "Converted", StringComparison.OrdinalIgnoreCase) || existing.ConvertedInvoiceId.HasValue)
                throw new InvalidOperationException("Cannot cancel an order that has already been converted to an invoice.");

            existing.IsCancelled = true;
            existing.Status = "Cancelled";
            existing.UpdatedAt = DateTime.UtcNow;

            _context.AuditLogs.Add(new AuditLog
            {
                CompanyId = companyId,
                Username = username,
                ActorId = username,
                ActorType = ActorType.User,
                Action = "CancelTradeOrder",
                EntityType = nameof(TradeOrder),
                EntityId = existing.Id,
                NewValues = $"{{\"OrderNo\":\"{existing.OrderNo}\",\"Status\":\"Cancelled\"}}",
                Timestamp = DateTime.UtcNow
            });

            await _context.SaveChangesAsync();
        }

        public async Task<ConvertOrderToInvoiceResponseDto> ConvertToInvoiceAsync(
            int id,
            ConvertOrderToInvoiceRequestDto request,
            int companyId,
            string username)
        {
            var ownsTransaction = _context.Database.CurrentTransaction == null;
            using var transaction = ownsTransaction ? await _context.Database.BeginTransactionAsync() : null;
            try
            {
                if (_context.Database.IsRelational())
                {
                    await _context.Database.ExecuteSqlInterpolatedAsync($@"
                        SELECT ""Id"" FROM ""TradeOrders""
                        WHERE ""Id"" = {id} AND ""CompanyId"" = {companyId}
                        FOR UPDATE");
                }

                var order = await _context.TradeOrders
                    .Include(o => o.Party)
                    .Include(o => o.Company)
                    .Include(o => o.Items!)
                        .ThenInclude(it => it.Product)
                    .FirstOrDefaultAsync(o => o.Id == id && o.CompanyId == companyId);

                if (order == null)
                    throw new KeyNotFoundException($"Order #{id} not found.");
                if (order.IsCancelled || string.Equals(order.Status, "Cancelled", StringComparison.OrdinalIgnoreCase))
                    throw new InvalidOperationException("Cannot convert a cancelled order.");
                if (string.Equals(order.Status, "Converted", StringComparison.OrdinalIgnoreCase) || order.ConvertedInvoiceId.HasValue)
                    throw new InvalidOperationException("This order has already been converted to an invoice.");
                if (order.Items == null || order.Items.Count == 0)
                    throw new InvalidOperationException("Order has no line items to convert.");

                bool isPurchase = string.Equals(order.OrderType, "PurchaseOrder", StringComparison.OrdinalIgnoreCase) ||
                                  string.Equals(order.OrderType, "GRN", StringComparison.OrdinalIgnoreCase);

                string invoiceType = isPurchase ? "Purchase" : "Sales";
                DateValidationHelper.ValidateOptionalDate(request.InvoiceDate, "InvoiceDate");
                DateTime invoiceDate = DateTime.SpecifyKind((request.InvoiceDate ?? DateTime.UtcNow).Date, DateTimeKind.Utc);
                int resolvedWarehouseId = await WarehouseResolutionHelper.ResolveWarehouseIdAsync(_context, companyId, order.WarehouseId);
                string paymentMode = string.Equals(request.PaymentMode?.Trim(), "Cash", StringComparison.OrdinalIgnoreCase)
                    ? "Cash"
                    : "Credit";

                string placeOfSupply = !string.IsNullOrWhiteSpace(order.Party?.StateCode)
                    ? order.Party!.StateCode
                    : (order.Company?.StateCode ?? string.Empty);

                var remarkParts = new List<string> { paymentMode, $"Converted from {order.OrderNo}" };
                if (!string.IsNullOrWhiteSpace(order.Notes))
                    remarkParts.Add(order.Notes);

                var invoiceCreateDto = new InvoiceCreateDto
                {
                    CompanyId = companyId,
                    FinancialYearId = order.FinancialYearId,
                    WarehouseId = resolvedWarehouseId,
                    InvoiceType = invoiceType,
                    InvoiceDate = invoiceDate,
                    DueDate = paymentMode == "Cash"
                        ? invoiceDate
                        : invoiceDate.AddDays(order.Party?.CreditDays ?? 0),
                    PartyId = order.PartyId,
                    SettlementMode = paymentMode,
                    PlaceOfSupply = placeOfSupply,
                    Remarks = string.Join(" | ", remarkParts),
                    AllowNegativeStock = request.AllowNegativeStock,
                    Items = order.Items.Select(it =>
                    {
                        decimal salePrice = it.Product?.SalePrice ?? 0m;
                        bool priceOverridden = !isPurchase && salePrice > 0m && it.Rate != salePrice;
                        return new InvoiceItemCreateDto
                        {
                            ProductId = it.ProductId,
                            Quantity = it.Quantity,
                            FreeQuantity = it.FreeQuantity,
                            Rate = it.Rate,
                            Discount = it.Discount,
                            GSTPercent = it.GSTPercent,
                            Amount = it.LineTotal,
                            IsPriceOverridden = priceOverridden,
                            OverrideReason = priceOverridden ? $"Quoted on {order.OrderNo}" : string.Empty
                        };
                    }).ToList()
                };

                int createdInvoiceId = await _invoiceService.CreateInvoiceAsync(
                    invoiceCreateDto,
                    companyId,
                    username,
                    canOverridePrice: true);

                order.Status = "Converted";
                order.ConvertedInvoiceId = createdInvoiceId;
                order.UpdatedAt = DateTime.UtcNow;

                _context.AuditLogs.Add(new AuditLog
                {
                    CompanyId = companyId,
                    Username = username,
                    ActorId = username,
                    ActorType = ActorType.User,
                    Action = "ConvertOrderToInvoice",
                    EntityType = nameof(TradeOrder),
                    EntityId = order.Id,
                    NewValues = $"{{\"OrderNo\":\"{order.OrderNo}\",\"ConvertedInvoiceId\":{createdInvoiceId}}}",
                    Timestamp = DateTime.UtcNow
                });

                await _context.SaveChangesAsync();

                if (transaction != null)
                    await transaction.CommitAsync();

                var updatedOrder = (await GetOrderAsync(order.Id, companyId))!;
                var invoiceDetails = (await _invoiceService.GetInvoiceDetailsAsync(createdInvoiceId, companyId))!;

                return new ConvertOrderToInvoiceResponseDto
                {
                    Order = updatedOrder,
                    Invoice = invoiceDetails
                };
            }
            catch
            {
                if (transaction != null)
                    await transaction.RollbackAsync();
                throw;
            }
        }

        private async Task<Domain.Accounting.FinancialYear> ResolveFinancialYearAsync(int companyId, int requestedFyId)
        {
            if (requestedFyId > 0)
            {
                var fy = await _context.FinancialYears.FirstOrDefaultAsync(f => f.Id == requestedFyId && f.CompanyId == companyId);
                if (fy != null) return fy;
            }
            var active = await _context.FinancialYears
                .Where(f => f.CompanyId == companyId && !f.IsClosed)
                .OrderByDescending(f => f.IsCurrent)
                .ThenByDescending(f => f.StartDate)
                .FirstOrDefaultAsync();
            return active ?? throw new InvalidOperationException("No active Financial Year found for this company.");
        }

        private static void ValidateOrderDto(TradeOrderCreateUpdateDto dto, string orderType)
        {
            if (!ValidOrderTypes.Contains(orderType))
                throw new ArgumentException($"Unsupported OrderType '{dto.OrderType}'.");
            if (dto.Items == null || dto.Items.Count == 0)
                throw new ArgumentException("At least one item is required.");
            foreach (var it in dto.Items)
            {
                if (it.Quantity <= 0)
                    throw new ArgumentException("Item quantity must be greater than zero.");
                if (it.Rate < 0)
                    throw new ArgumentException("Item rate cannot be negative.");
                if (it.Discount < 0 || it.Discount > it.Quantity * it.Rate)
                    throw new ArgumentException("Item discount cannot be negative or exceed line gross value.");
                if (it.GSTPercent < 0 || it.GSTPercent > 100)
                    throw new ArgumentException("GST percent must be between 0 and 100.");
            }
        }

        private static void PopulateItemsAndTotals(TradeOrder order, List<TradeOrderItemCreateDto> itemDtos, int companyId)
        {
            decimal gross = 0m;
            decimal discount = 0m;
            decimal tax = 0m;
            decimal net = 0m;

            foreach (var it in itemDtos)
            {
                decimal lineGross = Round2(it.Quantity * it.Rate);
                decimal lineDisc = Round2(it.Discount);
                decimal lineTaxable = Round2(lineGross - lineDisc);
                decimal lineTax = Round2(lineTaxable * (it.GSTPercent / 100m));
                decimal lineTotal = Round2(lineTaxable + lineTax);

                order.Items!.Add(new TradeOrderItem
                {
                    CompanyId = companyId,
                    ProductId = it.ProductId,
                    Quantity = Round2(it.Quantity),
                    FreeQuantity = Round2(it.FreeQuantity),
                    Rate = Round2(it.Rate),
                    Discount = lineDisc,
                    GSTPercent = Round2(it.GSTPercent),
                    TaxAmount = lineTax,
                    LineTotal = lineTotal
                });

                gross += lineGross;
                discount += lineDisc;
                tax += lineTax;
                net += lineTotal;
            }

            order.GrossAmount = Round2(gross);
            order.DiscountAmount = Round2(discount);
            order.TaxAmount = Round2(tax);
            order.NetAmount = Round2(net);
        }

        private static string NormalizeOrderType(string? orderType)
        {
            var trimmed = (orderType ?? string.Empty).Trim();
            return trimmed.ToLowerInvariant() switch
            {
                "quotation" or "qtn" => "Quotation",
                "salesorder" or "sales order" or "so" => "SalesOrder",
                "deliverychallan" or "delivery challan" or "dc" => "DeliveryChallan",
                "purchaseorder" or "purchase order" or "po" => "PurchaseOrder",
                "grn" => "GRN",
                _ => trimmed
            };
        }

        private static string GetSequenceDocType(string orderType) => orderType switch
        {
            "Quotation" => "QTN",
            "SalesOrder" => "SO",
            "DeliveryChallan" => "DC",
            "PurchaseOrder" => "PO",
            "GRN" => "GRN",
            _ => "ORD"
        };

        private static decimal Round2(decimal value) => Math.Round(value, 2, MidpointRounding.AwayFromZero);

        private static TradeOrderDto MapToDto(TradeOrder o) => new()
        {
            Id = o.Id,
            CompanyId = o.CompanyId,
            FinancialYearId = o.FinancialYearId,
            OrderType = o.OrderType,
            OrderNo = o.OrderNo,
            OrderDate = o.OrderDate,
            ValidUntilDate = o.ValidUntilDate,
            PartyId = o.PartyId,
            PartyName = o.Party?.PartyName ?? string.Empty,
            WarehouseId = o.WarehouseId,
            WarehouseName = o.Warehouse?.WarehouseName,
            Status = o.Status,
            GrossAmount = o.GrossAmount,
            DiscountAmount = o.DiscountAmount,
            TaxAmount = o.TaxAmount,
            NetAmount = o.NetAmount,
            Notes = o.Notes,
            ConvertedInvoiceId = o.ConvertedInvoiceId,
            ConvertedInvoiceNo = o.ConvertedInvoice?.InvoiceNo,
            IsCancelled = o.IsCancelled,
            CreatedAt = o.CreatedAt,
            Items = o.Items?.Select(it => new TradeOrderItemDto
            {
                Id = it.Id,
                ProductId = it.ProductId,
                ProductName = it.Product?.ProductName ?? string.Empty,
                ProductCode = it.Product?.ProductCode ?? string.Empty,
                Unit = it.Product?.Unit ?? "PCS",
                HSNCode = it.Product?.HSNCode ?? string.Empty,
                Quantity = it.Quantity,
                FreeQuantity = it.FreeQuantity,
                Rate = it.Rate,
                Discount = it.Discount,
                GSTPercent = it.GSTPercent,
                TaxAmount = it.TaxAmount,
                LineTotal = it.LineTotal
            }).ToList() ?? []
        };
    }
}
