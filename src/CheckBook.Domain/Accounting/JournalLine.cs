using CheckBook.Domain.Common;

namespace CheckBook.Domain.Accounting
{
    public class JournalLine : ITenantEntity
    {
        public int Id { get; set; }
        public int? CompanyId { get; set; }

        public int JournalId { get; set; }
        public int AccountId { get; set; }
        public int? InvoiceId { get; set; }

        public decimal Debit { get; set; }
        public decimal Credit { get; set; }
        public string Remarks { get; set; } = string.Empty;

        // Navigation properties
        public Journal? Journal { get; set; }
        public Account? Account { get; set; }
        public CheckBook.Domain.Sales.Invoice? Invoice { get; set; }
    }
}
