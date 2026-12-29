using System;
using System.Collections.Generic;
using System.ComponentModel.DataAnnotations;

namespace CheckBook.Application.Sales.DTOs
{
    public class PosShiftDto
    {
        public int Id { get; set; }
        public int? CompanyId { get; set; }
        public string CashierUserName { get; set; } = string.Empty;
        public DateTime OpenedAtUtc { get; set; }
        public DateTime? ClosedAtUtc { get; set; }
        public decimal OpeningCash { get; set; }
        public decimal ExpectedCash { get; set; }
        public decimal? ActualCash { get; set; }
        public decimal? Variance { get; set; }
        public int TotalSalesCount { get; set; }
        public decimal CashSalesTotal { get; set; }
        public decimal UpiSalesTotal { get; set; }
        public decimal CardSalesTotal { get; set; }
        public string Status { get; set; } = "Open";
        public string Notes { get; set; } = string.Empty;
    }

    public class OpenShiftRequestDto
    {
        [Range(0, double.MaxValue)]
        public decimal OpeningCash { get; set; }
        public string Notes { get; set; } = string.Empty;
    }

    public class CloseShiftRequestDto
    {
        [Range(0, double.MaxValue)]
        public decimal ActualCash { get; set; }
        public string Notes { get; set; } = string.Empty;
    }

    public class PosCheckoutRequestDto
    {
        public int? PartyId { get; set; }
        public int? WarehouseId { get; set; }
        public int? FinancialYearId { get; set; }
        public DateTime? InvoiceDate { get; set; }

        [Required]
        [MinLength(1, ErrorMessage = "At least one item is required for POS checkout.")]
        public List<InvoiceItemCreateDto> Items { get; set; } = new();

        public bool IsTaxInclusive { get; set; } = true;

        [Range(0, double.MaxValue)]
        public decimal CashAmount { get; set; }

        [Range(0, double.MaxValue)]
        public decimal UpiAmount { get; set; }

        [Range(0, double.MaxValue)]
        public decimal CardAmount { get; set; }

        public bool AllowNegativeStock { get; set; } = false;
        public string? Remarks { get; set; }
    }

    public class PosCheckoutResponseDto
    {
        public InvoiceDto Invoice { get; set; } = new();
        public PosShiftDto Shift { get; set; } = new();
    }
}
