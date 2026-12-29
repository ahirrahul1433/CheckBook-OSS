using System;
using System.Collections.Generic;

namespace CheckBook.Application.Administration.Interfaces
{
    public sealed class PendingCloudUploadItem
    {
        public string BackupId { get; set; } = string.Empty;
        public string? ParentBackupId { get; set; }
        public string FileName { get; set; } = string.Empty;
        public string LocalEncryptedPath { get; set; } = string.Empty;
        public string Sha256Hash { get; set; } = string.Empty;
        public long EncryptedSizeBytes { get; set; }
        public string RetentionTier { get; set; } = "Daily";
        public string TriggeredBy { get; set; } = "Shutdown";
        public DateTime CreatedAtUtc { get; set; }
        public DateTime QueuedAtUtc { get; set; }
        public Dictionary<string, string> AppProperties { get; set; } = new();
    }

    /// <summary>
    /// Tracks per-PC database change versions, last synced backup lineage,
    /// offline pending cloud uploads, and locally DPAPI-protected workspace keys.
    /// Stored outside PostgreSQL so restoring another PC's database never overwrites local PC identity.
    /// </summary>
    public interface IBackupChangeTracker
    {
        string DeviceId { get; }
        string WorkspaceId { get; }
        long ChangeVersion { get; }
        long LastBackedUpChangeVersion { get; }
        string? LastSyncedBackupId { get; }
        string? LastSyncedDriveFileId { get; }
        DateTime? LastCloudBackupAtUtc { get; }
        bool IsDirty { get; }
        string PendingUploadsDirectory { get; }

        void MarkDirty();
        void RecordSuccessfulBackup(string backupId, string? driveFileId, DateTime completedAtUtc, long capturedChangeVersion);
        void RecordSuccessfulRestore(string backupId, string driveFileId, DateTime restoredAtUtc);
        IReadOnlyList<PendingCloudUploadItem> GetPendingUploads();
        void EnqueuePendingUpload(PendingCloudUploadItem item);
        void RemovePendingUpload(string backupId);
        string? ReadProtectedWorkspaceKey();
        void SaveProtectedWorkspaceKey(string base64Key, string workspaceId);
    }
}