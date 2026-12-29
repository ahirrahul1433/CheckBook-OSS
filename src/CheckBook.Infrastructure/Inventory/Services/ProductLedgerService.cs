using CheckBook.Application.Inventory.Interfaces;
using CheckBook.Infrastructure.Common.Helpers;
using CheckBook.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace CheckBook.Infrastructure.Inventory.Services
{
    public class ProductLedgerService : IProductLedgerService
    {
        private readonly ApplicationDbContext _context;

        public ProductLedgerService(ApplicationDbContext context)
        {
            _context = context;
        }

        public async Task<IEnumerable<ProductLedgerEntryDto>> GetProductLedgerAsync(int companyId, int productId, int? warehouseId, DateTime fromDate, DateTime toDate, CancellationToken ct = default)
        {
            var fromUtc = UtcDateRange.ToUtcStart(fromDate);
            var toUtc = UtcDateRange.ToUtcEnd(toDate);
            var entries = new List<ProductLedgerEntryDto>();

            // Prior inward before fromUtc (excluding cancelled layers and cancelled invoices)
            var priorInwardQuery = _context.InventoryLayers
                .AsNoTracking()
                .Where(l => l.CompanyId == companyId &&
                            l.ProductId == productId &&
                            !l.IsCancelled &&
                            (l.InvoiceItem == null || l.InvoiceItem.Invoice == null || !l.InvoiceItem.Invoice.IsCancelled) &&
                            l.LayerDate < fromUtc);

            if (warehouseId.HasValue)
            {
                priorInwardQuery = priorInwardQuery.Where(l => l.WarehouseId == warehouseId.Value);
            }

            decimal priorInward = await priorInwardQuery.SumAsync(l => (decimal?)l.OriginalQty, ct) ?? 0m;

            // INWARD (Inventory Layers in period)
            var layersQuery = _context.InventoryLayers
                .AsNoTracking()
                .AsSplitQuery()
                .Include(l => l.InvoiceItem).ThenInclude(ii => ii!.Invoice)
                .Include(l => l.StockAdjustmentLine).ThenInclude(sal => sal!.StockAdjustment)
                .Include(l => l.StockTransferLine).ThenInclude(stl => stl!.StockTransfer)
                .Where(l => l.CompanyId == companyId &&
                            l.ProductId == productId &&
                            !l.IsCancelled &&
                            (l.InvoiceItem == null || l.InvoiceItem.Invoice == null || !l.InvoiceItem.Invoice.IsCancelled) &&
                            l.LayerDate >= fromUtc &&
                            l.LayerDate <= toUtc);

            if (warehouseId.HasValue)
            {
                layersQuery = layersQuery.Where(l => l.WarehouseId == warehouseId.Value);
            }

            var layers = await layersQuery.ToListAsync(ct);

            foreach (var l in layers)
            {
                string docType;
                string docNo;
                string desc;

                if (l.InvoiceItem?.Invoice != null)
                {
                    docType = l.InvoiceItem.Invoice.InvoiceType;
                    docNo = l.InvoiceItem.Invoice.InvoiceNo;
                    desc = "Purchase/Inward";
                }
                else if (l.StockAdjustmentLine?.StockAdjustment != null)
                {
                    docType = "Adjustment";
                    docNo = l.StockAdjustmentLine.StockAdjustment.AdjustmentNo;
                    desc = string.Equals(l.StockAdjustmentLine.StockAdjustment.AdjustmentType, "Opening", StringComparison.OrdinalIgnoreCase)
                        ? "Opening Stock"
                        : l.StockAdjustmentLine.StockAdjustment.AdjustmentType;
                }
                else if (l.StockTransferLine?.StockTransfer != null)
                {
                    docType = "Transfer";
                    docNo = l.StockTransferLine.StockTransfer.TransferNo;
                    desc = "Transfer In";
                }
                else
                {
                    docType = "Opening";
                    docNo = "OPENING";
                    desc = "Opening Stock";
                }

                entries.Add(new ProductLedgerEntryDto
                {
                    Date = l.LayerDate,
                    DocumentType = docType,
                    DocumentNo = docNo,
                    Description = desc,
                    Inward = l.OriginalQty,
                    Outward = 0,
                    CostPrice = l.CostPrice,
                    TotalValue = l.OriginalQty * l.CostPrice
                });
            }

            // OUTWARD (FIFO Allocations — exclude cancelled layers and cancelled sale invoices)
            var allocsQuery = _context.FIFOAllocations
                .AsNoTracking()
                .AsSplitQuery()
                .Include(a => a.InventoryLayer)
                .Include(a => a.SaleInvoiceItem).ThenInclude(ii => ii!.Invoice)
                .Include(a => a.StockTransferLine).ThenInclude(stl => stl!.StockTransfer)
                .Include(a => a.StockAdjustmentLine).ThenInclude(sal => sal!.StockAdjustment)
                .Where(a => a.CompanyId == companyId &&
                            a.InventoryLayer != null &&
                            a.InventoryLayer.ProductId == productId &&
                            !a.InventoryLayer.IsCancelled &&
                            !(a.SaleInvoiceItem != null && a.SaleInvoiceItem.Invoice != null && a.SaleInvoiceItem.Invoice.IsCancelled));

            if (warehouseId.HasValue)
            {
                allocsQuery = allocsQuery.Where(a => a.InventoryLayer!.WarehouseId == warehouseId.Value);
            }

            var allocs = await allocsQuery.ToListAsync(ct);
            decimal priorOutward = 0m;

            foreach (var a in allocs)
            {
                DateTime docDate = a.InventoryLayer!.LayerDate;
                string docType = "Unknown";
                string docNo = "N/A";
                string desc = "";

                if (a.SaleInvoiceItem?.Invoice != null)
                {
                    docDate = a.SaleInvoiceItem.Invoice.InvoiceDate;
                    docType = a.SaleInvoiceItem.Invoice.InvoiceType;
                    docNo = a.SaleInvoiceItem.Invoice.InvoiceNo;
                    desc = "Sale/Outward";
                }
                else if (a.StockTransferLine?.StockTransfer != null)
                {
                    docDate = a.StockTransferLine.StockTransfer.TransferDate;
                    docType = "Transfer";
                    docNo = a.StockTransferLine.StockTransfer.TransferNo;
                    desc = "Transfer Out";
                }
                else if (a.StockAdjustmentLine?.StockAdjustment != null)
                {
                    docDate = a.StockAdjustmentLine.StockAdjustment.AdjustmentDate;
                    docType = "Adjustment";
                    docNo = a.StockAdjustmentLine.StockAdjustment.AdjustmentNo;
                    desc = "Negative Adjustment";
                }

                if (docDate < fromUtc)
                {
                    priorOutward += a.Quantity;
                    continue;
                }
                if (docDate > toUtc) continue;

                entries.Add(new ProductLedgerEntryDto
                {
                    Date = docDate,
                    DocumentType = docType,
                    DocumentNo = docNo,
                    Description = desc,
                    Inward = 0,
                    Outward = a.Quantity,
                    CostPrice = a.CostPrice,
                    TotalValue = a.Quantity * a.CostPrice
                });
            }

            // Reconcile unallocated Sales / PurchaseReturn outward (e.g. allowNegativeStock=true before layers existed)
            var allocatedBySaleItem = allocs
                .Where(a => a.SaleInvoiceItemId.HasValue)
                .GroupBy(a => a.SaleInvoiceItemId!.Value)
                .ToDictionary(g => g.Key, g => g.Sum(x => x.Quantity));

            var outwardItemsQuery = _context.InvoiceItems
                .AsNoTracking()
                .Include(ii => ii.Invoice)
                .Include(ii => ii.Product)
                .Where(ii => ii.ProductId == productId &&
                             ii.Invoice != null &&
                             ii.Invoice.CompanyId == companyId &&
                             !ii.Invoice.IsCancelled &&
                             (ii.Invoice.InvoiceType == "Sales" || ii.Invoice.InvoiceType == "PurchaseReturn") &&
                             ii.Invoice.InvoiceDate <= toUtc);

            if (warehouseId.HasValue)
            {
                outwardItemsQuery = outwardItemsQuery
                    .Where(ii => ii.Invoice!.WarehouseId == warehouseId.Value);
            }

            var outwardItems = await outwardItemsQuery.ToListAsync(ct);

            foreach (var item in outwardItems)
            {
                if (item.Product != null && !item.Product.IsStockItem) continue;

                decimal totalOutwardQty = item.Quantity + item.FreeQuantity;
                allocatedBySaleItem.TryGetValue(item.Id, out var allocatedQty);
                decimal unallocatedQty = totalOutwardQty - allocatedQty;
                if (unallocatedQty <= 0m) continue;

                var inv = item.Invoice!;
                if (inv.InvoiceDate < fromUtc)
                {
                    priorOutward += unallocatedQty;
                    continue;
                }

                decimal costPrice = item.Product?.PurchasePrice ?? 0m;
                entries.Add(new ProductLedgerEntryDto
                {
                    Date = inv.InvoiceDate,
                    DocumentType = inv.InvoiceType,
                    DocumentNo = inv.InvoiceNo,
                    Description = inv.InvoiceType == "PurchaseReturn" ? "Purchase Return" : "Sale/Outward",
                    Inward = 0m,
                    Outward = unallocatedQty,
                    CostPrice = costPrice,
                    TotalValue = unallocatedQty * costPrice
                });
            }

            // Sort and calculate running balance starting from prior opening stock before fromUtc
            var sorted = entries.OrderBy(e => e.Date).ToList();
            decimal runBal = priorInward - priorOutward;
            foreach (var e in sorted)
            {
                runBal += e.Inward - e.Outward;
                e.Balance = runBal;
            }

            return sorted;
        }
    }
}
