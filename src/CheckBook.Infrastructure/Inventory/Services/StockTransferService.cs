using CheckBook.Application.Accounting.Interfaces;
using CheckBook.Application.Inventory.DTOs;
using CheckBook.Application.Inventory.Interfaces;
using CheckBook.Domain.Inventory;
using CheckBook.Infrastructure.Common.Helpers;
using CheckBook.Infrastructure.Persistence;
using CheckBook.Infrastructure.Persistence.Services;
using CheckBook.Application.Common.Interfaces;
using Microsoft.EntityFrameworkCore;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;

namespace CheckBook.Infrastructure.Inventory.Services
{
    public class StockTransferService : IStockTransferService
    {
        private readonly ApplicationDbContext _context;
        private readonly ISequenceService _sequenceService;
        private readonly IPeriodLockService _periodLockService;

        public StockTransferService(
            ApplicationDbContext context,
            ISequenceService sequenceService,
            IPeriodLockService? periodLockService = null)
        {
            _context = context;
            _sequenceService = sequenceService;
            _periodLockService = periodLockService ?? new PeriodLockService(context);
        }

        public async Task<int> CreateTransferAsync(int companyId, int financialYearId, StockTransferCreateDto dto, string username)
        {
            DateValidationHelper.ValidateRequiredDate(dto.TransferDate, "TransferDate");
            var transferDateUtc = DateTime.SpecifyKind(dto.TransferDate, DateTimeKind.Utc);

            var fy = await _context.FinancialYears.FirstOrDefaultAsync(f => f.Id == financialYearId && f.CompanyId == companyId);
            if (fy == null) throw new InvalidOperationException("Invalid FY.");
            if (fy.IsClosed) throw new InvalidOperationException($"Financial Year '{fy.YearName}' is closed. Cannot create stock transfer.");
            if (transferDateUtc.Date < fy.StartDate.Date || transferDateUtc.Date > fy.EndDate.Date)
                throw new InvalidOperationException($"TransferDate must be within the selected Financial Year '{fy.YearName}'.");

            await _periodLockService.ValidateVoucherDateAsync(companyId, transferDateUtc);

            var transferNo = await _sequenceService.GetNextDocumentNumberAsync(companyId, financialYearId, "StockTransfer", fy.YearName);

            var transfer = new StockTransfer
            {
                CompanyId = companyId,
                FinancialYearId = financialYearId,
                TransferNo = transferNo,
                TransferDate = transferDateUtc,
                Remarks = dto.Remarks,
                Status = "Draft",
                CreatedBy = username,
                Lines = new List<StockTransferLine>()
            };

            var distinctWarehouseIds = dto.Lines
                .SelectMany(l => new[] { l.FromWarehouseId, l.ToWarehouseId })
                .Distinct()
                .ToList();
            var distinctProductIds = dto.Lines
                .Select(l => l.ProductId)
                .Distinct()
                .ToList();

            var validWarehouseIds = (await _context.Warehouses
                .AsNoTracking()
                .Where(w => w.CompanyId == companyId && distinctWarehouseIds.Contains(w.Id))
                .Select(w => w.Id)
                .ToListAsync())
                .ToHashSet();

            var validProductIds = (await _context.Products
                .AsNoTracking()
                .Where(p => p.CompanyId == companyId && distinctProductIds.Contains(p.Id))
                .Select(p => p.Id)
                .ToListAsync())
                .ToHashSet();

            foreach (var lineDto in dto.Lines)
            {
                if (lineDto.FromWarehouseId == lineDto.ToWarehouseId) throw new InvalidOperationException("Source and destination warehouse cannot be the same.");
                if (!validWarehouseIds.Contains(lineDto.FromWarehouseId) || !validWarehouseIds.Contains(lineDto.ToWarehouseId))
                    throw new InvalidOperationException("One or both warehouses do not exist or belong to another company.");
                if (!validProductIds.Contains(lineDto.ProductId))
                    throw new InvalidOperationException("Product does not exist or belongs to another company.");
                if (lineDto.Quantity <= 0) throw new InvalidOperationException("Quantity must be greater than 0.");

                transfer.Lines.Add(new StockTransferLine
                {
                    CompanyId = companyId,
                    ProductId = lineDto.ProductId,
                    FromWarehouseId = lineDto.FromWarehouseId,
                    ToWarehouseId = lineDto.ToWarehouseId,
                    Quantity = lineDto.Quantity
                });
            }

            _context.StockTransfers.Add(transfer);
            await _context.SaveChangesAsync();
            return transfer.Id;
        }

