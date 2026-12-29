using System.ComponentModel.DataAnnotations;
using CheckBook.Domain.Accounting;
using CheckBook.Domain.Taxation;

namespace CheckBook.Domain.Masters
{
    public static class CompanyBusinessTypes
    {
        public const string Proprietorship = "Proprietorship";
        public const string Partnership = "Partnership";
        public const string LLP = "LLP";
        public const string PrivateLimited = "PrivateLimited";
        public const string PublicLimited = "PublicLimited";
        public const string HUF = "HUF";
        public const string Other = "Other";

        public static readonly IReadOnlyList<string> Allowed =
        [
            Proprietorship,
            Partnership,
            LLP,
            PrivateLimited,
            PublicLimited,
            HUF,
            Other
        ];

        public static string? TryNormalize(string? raw)
        {
            if (string.IsNullOrWhiteSpace(raw)) return Proprietorship;
            var trimmed = raw.Trim();
            foreach (var item in Allowed)
            {
                if (string.Equals(item, trimmed, StringComparison.OrdinalIgnoreCase))
                    return item;
            }
            return null;
        }

        public static bool IsPartnershipOrLlp(string? businessType) =>
            string.Equals(businessType?.Trim(), Partnership, StringComparison.OrdinalIgnoreCase) ||
            string.Equals(businessType?.Trim(), LLP, StringComparison.OrdinalIgnoreCase);
    }

    public class Company
    {
        public int Id { get; set; }
        public string CompanyName { get; set; } = string.Empty;
        [MaxLength(20)]
        public string CompanyCode { get; set; } = string.Empty;

        [MaxLength(30)]
        public string BusinessType { get; set; } = CompanyBusinessTypes.Proprietorship;

        public bool AccountGroupsSeeded { get; set; }

        [MaxLength(100)]
        public string City { get; set; } = string.Empty;

        [MaxLength(10)]
        public string PinCode { get; set; } = string.Empty;

        [MaxLength(10)]
        public string PAN { get; set; } = string.Empty;

        public string OwnerName { get; set; } = string.Empty;
        public string MobileNo { get; set; } = string.Empty;
        public string Email { get; set; } = string.Empty;
        public string Address { get; set; } = string.Empty;
        public string GSTNo { get; set; } = string.Empty;
        public string StateCode { get; set; } = string.Empty;
        [MaxLength(100)]
        public string? UpiId { get; set; }
        public string? PrintTemplateJson { get; set; }
        public string Timezone { get; set; } = "Asia/Kolkata";
        public RegistrationType RegistrationType { get; set; } = RegistrationType.Regular;

        public bool IsActive { get; set; } = true;

        public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
        public string? CreatedBy { get; set; }
        public DateTime? UpdatedAt { get; set; }
        public string? UpdatedBy { get; set; }

        // Navigation properties
        public ICollection<FinancialYear>? FinancialYears { get; set; }
        public ICollection<Account>? Accounts { get; set; }
        public ICollection<Sales.Party>? Parties { get; set; }
        public ICollection<Inventory.Product>? Products { get; set; }
        public ICollection<Journal>? Journals { get; set; }
        public ICollection<Sales.Invoice>? Invoices { get; set; }
        public ICollection<Security.User>? Users { get; set; }
    }
}

