using CheckBook.Application.Administration.DTOs;
using System.Collections.Generic;
using System.Threading.Tasks;

namespace CheckBook.Application.Administration.Interfaces
{
    public interface IDatabaseBackupService
    {
        Task<List<BackupFileDto>> ListBackupsAsync();
        Task<BackupFileDto> CreateBackupAsync(int? companyId, string username);
        (string FullPath, string FileName, string ContentType) ResolveBackupFileForDownload(string fileName);
        Task<(byte[] Content, string FileName, string ContentType)> GetBackupFileAsync(string fileName);
        Task<BackupVerificationResultDto> VerifyBackupAsync(string fileName);
        Task<BackupRestoreResultDto> RestoreBackupAsync(string fileName, bool confirmOverwrite, int? companyId, string username);
        Task<BackupRestoreResultDto> RestoreFromBytesAsync(byte[] zipBytes, string sourceFileName, bool confirmOverwrite, int? companyId, string username);
        Task<int> PruneExpiredBackupsAsync(int? retentionDaysOverride = null);
    }
}
