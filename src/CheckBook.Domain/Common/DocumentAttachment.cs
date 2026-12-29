namespace CheckBook.Domain.Common
{
    /// <summary>
    /// Metadata record for a file attachment linked to an Invoice, Voucher, or TradeOrder.
    /// </summary>
    public class DocumentAttachment : ITenantEntity
    {
        public int Id { get; set; }
        public int? CompanyId { get; set; }

        public string EntityType { get; set; } = string.Empty; // Invoice | Voucher | TradeOrder
        public int EntityId { get; set; }
        public string FileName { get; set; } = string.Empty;
        public string StoredFileName { get; set; } = string.Empty;
        public string ContentType { get; set; } = string.Empty;
        public long SizeBytes { get; set; }
        public byte[]? FileContent { get; set; }
        public string UploadedBy { get; set; } = string.Empty;
        public DateTime UploadedAtUtc { get; set; } = DateTime.UtcNow;
    }
}
