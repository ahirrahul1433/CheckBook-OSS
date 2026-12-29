using System;
using CheckBook.Domain.Common;

namespace CheckBook.Domain.AI
{
    /// <summary>
    /// Represents an AI-suggested accounting draft awaiting human review and approval.
    /// PostgreSQL concurrency token (xmin) is configured strictly as an EF Core shadow property.
    /// </summary>
    public class AiDraftSuggestion : ITenantEntity
    {
        public int Id { get; set; }
        public int? CompanyId { get; set; }

        public AiDraftSourceType SourceType { get; set; }
        public AiDraftTargetType TargetType { get; set; }
        public AiDraftStatus Status { get; set; } = AiDraftStatus.PendingReview;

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

        public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
        public string? CreatedBy { get; set; }
        public DateTime? ReviewedAt { get; set; }
        public string? ReviewedBy { get; set; }
    }
}
