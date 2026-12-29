using CheckBook.Domain.Common;
using CheckBook.Domain.Accounting;
using CheckBook.Domain.Sales;

namespace CheckBook.Domain.Inventory
{
    /// <summary>
    /// Represents a FIFO inventory cost layer. Each purchase or inward adjustment creates a layer.
    /// Layers are consumed in FIFO order during sales and outward adjustments.
    /// </summary>
    public class InventoryLayer : ITenantEntity
    {
        public int Id { get; set; }
        public int? CompanyId { get; set; }

        public int ProductId { get; set; }
        public int? InvoiceItemId { get; set; }
        public int? StockAdjustmentLineId { get; set; }
        public int? StockTransferLineId { get; set; }
        public int FinancialYearId { get; set; }
        public int WarehouseId { get; set; }

        public decimal OriginalQty { get; set; }
        public decimal RemainingQty { get; set; }
        public decimal CostPrice { get; set; }
        public bool IsCancelled { get; set; }
        public DateTime LayerDate { get; set; }
        public string? BatchNo { get; set; }
        public DateTime? MfgDate { get; set; }
        public DateTime? ExpiryDate { get; set; }

        // Navigation properties
        public Product? Product { get; set; }
        public FinancialYear? FinancialYear { get; set; }
        public InvoiceItem? InvoiceItem { get; set; }
        public StockAdjustmentLine? StockAdjustmentLine { get; set; }
        public StockTransferLine? StockTransferLine { get; set; }
        public Warehouse? Warehouse { get; set; }
    }
}
