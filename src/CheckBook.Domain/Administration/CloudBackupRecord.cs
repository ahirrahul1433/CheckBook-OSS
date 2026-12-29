using System;

namespace CheckBook.Domain.Administration
{
    /// <summary>
    /// Tracks individual encrypted cloud backup uploads, GFS retention status, and failures.
    /// </summary>
    public class CloudBackupRecord
    {
        public int Id { get; set; }
        public string FileName { get; set; } = string.Empty;
        public string? DriveFileId { get; set; }
        public string Sha256Hash { get; set; } = string.Empty;
        public long EncryptedSizeBytes { get; set; }
        public string RetentionTier { get; set; } = "Daily";
        public string Status { get; set; } = "Success";
        public string? ErrorMessage { get; set; }
        public string TriggeredBy { get; set; } = "Manual";
        public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;
    }
}
