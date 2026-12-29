using CheckBook.Domain.Inventory;
using CheckBook.Domain.Sales;
using CheckBook.Domain.Security;
using CheckBook.Domain.Masters;
using CheckBook.Domain.Accounting;
using CheckBook.Application.Accounting.DTOs;
using CheckBook.Application.Common.Interfaces;
using CheckBook.Application.Inventory.DTOs;
using CheckBook.Application.Sales.DTOs;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.EntityFrameworkCore;
using CheckBook.Application.Masters.Interfaces;
using CheckBook.Application.Masters.DTOs;
using CheckBook.Domain.Common;
using CheckBook.Domain.Common.Exceptions;
using CheckBook.Infrastructure.Persistence;
using CheckBook.Infrastructure.Persistence.Services;

namespace CheckBook.Infrastructure.Masters.Services
{
    public class ProductService : IProductService
    {
        private readonly ApplicationDbContext _context;
        private readonly ISequenceService _sequenceService;

        [Microsoft.Extensions.DependencyInjection.ActivatorUtilitiesConstructor]
        public ProductService(ApplicationDbContext context, ISequenceService? sequenceService = null)
        {
            _context = context;
            _sequenceService = sequenceService ?? new SequenceService(context);
        }

        public async Task<IEnumerable<ProductDto>> GetProductsAsync(int companyId)
        {
            return await _context.Products
                .Where(p => p.IsActive && p.CompanyId == companyId)
                .Select(p => new ProductDto
                {
                    Id = p.Id,
                    CompanyId = p.CompanyId,
                    ProductCode = p.ProductCode,
                    ProductName = p.ProductName,
                    Category = p.Category,
                    ProductGroup = p.ProductGroup,
                    Unit = p.Unit,
                    UnitsPerBox = p.UnitsPerBox,
                    VolumePerUnit = p.VolumePerUnit,
                    MRP = p.MRP,
                    PurchasePrice = p.PurchasePrice,
                    SalePrice = p.SalePrice,
                    GSTPercent = p.GSTPercent,
                    CessPercent = p.CessPercent,
                    CurrentStock = p.CurrentStock,
                    ReorderLevel = p.ReorderLevel,
                    IsActive = p.IsActive,
                    IsStockItem = p.IsStockItem,
                    HSNCode = p.HSNCode,
                    Barcode = p.Barcode,
                    Description = p.Description
                })
                .ToListAsync();
        }

        public async Task<ProductDto?> GetProductAsync(int id, int companyId)
        {
            var product = await _context.Products
                .FirstOrDefaultAsync(p => p.Id == id && p.CompanyId == companyId && p.IsActive);

            if (product == null) return null;

            return new ProductDto
            {
                Id = product.Id,
                CompanyId = product.CompanyId,
                ProductCode = product.ProductCode,
                ProductName = product.ProductName,
                Category = product.Category,
                ProductGroup = product.ProductGroup,
                Unit = product.Unit,
                UnitsPerBox = product.UnitsPerBox,
                VolumePerUnit = product.VolumePerUnit,
                MRP = product.MRP,
                PurchasePrice = product.PurchasePrice,
                SalePrice = product.SalePrice,
                GSTPercent = product.GSTPercent,
                CessPercent = product.CessPercent,
                CurrentStock = product.CurrentStock,
                ReorderLevel = product.ReorderLevel,
                IsActive = product.IsActive,
                IsStockItem = product.IsStockItem,
                HSNCode = product.HSNCode,
                Barcode = product.Barcode,
                Description = product.Description
            };
        }

        private bool ValidateProductData(ProductCreateDto dto, out string errorMessage)
        {
            if (dto.GSTPercent < 0 || dto.GSTPercent > 100)
            {
                errorMessage = "GST Percent must be between 0 and 100.";
                return false;
            }
            if (dto.PurchasePrice < 0 || dto.SalePrice < 0)
            {
                errorMessage = "Prices cannot be negative.";
                return false;
            }
            errorMessage = string.Empty;
            return true;
        }

