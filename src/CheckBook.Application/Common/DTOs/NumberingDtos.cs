using System;
using System.ComponentModel.DataAnnotations;

namespace CheckBook.Application.Common.DTOs
{
    public class NumberingSeriesDto
    {
        public string DocumentType { get; set; } = string.Empty;
        public string DisplayLabel { get; set; } = string.Empty;
        public string DefaultPrefix { get; set; } = string.Empty;
        public string Prefix { get; set; } = string.Empty;
        public string Separator { get; set; } = "/";
        public bool IncludeFinancialYear { get; set; } = true;
        public int PaddingLength { get; set; } = 4;
        public long StartingNumber { get; set; } = 1;
        public long LastNumber { get; set; }
        public long NextSequenceNumber { get; set; }
        public string FormattedPreview { get; set; } = string.Empty;
        public int FinancialYearId { get; set; }
        public string FinancialYearName { get; set; } = string.Empty;
    }

    public class NumberingSeriesUpdateDto
    {
        [Required]
        [MaxLength(20)]
        public string Prefix { get; set; } = string.Empty;

        [Required]
        [MaxLength(5)]
        public string Separator { get; set; } = "/";

        public bool IncludeFinancialYear { get; set; } = true;

        [Range(2, 8)]
        public int PaddingLength { get; set; } = 4;

        [Range(1, long.MaxValue)]
        public long StartingNumber { get; set; } = 1;
    }

    public class NumberingHistoryDto
    {
        public int Id { get; set; }
        public DateTime Timestamp { get; set; }
        public string Username { get; set; } = string.Empty;
        public string Action { get; set; } = string.Empty;
        public string EntityType { get; set; } = string.Empty;
        public int EntityId { get; set; }
        public string? OldValues { get; set; }
        public string? NewValues { get; set; }
    }

    public class RenumberDocumentDto
    {
        [Required]
        [MaxLength(60)]
        public string NewNumber { get; set; } = string.Empty;

        [Required]
        [MinLength(5, ErrorMessage = "A meaningful reason (at least 5 characters) is required for renumbering.")]
        [MaxLength(500)]
        public string Reason { get; set; } = string.Empty;
    }

    public class UnlockAuditDto
    {
        [Required]
        [MinLength(5, ErrorMessage = "An unlock reason of at least 5 characters is required.")]
        [MaxLength(500)]
        public string Reason { get; set; } = string.Empty;
    }

    public class AuditActionResultDto
    {
        public int Id { get; set; }
        public bool IsAudited { get; set; }
        public string? AuditedBy { get; set; }
        public DateTime? AuditedAt { get; set; }
        public string? LastAuditUnlockReason { get; set; }
        public bool RequiresReAudit { get; set; }
        public int? LinkedJournalId { get; set; }
    }
}
