using System;
using System.Collections.Generic;

namespace CheckBook.Application.Administration.DTOs
{
    public class BackupFileDto
    {
        public string FileName { get; set; } = string.Empty;
        public string DisplayName { get; set; } = string.Empty;
        public string RelativePath { get; set; } = string.Empty;
        public string Format { get; set; } = string.Empty;
        public string CompanyCode { get; set; } = string.Empty;
        public long SizeBytes { get; set; }
        public DateTime CreatedAtUtc { get; set; }
    }

    public class BackupManifestDto
    {
        public string Scope { get; set; } = "AllTenants";
        public DateTime CreatedAtUtc { get; set; }
        public string CreatedAtIst { get; set; } = string.Empty;
        public string AppVersion { get; set; } = string.Empty;
        public string CompanyCode { get; set; } = string.Empty;
        public int? CompanyId { get; set; }
        public string DatabaseName { get; set; } = string.Empty;
        public string PgDumpVersion { get; set; } = string.Empty;
        public int AttachmentCount { get; set; }
        public string LatestMigration { get; set; } = string.Empty;
        public string CreatedBy { get; set; } = string.Empty;
        public string BackupId { get; set; } = string.Empty;
        public string WorkspaceId { get; set; } = string.Empty;
        public string DeviceId { get; set; } = string.Empty;
        public string? ParentBackupId { get; set; }
    }

    public class BackupVerifyRequestDto
    {
        public string FileName { get; set; } = string.Empty;
    }

    public class BackupVerificationResultDto
    {
        public bool IsValid { get; set; }
        public string FileName { get; set; } = string.Empty;
        public bool HasChecksums { get; set; }
        public int VerifiedFilesCount { get; set; }
        public string Message { get; set; } = string.Empty;
        public List<string> Errors { get; set; } = new();
        public BackupManifestDto? Manifest { get; set; }
    }

    public class BackupRestoreRequestDto
    {
        public string FileName { get; set; } = string.Empty;
        public bool ConfirmOverwrite { get; set; }
    }

    public class BackupRestoreResultDto
    {
        public string RestoredFile { get; set; } = string.Empty;
        public string SafetyBackupFile { get; set; } = string.Empty;
    }
}
