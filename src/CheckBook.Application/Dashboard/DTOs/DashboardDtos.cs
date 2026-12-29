using System;
using System.Collections.Generic;

namespace CheckBook.Application.Dashboard.DTOs
{
    public class DashboardInitDto
    {
        public DashboardKpiDto Kpis { get; set; } = new();
        public DashboardPendingActionDto PendingActions { get; set; } = new();
        public List<DashboardInventoryAlertDto> InventoryAlerts { get; set; } = new();
    }

    public class DashboardKpiDto
    {
        public decimal TodaysSales { get; set; }
        public decimal MonthlySales { get; set; }
        public decimal Receivable { get; set; }
        public decimal Payable { get; set; }
        public decimal CashBalance { get; set; }
        public decimal BankBalance { get; set; }
        public decimal StockValue { get; set; }
        public decimal NetProfit { get; set; }
    }

    public class DashboardPendingActionDto
    {
        public int UnpostedVouchers { get; set; }
        public int OverdueReceivables { get; set; }
        public int LowStock { get; set; }
        public int ExpiringStockCount { get; set; }
        public int PendingChequesCount { get; set; }
    }


    public class DashboardInventoryAlertDto
    {
        public int ProductId { get; set; }
        public string ProductCode { get; set; } = string.Empty;
        public string ProductName { get; set; } = string.Empty;
        public decimal CurrentStock { get; set; }
        public decimal ReorderLevel { get; set; }
    }

    public class DashboardTrendPointDto
    {
        public DateTime Date { get; set; }
        public string PeriodLabel { get; set; } = string.Empty;
        public decimal SalesAmount { get; set; }
        public decimal PurchaseAmount { get; set; }
        public decimal ProfitAmount { get; set; }
    }

    public class DashboardWidgetsDto
    {
        public List<DashboardRecentTransactionDto> RecentTransactions { get; set; } = new();
        public List<DashboardTopCustomerDto> TopCustomers { get; set; } = new();
        public List<DashboardFastMovingProductDto> FastMovingProducts { get; set; } = new();
        public DashboardAgeingBucketsDto ReceivableAgeing { get; set; } = new();
        public DashboardAgeingBucketsDto PayableAgeing { get; set; } = new();
    }

    public class DashboardRecentTransactionDto
    {
        public DateTime Date { get; set; }
        public string VoucherNo { get; set; } = string.Empty;
        public string Type { get; set; } = string.Empty;
        public string Narration { get; set; } = string.Empty;
        public decimal Amount { get; set; }
        public string Status { get; set; } = string.Empty;
    }

    public class DashboardTopCustomerDto
    {
        public int PartyId { get; set; }
        public string PartyName { get; set; } = string.Empty;
        public decimal TotalSales { get; set; }
    }

    public class DashboardFastMovingProductDto
    {
        public int ProductId { get; set; }
        public string ProductName { get; set; } = string.Empty;
        public decimal QuantitySold { get; set; }
    }

    public class DashboardAgeingBucketsDto
    {
        public decimal Bucket0To30 { get; set; }
        public decimal Bucket31To60 { get; set; }
        public decimal Bucket61To90 { get; set; }
        public decimal Bucket90Plus { get; set; }
    }
}
