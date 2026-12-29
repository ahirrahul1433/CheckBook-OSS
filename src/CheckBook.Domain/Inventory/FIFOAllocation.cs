using CheckBook.Domain.Common;
using CheckBook.Domain.Sales;

namespace CheckBook.Domain.Inventory
{
    /// <summary>
    /// Records which inventory layer a sale or adjustment consumed from (FIFO traceability).
    /// </summary>
    public class FIFOAllocation : ITenantEntity
    {
        public int Id { get; set; }
        public int? CompanyId { get; set; }

        public int? SaleInvoiceItemId { get; set; }
        public int? StockTransferLineId { get; set; }
        public int? StockAdjustmentLineId { get; set; }
        public int InventoryLayerId { get; set; }

        public decimal Quantity { get; set; }
        public decimal CostPrice { get; set; }

        // Navigation properties
        public InvoiceItem? SaleInvoiceItem { get; set; }
        public StockTransferLine? StockTransferLine { get; set; }
        public StockAdjustmentLine? StockAdjustmentLine { get; set; }
        public InventoryLayer? InventoryLayer { get; set; }
    }
}
