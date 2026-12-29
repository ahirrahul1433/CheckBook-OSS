using CheckBook.Domain.Common;
using CheckBook.Domain.Masters;
using CheckBook.Domain.Accounting;
using CheckBook.Domain.Taxation;

namespace CheckBook.Domain.Sales
{
    public class Party : ITenantEntity
    {
        public int Id { get; set; }
        public int? CompanyId { get; set; }
        public int AccountId { get; set; }

        public string PartyName { get; set; } = string.Empty;
        public string PartyType { get; set; } = string.Empty; // Customer, Supplier, Both
        public string MobileNo { get; set; } = string.Empty;
        public string Email { get; set; } = string.Empty;
        public string Address { get; set; } = string.Empty;
        public string GSTIN { get; set; } = string.Empty;
        public RegistrationType RegistrationType { get; set; } = RegistrationType.Regular;
        public string ContactPerson { get; set; } = string.Empty;
        public string State { get; set; } = string.Empty;
        public string StateCode { get; set; } = string.Empty;
        public string? City { get; set; }
        public string Pincode { get; set; } = string.Empty;
        public string PAN { get; set; } = string.Empty;
        public string Area { get; set; } = string.Empty;
        public string AccountGroup { get; set; } = string.Empty;
        public string OpeningBalanceType { get; set; } = "Dr";

        public decimal CreditLimit { get; set; }
        public int CreditDays { get; set; } = 0;
        public decimal OpeningBalance { get; set; }
        public bool IsActive { get; set; } = true;

        public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
        public string? CreatedBy { get; set; }
        public DateTime? UpdatedAt { get; set; }
        public string? UpdatedBy { get; set; }

        // Navigation properties
        public Company? Company { get; set; }
        public Account? Account { get; set; }
        public ICollection<PartyAlias> Aliases { get; set; } = new List<PartyAlias>();
    }
}
