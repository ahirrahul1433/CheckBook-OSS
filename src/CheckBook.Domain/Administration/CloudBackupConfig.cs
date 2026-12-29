using System;

namespace CheckBook.Domain.Administration
{
    /// <summary>
    /// Global singleton (Id = 1) configuration for encrypted Google Drive cloud backups.
    /// </summary>
    public class CloudBackupConfig
    {
        public int Id { get; set; } = 1;
        public bool IsConnected { get; set; }
        public string Provider { get; set; } = "GoogleDrive";
        public string? GoogleAccountEmail { get; set; }
        public string? DriveFolderId { get; set; }
        public string? EncryptedRefreshToken { get; set; }
        public bool AutoBackupEnabled { get; set; } = true;
        public int DailyRetention { get; set; } = 7;
        public int WeeklyRetention { get; set; } = 4;
        public int MonthlyRetention { get; set; } = 12;
        public DateTime? LastBackupAtUtc { get; set; }
        public string LastRunStatus { get; set; } = "Never";
        public string? LastErrorMessage { get; set; }
        public int ConsecutiveFailures { get; set; }
        public DateTime UpdatedAtUtc { get; set; } = DateTime.UtcNow;
        public string? UpdatedBy { get; set; }
    }
}
