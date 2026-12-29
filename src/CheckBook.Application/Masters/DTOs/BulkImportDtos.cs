using System;
using System.Collections.Generic;

namespace CheckBook.Application.Masters.DTOs
{
    public class BulkImportRowDto
    {
        public int RowNumber { get; set; }
        public int OriginalRowNumber { get; set; }

        // Product fields
        public string ProductName { get; set; } = string.Empty;
        public string ProductCode { get; set; } = string.Empty;
        public string Category { get; set; } = string.Empty;
        public string ProductGroup { get; set; } = string.Empty;
        public string HsnCode { get; set; } = string.Empty;
        public string Unit { get; set; } = "PCS";
        public int UnitsPerBox { get; set; } = 1;
        public string VolumePerUnit { get; set; } = string.Empty;
        public decimal GstPercent { get; set; }
        public decimal PurchasePrice { get; set; }
        public decimal SalePrice { get; set; }
        public decimal MRP { get; set; }
        public decimal ReorderLevel { get; set; }
        public decimal OpeningStock { get; set; } = 0m;
        public string Description { get; set; } = string.Empty;

        // Party fields (Customer / Supplier) & Account fields (General Ledger)
        public string PartyName { get; set; } = string.Empty;
        public string AccountName { get; set; } = string.Empty;
        public string AccountCode { get; set; } = string.Empty;
        public string City { get; set; } = string.Empty;
        public string Area { get; set; } = string.Empty;
        public string Pincode { get; set; } = string.Empty;
        public string MobileNo { get; set; } = string.Empty;
        public string Gstin { get; set; } = string.Empty;
        public string PAN { get; set; } = string.Empty;
        public string RegistrationType { get; set; } = string.Empty;
        public string AliasName { get; set; } = string.Empty;
        public string StateCode { get; set; } = string.Empty;
        public int CreditDays { get; set; }
        public decimal OpeningBalance { get; set; }
        public string OpeningBalanceType { get; set; } = string.Empty;
        public string ContactPerson { get; set; } = string.Empty;
        public string Address { get; set; } = string.Empty;
        public string Email { get; set; } = string.Empty;
        public string AccountGroup { get; set; } = string.Empty;
        public decimal CreditLimit { get; set; }
        public DateTime? OpeningDate { get; set; }
        public DateTime? OpeningAsOnDate { get; set; }
        public string SourceLedgerId { get; set; } = string.Empty;

        // Validation & Duplicate / Review state
        public bool IsDuplicate { get; set; }
        public string? DuplicateReason { get; set; }
        public string MatchStatus { get; set; } = string.Empty;
        public bool NeedsReview { get; set; }
        public string? ReviewReason { get; set; }
        public int? MatchedPartyId { get; set; }
        public List<string> ValidationErrors { get; set; } = new();
    }

    public class BulkImportParseResponseDto
    {
        public string EntityType { get; set; } = string.Empty;
        public string SourceFormat { get; set; } = string.Empty;
        public List<BulkImportRowDto> Rows { get; set; } = new();
    }

    public class BulkImportCommitRequestDto
    {
        public string EntityType { get; set; } = string.Empty;
        public bool AtomicAllOrNothing { get; set; } = false;
        public bool MigrationMode { get; set; } = false;
        public DateTime? OpeningDate { get; set; }
        public DateTime? OpeningAsOnDate { get; set; }
        public string FileName { get; set; } = string.Empty;
        public string FileHash { get; set; } = string.Empty;
        public string? IdempotencyKey { get; set; }
        public List<BulkImportRowDto> Rows { get; set; } = new();
    }

    public class BulkImportReconciliationSummaryDto
    {
        public int BatchId { get; set; }
        public int ImportedCount { get; set; }
        public int SkippedCount { get; set; }
        public decimal TotalOpeningDebit { get; set; }
        public decimal TotalOpeningCredit { get; set; }
        public decimal BalanceDifference { get; set; }
    }

    public class BulkImportCommitResponseDto
    {
        public int ImportedCount { get; set; }
        public int SkippedCount { get; set; }
        public List<string> Errors { get; set; } = new();
        public BulkImportReconciliationSummaryDto? ReconciliationSummary { get; set; }
    }
}
