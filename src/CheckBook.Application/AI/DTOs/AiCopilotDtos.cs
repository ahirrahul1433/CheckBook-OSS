using System;
using System.Collections.Generic;
using System.ComponentModel.DataAnnotations;

namespace CheckBook.Application.AI.DTOs
{
    public class AiAskRequestDto
    {
        [Required]
        [MaxLength(1000)]
        public string Question { get; set; } = string.Empty;

        [MaxLength(20)]
        public string? Language { get; set; }

        public DateTime? BusinessDate { get; set; }
    }

    public class AiVerificationLinkDto
    {
        public string Label { get; set; } = string.Empty;
        public string RouteKey { get; set; } = string.Empty;
    }

    public class AiAskResponseDto
    {
        public string Answer { get; set; } = string.Empty;
        public string GroundedFactsJson { get; set; } = "{}";
        public string ProviderUsed { get; set; } = "Deterministic";
        public List<string> Citations { get; set; } = new();
        public List<AiVerificationLinkDto> VerifiedLinks { get; set; } = new();
    }

    public class AiAnomalyAlertDto
    {
        public string Severity { get; set; } = "Medium";
        public string Category { get; set; } = string.Empty;
        public string Title { get; set; } = string.Empty;
        public string Description { get; set; } = string.Empty;
        public string TargetRoute { get; set; } = string.Empty;
    }

    public class AiInsightItemDto
    {
        public string Category { get; set; } = string.Empty;
        public string Severity { get; set; } = "Info";
        public string Title { get; set; } = string.Empty;
        public string Detail { get; set; } = string.Empty;
        public string ActionRoute { get; set; } = string.Empty;
    }

    public class AiInsightsResponseDto
    {
        public List<AiInsightItemDto> Insights { get; set; } = new();
        public int PendingDraftsCount { get; set; }
        public DateTime GeneratedAtUtc { get; set; } = DateTime.UtcNow;
    }
}
