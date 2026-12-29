using System.Collections.Generic;

namespace CheckBook.Application.Common.DTOs
{
    public class CanvasTableColumnDto
    {
        public string Key { get; set; } = string.Empty;
        public string Label { get; set; } = string.Empty;
        public double WidthWeight { get; set; } = 1.0;
        public bool Visible { get; set; } = true;
        public string Align { get; set; } = "left";
    }

    public class CanvasElementDto
    {
        public string Id { get; set; } = string.Empty;
        public string Type { get; set; } = "text";
        public string Label { get; set; } = string.Empty;
        public string? FieldKey { get; set; }
        public string? StaticText { get; set; }
        public double XMm { get; set; }
        public double YMm { get; set; }
        public double WMm { get; set; } = 40.0;
        public double HMm { get; set; } = 6.0;
        public double FontSizePt { get; set; } = 10.0;
        public bool IsBold { get; set; }
        public bool IsItalic { get; set; }
        public string Align { get; set; } = "left";
        public string ColorHex { get; set; } = "#111827";
        public string? BgColorHex { get; set; }
        public double BorderWidthPt { get; set; }
        public string? BorderColorHex { get; set; }
        public bool Visible { get; set; } = true;
        public bool LockedMandatoryGst { get; set; }
        public List<CanvasTableColumnDto>? TableColumns { get; set; }
    }

    public class CanvasPrintLayoutDto
    {
        public string DocType { get; set; } = "SalesInvoice";
        public bool UseCustomCanvas { get; set; }
        public string PaperSize { get; set; } = "A4";
        public double MarginMm { get; set; } = 8.0;
        public double GridSizeMm { get; set; } = 2.0;
        public bool SnapToGrid { get; set; } = true;
        public List<CanvasElementDto> Elements { get; set; } = [];
    }

    public class BillPrintTemplateDto
    {
        public string DefaultPaperSize { get; set; } = "A5";
        public bool ShowLogo { get; set; } = false;
        public string? LogoBase64 { get; set; }
        public bool UseCustomTitle { get; set; } = false;
        public string CustomTaxInvoiceTitle { get; set; } = "TAX INVOICE";
        public string CustomBillOfSupplyTitle { get; set; } = "BILL OF SUPPLY";
        public bool ShowGstin { get; set; } = true;
        public bool ShowGstColumns { get; set; } = true;
        public bool ShowPhone { get; set; } = true;
        public bool ShowEmail { get; set; } = false;

        // Line column toggles
        public bool ShowHsn { get; set; } = true;
        public bool ShowBatchNo { get; set; } = true;
        public bool ShowExpiry { get; set; } = true;
        public bool ShowFreeQty { get; set; } = true;
        public bool ShowDiscount { get; set; } = false;
        public bool ShowMrp { get; set; } = false;
        public bool ShowCess { get; set; } = false;

        // Footer toggles & bank details
        public bool ShowPreviousBalance { get; set; } = true;
        public bool ShowUpiQr { get; set; } = true;
        public bool ShowBankDetails { get; set; } = false;
        public string? BankName { get; set; }
        public string? BankAccountNo { get; set; }
        public string? BankIfsc { get; set; }
        public string? BankBranch { get; set; }
        public bool ShowAuthorizedSignatory { get; set; } = true;
        public string SignatoryLabel { get; set; } = "Authorised Signatory";
        public bool ShowAmountInWords { get; set; } = true;

        public string? HeaderNote { get; set; }
        public string? FooterNote { get; set; }
        public string? TermsAndConditions { get; set; }
        public string AccentColorHex { get; set; } = "#1E3A8A";
        public Dictionary<string, CanvasPrintLayoutDto>? CanvasLayouts { get; set; }

        public static BillPrintTemplateDto CreateDefault() => new();
    }
}
