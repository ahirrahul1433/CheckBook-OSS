using CheckBook.Domain.Common;
using CheckBook.Domain.Masters;

namespace CheckBook.Domain.Accounting
{
    public class FinancialYear : ITenantEntity
    {
        public int Id { get; set; }
        public int? CompanyId { get; set; }

        public string YearName { get; set; } = string.Empty;
        public DateTime StartDate { get; set; }
        public DateTime EndDate { get; set; }

        public bool IsCurrent { get; set; }
        public bool IsClosed { get; set; }

        public DateTime? LastLockedDate { get; set; }
        public DateTime? LockedAt { get; set; }
        public string? LockedBy { get; set; }

        public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
        public string? CreatedBy { get; set; }
        public DateTime? UpdatedAt { get; set; }
        public string? UpdatedBy { get; set; }

        // Navigation properties
        public Company? Company { get; set; }
        public ICollection<Journal>? Journals { get; set; }
        public ICollection<Inventory.InventoryLayer>? InventoryLayers { get; set; }
        public ICollection<Sales.Invoice>? Invoices { get; set; }
    }
}

