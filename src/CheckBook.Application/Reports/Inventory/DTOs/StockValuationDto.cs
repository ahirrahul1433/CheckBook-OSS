namespace CheckBook.Application.Reports.Inventory.DTOs
{
    public class StockValuationDto
    {
        public int ProductId { get; set; }
        public string ProductCode { get; set; } = string.Empty;
        public string ProductName { get; set; } = string.Empty;
        public string Category { get; set; } = string.Empty;
        public decimal CurrentStock { get; set; }
        public decimal AvgCostPrice { get; set; }
        public decimal TotalValue { get; set; }
    }
}
