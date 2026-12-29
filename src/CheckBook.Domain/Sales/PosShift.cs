using CheckBook.Domain.Common;

namespace CheckBook.Domain.Sales
{
    public class PosShift : ITenantEntity
    {
        public int Id { get; set; }
        public int? CompanyId { get; set; }
        public string CashierUserName { get; set; } = string.Empty;
        public DateTime OpenedAtUtc { get; set; } = DateTime.UtcNow;
        public DateTime? ClosedAtUtc { get; set; }
        public decimal OpeningCash { get; set; }
        public decimal ExpectedCash { get; set; }
        public decimal? ActualCash { get; set; }
        public decimal? Variance { get; set; }
        public int TotalSalesCount { get; set; }
        public decimal CashSalesTotal { get; set; }
        public decimal UpiSalesTotal { get; set; }
        public decimal CardSalesTotal { get; set; }
        public string Status { get; set; } = "Open"; // Open | Closed
        public string Notes { get; set; } = string.Empty;
    }
}
