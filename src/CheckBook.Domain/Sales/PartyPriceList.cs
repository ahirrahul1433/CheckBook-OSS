using CheckBook.Domain.Common;
using CheckBook.Domain.Inventory;
using CheckBook.Domain.Masters;

namespace CheckBook.Domain.Sales
{
    /// <summary>
    /// Party-specific product pricing and free-quantity scheme rule (e.g., 10 + 1 Free).
    /// </summary>
    public class PartyPriceList : ITenantEntity
    {
        public int Id { get; set; }
        public int? CompanyId { get; set; }
        public int PartyId { get; set; }
        public int ProductId { get; set; }

        public decimal CustomRate { get; set; }
        public decimal SchemeBuyQty { get; set; }
        public decimal SchemeFreeQty { get; set; }
        public bool IsActive { get; set; } = true;
        public DateTime UpdatedAt { get; set; } = DateTime.UtcNow;

        public Company? Company { get; set; }
        public Party? Party { get; set; }
        public Product? Product { get; set; }
    }
}
