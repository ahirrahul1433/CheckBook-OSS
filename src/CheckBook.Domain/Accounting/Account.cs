using CheckBook.Domain.Common;
using CheckBook.Domain.Masters;

namespace CheckBook.Domain.Accounting
{
    public class Account : ITenantEntity
    {
        public int Id { get; set; }
        public int? CompanyId { get; set; }
        public int? ParentAccountId { get; set; }

        public string AccountCode { get; set; } = string.Empty;
        public string AccountName { get; set; } = string.Empty;
        public string AccountGroup { get; set; } = string.Empty;

        public bool IsSystem { get; set; }
        public bool IsActive { get; set; } = true;

        public decimal OpeningBalance { get; set; }
        public string OpeningBalanceType { get; set; } = "Dr";

        public AccountNature Nature { get; set; }

        public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
        public string? CreatedBy { get; set; }
        public DateTime? UpdatedAt { get; set; }
        public string? UpdatedBy { get; set; }

        // Navigation properties
        public virtual Company? Company { get; set; }
        public virtual Account? ParentAccount { get; set; }
        public virtual ICollection<Account> ChildAccounts { get; set; } = new List<Account>();
    }
}
