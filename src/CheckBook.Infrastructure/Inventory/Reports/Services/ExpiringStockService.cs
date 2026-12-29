using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using CheckBook.Application.Reports.Inventory.DTOs;
using CheckBook.Application.Reports.Inventory.Interfaces;
using CheckBook.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace CheckBook.Infrastructure.Inventory.Reports.Services
{
    public class ExpiringStockService(ApplicationDbContext context) : IExpiringStockService
    {
        private readonly ApplicationDbContext _context = context;

        public async Task<IEnumerable<ExpiringStockDto>> GetExpiringStockAsync(int companyId, int withinDays = 30)
        {
            var todayUtc = DateTime.UtcNow.Date;
            var cutoffUtc = todayUtc.AddDays(withinDays);

            var layers = await _context.InventoryLayers
                .AsNoTracking()
                .Include(l => l.Product)
                .Where(l => l.CompanyId == companyId &&
                            !l.IsCancelled &&
                            l.RemainingQty > 0 &&
                            l.ExpiryDate != null &&
                            l.ExpiryDate <= cutoffUtc)
                .OrderBy(l => l.ExpiryDate)
                .ToListAsync();

            return layers.Select(l =>
            {
                var expiry = l.ExpiryDate!.Value;
                var daysLeft = (int)Math.Floor((expiry.Date - todayUtc).TotalDays);
                var status = daysLeft < 0
                    ? "Expired"
                    : daysLeft <= 15
                        ? "Critical"
                        : "Warning";

                return new ExpiringStockDto
                {
                    ProductId = l.ProductId,
                    ProductName = l.Product?.ProductName ?? string.Empty,
                    BatchNo = l.BatchNo,
                    ExpiryDate = expiry,
                    RemainingQty = l.RemainingQty,
                    DaysLeft = daysLeft,
                    Status = status
                };
            }).ToList();
        }
    }
}
