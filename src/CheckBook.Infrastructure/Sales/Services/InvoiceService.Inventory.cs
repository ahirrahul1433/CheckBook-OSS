using CheckBook.Domain.Common.Exceptions;
using CheckBook.Domain.Inventory;
using CheckBook.Domain.Sales;
using CheckBook.Infrastructure.Common.Helpers;
using Microsoft.EntityFrameworkCore;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;

namespace CheckBook.Infrastructure.Sales.Services
{
    public partial class InvoiceService
    {
        private async Task AcquireProductAndInventoryLocksAsync(
            int companyId,
            Dictionary<int, Product> products,
            bool lockAllLayersForProducts = false)
        {
            var stockProductIds = products.Values
                .Where(p => p.IsStockItem)
                .Select(p => p.Id)
                .OrderBy(id => id)
                .ToArray();

            if (stockProductIds.Length == 0)
                return;

            await _context.Database.ExecuteSqlInterpolatedAsync($@"
                SELECT ""Id"" FROM ""Products""
                WHERE ""CompanyId"" = {companyId}
                  AND ""Id"" = ANY({stockProductIds})
                ORDER BY ""Id""
                FOR UPDATE");

            if (lockAllLayersForProducts)
            {
                await _context.Database.ExecuteSqlInterpolatedAsync($@"
                    SELECT ""Id"" FROM ""InventoryLayers""
                    WHERE ""CompanyId"" = {companyId}
                      AND ""ProductId"" = ANY({stockProductIds})
                    ORDER BY ""Id""
                    FOR UPDATE");
            }
            else
            {
                await _context.Database.ExecuteSqlInterpolatedAsync($@"
                    SELECT ""Id"" FROM ""InventoryLayers""
                    WHERE ""CompanyId"" = {companyId}
                      AND ""ProductId"" = ANY({stockProductIds})
                      AND ""RemainingQty"" > 0
                    ORDER BY ""Id""
                    FOR UPDATE");
            }

            foreach (var pid in stockProductIds)
            {
                await _context.Entry(products[pid]).ReloadAsync();
            }
        }

        private async Task<decimal> UpdateInventoryAndFifoAsync(Invoice invoice, Dictionary<int, Product> products, int fyId, bool allowNegativeStock = false)
        {
            int warehouseId = invoice.WarehouseId
                ?? await WarehouseResolutionHelper.ResolveWarehouseIdAsync(_context, invoice.CompanyId ?? 0, null);
            invoice.WarehouseId = warehouseId;

            decimal totalCOGS = 0;
            foreach (var item in invoice.Items!)
            {
                var product = products[item.ProductId];
                if (!product.IsStockItem) continue;

                decimal totalQty = item.Quantity + item.FreeQuantity;

                if (invoice.InvoiceType == "Purchase")
                {
                    product.CurrentStock += totalQty;
                    decimal layerCost = item.TaxableAmount;
                    if (item.ItcEligibility == CheckBook.Domain.Taxation.ItcEligibility.Ineligible && !invoice.IsReverseCharge)
                    {
                        layerCost += item.CGSTAmount + item.SGSTAmount + item.IGSTAmount + item.CessAmount;
                    }
                    decimal unitCost = totalQty > 0 ? Math.Round(layerCost / totalQty, 4, MidpointRounding.AwayFromZero) : 0m;
                    _context.InventoryLayers.Add(new InventoryLayer
                    {
                        CompanyId = invoice.CompanyId,
                        WarehouseId = warehouseId,
                        FinancialYearId = fyId,
                        ProductId = item.ProductId,
                        InvoiceItemId = item.Id,
                        OriginalQty = totalQty,
                        RemainingQty = totalQty,
                        CostPrice = unitCost,
                        LayerDate = invoice.InvoiceDate,
                        BatchNo = item.BatchNo,
                        MfgDate = item.MfgDate,
                        ExpiryDate = item.ExpiryDate
                    });
                }
                else if (invoice.InvoiceType == "SalesReturn")
                {
                    product.CurrentStock += totalQty;

                    decimal qtyToRestore = totalQty;

                    var allocations = await _context.FIFOAllocations
                        .Where(a => a.CompanyId == invoice.CompanyId && a.SaleInvoiceItemId == item.OriginalInvoiceItemId)
                        .OrderByDescending(a => a.Id)
                        .ToListAsync();

                    var previouslyReturnedQty = await _context.InvoiceItems
                        .Where(i => i.CompanyId == invoice.CompanyId &&
                                    i.OriginalInvoiceItemId == item.OriginalInvoiceItemId &&
                                    !i.Invoice!.IsCancelled &&
                                    i.Id != item.Id)
                        .SumAsync(i => i.Quantity + i.FreeQuantity);

                    var origItem = await _context.InvoiceItems
                        .FirstOrDefaultAsync(i => i.Id == item.OriginalInvoiceItemId && i.CompanyId == invoice.CompanyId);
                    if (origItem == null)
                        throw new ValidationException("Original Sales InvoiceItem not found for this company.");

                    if (previouslyReturnedQty + totalQty > origItem.Quantity + origItem.FreeQuantity)
                        throw new InvalidOperationException("Return quantity exceeds original sold quantity.");

                    decimal skipQty = previouslyReturnedQty;

                    foreach (var alloc in allocations)
                    {
                        if (qtyToRestore <= 0) break;

                        decimal allocAvailableToRestore = alloc.Quantity;

                        if (skipQty >= allocAvailableToRestore)
                        {
                            skipQty -= allocAvailableToRestore;
                            continue;
                        }
                        else if (skipQty > 0)
                        {
                            allocAvailableToRestore -= skipQty;
                            skipQty = 0;
                        }

                        decimal restoreQty = Math.Min(allocAvailableToRestore, qtyToRestore);
                        if (restoreQty <= 0) continue;
                        qtyToRestore -= restoreQty;

                        totalCOGS += (restoreQty * alloc.CostPrice);

                        _context.InventoryLayers.Add(new InventoryLayer
                        {
                            CompanyId = invoice.CompanyId,
                            WarehouseId = warehouseId,
                            FinancialYearId = fyId,
                            ProductId = item.ProductId,
                            InvoiceItemId = item.Id,
                            OriginalQty = restoreQty,
                            RemainingQty = restoreQty,
                            CostPrice = alloc.CostPrice,
                            LayerDate = invoice.InvoiceDate
                        });
                    }

                    if (qtyToRestore > 0)
                    {
                        // Original sale had negative-stock shortage (no FIFOAllocation for the unbacked qty).
                        // Fall back safely to product.PurchasePrice (or weighted allocation avg / 0m if unavailable).
                        decimal fallbackCost = product.PurchasePrice > 0m
                            ? product.PurchasePrice
                            : (allocations.Count > 0 && allocations.Sum(a => a.Quantity) > 0m
                                ? Math.Round(allocations.Sum(a => a.Quantity * a.CostPrice) / allocations.Sum(a => a.Quantity), 2, MidpointRounding.AwayFromZero)
                                : 0m);

                        totalCOGS += (qtyToRestore * fallbackCost);

                        _context.InventoryLayers.Add(new InventoryLayer
                        {
                            CompanyId = invoice.CompanyId,
                            WarehouseId = warehouseId,
                            FinancialYearId = fyId,
                            ProductId = item.ProductId,
                            InvoiceItemId = item.Id,
                            OriginalQty = qtyToRestore,
                            RemainingQty = qtyToRestore,
                            CostPrice = fallbackCost,
                            LayerDate = invoice.InvoiceDate
                        });
                    }
                }
                else if (invoice.InvoiceType == "Sales")
                {
                    product.CurrentStock -= totalQty;

                    decimal qtyToConsume = totalQty;

                    var availableLayers = await _context.InventoryLayers
                        .Where(l => l.CompanyId == invoice.CompanyId && l.ProductId == item.ProductId && l.WarehouseId == warehouseId && l.RemainingQty > 0)
                        .OrderBy(l => l.LayerDate)
                        .ThenBy(l => l.Id)
                        .ToListAsync();

                    var requestedBatch = item.BatchNo?.Trim();
                    if (!string.IsNullOrWhiteSpace(requestedBatch))
                    {
                        availableLayers = availableLayers
                            .OrderByDescending(l => string.Equals(l.BatchNo?.Trim(), requestedBatch, StringComparison.OrdinalIgnoreCase))
                            .ThenBy(l => l.LayerDate)
                            .ThenBy(l => l.Id)
                            .ToList();
                    }

                    foreach (var layer in availableLayers)
                    {
                        if (qtyToConsume <= 0) break;
                        if (layer.RemainingQty <= 0) continue;

                        decimal consumeQty = Math.Min(layer.RemainingQty, qtyToConsume);
                        if (consumeQty <= 0) continue;

                        layer.RemainingQty -= consumeQty;
                        qtyToConsume -= consumeQty;

                        totalCOGS += (consumeQty * layer.CostPrice);

                        _context.FIFOAllocations.Add(new FIFOAllocation
                        {
                            CompanyId = invoice.CompanyId,
                            SaleInvoiceItemId = item.Id,
                            InventoryLayerId = layer.Id,
                            Quantity = consumeQty,
                            CostPrice = layer.CostPrice
                        });
                    }

                    if (qtyToConsume > 0)
                    {
                        if (allowNegativeStock)
                        {
                            totalCOGS += (qtyToConsume * product.PurchasePrice);
                        }
                        else
                        {
                            throw new InvalidOperationException($"Stock gap detected for {product.ProductName}. Missing {qtyToConsume} units from layers despite passing total stock check.");
                        }
                    }
                }
                else if (invoice.InvoiceType == "PurchaseReturn")
                {
                    product.CurrentStock -= totalQty;

                    if (item.OriginalInvoiceItemId == null)
                        throw new InvalidOperationException($"Purchase Return for {product.ProductName} must specify the original purchase item.");

                    var origItem = await _context.InvoiceItems
                        .FirstOrDefaultAsync(i => i.Id == item.OriginalInvoiceItemId && i.CompanyId == invoice.CompanyId);
                    if (origItem == null) throw new InvalidOperationException("Original purchase item not found.");

                    decimal qtyToConsume = totalQty;

                    var originalLayers = await _context.InventoryLayers
                        .Where(l => l.CompanyId == invoice.CompanyId && l.InvoiceItemId == item.OriginalInvoiceItemId && l.WarehouseId == warehouseId && !l.IsCancelled)
                        .OrderBy(l => l.LayerDate)
                        .ThenBy(l => l.Id)
                        .ToListAsync();

                    if (!originalLayers.Any())
                        throw new InvalidOperationException($"No original inventory layer found for {product.ProductName} from the specified purchase item.");

                    foreach (var layer in originalLayers)
                    {
                        if (qtyToConsume <= 0) break;
                        if (layer.RemainingQty <= 0) continue;

                        decimal consumeQty = Math.Min(layer.RemainingQty, qtyToConsume);
                        if (consumeQty <= 0) continue;

                        layer.RemainingQty -= consumeQty;
                        qtyToConsume -= consumeQty;

                        totalCOGS += (consumeQty * layer.CostPrice);

                        _context.FIFOAllocations.Add(new FIFOAllocation
                        {
                            CompanyId = invoice.CompanyId,
                            SaleInvoiceItemId = item.Id,
                            InventoryLayerId = layer.Id,
                            Quantity = consumeQty,
                            CostPrice = layer.CostPrice
                        });

                        if (layer.RemainingQty == 0 && layer.OriginalQty == totalQty)
                        {
                            layer.IsCancelled = true;
                        }
                    }

                    if (qtyToConsume > 0)
                    {
                        throw new InvalidOperationException($"Insufficient returnable quantity in the original purchase layer for {product.ProductName}. Requested: {totalQty}, but only {totalQty - qtyToConsume} units remain unsold/available.");
                    }
                }
            }
            return Math.Round(totalCOGS, 2);
        }

        private async Task ReverseInventoryAndFifoAsync(Invoice invoice, int companyId)
        {
            var items = invoice.Items ?? new List<InvoiceItem>();
            if (items.Count == 0) return;

            var productIds = items.Select(i => i.ProductId).Distinct().ToList();
            var productMap = await _context.Products
                .Where(p => p.CompanyId == companyId && productIds.Contains(p.Id))
                .ToDictionaryAsync(p => p.Id);

            if (invoice.InvoiceType == "Sales" || invoice.InvoiceType == "PurchaseReturn")
            {
                var stockItemIds = items
                    .Where(i => productMap.TryGetValue(i.ProductId, out var p) && p.IsStockItem)
                    .Select(i => i.Id)
                    .Distinct()
                    .ToList();

                var allocationsByItemId = stockItemIds.Count == 0
                    ? new Dictionary<int, List<FIFOAllocation>>()
                    : (await _context.FIFOAllocations
                        .Where(a => a.SaleInvoiceItemId.HasValue && stockItemIds.Contains(a.SaleInvoiceItemId.Value))
                        .ToListAsync())
                        .GroupBy(a => a.SaleInvoiceItemId!.Value)
                        .ToDictionary(g => g.Key, g => g.ToList());

                var layerIds = allocationsByItemId.Values
                    .SelectMany(list => list)
                    .Select(a => a.InventoryLayerId)
                    .Distinct()
                    .ToList();

                var layerMap = layerIds.Count == 0
                    ? new Dictionary<int, InventoryLayer>()
                    : await _context.InventoryLayers
                        .Where(l => layerIds.Contains(l.Id))
                        .ToDictionaryAsync(l => l.Id);

                foreach (var item in items)
                {
                    if (productMap.TryGetValue(item.ProductId, out var product) && product.IsStockItem)
                    {
                        if (allocationsByItemId.TryGetValue(item.Id, out var allocations) && allocations.Count > 0)
                        {
                            foreach (var alloc in allocations)
                            {
                                if (layerMap.TryGetValue(alloc.InventoryLayerId, out var layer))
                                {
                                    layer.RemainingQty += alloc.Quantity;
                                    if (layer.IsCancelled && layer.RemainingQty > 0m)
                                    {
                                        layer.IsCancelled = false;
                                    }
                                }
                                _context.FIFOAllocations.Remove(alloc);
                            }
                        }
                        else if (invoice.InvoiceType == "PurchaseReturn" && item.OriginalInvoiceItemId.HasValue)
                        {
                            decimal qtyToRestore = item.Quantity + item.FreeQuantity;
                            var origLayers = await _context.InventoryLayers
                                .Where(l => l.CompanyId == companyId && l.InvoiceItemId == item.OriginalInvoiceItemId.Value)
                                .OrderByDescending(l => l.Id)
                                .ToListAsync();

                            foreach (var layer in origLayers)
                            {
                                if (qtyToRestore <= 0m) break;
                                decimal capacity = Math.Max(0m, layer.OriginalQty - layer.RemainingQty);
                                decimal restoreQty = Math.Min(capacity, qtyToRestore);
                                if (restoreQty <= 0m) continue;

                                layer.RemainingQty += restoreQty;
                                if (layer.IsCancelled && layer.RemainingQty > 0m)
                                {
                                    layer.IsCancelled = false;
                                }
                                qtyToRestore -= restoreQty;
                            }
                        }

                        product.CurrentStock += item.Quantity + item.FreeQuantity;
                    }
                }
            }
            else if (invoice.InvoiceType == "Purchase" || invoice.InvoiceType == "SalesReturn")
            {
                var stockItemIds = items
                    .Where(i => productMap.TryGetValue(i.ProductId, out var p) && p.IsStockItem)
                    .Select(i => i.Id)
                    .Distinct()
                    .ToList();

                var layersByItemId = stockItemIds.Count == 0
                    ? new Dictionary<int, List<InventoryLayer>>()
                    : (await _context.InventoryLayers
                        .Where(l => l.InvoiceItemId.HasValue && stockItemIds.Contains(l.InvoiceItemId.Value))
                        .ToListAsync())
                        .GroupBy(l => l.InvoiceItemId!.Value)
                        .ToDictionary(g => g.Key, g => g.ToList());

                var newlyCancelledLayerIds = new HashSet<int>();
                foreach (var item in items)
                {
                    if (productMap.TryGetValue(item.ProductId, out var product) && product.IsStockItem)
                    {
                        if (layersByItemId.TryGetValue(item.Id, out var layers))
                        {
                            foreach (var layer in layers)
                            {
                                if (layer.RemainingQty < layer.OriginalQty)
                                    throw new InvalidOperationException($"Cannot cancel {(invoice.InvoiceType == "Purchase" ? "purchase" : "sales return")}. Stock for '{product.ProductName}' has already been sold/consumed via FIFO.");

                                layer.IsCancelled = true;
                                layer.RemainingQty = 0;
                                newlyCancelledLayerIds.Add(layer.Id);
                            }
                        }

                        decimal totalQty = item.Quantity + item.FreeQuantity;
                        if (product.CurrentStock < totalQty)
                        {
                            var remainingLayerSum = await _context.InventoryLayers
                                .Where(l => l.CompanyId == companyId &&
                                            l.ProductId == product.Id &&
                                            !l.IsCancelled &&
                                            l.RemainingQty > 0 &&
                                            !newlyCancelledLayerIds.Contains(l.Id))
                                .SumAsync(l => (decimal?)l.RemainingQty) ?? 0m;

                            decimal reconciledStock = Math.Max(0m, remainingLayerSum);
                            System.Diagnostics.Trace.TraceWarning(
                                $"[InvoiceService] Auto-reconciled stock drift for ProductId={product.Id} ('{product.ProductName}', CompanyId={companyId}) during {invoice.InvoiceType} cancel: CurrentStock={product.CurrentStock}, cancelQty={totalQty}, reconciled={reconciledStock}.");
                            product.CurrentStock = reconciledStock;
                        }
                        else
                        {
                            product.CurrentStock -= totalQty;
                        }
                    }
                }
            }
        }
    }
}
