using CheckBook.Domain.Common;
using CheckBook.Domain.Masters;
using CheckBook.Domain.Accounting;
using CheckBook.Domain.Taxation;

namespace CheckBook.Domain.Sales
{
    /// <summary>
    /// Sales or purchase invoice header.
    /// Database-level precision (decimal(18,2)) is configured in Infrastructure.Persistence.Configurations.InvoiceConfiguration.
    /// </summary>
    public class Invoice : ITenantEntity
    {
        public int Id { get; set; }
        public int? CompanyId { get; set; }
        public int PartyId { get; set; }
        public int? JournalId { get; set; }
        public int FinancialYearId { get; set; }
        public int? WarehouseId { get; set; }
        public int? OriginalInvoiceId { get; set; }

        public string InvoiceType { get; set; } = string.Empty;
        public string InvoiceNo { get; set; } = string.Empty;
        public string? DocumentNo { get; set; }
        public DateTime InvoiceDate { get; set; }
        public DateTime? DueDate { get; set; }
        
        public string PlaceOfSupply { get; set; } = string.Empty;
        public string? NoteReason { get; set; }
        public GstReconciliationStatus GstReconciliationStatus { get; set; } = GstReconciliationStatus.Pending;

        public decimal GrossAmount { get; set; }
        public decimal DiscountAmount { get; set; }
        public decimal TaxAmount { get; set; }
        public decimal NetAmount { get; set; }
        public decimal CGSTAmount { get; set; }
        public decimal SGSTAmount { get; set; }
        public decimal IGSTAmount { get; set; }
        public decimal CessAmount { get; set; } = 0;
        public bool IsTaxInclusive { get; set; } = false;
        public bool IsReverseCharge { get; set; } = false;
        public bool IsExportLut { get; set; } = false;
        public string? LutNumber { get; set; }
        public decimal AdditionalChargesTotal { get; set; }

        // Phase 9 - e-Invoice (NIC/IRN) & GST IMS
        public string? Irn { get; set; }
        public string? AckNo { get; set; }
        public DateTime? AckDate { get; set; }
        public string? SignedQrCode { get; set; }
        public string? EInvoiceStatus { get; set; }
        public string? ImsAction { get; set; }

        public string Remarks { get; set; } = string.Empty;
        public bool IsCancelled { get; set; }

        // Batch 3: Audit Tick Mark & Re-Audit Tracking
        public bool IsAudited { get; set; } = false;
        public string? AuditedBy { get; set; }
        public DateTime? AuditedAt { get; set; }
        public string? LastAuditUnlockReason { get; set; }
        public bool RequiresReAudit { get; set; } = false;

        public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
        public string? CreatedBy { get; set; }
        public DateTime? UpdatedAt { get; set; }
        public string? UpdatedBy { get; set; }

        // Navigation properties
        public Company? Company { get; set; }
        public Party? Party { get; set; }
        public CheckBook.Domain.Inventory.Warehouse? Warehouse { get; set; }
        public Journal? Journal { get; set; }
        public FinancialYear? FinancialYear { get; set; }
        public ICollection<InvoiceItem>? Items { get; set; }
        public ICollection<InvoiceCharge>? AdditionalCharges { get; set; }
        public Invoice? OriginalInvoice { get; set; }
    }
}
