using System;
using System.Collections.Generic;
using System.ComponentModel.DataAnnotations;
using CheckBook.Domain.AI;

namespace CheckBook.Application.AI.DTOs
{
    public class BankSmsIngestDto
    {
        [Required]
        [MaxLength(4000)]
        public string RawText { get; set; } = string.Empty;

        [MaxLength(100)]
        public string? Sender { get; set; }

        public DateTime? ReceivedAt { get; set; }
    }

    public class OrderTextIngestDto
    {
        [Required]
        [MaxLength(4000)]
        public string RawText { get; set; } = string.Empty;

        [MaxLength(32)]
        public string? CallerPhone { get; set; }

        public DateTime? ReceivedAt { get; set; }
    }

    public class CallAudioIngestDto
    {
        public byte[] AudioBytes { get; set; } = Array.Empty<byte>();
        public string MimeType { get; set; } = string.Empty;
        public string? FileName { get; set; }
        public string? CallerPhone { get; set; }
        public DateTime? ReceivedAt { get; set; }
    }

    public class BillImageIngestDto
    {
        public byte[] FileBytes { get; set; } = Array.Empty<byte>();
        public string MimeType { get; set; } = string.Empty;
        public string? FileName { get; set; }
        public DateTime? ReceivedAt { get; set; }
    }

    public class BankStatementIngestDto
    {
        public byte[] FileBytes { get; set; } = Array.Empty<byte>();
        public string MimeType { get; set; } = string.Empty;
        public string? FileName { get; set; }
    }

    public class BankStatementIngestResponseDto
    {
        public int CreatedCount { get; set; }
        public int DuplicateCount { get; set; }
        public int AmbiguousCount { get; set; }
        public List<AiDraftResponseDto> Drafts { get; set; } = new();
    }

    public class AiDraftApproveDto
    {
        public string? EditedPayloadJson { get; set; }
    }

    public class AiDraftRejectDto
    {
        [MaxLength(500)]
        public string? Reason { get; set; }
    }

    public class AiDraftResponseDto
    {
        public int Id { get; set; }
        public int? CompanyId { get; set; }
        public AiDraftSourceType SourceType { get; set; }
        public AiDraftTargetType TargetType { get; set; }
        public AiDraftStatus Status { get; set; }
        public string SourceHash { get; set; } = string.Empty;
        public string? BankAccountHint { get; set; }
        public string? ExternalReference { get; set; }
        public string SourcePreview { get; set; } = string.Empty;
        public string Summary { get; set; } = string.Empty;
        public string PayloadJson { get; set; } = string.Empty;
        public decimal ConfidenceScore { get; set; }
        public int? MatchedPartyId { get; set; }
        public bool WasEdited { get; set; }
        public string? RejectionReason { get; set; }
        public string? CreatedEntityType { get; set; }
        public int? CreatedEntityId { get; set; }
        public DateTime CreatedAt { get; set; }
        public string? CreatedBy { get; set; }
        public DateTime? ReviewedAt { get; set; }
        public string? ReviewedBy { get; set; }
    }
}
