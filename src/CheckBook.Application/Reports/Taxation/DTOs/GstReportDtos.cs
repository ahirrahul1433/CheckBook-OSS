using System.Collections.Generic;

namespace CheckBook.Application.Reports.Taxation.DTOs
{
    public class Gstr1SummaryDto
    {
        public int InvoiceCount { get; set; }
        public decimal TotalTaxableValue { get; set; }
        public decimal TotalCGST { get; set; }
        public decimal TotalSGST { get; set; }
        public decimal TotalIGST { get; set; }
        public decimal TotalCess { get; set; }
    }

    public class Gstr3bSummaryDto
    {
        public decimal OutwardTaxableValue { get; set; }
        public decimal OutwardCGST { get; set; }
        public decimal OutwardSGST { get; set; }
        public decimal OutwardIGST { get; set; }
        public decimal OutwardCess { get; set; }

        public decimal InwardRcmTaxableValue { get; set; }
        public decimal InwardRcmCGST { get; set; }
        public decimal InwardRcmSGST { get; set; }
        public decimal InwardRcmIGST { get; set; }
        public decimal InwardRcmCess { get; set; }

        public decimal EligibleItcCGST { get; set; }
        public decimal EligibleItcSGST { get; set; }
        public decimal EligibleItcIGST { get; set; }
        public decimal EligibleItcCess { get; set; }

        public decimal EligibleRcmItcCGST { get; set; }
        public decimal EligibleRcmItcSGST { get; set; }
        public decimal EligibleRcmItcIGST { get; set; }
        public decimal EligibleRcmItcCess { get; set; }

        public decimal IneligibleItcCGST { get; set; }
        public decimal IneligibleItcSGST { get; set; }
        public decimal IneligibleItcIGST { get; set; }
        public decimal IneligibleItcCess { get; set; }
    }

    public class CdnrReportDto
    {
        public string NoteNo { get; set; } = string.Empty;
        public string OriginalInvoiceNo { get; set; } = string.Empty;
        public string NoteType { get; set; } = string.Empty; // Credit Note / Debit Note
        public string NoteReason { get; set; } = string.Empty;
        public decimal TaxableValue { get; set; }
        public decimal CGSTAmount { get; set; }
        public decimal SGSTAmount { get; set; }
        public decimal IGSTAmount { get; set; }
        public decimal CessAmount { get; set; }
    }

    public class GstExportFileDto
    {
        public byte[] Content { get; set; } = [];
        public string ContentType { get; set; } = "application/octet-stream";
        public string FileName { get; set; } = string.Empty;
    }

    public class Gstr2bReconcileRequestDto
    {
        public int Year { get; set; }
        public int Month { get; set; }
        public string Gstr2bJson { get; set; } = string.Empty;
    }

    public class Gstr2bReconciliationDto
    {
        public int Year { get; set; }
        public int Month { get; set; }
        public int MatchedCount { get; set; }
        public int AmountMismatchCount { get; set; }
        public int MissingIn2BCount { get; set; }
        public int MissingInBooksCount { get; set; }
        public decimal TotalBooksTaxable { get; set; }
        public decimal TotalBooksItc { get; set; }
        public decimal TotalGstr2bTaxable { get; set; }
        public decimal TotalGstr2bItc { get; set; }
        public decimal AtRiskItc { get; set; }
        public List<Gstr2bReconciliationRowDto> Rows { get; set; } = [];
    }

    public class Gstr2bReconciliationRowDto
    {
        public string Status { get; set; } = string.Empty; // Matched, AmountMismatch, MissingIn2B, MissingInBooks
        public string SupplierGstin { get; set; } = string.Empty;
        public string SupplierName { get; set; } = string.Empty;
        public string InvoiceNo { get; set; } = string.Empty;
        public string? Gstr2bInvoiceNo { get; set; }
        public string? InvoiceDate { get; set; }
        public int? BooksInvoiceId { get; set; }
        public decimal BooksTaxable { get; set; }
        public decimal BooksCgst { get; set; }
        public decimal BooksSgst { get; set; }
        public decimal BooksIgst { get; set; }
        public decimal BooksTotalTax { get; set; }
        public decimal Gstr2bTaxable { get; set; }
        public decimal Gstr2bCgst { get; set; }
        public decimal Gstr2bSgst { get; set; }
        public decimal Gstr2bIgst { get; set; }
        public decimal Gstr2bTotalTax { get; set; }
        public decimal TaxableDifference { get; set; }
        public decimal TaxDifference { get; set; }
        public string ImsAction { get; set; } = "Pending";
        public string DocumentType { get; set; } = "B2B"; // "B2B" or "CDNR"
        public string? MatchNote { get; set; } // e.g. "Matched by GSTIN + Amount (Inv No differs)"
    }
}