        public async Task<int> CreateProductAsync(ProductCreateDto dto, int companyId)
        {
            if (!ValidateProductData(dto, out var errorMessage))
            {
                throw new CheckBook.Domain.Common.Exceptions.BusinessException(errorMessage);
            }

            var trimmedName = (dto.ProductName ?? string.Empty).Trim();
            if (string.IsNullOrWhiteSpace(trimmedName))
            {
                throw new CheckBook.Domain.Common.Exceptions.BusinessException("Product name is required.");
            }
            bool duplicateName = await _context.Products
                .AnyAsync(p => p.CompanyId == companyId &&
                               p.IsActive &&
                               p.ProductName.Trim().ToLower() == trimmedName.ToLower());
            if (duplicateName)
            {
                throw new CheckBook.Domain.Common.Exceptions.BusinessException($"Product '{trimmedName}' already exists.");
            }

            var trimmedBarcode = string.IsNullOrWhiteSpace(dto.Barcode) ? string.Empty : dto.Barcode.Trim();
            if (!string.IsNullOrWhiteSpace(trimmedBarcode))
            {
                bool duplicateBarcode = await _context.Products
                    .AnyAsync(p => p.CompanyId == companyId &&
                                   p.IsActive &&
                                   p.Barcode != null &&
                                   p.Barcode.Trim().ToLower() == trimmedBarcode.ToLower());
                if (duplicateBarcode)
                {
                    throw new CheckBook.Domain.Common.Exceptions.BusinessException($"Product barcode '{trimmedBarcode}' already exists.");
                }
            }

            dto.ProductName = trimmedName;
            dto.Barcode = trimmedBarcode;

            var resolvedCode = (dto.ProductCode ?? string.Empty).Trim();
            if (string.IsNullOrWhiteSpace(resolvedCode))
            {
                var activeFyId = await _context.FinancialYears
                    .Where(f => f.CompanyId == companyId && !f.IsClosed)
                    .OrderByDescending(f => f.IsCurrent)
                    .ThenByDescending(f => f.StartDate)
                    .Select(f => (int?)f.Id)
                    .FirstOrDefaultAsync();
                if (activeFyId.HasValue)
                {
                    resolvedCode = await _sequenceService.GetNextDocumentNumberAsync(
                        companyId,
                        activeFyId.Value,
                        DocumentTypes.ProductCode);
                }
                else
                {
                    resolvedCode = $"PRD/{Guid.NewGuid().ToString("N")[..6].ToUpperInvariant()}";
                }
            }
            else
            {
                bool duplicateCode = await _context.Products
                    .AnyAsync(p => p.CompanyId == companyId &&
                                   p.IsActive &&
                                   p.ProductCode.ToLower() == resolvedCode.ToLower());
                if (duplicateCode)
                {
                    throw new DuplicateDocumentNumberException($"Product Code '{resolvedCode}' already exists.");
                }
            }

            FinancialYear? fy = null;
            Warehouse? wh = null;
            DateTime utcStockDate = default;

            if (dto.IsStockItem && dto.OpeningStock > 0m)
            {
                fy = await _context.FinancialYears
                    .Where(f => f.CompanyId == companyId && !f.IsClosed)
                    .OrderByDescending(f => f.IsCurrent)
                    .ThenByDescending(f => f.StartDate)
                    .FirstOrDefaultAsync();

                if (fy == null)
                {
                    throw new ValidationException("An active Financial Year is required when setting Opening Stock.");
                }

                var effectiveStockDate = dto.OpeningStockDate?.Date ?? fy.StartDate.Date;
                if (effectiveStockDate < fy.StartDate.Date || effectiveStockDate > fy.EndDate.Date)
                {
                    throw new ValidationException(
                        $"Opening stock date ({effectiveStockDate:dd/MM/yyyy}) must fall within the active financial year ({fy.StartDate:dd/MM/yyyy} to {fy.EndDate:dd/MM/yyyy}).");
                }
                utcStockDate = DateTime.SpecifyKind(effectiveStockDate, DateTimeKind.Utc);

                wh = await _context.Warehouses
                    .Where(w => w.CompanyId == companyId && w.IsActive)
                    .OrderBy(w => w.Id)
                    .FirstOrDefaultAsync();

                if (wh == null)
                {
                    throw new ValidationException("An active Warehouse is required when setting Opening Stock.");
                }
            }

            var product = new Product
            {
                CompanyId = companyId,
                ProductCode = resolvedCode,
                ProductName = dto.ProductName,
                Category = dto.Category,
                ProductGroup = dto.ProductGroup,
                Unit = dto.Unit,
                UnitsPerBox = dto.UnitsPerBox > 0 ? dto.UnitsPerBox : 1,
                VolumePerUnit = dto.VolumePerUnit,
                MRP = dto.MRP,
                PurchasePrice = dto.PurchasePrice,
                SalePrice = dto.SalePrice,
                GSTPercent = dto.GSTPercent,
                CessPercent = dto.CessPercent,
                ReorderLevel = dto.ReorderLevel,
                CurrentStock = dto.OpeningStock,
                HSNCode = dto.HSNCode,
                Barcode = dto.Barcode,
                Description = dto.Description,
                IsStockItem = dto.IsStockItem,
                IsActive = true,
                CreatedAt = DateTime.UtcNow
            };

            _context.Products.Add(product);
            await _context.SaveChangesAsync();

            if (dto.IsStockItem && dto.OpeningStock > 0m && fy != null && wh != null)
            {
                var adjustment = new StockAdjustment
                {
                    CompanyId = companyId,
                    FinancialYearId = fy.Id,
                    WarehouseId = wh.Id,
                    AdjustmentNo = $"OB-PRD-{product.Id}",
                    AdjustmentDate = utcStockDate,
                    AdjustmentType = "Increase",
                    Remarks = $"Opening stock for {product.ProductName}",
                    IsCancelled = false,
                    Lines = new List<StockAdjustmentLine>
                    {
                        new StockAdjustmentLine
                        {
                            CompanyId = companyId,
                            ProductId = product.Id,
                            Quantity = dto.OpeningStock,
                            UnitCost = dto.PurchasePrice,
                            TotalValue = dto.OpeningStock * dto.PurchasePrice,
                            InventoryLayers = new List<InventoryLayer>
                            {
                                new InventoryLayer
                                {
                                    CompanyId = companyId,
                                    ProductId = product.Id,
                                    FinancialYearId = fy.Id,
                                    WarehouseId = wh.Id,
                                    OriginalQty = dto.OpeningStock,
                                    RemainingQty = dto.OpeningStock,
                                    CostPrice = dto.PurchasePrice,
                                    LayerDate = utcStockDate,
                                    IsCancelled = false
                                }
                            }
                        }
                    }
                };
                _context.StockAdjustments.Add(adjustment);
                await _context.SaveChangesAsync();
            }

            return product.Id;
        }

