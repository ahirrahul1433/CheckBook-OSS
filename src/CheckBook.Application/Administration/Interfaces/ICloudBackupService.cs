using CheckBook.Application.Administration.DTOs;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

namespace CheckBook.Application.Administration.Interfaces
{
    public interface ICloudBackupService
    {
        Task<CloudBackupStatusDto> GetStatusAsync(CancellationToken cancellationToken = default);
        Task<List<CloudBackupRecordDto>> GetHistoryAsync(int limit = 100, CancellationToken cancellationToken = default);
        Task<CloudBackupOAuthStartDto> BuildOAuthStartUrlAsync(string username, CancellationToken cancellationToken = default);
        Task<CloudBackupOAuthCallbackResultDto> CompleteOAuthCallbackAsync(string code, string state, CancellationToken cancellationToken = default);
        Task DisconnectAsync(string username, CancellationToken cancellationToken = default);
        Task<CloudBackupRecordDto> RunBackupAsync(string triggeredBy, string username, CancellationToken cancellationToken = default);
        Task<CloudBackupRecordDto> UploadLocalBackupAsync(string localRelativeFileName, string triggeredBy, string username, CancellationToken cancellationToken = default);
        Task<CloudBackupCronRunResultDto> RunScheduledCronBackupAsync(CancellationToken cancellationToken = default);
        Task<CloudBackupRestoreResultDto> RestoreAsync(int recordId, bool confirmOverwrite, int? companyId, string username, CancellationToken cancellationToken = default);
        Task<CloudBackupSyncCheckDto> CheckSyncAsync(CancellationToken cancellationToken = default);
        Task<CloudBackupRestoreResultDto> RestoreRemoteAsync(
            string driveFileId,
            bool confirmOverwrite,
            int? companyId,
            string username,
            bool forceOverwriteConflict = false,
            CancellationToken cancellationToken = default);
        Task<CloudBackupShutdownResultDto> RunShutdownBackupAsync(string username, CancellationToken cancellationToken = default);
        Task<int> ProcessPendingUploadsAsync(string username, CancellationToken cancellationToken = default);
        Task<WorkspaceKeyStatusDto> GetWorkspaceKeyStatusAsync(CancellationToken cancellationToken = default);
        Task<WorkspaceKeyStatusDto> ProvisionWorkspaceKeyAsync(WorkspaceKeyProvisionRequestDto request, string username, CancellationToken cancellationToken = default);
    }
}
