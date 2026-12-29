using System;
using System.Collections.Generic;
using System.ComponentModel.DataAnnotations;
using System.Threading.Tasks;

namespace CheckBook.Application.Sales.DTOs
{
    public class PartyPriceListDto
    {
        public int Id { get; set; }
        public int? CompanyId { get; set; }
        public int PartyId { get; set; }
        public string PartyName { get; set; } = string.Empty;
        public int ProductId { get; set; }
        public string ProductName { get; set; } = string.Empty;
        public decimal CustomRate { get; set; }
        public decimal SchemeBuyQty { get; set; }
        public decimal SchemeFreeQty { get; set; }
        public bool IsActive { get; set; }
        public DateTime UpdatedAt { get; set; }
    }

    public class PartyPriceUpsertDto
    {
        [Required]
        public int PartyId { get; set; }

        [Required]
        public int ProductId { get; set; }

        public decimal CustomRate { get; set; }
        public decimal SchemeBuyQty { get; set; }
        public decimal SchemeFreeQty { get; set; }
    }

    public class PartyPriceResolveDto
    {
        public decimal? CustomRate { get; set; }
        public decimal? LastSoldRate { get; set; }
        public decimal PurchaseRate { get; set; }
        public decimal SchemeBuyQty { get; set; }
        public decimal SchemeFreeQty { get; set; }
    }
}
