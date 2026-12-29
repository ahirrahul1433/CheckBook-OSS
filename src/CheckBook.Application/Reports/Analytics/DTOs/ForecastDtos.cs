using System;
using System.Collections.Generic;

namespace CheckBook.Application.Reports.Analytics.DTOs
{
    public class DemandForecastReportDto
    {
        public int CompanyId { get; set; }
        public int LookbackDays { get; set; }
        public int LeadTimeDays { get; set; }
        public DateTime GeneratedAtUtc { get; set; }
        public int ReorderNowCount { get; set; }
        public int LowCoverCount { get; set; }
        public int DeadStockCount { get; set; }
        public decimal DeadStockValue { get; set; }
        public int ExpiringSoonCount { get; set; }
        public List<DemandForecastItemDto> Items { get; set; } = [];
    }

    public class DemandForecastItemDto
    {
        public int ProductId { get; set; }
        public string ProductCode { get; set; } = string.Empty;
        public string ProductName { get; set; } = string.Empty;
        public string Category { get; set; } = string.Empty;
        public string Unit { get; set; } = "PCS";
        public decimal UnitsPerBox { get; set; }
        public decimal CurrentStock { get; set; }
        public decimal ReorderLevel { get; set; }
        public decimal PurchasePrice { get; set; }
        public decimal StockValue { get; set; }
        public decimal TotalSoldInPeriod { get; set; }
        public decimal DailyVelocity { get; set; }
        public decimal DaysOfCover { get; set; }
        public decimal SuggestedReorderQty { get; set; }
        public int SuggestedBoxes { get; set; }
        public decimal EstimatedOrderCost { get; set; }
        public decimal ExpiringQtyNext45Days { get; set; }
        public DateTime? EarliestExpiryDate { get; set; }
        public string Status { get; set; } = "Healthy"; // ReorderNow | LowCover | ExpiringSoon | DeadStock | Healthy
    }

    public class CashFlowForecastDto
    {
        public int CompanyId { get; set; }
        public int HorizonDays { get; set; }
        public decimal CurrentCashBalance { get; set; }
        public decimal CurrentBankBalance { get; set; }
        public decimal CurrentLiquidBalance { get; set; }
        public decimal AvgMonthlyOperatingExpense { get; set; }
        public decimal TotalOpenReceivable { get; set; }
        public decimal TotalOpenPayable { get; set; }
        public List<CashFlowBucketDto> Buckets { get; set; } = [];
        public List<LatePaymentRiskCustomerDto> LatePaymentRisks { get; set; } = [];
    }

    public class CashFlowBucketDto
    {
        public string BucketLabel { get; set; } = string.Empty;
        public int HorizonDays { get; set; }
        public decimal ProjectedInflow { get; set; }
        public decimal ProjectedOutflow { get; set; }
        public decimal NetCashFlow { get; set; }
        public decimal ProjectedClosingBalance { get; set; }
    }

    public class LatePaymentRiskCustomerDto
    {
        public int PartyId { get; set; }
        public string PartyName { get; set; } = string.Empty;
        public string MobileNo { get; set; } = string.Empty;
        public decimal OpenBalance { get; set; }
        public decimal OverdueAmount { get; set; }
        public int AverageDelayDays { get; set; }
        public int OldestOverdueDays { get; set; }
        public string RiskLevel { get; set; } = "Medium"; // High | Medium
    }
}
