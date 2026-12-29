using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.EntityFrameworkCore;
using CheckBook.Application.Reports.Inventory.DTOs;
using CheckBook.Application.Reports.Inventory.Interfaces;
using CheckBook.Infrastructure.Common.Helpers;
using CheckBook.Infrastructure.Persistence;

namespace CheckBook.Infrastructure.Inventory.Reports.Services
{
    public class StockStatementService(ApplicationDbContext context) : IStockStatementService
    {
        private readonly ApplicationDbContext _context = context;

        public async Task<IEnumerable<StockStatementDto>> GetStockStatementAsync(int companyId, DateTime fromDate, DateTime toDate, string? category = null)
        {
            var fromUtc = UtcDateRange.ToUtcStart(fromDate);
            var toUtc = UtcDateRange.ToUtcEnd(toDate);

            // Performance Rule: Single query, projection
            var productsQuery = _context.Products
                .AsNoTracking()
                .Where(p => p.CompanyId == companyId && p.IsStockItem && p.IsActive);
            
            if (!string.IsNullOrEmpty(category))
            {
                productsQuery = productsQuery.Where(p => p.Category == category);
            }

            var products = await productsQuery
                .Select(p => new
                {
                    p.Id,
                    p.ProductCode,
                    p.ProductName,
                    p.Category,
                    p.Unit,
                    // Subquery for Opening Qty (Inwards - Outwards before fromUtc)
                    OpeningInward = _context.InventoryLayers
                        .Where(l => l.CompanyId == companyId &&
                                    !l.IsCancelled &&
                                    (l.InvoiceItem == null || l.InvoiceItem.Invoice == null || !l.InvoiceItem.Invoice.IsCancelled) &&
                                    l.ProductId == p.Id &&
                                    l.LayerDate < fromUtc)
                        .Sum(l => (decimal?)l.OriginalQty) ?? 0m,
                    OpeningOutward = (_context.FIFOAllocations
                        .Where(a => a.CompanyId == companyId &&
                                    !a.InventoryLayer!.IsCancelled &&
                                    a.InventoryLayer.ProductId == p.Id &&
                                    a.SaleInvoiceItem != null &&
                                    !a.SaleInvoiceItem.Invoice!.IsCancelled &&
                                    a.SaleInvoiceItem.Invoice.InvoiceDate < fromUtc)
                        .Sum(a => (decimal?)a.Quantity) ?? 0m) +
                        (_context.FIFOAllocations
                        .Where(a => a.CompanyId == companyId &&
                                    !a.InventoryLayer!.IsCancelled &&
                                    a.InventoryLayer.ProductId == p.Id &&
                                    a.StockAdjustmentLine != null &&
                                    !a.StockAdjustmentLine.StockAdjustment!.IsCancelled &&
                                    a.StockAdjustmentLine.StockAdjustment.AdjustmentDate < fromUtc)
                        .Sum(a => (decimal?)a.Quantity) ?? 0m) +
                        (_context.FIFOAllocations
                        .Where(a => a.CompanyId == companyId &&
                                    !a.InventoryLayer!.IsCancelled &&
                                    a.InventoryLayer.ProductId == p.Id &&
                                    a.StockTransferLine != null &&
                                    a.StockTransferLine.StockTransfer != null &&
                                    a.StockTransferLine.StockTransfer.Status != "Cancelled" &&
                                    a.StockTransferLine.StockTransfer.TransferDate < fromUtc)
                        .Sum(a => (decimal?)a.Quantity) ?? 0m),

                    // Period Inwards (Purchases + Increases)
                    PeriodInward = _context.InventoryLayers
                        .Where(l => l.CompanyId == companyId &&
                                    !l.IsCancelled &&
                                    (l.InvoiceItem == null || l.InvoiceItem.Invoice == null || !l.InvoiceItem.Invoice.IsCancelled) &&
                                    l.ProductId == p.Id &&
                                    l.LayerDate >= fromUtc &&
                                    l.LayerDate <= toUtc)
                        .Sum(l => (decimal?)l.OriginalQty) ?? 0m,

                    // Period Outwards (Sales + Decreases)
                    PeriodOutward = (_context.FIFOAllocations
                        .Where(a => a.CompanyId == companyId &&
                                    !a.InventoryLayer!.IsCancelled &&
                                    a.InventoryLayer.ProductId == p.Id &&
                                    a.SaleInvoiceItem != null &&
                                    !a.SaleInvoiceItem.Invoice!.IsCancelled &&
                                    a.SaleInvoiceItem.Invoice.InvoiceDate >= fromUtc &&
                                    a.SaleInvoiceItem.Invoice.InvoiceDate <= toUtc)
                        .Sum(a => (decimal?)a.Quantity) ?? 0m) +
                        (_context.FIFOAllocations
                        .Where(a => a.CompanyId == companyId &&
                                    !a.InventoryLayer!.IsCancelled &&
                                    a.InventoryLayer.ProductId == p.Id &&
                                    a.StockAdjustmentLine != null &&
                                    !a.StockAdjustmentLine.StockAdjustment!.IsCancelled &&
                                    a.StockAdjustmentLine.StockAdjustment.AdjustmentDate >= fromUtc &&
                                    a.StockAdjustmentLine.StockAdjustment.AdjustmentDate <= toUtc)
                        .Sum(a => (decimal?)a.Quantity) ?? 0m) +
                        (_context.FIFOAllocations
                        .Where(a => a.CompanyId == companyId &&
                                    !a.InventoryLayer!.IsCancelled &&
                                    a.InventoryLayer.ProductId == p.Id &&
                                    a.StockTransferLine != null &&
                                    a.StockTransferLine.StockTransfer != null &&
                                    a.StockTransferLine.StockTransfer.Status != "Cancelled" &&
                                    a.StockTransferLine.StockTransfer.TransferDate >= fromUtc &&
                                    a.StockTransferLine.StockTransfer.TransferDate <= toUtc)
                        .Sum(a => (decimal?)a.Quantity) ?? 0m),
                })
                .ToListAsync();

            var productIds = products.Select(p => p.Id).ToList();
            var layers = productIds.Count == 0
                ? []
                : await _context.InventoryLayers
                    .AsNoTracking()
                    .Where(l => l.CompanyId == companyId &&
                                !l.IsCancelled &&
                                (l.InvoiceItem == null || l.InvoiceItem.Invoice == null || !l.InvoiceItem.Invoice.IsCancelled) &&
                                productIds.Contains(l.ProductId) &&
                                l.LayerDate <= toUtc)
                    .Select(l => new
                    {
                        l.Id,
                        l.ProductId,
                        l.OriginalQty,
                        l.CostPrice
                    })
                    .ToListAsync();

            var layerIds = layers.Select(l => l.Id).ToList();
            var allocatedByLayer = layerIds.Count == 0
                ? new Dictionary<int, decimal>()
                : (await _context.FIFOAllocations
                    .AsNoTracking()
                    .Where(a => a.CompanyId == companyId &&
                                layerIds.Contains(a.InventoryLayerId) &&
                                !(a.SaleInvoiceItem != null && a.SaleInvoiceItem.Invoice != null && a.SaleInvoiceItem.Invoice.IsCancelled) &&
                                ((a.SaleInvoiceItem != null && a.SaleInvoiceItem.Invoice!.InvoiceDate <= toUtc) ||
                                 (a.StockAdjustmentLine != null && !a.StockAdjustmentLine.StockAdjustment!.IsCancelled && a.StockAdjustmentLine.StockAdjustment.AdjustmentDate <= toUtc) ||
                                 (a.StockTransferLine != null && a.StockTransferLine.StockTransfer != null && a.StockTransferLine.StockTransfer.Status != "Cancelled" && a.StockTransferLine.StockTransfer.TransferDate <= toUtc)))
                    .GroupBy(a => a.InventoryLayerId)
                    .Select(g => new { LayerId = g.Key, Qty = g.Sum(x => x.Quantity) })
                    .ToListAsync())
                    .ToDictionary(x => x.LayerId, x => x.Qty);

            var closingValueByProduct = layers
                .GroupBy(l => l.ProductId)
                .ToDictionary(
                    g => g.Key,
                    g => g.Sum(l =>
                    {
                        allocatedByLayer.TryGetValue(l.Id, out var allocQty);
                        decimal rem = Math.Max(0m, l.OriginalQty - allocQty);
                        return rem * l.CostPrice;
                    }));

            // Reconcile unallocated Sales / PurchaseReturn outward (e.g. allowNegativeStock=true before layers existed)
            var outwardInvoiceItems = productIds.Count == 0
                ? []
                : await _context.InvoiceItems
                    .AsNoTracking()
                    .Where(ii => productIds.Contains(ii.ProductId) &&
                                 ii.Invoice != null &&
                                 ii.Invoice.CompanyId == companyId &&
                                 !ii.Invoice.IsCancelled &&
                                 (ii.Invoice.InvoiceType == "Sales" || ii.Invoice.InvoiceType == "PurchaseReturn") &&
                                 ii.Invoice.InvoiceDate <= toUtc)
                    .Select(ii => new
                    {
                        ii.Id,
                        ii.ProductId,
                        ii.Invoice!.InvoiceDate,
                        TotalQty = ii.Quantity + ii.FreeQuantity
                    })
                    .ToListAsync();

            var outwardItemIds = outwardInvoiceItems.Select(x => x.Id).ToList();
            var allocatedByOutwardItem = outwardItemIds.Count == 0
                ? new Dictionary<int, decimal>()
                : (await _context.FIFOAllocations
                    .AsNoTracking()
                    .Where(a => a.CompanyId == companyId &&
                                a.SaleInvoiceItemId.HasValue &&
                                outwardItemIds.Contains(a.SaleInvoiceItemId.Value) &&
                                a.InventoryLayer != null &&
                                !a.InventoryLayer.IsCancelled)
                    .GroupBy(a => a.SaleInvoiceItemId!.Value)
                    .Select(g => new { ItemId = g.Key, Qty = g.Sum(x => x.Quantity) })
                    .ToListAsync())
                    .ToDictionary(x => x.ItemId, x => x.Qty);

            var unallocatedOpeningOutward = new Dictionary<int, decimal>();
            var unallocatedPeriodOutward = new Dictionary<int, decimal>();
            foreach (var item in outwardInvoiceItems)
            {
                allocatedByOutwardItem.TryGetValue(item.Id, out var allocQty);
                decimal unallocatedQty = item.TotalQty - allocQty;
                if (unallocatedQty <= 0m) continue;

                var target = item.InvoiceDate < fromUtc
                    ? unallocatedOpeningOutward
                    : unallocatedPeriodOutward;
                target[item.ProductId] = target.GetValueOrDefault(item.ProductId) + unallocatedQty;
            }

            return products.Select(p => {
                unallocatedOpeningOutward.TryGetValue(p.Id, out var extraOpeningOutward);
                unallocatedPeriodOutward.TryGetValue(p.Id, out var extraPeriodOutward);
                var opening = p.OpeningInward - (p.OpeningOutward + extraOpeningOutward);
                var outward = p.PeriodOutward + extraPeriodOutward;
                var closing = opening + p.PeriodInward - outward;
                closingValueByProduct.TryGetValue(p.Id, out var closingValue);
                return new StockStatementDto
                {
                    ProductId = p.Id,
                    ProductCode = p.ProductCode ?? "",
                    ProductName = p.ProductName,
                    Category = p.Category ?? "",
                    Unit = p.Unit ?? "",
                    OpeningQty = opening,
                    InwardQty = p.PeriodInward,
                    OutwardQty = outward,
                    ClosingQty = closing,
                    ClosingValue = closingValue
                };
            });
        }
    }
}
