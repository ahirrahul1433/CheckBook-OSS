using System;
using System.Collections.Generic;

namespace CheckBook.Application.Administration.DTOs
{
    public class GoogleOAuthTokenResult
    {
        public string AccessToken { get; set; } = string.Empty;
        public string? RefreshToken { get; set; }
        public int ExpiresInSeconds { get; set; }
        public string TokenType { get; set; } = "Bearer";
    }

    public class DriveStorageQuotaDto
    {
        public long? LimitBytes { get; set; }
        public long? UsageBytes { get; set; }
        public long? UsageInDriveBytes { get; set; }
    }

    public class DriveAboutInfoDto
    {
        public string? EmailAddress { get; set; }
        public DriveStorageQuotaDto StorageQuota { get; set; } = new();
    }

    public class DriveUploadResultDto
    {
        public string FileId { get; set; } = string.Empty;
        public string Name { get; set; } = string.Empty;
        public long SizeBytes { get; set; }
    }

    public class CloudBackupStatusDto
    {
        public bool IsConnected { get; set; }
        public string Provider { get; set; } = "GoogleDrive";
        public string? GoogleAccountEmail { get; set; }
        public string? DriveFolderId { get; set; }
        public bool AutoBackupEnabled { get; set; } = true;
        public int DailyRetention { get; set; } = 7;
        public int WeeklyRetention { get; set; } = 4;
        public int MonthlyRetention { get; set; } = 12;
        public DateTime? LastBackupAtUtc { get; set; }
        public string LastRunStatus { get; set; } = "Never";
        public string? LastErrorMessage { get; set; }
        public int ConsecutiveFailures { get; set; }
        public bool EncryptionKeyConfigured { get; set; }
        public DriveStorageQuotaDto? StorageQuota { get; set; }
        public string? QuotaWarning { get; set; }
    }

    public class CloudBackupRecordDto
    {
        public int Id { get; set; }
        public string FileName { get; set; } = string.Empty;
        public string? DriveFileId { get; set; }
        public string Sha256Hash { get; set; } = string.Empty;
        public long EncryptedSizeBytes { get; set; }
        public string RetentionTier { get; set; } = string.Empty;
        public string Status { get; set; } = string.Empty;
        public string? ErrorMessage { get; set; }
        public string TriggeredBy { get; set; } = string.Empty;
        public DateTime CreatedAtUtc { get; set; }
    }

    public class CloudBackupOAuthStartDto
    {
        public string AuthorizationUrl { get; set; } = string.Empty;
    }

    public class CloudBackupOAuthCallbackResultDto
    {
        public bool Connected { get; set; }
        public string? GoogleAccountEmail { get; set; }
        public string? DriveFolderId { get; set; }
    }

    public class CloudBackupRestoreRequestDto
    {
        public bool ConfirmOverwrite { get; set; }
        public bool ForceOverwriteConflict { get; set; }
    }

    public class CloudBackupRestoreResultDto
    {
        public int RecordId { get; set; }
        public string RestoredFile { get; set; } = string.Empty;
        public string SafetyBackupFile { get; set; } = string.Empty;
        public bool Sha256Verified { get; set; }
    }

    public class CloudBackupCronRunResultDto
    {
        public bool Executed { get; set; }
        public string Status { get; set; } = string.Empty;
        public string? Message { get; set; }
        public CloudBackupRecordDto? Record { get; set; }
    }

    public class DriveFileInfoDto
    {
        public string FileId { get; set; } = string.Empty;
        public string Name { get; set; } = string.Empty;
        public long SizeBytes { get; set; }
        public DateTime? CreatedTimeUtc { get; set; }
        public DateTime? ModifiedTimeUtc { get; set; }
        public Dictionary<string, string> AppProperties { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    }

    public class CloudBackupSyncCheckDto
    {
        public string Status { get; set; } = "UpToDate";
        public bool IsConnected { get; set; }
        public bool UpdateAvailable { get; set; }
        public bool HasConflict { get; set; }
        public string? ConflictReason { get; set; }
        public int PendingUploadCount { get; set; }
        public string? DriveFileId { get; set; }
        public string? BackupId { get; set; }
        public string? ParentBackupId { get; set; }
        public string? SourceDeviceId { get; set; }
        public string? WorkspaceId { get; set; }
        public string? FileName { get; set; }
        public long? SizeBytes { get; set; }
        public DateTime? BackupCreatedAtUtc { get; set; }
        public DateTime? LocalLastBackupAtUtc { get; set; }
        public string? SchemaVersion { get; set; }
        public string? AppVersion { get; set; }
        public string? PayloadSha256 { get; set; }
        public string? Message { get; set; }
    }

    public class CloudBackupShutdownResultDto
    {
        public string Status { get; set; } = "Skipped";
        public bool UploadedToCloud { get; set; }
        public bool QueuedOffline { get; set; }
        public string? BackupId { get; set; }
        public string? FileName { get; set; }
        public string? LocalBackupPath { get; set; }
        public int PendingUploadCount { get; set; }
        public string? Message { get; set; }
    }

    public class WorkspaceKeyProvisionRequestDto
    {
        public string? RecoveryKeyBase64 { get; set; }
        public bool GenerateNew { get; set; }
        public bool ForceRotateExistingKey { get; set; }
    }

    public class WorkspaceKeyStatusDto
    {
        public bool IsConfigured { get; set; }
        public string WorkspaceId { get; set; } = string.Empty;
        public string DeviceId { get; set; } = string.Empty;
        public string? GeneratedRecoveryKeyBase64 { get; set; }
        public string Message { get; set; } = string.Empty;
    }
}
