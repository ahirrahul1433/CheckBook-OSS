using CheckBook.Application.Administration.DTOs;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

namespace CheckBook.Application.Administration.Interfaces
{
    public interface IGoogleDriveBackupClient
    {
        string BuildAuthorizationUrl(string signedState);
        Task<GoogleOAuthTokenResult> ExchangeCodeForTokensAsync(string code, CancellationToken cancellationToken = default);
        Task<GoogleOAuthTokenResult> RefreshAccessTokenAsync(string refreshToken, CancellationToken cancellationToken = default);
        Task<string> EnsureBackupFolderAsync(string accessToken, string folderName = "CheckBook_ERP_Backups", CancellationToken cancellationToken = default);
        Task<DriveUploadResultDto> UploadEncryptedFileAsync(
            string accessToken,
            string folderId,
            string fileName,
            byte[] encryptedBytes,
            CancellationToken cancellationToken = default,
            IReadOnlyDictionary<string, string>? appProperties = null);
        Task<List<DriveFileInfoDto>> ListBackupFilesAsync(
            string accessToken,
            string folderId,
            int pageSize = 100,
            CancellationToken cancellationToken = default);
        Task<byte[]> DownloadFileAsync(string accessToken, string driveFileId, CancellationToken cancellationToken = default);
        Task DeleteFileAsync(string accessToken, string driveFileId, CancellationToken cancellationToken = default);
        Task<DriveAboutInfoDto> GetStorageQuotaAsync(string accessToken, CancellationToken cancellationToken = default);
    }
}
