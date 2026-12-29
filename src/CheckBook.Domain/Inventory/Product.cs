using CheckBook.Domain.Common;
using CheckBook.Domain.Masters;
using CheckBook.Domain.Sales;

namespace CheckBook.Domain.Inventory
{
    public class Product : ITenantEntity
    {
        public int Id { get; set; }
        public int? CompanyId { get; set; }

        public string ProductCode { get; set; } = string.Empty;
        public string ProductName { get; set; } = string.Empty;
        public string Category { get; set; } = string.Empty;
        public string ProductGroup { get; set; } = string.Empty;
        public string Unit { get; set; } = "PCS";
        public decimal UnitsPerBox { get; set; } = 1;
        public string VolumePerUnit { get; set; } = string.Empty;
        public decimal MRP { get; set; } = 0;

        public decimal PurchasePrice { get; set; }
        public decimal SalePrice { get; set; }
        public decimal GSTPercent { get; set; }
        public decimal CessPercent { get; set; } = 0;
        public decimal CurrentStock { get; set; }
        public decimal ReorderLevel { get; set; }

        public bool IsActive { get; set; } = true;
        public bool IsStockItem { get; set; } = true;

        public string HSNCode { get; set; } = string.Empty;
        public string Barcode { get; set; } = string.Empty;
        public string Description { get; set; } = string.Empty;

        public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
        public string? CreatedBy { get; set; }
        public DateTime? UpdatedAt { get; set; }
        public string? UpdatedBy { get; set; }

        // Navigation properties
        public Company? Company { get; set; }
        public ICollection<InvoiceItem>? InvoiceItems { get; set; }
        public ICollection<InventoryLayer>? InventoryLayers { get; set; }
    }
}
