using System;
using System.Collections.Generic;
using System.Threading.Tasks;

namespace CheckBook.Application.Reports.Inventory.DTOs
{
    public class ExpiringStockDto
    {
        public int ProductId { get; set; }
        public string ProductName { get; set; } = string.Empty;
        public string? BatchNo { get; set; }
        public DateTime ExpiryDate { get; set; }
        public decimal RemainingQty { get; set; }
        public int DaysLeft { get; set; }
        public string Status { get; set; } = string.Empty;
    }
}

namespace CheckBook.Application.Reports.Inventory.Interfaces
{
    using DTOs;

    public interface IExpiringStockService
    {
        Task<IEnumerable<ExpiringStockDto>> GetExpiringStockAsync(int companyId, int withinDays = 30);
    }
}
