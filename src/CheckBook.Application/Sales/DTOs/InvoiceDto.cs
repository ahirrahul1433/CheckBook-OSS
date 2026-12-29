using System.ComponentModel.DataAnnotations;
using System.Collections.Generic;
using System;

namespace CheckBook.Application.Sales.DTOs
{
    public class InvoiceItemDto
    {
        public int Id { get; set; }
        public int ProductId { get; set; }
        public string ProductName { get; set; } = string.Empty;
        public decimal Quantity { get; set; }
        public decimal FreeQuantity { get; set; }
        public decimal Rate { get; set; }
        public decimal Discount { get; set; }
        public decimal GSTPercent { get; set; }
        public decimal TaxableAmount { get; set; }
        public decimal CGSTAmount { get; set; }
        public decimal SGSTAmount { get; set; }
        public decimal IGSTAmount { get; set; }
        public decimal CessPercent { get; set; }
        public decimal CessAmount { get; set; }
        public decimal Amount { get; set; }
        public bool IsPriceOverridden { get; set; }
        public string OverrideReason { get; set; } = string.Empty;
        public int? OriginalInvoiceItemId { get; set; }
        public string? BatchNo { get; set; }
        public DateTime? MfgDate { get; set; }
        public DateTime? ExpiryDate { get; set; }
        public CheckBook.Domain.Taxation.ItcEligibility ItcEligibility { get; set; }
    }

    public class InvoiceDto
    {
        public int Id { get; set; }
        public int? CompanyId { get; set; }
        public int FinancialYearId { get; set; }
        public int? WarehouseId { get; set; }
        public int PartyId { get; set; }
        public string PartyName { get; set; } = string.Empty;
        public string InvoiceType { get; set; } = string.Empty;
        public string InvoiceNo { get; set; } = string.Empty;
        public string? DocumentNo { get; set; }
        public DateTime InvoiceDate { get; set; }
        public DateTime? DueDate { get; set; }
        public string PlaceOfSupply { get; set; } = string.Empty;
        public string? NoteReason { get; set; }
        public CheckBook.Domain.Taxation.GstReconciliationStatus GstReconciliationStatus { get; set; }
        public int? JournalId { get; set; }
        public decimal GrossAmount { get; set; }
        public decimal DiscountAmount { get; set; }
        public decimal TaxAmount { get; set; }
        public decimal CGSTAmount { get; set; }
        public decimal SGSTAmount { get; set; }
        public decimal IGSTAmount { get; set; }
        public decimal CessAmount { get; set; }
        public decimal NetAmount { get; set; }
        public bool IsTaxInclusive { get; set; } = false;
        public bool IsReverseCharge { get; set; } = false;
        public bool IsExportLut { get; set; } = false;
        public string? LutNumber { get; set; }
        public decimal AdditionalChargesTotal { get; set; }
        public string? Irn { get; set; }
        public string? AckNo { get; set; }
        public DateTime? AckDate { get; set; }
        public string? SignedQrCode { get; set; }
        public string? EInvoiceStatus { get; set; }
        public string? ImsAction { get; set; }
        public string Remarks { get; set; } = string.Empty;
        public bool IsCancelled { get; set; }
        public string CreatedBy { get; set; } = string.Empty;
        public bool IsAudited { get; set; }
        public string? AuditedBy { get; set; }
        public DateTime? AuditedAt { get; set; }
        public string? LastAuditUnlockReason { get; set; }
        public bool RequiresReAudit { get; set; }
        public List<InvoiceItemDto> Items { get; set; } = new List<InvoiceItemDto>();
        public List<InvoiceChargeDto> AdditionalCharges { get; set; } = new List<InvoiceChargeDto>();
    }

    public class InvoiceChargeDto
    {
        public int Id { get; set; }
        public string ChargeName { get; set; } = string.Empty;
        public string ChargeType { get; set; } = "Other";
        public decimal Amount { get; set; }
        public decimal GSTPercent { get; set; }
        public decimal TaxAmount { get; set; }
    }

    public class InvoiceItemCreateDto
    {
        [Required]
        public int ProductId { get; set; }
        public decimal Quantity { get; set; }
        public decimal FreeQuantity { get; set; }
        public decimal Rate { get; set; }
        public decimal Discount { get; set; }
        public decimal GSTPercent { get; set; }
        public decimal CessPercent { get; set; }
        public decimal Amount { get; set; }
        public bool IsPriceOverridden { get; set; }
        public string OverrideReason { get; set; } = string.Empty;
        public int? OriginalInvoiceItemId { get; set; }
        public string? BatchNo { get; set; }
        public DateTime? MfgDate { get; set; }
        public DateTime? ExpiryDate { get; set; }
        public CheckBook.Domain.Taxation.ItcEligibility ItcEligibility { get; set; } = CheckBook.Domain.Taxation.ItcEligibility.Eligible;
    }

    public class InvoiceCreateDto
    {
        public int? CompanyId { get; set; }
        public int FinancialYearId { get; set; }
        public int? WarehouseId { get; set; }

        [Required]
        public string InvoiceType { get; set; } = string.Empty;
        public string? InvoiceNo { get; set; }
        public string? DocumentNo { get; set; }
        public DateTime InvoiceDate { get; set; }
        public DateTime? DueDate { get; set; }
        public string PlaceOfSupply { get; set; } = string.Empty;
        public string? NoteReason { get; set; }
        public CheckBook.Domain.Taxation.GstReconciliationStatus GstReconciliationStatus { get; set; }

