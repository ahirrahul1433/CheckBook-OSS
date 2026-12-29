using CheckBook.Domain.Common;
using CheckBook.Domain.Masters;

namespace CheckBook.Domain.Sales
{
    public class PartyAlias : ITenantEntity
    {
        public int Id { get; set; }
        public int? CompanyId { get; set; }
        public int PartyId { get; set; }

        public string AliasName { get; set; } = string.Empty;
        public string NormalizedAlias { get; set; } = string.Empty;
        public string SourceTag { get; set; } = string.Empty;
        public DateTime CreatedAt { get; set; } = DateTime.UtcNow;

        // Navigation properties
        public Company? Company { get; set; }
        public Party? Party { get; set; }
    }
}
