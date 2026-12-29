using CheckBook.Domain.Common;
using CheckBook.Domain.Inventory;

namespace CheckBook.Domain.Sales
{
    public class TradeOrderItem : ITenantEntity
    {
        public int Id { get; set; }
        public int? CompanyId { get; set; }
        public int TradeOrderId { get; set; }
        public int ProductId { get; set; }

        public decimal Quantity { get; set; }
        public decimal FreeQuantity { get; set; }
        public decimal Rate { get; set; }
        public decimal Discount { get; set; }
        public decimal GSTPercent { get; set; }
        public decimal TaxAmount { get; set; }
        public decimal LineTotal { get; set; }

        // Navigation properties
        public TradeOrder? TradeOrder { get; set; }
        public Product? Product { get; set; }
    }
}
