using CheckBook.Domain.Common;
using CheckBook.Domain.Masters;

namespace CheckBook.Domain.Accounting
{
    public class AccountGroup : ITenantEntity
    {
        public int Id { get; set; }
        public int? CompanyId { get; set; }
        public string GroupName { get; set; } = string.Empty;
        public string Nature { get; set; } = "Asset"; // Asset, Liability, Income, Expense
        public string ParentGroupName { get; set; } = string.Empty;
        public bool IsSystem { get; set; }
        public bool IsActive { get; set; } = true;
        public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
        public DateTime? UpdatedAt { get; set; }

        public Company? Company { get; set; }
    }
}
