using CheckBook.Application.Reports.Accounting.DTOs;
using CheckBook.Application.Reports.Accounting.Interfaces;
using CheckBook.Domain.Common;
using CheckBook.Domain.Common.Exceptions;
using CheckBook.Infrastructure.Common.Helpers;
using CheckBook.Infrastructure.Persistence;

using CheckBook.Domain.Accounting;
using CheckBook.Domain.Sales;
using CheckBook.Domain.Inventory;
using CheckBook.Domain.Masters;
using Microsoft.EntityFrameworkCore;
using System;
using CheckBook.Application.Accounting.DTOs;
using CheckBook.Application.Accounting.Interfaces;
using CheckBook.Application.Sales.DTOs;
using CheckBook.Application.Sales.Interfaces;
using CheckBook.Application.Inventory.DTOs;
using CheckBook.Application.Inventory.Interfaces;
using CheckBook.Application.Common.Interfaces;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;

namespace CheckBook.Infrastructure.Inventory.Services
{
    public class StockAdjustmentService(ApplicationDbContext context, IPeriodLockService periodLockService, ISequenceService sequenceService) : IStockAdjustmentService
    {
        private readonly ApplicationDbContext _context = context;
        private readonly IPeriodLockService _periodLockService = periodLockService;
        private readonly ISequenceService _sequenceService = sequenceService;