        public async Task UpdateProductAsync(int id, ProductCreateDto dto, int companyId)
        {
            if (!ValidateProductData(dto, out var errorMessage))
            {
                throw new CheckBook.Domain.Common.Exceptions.BusinessException(errorMessage);
            }

            var product = await _context.Products
                .FirstOrDefaultAsync(p => p.Id == id && p.CompanyId == companyId);

            if (product == null) throw new System.Exception("Product not found");

            var trimmedName = (dto.ProductName ?? string.Empty).Trim();
            if (string.IsNullOrWhiteSpace(trimmedName))
            {
                throw new CheckBook.Domain.Common.Exceptions.BusinessException("Product name is required.");
            }
            bool duplicateName = await _context.Products
                .AnyAsync(p => p.CompanyId == companyId &&
                               p.IsActive &&
                               p.Id != id &&
                               p.ProductName.Trim().ToLower() == trimmedName.ToLower());
            if (duplicateName)
            {
                throw new CheckBook.Domain.Common.Exceptions.BusinessException($"Product '{trimmedName}' already exists.");
            }

            var trimmedBarcode = string.IsNullOrWhiteSpace(dto.Barcode) ? string.Empty : dto.Barcode.Trim();
            if (!string.IsNullOrWhiteSpace(trimmedBarcode))
            {
                bool duplicateBarcode = await _context.Products
                    .AnyAsync(p => p.CompanyId == companyId &&
                                   p.IsActive &&
                                   p.Id != id &&
                                   p.Barcode != null &&
                                   p.Barcode.Trim().ToLower() == trimmedBarcode.ToLower());
                if (duplicateBarcode)
                {
                    throw new CheckBook.Domain.Common.Exceptions.BusinessException($"Product barcode '{trimmedBarcode}' already exists.");
                }
            }

            var updatedCode = string.IsNullOrWhiteSpace(dto.ProductCode)
                ? product.ProductCode
                : dto.ProductCode.Trim();
            if (!string.IsNullOrWhiteSpace(updatedCode))
            {
                bool duplicateCode = await _context.Products
                    .AnyAsync(p => p.CompanyId == companyId &&
                                   p.IsActive &&
                                   p.Id != id &&
                                   p.ProductCode.ToLower() == updatedCode.ToLower());
                if (duplicateCode)
                {
                    throw new DuplicateDocumentNumberException($"Product Code '{updatedCode}' already exists.");
                }
            }

            product.ProductCode = updatedCode;
            product.ProductName = trimmedName;
            product.Category = dto.Category;
            product.ProductGroup = dto.ProductGroup;
            product.Unit = dto.Unit;
            product.UnitsPerBox = dto.UnitsPerBox > 0 ? dto.UnitsPerBox : 1;
            product.VolumePerUnit = dto.VolumePerUnit;
            product.MRP = dto.MRP;
            product.PurchasePrice = dto.PurchasePrice;
            product.SalePrice = dto.SalePrice;
            product.GSTPercent = dto.GSTPercent;
            product.CessPercent = dto.CessPercent;
            product.ReorderLevel = dto.ReorderLevel;
            product.HSNCode = dto.HSNCode;
            product.Barcode = trimmedBarcode;
            product.Description = dto.Description;
            product.IsStockItem = dto.IsStockItem;
            
            product.UpdatedAt = DateTime.UtcNow;

            await _context.SaveChangesAsync();
        }

