using CheckBook.Domain.Common;
using CheckBook.Domain.Masters;
using System;

namespace CheckBook.Domain.Inventory
{
    public class Warehouse : ITenantEntity
    {
        public int Id { get; set; }
        public int? CompanyId { get; set; }
        
        public string WarehouseCode { get; set; } = string.Empty;
        public string WarehouseName { get; set; } = string.Empty;
        public bool IsActive { get; set; } = true;
        
        public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
        public string? CreatedBy { get; set; }
        
        public Company? Company { get; set; }
    }
}
