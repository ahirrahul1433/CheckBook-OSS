using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

namespace CheckBook.Application.Inventory.Interfaces
{
    public class ProductLedgerEntryDto
    {
        public DateTime Date { get; set; }
        public string DocumentType { get; set; } = string.Empty;
        public string DocumentNo { get; set; } = string.Empty;
        public string Description { get; set; } = string.Empty;
        public decimal Inward { get; set; }
        public decimal Outward { get; set; }
        public decimal Balance { get; set; }
        public decimal CostPrice { get; set; }
        public decimal TotalValue { get; set; }
    }

    public interface IProductLedgerService
    {
        Task<IEnumerable<ProductLedgerEntryDto>> GetProductLedgerAsync(int companyId, int productId, int? warehouseId, DateTime fromDate, DateTime toDate, CancellationToken ct = default);
    }
}