        public async Task DeleteProductAsync(int id, int companyId)
        {
            var product = await _context.Products
                .FirstOrDefaultAsync(p => p.Id == id && p.CompanyId == companyId);

            if (product == null) throw new System.Exception("Product not found");

            bool isUsed = await _context.InvoiceItems.AnyAsync(i => i.ProductId == id) ||
                          await _context.InventoryLayers.AnyAsync(l => l.ProductId == id);

            if (isUsed)
            {
                throw new CheckBook.Domain.Common.Exceptions.BusinessException("Cannot delete product because it is being used in active transactions.");
            }

            product.IsActive = false;
            product.UpdatedAt = DateTime.UtcNow;

            await _context.SaveChangesAsync();
        }

        public async Task<BulkDeleteResultDto> BulkDeleteProductsAsync(
            IReadOnlyCollection<int> ids,
            int companyId)
        {
            var distinctIds = (ids ?? Array.Empty<int>())
                .Where(id => id > 0)
                .Distinct()
                .ToList();
            if (distinctIds.Count == 0)
            {
                return new BulkDeleteResultDto();
            }

            var products = await _context.Products
                .Where(p => distinctIds.Contains(p.Id) &&
                            p.CompanyId == companyId &&
                            p.IsActive)
                .ToListAsync();

            if (products.Count == 0)
            {
                return new BulkDeleteResultDto
                {
                    DeletedCount = 0,
                    FailedCount = distinctIds.Count
                };
            }

            var matchedIds = products.Select(p => p.Id).ToList();
            var usedInInvoices = await _context.InvoiceItems
                .AsNoTracking()
                .Where(i => matchedIds.Contains(i.ProductId))
                .Select(i => i.ProductId)
                .Distinct()
                .ToListAsync();
            var usedInLayers = await _context.InventoryLayers
                .AsNoTracking()
                .Where(l => matchedIds.Contains(l.ProductId))
                .Select(l => l.ProductId)
                .Distinct()
                .ToListAsync();

            var usedSet = usedInInvoices.Concat(usedInLayers).ToHashSet();
            var now = DateTime.UtcNow;
            int deleted = 0;

            foreach (var product in products)
            {
                if (usedSet.Contains(product.Id))
                {
                    continue;
                }
                product.IsActive = false;
                product.UpdatedAt = now;
                deleted++;
            }

            if (deleted > 0)
            {
                await _context.SaveChangesAsync();
            }

            return new BulkDeleteResultDto
            {
                DeletedCount = deleted,
                FailedCount = distinctIds.Count - deleted
            };
        }

