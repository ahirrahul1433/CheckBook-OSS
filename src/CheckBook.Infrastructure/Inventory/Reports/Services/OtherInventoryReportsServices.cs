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
    public class StockValuationService(ApplicationDbContext context) : IStockValuationService
    {
        private readonly ApplicationDbContext _context = context;

        public async Task<IEnumerable<StockValuationDto>> GetStockValuationAsync(int companyId, DateTime asOfDate, string? category = null)
        {
            var asOfUtc = UtcDateRange.ToUtcEnd(asOfDate);
            var query = _context.Products
                .AsNoTracking()
                .Where(p => p.CompanyId == companyId && p.IsStockItem && p.IsActive);
            if (!string.IsNullOrEmpty(category)) query = query.Where(p => p.Category == category);

            var products = await query
                .Select(p => new
                {
                    p.Id,
                    p.ProductCode,
                    p.ProductName,
                    p.Category
                })
                .ToListAsync();

            if (products.Count == 0)
                return new List<StockValuationDto>();

            var productIds = products.Select(p => p.Id).ToList();

            var layers = await _context.InventoryLayers
                .AsNoTracking()
                .Where(l => l.CompanyId == companyId
                    && !l.IsCancelled
                    && productIds.Contains(l.ProductId)
                    && l.LayerDate <= asOfUtc)
                .Select(l => new
                {
                    l.Id,
                    l.ProductId,
                    l.OriginalQty,
                    l.RemainingQty,
                    l.CostPrice
                })
                .ToListAsync();

            var consumedAfterAsOfByLayer = new Dictionary<int, decimal>();
            if (layers.Count > 0)
            {
                var layerIds = layers.Select(l => l.Id).ToList();
                var allocations = await _context.FIFOAllocations
                    .AsNoTracking()
                    .Where(a => a.CompanyId == companyId && layerIds.Contains(a.InventoryLayerId))
                    .Select(a => new
                    {
                        a.InventoryLayerId,
                        a.Quantity,
                        SaleInvoiceDate = a.SaleInvoiceItem != null && a.SaleInvoiceItem.Invoice != null && !a.SaleInvoiceItem.Invoice.IsCancelled
                            ? (DateTime?)a.SaleInvoiceItem.Invoice.InvoiceDate
                            : null,
                        TransferDate = a.StockTransferLine != null && a.StockTransferLine.StockTransfer != null && a.StockTransferLine.StockTransfer.Status != "Cancelled"
                            ? (DateTime?)a.StockTransferLine.StockTransfer.TransferDate
                            : null,
                        AdjustmentDate = a.StockAdjustmentLine != null && a.StockAdjustmentLine.StockAdjustment != null && !a.StockAdjustmentLine.StockAdjustment.IsCancelled
                            ? (DateTime?)a.StockAdjustmentLine.StockAdjustment.AdjustmentDate
                            : null
                    })
                    .ToListAsync();

                foreach (var alloc in allocations)
                {
                    var allocDate = alloc.SaleInvoiceDate ?? alloc.TransferDate ?? alloc.AdjustmentDate;
                    if (allocDate.HasValue && allocDate.Value > asOfUtc)
                    {
                        consumedAfterAsOfByLayer[alloc.InventoryLayerId] =
                            consumedAfterAsOfByLayer.TryGetValue(alloc.InventoryLayerId, out var existing)
                                ? existing + alloc.Quantity
                                : alloc.Quantity;
                    }
                }
            }

            var layersByProduct = layers.GroupBy(l => l.ProductId).ToDictionary(g => g.Key, g => g.ToList());

            var result = new List<StockValuationDto>(products.Count);
            foreach (var p in products)
            {
                decimal totalQty = 0m;
                decimal totalValue = 0m;

                if (layersByProduct.TryGetValue(p.Id, out var prodLayers))
                {
                    foreach (var layer in prodLayers)
                    {
                        consumedAfterAsOfByLayer.TryGetValue(layer.Id, out var consumedAfterAsOf);
                        decimal rawQty = Math.Max(0m, layer.RemainingQty + consumedAfterAsOf);
                        decimal qtyAsOf = layer.OriginalQty > 0m ? Math.Min(layer.OriginalQty, rawQty) : rawQty;
                        totalQty += qtyAsOf;
                        totalValue += qtyAsOf * layer.CostPrice;
                    }
                }

                decimal avgCost = totalQty > 0m ? totalValue / totalQty : 0m;

                result.Add(new StockValuationDto
                {
                    ProductId = p.Id,
                    ProductCode = p.ProductCode ?? "",
                    ProductName = p.ProductName,
                    Category = p.Category ?? "",
                    CurrentStock = totalQty,
                    AvgCostPrice = avgCost,
                    TotalValue = totalValue
                });
            }
            return result;
        }
    }

    public class NonMovingStockService(ApplicationDbContext context) : INonMovingStockService
    {
        private readonly ApplicationDbContext _context = context;

        public async Task<IEnumerable<NonMovingStockDto>> GetNonMovingStockAsync(int companyId, int minDaysInactive)
        {
            var thresholdDate = DateTime.UtcNow.AddDays(-minDaysInactive);

            var result = await _context.Products
                .AsNoTracking()
                .Where(p => p.CompanyId == companyId && p.IsStockItem && p.IsActive && p.CurrentStock > 0)
                .Select(p => new
                {
                    p.Id,
                    p.ProductCode,
                    p.ProductName,
                    p.Category,
                    p.CurrentStock,
                    LastSaleDate = _context.InvoiceItems
                        .Where(i => i.ProductId == p.Id &&
                                    i.Invoice!.CompanyId == companyId &&
                                    !i.Invoice.IsCancelled &&
                                    i.Invoice.InvoiceType == "Sales")
                        .Max(i => (DateTime?)i.Invoice!.InvoiceDate)
                })
                .Where(p => p.LastSaleDate == null || p.LastSaleDate < thresholdDate)
                .ToListAsync();

            return result.Select(p => new NonMovingStockDto
            {
                ProductId = p.Id,
                ProductCode = p.ProductCode ?? "",
                ProductName = p.ProductName,
                Category = p.Category ?? "",
                CurrentStock = p.CurrentStock,
                LastTransactionDate = p.LastSaleDate,
                DaysSinceLastTransaction = p.LastSaleDate.HasValue ? (int)(DateTime.UtcNow - p.LastSaleDate.Value).TotalDays : minDaysInactive
            });
        }
    }

    public class ReorderLevelReportService(ApplicationDbContext context) : IReorderLevelReportService
    {
        private readonly ApplicationDbContext _context = context;

        public async Task<IEnumerable<ReorderLevelDto>> GetReorderLevelReportAsync(int companyId)
        {
            return await _context.Products
                .Where(p => p.CompanyId == companyId && p.IsStockItem && p.IsActive && p.CurrentStock < p.ReorderLevel)
                .Select(p => new ReorderLevelDto
                {
                    ProductId = p.Id,
                    ProductCode = p.ProductCode ?? "",
                    ProductName = p.ProductName,
                    Category = p.Category ?? "",
                    CurrentStock = p.CurrentStock,
                    ReorderLevel = p.ReorderLevel,
                    Shortfall = p.ReorderLevel - p.CurrentStock
                })
                .ToListAsync();
        }
    }

    public class ItemWiseGrossProfitService(ApplicationDbContext context) : IItemWiseGrossProfitService
    {
        private readonly ApplicationDbContext _context = context;

        public async Task<IEnumerable<ItemWiseGrossProfitDto>> GetItemWiseGrossProfitAsync(int companyId, DateTime fromDate, DateTime toDate, string? category = null)
        {
            var fromUtc = UtcDateRange.ToUtcStart(fromDate);
            var toUtc = UtcDateRange.ToUtcEnd(toDate);

            var query = _context.InvoiceItems
                .AsNoTracking()
                .Where(i => i.Invoice!.CompanyId == companyId && i.Invoice.InvoiceType == "Sales" && !i.Invoice.IsCancelled && i.Invoice.InvoiceDate >= fromUtc && i.Invoice.InvoiceDate <= toUtc);
            
            if (!string.IsNullOrEmpty(category))
            {
                query = query.Where(i => i.Product!.Category == category);
            }

            var sales = await query
                .GroupBy(i => new { i.ProductId, i.Product!.ProductCode, i.Product.ProductName, i.Product.Category })
                .Select(g => new
                {
                    g.Key.ProductId,
                    g.Key.ProductCode,
                    g.Key.ProductName,
                    g.Key.Category,
                    SaleQty = g.Sum(i => i.Quantity),
                    SaleValue = g.Sum(i => (i.Quantity * i.Rate) - i.Discount),
                    COGS = _context.FIFOAllocations
                        .Where(a => a.CompanyId == companyId &&
                                    !a.InventoryLayer!.IsCancelled &&
                                    a.SaleInvoiceItem != null &&
                                    a.SaleInvoiceItem.ProductId == g.Key.ProductId &&
                                    a.SaleInvoiceItem.Invoice!.CompanyId == companyId &&
                                    a.SaleInvoiceItem.Invoice.InvoiceType == "Sales" &&
                                    !a.SaleInvoiceItem.Invoice.IsCancelled &&
                                    a.SaleInvoiceItem.Invoice.InvoiceDate >= fromUtc &&
                                    a.SaleInvoiceItem.Invoice.InvoiceDate <= toUtc)
                        .Sum(a => a.Quantity * a.InventoryLayer!.CostPrice)
                })
                .ToListAsync();

            return sales.Select(s => {
                var gp = s.SaleValue - s.COGS;
                var gpMargin = s.SaleValue > 0 ? (gp / s.SaleValue) * 100 : 0;
                return new ItemWiseGrossProfitDto
                {
                    ProductId = s.ProductId,
                    ProductCode = s.ProductCode ?? "",
                    ProductName = s.ProductName,
                    Category = s.Category ?? "",
                    SaleQty = s.SaleQty,
                    SaleValue = s.SaleValue,
                    COGS = s.COGS,
                    GrossProfit = gp,
                    GPMarginPercent = gpMargin
                };
            });
        }
    }
}
