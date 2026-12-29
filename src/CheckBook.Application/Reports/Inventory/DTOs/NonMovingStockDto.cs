using System;
namespace CheckBook.Application.Reports.Inventory.DTOs
{
    public class NonMovingStockDto
    {
        public int ProductId { get; set; }
        public string ProductCode { get; set; } = string.Empty;
        public string ProductName { get; set; } = string.Empty;
        public string Category { get; set; } = string.Empty;
        public decimal CurrentStock { get; set; }
        public DateTime? LastTransactionDate { get; set; }
        public int DaysSinceLastTransaction { get; set; }
    }
}