        public async Task<int> CreateAdjustmentAsync(StockAdjustmentCreateDto dto, int companyId, string username)
        {
            if (dto.AdjustmentType != "Increase" && dto.AdjustmentType != "Decrease")
                throw new ValidationException("AdjustmentType must be either 'Increase' or 'Decrease'.");

            if (dto.Lines == null || dto.Lines.Count == 0)
                throw new ValidationException("At least one adjustment line is required.");

            foreach (var lineDto in dto.Lines)
            {
                if (lineDto.Quantity <= 0)
                    throw new ValidationException("Quantity must be greater than zero.");
                if (lineDto.UnitCost < 0)
                    throw new ValidationException("UnitCost cannot be negative.");
            }

            DateValidationHelper.ValidateRequiredDate(dto.AdjustmentDate, "AdjustmentDate");
            var adjDateUtc = DateTime.SpecifyKind(dto.AdjustmentDate, DateTimeKind.Utc);
            await _periodLockService.ValidateVoucherDateAsync(companyId, adjDateUtc);
            int resolvedWarehouseId = await WarehouseResolutionHelper.ResolveWarehouseIdAsync(_context, companyId, dto.WarehouseId);

            var financialYear = await _context.FinancialYears
                .Where(f => f.CompanyId == companyId &&
                            f.StartDate.Date <= adjDateUtc.Date &&
                            f.EndDate.Date >= adjDateUtc.Date)
                .OrderByDescending(f => f.IsCurrent)
                .FirstOrDefaultAsync();

            if (financialYear == null)
                throw new ValidationException("AdjustmentDate does not fall within any configured Financial Year.");
            if (financialYear.IsClosed)
                throw new BusinessException($"Financial Year '{financialYear.YearName}' is closed. Cannot create stock adjustment.");

            var fyShort = financialYear.YearName;

            var ownsTransaction = _context.Database.CurrentTransaction == null;
            using var transaction = ownsTransaction ? await _context.Database.BeginTransactionAsync() : null;
            try
            {
                if (_context.Database.IsRelational() && dto.Lines.Count > 0)
                {
                    var productIds = dto.Lines.Select(l => l.ProductId).Distinct().OrderBy(id => id).ToArray();
                    await _context.Database.ExecuteSqlInterpolatedAsync($@"
                        SELECT ""Id"" FROM ""Products""
                        WHERE ""CompanyId"" = {companyId}
                          AND ""Id"" = ANY({productIds})
                        ORDER BY ""Id""
                        FOR UPDATE");

                    if (dto.AdjustmentType == "Decrease")
                    {
                        await _context.Database.ExecuteSqlInterpolatedAsync($@"
                            SELECT ""Id"" FROM ""InventoryLayers""
                            WHERE ""CompanyId"" = {companyId}
                              AND ""ProductId"" = ANY({productIds})
                              AND ""RemainingQty"" > 0
                            ORDER BY ""Id""
                            FOR UPDATE");
                    }
                }

                var adjustment = new StockAdjustment
                {
                    CompanyId = companyId,
                    WarehouseId = resolvedWarehouseId,
                    AdjustmentNo = await _sequenceService.GetNextDocumentNumberAsync(companyId, financialYear.Id, "StockAdjustment", fyShort),
                    AdjustmentDate = dto.AdjustmentDate,
                    AdjustmentType = dto.AdjustmentType,
                    Remarks = dto.Remarks,
                    FinancialYearId = financialYear.Id,
                    IsCancelled = false
                };

                var totalValue = 0m;
                var adjustmentProductIds = dto.Lines.Select(l => l.ProductId).Distinct().ToList();
                var adjustmentProductMap = adjustmentProductIds.Count == 0
                    ? new Dictionary<int, Product>()
                    : await _context.Products
                        .Where(p => p.CompanyId == companyId && adjustmentProductIds.Contains(p.Id))
                        .ToDictionaryAsync(p => p.Id);

                foreach (var lineDto in dto.Lines)
                {
                    if (!adjustmentProductMap.TryGetValue(lineDto.ProductId, out var product))
                        throw new InvalidOperationException($"Product {lineDto.ProductId} not found.");

                    var line = new StockAdjustmentLine
                    {
                        CompanyId = companyId,
                        ProductId = lineDto.ProductId,
                        Quantity = lineDto.Quantity,
                        UnitCost = dto.AdjustmentType == "Increase" ? lineDto.UnitCost : 0,
                    };

                    if (dto.AdjustmentType == "Increase")
                    {
                        line.TotalValue = line.Quantity * line.UnitCost;
                        product.CurrentStock += line.Quantity;
                        totalValue += line.TotalValue;

                        line.InventoryLayers = new List<InventoryLayer>
                        {
                            new InventoryLayer
                            {
                                CompanyId = companyId,
                                WarehouseId = adjustment.WarehouseId,
                                FinancialYearId = financialYear.Id,
                                ProductId = line.ProductId,
                                OriginalQty = line.Quantity,
                                RemainingQty = line.Quantity,
                                CostPrice = line.UnitCost,
                                LayerDate = adjustment.AdjustmentDate
                            }
                        };
                    }
                    else if (dto.AdjustmentType == "Decrease")
                    {
                        if (product.CurrentStock < line.Quantity)
                        {
                            throw new InvalidOperationException($"Insufficient stock for product {product.ProductName}. Available: {product.CurrentStock}, Requested: {line.Quantity}");
                        }

                        var layers = await _context.InventoryLayers
                            .Where(l => l.CompanyId == companyId && l.WarehouseId == adjustment.WarehouseId && l.ProductId == line.ProductId && l.RemainingQty > 0)
                            .OrderBy(l => l.LayerDate)
                            .ThenBy(l => l.Id)
                            .ToListAsync();

                        var remainingToReduce = line.Quantity;
                        var lineCOGS = 0m;

                        line.FIFOAllocations = new List<FIFOAllocation>();

                        foreach (var layer in layers)
                        {
                            if (remainingToReduce <= 0) break;
                            if (layer.RemainingQty <= 0) continue;

                            var qtyToTake = Math.Min(remainingToReduce, layer.RemainingQty);
                            if (qtyToTake <= 0) continue;

                            layer.RemainingQty -= qtyToTake;
                            remainingToReduce -= qtyToTake;
                            var cost = qtyToTake * layer.CostPrice;
                            lineCOGS += cost;

                            line.FIFOAllocations.Add(new FIFOAllocation
                            {
                                CompanyId = companyId,
                                InventoryLayerId = layer.Id,
                                Quantity = qtyToTake,
                                CostPrice = layer.CostPrice,
                            });
                        }

                        if (remainingToReduce > 0)
                        {
                            throw new InvalidOperationException($"Insufficient stock for product {product.ProductName} in the selected warehouse.");
                        }

                        line.UnitCost = line.Quantity > 0 ? lineCOGS / line.Quantity : 0;
                        line.TotalValue = lineCOGS;
                        product.CurrentStock -= line.Quantity;
                        totalValue += line.TotalValue;
                    }

                    adjustment.Lines ??= new List<StockAdjustmentLine>();
                    adjustment.Lines.Add(line);
                }

                await CreateJournalAsync(adjustment, totalValue, companyId, username);

                _context.StockAdjustments.Add(adjustment);
                await _context.SaveChangesAsync();
                if (transaction != null)
                {
                    await transaction.CommitAsync();
                }

                return adjustment.Id;
            }
            catch
            {
                if (transaction != null)
                {
                    await transaction.RollbackAsync();
                }
                throw;
            }
        }

        private async Task CreateJournalAsync(StockAdjustment adjustment, decimal totalValue, int companyId, string username)
        {
            var invAccount = await _context.Accounts.FirstOrDefaultAsync(a => a.CompanyId == companyId && a.AccountCode == "AST003"); // Inventory
            var lossAccount = await _context.Accounts.FirstOrDefaultAsync(a => a.CompanyId == companyId && a.AccountCode == "EXP007"); // Stock Loss / Wastage
            var eqtAccount = await _context.Accounts.FirstOrDefaultAsync(a => a.CompanyId == companyId && a.AccountCode == "EQT003"); // Opening Balance Equity
            
            if (invAccount == null) throw new InvalidOperationException("Inventory account not found.");
            if (lossAccount == null && adjustment.AdjustmentType == "Decrease") throw new InvalidOperationException("Stock Loss account EXP007 not found.");
            if (eqtAccount == null && adjustment.AdjustmentType == "Increase") throw new BusinessException("Opening Balance Equity account (EQT003) not found.");

            var journal = new Journal
            {
                CompanyId = companyId,
                VoucherDate = adjustment.AdjustmentDate,
                Narration = $"Stock {adjustment.AdjustmentType} - {adjustment.Remarks}",
                VoucherType = DocumentTypes.Journal,
                VoucherNo = adjustment.AdjustmentNo,
                FinancialYearId = adjustment.FinancialYearId,
                Status = JournalStatus.Posted,
                IsAutoGenerated = true,
                CreatedAt = DateTime.UtcNow,
                CreatedBy = username,
                Lines = new List<JournalLine>()
            };

            if (adjustment.AdjustmentType == "Increase")
            {
                journal.Lines.Add(new JournalLine { CompanyId = companyId, AccountId = invAccount.Id, Debit = totalValue, Credit = 0 });
                journal.Lines.Add(new JournalLine { CompanyId = companyId, AccountId = eqtAccount!.Id, Debit = 0, Credit = totalValue });
            }
            else
            {
                journal.Lines.Add(new JournalLine { CompanyId = companyId, AccountId = lossAccount!.Id, Debit = totalValue, Credit = 0 });
                journal.Lines.Add(new JournalLine { CompanyId = companyId, AccountId = invAccount.Id, Debit = 0, Credit = totalValue });
            }

            adjustment.Journal = journal;
        }

        public async Task<IEnumerable<StockAdjustmentDto>> GetAdjustmentsAsync(int companyId)
        {
            var adjustments = await _context.StockAdjustments
                .Include(s => s.Lines!)
                .ThenInclude(l => l.Product)
                .Where(s => s.CompanyId == companyId)
                .OrderByDescending(s => s.AdjustmentDate)
                .ThenByDescending(s => s.Id)
                .ToListAsync();

            return adjustments.Select(MapToDto);
        }

        public async Task<StockAdjustmentDto?> GetAdjustmentByIdAsync(int id, int companyId)
        {
            var adjustment = await _context.StockAdjustments
                .Include(s => s.Lines!)
                .ThenInclude(l => l.Product)
                .FirstOrDefaultAsync(s => s.Id == id && s.CompanyId == companyId);

            if (adjustment == null) return null;
            return MapToDto(adjustment);
        }

        public async Task CancelAdjustmentAsync(int id, int companyId, string username)
        {
            using var transaction = await _context.Database.BeginTransactionAsync();
            try
            {
                if (_context.Database.IsRelational())
                {
                    await _context.Database.ExecuteSqlInterpolatedAsync($@"
                        SELECT ""Id"" FROM ""StockAdjustments""
                        WHERE ""Id"" = {id} AND ""CompanyId"" = {companyId}
                        FOR UPDATE");
                }

                var adjustment = await _context.StockAdjustments
                    .Include(s => s.Lines!)
                    .ThenInclude(l => l.InventoryLayers)
                    .Include(s => s.Lines!)
                    .ThenInclude(l => l.FIFOAllocations)
                    .Include(s => s.Lines!)
                    .ThenInclude(l => l.Product)
                    .Include(s => s.Journal!)
                    .ThenInclude(j => j.Lines)
                    .Include(s => s.FinancialYear)
                    .FirstOrDefaultAsync(s => s.Id == id && s.CompanyId == companyId);

                if (adjustment == null) throw new InvalidOperationException("Adjustment not found.");
                if (adjustment.IsCancelled) throw new InvalidOperationException("Already cancelled.");

                await _periodLockService.ValidateVoucherDateAsync(companyId, adjustment.AdjustmentDate);

                if (adjustment.FinancialYear != null && adjustment.FinancialYear.IsClosed) throw new InvalidOperationException("Cannot cancel in a closed Financial Year.");

                if (_context.Database.IsRelational() && adjustment.Lines != null && adjustment.Lines.Count > 0)
                {
                    var productIds = adjustment.Lines.Select(l => l.ProductId).Distinct().OrderBy(pid => pid).ToArray();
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
                        ORDER BY ""Id""
                        FOR UPDATE");

                    foreach (var line in adjustment.Lines)
                    {
                        if (line.Product != null)
                        {
                            await _context.Entry(line.Product).ReloadAsync();
                        }
                        if (line.InventoryLayers != null)
                        {
                            foreach (var layer in line.InventoryLayers)
                            {
                                await _context.Entry(layer).ReloadAsync();
                            }
                        }
                    }
                }

                if (adjustment.AdjustmentType == "Increase")
                {
                    foreach (var line in adjustment.Lines!)
                    {
                        foreach (var layer in line.InventoryLayers!)
                        {
                            if (layer.RemainingQty < layer.OriginalQty)
                            {
                                throw new InvalidOperationException($"Cannot cancel. Product {line.Product?.ProductName} has already been partially or fully sold.");
                            }
                            _context.InventoryLayers.Remove(layer);
                        }
                        if (line.Product != null) line.Product.CurrentStock -= line.Quantity;
                    }
                }
                else if (adjustment.AdjustmentType == "Decrease")
                {
                    var allocLayerIds = adjustment.Lines!
                        .SelectMany(l => l.FIFOAllocations ?? Enumerable.Empty<FIFOAllocation>())
                        .Select(a => a.InventoryLayerId)
                        .Distinct()
                        .ToList();

                    var locallyTrackedIds = _context.InventoryLayers.Local
                        .Select(l => l.Id)
                        .Where(lid => allocLayerIds.Contains(lid))
                        .ToHashSet();

                    var layerMap = allocLayerIds.Count == 0
                        ? new Dictionary<int, InventoryLayer>()
                        : await _context.InventoryLayers
                            .Where(l => allocLayerIds.Contains(l.Id))
                            .ToDictionaryAsync(l => l.Id);

                    foreach (var trackedId in locallyTrackedIds)
                    {
                        if (layerMap.TryGetValue(trackedId, out var trackedLayer))
                        {
                            await _context.Entry(trackedLayer).ReloadAsync();
                        }
                    }

                    foreach (var line in adjustment.Lines!)
                    {
                        foreach (var alloc in line.FIFOAllocations!)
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
                        if (line.Product != null) line.Product.CurrentStock += line.Quantity;
                    }
                }

                await ReverseJournalAsync(adjustment, companyId, username);

                adjustment.IsCancelled = true;

                await _context.SaveChangesAsync();
                await transaction.CommitAsync();
            }
            catch
            {
                await transaction.RollbackAsync();
                throw;
            }
        }
        
        private async Task ReverseJournalAsync(StockAdjustment adjustment, int companyId, string username)
        {
            if (adjustment.Journal == null || adjustment.Journal.Lines == null || adjustment.Journal.Lines.Count == 0) return;

            var fy = await _context.FinancialYears.FindAsync(adjustment.FinancialYearId);
            string fyShort = fy != null ? fy.YearName : "XX-XX";
            
            string revVoucherNo = await _sequenceService.GetNextDocumentNumberAsync(companyId, adjustment.FinancialYearId, DocumentTypes.Journal, fyShort);

            var reverseJournal = new Journal
            {
                CompanyId = adjustment.CompanyId,
                FinancialYearId = adjustment.FinancialYearId,
                VoucherDate = adjustment.AdjustmentDate,
                VoucherType = DocumentTypes.Journal, 
                VoucherNo = revVoucherNo,
                Narration = $"Reversal of Cancelled Stock Adjustment #{adjustment.AdjustmentNo}",
                Status = JournalStatus.Posted,
                IsReversal = true,
                IsAutoGenerated = true,
                ReversedJournalId = adjustment.Journal.Id,
                CreatedAt = DateTime.UtcNow,
                CreatedBy = username,
                Lines = adjustment.Journal.Lines.Select(line => new JournalLine
                {
                    CompanyId = adjustment.CompanyId,
                    AccountId = line.AccountId,
                    Debit = line.Credit,
                    Credit = line.Debit
                }).ToList()
            };

            if (reverseJournal.Lines.Sum(x => x.Debit) != reverseJournal.Lines.Sum(x => x.Credit))
                throw new InvalidOperationException("Reversal Journal is not balanced.");

            adjustment.Journal.Status = JournalStatus.Reversed;
            adjustment.Journal.UpdatedBy = username;
            adjustment.Journal.UpdatedAt = DateTime.UtcNow;

            _context.Journals.Add(reverseJournal);
        }

        private static StockAdjustmentDto MapToDto(StockAdjustment adjustment)
        {
            return new StockAdjustmentDto
            {
                Id = adjustment.Id,
                AdjustmentNo = adjustment.AdjustmentNo,
                AdjustmentDate = adjustment.AdjustmentDate,
                AdjustmentType = adjustment.AdjustmentType,
                Remarks = adjustment.Remarks,
                IsCancelled = adjustment.IsCancelled,
                JournalId = adjustment.JournalId,
                Lines = adjustment.Lines?.Select(l => new StockAdjustmentLineDto
                {
                    Id = l.Id,
                    ProductId = l.ProductId,
                    ProductName = l.Product?.ProductName ?? string.Empty,
                    Quantity = l.Quantity,
                    UnitCost = l.UnitCost,
                    TotalValue = l.TotalValue
                }).ToList() ?? new List<StockAdjustmentLineDto>()
            };
        }
    }
}





