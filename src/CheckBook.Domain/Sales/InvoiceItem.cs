using CheckBook.Domain.Common;
using CheckBook.Domain.Inventory;
using CheckBook.Domain.Taxation;

namespace CheckBook.Domain.Sales
{
    /// <summary>
    /// Line item on a sales or purchase invoice.
    /// Decimal precision (18,2) configured in Infrastructure.Persistence.Configurations.InvoiceItemConfiguration.
    /// </summary>
    public class InvoiceItem : ITenantEntity
    {
        public int Id { get; set; }
        public int? CompanyId { get; set; }
        public int InvoiceId { get; set; }
        public int ProductId { get; set; }

        public decimal Quantity { get; set; }
        public decimal FreeQuantity { get; set; } = 0m;
        public decimal Rate { get; set; }
        public decimal Discount { get; set; }
        public decimal GSTPercent { get; set; }
        public decimal Amount { get; set; }
        public decimal TaxableAmount { get; set; }
        public decimal CGSTAmount { get; set; }
        public decimal SGSTAmount { get; set; }
        public decimal IGSTAmount { get; set; }
        public decimal CessPercent { get; set; } = 0;
        public decimal CessAmount { get; set; } = 0;
        public ItcEligibility ItcEligibility { get; set; } = ItcEligibility.Eligible;

        public bool IsPriceOverridden { get; set; }
        public string OverrideReason { get; set; } = string.Empty;
        public int? OriginalInvoiceItemId { get; set; }
        public string? BatchNo { get; set; }
        public DateTime? MfgDate { get; set; }
        public DateTime? ExpiryDate { get; set; }

        // Navigation properties
        public Invoice? Invoice { get; set; }
        public Product? Product { get; set; }
        public ICollection<InventoryLayer>? InventoryLayers { get; set; }
        public ICollection<FIFOAllocation>? FIFOAllocations { get; set; }
        public InvoiceItem? OriginalInvoiceItem { get; set; }
    }
}
