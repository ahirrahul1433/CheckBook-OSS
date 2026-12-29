namespace CheckBook.Domain.Common
{
    /// <summary>
    /// Document type codes used for sequence numbering (e.g. INV, PUR, JV).
    /// </summary>
    public static class DocumentTypes
    {
        public const string SalesInvoice     = "INV";
        public const string PurchaseInvoice  = "PUR";
        public const string SalesReturn      = "SRN";
        public const string PurchaseReturn   = "PRN";
        public const string JournalVoucher   = "JV";
        public const string Journal = "Journal Voucher";
        public const string Sales = "Sales";
        public const string Purchase = "Purchase";
        public const string Payment = "Payment";
        public const string Receipt = "Receipt";
        public const string Contra = "Contra";
        public const string CreditNote = "CreditNote";
        public const string DebitNote = "DebitNote";
        public const string PaymentVoucher   = "PV";
        public const string ReceiptVoucher   = "RV";
        public const string ContraVoucher    = "CV";
        public const string StockAdjustment  = "SA";
        public const string ProductCode      = "Product";
        public const string AccountCode      = "Account";
    }
}
