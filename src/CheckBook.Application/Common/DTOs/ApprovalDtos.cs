using System;
using System.ComponentModel.DataAnnotations;

namespace CheckBook.Application.Common.DTOs
{
    public class ApprovalRequestDto
    {
        public int Id { get; set; }
        public int? CompanyId { get; set; }
        public string EntityType { get; set; } = string.Empty;
        public int EntityId { get; set; }
        public string Reason { get; set; } = string.Empty;
        public decimal Amount { get; set; }
        public string RequestedBy { get; set; } = string.Empty;
        public DateTime RequestedAtUtc { get; set; }
        public string Status { get; set; } = "Pending";
        public string? ReviewedBy { get; set; }
        public DateTime? ReviewedAtUtc { get; set; }
        public string? ReviewNotes { get; set; }
    }

    public class ApprovalCreateDto
    {
        [Required]
        public string EntityType { get; set; } = "Invoice"; // Invoice | Voucher | TradeOrder

        [Range(1, int.MaxValue)]
        public int EntityId { get; set; }

        [Required]
        [MaxLength(500)]
        public string Reason { get; set; } = string.Empty;

        [Range(0, double.MaxValue)]
        public decimal Amount { get; set; }
    }

    public class ApprovalDecisionDto
    {
        [MaxLength(500)]
        public string? ReviewNotes { get; set; }
    }
}
