using CheckBook.Domain.Common;
using CheckBook.Domain.Inventory;

namespace CheckBook.Domain.Sales
{
    public class RecurringInvoice : ITenantEntity
    {
        public int Id { get; set; }
        public int? CompanyId { get; set; }
        public string TemplateName { get; set; } = string.Empty;
        public int PartyId { get; set; }
        public int? WarehouseId { get; set; }
        public string Frequency { get; set; } = "Monthly"; // Monthly | Quarterly | Yearly
        public DateTime NextRunDate { get; set; } = DateTime.UtcNow;
        public DateTime? LastRunDate { get; set; }
        public string ItemsJson { get; set; } = "[]";
        public bool IsTaxInclusive { get; set; }
        public bool IsActive { get; set; } = true;
        public DateTime CreatedAt { get; set; } = DateTime.UtcNow;

        public virtual Party? Party { get; set; }
        public virtual Warehouse? Warehouse { get; set; }
    }
}
