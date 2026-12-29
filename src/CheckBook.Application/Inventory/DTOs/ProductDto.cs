using System;
using System.ComponentModel.DataAnnotations;

namespace CheckBook.Application.Inventory.DTOs
{
    public class ProductDto
    {
        public int Id { get; set; }
        public int? CompanyId { get; set; }
        public string ProductCode { get; set; } = string.Empty;
        public string ProductName { get; set; } = string.Empty;
        public string Category { get; set; } = string.Empty;
        public string ProductGroup { get; set; } = string.Empty;
        public string Unit { get; set; } = string.Empty;
        public decimal UnitsPerBox { get; set; } = 1;
        public string VolumePerUnit { get; set; } = string.Empty;
        public decimal MRP { get; set; }
        public decimal PurchasePrice { get; set; }
        public decimal SalePrice { get; set; }
        public decimal GSTPercent { get; set; }
        public decimal CessPercent { get; set; }
        public decimal CurrentStock { get; set; }
        public decimal ReorderLevel { get; set; }
        public bool IsActive { get; set; }
        public bool IsStockItem { get; set; }
        public string HSNCode { get; set; } = string.Empty;
        public string Barcode { get; set; } = string.Empty;
        public string Description { get; set; } = string.Empty;
    }

    public class ProductCreateDto
    {
        public int? CompanyId { get; set; }

        [MaxLength(50)]
        public string ProductCode { get; set; } = string.Empty;

        [Required(ErrorMessage = "Product Name is required")]
        public string ProductName { get; set; } = string.Empty;

        public string Category { get; set; } = string.Empty;
        public string ProductGroup { get; set; } = string.Empty;
        public string Unit { get; set; } = "PCS";
        public decimal UnitsPerBox { get; set; } = 1;
        public string VolumePerUnit { get; set; } = string.Empty;
        public decimal MRP { get; set; }
        public decimal PurchasePrice { get; set; }

        [Required]
        public decimal SalePrice { get; set; }
        public decimal GSTPercent { get; set; }
        public decimal CessPercent { get; set; }
        public decimal ReorderLevel { get; set; }
        public decimal OpeningStock { get; set; } = 0m;
        public DateTime? OpeningStockDate { get; set; }
        public string HSNCode { get; set; } = string.Empty;
        public string Barcode { get; set; } = string.Empty;
        public string Description { get; set; } = string.Empty;
        public bool IsStockItem { get; set; } = true;
    }

    public class ProductCategoryDto
    {
        public int Id { get; set; }
        public int? CompanyId { get; set; }
        public string Name { get; set; } = string.Empty;
        public string Description { get; set; } = string.Empty;
        public bool IsActive { get; set; } = true;
    }

    public class ProductGroupDto
    {
        public int Id { get; set; }
        public int? CompanyId { get; set; }
        public string Name { get; set; } = string.Empty;
        public string Description { get; set; } = string.Empty;
        public bool IsActive { get; set; } = true;
    }

    public class ProductMasterNameDto
    {
        [Required(ErrorMessage = "Name is required")]
        [MaxLength(100)]
        public string Name { get; set; } = string.Empty;

        [MaxLength(250)]
        public string Description { get; set; } = string.Empty;
    }
}
