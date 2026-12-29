using System;
using System.Collections.Generic;
using System.ComponentModel.DataAnnotations;

namespace CheckBook.Application.Accounting.DTOs
{
    public class FixedAssetDto
    {
        public int Id { get; set; }
        public int? CompanyId { get; set; }
        public string AssetName { get; set; } = string.Empty;
        public string AssetBlock { get; set; } = string.Empty;
        public decimal DepreciationRate { get; set; }
        public DateTime PurchaseDate { get; set; }
        public decimal PurchaseCost { get; set; }
        public decimal AccumulatedDepreciation { get; set; }
        public decimal WrittenDownValue { get; set; }
        public DateTime CreatedAt { get; set; }
    }

    public class FixedAssetCreateDto
    {
        [Required, MaxLength(150)]
        public string AssetName { get; set; } = string.Empty;

        /// <summary>
        /// Furniture10 | PlantMachinery15 | Computers40 | Buildings10
        /// </summary>
        [Required, MaxLength(40)]
        public string AssetBlock { get; set; } = "PlantMachinery15";

        public decimal? DepreciationRate { get; set; }
        public DateTime PurchaseDate { get; set; } = DateTime.UtcNow.Date;
        public decimal PurchaseCost { get; set; }

        public bool PostAccountingEntry { get; set; } = false;
        public int? PaidFromAccountId { get; set; }
        public int? FinancialYearId { get; set; }
    }

    public class FixedAssetDepreciationLineDto
    {
        public int FixedAssetId { get; set; }
        public string AssetName { get; set; } = string.Empty;
        public string AssetBlock { get; set; } = string.Empty;
        public DateTime PurchaseDate { get; set; }
        public decimal OpeningWdv { get; set; }
        public decimal AppliedRatePercent { get; set; }
        public bool IsHalfYearRate { get; set; }
        public decimal DepreciationAmount { get; set; }
        public decimal ClosingWdv { get; set; }
    }

    public class DepreciationPostingResultDto
    {
        public int FinancialYearId { get; set; }
        public string FinancialYearName { get; set; } = string.Empty;
        public int AssetsProcessed { get; set; }
        public decimal TotalDepreciationPosted { get; set; }
        public int? JournalId { get; set; }
        public string VoucherNo { get; set; } = string.Empty;
        public List<FixedAssetDepreciationLineDto> Lines { get; set; } = [];
    }

    public class TaxCalendarItemDto
    {
        public string Id { get; set; } = string.Empty;
        public string Title { get; set; } = string.Empty;
        public string Category { get; set; } = string.Empty;
        public string Frequency { get; set; } = string.Empty;
        public DateTime DueDate { get; set; }
        public int DaysRemaining { get; set; }

        /// <summary>
        /// Overdue | DueSoon | Upcoming
        /// </summary>
        public string Status { get; set; } = "Upcoming";
        public decimal EstimatedAmount { get; set; }
        public string PenaltyNote { get; set; } = string.Empty;
        public string Description { get; set; } = string.Empty;
    }

    public class TaxCalendarResponseDto
    {
        public int CompanyId { get; set; }
        public string RegistrationType { get; set; } = string.Empty;
        public DateTime AsOfDate { get; set; }
        public List<TaxCalendarItemDto> Items { get; set; } = [];
    }

    public class GstPreFilingCheckDto
    {
        public string CheckType { get; set; } = string.Empty;
        public string Severity { get; set; } = "Pass"; // Error | Warning | Pass
        public string Title { get; set; } = string.Empty;
        public string Message { get; set; } = string.Empty;
        public int AffectedCount { get; set; }
        public List<string> References { get; set; } = [];
    }

    public class GstBlockedItcFlagDto
    {
        public string SourceType { get; set; } = string.Empty; // PurchaseInvoice | ExpenseVoucher
        public int SourceId { get; set; }
        public string DocumentNo { get; set; } = string.Empty;
        public DateTime DocumentDate { get; set; }
        public string Description { get; set; } = string.Empty;
        public string MatchedKeyword { get; set; } = string.Empty;
        public decimal FlaggedTaxAmount { get; set; }
    }

    public class Rule88aAllocationRowDto
    {
        public string TaxHead { get; set; } = string.Empty; // IGST | CGST | SGST
        public decimal OutwardLiability { get; set; }
        public decimal PaidByIgst { get; set; }
        public decimal PaidByCgst { get; set; }
        public decimal PaidBySgst { get; set; }
        public decimal CashPayablePmt06 { get; set; }
        public decimal ClosingItcCarryForward { get; set; }
    }

