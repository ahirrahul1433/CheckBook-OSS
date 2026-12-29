using System.ComponentModel.DataAnnotations;

namespace CheckBook.Application.Inventory.DTOs
{
    public class StockAdjustmentLineCreateDto
    {
        [Required]
        public int ProductId { get; set; }

        [Required]
        [Range(0.01, double.MaxValue, ErrorMessage = "Quantity must be greater than zero")]
        public decimal Quantity { get; set; }

        [Range(0, double.MaxValue, ErrorMessage = "UnitCost cannot be negative.")]
        public decimal UnitCost { get; set; } // Required for Increase, ignored for Decrease
    }

    public class StockAdjustmentCreateDto
    {
        public int? WarehouseId { get; set; }
        [Required]
        public string AdjustmentType { get; set; } = string.Empty; // "Increase" or "Decrease"

        [Required]
        public DateTime AdjustmentDate { get; set; }

        public string Remarks { get; set; } = string.Empty;

        [Required]
        [MinLength(1, ErrorMessage = "At least one item is required.")]
        public List<StockAdjustmentLineCreateDto> Lines { get; set; } = [];
    }

    public class StockAdjustmentLineDto
    {
        public int Id { get; set; }
        public int ProductId { get; set; }
        public string ProductName { get; set; } = string.Empty;
        public decimal Quantity { get; set; }
        public decimal UnitCost { get; set; }
        public decimal TotalValue { get; set; }
    }

    public class StockAdjustmentDto
    {
        public int Id { get; set; }
        public string AdjustmentNo { get; set; } = string.Empty;
        public DateTime AdjustmentDate { get; set; }
        public string AdjustmentType { get; set; } = string.Empty;
        public string Remarks { get; set; } = string.Empty;
        public bool IsCancelled { get; set; }
        public int? JournalId { get; set; }
        public List<StockAdjustmentLineDto> Lines { get; set; } = [];
    }
}
