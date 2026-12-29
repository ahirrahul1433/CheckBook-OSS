using System;
using System.Collections.Generic;

namespace CheckBook.Application.Reports.Accounting.DTOs
{
    public class BalanceSheetAccountRowDto
    {
        public int AccountId { get; set; }
        public string AccountName { get; set; } = string.Empty;
        public decimal Amount { get; set; }
    }

    public class BalanceSheetGroupDto
    {
        public string GroupName { get; set; } = string.Empty;
        public decimal TotalAmount { get; set; }
        public List<BalanceSheetAccountRowDto> Accounts { get; set; } = new();
    }

    public class BalanceSheetReportDto
    {
        public List<BalanceSheetGroupDto> Assets { get; set; } = new();
        public decimal TotalAssets { get; set; }
        public List<BalanceSheetGroupDto> Liabilities { get; set; } = new();
        public decimal TotalLiabilities { get; set; }
    }

    public class ScheduleIIILineItemDto
    {
        public string LineName { get; set; } = string.Empty;
        public string NoteNo { get; set; } = string.Empty;
        public decimal Amount { get; set; }
        public List<BalanceSheetAccountRowDto> Accounts { get; set; } = new();
    }

    public class ScheduleIIISectionGroupDto
    {
        public string Heading { get; set; } = string.Empty;
        public decimal SubTotal { get; set; }
        public List<ScheduleIIILineItemDto> Items { get; set; } = new();
    }

    public class ScheduleIIIBalanceSheetDto
    {
        public int CompanyId { get; set; }
        public int FinancialYearId { get; set; }
        public string FinancialYearName { get; set; } = string.Empty;
        public DateTime AsOfDate { get; set; }

        public List<ScheduleIIISectionGroupDto> EquityAndLiabilities { get; set; } = new();
        public decimal TotalEquityAndLiabilities { get; set; }

        public List<ScheduleIIISectionGroupDto> Assets { get; set; } = new();
        public decimal TotalAssets { get; set; }
    }
}
