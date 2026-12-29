namespace CheckBook.Domain.Common
{
    public class ApprovalRequest : ITenantEntity
    {
        public int Id { get; set; }
        public int? CompanyId { get; set; }
        public string EntityType { get; set; } = string.Empty; // Invoice | Voucher | TradeOrder
        public int EntityId { get; set; }
        public string Reason { get; set; } = string.Empty;
        public decimal Amount { get; set; }
        public string RequestedBy { get; set; } = string.Empty;
        public DateTime RequestedAtUtc { get; set; } = DateTime.UtcNow;
        public string Status { get; set; } = "Pending"; // Pending | Approved | Rejected
        public string? ReviewedBy { get; set; }
        public DateTime? ReviewedAtUtc { get; set; }
        public string? ReviewNotes { get; set; }
    }
}
