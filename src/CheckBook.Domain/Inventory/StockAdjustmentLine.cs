using CheckBook.Domain.Common;

namespace CheckBook.Domain.Inventory
{
    public class StockAdjustmentLine : ITenantEntity
    {
        public int Id { get; set; }
        public int? CompanyId { get; set; }

        public int StockAdjustmentId { get; set; }
        public int ProductId { get; set; }

        public decimal Quantity { get; set; }
        public decimal UnitCost { get; set; }
        public decimal TotalValue { get; set; }

        // Navigation properties
        public StockAdjustment? StockAdjustment { get; set; }
        public Product? Product { get; set; }
        public ICollection<InventoryLayer>? InventoryLayers { get; set; }
        public ICollection<FIFOAllocation>? FIFOAllocations { get; set; }
    }
}
