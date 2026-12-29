using CheckBook.Domain.Common;
using CheckBook.Domain.Accounting;
using CheckBook.Domain.Masters;

namespace CheckBook.Domain.Inventory
{
    public class StockAdjustment : ITenantEntity
    {
        public int Id { get; set; }
        public int? CompanyId { get; set; }
        public int FinancialYearId { get; set; }
        public int WarehouseId { get; set; }
        public int? JournalId { get; set; }

        public string AdjustmentNo { get; set; } = string.Empty;
        public DateTime AdjustmentDate { get; set; }
        public string AdjustmentType { get; set; } = string.Empty; // Increase, Decrease
        public string Remarks { get; set; } = string.Empty;
        public bool IsCancelled { get; set; }

        public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
        public string? CreatedBy { get; set; }
        public DateTime? UpdatedAt { get; set; }
        public string? UpdatedBy { get; set; }

        // Navigation properties
        public Company? Company { get; set; }
        public FinancialYear? FinancialYear { get; set; }
        public Journal? Journal { get; set; }
        public ICollection<StockAdjustmentLine>? Lines { get; set; }
        public Warehouse? Warehouse { get; set; }
    }
}
