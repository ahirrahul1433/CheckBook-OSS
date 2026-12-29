using CheckBook.Domain.Common;

namespace CheckBook.Domain.Inventory
{
    public class StockTransferLine : ITenantEntity
    {
        public int Id { get; set; }
        public int? CompanyId { get; set; }
        public int StockTransferId { get; set; }
        
        public int ProductId { get; set; }
        public int FromWarehouseId { get; set; }
        public int ToWarehouseId { get; set; }
        
        public decimal Quantity { get; set; }
        
        public StockTransfer? StockTransfer { get; set; }
        public Product? Product { get; set; }
        public Warehouse? FromWarehouse { get; set; }
        public Warehouse? ToWarehouse { get; set; }
    }
}
