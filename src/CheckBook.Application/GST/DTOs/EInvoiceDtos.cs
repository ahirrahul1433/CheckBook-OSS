using System;
using System.Collections.Generic;

namespace CheckBook.Application.GST.DTOs
{
    public class EInvoiceGenerationRequest
    {
        public int CompanyId { get; set; }
        public int InvoiceId { get; set; }
        public string InvoiceNo { get; set; } = string.Empty;
        public DateTime InvoiceDate { get; set; }
        public string SupplyType { get; set; } = "B2B";
        public bool IsReverseCharge { get; set; }
        public bool IsExportLut { get; set; }

        public string SellerGstin { get; set; } = string.Empty;
        public string SellerLegalName { get; set; } = string.Empty;
        public string SellerAddress { get; set; } = string.Empty;
        public string SellerLocation { get; set; } = string.Empty;
        public string SellerPincode { get; set; } = "000000";
        public string SellerStateCode { get; set; } = string.Empty;

        public string BuyerGstin { get; set; } = string.Empty;
        public string BuyerLegalName { get; set; } = string.Empty;
        public string BuyerAddress { get; set; } = string.Empty;
        public string BuyerLocation { get; set; } = string.Empty;
        public string BuyerPincode { get; set; } = "000000";
        public string BuyerStateCode { get; set; } = string.Empty;
        public string PlaceOfSupply { get; set; } = string.Empty;

        public decimal TotalTaxableValue { get; set; }
        public decimal TotalCgst { get; set; }
        public decimal TotalSgst { get; set; }
        public decimal TotalIgst { get; set; }
        public decimal TotalCess { get; set; }
        public decimal TotalOtherCharges { get; set; }
        public decimal TotalInvoiceValue { get; set; }

        public List<EInvoiceItemRequest> Items { get; set; } = new();
    }

    public class EInvoiceItemRequest
    {
        public int SlNo { get; set; }
        public string ProductName { get; set; } = string.Empty;
        public string HsnCode { get; set; } = string.Empty;
        public decimal Quantity { get; set; }
        public string Unit { get; set; } = "NOS";
        public decimal UnitPrice { get; set; }
        public decimal Discount { get; set; }
        public decimal TaxableValue { get; set; }
        public decimal GstRate { get; set; }
        public decimal CgstAmount { get; set; }
        public decimal SgstAmount { get; set; }
        public decimal IgstAmount { get; set; }
        public decimal CessRate { get; set; }
        public decimal CessAmount { get; set; }
        public decimal TotalItemValue { get; set; }
    }

    public class EInvoiceGenerationResult
    {
        public string Irn { get; set; } = string.Empty;
        public string AckNo { get; set; } = string.Empty;
        public DateTime AckDate { get; set; }
        public string SignedQrCode { get; set; } = string.Empty;
        public string RawPayloadJson { get; set; } = string.Empty;
        public bool IsSandbox { get; set; }
        public string? SandboxNotice { get; set; }
    }

    public class EInvoiceCancelResult
    {
        public string Irn { get; set; } = string.Empty;
        public DateTime CancelledDate { get; set; }
        public string Remarks { get; set; } = string.Empty;
    }

    public class EInvoiceResponseDto
    {
        public int InvoiceId { get; set; }
        public string InvoiceNo { get; set; } = string.Empty;
        public string Irn { get; set; } = string.Empty;
        public string AckNo { get; set; } = string.Empty;
        public DateTime? AckDate { get; set; }
        public string SignedQrCode { get; set; } = string.Empty;
        public string EInvoiceStatus { get; set; } = string.Empty;
        public string? PayloadJson { get; set; }
        public bool IsSandbox { get; set; }
        public string? SandboxNotice { get; set; }
    }

    public class EInvoiceCancelRequestDto
    {
        public string Reason { get; set; } = "Data Entry Mistake";
    }

    public class ImsActionRequestDto
    {
        public string Action { get; set; } = "Pending"; // Accepted | Rejected | Pending
        public string? Remarks { get; set; }
    }

    public class ImsActionResponseDto
    {
        public int InvoiceId { get; set; }
        public string InvoiceNo { get; set; } = string.Empty;
        public string ImsAction { get; set; } = string.Empty;
        public string? Remarks { get; set; }
    }
}
