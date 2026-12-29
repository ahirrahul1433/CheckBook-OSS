using System;
using System.Collections.Generic;

namespace CheckBook.Application.Masters.DTOs
{
    public class VoucherBulkImportRowDto
    {
        public int RowNumber { get; set; }
        public DateTime? VoucherDate { get; set; }
        public string RawDate { get; set; } = string.Empty;
        public string VoucherType { get; set; } = "Contra";
        public string FromAccountName { get; set; } = string.Empty;
        public int? CreditAccountId { get; set; }
        public string? CreditAccountName { get; set; }
        public string ToAccountName { get; set; } = string.Empty;
        public int? DebitAccountId { get; set; }
        public string? DebitAccountName { get; set; }
        public decimal Amount { get; set; }
        public string? InstrumentNo { get; set; }
        public string? InstrumentType { get; set; }
        public string? Narration { get; set; }
        public int? FinancialYearId { get; set; }
        public bool IsDuplicate { get; set; }
        public string? DuplicateReason { get; set; }
        public string? ValidationError { get; set; }
        public bool Selected { get; set; } = true;
    }

    public class VoucherBulkParseResponseDto
    {
        public string DetectedFormat { get; set; } = string.Empty;
        public string FileHash { get; set; } = string.Empty;
        public int TotalRows { get; set; }
        public int ValidRows { get; set; }
        public int ErrorRows { get; set; }
        public int DuplicateRows { get; set; }
        public decimal TotalAmount { get; set; }
        public List<VoucherBulkImportRowDto> Rows { get; set; } = new();
        public List<string> Warnings { get; set; } = new();
    }

    public class VoucherBulkCommitRequestDto
    {
        public bool AutoPost { get; set; } = true;
        public bool SkipDuplicates { get; set; } = true;
        public bool AtomicAllOrNothing { get; set; } = false;
        public int? FinancialYearId { get; set; }
        public string? FileName { get; set; }
        public string? FileHash { get; set; }
        public string? IdempotencyKey { get; set; }
        public List<VoucherBulkImportRowDto> Rows { get; set; } = new();
    }

    public class VoucherBulkCommitResponseDto
    {
        public int ImportedCount { get; set; }
        public int PostedCount { get; set; }
        public int SkippedCount { get; set; }
        public int ErrorCount { get; set; }
        public int? ImportBatchId { get; set; }
        public List<int> CreatedVoucherIds { get; set; } = new();
        public List<string> CreatedVoucherNos { get; set; } = new();
        public List<string> Errors { get; set; } = new();
    }
}
