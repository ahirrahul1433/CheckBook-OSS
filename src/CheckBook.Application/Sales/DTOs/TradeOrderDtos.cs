using System;
using System.Collections.Generic;
using System.ComponentModel.DataAnnotations;

namespace CheckBook.Application.Sales.DTOs
{
    public class TradeOrderItemDto
    {
        public int Id { get; set; }
        public int ProductId { get; set; }
        public string ProductName { get; set; } = string.Empty;
        public string ProductCode { get; set; } = string.Empty;
        public string Unit { get; set; } = "PCS";
        public string HSNCode { get; set; } = string.Empty;
        public decimal Quantity { get; set; }
        public decimal FreeQuantity { get; set; }
        public decimal Rate { get; set; }
        public decimal Discount { get; set; }
        public decimal GSTPercent { get; set; }
        public decimal TaxAmount { get; set; }
        public decimal LineTotal { get; set; }
    }

    public class TradeOrderDto
    {
        public int Id { get; set; }
        public int? CompanyId { get; set; }
        public int FinancialYearId { get; set; }
        public string OrderType { get; set; } = "Quotation";
        public string OrderNo { get; set; } = string.Empty;
        public DateTime OrderDate { get; set; }
        public DateTime? ValidUntilDate { get; set; }
        public int PartyId { get; set; }
        public string PartyName { get; set; } = string.Empty;
        public int? WarehouseId { get; set; }
        public string? WarehouseName { get; set; }
        public string Status { get; set; } = "Draft";
        public decimal GrossAmount { get; set; }
        public decimal DiscountAmount { get; set; }
        public decimal TaxAmount { get; set; }
        public decimal NetAmount { get; set; }
        public string Notes { get; set; } = string.Empty;
        public int? ConvertedInvoiceId { get; set; }
        public string? ConvertedInvoiceNo { get; set; }
        public bool IsCancelled { get; set; }
        public DateTime CreatedAt { get; set; }
        public List<TradeOrderItemDto> Items { get; set; } = [];
    }

    public class TradeOrderItemCreateDto
    {
        [Required]
        public int ProductId { get; set; }
        public decimal Quantity { get; set; }
        public decimal FreeQuantity { get; set; }
        public decimal Rate { get; set; }
        public decimal Discount { get; set; }
        public decimal GSTPercent { get; set; }
    }

    public class TradeOrderCreateUpdateDto
    {
        public int? CompanyId { get; set; }
        public int FinancialYearId { get; set; }

        [Required]
        public string OrderType { get; set; } = "Quotation";
        public string? OrderNo { get; set; }
        public DateTime OrderDate { get; set; }
        public DateTime? ValidUntilDate { get; set; }

        [Required]
        public int PartyId { get; set; }
        public int? WarehouseId { get; set; }
        public string Status { get; set; } = "Draft";
        public string Notes { get; set; } = string.Empty;

        [Required]
        [MinLength(1, ErrorMessage = "At least one product item is required.")]
        public List<TradeOrderItemCreateDto> Items { get; set; } = [];
    }

    public class ConvertOrderToInvoiceRequestDto
    {
        public bool AllowNegativeStock { get; set; }
        public DateTime? InvoiceDate { get; set; }
        public string? PaymentMode { get; set; }
    }

    public class ConvertOrderToInvoiceResponseDto
    {
        public TradeOrderDto Order { get; set; } = new();
        public InvoiceDetailsDto Invoice { get; set; } = new();
    }
}