        [Required]
        public int PartyId { get; set; }
        public string? SettlementMode { get; set; }
        public string Remarks { get; set; } = string.Empty;

        [Required]
        [MinLength(1, ErrorMessage = "At least one product item is required to create an invoice.")]
        public List<InvoiceItemCreateDto> Items { get; set; } = new List<InvoiceItemCreateDto>();
        public int? OriginalInvoiceId { get; set; }
        public bool AllowNegativeStock { get; set; } = false;
        public bool IsTaxInclusive { get; set; } = false;
        public bool IsReverseCharge { get; set; } = false;
        public bool IsExportLut { get; set; } = false;
        public string? LutNumber { get; set; }
        public List<InvoiceChargeDto>? AdditionalCharges { get; set; }
    }

    public class InvoiceCompanyDto
    {
        public string CompanyName { get; set; } = string.Empty;
        public string Address { get; set; } = string.Empty;
        public string GSTNo { get; set; } = string.Empty;
        public string StateCode { get; set; } = string.Empty;
        public string MobileNo { get; set; } = string.Empty;
        public string Email { get; set; } = string.Empty;
        public string? UpiId { get; set; }
    }

    public class InvoicePartyDto
    {
        public string PartyName { get; set; } = string.Empty;
        public string Address { get; set; } = string.Empty;
        public string GSTIN { get; set; } = string.Empty;
        public string StateCode { get; set; } = string.Empty;
        public string State { get; set; } = string.Empty;
        public string ContactPerson { get; set; } = string.Empty;
    }

    public class InvoiceItemDetailsDto
    {
        public int ProductId { get; set; }
        public string ProductName { get; set; } = string.Empty;
        public string HSNCode { get; set; } = string.Empty;
        public string Unit { get; set; } = string.Empty;
        public decimal Quantity { get; set; }
        public decimal FreeQuantity { get; set; }
        public decimal Rate { get; set; }
        public decimal Discount { get; set; }
        public decimal TaxableAmount { get; set; }
        public decimal GSTPercent { get; set; }
        public decimal CGSTAmount { get; set; }
        public decimal SGSTAmount { get; set; }
        public decimal IGSTAmount { get; set; }
        public decimal CessPercent { get; set; }
        public decimal CessAmount { get; set; }
        public decimal Amount { get; set; }
        public bool IsPriceOverridden { get; set; }
        public string OverrideReason { get; set; } = string.Empty;
        public int? OriginalInvoiceItemId { get; set; }
        public string? BatchNo { get; set; }
        public DateTime? MfgDate { get; set; }
        public DateTime? ExpiryDate { get; set; }
        public CheckBook.Domain.Taxation.ItcEligibility ItcEligibility { get; set; }
    }

    public class InvoiceDetailsDto
    {
        public int Id { get; set; }
        public string InvoiceNo { get; set; } = string.Empty;
        public string? DocumentNo { get; set; }
        public string InvoiceType { get; set; } = string.Empty;
        public DateTime InvoiceDate { get; set; }
        public DateTime? DueDate { get; set; }
        public string PlaceOfSupply { get; set; } = string.Empty;
        public string? NoteReason { get; set; }
        public CheckBook.Domain.Taxation.GstReconciliationStatus GstReconciliationStatus { get; set; }
        public bool IsCancelled { get; set; }
        public string Remarks { get; set; } = string.Empty;
        public InvoiceCompanyDto Company { get; set; } = new InvoiceCompanyDto();
        public InvoicePartyDto Party { get; set; } = new InvoicePartyDto();
        public List<InvoiceItemDetailsDto> Items { get; set; } = new List<InvoiceItemDetailsDto>();
        public decimal GrossAmount { get; set; }
        public decimal DiscountAmount { get; set; }
        public decimal TaxableAmount { get; set; }
        public decimal CGSTAmount { get; set; }
        public decimal SGSTAmount { get; set; }
        public decimal IGSTAmount { get; set; }
        public decimal TaxAmount { get; set; }
        public decimal CessAmount { get; set; }
        public decimal NetAmount { get; set; }
        public bool IsTaxInclusive { get; set; } = false;
        public bool IsReverseCharge { get; set; } = false;
        public bool IsExportLut { get; set; } = false;
        public string? LutNumber { get; set; }
        public decimal AdditionalChargesTotal { get; set; }
        public string? Irn { get; set; }
        public string? AckNo { get; set; }
        public DateTime? AckDate { get; set; }
        public string? SignedQrCode { get; set; }
        public string? EInvoiceStatus { get; set; }
        public string? ImsAction { get; set; }
        public int? JournalId { get; set; }
        public int PartyId { get; set; }
        public int FinancialYearId { get; set; }
        public int? WarehouseId { get; set; }
        public string CreatedBy { get; set; } = string.Empty;
        public bool IsAudited { get; set; }
        public string? AuditedBy { get; set; }
        public DateTime? AuditedAt { get; set; }
        public string? LastAuditUnlockReason { get; set; }
        public bool RequiresReAudit { get; set; }
        public List<InvoiceChargeDto> AdditionalCharges { get; set; } = new List<InvoiceChargeDto>();
    }

    public class LastRateDto
    {
        public decimal Rate { get; set; }
        public decimal GSTPercent { get; set; }
        public DateTime InvoiceDate { get; set; }
        public string InvoiceNumber { get; set; } = string.Empty;
    }
}