        public async Task<IEnumerable<ProductCategoryDto>> GetCategoriesAsync(int companyId)
        {
            var existing = await _context.ProductCategories
                .Where(c => c.CompanyId == companyId && c.IsActive)
                .ToListAsync();

            var existingNames = existing.Select(c => c.Name.ToLowerInvariant()).ToHashSet();
            var distinctFromProducts = await _context.Products
                .Where(p => p.CompanyId == companyId && p.IsActive && p.Category != "")
                .Select(p => p.Category)
                .Distinct()
                .ToListAsync();

            var toAdd = new List<ProductCategory>();
            foreach (var cat in distinctFromProducts)
            {
                var trimmed = cat.Trim();
                if (!string.IsNullOrEmpty(trimmed) && existingNames.Add(trimmed.ToLowerInvariant()))
                {
                    toAdd.Add(new ProductCategory
                    {
                        CompanyId = companyId,
                        Name = trimmed,
                        IsActive = true,
                        CreatedAt = DateTime.UtcNow
                    });
                }
            }
            if (toAdd.Count > 0)
            {
                _context.ProductCategories.AddRange(toAdd);
                await _context.SaveChangesAsync();
                existing.AddRange(toAdd);
            }

            return existing.OrderBy(c => c.Name).Select(c => new ProductCategoryDto
            {
                Id = c.Id,
                CompanyId = c.CompanyId,
                Name = c.Name,
                Description = c.Description,
                IsActive = c.IsActive
            }).ToList();
        }

        public async Task<ProductCategoryDto> CreateCategoryAsync(int companyId, ProductMasterNameDto dto)
        {
            var name = dto.Name.Trim();
            bool exists = await _context.ProductCategories
                .AnyAsync(c => c.CompanyId == companyId && c.IsActive && c.Name.ToLower() == name.ToLower());
            if (exists)
                throw new CheckBook.Domain.Common.Exceptions.BusinessException($"Product Category '{name}' already exists.");

            var entity = new ProductCategory
            {
                CompanyId = companyId,
                Name = name,
                Description = dto.Description.Trim(),
                IsActive = true,
                CreatedAt = DateTime.UtcNow
            };
            _context.ProductCategories.Add(entity);
            await _context.SaveChangesAsync();

            return new ProductCategoryDto
            {
                Id = entity.Id,
                CompanyId = entity.CompanyId,
                Name = entity.Name,
                Description = entity.Description,
                IsActive = entity.IsActive
            };
        }

        public async Task<ProductCategoryDto?> UpdateCategoryAsync(int id, int companyId, ProductMasterNameDto dto)
        {
            var entity = await _context.ProductCategories
                .FirstOrDefaultAsync(c => c.Id == id && c.CompanyId == companyId && c.IsActive);
            if (entity == null) return null;

            var name = dto.Name.Trim();
            bool dup = await _context.ProductCategories
                .AnyAsync(c => c.CompanyId == companyId && c.Id != id && c.IsActive && c.Name.ToLower() == name.ToLower());
            if (dup)
                throw new CheckBook.Domain.Common.Exceptions.BusinessException($"Product Category '{name}' already exists.");

            var oldName = entity.Name;
            entity.Name = name;
            entity.Description = dto.Description.Trim();
            entity.UpdatedAt = DateTime.UtcNow;

            if (!string.Equals(oldName, name, StringComparison.Ordinal))
            {
                var linkedProducts = await _context.Products
                    .Where(p => p.CompanyId == companyId && p.IsActive && p.Category == oldName)
                    .ToListAsync();
                foreach (var p in linkedProducts) p.Category = name;
            }

            await _context.SaveChangesAsync();

            return new ProductCategoryDto
            {
                Id = entity.Id,
                CompanyId = entity.CompanyId,
                Name = entity.Name,
                Description = entity.Description,
                IsActive = entity.IsActive
            };
        }

        public async Task DeleteCategoryAsync(int id, int companyId)
        {
            var entity = await _context.ProductCategories
                .FirstOrDefaultAsync(c => c.Id == id && c.CompanyId == companyId && c.IsActive);
            if (entity == null)
                throw new KeyNotFoundException("Product Category not found.");

            bool inUse = await _context.Products
                .AnyAsync(p => p.CompanyId == companyId && p.IsActive && p.Category.ToLower() == entity.Name.ToLower());
            if (inUse)
                throw new CheckBook.Domain.Common.Exceptions.BusinessException($"Cannot delete category '{entity.Name}' because it is used by active products.");

            entity.IsActive = false;
            entity.UpdatedAt = DateTime.UtcNow;
            await _context.SaveChangesAsync();
        }

