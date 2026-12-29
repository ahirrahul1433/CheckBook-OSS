using CheckBook.Domain.Common;

namespace CheckBook.Domain.Sales
{
    /// <summary>
    /// Bill sundry / additional charge line on an invoice (Freight, Packing, Hamali, TCS, Other).
    /// </summary>
    public class InvoiceCharge : ITenantEntity
    {
        public int Id { get; set; }
        public int? CompanyId { get; set; }
        public int InvoiceId { get; set; }

        public string ChargeName { get; set; } = string.Empty;
        public string ChargeType { get; set; } = "Other"; // Freight | Packing | Hamali | TCS | Other
        public decimal Amount { get; set; }
        public decimal GSTPercent { get; set; }
        public decimal TaxAmount { get; set; }

        public Invoice? Invoice { get; set; }
    }
}
