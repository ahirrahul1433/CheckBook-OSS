using System;
using System.Collections.Generic;
using System.ComponentModel.DataAnnotations;

namespace CheckBook.Application.Accounting.DTOs
{
    public class BankStatementImportRequestDto
    {
        [Required]
        public int BankAccountId { get; set; }

        [Required]
        public string FileName { get; set; } = string.Empty;

        [Required]
        public string ContentBase64 { get; set; } = string.Empty;
    }

    public class BankStatementReconLineDto
    {
        public int LineIndex { get; set; }
        public DateTime TxnDate { get; set; }
        public string Narration { get; set; } = string.Empty;
        public string? Reference { get; set; }
        public decimal Debit { get; set; }
        public decimal Credit { get; set; }
        public decimal? Balance { get; set; }

        // MatchedVoucher, SuggestedReceipt, SuggestedPayment, Unmatched
        public string MatchStatus { get; set; } = "Unmatched";
        public int? MatchedJournalId { get; set; }
        public string? MatchedVoucherNo { get; set; }

        public int? SuggestedPartyId { get; set; }
        public string? SuggestedPartyName { get; set; }
        public int? SuggestedAccountId { get; set; }
        public string? SuggestedAccountName { get; set; }
        public int? SuggestedInvoiceId { get; set; }
        public string? SuggestedInvoiceNo { get; set; }

        public decimal ConfidenceScore { get; set; }
        public string MatchReason { get; set; } = string.Empty;
    }

    public class BankStatementReconPreviewDto
    {
        public int BankAccountId { get; set; }
        public string BankAccountName { get; set; } = string.Empty;
        public int TotalLines { get; set; }
        public int MatchedVouchers { get; set; }
        public int SuggestedReceipts { get; set; }
        public int SuggestedPayments { get; set; }
        public int Unmatched { get; set; }
        public List<BankStatementReconLineDto> Lines { get; set; } = [];
    }

    public class BankStatementCommitItemDto
    {
        public DateTime TxnDate { get; set; }
        public string Narration { get; set; } = string.Empty;
        public string? Reference { get; set; }
        public decimal Debit { get; set; }
        public decimal Credit { get; set; }
        public string MatchStatus { get; set; } = string.Empty;
        public int? MatchedJournalId { get; set; }
        public int? SelectedAccountId { get; set; }
        public int? SelectedInvoiceId { get; set; }
    }

    public class BankStatementCommitRequestDto
    {
        [Required]
        public int BankAccountId { get; set; }

        [Required]
        public List<BankStatementCommitItemDto> Items { get; set; } = [];
    }

    public class BankStatementCommitResponseDto
    {
        public int ReconciledCount { get; set; }
        public int VouchersCreatedCount { get; set; }
    }
}
