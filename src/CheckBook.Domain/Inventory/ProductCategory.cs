using CheckBook.Domain.Common;
using CheckBook.Domain.Masters;

namespace CheckBook.Domain.Inventory
{
    public class ProductCategory : ITenantEntity
    {
        public int Id { get; set; }
        public int? CompanyId { get; set; }
        public string Name { get; set; } = string.Empty;
        public string Description { get; set; } = string.Empty;
        public bool IsActive { get; set; } = true;
        public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
        public DateTime? UpdatedAt { get; set; }

        public Company? Company { get; set; }
    }
}