    public class Rule88aSetOffSummaryDto
    {
        public decimal OutputIgst { get; set; }
        public decimal OutputCgst { get; set; }
        public decimal OutputSgst { get; set; }
        public decimal InputIgst { get; set; }
        public decimal InputCgst { get; set; }
        public decimal InputSgst { get; set; }
        public decimal BlockedItc17_5Total { get; set; }
        public decimal Pmt06CashIgst { get; set; }
        public decimal Pmt06CashCgst { get; set; }
        public decimal Pmt06CashSgst { get; set; }
        public decimal TotalPmt06CashPayable { get; set; }
        public decimal ClosingItcCarryForward { get; set; }
        public List<Rule88aAllocationRowDto> Rows { get; set; } = [];
    }

    public class GstWizardResponseDto
    {
        public int CompanyId { get; set; }
        public int Year { get; set; }
        public int Month { get; set; }
        public string RegistrationType { get; set; } = string.Empty;
        public List<GstPreFilingCheckDto> PreFilingChecks { get; set; } = [];
        public List<GstBlockedItcFlagDto> BlockedItcFlags { get; set; } = [];
        public Rule88aSetOffSummaryDto Rule88aSetOff { get; set; } = new();
    }

    public class NoticeAlertItemDto
    {
        public string Section { get; set; } = string.Empty;
        public string Severity { get; set; } = "Critical"; // Critical | Warning | Safe
        public string Title { get; set; } = string.Empty;
        public DateTime Date { get; set; }
        public string PartyOrAccountName { get; set; } = string.Empty;
        public decimal Amount { get; set; }
        public decimal Threshold { get; set; }
        public string DocumentNo { get; set; } = string.Empty;
        public string Message { get; set; } = string.Empty;
    }

    public class ThreeWayGstCheckDto
    {
        public int Year { get; set; }
        public int Month { get; set; }
        public decimal SalesBooksGst { get; set; }
        public decimal Gstr1OutwardTax { get; set; }
        public decimal Gstr3bOutwardTax { get; set; }
        public decimal Variance { get; set; }
        public string Status { get; set; } = "Safe"; // Safe | Mismatch
        public string Message { get; set; } = string.Empty;
    }

    public class NoticeShieldResponseDto
    {
        public int CompanyId { get; set; }
        public DateTime FromDate { get; set; }
        public DateTime ToDate { get; set; }
        public int CriticalCount { get; set; }
        public int WarningCount { get; set; }
        public List<NoticeAlertItemDto> Alerts { get; set; } = [];
        public ThreeWayGstCheckDto ThreeWayGstCheck { get; set; } = new();
    }

    public class AdvanceTaxInstallmentDto
    {
        public string Quarter { get; set; } = string.Empty;
        public DateTime DueDate { get; set; }
        public decimal CumulativePercent { get; set; }
        public decimal CumulativeTaxDue { get; set; }
        public decimal InstallmentAmount { get; set; }
    }

    public class IncomeTaxOptimizerResponseDto
    {
        public int CompanyId { get; set; }
        public int FinancialYearId { get; set; }
        public string FinancialYearName { get; set; } = string.Empty;
        public decimal TotalTurnover { get; set; }
        public decimal DigitalBankTurnover { get; set; }
        public decimal CashTurnover { get; set; }
        public decimal CashSharePercent { get; set; }
        public decimal BookNetProfit { get; set; }
        public decimal Presumptive44AdProfit { get; set; }
        public bool Is44AdEligible { get; set; }
        public string? IneligibilityReason { get; set; }
        public decimal Deductions80C { get; set; }
        public decimal Deductions80D { get; set; }
        public decimal TaxRegularOldRegime { get; set; }
        public decimal TaxRegularNewRegime { get; set; }
        public decimal Tax44AdOldRegime { get; set; }
        public decimal Tax44AdNewRegime { get; set; }
        public string RecommendedStrategy { get; set; } = string.Empty;
        public decimal LowestTaxPayable { get; set; }
        public decimal TaxSavings { get; set; }
        public List<AdvanceTaxInstallmentDto> AdvanceTaxSchedule { get; set; } = [];
    }
}
