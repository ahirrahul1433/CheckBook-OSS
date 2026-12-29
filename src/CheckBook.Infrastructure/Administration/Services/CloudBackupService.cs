using CheckBook.Application.Administration.DTOs;
using CheckBook.Application.Administration.Interfaces;
using CheckBook.Domain.Administration;
using CheckBook.Domain.Audit;
using CheckBook.Domain.Common;
using CheckBook.Domain.Common.Exceptions;
using CheckBook.Infrastructure.Persistence;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace CheckBook.Infrastructure.Administration.Services
{
    public sealed class CloudBackupService : ICloudBackupService
    {
        public const string RefreshTokenProtectorPurpose = "CheckBook.CloudBackup.RefreshToken.v1";
        public const string OAuthStateProtectorPurpose = "CheckBook.CloudBackup.OAuthState.v1";
        public static readonly TimeSpan OAuthStateLifetime = TimeSpan.FromMinutes(10);

        private static readonly SemaphoreSlim CloudOperationLock = new(1, 1);

        private readonly ApplicationDbContext _context;
        private readonly IDatabaseBackupService _databaseBackupService;
        private readonly IBackupEncryptionService _encryptionService;
        private readonly IGoogleDriveBackupClient _driveClient;
        private readonly IDataProtector _tokenProtector;
        private readonly ITimeLimitedDataProtector _stateProtector;
        private readonly ILogger<CloudBackupService> _logger;
        private readonly IBackupChangeTracker _syncState;

        public CloudBackupService(
            ApplicationDbContext context,
            IDatabaseBackupService databaseBackupService,
            IBackupEncryptionService encryptionService,
            IGoogleDriveBackupClient driveClient,
            IDataProtectionProvider dataProtectionProvider,
            ILogger<CloudBackupService> logger,
            IBackupChangeTracker? syncState = null)
        {
            _context = context ?? throw new ArgumentNullException(nameof(context));
            _databaseBackupService = databaseBackupService ?? throw new ArgumentNullException(nameof(databaseBackupService));
            _encryptionService = encryptionService ?? throw new ArgumentNullException(nameof(encryptionService));
            _driveClient = driveClient ?? throw new ArgumentNullException(nameof(driveClient));
            ArgumentNullException.ThrowIfNull(dataProtectionProvider);
            _tokenProtector = dataProtectionProvider.CreateProtector(RefreshTokenProtectorPurpose);
            _stateProtector = dataProtectionProvider.CreateProtector(OAuthStateProtectorPurpose).ToTimeLimitedDataProtector();
            _logger = logger ?? throw new ArgumentNullException(nameof(logger));
            _syncState = syncState ?? LocalBackupSyncStateService.CreateForDirectory(
                Path.Combine(Path.GetTempPath(), $"cb_sync_fallback_{Guid.NewGuid():N}"));
        }

        public async Task<CloudBackupStatusDto> GetStatusAsync(CancellationToken cancellationToken = default)
        {
            var config = await _context.CloudBackupConfigs
                .AsNoTracking()
                .FirstOrDefaultAsync(c => c.Id == 1, cancellationToken);

            if (config == null)
            {
                return new CloudBackupStatusDto
                {
                    IsConnected = false,
                    Provider = "GoogleDrive",
                    AutoBackupEnabled = true,
                    DailyRetention = 7,
                    WeeklyRetention = 4,
                    MonthlyRetention = 12,
                    LastRunStatus = "Never",
                    ConsecutiveFailures = 0,
                    EncryptionKeyConfigured = _encryptionService.IsKeyConfigured()
                };
            }

            DriveStorageQuotaDto? quota = null;
            string? quotaWarning = null;
            string? email = config.GoogleAccountEmail;

            if (config.IsConnected && !string.IsNullOrWhiteSpace(config.EncryptedRefreshToken))
            {
                try
                {
                    string refreshToken = _tokenProtector.Unprotect(config.EncryptedRefreshToken);
                    var tokenResult = await _driveClient.RefreshAccessTokenAsync(refreshToken, cancellationToken);
                    var about = await _driveClient.GetStorageQuotaAsync(tokenResult.AccessToken, cancellationToken);
                    quota = about.StorageQuota;
                    if (!string.IsNullOrWhiteSpace(about.EmailAddress))
                    {
                        email = about.EmailAddress;
                    }
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    _logger.LogWarning(ex, "Unable to retrieve Google Drive storage quota for status view.");
                    quotaWarning = SanitizeErrorMessage(ex.Message);
                }
            }

            return new CloudBackupStatusDto
            {
                IsConnected = config.IsConnected,
                Provider = config.Provider,
                GoogleAccountEmail = email,
                DriveFolderId = config.DriveFolderId,
                AutoBackupEnabled = config.AutoBackupEnabled,
                DailyRetention = config.DailyRetention,
                WeeklyRetention = config.WeeklyRetention,
                MonthlyRetention = config.MonthlyRetention,
                LastBackupAtUtc = config.LastBackupAtUtc,
                LastRunStatus = config.LastRunStatus,
                LastErrorMessage = config.LastErrorMessage,
                ConsecutiveFailures = config.ConsecutiveFailures,
                EncryptionKeyConfigured = _encryptionService.IsKeyConfigured(),
                StorageQuota = quota,
                QuotaWarning = quotaWarning
            };
        }

        public async Task<List<CloudBackupRecordDto>> GetHistoryAsync(int limit = 100, CancellationToken cancellationToken = default)
        {
            int cappedLimit = Math.Clamp(limit, 1, 500);
            var records = await _context.CloudBackupRecords
                .AsNoTracking()
                .OrderByDescending(r => r.CreatedAtUtc)
                .ThenByDescending(r => r.Id)
                .Take(cappedLimit)
                .ToListAsync(cancellationToken);

            return records.Select(MapRecordToDto).ToList();
        }

        public Task<CloudBackupOAuthStartDto> BuildOAuthStartUrlAsync(string username, CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();

            var payload = new OAuthStatePayload(
                Guid.NewGuid().ToString("N"),
                string.IsNullOrWhiteSpace(username) ? "SuperAdmin" : username.Trim(),
                DateTime.UtcNow);
            string serialized = JsonSerializer.Serialize(payload);
            string signedState = _stateProtector.Protect(serialized, OAuthStateLifetime);
            string authUrl = _driveClient.BuildAuthorizationUrl(signedState);

            return Task.FromResult(new CloudBackupOAuthStartDto
            {
                AuthorizationUrl = authUrl
            });
        }

        public async Task<CloudBackupOAuthCallbackResultDto> CompleteOAuthCallbackAsync(
            string code,
            string state,
            CancellationToken cancellationToken = default)
        {
            if (string.IsNullOrWhiteSpace(state))
            {
                throw new BusinessException("Missing OAuth state parameter.", "INVALID_OAUTH_STATE", 400);
            }
            if (string.IsNullOrWhiteSpace(code))
            {
                throw new BusinessException("Missing OAuth authorization code.", "GOOGLE_OAUTH_CODE_MISSING", 400);
            }

            OAuthStatePayload? statePayload;
            try
            {
                string unprotected = _stateProtector.Unprotect(state);
                statePayload = JsonSerializer.Deserialize<OAuthStatePayload>(unprotected);
            }
            catch (Exception ex) when (ex is CryptographicException or JsonException)
            {
                throw new BusinessException("Invalid or expired OAuth state parameter.", ex, "INVALID_OAUTH_STATE", 400);
            }

            string actor = string.IsNullOrWhiteSpace(statePayload?.Username) ? "SuperAdmin" : statePayload.Username;

            var tokenResult = await _driveClient.ExchangeCodeForTokensAsync(code, cancellationToken);
            var config = await _context.CloudBackupConfigs.FirstOrDefaultAsync(c => c.Id == 1, cancellationToken);

            string? refreshTokenToStore = tokenResult.RefreshToken;
            if (string.IsNullOrWhiteSpace(refreshTokenToStore))
            {
                if (config != null && !string.IsNullOrWhiteSpace(config.EncryptedRefreshToken))
                {
                    try
                    {
                        refreshTokenToStore = _tokenProtector.Unprotect(config.EncryptedRefreshToken);
                    }
                    catch (CryptographicException)
                    {
                        refreshTokenToStore = null;
                    }
                }
            }

            if (string.IsNullOrWhiteSpace(refreshTokenToStore))
            {
                throw new BusinessException(
                    "Google OAuth did not return a refresh token. Please revoke existing access in your Google Account security settings and reconnect.",
                    "GOOGLE_REFRESH_TOKEN_MISSING",
                    400);
            }

            var about = await _driveClient.GetStorageQuotaAsync(tokenResult.AccessToken, cancellationToken);
            string folderId = await _driveClient.EnsureBackupFolderAsync(
                tokenResult.AccessToken,
                GoogleDriveBackupClient.DefaultFolderName,
                cancellationToken);

            if (config == null)
            {
                config = new CloudBackupConfig { Id = 1 };
                _context.CloudBackupConfigs.Add(config);
            }

            config.IsConnected = true;
            config.Provider = "GoogleDrive";
            config.GoogleAccountEmail = about.EmailAddress;
            config.DriveFolderId = folderId;
            config.EncryptedRefreshToken = _tokenProtector.Protect(refreshTokenToStore);
            config.ConsecutiveFailures = 0;
            config.LastErrorMessage = null;
            config.UpdatedAtUtc = DateTime.UtcNow;
            config.UpdatedBy = actor;

            await _context.SaveChangesAsync(cancellationToken);

            await RecordAuditLogAsync(
                actor,
                "Connect Google Drive Backup",
                1,
                new { config.Provider, config.GoogleAccountEmail, config.DriveFolderId },
                cancellationToken);

            return new CloudBackupOAuthCallbackResultDto
            {
                Connected = true,
                GoogleAccountEmail = config.GoogleAccountEmail,
                DriveFolderId = config.DriveFolderId
            };
        }

        public async Task DisconnectAsync(string username, CancellationToken cancellationToken = default)
        {
            string actor = string.IsNullOrWhiteSpace(username) ? "SuperAdmin" : username.Trim();
            var config = await _context.CloudBackupConfigs.FirstOrDefaultAsync(c => c.Id == 1, cancellationToken);
            if (config == null)
            {
                return;
            }

            string? previousEmail = config.GoogleAccountEmail;
            config.IsConnected = false;
            config.EncryptedRefreshToken = null;
            config.GoogleAccountEmail = null;
            config.DriveFolderId = null;
            config.UpdatedAtUtc = DateTime.UtcNow;
            config.UpdatedBy = actor;

            await _context.SaveChangesAsync(cancellationToken);

            await RecordAuditLogAsync(
                actor,
                "Disconnect Google Drive Backup",
                1,
                new { PreviousEmail = previousEmail },
                cancellationToken);
        }

        public Task<CloudBackupRecordDto> RunBackupAsync(
            string triggeredBy,
            string username,
            CancellationToken cancellationToken = default)
        {
            string actor = string.IsNullOrWhiteSpace(username) ? "System" : username.Trim();
            return ExecuteCloudUploadCoreAsync(
                async () =>
                {
                    var localBackup = await _databaseBackupService.CreateBackupAsync(null, actor);
                    return localBackup.FileName;
                },
                triggeredBy,
                actor,
                cancellationToken);
        }

        public Task<CloudBackupRecordDto> UploadLocalBackupAsync(
            string localRelativeFileName,
            string triggeredBy,
            string username,
            CancellationToken cancellationToken = default)
        {
            if (string.IsNullOrWhiteSpace(localRelativeFileName))
            {
                throw new ArgumentException("Local backup file name is required.", nameof(localRelativeFileName));
            }

            string actor = string.IsNullOrWhiteSpace(username) ? "System" : username.Trim();
            return ExecuteCloudUploadCoreAsync(
                () => Task.FromResult(localRelativeFileName),
                triggeredBy,
                actor,
                cancellationToken);
        }

        public async Task<CloudBackupCronRunResultDto> RunScheduledCronBackupAsync(CancellationToken cancellationToken = default)
        {
            var config = await _context.CloudBackupConfigs
                .AsNoTracking()
                .FirstOrDefaultAsync(c => c.Id == 1, cancellationToken);

            if (config == null || !config.IsConnected || string.IsNullOrWhiteSpace(config.EncryptedRefreshToken))
            {
                return new CloudBackupCronRunResultDto
                {
                    Executed = false,
                    Status = "Skipped",
                    Message = "Google Drive backup is not connected."
                };
            }

            if (!config.AutoBackupEnabled)
            {
                return new CloudBackupCronRunResultDto
                {
                    Executed = false,
                    Status = "Skipped",
                    Message = "Automatic cloud backup is disabled."
                };
            }

            var record = await RunBackupAsync("Cron", "CronScheduler", cancellationToken);
            return new CloudBackupCronRunResultDto
            {
                Executed = true,
                Status = record.Status,
                Message = $"Encrypted backup '{record.FileName}' uploaded to Google Drive.",
                Record = record
            };
        }

        public async Task<CloudBackupRestoreResultDto> RestoreAsync(
            int recordId,
            bool confirmOverwrite,
            int? companyId,
            string username,
            CancellationToken cancellationToken = default)
        {
            if (!confirmOverwrite)
            {
                throw new ArgumentException("Restore confirmation (confirmOverwrite = true) is required.");
            }

            await CloudOperationLock.WaitAsync(cancellationToken);
            try
            {
                var record = await _context.CloudBackupRecords
                    .AsNoTracking()
                    .FirstOrDefaultAsync(r => r.Id == recordId, cancellationToken)
                    ?? throw new KeyNotFoundException($"Cloud backup record #{recordId} was not found.");

                if (!string.Equals(record.Status, "Success", StringComparison.OrdinalIgnoreCase) ||
                    string.IsNullOrWhiteSpace(record.DriveFileId))
                {
                    throw new BusinessException(
                        "Selected cloud backup does not have an active Google Drive file available for restore.",
                        "CLOUD_BACKUP_UNAVAILABLE",
                        400);
                }

                var config = await _context.CloudBackupConfigs
                    .AsNoTracking()
                    .FirstOrDefaultAsync(c => c.Id == 1, cancellationToken);

                if (config == null || !config.IsConnected || string.IsNullOrWhiteSpace(config.EncryptedRefreshToken))
                {
                    throw new BusinessException(
                        "Google Drive backup is not connected.",
                        "CLOUD_BACKUP_NOT_CONNECTED",
                        400);
                }

                string refreshToken = _tokenProtector.Unprotect(config.EncryptedRefreshToken);
                var tokenResult = await _driveClient.RefreshAccessTokenAsync(refreshToken, cancellationToken);

                byte[] encryptedBytes = await _driveClient.DownloadFileAsync(
                    tokenResult.AccessToken,
                    record.DriveFileId,
                    cancellationToken);

                byte[] zipBytes = await _encryptionService.DecryptAsync(encryptedBytes, cancellationToken);

                string actualSha256 = Convert.ToHexStringLower(SHA256.HashData(zipBytes));
                if (!string.Equals(actualSha256, record.Sha256Hash, StringComparison.OrdinalIgnoreCase))
                {
                    throw new BusinessException(
                        $"Cloud backup integrity verification failed: SHA-256 mismatch for '{record.FileName}'.",
                        "BACKUP_HASH_MISMATCH",
                        400);
                }

                string actor = string.IsNullOrWhiteSpace(username) ? "SuperAdmin" : username.Trim();
                string restoreDisplayName = record.FileName.EndsWith(".cbk.enc", StringComparison.OrdinalIgnoreCase)
                    ? record.FileName[..^8] + ".zip"
                    : record.FileName;

                var restoreResult = await _databaseBackupService.RestoreFromBytesAsync(
                    zipBytes,
                    restoreDisplayName,
                    confirmOverwrite,
                    companyId,
                    actor);

                await RecordAuditLogAsync(
                    actor,
                    "Restore Cloud Backup",
                    record.Id,
                    new
                    {
                        record.Id,
                        record.FileName,
                        record.DriveFileId,
                        restoreResult.SafetyBackupFile,
                        Sha256Verified = true
                    },
                    CancellationToken.None);

                return new CloudBackupRestoreResultDto
                {
                    RecordId = record.Id,
                    RestoredFile = record.FileName,
                    SafetyBackupFile = restoreResult.SafetyBackupFile,
                    Sha256Verified = true
                };
            }
            finally
            {
                CloudOperationLock.Release();
            }
        }

        public async Task<CloudBackupSyncCheckDto> CheckSyncAsync(CancellationToken cancellationToken = default)
        {
            int pendingCount = _syncState.GetPendingUploads().Count;
            var config = await _context.CloudBackupConfigs
                .FirstOrDefaultAsync(c => c.Id == 1, cancellationToken);

            if (config == null || !config.IsConnected || string.IsNullOrWhiteSpace(config.EncryptedRefreshToken))
            {
                return new CloudBackupSyncCheckDto
                {
                    Status = "NotConnected",
                    IsConnected = false,
                    UpdateAvailable = false,
                    PendingUploadCount = pendingCount,
                    WorkspaceId = _syncState.WorkspaceId,
                    Message = "Google Drive backup is not connected."
                };
            }

            try
            {
                string refreshToken = _tokenProtector.Unprotect(config.EncryptedRefreshToken);
                var tokenResult = await _driveClient.RefreshAccessTokenAsync(refreshToken, cancellationToken);

                if (string.IsNullOrWhiteSpace(config.DriveFolderId))
                {
                    config.DriveFolderId = await _driveClient.EnsureBackupFolderAsync(
                        tokenResult.AccessToken,
                        GoogleDriveBackupClient.DefaultFolderName,
                        cancellationToken);
                    config.UpdatedAtUtc = DateTime.UtcNow;
                    await _context.SaveChangesAsync(cancellationToken);
                }

                var remoteFiles = await _driveClient.ListBackupFilesAsync(
                    tokenResult.AccessToken,
                    config.DriveFolderId,
                    100,
                    cancellationToken);

                var latestLocal = await _context.CloudBackupRecords
                    .AsNoTracking()
                    .Where(r => r.Status == "Success")
                    .OrderByDescending(r => r.CreatedAtUtc)
                    .ThenByDescending(r => r.Id)
                    .FirstOrDefaultAsync(cancellationToken);

                DateTime? localLastAtUtc = latestLocal?.CreatedAtUtc ?? config.LastBackupAtUtc ?? _syncState.LastCloudBackupAtUtc;

                if (remoteFiles.Count == 0)
                {
                    return new CloudBackupSyncCheckDto
                    {
                        Status = pendingCount > 0 ? "PendingUpload" : "UpToDate",
                        IsConnected = true,
                        UpdateAvailable = false,
                        PendingUploadCount = pendingCount,
                        LocalLastBackupAtUtc = localLastAtUtc,
                        WorkspaceId = _syncState.WorkspaceId,
                        Message = pendingCount > 0
                            ? $"{pendingCount} local backup(s) pending upload to Google Drive."
                            : "No encrypted backups found in Google Drive."
                    };
                }

                var latestRemote = remoteFiles[0];
                latestRemote.AppProperties.TryGetValue("backupId", out var remoteBackupId);
                latestRemote.AppProperties.TryGetValue("parentBackupId", out var remoteParentBackupId);
                latestRemote.AppProperties.TryGetValue("deviceId", out var remoteDeviceId);
                latestRemote.AppProperties.TryGetValue("workspaceId", out var remoteWorkspaceId);
                latestRemote.AppProperties.TryGetValue("schemaVersion", out var remoteSchemaVersion);
                latestRemote.AppProperties.TryGetValue("appVersion", out var remoteAppVersion);
                latestRemote.AppProperties.TryGetValue("payloadSha256", out var remoteSha256);

                DateTime? remoteTimeUtc = ParseRemoteTimestampUtc(latestRemote);

                if (string.IsNullOrWhiteSpace(remoteWorkspaceId) ||
                    !string.Equals(remoteWorkspaceId.Trim(), _syncState.WorkspaceId, StringComparison.OrdinalIgnoreCase))
                {
                    return new CloudBackupSyncCheckDto
                    {
                        Status = "WorkspaceMismatch",
                        IsConnected = true,
                        UpdateAvailable = false,
                        HasConflict = true,
                        ConflictReason = string.IsNullOrWhiteSpace(remoteWorkspaceId)
                            ? $"Latest Drive backup '{latestRemote.Name}' is missing required workspaceId metadata."
                            : $"Latest Drive backup belongs to workspace '{remoteWorkspaceId}', but this PC is configured for '{_syncState.WorkspaceId}'.",
                        PendingUploadCount = pendingCount,
                        DriveFileId = latestRemote.FileId,
                        WorkspaceId = remoteWorkspaceId,
                        FileName = latestRemote.Name,
                        SizeBytes = latestRemote.SizeBytes,
                        BackupCreatedAtUtc = remoteTimeUtc,
                        LocalLastBackupAtUtc = localLastAtUtc,
                        Message = "Workspace verification failed (missing or mismatched workspaceId). Automatic restore is blocked."
                    };
                }

                string localSchema = await ResolveCurrentSchemaVersionAsync(cancellationToken);
                if (string.IsNullOrWhiteSpace(remoteSchemaVersion))
                {
                    return new CloudBackupSyncCheckDto
                    {
                        Status = "SchemaMetadataMissing",
                        IsConnected = true,
                        UpdateAvailable = false,
                        HasConflict = true,
                        PendingUploadCount = pendingCount,
                        DriveFileId = latestRemote.FileId,
                        WorkspaceId = remoteWorkspaceId,
                        FileName = latestRemote.Name,
                        SizeBytes = latestRemote.SizeBytes,
                        BackupCreatedAtUtc = remoteTimeUtc,
                        LocalLastBackupAtUtc = localLastAtUtc,
                        Message = $"Latest Drive backup '{latestRemote.Name}' is missing required schemaVersion metadata. Automatic restore is blocked."
                    };
                }

                if (!string.Equals(localSchema, "inmemory", StringComparison.OrdinalIgnoreCase) &&
                    string.Compare(remoteSchemaVersion.Trim(), localSchema, StringComparison.Ordinal) > 0)
                {
                    return new CloudBackupSyncCheckDto
                    {
                        Status = "SchemaIncompatible",
                        IsConnected = true,
                        UpdateAvailable = false,
                        HasConflict = true,
                        PendingUploadCount = pendingCount,
                        DriveFileId = latestRemote.FileId,
                        WorkspaceId = remoteWorkspaceId,
                        SchemaVersion = remoteSchemaVersion,
                        FileName = latestRemote.Name,
                        SizeBytes = latestRemote.SizeBytes,
                        BackupCreatedAtUtc = remoteTimeUtc,
                        LocalLastBackupAtUtc = localLastAtUtc,
                        Message = $"Backup schema '{remoteSchemaVersion}' is newer than this app ('{localSchema}'). Update CheckBook first."
                    };
                }

                bool alreadyAppliedByDriveId = await _context.CloudBackupRecords
                    .AsNoTracking()
                    .AnyAsync(r => r.Status == "Success" && r.DriveFileId == latestRemote.FileId, cancellationToken);

                bool alreadyAppliedByBackupId = !string.IsNullOrWhiteSpace(remoteBackupId) &&
                    string.Equals(_syncState.LastSyncedBackupId, remoteBackupId, StringComparison.Ordinal);

                bool alreadyApplied = alreadyAppliedByDriveId || alreadyAppliedByBackupId;

                bool isNewer = !alreadyApplied &&
                    (!localLastAtUtc.HasValue ||
                     !remoteTimeUtc.HasValue ||
                     remoteTimeUtc.Value > localLastAtUtc.Value.AddSeconds(5) ||
                     (!string.IsNullOrWhiteSpace(remoteBackupId) &&
                      !string.Equals(remoteBackupId, _syncState.LastSyncedBackupId, StringComparison.Ordinal)));

                bool isFromOtherDevice = !string.IsNullOrWhiteSpace(remoteDeviceId) &&
                    !string.Equals(remoteDeviceId, _syncState.DeviceId, StringComparison.OrdinalIgnoreCase);

                bool lineageDiverged = !string.IsNullOrWhiteSpace(_syncState.LastSyncedBackupId) &&
                    !string.IsNullOrWhiteSpace(remoteParentBackupId) &&
                    !string.Equals(remoteParentBackupId, _syncState.LastSyncedBackupId, StringComparison.Ordinal);

                bool hasConflict = isNewer && (_syncState.IsDirty || pendingCount > 0) && (isFromOtherDevice || lineageDiverged);

                string status = hasConflict
                    ? "Conflict"
                    : (isNewer ? "UpdateAvailable" : (pendingCount > 0 ? "PendingUpload" : "UpToDate"));

                string? conflictReason = hasConflict
                    ? $"Local PC ({_syncState.DeviceId}) has unsynced changes while another device ({remoteDeviceId ?? "unknown"}) uploaded '{latestRemote.Name}'."
                    : null;

                return new CloudBackupSyncCheckDto
                {
                    Status = status,
                    IsConnected = true,
                    UpdateAvailable = isNewer,
                    HasConflict = hasConflict,
                    ConflictReason = conflictReason,
                    PendingUploadCount = pendingCount,
                    DriveFileId = latestRemote.FileId,
                    BackupId = remoteBackupId,
                    ParentBackupId = remoteParentBackupId,
                    SourceDeviceId = remoteDeviceId,
                    WorkspaceId = remoteWorkspaceId ?? _syncState.WorkspaceId,
                    FileName = latestRemote.Name,
                    SizeBytes = latestRemote.SizeBytes,
                    BackupCreatedAtUtc = remoteTimeUtc,
                    LocalLastBackupAtUtc = localLastAtUtc,
                    SchemaVersion = remoteSchemaVersion,
                    AppVersion = remoteAppVersion,
                    PayloadSha256 = remoteSha256,
                    Message = hasConflict
                        ? conflictReason
                        : (isNewer
                            ? $"Newer Google Drive backup '{latestRemote.Name}' is available."
                            : (pendingCount > 0
                                ? $"{pendingCount} local backup(s) pending upload."
                                : "Local database is up to date with Google Drive."))
                };
            }
            catch (BusinessException ex) when (ex.ErrorCode == "GOOGLE_DRIVE_AUTH_REVOKED" || ex.HttpStatusCode == 401)
            {
                return new CloudBackupSyncCheckDto
                {
                    Status = "AuthExpired",
                    IsConnected = true,
                    UpdateAvailable = false,
                    PendingUploadCount = pendingCount,
                    Message = SanitizeErrorMessage(ex.Message)
                };
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                bool isNetwork = ex is System.Net.Http.HttpRequestException || ex is TaskCanceledException;
                return new CloudBackupSyncCheckDto
                {
                    Status = isNetwork ? "Offline" : "Error",
                    IsConnected = true,
                    UpdateAvailable = false,
                    PendingUploadCount = pendingCount,
                    Message = isNetwork
                        ? "Google Drive is unreachable (offline). You can continue working locally."
                        : SanitizeErrorMessage(ex.Message)
                };
            }
        }

        public async Task<CloudBackupRestoreResultDto> RestoreRemoteAsync(
            string driveFileId,
            bool confirmOverwrite,
            int? companyId,
            string username,
            bool forceOverwriteConflict = false,
            CancellationToken cancellationToken = default)
        {
            if (!confirmOverwrite)
            {
                throw new ArgumentException("Restore confirmation (confirmOverwrite = true) is required.");
            }
            if (string.IsNullOrWhiteSpace(driveFileId))
            {
                throw new ArgumentException("Google Drive file ID is required.", nameof(driveFileId));
            }

            string trimmedFileId = driveFileId.Trim();
            await CloudOperationLock.WaitAsync(cancellationToken);
            try
            {
                var config = await _context.CloudBackupConfigs
                    .AsNoTracking()
                    .FirstOrDefaultAsync(c => c.Id == 1, cancellationToken);

                if (config == null || !config.IsConnected || string.IsNullOrWhiteSpace(config.EncryptedRefreshToken))
                {
                    throw new BusinessException(
                        "Google Drive backup is not connected.",
                        "CLOUD_BACKUP_NOT_CONNECTED",
                        400);
                }

                if (string.IsNullOrWhiteSpace(config.DriveFolderId))
                {
                    throw new BusinessException(
                        "Google Drive backup folder ID is not persisted. Run sync check first.",
                        "GOOGLE_DRIVE_FOLDER_MISSING",
                        400);
                }

                if ((_syncState.IsDirty || _syncState.GetPendingUploads().Count > 0) && !forceOverwriteConflict)
                {
                    throw new BusinessException(
                        "Local database has unsynced changes or pending offline backups. Upload/back up first or explicitly confirm conflict overwrite.",
                        "SYNC_CONFLICT_DETECTED",
                        409);
                }

                string refreshToken = _tokenProtector.Unprotect(config.EncryptedRefreshToken);
                var tokenResult = await _driveClient.RefreshAccessTokenAsync(refreshToken, cancellationToken);

                // Fail-closed folder validation: never bypass Drive folder listing!
                var remoteFiles = await _driveClient.ListBackupFilesAsync(
                    tokenResult.AccessToken,
                    config.DriveFolderId,
                    100,
                    cancellationToken);

                var matchedRemote = remoteFiles.FirstOrDefault(f =>
                    string.Equals(f.FileId, trimmedFileId, StringComparison.Ordinal));

                if (matchedRemote == null)
                {
                    throw new BusinessException(
                        "Requested backup file was not found inside the verified CheckBook Google Drive backup folder.",
                        "BACKUP_OUTSIDE_FOLDER",
                        400);
                }

                if (!matchedRemote.AppProperties.TryGetValue("workspaceId", out var remoteWorkspaceId) ||
                    string.IsNullOrWhiteSpace(remoteWorkspaceId))
                {
                    throw new BusinessException(
                        $"Remote backup '{matchedRemote.Name}' is missing required workspaceId metadata. Refusing unverified restore.",
                        "WORKSPACE_METADATA_MISSING",
                        400);
                }

                if (!string.Equals(remoteWorkspaceId.Trim(), _syncState.WorkspaceId, StringComparison.OrdinalIgnoreCase))
                {
                    throw new BusinessException(
                        $"Workspace mismatch: backup belongs to '{remoteWorkspaceId}', expected '{_syncState.WorkspaceId}'.",
                        "WORKSPACE_MISMATCH",
                        400);
                }

                if (!matchedRemote.AppProperties.TryGetValue("schemaVersion", out var remoteSchema) ||
                    string.IsNullOrWhiteSpace(remoteSchema))
                {
                    throw new BusinessException(
                        $"Remote backup '{matchedRemote.Name}' is missing required schemaVersion metadata. Refusing unverified restore.",
                        "SCHEMA_METADATA_MISSING",
                        400);
                }

                string localSchema = await ResolveCurrentSchemaVersionAsync(cancellationToken);
                if (!string.Equals(localSchema, "inmemory", StringComparison.OrdinalIgnoreCase) &&
                    string.Compare(remoteSchema.Trim(), localSchema, StringComparison.Ordinal) > 0)
                {
                    throw new BusinessException(
                        $"Backup schema '{remoteSchema}' is newer than this app's schema '{localSchema}'. Update CheckBook first.",
                        "SCHEMA_VERSION_INCOMPATIBLE",
                        409);
                }

                if (!matchedRemote.AppProperties.TryGetValue("payloadSha256", out var expectedSha256) ||
                    string.IsNullOrWhiteSpace(expectedSha256))
                {
                    throw new BusinessException(
                        $"Remote backup '{matchedRemote.Name}' is missing required integrity metadata (payloadSha256). Refusing unverified restore.",
                        "BACKUP_HASH_MISSING",
                        400);
                }

                byte[] encryptedBytes = await _driveClient.DownloadFileAsync(
                    tokenResult.AccessToken,
                    trimmedFileId,
                    cancellationToken);

                byte[] zipBytes = await _encryptionService.DecryptAsync(encryptedBytes, cancellationToken);
                string actualSha256 = Convert.ToHexStringLower(SHA256.HashData(zipBytes));

                if (!string.Equals(actualSha256, expectedSha256.Trim(), StringComparison.OrdinalIgnoreCase))
                {
                    throw new BusinessException(
                        $"Remote backup integrity check failed: SHA-256 mismatch for '{matchedRemote.Name}'.",
                        "BACKUP_HASH_MISMATCH",
                        400);
                }
                const bool hasExpectedSha256 = true;

                // Snapshot THIS PC's local OAuth config so restoring another PC's DB never breaks this PC's Google Drive token.
                var localOAuthSnapshot = new LocalOAuthSnapshot(
                    config.IsConnected,
                    config.Provider,
                    config.GoogleAccountEmail,
                    config.DriveFolderId,
                    config.EncryptedRefreshToken,
                    config.AutoBackupEnabled,
                    config.DailyRetention,
                    config.WeeklyRetention,
                    config.MonthlyRetention);

                string actor = string.IsNullOrWhiteSpace(username) ? "SuperAdmin" : username.Trim();
                string fileName = matchedRemote.Name;
                string restoreDisplayName = fileName.EndsWith(".cbk.enc", StringComparison.OrdinalIgnoreCase)
                    ? fileName[..^8] + ".zip"
                    : fileName;

                var restoreResult = await _databaseBackupService.RestoreFromBytesAsync(
                    zipBytes,
                    restoreDisplayName,
                    confirmOverwrite,
                    companyId,
                    actor);

                DateTime syncedAtUtc = ParseRemoteTimestampUtc(matchedRemote) ?? DateTime.UtcNow;
                string resolvedBackupId = matchedRemote.AppProperties.TryGetValue("backupId", out var bid) && !string.IsNullOrWhiteSpace(bid)
                    ? bid
                    : trimmedFileId;
                int recordedId = 0;

                try
                {
                    _context.ChangeTracker.Clear();

                    // Re-apply THIS PC's local OAuth credentials
                    var restoredConfig = await _context.CloudBackupConfigs
                        .FirstOrDefaultAsync(c => c.Id == 1, CancellationToken.None);
                    if (restoredConfig == null)
                    {
                        restoredConfig = new CloudBackupConfig { Id = 1 };
                        _context.CloudBackupConfigs.Add(restoredConfig);
                    }

                    restoredConfig.IsConnected = localOAuthSnapshot.IsConnected;
                    restoredConfig.Provider = localOAuthSnapshot.Provider;
                    restoredConfig.GoogleAccountEmail = localOAuthSnapshot.GoogleAccountEmail;
                    restoredConfig.DriveFolderId = localOAuthSnapshot.DriveFolderId;
                    restoredConfig.EncryptedRefreshToken = localOAuthSnapshot.EncryptedRefreshToken;
                    restoredConfig.AutoBackupEnabled = localOAuthSnapshot.AutoBackupEnabled;
                    restoredConfig.DailyRetention = localOAuthSnapshot.DailyRetention;
                    restoredConfig.WeeklyRetention = localOAuthSnapshot.WeeklyRetention;
                    restoredConfig.MonthlyRetention = localOAuthSnapshot.MonthlyRetention;
                    restoredConfig.LastBackupAtUtc = syncedAtUtc;
                    restoredConfig.LastRunStatus = "Success";
                    restoredConfig.LastErrorMessage = null;
                    restoredConfig.UpdatedAtUtc = DateTime.UtcNow;
                    restoredConfig.UpdatedBy = actor;

                    var existingRecord = await _context.CloudBackupRecords
                        .FirstOrDefaultAsync(r => r.DriveFileId == trimmedFileId, CancellationToken.None);

                    if (existingRecord == null)
                    {
                        existingRecord = new CloudBackupRecord
                        {
                            FileName = fileName,
                            DriveFileId = trimmedFileId,
                            Sha256Hash = actualSha256,
                            EncryptedSizeBytes = encryptedBytes.LongLength,
                            RetentionTier = "Daily",
                            Status = "Success",
                            TriggeredBy = "StartupSync",
                            CreatedAtUtc = syncedAtUtc
                        };
                        _context.CloudBackupRecords.Add(existingRecord);
                    }
                    else
                    {
                        existingRecord.Status = "Success";
                        existingRecord.Sha256Hash = actualSha256;
                        existingRecord.EncryptedSizeBytes = encryptedBytes.LongLength;
                    }

                    await _context.SaveChangesAsync(CancellationToken.None);
                    recordedId = existingRecord.Id;
                }
                catch (Exception ex)
                {
                    _logger.LogWarning(ex, "Remote restore succeeded, but post-restore local OAuth/record update had an error.");
                }

                _syncState.RecordSuccessfulRestore(resolvedBackupId, trimmedFileId, syncedAtUtc);

                await RecordAuditLogAsync(
                    actor,
                    "Restore Remote Cloud Backup",
                    recordedId,
                    new
                    {
                        DriveFileId = trimmedFileId,
                        BackupId = resolvedBackupId,
                        FileName = fileName,
                        restoreResult.SafetyBackupFile,
                        Sha256Verified = hasExpectedSha256,
                        ForceOverwriteConflict = forceOverwriteConflict,
                        LocalOAuthPreserved = true
                    },
                    CancellationToken.None);

                return new CloudBackupRestoreResultDto
                {
                    RecordId = recordedId,
                    RestoredFile = fileName,
                    SafetyBackupFile = restoreResult.SafetyBackupFile,
                    Sha256Verified = hasExpectedSha256
                };
            }
            finally
            {
                CloudOperationLock.Release();
            }
        }

        public async Task<CloudBackupShutdownResultDto> RunShutdownBackupAsync(
            string username,
            CancellationToken cancellationToken = default)
        {
            string actor = string.IsNullOrWhiteSpace(username) ? "SuperAdmin" : username.Trim();
            await CloudOperationLock.WaitAsync(cancellationToken);
            try
            {
                var config = await _context.CloudBackupConfigs.FirstOrDefaultAsync(c => c.Id == 1, cancellationToken);
                if (config == null || !config.IsConnected || string.IsNullOrWhiteSpace(config.EncryptedRefreshToken))
                {
                    var localSafety = await _databaseBackupService.CreateBackupAsync(null, actor);
                    if (!_encryptionService.IsKeyConfigured())
                    {
                        return new CloudBackupShutdownResultDto
                        {
                            Status = "LocalOnly",
                            UploadedToCloud = false,
                            QueuedOffline = false,
                            FileName = localSafety.FileName,
                            LocalBackupPath = localSafety.RelativePath,
                            PendingUploadCount = _syncState.GetPendingUploads().Count,
                            Message = $"Google Drive disconnected and no encryption key configured. Local backup '{localSafety.FileName}' saved."
                        };
                    }

                    DateTime disconnNowUtc = DateTime.UtcNow;
                    DateTime disconnIst = TimeZoneInfo.ConvertTimeFromUtc(disconnNowUtc, DatabaseBackupService.ResolveIstTimeZone());
                    string disconnCloudName = $"CheckBook_{disconnIst:yyyy-MM-dd_HHmmss}.cbk.enc";
                    string disconnBackupId = Guid.NewGuid().ToString("N");
                    var (disconnZipBytes, _, _) = await _databaseBackupService.GetBackupFileAsync(localSafety.FileName);
                    string disconnSha = Convert.ToHexStringLower(SHA256.HashData(disconnZipBytes));
                    byte[] disconnEncBytes = await _encryptionService.EncryptAsync(disconnZipBytes, cancellationToken);
                    string disconnSchema = await ResolveCurrentSchemaVersionAsync(cancellationToken);
                    var disconnProps = BuildBackupAppProperties(disconnBackupId, _syncState.LastSyncedBackupId, disconnNowUtc, disconnSha, disconnSchema);

                    string disconnSpool = await WriteSpoolFileAtomicallyAsync(
                        _syncState.PendingUploadsDirectory,
                        $"{disconnBackupId}_{disconnCloudName}",
                        disconnEncBytes,
                        CancellationToken.None);

                    _syncState.EnqueuePendingUpload(new PendingCloudUploadItem
                    {
                        BackupId = disconnBackupId,
                        ParentBackupId = _syncState.LastSyncedBackupId,
                        FileName = disconnCloudName,
                        LocalEncryptedPath = disconnSpool,
                        Sha256Hash = disconnSha,
                        EncryptedSizeBytes = disconnEncBytes.LongLength,
                        RetentionTier = DetermineRetentionTier(disconnIst),
                        TriggeredBy = "ShutdownDisconnected",
                        CreatedAtUtc = disconnNowUtc,
                        QueuedAtUtc = DateTime.UtcNow,
                        AppProperties = disconnProps
                    });

                    return new CloudBackupShutdownResultDto
                    {
                        Status = "QueuedOffline",
                        UploadedToCloud = false,
                        QueuedOffline = true,
                        BackupId = disconnBackupId,
                        FileName = disconnCloudName,
                        LocalBackupPath = disconnSpool,
                        PendingUploadCount = _syncState.GetPendingUploads().Count,
                        Message = $"Google Drive disconnected. Encrypted backup '{disconnCloudName}' saved and queued for automatic upload once connected."
                    };
                }

                long capturedChangeVersion = _syncState.ChangeVersion;
                DateTime nowUtc = DateTime.UtcNow;
                DateTime istNow = TimeZoneInfo.ConvertTimeFromUtc(nowUtc, DatabaseBackupService.ResolveIstTimeZone());
                string cloudFileName = $"CheckBook_{istNow:yyyy-MM-dd_HHmmss}.cbk.enc";
                string backupId = Guid.NewGuid().ToString("N");
                string? parentBackupId = _syncState.LastSyncedBackupId;
                string retentionTier = DetermineRetentionTier(istNow);

                var localBackup = await _databaseBackupService.CreateBackupAsync(null, actor);
                var (zipBytes, _, _) = await _databaseBackupService.GetBackupFileAsync(localBackup.FileName);
                string sha256Hex = Convert.ToHexStringLower(SHA256.HashData(zipBytes));
                byte[] encryptedBytes = await _encryptionService.EncryptAsync(zipBytes, cancellationToken);
                string schemaVersion = await ResolveCurrentSchemaVersionAsync(cancellationToken);
                    var appProps = BuildBackupAppProperties(backupId, parentBackupId, nowUtc, sha256Hex, schemaVersion);

                try
                {
                    string refreshToken = _tokenProtector.Unprotect(config.EncryptedRefreshToken);
                    var tokenResult = await _driveClient.RefreshAccessTokenAsync(refreshToken, cancellationToken);
                    string folderId = string.IsNullOrWhiteSpace(config.DriveFolderId)
                        ? await _driveClient.EnsureBackupFolderAsync(tokenResult.AccessToken, GoogleDriveBackupClient.DefaultFolderName, cancellationToken)
                        : config.DriveFolderId;
                    config.DriveFolderId = folderId;

                    var uploadResult = await _driveClient.UploadEncryptedFileAsync(
                        tokenResult.AccessToken,
                        folderId,
                        cloudFileName,
                        encryptedBytes,
                        cancellationToken,
                        appProps);

                    var record = new CloudBackupRecord
                    {
                        FileName = cloudFileName,
                        DriveFileId = uploadResult.FileId,
                        Sha256Hash = sha256Hex,
                        EncryptedSizeBytes = encryptedBytes.LongLength,
                        RetentionTier = retentionTier,
                        Status = "Success",
                        TriggeredBy = "Shutdown",
                        CreatedAtUtc = nowUtc
                    };
                    _context.CloudBackupRecords.Add(record);
                    config.LastBackupAtUtc = nowUtc;
                    config.LastRunStatus = "Success";
                    config.LastErrorMessage = null;
                    config.ConsecutiveFailures = 0;
                    config.UpdatedAtUtc = nowUtc;
                    config.UpdatedBy = actor;
                    await _context.SaveChangesAsync(cancellationToken);

                    _syncState.RecordSuccessfulBackup(backupId, uploadResult.FileId, nowUtc, capturedChangeVersion);

                    return new CloudBackupShutdownResultDto
                    {
                        Status = "Uploaded",
                        UploadedToCloud = true,
                        QueuedOffline = false,
                        BackupId = backupId,
                        FileName = cloudFileName,
                        PendingUploadCount = _syncState.GetPendingUploads().Count,
                        Message = $"Verified shutdown backup '{cloudFileName}' uploaded to Google Drive."
                    };
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    string spoolPath = await WriteSpoolFileAtomicallyAsync(
                        _syncState.PendingUploadsDirectory,
                        $"{backupId}_{cloudFileName}",
                        encryptedBytes,
                        CancellationToken.None);

                    _syncState.EnqueuePendingUpload(new PendingCloudUploadItem
                    {
                        BackupId = backupId,
                        ParentBackupId = parentBackupId,
                        FileName = cloudFileName,
                        LocalEncryptedPath = spoolPath,
                        Sha256Hash = sha256Hex,
                        EncryptedSizeBytes = encryptedBytes.LongLength,
                        RetentionTier = retentionTier,
                        TriggeredBy = "Shutdown",
                        CreatedAtUtc = nowUtc,
                        QueuedAtUtc = DateTime.UtcNow,
                        AppProperties = appProps
                    });

                    _logger.LogWarning(ex, "Shutdown cloud upload failed; preserved encrypted backup in local pending queue: {SpoolPath}", spoolPath);

                    return new CloudBackupShutdownResultDto
                    {
                        Status = "QueuedOffline",
                        UploadedToCloud = false,
                        QueuedOffline = true,
                        BackupId = backupId,
                        FileName = cloudFileName,
                        LocalBackupPath = spoolPath,
                        PendingUploadCount = _syncState.GetPendingUploads().Count,
                        Message = "Google Drive unavailable. Verified encrypted backup saved locally and queued for automatic upload on next startup."
                    };
                }
            }
            finally
            {
                CloudOperationLock.Release();
            }
        }

        public async Task<int> ProcessPendingUploadsAsync(string username, CancellationToken cancellationToken = default)
        {
            var pending = _syncState.GetPendingUploads();
            if (pending.Count == 0)
            {
                return 0;
            }

            string actor = string.IsNullOrWhiteSpace(username) ? "PendingUploader" : username.Trim();
            int uploadedCount = 0;

            await CloudOperationLock.WaitAsync(cancellationToken);
            try
            {
                var config = await _context.CloudBackupConfigs.FirstOrDefaultAsync(c => c.Id == 1, cancellationToken);
                if (config == null || !config.IsConnected || string.IsNullOrWhiteSpace(config.EncryptedRefreshToken))
                {
                    return 0;
                }

                string refreshToken = _tokenProtector.Unprotect(config.EncryptedRefreshToken);
                var tokenResult = await _driveClient.RefreshAccessTokenAsync(refreshToken, cancellationToken);
                string folderId = string.IsNullOrWhiteSpace(config.DriveFolderId)
                    ? await _driveClient.EnsureBackupFolderAsync(tokenResult.AccessToken, GoogleDriveBackupClient.DefaultFolderName, cancellationToken)
                    : config.DriveFolderId;
                config.DriveFolderId = folderId;

                foreach (var item in _syncState.GetPendingUploads())
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    if (!File.Exists(item.LocalEncryptedPath))
                    {
                        _logger.LogError(
                            "Pending offline backup file missing on disk: {Path} (BackupId={BackupId}). Retaining queue alert for operator review.",
                            item.LocalEncryptedPath,
                            item.BackupId);
                        throw new FileNotFoundException(
                            $"Pending cloud backup file '{item.FileName}' is missing from local spool.",
                            item.LocalEncryptedPath);
                    }

                    byte[] encryptedBytes = await File.ReadAllBytesAsync(item.LocalEncryptedPath, cancellationToken);
                    var uploadResult = await _driveClient.UploadEncryptedFileAsync(
                        tokenResult.AccessToken,
                        folderId,
                        item.FileName,
                        encryptedBytes,
                        cancellationToken,
                        item.AppProperties);

                    _context.CloudBackupRecords.Add(new CloudBackupRecord
                    {
                        FileName = item.FileName,
                        DriveFileId = uploadResult.FileId,
                        Sha256Hash = item.Sha256Hash,
                        EncryptedSizeBytes = encryptedBytes.LongLength,
                        RetentionTier = item.RetentionTier,
                        Status = "Success",
                        TriggeredBy = "PendingRetry",
                        CreatedAtUtc = item.CreatedAtUtc
                    });
                    config.LastBackupAtUtc = item.CreatedAtUtc;
                    config.LastRunStatus = "Success";
                    config.LastErrorMessage = null;
                    config.UpdatedAtUtc = DateTime.UtcNow;
                    config.UpdatedBy = actor;
                    await _context.SaveChangesAsync(cancellationToken);

                    _syncState.RecordSuccessfulBackup(item.BackupId, uploadResult.FileId, item.CreatedAtUtc, _syncState.ChangeVersion);
                    _syncState.RemovePendingUpload(item.BackupId);
                    try { File.Delete(item.LocalEncryptedPath); } catch { }
                    uploadedCount++;
                }

                return uploadedCount;
            }
            finally
            {
                CloudOperationLock.Release();
            }
        }

        public Task<WorkspaceKeyStatusDto> GetWorkspaceKeyStatusAsync(CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();
            bool configured = _encryptionService.IsKeyConfigured();
            return Task.FromResult(new WorkspaceKeyStatusDto
            {
                IsConfigured = configured,
                WorkspaceId = _syncState.WorkspaceId,
                DeviceId = _syncState.DeviceId,
                Message = configured
                    ? "Workspace backup encryption key is configured on this PC."
                    : "Workspace backup encryption key is not configured yet."
            });
        }

        public async Task<WorkspaceKeyStatusDto> ProvisionWorkspaceKeyAsync(
            WorkspaceKeyProvisionRequestDto request,
            string username,
            CancellationToken cancellationToken = default)
        {
            ArgumentNullException.ThrowIfNull(request);
            cancellationToken.ThrowIfCancellationRequested();

            string keyBase64;
            bool generated = false;

            if (request.GenerateNew)
            {
                bool hasExistingKey = _encryptionService.IsKeyConfigured();
                bool hasCloudHistory = await _context.CloudBackupRecords
                    .AsNoTracking()
                    .AnyAsync(r => r.Status == "Success", cancellationToken);

                if ((hasExistingKey || hasCloudHistory) && !request.ForceRotateExistingKey)
                {
                    throw new BusinessException(
                        "An encryption key or existing cloud backup history already exists. Generating a new key would prevent decrypting older backups. Import the existing key or explicitly confirm key rotation.",
                        "WORKSPACE_KEY_ROTATION_BLOCKED",
                        409);
                }

                byte[] randomKey = new byte[32];
                RandomNumberGenerator.Fill(randomKey);
                keyBase64 = Convert.ToBase64String(randomKey);
                CryptographicOperations.ZeroMemory(randomKey);
                generated = true;
            }
            else
            {
                if (string.IsNullOrWhiteSpace(request.RecoveryKeyBase64))
                {
                    throw new BusinessException("Recovery key is required.", "WORKSPACE_KEY_MISSING", 400);
                }

                byte[] decoded;
                try
                {
                    decoded = Convert.FromBase64String(request.RecoveryKeyBase64.Trim());
                }
                catch (FormatException ex)
                {
                    throw new BusinessException("Workspace recovery key must be valid Base64.", ex, "WORKSPACE_KEY_INVALID", 400);
                }

                if (decoded.Length != 32)
                {
                    CryptographicOperations.ZeroMemory(decoded);
                    throw new BusinessException("Workspace recovery key must decode to exactly 32 bytes (256 bits).", "WORKSPACE_KEY_INVALID", 400);
                }

                CryptographicOperations.ZeroMemory(decoded);
                keyBase64 = request.RecoveryKeyBase64.Trim();
            }

            string workspaceId = LocalBackupSyncStateService.ComputeWorkspaceIdFromKey(keyBase64);
            _syncState.SaveProtectedWorkspaceKey(keyBase64, workspaceId);

            await RecordAuditLogAsync(
                string.IsNullOrWhiteSpace(username) ? "SuperAdmin" : username.Trim(),
                generated ? "Generate Workspace Recovery Key" : "Import Workspace Recovery Key",
                1,
                new { WorkspaceId = workspaceId, DeviceId = _syncState.DeviceId },
                cancellationToken);

            return new WorkspaceKeyStatusDto
            {
                IsConfigured = _encryptionService.IsKeyConfigured(),
                WorkspaceId = workspaceId,
                DeviceId = _syncState.DeviceId,
                GeneratedRecoveryKeyBase64 = generated ? keyBase64 : null,
                Message = generated
                    ? "New Workspace Recovery Key generated and secured locally with DPAPI. Save a copy to configure your second PC."
                    : "Workspace Recovery Key imported and secured locally with DPAPI."
            };
        }

        private async Task<string> ResolveCurrentSchemaVersionAsync(CancellationToken cancellationToken)
        {
            try
            {
                if (!_context.Database.IsRelational())
                {
                    return "inmemory";
                }
                var applied = await _context.Database.GetAppliedMigrationsAsync(cancellationToken);
                return applied.LastOrDefault() ?? "none";
            }
            catch
            {
                return "unknown";
            }
        }

        private Dictionary<string, string> BuildBackupAppProperties(
            string backupId,
            string? parentBackupId,
            DateTime createdAtUtc,
            string payloadSha256,
            string schemaVersion)
        {
            var props = new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["backupId"] = backupId,
                ["workspaceId"] = _syncState.WorkspaceId,
                ["deviceId"] = _syncState.DeviceId,
                ["backupCreatedAtUtc"] = createdAtUtc.ToString("O", CultureInfo.InvariantCulture),
                ["schemaVersion"] = schemaVersion,
                ["appVersion"] = "1.6.12",
                ["payloadSha256"] = payloadSha256
            };

            if (!string.IsNullOrWhiteSpace(parentBackupId))
            {
                props["parentBackupId"] = parentBackupId;
            }

            return props;
        }

        private static async Task<string> WriteSpoolFileAtomicallyAsync(
            string directory,
            string fileName,
            byte[] encryptedBytes,
            CancellationToken cancellationToken)
        {
            Directory.CreateDirectory(directory);
            string finalPath = Path.Combine(directory, fileName);
            string tempPath = $"{finalPath}.tmp.{Guid.NewGuid():N}";
            await using (var fs = new FileStream(tempPath, FileMode.CreateNew, FileAccess.Write, FileShare.None, 81920, useAsync: true))
            {
                await fs.WriteAsync(encryptedBytes, cancellationToken);
                await fs.FlushAsync(cancellationToken);
                fs.Flush(flushToDisk: true);
            }
            var info = new FileInfo(tempPath);
            if (!info.Exists || info.Length != encryptedBytes.LongLength)
            {
                throw new IOException($"Spool file verification failed for '{fileName}'.");
            }
            File.Move(tempPath, finalPath, overwrite: true);
            return finalPath;
        }

        private static DateTime? ParseRemoteTimestampUtc(DriveFileInfoDto file)
        {
            if (file.AppProperties.TryGetValue("backupCreatedAtUtc", out var raw) &&
                DateTimeOffset.TryParse(raw, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out var parsed))
            {
                return parsed.UtcDateTime;
            }
            return file.CreatedTimeUtc ?? file.ModifiedTimeUtc;
        }

        private sealed record LocalOAuthSnapshot(
            bool IsConnected,
            string Provider,
            string? GoogleAccountEmail,
            string? DriveFolderId,
            string? EncryptedRefreshToken,
            bool AutoBackupEnabled,
            int DailyRetention,
            int WeeklyRetention,
            int MonthlyRetention);

        /// <summary>
        /// Pure GFS retention selector: keeps newest DailyRetention backups, 1 backup per ISO week
        /// for the latest WeeklyRetention weeks, and 1 backup per YYYY-MM for the latest MonthlyRetention months.
        /// Returns older successful records eligible for Drive deletion and pruning.
        /// </summary>
        public static List<CloudBackupRecord> SelectFilesToPrune(
            IEnumerable<CloudBackupRecord> records,
            int dailyRetention = 7,
            int weeklyRetention = 4,
            int monthlyRetention = 12)
        {
            ArgumentNullException.ThrowIfNull(records);

            var ordered = records
                .Where(r => string.Equals(r.Status, "Success", StringComparison.OrdinalIgnoreCase))
                .OrderByDescending(r => r.CreatedAtUtc)
                .ThenByDescending(r => r.Id)
                .ToList();

            if (ordered.Count == 0)
            {
                return new List<CloudBackupRecord>();
            }

            var keep = new HashSet<CloudBackupRecord>(ReferenceEqualityComparer.Instance);

            int dailyCount = Math.Max(0, dailyRetention);
            foreach (var item in ordered.Take(dailyCount))
            {
                keep.Add(item);
            }

            int weeklyCount = Math.Max(0, weeklyRetention);
            if (weeklyCount > 0)
            {
                var weeklyReps = ordered
                    .GroupBy(r => (Year: ISOWeek.GetYear(r.CreatedAtUtc), Week: ISOWeek.GetWeekOfYear(r.CreatedAtUtc)))
                    .OrderByDescending(g => g.Key.Year)
                    .ThenByDescending(g => g.Key.Week)
                    .Take(weeklyCount)
                    .Select(g => g.First());

                foreach (var item in weeklyReps)
                {
                    keep.Add(item);
                }
            }

            int monthlyCount = Math.Max(0, monthlyRetention);
            if (monthlyCount > 0)
            {
                var monthlyReps = ordered
                    .GroupBy(r => (Year: r.CreatedAtUtc.Year, Month: r.CreatedAtUtc.Month))
                    .OrderByDescending(g => g.Key.Year)
                    .ThenByDescending(g => g.Key.Month)
                    .Take(monthlyCount)
                    .Select(g => g.First());

                foreach (var item in monthlyReps)
                {
                    keep.Add(item);
                }
            }

            return ordered
                .Where(r => !keep.Contains(r))
                .OrderBy(r => r.CreatedAtUtc)
                .ThenBy(r => r.Id)
                .ToList();
        }

        private async Task<CloudBackupRecordDto> ExecuteCloudUploadCoreAsync(
            Func<Task<string>> resolveLocalBackupFileNameAsync,
            string triggeredBy,
            string actor,
            CancellationToken cancellationToken)
        {
            await CloudOperationLock.WaitAsync(cancellationToken);
            try
            {
                var config = await _context.CloudBackupConfigs.FirstOrDefaultAsync(c => c.Id == 1, cancellationToken);
                if (config == null || !config.IsConnected || string.IsNullOrWhiteSpace(config.EncryptedRefreshToken))
                {
                    throw new BusinessException(
                        "Google Drive backup is not connected.",
                        "CLOUD_BACKUP_NOT_CONNECTED",
                        400);
                }

                long capturedChangeVersion = _syncState.ChangeVersion;
                string backupId = Guid.NewGuid().ToString("N");
                string? parentBackupId = _syncState.LastSyncedBackupId;
                DateTime nowUtc = DateTime.UtcNow;
                DateTime istNow = TimeZoneInfo.ConvertTimeFromUtc(nowUtc, DatabaseBackupService.ResolveIstTimeZone());
                string cloudFileName = $"CheckBook_{istNow:yyyy-MM-dd_HHmmss}.cbk.enc";
                string retentionTier = DetermineRetentionTier(istNow);
                string normalizedTrigger = string.IsNullOrWhiteSpace(triggeredBy) ? "Manual" : triggeredBy.Trim();
                string sha256Hex = string.Empty;
                long encryptedSizeBytes = 0;

                try
                {
                    string localFileName = await resolveLocalBackupFileNameAsync();
                    var (zipBytes, _, _) = await _databaseBackupService.GetBackupFileAsync(localFileName);
                    sha256Hex = Convert.ToHexStringLower(SHA256.HashData(zipBytes));

                    byte[] encryptedBytes = await _encryptionService.EncryptAsync(zipBytes, cancellationToken);
                    encryptedSizeBytes = encryptedBytes.LongLength;
                    string schemaVersion = await ResolveCurrentSchemaVersionAsync(cancellationToken);
                    var appProps = BuildBackupAppProperties(backupId, parentBackupId, nowUtc, sha256Hex, schemaVersion);

                    string refreshToken = _tokenProtector.Unprotect(config.EncryptedRefreshToken);
                    var tokenResult = await _driveClient.RefreshAccessTokenAsync(refreshToken, cancellationToken);

                    if (!string.IsNullOrWhiteSpace(tokenResult.RefreshToken))
                    {
                        config.EncryptedRefreshToken = _tokenProtector.Protect(tokenResult.RefreshToken);
                    }

                    string folderId = string.IsNullOrWhiteSpace(config.DriveFolderId)
                        ? await _driveClient.EnsureBackupFolderAsync(
                            tokenResult.AccessToken,
                            GoogleDriveBackupClient.DefaultFolderName,
                            cancellationToken)
                        : config.DriveFolderId;
                    config.DriveFolderId = folderId;

                    DriveUploadResultDto uploadResult;
                    try
                    {
                        uploadResult = await _driveClient.UploadEncryptedFileAsync(
                            tokenResult.AccessToken,
                            folderId,
                            cloudFileName,
                            encryptedBytes,
                            cancellationToken,
                            appProps);
                    }
                    catch (BusinessException ex) when (ex.ErrorCode == "GOOGLE_DRIVE_API_ERROR" && ex.HttpStatusCode == 404)
                    {
                        // If the stored Drive folder was manually removed, re-ensure folder and retry upload once.
                        string refreshedFolderId = await _driveClient.EnsureBackupFolderAsync(
                            tokenResult.AccessToken,
                            GoogleDriveBackupClient.DefaultFolderName,
                            cancellationToken);
                        if (string.Equals(refreshedFolderId, folderId, StringComparison.Ordinal))
                        {
                            throw;
                        }

                        config.DriveFolderId = refreshedFolderId;
                        uploadResult = await _driveClient.UploadEncryptedFileAsync(
                            tokenResult.AccessToken,
                            refreshedFolderId,
                            cloudFileName,
                            encryptedBytes,
                            cancellationToken,
                            appProps);
                    }

                    var record = new CloudBackupRecord
                    {
                        FileName = cloudFileName,
                        DriveFileId = uploadResult.FileId,
                        Sha256Hash = sha256Hex,
                        EncryptedSizeBytes = encryptedSizeBytes,
                        RetentionTier = retentionTier,
                        Status = "Success",
                        TriggeredBy = normalizedTrigger,
                        CreatedAtUtc = nowUtc
                    };
                    _context.CloudBackupRecords.Add(record);

                    config.LastBackupAtUtc = nowUtc;
                    config.LastRunStatus = "Success";
                    config.LastErrorMessage = null;
                    config.ConsecutiveFailures = 0;
                    config.UpdatedAtUtc = nowUtc;
                    config.UpdatedBy = actor;

                    await _context.SaveChangesAsync(cancellationToken);
                    _syncState.RecordSuccessfulBackup(backupId, uploadResult.FileId, nowUtc, capturedChangeVersion);

                    await RecordAuditLogAsync(
                        actor,
                        "Cloud Backup Uploaded",
                        record.Id,
                        new
                        {
                            record.FileName,
                            record.DriveFileId,
                            record.Sha256Hash,
                            record.EncryptedSizeBytes,
                            record.RetentionTier,
                            record.TriggeredBy
                        },
                        cancellationToken);

                    await ApplyGfsPruningAsync(tokenResult.AccessToken, config, cancellationToken);

                    return MapRecordToDto(record);
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    string sanitizedError = SanitizeErrorMessage(ex.Message);

                    foreach (var pendingRecord in _context.ChangeTracker.Entries<CloudBackupRecord>()
                        .Where(e => e.State == EntityState.Added)
                        .ToList())
                    {
                        pendingRecord.State = EntityState.Detached;
                    }

                    config.LastRunStatus = "Failed";
                    config.ConsecutiveFailures += 1;
                    config.LastErrorMessage = sanitizedError;
                    config.UpdatedAtUtc = DateTime.UtcNow;
                    config.UpdatedBy = actor;

                    var failedRecord = new CloudBackupRecord
                    {
                        FileName = cloudFileName,
                        DriveFileId = null,
                        Sha256Hash = sha256Hex,
                        EncryptedSizeBytes = encryptedSizeBytes,
                        RetentionTier = retentionTier,
                        Status = "Failed",
                        ErrorMessage = sanitizedError,
                        TriggeredBy = normalizedTrigger,
                        CreatedAtUtc = DateTime.UtcNow
                    };
                    _context.CloudBackupRecords.Add(failedRecord);

                    await _context.SaveChangesAsync(CancellationToken.None);

                    await RecordAuditLogAsync(
                        actor,
                        "Cloud Backup Failed",
                        failedRecord.Id,
                        new
                        {
                            failedRecord.FileName,
                            failedRecord.TriggeredBy,
                            config.ConsecutiveFailures,
                            Error = sanitizedError
                        },
                        CancellationToken.None);

                    throw;
                }
            }
            finally
            {
                CloudOperationLock.Release();
            }
        }

        private async Task ApplyGfsPruningAsync(
            string accessToken,
            CloudBackupConfig config,
            CancellationToken cancellationToken)
        {
            var activeRecords = await _context.CloudBackupRecords
                .Where(r => r.Status == "Success")
                .ToListAsync(cancellationToken);

            var toPrune = SelectFilesToPrune(
                activeRecords,
                config.DailyRetention,
                config.WeeklyRetention,
                config.MonthlyRetention);

            if (toPrune.Count == 0)
            {
                return;
            }

            int prunedCount = 0;
            foreach (var rec in toPrune)
            {
                try
                {
                    if (!string.IsNullOrWhiteSpace(rec.DriveFileId))
                    {
                        await _driveClient.DeleteFileAsync(accessToken, rec.DriveFileId, cancellationToken);
                    }
                    rec.Status = "Pruned";
                    prunedCount++;
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    _logger.LogWarning(ex, "Failed to delete pruned backup '{FileName}' ({DriveFileId}) from Google Drive.", rec.FileName, rec.DriveFileId);
                }
            }

            if (prunedCount > 0)
            {
                await _context.SaveChangesAsync(cancellationToken);
            }
        }

        private async Task RecordAuditLogAsync(
            string username,
            string action,
            int entityId,
            object details,
            CancellationToken cancellationToken)
        {
            var auditEntry = new AuditLog
            {
                CompanyId = null,
                Username = string.IsNullOrWhiteSpace(username) ? "System" : username,
                ActorId = string.IsNullOrWhiteSpace(username) ? "System" : username,
                ActorType = ActorType.User,
                Action = action,
                EntityType = "CloudBackup",
                EntityId = entityId,
                NewValues = JsonSerializer.Serialize(details),
                Timestamp = DateTime.UtcNow
            };

            try
            {
                _context.AuditLogs.Add(auditEntry);
                await _context.SaveChangesAsync(cancellationToken);
            }
            catch (TenantContextViolationException)
            {
                _context.Entry(auditEntry).State = EntityState.Detached;
                _logger.LogDebug(
                    "Skipped AuditLog for {Action} because no active tenant or system execution context is present.",
                    action);
            }
            catch (Exception ex)
            {
                _context.Entry(auditEntry).State = EntityState.Detached;
                _logger.LogWarning(ex, "Failed to write AuditLog for {Action}.", action);
            }
        }

        private static string DetermineRetentionTier(DateTime istNow)
        {
            if (istNow.Day == 1)
            {
                return "Monthly";
            }

            if (istNow.DayOfWeek == DayOfWeek.Sunday)
            {
                return "Weekly";
            }

            return "Daily";
        }

        private static string SanitizeErrorMessage(string? message)
        {
            if (string.IsNullOrWhiteSpace(message))
            {
                return "Cloud backup operation failed.";
            }

            string cleaned = message.Replace('\r', ' ').Replace('\n', ' ').Trim();
            return cleaned.Length <= 1000 ? cleaned : cleaned[..1000];
        }

        private static CloudBackupRecordDto MapRecordToDto(CloudBackupRecord record) => new()
        {
            Id = record.Id,
            FileName = record.FileName,
            DriveFileId = record.DriveFileId,
            Sha256Hash = record.Sha256Hash,
            EncryptedSizeBytes = record.EncryptedSizeBytes,
            RetentionTier = record.RetentionTier,
            Status = record.Status,
            ErrorMessage = record.ErrorMessage,
            TriggeredBy = record.TriggeredBy,
            CreatedAtUtc = record.CreatedAtUtc
        };

        private sealed record OAuthStatePayload(string Nonce, string Username, DateTime IssuedAtUtc);
    }
}
