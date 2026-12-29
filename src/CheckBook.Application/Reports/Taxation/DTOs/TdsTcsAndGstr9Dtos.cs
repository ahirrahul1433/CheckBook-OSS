using System;
using System.Collections.Generic;

namespace CheckBook.Application.Reports.Taxation.DTOs
{
    public class TdsTcsSummaryDto
    {
        public int CompanyId { get; set; }
        public DateTime FromDate { get; set; }
        public DateTime ToDate { get; set; }
        public int ActionRequiredCount { get; set; }
        public int MissingPanRiskCount { get; set; }
        public decimal TotalEstimatedTax { get; set; }
        public List<TdsTcsSectionSummaryDto> Sections { get; set; } = [];
        public List<TdsTcsPartyRowDto> Rows { get; set; } = [];
    }

    public class TdsTcsSectionSummaryDto
    {
        public string Section { get; set; } = string.Empty; // 194Q, 194C, 194J, 206C(1H)
        public string Description { get; set; } = string.Empty;
        public decimal ThresholdAmount { get; set; }
        public decimal DefaultRate { get; set; }
        public int PartyCount { get; set; }
        public int ActionRequiredCount { get; set; }
        public int MissingPanCount { get; set; }
        public decimal TotalCumulativeAmount { get; set; }
        public decimal TotalTaxableExcess { get; set; }
        public decimal TotalEstimatedTax { get; set; }
    }

    public class TdsTcsPartyRowDto
    {
        public int PartyId { get; set; }
        public int AccountId { get; set; }
        public string PartyName { get; set; } = string.Empty;
        public string PAN { get; set; } = string.Empty;
        public string Section { get; set; } = string.Empty;
        public decimal CumulativeAmount { get; set; }
        public decimal ThresholdAmount { get; set; }
        public decimal TaxableExcess { get; set; }
        public decimal ApplicableRate { get; set; }
        public decimal EstimatedTax { get; set; }
        public string Status { get; set; } = "BelowThreshold"; // BelowThreshold | ActionRequired | MissingPanRisk
    }

    public class Gstr9SummaryDto
    {
        public int CompanyId { get; set; }
        public DateTime FromDate { get; set; }
        public DateTime ToDate { get; set; }
        public string FinancialYearName { get; set; } = string.Empty;

        // Part II (Outward Supplies)
        public decimal B2bTaxable { get; set; }
        public decimal B2cTaxable { get; set; }
        public decimal CreditDebitNotesNet { get; set; }
        public decimal ExemptNonGstSales { get; set; }
        public decimal TotalOutwardTaxable { get; set; }
        public decimal OutwardCgst { get; set; }
        public decimal OutwardSgst { get; set; }
        public decimal OutwardIgst { get; set; }
        public decimal TotalOutwardTax { get; set; }

        // Part III (ITC Availed from Purchases)
        public decimal InputCgst { get; set; }
        public decimal InputSgst { get; set; }
        public decimal InputIgst { get; set; }
        public decimal TotalItcAvailed { get; set; }

        // Part IV (Net Tax Liability)
        public decimal NetCgstPayable { get; set; }
        public decimal NetSgstPayable { get; set; }
        public decimal NetIgstPayable { get; set; }
        public decimal TotalNetCashPayable { get; set; }

        public List<Gstr9MonthlyRowDto> MonthlyBreakdown { get; set; } = [];
        public List<Gstr9HsnRowDto> HsnSummary { get; set; } = [];
    }

    public class Gstr9MonthlyRowDto
    {
        public int Year { get; set; }
        public int Month { get; set; }
        public string MonthLabel { get; set; } = string.Empty;
        public decimal OutwardTaxable { get; set; }
        public decimal OutwardTax { get; set; }
        public decimal InputItc { get; set; }
        public decimal NetPayable { get; set; }
    }

    public class Gstr9HsnRowDto
    {
        public string HsnCode { get; set; } = string.Empty;
        public string Description { get; set; } = string.Empty;
        public string Unit { get; set; } = "PCS";
        public decimal TotalQuantity { get; set; }
        public decimal TaxableValue { get; set; }
        public decimal CgstAmount { get; set; }
        public decimal SgstAmount { get; set; }
        public decimal IgstAmount { get; set; }
        public decimal TotalValue { get; set; }
    }
}
