using System.ComponentModel.DataAnnotations;

namespace CheckBook.Application.Inventory.DTOs
{
    public class WarehouseCreateDto
    {
        [Required] public string WarehouseCode { get; set; } = string.Empty;
        [Required] public string WarehouseName { get; set; } = string.Empty;
    }
    
    public class WarehouseDto
    {
        public int Id { get; set; }
        public string WarehouseCode { get; set; } = string.Empty;
        public string WarehouseName { get; set; } = string.Empty;
        public bool IsActive { get; set; }
    }
}
