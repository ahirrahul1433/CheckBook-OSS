using CheckBook.Domain.Common;

namespace CheckBook.Domain.Masters
{
    /// <summary>
    /// Tracks the last sequence number per document type per financial year.
    /// Uses optimistic concurrency (RowVersion) to prevent race conditions on sequence generation.
    /// </summary>
    public class DocumentSequence : ITenantEntity
    {
        public int Id { get; set; }
        public int? CompanyId { get; set; }
        public int FinancialYearId { get; set; }
        public string DocumentType { get; set; } = string.Empty;
        public long LastNumber { get; set; }

        public string? Prefix { get; set; }
        public string Separator { get; set; } = "/";
        public bool IncludeFinancialYear { get; set; } = true;
        public int PaddingLength { get; set; } = 4;
        public long StartingNumber { get; set; } = 1;

        /// <summary>
        /// Optimistic concurrency token. Configured as [Timestamp] in InfraConfig.
        /// </summary>
        public byte[]? RowVersion { get; set; }
    }
}
