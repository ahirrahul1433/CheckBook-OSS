using System;
using System.Collections.Generic;

namespace CheckBook.Application.Masters.DTOs
{
    public class PurchaseBillImportItemDto
    {
        public string ProductName { get; set; } = string.Empty;
        public int? MatchedProductId { get; set; }
        public string? MatchedProductName { get; set; }
        public bool IsNewProduct { get; set; }
        public string HsnCode { get; set; } = string.Empty;
        public decimal Quantity { get; set; }
        public decimal FreeQuantity { get; set; }
        public decimal Rate { get; set; }
        public decimal Discount { get; set; }
        public decimal GstPercent { get; set; }
        public decimal NetAmount { get; set; }
    }

    public class PurchaseBillImportDto
    {
        public string BillNo { get; set; } = string.Empty;
        public DateTime BillDate { get; set; }
        public string SupplierName { get; set; } = string.Empty;
        public int? MatchedSupplierId { get; set; }
        public string? MatchedSupplierName { get; set; }
        public bool IsNewSupplier { get; set; }
        public decimal GrandTotal { get; set; }
        public bool IsDuplicate { get; set; }
        public string? DuplicateReason { get; set; }
        public string? ValidationError { get; set; }
        public List<PurchaseBillImportItemDto> Items { get; set; } = new();
    }

    public class PurchaseBillBulkParseResponseDto
    {
        public string DetectedFormat { get; set; } = string.Empty;
        public int TotalBills { get; set; }
        public int TotalItems { get; set; }
        public decimal GrandTotal { get; set; }
        public int DuplicateCount { get; set; }
        public List<PurchaseBillImportDto> Bills { get; set; } = new();
        public List<string> Warnings { get; set; } = new();
    }

    public class PurchaseBillBulkCommitRequestDto
    {
        public bool AutoCreateMissingMasters { get; set; } = true;
        public bool AtomicAllOrNothing { get; set; } = false;
        public bool AllowNegativeStock { get; set; } = false;
        public List<PurchaseBillImportDto> Bills { get; set; } = new();
    }

    public class PurchaseBillBulkCommitResponseDto
    {
        public int ImportedCount { get; set; }
        public int SkippedCount { get; set; }
        public int CreatedSuppliersCount { get; set; }
        public int CreatedProductsCount { get; set; }
        public List<string> Errors { get; set; } = new();
    }
}