        public async Task PostTransferAsync(int companyId, int financialYearId, int id, string username)
        {
            var transfer = await _context.StockTransfers
                .Include(t => t.Lines)
                .FirstOrDefaultAsync(t => t.Id == id && t.CompanyId == companyId);

            if (transfer == null) throw new InvalidOperationException("Transfer not found.");
            if (transfer.Status != "Draft") throw new InvalidOperationException("Only draft transfers can be posted.");
            if (transfer.FinancialYearId != financialYearId)
                throw new InvalidOperationException("Financial year header mismatch: transfer belongs to a different Financial Year.");

            var fy = await _context.FinancialYears.FirstOrDefaultAsync(f => f.Id == financialYearId && f.CompanyId == companyId);
            if (fy == null) throw new InvalidOperationException("Invalid FY.");
            if (fy.IsClosed) throw new InvalidOperationException($"Financial Year '{fy.YearName}' is closed. Cannot post stock transfer.");
            if (transfer.TransferDate.Date < fy.StartDate.Date || transfer.TransferDate.Date > fy.EndDate.Date)
                throw new InvalidOperationException($"TransferDate must be within the selected Financial Year '{fy.YearName}'.");

            await _periodLockService.ValidateVoucherDateAsync(companyId, transfer.TransferDate);

            using var transaction = await _context.Database.BeginTransactionAsync();
            try
            {
                if (_context.Database.IsRelational())
                {
                    await _context.Database.ExecuteSqlInterpolatedAsync($@"
                        SELECT ""Id"" FROM ""StockTransfers""
                        WHERE ""Id"" = {id} AND ""CompanyId"" = {companyId}
                        FOR UPDATE");

                    await _context.Entry(transfer).ReloadAsync();
                    if (transfer.Status != "Draft")
                        throw new InvalidOperationException("Only draft transfers can be posted.");

                    if (transfer.Lines != null && transfer.Lines.Count > 0)
                    {
                        var productIds = transfer.Lines.Select(l => l.ProductId).Distinct().OrderBy(pid => pid).ToArray();
                        await _context.Database.ExecuteSqlInterpolatedAsync($@"
                            SELECT ""Id"" FROM ""Products""
                            WHERE ""CompanyId"" = {companyId}
                              AND ""Id"" = ANY({productIds})
                            ORDER BY ""Id""
                            FOR UPDATE");

                        await _context.Database.ExecuteSqlInterpolatedAsync($@"
                            SELECT ""Id"" FROM ""InventoryLayers""
                            WHERE ""CompanyId"" = {companyId}
                              AND ""ProductId"" = ANY({productIds})
                              AND ""RemainingQty"" > 0
                            ORDER BY ""Id""
                            FOR UPDATE");
                    }
                }

                foreach (var line in transfer.Lines ?? Enumerable.Empty<StockTransferLine>())
                {
                    // FIFO Consumption
                    var availableLayers = await _context.InventoryLayers
                        .Where(l => l.CompanyId == companyId && l.WarehouseId == line.FromWarehouseId && l.ProductId == line.ProductId && l.RemainingQty > 0)
                        .OrderBy(l => l.LayerDate).ThenBy(l => l.Id)
                        .ToListAsync();

                    decimal remainingQty = line.Quantity;

                    foreach (var layer in availableLayers)
                    {
                        if (remainingQty <= 0) break;
                        if (layer.RemainingQty <= 0) continue;

                        decimal consumeQty = Math.Min(layer.RemainingQty, remainingQty);
                        if (consumeQty <= 0) continue;

                        layer.RemainingQty -= consumeQty;
                        remainingQty -= consumeQty;

                        // Create Outbound allocation (to show consumption from source warehouse)
                        var alloc = new FIFOAllocation
                        {
                            CompanyId = companyId,
                            InventoryLayerId = layer.Id,
                            Quantity = consumeQty,
                            CostPrice = layer.CostPrice,
                            StockTransferLineId = line.Id
                        };
                        _context.FIFOAllocations.Add(alloc);

                        // Exact FIFO layer destination
                        var destLayer = new InventoryLayer
                        {
                            CompanyId = companyId,
                            WarehouseId = line.ToWarehouseId,
                            FinancialYearId = financialYearId,
                            ProductId = line.ProductId,
                            OriginalQty = consumeQty,
                            RemainingQty = consumeQty,
                            CostPrice = layer.CostPrice,
                            LayerDate = transfer.TransferDate,
                            StockTransferLineId = line.Id
                        };
                        _context.InventoryLayers.Add(destLayer);
                    }

                    if (remainingQty > 0)
                    {
                        var product = await _context.Products.FindAsync(line.ProductId);
                        throw new InvalidOperationException($"Insufficient stock for product {product?.ProductName} in source warehouse. Missing {remainingQty} units.");
                    }
                }

                transfer.Status = "Posted";
                await _context.SaveChangesAsync();
                await transaction.CommitAsync();
            }
            catch
            {
                await transaction.RollbackAsync();
                throw;
            }
        }

        public async Task CancelTransferAsync(int companyId, int financialYearId, int id, string username)
        {
            var transfer = await _context.StockTransfers
                .Include(t => t.Lines)
                .FirstOrDefaultAsync(t => t.Id == id && t.CompanyId == companyId);

            if (transfer == null) throw new InvalidOperationException("Transfer not found.");
            if (transfer.Status != "Posted") throw new InvalidOperationException("Only posted transfers can be cancelled.");

            var fy = await _context.FinancialYears.FirstOrDefaultAsync(f => f.Id == financialYearId && f.CompanyId == companyId && f.IsCurrent);
            if (fy == null) throw new InvalidOperationException("No active Financial Year found for this company.");
            if (fy.IsClosed) throw new InvalidOperationException("Current Financial Year is closed.");
            if (fy.LastLockedDate.HasValue && DateTime.UtcNow.Date <= fy.LastLockedDate.Value.Date)
                throw new InvalidOperationException($"Accounting period is locked up to {fy.LastLockedDate.Value:dd-MMM-yyyy}.");
            if (transfer.FinancialYearId == financialYearId)
            {
                await _periodLockService.ValidateVoucherDateAsync(companyId, transfer.TransferDate);
            }

            using var transaction = await _context.Database.BeginTransactionAsync();
            try
            {
                if (_context.Database.IsRelational())
                {
                    await _context.Database.ExecuteSqlInterpolatedAsync($@"
                        SELECT ""Id"" FROM ""StockTransfers""
                        WHERE ""Id"" = {id} AND ""CompanyId"" = {companyId}
                        FOR UPDATE");

                    await _context.Entry(transfer).ReloadAsync();
                    if (transfer.Status != "Posted")
                        throw new InvalidOperationException("Only posted transfers can be cancelled.");

                    if (transfer.Lines != null && transfer.Lines.Count > 0)
                    {
                        var productIds = transfer.Lines.Select(l => l.ProductId).Distinct().OrderBy(pid => pid).ToArray();
                        await _context.Database.ExecuteSqlInterpolatedAsync($@"
                            SELECT ""Id"" FROM ""Products""
                            WHERE ""CompanyId"" = {companyId}
                              AND ""Id"" = ANY({productIds})
                            ORDER BY ""Id""
                            FOR UPDATE");

                        var origLineIds = transfer.Lines.Select(l => l.Id).OrderBy(lid => lid).ToArray();
                        await _context.Database.ExecuteSqlInterpolatedAsync($@"
                            SELECT ""Id"" FROM ""InventoryLayers""
                            WHERE ""CompanyId"" = {companyId}
                              AND ""StockTransferLineId"" = ANY({origLineIds})
                            ORDER BY ""Id""
                            FOR UPDATE");
                    }
                }
                var reversal = new StockTransfer
                {
                    CompanyId = companyId,
                    FinancialYearId = fy.Id,
                    TransferNo = transfer.TransferNo + "-REV",
                    TransferDate = DateTime.UtcNow,
                    Remarks = "Reversal of " + transfer.TransferNo,
                    Status = "Posted",
                    TransferType = "Reversal",
                    ReversalOfTransferId = transfer.Id,
                    CreatedBy = username,
                    Lines = new List<StockTransferLine>()
                };

                foreach (var line in transfer.Lines ?? Enumerable.Empty<StockTransferLine>())
                {
                    var revLine = new StockTransferLine
                    {
                        CompanyId = companyId,
                        ProductId = line.ProductId,
                        FromWarehouseId = line.ToWarehouseId,
                        ToWarehouseId = line.FromWarehouseId,
                        Quantity = line.Quantity
                    };
                    reversal.Lines.Add(revLine);
                }

                _context.StockTransfers.Add(reversal);
                await _context.SaveChangesAsync(); // generate IDs for reversal lines

                foreach (var (origLine, revLine) in (transfer.Lines ?? Enumerable.Empty<StockTransferLine>()).Zip(reversal.Lines))
                {
                    // 1. Consume the exact destination layers generated by original transfer
                    var destLayers = await _context.InventoryLayers
                        .Where(l => l.CompanyId == companyId && l.StockTransferLineId == origLine.Id)
                        .ToListAsync();
                    
                    decimal expectedQtyToReverse = origLine.Quantity;
                    foreach (var destLayer in destLayers)
                    {
                        if (destLayer.RemainingQty < destLayer.OriginalQty)
                        {
                            var product = await _context.Products.FindAsync(origLine.ProductId);
                            throw new InvalidOperationException($"Cannot cancel transfer. Transferred stock for {product?.ProductName} has already been consumed from destination warehouse.");
                        }
                        
                        // Consume the dest layer completely
                        destLayer.RemainingQty -= destLayer.OriginalQty;
                        expectedQtyToReverse -= destLayer.OriginalQty;
                        
                        var alloc = new FIFOAllocation
                        {
                            CompanyId = companyId,
                            InventoryLayerId = destLayer.Id,
                            Quantity = destLayer.OriginalQty,
                            CostPrice = destLayer.CostPrice,
                            StockTransferLineId = revLine.Id
                        };
                        _context.FIFOAllocations.Add(alloc);

                        // Restore exactly to the source warehouse as new layers mapping to revLine
                        var restoredLayer = new InventoryLayer
                        {
                            CompanyId = companyId,
                            WarehouseId = origLine.FromWarehouseId,
                            FinancialYearId = fy.Id,
                            ProductId = origLine.ProductId,
                            OriginalQty = destLayer.OriginalQty,
                            RemainingQty = destLayer.OriginalQty,
                            CostPrice = destLayer.CostPrice,
                            LayerDate = reversal.TransferDate,
                            StockTransferLineId = revLine.Id
                        };
                        _context.InventoryLayers.Add(restoredLayer);
                    }
                    
                    if (expectedQtyToReverse != 0) {
                        throw new InvalidOperationException("Failed to exactly reverse layers.");
                    }
                }

                transfer.Status = "Cancelled";
                await _context.SaveChangesAsync();
                await transaction.CommitAsync();
            }
            catch
            {
                await transaction.RollbackAsync();
                throw;
            }
        }

        public async Task<StockTransferDto?> GetTransferAsync(int companyId, int id)
        {
            return await GetTransferByIdAsync(id, companyId);
        }

        public async Task<IEnumerable<StockTransferDto>> GetTransfersAsync(int companyId, DateTime? fromDate = null, DateTime? toDate = null)
        {
            var query = _context.StockTransfers
                .AsNoTracking()
                .Include(x => x.Lines)
                .Where(x => x.CompanyId == companyId);

            if (fromDate.HasValue)
                query = query.Where(x => x.TransferDate >= fromDate.Value);
            if (toDate.HasValue)
                query = query.Where(x => x.TransferDate <= toDate.Value);

            var transfers = await query
                .OrderByDescending(x => x.TransferDate)
                .ThenByDescending(x => x.Id)
                .ToListAsync();

            return transfers.Select(MapToDto).ToList();
        }

        public async Task<StockTransferDto?> GetTransferByIdAsync(int id, int companyId)
        {
            var t = await _context.StockTransfers
                .AsNoTracking()
                .Include(x => x.Lines)
                .FirstOrDefaultAsync(x => x.Id == id && x.CompanyId == companyId);

            return t == null ? null : MapToDto(t);
        }

        private static StockTransferDto MapToDto(StockTransfer t) => new StockTransferDto
        {
            Id = t.Id,
            TransferNo = t.TransferNo,
            TransferDate = t.TransferDate,
            Remarks = t.Remarks,
            Status = t.Status,
            Lines = (t.Lines ?? Enumerable.Empty<StockTransferLine>()).Select(l => new StockTransferLineDto
            {
                Id = l.Id,
                ProductId = l.ProductId,
                FromWarehouseId = l.FromWarehouseId,
                ToWarehouseId = l.ToWarehouseId,
                Quantity = l.Quantity
            }).ToList()
        };
    }
}
