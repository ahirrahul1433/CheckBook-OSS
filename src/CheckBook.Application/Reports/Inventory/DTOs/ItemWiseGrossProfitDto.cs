namespace CheckBook.Application.Reports.Inventory.DTOs
{
    public class ItemWiseGrossProfitDto
    {
        public int ProductId { get; set; }
        public string ProductCode { get; set; } = string.Empty;
        public string ProductName { get; set; } = string.Empty;
        public string Category { get; set; } = string.Empty;
        public decimal SaleQty { get; set; }
        public decimal SaleValue { get; set; }
        public decimal COGS { get; set; }
        public decimal GrossProfit { get; set; }
        public decimal GPMarginPercent { get; set; }
    }
}
