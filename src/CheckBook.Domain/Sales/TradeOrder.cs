using System;
using System.Collections.Generic;
using CheckBook.Domain.Accounting;
using CheckBook.Domain.Common;
using CheckBook.Domain.Inventory;
using CheckBook.Domain.Masters;

namespace CheckBook.Domain.Sales
{
    public class TradeOrder : ITenantEntity
    {
        public int Id { get; set; }
        public int? CompanyId { get; set; }
        public int FinancialYearId { get; set; }

        public string OrderType { get; set; } = "Quotation"; // Quotation, SalesOrder, DeliveryChallan, PurchaseOrder, GRN
        public string OrderNo { get; set; } = string.Empty;
        public DateTime OrderDate { get; set; }
        public DateTime? ValidUntilDate { get; set; }

        public int PartyId { get; set; }
        public int? WarehouseId { get; set; }
        public string Status { get; set; } = "Draft"; // Draft, Confirmed, Converted, Cancelled

        public decimal GrossAmount { get; set; }
        public decimal DiscountAmount { get; set; }
        public decimal TaxAmount { get; set; }
        public decimal NetAmount { get; set; }
        public string Notes { get; set; } = string.Empty;

        public int? ConvertedInvoiceId { get; set; }
        public bool IsCancelled { get; set; }

        public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
        public string? CreatedBy { get; set; }
        public DateTime? UpdatedAt { get; set; }

        // Navigation properties
        public Company? Company { get; set; }
        public FinancialYear? FinancialYear { get; set; }
        public Party? Party { get; set; }
        public Warehouse? Warehouse { get; set; }
        public Invoice? ConvertedInvoice { get; set; }
        public ICollection<TradeOrderItem>? Items { get; set; }
    }
}
