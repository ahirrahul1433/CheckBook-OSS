using System;
using System.Collections.Generic;
using System.ComponentModel.DataAnnotations;

namespace CheckBook.Application.Inventory.DTOs
{
    public class StockTransferLineCreateDto
    {
        [Required] public int ProductId { get; set; }
        [Required] public int FromWarehouseId { get; set; }
        [Required] public int ToWarehouseId { get; set; }
        [Required] [Range(0.01, double.MaxValue)] public decimal Quantity { get; set; }
    }

    public class StockTransferCreateDto
    {
        [Required] public DateTime TransferDate { get; set; }
        public string Remarks { get; set; } = string.Empty;
        [Required] [MinLength(1)] public List<StockTransferLineCreateDto> Lines { get; set; } = new();
    }

    public class StockTransferLineDto
    {
        public int Id { get; set; }
        public int ProductId { get; set; }
        public string ProductName { get; set; } = string.Empty;
        public int FromWarehouseId { get; set; }
        public string FromWarehouseName { get; set; } = string.Empty;
        public int ToWarehouseId { get; set; }
        public string ToWarehouseName { get; set; } = string.Empty;
        public decimal Quantity { get; set; }
    }

    public class StockTransferDto
    {
        public int Id { get; set; }
        public string TransferNo { get; set; } = string.Empty;
        public DateTime TransferDate { get; set; }
        public string Remarks { get; set; } = string.Empty;
        public string Status { get; set; } = string.Empty;
        public List<StockTransferLineDto> Lines { get; set; } = new();
    }
}