        public async Task<IEnumerable<ProductGroupDto>> GetGroupsAsync(int companyId)
        {
            var existing = await _context.ProductGroups
                .Where(g => g.CompanyId == companyId && g.IsActive)
                .ToListAsync();

            var existingNames = existing.Select(g => g.Name.ToLowerInvariant()).ToHashSet();
            var distinctFromProducts = await _context.Products
                .Where(p => p.CompanyId == companyId && p.IsActive && p.ProductGroup != "")
                .Select(p => p.ProductGroup)
                .Distinct()
                .ToListAsync();

            var toAdd = new List<ProductGroup>();
            foreach (var grp in distinctFromProducts)
            {
                var trimmed = grp.Trim();
                if (!string.IsNullOrEmpty(trimmed) && existingNames.Add(trimmed.ToLowerInvariant()))
                {
                    toAdd.Add(new ProductGroup
                    {
                        CompanyId = companyId,
                        Name = trimmed,
                        IsActive = true,
                        CreatedAt = DateTime.UtcNow
                    });
                }
            }
            if (toAdd.Count > 0)
            {
                _context.ProductGroups.AddRange(toAdd);
                await _context.SaveChangesAsync();
                existing.AddRange(toAdd);
            }

            return existing.OrderBy(g => g.Name).Select(g => new ProductGroupDto
            {
                Id = g.Id,
                CompanyId = g.CompanyId,
                Name = g.Name,
                Description = g.Description,
                IsActive = g.IsActive
            }).ToList();
        }

        public async Task<ProductGroupDto> CreateGroupAsync(int companyId, ProductMasterNameDto dto)
        {
            var name = dto.Name.Trim();
            bool exists = await _context.ProductGroups
                .AnyAsync(g => g.CompanyId == companyId && g.IsActive && g.Name.ToLower() == name.ToLower());
            if (exists)
                throw new CheckBook.Domain.Common.Exceptions.BusinessException($"Product Group '{name}' already exists.");

            var entity = new ProductGroup
            {
                CompanyId = companyId,
                Name = name,
                Description = dto.Description.Trim(),
                IsActive = true,
                CreatedAt = DateTime.UtcNow
            };
            _context.ProductGroups.Add(entity);
            await _context.SaveChangesAsync();

            return new ProductGroupDto
            {
                Id = entity.Id,
                CompanyId = entity.CompanyId,
                Name = entity.Name,
                Description = entity.Description,
                IsActive = entity.IsActive
            };
        }

        public async Task<ProductGroupDto?> UpdateGroupAsync(int id, int companyId, ProductMasterNameDto dto)
        {
            var entity = await _context.ProductGroups
                .FirstOrDefaultAsync(g => g.Id == id && g.CompanyId == companyId && g.IsActive);
            if (entity == null) return null;

            var name = dto.Name.Trim();
            bool dup = await _context.ProductGroups
                .AnyAsync(g => g.CompanyId == companyId && g.Id != id && g.IsActive && g.Name.ToLower() == name.ToLower());
            if (dup)
                throw new CheckBook.Domain.Common.Exceptions.BusinessException($"Product Group '{name}' already exists.");

            var oldName = entity.Name;
            entity.Name = name;
            entity.Description = dto.Description.Trim();
            entity.UpdatedAt = DateTime.UtcNow;

            if (!string.Equals(oldName, name, StringComparison.Ordinal))
            {
                var linkedProducts = await _context.Products
                    .Where(p => p.CompanyId == companyId && p.IsActive && p.ProductGroup == oldName)
                    .ToListAsync();
                foreach (var p in linkedProducts) p.ProductGroup = name;
            }

            await _context.SaveChangesAsync();

            return new ProductGroupDto
            {
                Id = entity.Id,
                CompanyId = entity.CompanyId,
                Name = entity.Name,
                Description = entity.Description,
                IsActive = entity.IsActive
            };
        }

        public async Task DeleteGroupAsync(int id, int companyId)
        {
            var entity = await _context.ProductGroups
                .FirstOrDefaultAsync(g => g.Id == id && g.CompanyId == companyId && g.IsActive);
            if (entity == null)
                throw new KeyNotFoundException("Product Group not found.");

            bool inUse = await _context.Products
                .AnyAsync(p => p.CompanyId == companyId && p.IsActive && p.ProductGroup.ToLower() == entity.Name.ToLower());
            if (inUse)
                throw new CheckBook.Domain.Common.Exceptions.BusinessException($"Cannot delete group '{entity.Name}' because it is used by active products.");

            entity.IsActive = false;
            entity.UpdatedAt = DateTime.UtcNow;
            await _context.SaveChangesAsync();
        }
    }
}
