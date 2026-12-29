using CheckBook.Application.Inventory.DTOs;
using CheckBook.Application.Inventory.Interfaces;
using CheckBook.Domain.Inventory;
using CheckBook.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;

namespace CheckBook.Infrastructure.Inventory.Services
{
    public class WarehouseService : IWarehouseService
    {
        private readonly ApplicationDbContext _context;

        public WarehouseService(ApplicationDbContext context)
        {
            _context = context;
        }

        public async Task<int> CreateWarehouseAsync(int companyId, WarehouseCreateDto dto, string username)
        {
            var warehouse = new Warehouse
            {
                CompanyId = companyId,
                WarehouseCode = dto.WarehouseCode,
                WarehouseName = dto.WarehouseName,
                IsActive = true,
                CreatedBy = username
            };
            _context.Warehouses.Add(warehouse);
            await _context.SaveChangesAsync();
            return warehouse.Id;
        }

        public async Task<WarehouseDto?> GetWarehouseAsync(int companyId, int id)
        {
            return await GetWarehouseByIdAsync(id, companyId);
        }

        public async Task<WarehouseDto?> GetWarehouseByIdAsync(int id, int companyId)
        {
            var w = await _context.Warehouses
                .AsNoTracking()
                .FirstOrDefaultAsync(x => x.Id == id && x.CompanyId == companyId && x.IsActive);
            if (w == null) return null;
            return new WarehouseDto { Id = w.Id, WarehouseCode = w.WarehouseCode, WarehouseName = w.WarehouseName, IsActive = w.IsActive };
        }

        public async Task<IEnumerable<WarehouseDto>> GetAllWarehousesAsync(int companyId)
        {
            return await _context.Warehouses
                .AsNoTracking()
                .Where(x => x.CompanyId == companyId && x.IsActive)
                .Select(w => new WarehouseDto { Id = w.Id, WarehouseCode = w.WarehouseCode, WarehouseName = w.WarehouseName, IsActive = w.IsActive })
                .ToListAsync();
        }

        public async Task UpdateWarehouseAsync(int id, int companyId, WarehouseCreateDto dto, string username)
        {
            var warehouse = await _context.Warehouses
                .FirstOrDefaultAsync(x => x.Id == id && x.CompanyId == companyId && x.IsActive);
            if (warehouse == null)
                throw new KeyNotFoundException("Warehouse not found.");

            warehouse.WarehouseCode = dto.WarehouseCode;
            warehouse.WarehouseName = dto.WarehouseName;

            await _context.SaveChangesAsync();
        }

        public async Task DeleteWarehouseAsync(int id, int companyId, string username)
        {
            var warehouse = await _context.Warehouses
                .FirstOrDefaultAsync(x => x.Id == id && x.CompanyId == companyId && x.IsActive);
            if (warehouse == null)
                throw new KeyNotFoundException("Warehouse not found.");

            var hasStock = await _context.InventoryLayers
                .AnyAsync(il => il.CompanyId == companyId && il.WarehouseId == id && !il.IsCancelled && il.RemainingQty > 0);
            if (hasStock)
                throw new InvalidOperationException("Cannot delete warehouse with remaining stock.");

            warehouse.IsActive = false;

            await _context.SaveChangesAsync();
        }
    }
}
