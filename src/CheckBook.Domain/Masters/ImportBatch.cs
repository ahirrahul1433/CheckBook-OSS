using CheckBook.Domain.Common;

namespace CheckBook.Domain.Masters
{
    public class ImportBatch : ITenantEntity
    {
        public int Id { get; set; }
        public int? CompanyId { get; set; }
        public int? FinancialYearId { get; set; }

        public string EntityType { get; set; } = string.Empty;
        public string FileName { get; set; } = string.Empty;
        public string FileHash { get; set; } = string.Empty;
        public string? IdempotencyKey { get; set; }

        public DateTime? OpeningDate { get; set; }
        public bool MigrationMode { get; set; }
        public bool AtomicAllOrNothing { get; set; }

        public int TotalRows { get; set; }
        public int ImportedCount { get; set; }
        public int SkippedCount { get; set; }
        public int ErrorCount { get; set; }

        public decimal TotalOpeningDebit { get; set; }
        public decimal TotalOpeningCredit { get; set; }

        public string Status { get; set; } = "Committed";
        public string? CreatedBy { get; set; }
        public DateTime CreatedAt { get; set; } = DateTime.UtcNow;

        // Navigation properties
        public Company? Company { get; set; }
    }
}
