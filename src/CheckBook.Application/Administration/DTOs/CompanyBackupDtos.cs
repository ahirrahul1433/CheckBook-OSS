using System;
using System.Collections.Generic;

namespace CheckBook.Application.Administration.DTOs
{
    public enum CompanyRestoreMode
    {
        RestoreAsNew = 0,
        OverwriteExisting = 1
    }

    public class CompanyBackupManifestDto
    {
        public string FormatVersion { get; set; } = "cbk-company-v1";
        public DateTime ExportedAtUtc { get; set; }
        public int SourceCompanyId { get; set; }
        public string CompanyName { get; set; } = string.Empty;
        public string Gstin { get; set; } = string.Empty;
        public Dictionary<string, int> TableCounts { get; set; } = new();
        public string DataSha256 { get; set; } = string.Empty;
    }

    public class CompanyRestoreResultDto
    {
        public int CompanyId { get; set; }
        public string CompanyName { get; set; } = string.Empty;
        public CompanyRestoreMode Mode { get; set; }
        public int TotalRecordsRestored { get; set; }
        public Dictionary<string, int> TableCounts { get; set; } = new();
        public DateTime RestoredAtUtc { get; set; }
    }
}
