namespace CheckBook.Application.Reports.Inventory.DTOs
{
    public class ReorderLevelDto
    {
        public int ProductId { get; set; }
        public string ProductCode { get; set; } = string.Empty;
        public string ProductName { get; set; } = string.Empty;
        public string Category { get; set; } = string.Empty;
        public decimal CurrentStock { get; set; }
        public decimal ReorderLevel { get; set; }
        public decimal Shortfall { get; set; }
    }
}
