using System;
using System.Collections.Generic;
using System.ComponentModel.DataAnnotations;

namespace CheckBook.Application.Sales.DTOs
{
    public class RecurringInvoiceDto
    {
        public int Id { get; set; }
        public int? CompanyId { get; set; }
        public string TemplateName { get; set; } = string.Empty;
        public int PartyId { get; set; }
        public string PartyName { get; set; } = string.Empty;
        public int? WarehouseId { get; set; }
        public string Frequency { get; set; } = "Monthly";
        public DateTime NextRunDate { get; set; }
        public DateTime? LastRunDate { get; set; }
        public string ItemsJson { get; set; } = "[]";
        public bool IsTaxInclusive { get; set; }
        public bool IsActive { get; set; }
        public DateTime CreatedAt { get; set; }
    }

    public class RecurringInvoiceCreateDto
    {
        [Required]
        [MaxLength(150)]
        public string TemplateName { get; set; } = string.Empty;

        [Required]
        public int PartyId { get; set; }
        public int? WarehouseId { get; set; }

        [Required]
        public string Frequency { get; set; } = "Monthly"; // Monthly | Quarterly | Yearly

        public DateTime? NextRunDate { get; set; }
        public string? ItemsJson { get; set; }
        public List<InvoiceItemCreateDto>? Items { get; set; }
        public bool IsTaxInclusive { get; set; } = false;
    }

    public class RecurringRunNowResponseDto
    {
        public RecurringInvoiceDto Recurring { get; set; } = new();
        public InvoiceDto Invoice { get; set; } = new();
    }
}
