using CheckBook.Application.Administration.Interfaces;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace CheckBook.Infrastructure.Administration.Services
{
    public sealed class LocalBackupSyncStateService : IBackupChangeTracker
    {
        private static readonly JsonSerializerOptions JsonOptions = new()
        {
            WriteIndented = true,
            PropertyNameCaseInsensitive = true
        };

        private readonly object _gate = new();
        private readonly string _stateDir;
        private readonly string _stateFilePath;
        private readonly string _workspaceKeyFilePath;
        private readonly ILogger<LocalBackupSyncStateService>? _logger;
        private LocalSyncStateModel _state;

        public LocalBackupSyncStateService(
            IConfiguration configuration,
            IHostEnvironment? environment = null,
            ILogger<LocalBackupSyncStateService>? logger = null)
        {
            _logger = logger;
            _stateDir = ResolveStateDirectory(configuration, environment);
            Directory.CreateDirectory(_stateDir);
            PendingUploadsDirectory = Path.Combine(_stateDir, "pending_uploads");
            Directory.CreateDirectory(PendingUploadsDirectory);
            _stateFilePath = Path.Combine(_stateDir, "sync_state.json");
            _workspaceKeyFilePath = Path.Combine(_stateDir, "workspace_key.dat");
            _state = LoadOrInitializeState(configuration);
        }

        public static LocalBackupSyncStateService CreateForDirectory(
            string directoryPath,
            string? deviceId = null,
            string? workspaceId = null)
        {
            var dict = new Dictionary<string, string?>
            {
                ["Backup:StateDirectory"] = directoryPath,
                ["Backup:DeviceId"] = deviceId,
                ["Backup:WorkspaceId"] = workspaceId
            };
            var cfg = new ConfigurationBuilder().AddInMemoryCollection(dict).Build();
            return new LocalBackupSyncStateService(cfg, null, null);
        }

        public string PendingUploadsDirectory { get; }

        public string DeviceId
        {
            get { lock (_gate) { return _state.DeviceId; } }
        }

        public string WorkspaceId
        {
            get { lock (_gate) { return _state.WorkspaceId; } }
        }

        public long ChangeVersion
        {
            get { lock (_gate) { return _state.ChangeVersion; } }
        }

        public long LastBackedUpChangeVersion
        {
            get { lock (_gate) { return _state.LastBackedUpChangeVersion; } }
        }

        public string? LastSyncedBackupId
        {
            get { lock (_gate) { return _state.LastSyncedBackupId; } }
        }

        public string? LastSyncedDriveFileId
        {
            get { lock (_gate) { return _state.LastSyncedDriveFileId; } }
        }

        public DateTime? LastCloudBackupAtUtc
        {
            get { lock (_gate) { return _state.LastCloudBackupAtUtc; } }
        }

        public bool IsDirty
        {
            get { lock (_gate) { return _state.ChangeVersion > _state.LastBackedUpChangeVersion; } }
        }

        public void MarkDirty()
        {
            lock (_gate)
            {
                _state.ChangeVersion++;
                PersistStateLocked();
            }
        }

        public void RecordSuccessfulBackup(
            string backupId,
            string? driveFileId,
            DateTime completedAtUtc,
            long capturedChangeVersion)
        {
            lock (_gate)
            {
                _state.LastSyncedBackupId = backupId;
                if (!string.IsNullOrWhiteSpace(driveFileId))
                {
                    _state.LastSyncedDriveFileId = driveFileId;
                }
                _state.LastCloudBackupAtUtc = completedAtUtc;
                if (capturedChangeVersion > _state.LastBackedUpChangeVersion)
                {
                    _state.LastBackedUpChangeVersion = capturedChangeVersion;
                }
                PersistStateLocked();
            }
        }

        public void RecordSuccessfulRestore(string backupId, string driveFileId, DateTime restoredAtUtc)
        {
            lock (_gate)
            {
                _state.LastSyncedBackupId = backupId;
                _state.LastSyncedDriveFileId = driveFileId;
                _state.LastCloudBackupAtUtc = restoredAtUtc;
                _state.LastBackedUpChangeVersion = _state.ChangeVersion;
                PersistStateLocked();
            }
        }

        public IReadOnlyList<PendingCloudUploadItem> GetPendingUploads()
        {
            lock (_gate)
            {
                return _state.PendingUploads.ToList();
            }
        }

        public void EnqueuePendingUpload(PendingCloudUploadItem item)
        {
            ArgumentNullException.ThrowIfNull(item);
            lock (_gate)
            {
                _state.PendingUploads.RemoveAll(p =>
                    string.Equals(p.BackupId, item.BackupId, StringComparison.Ordinal));
                _state.PendingUploads.Add(item);
                PersistStateLocked(throwOnError: true);
            }
        }

        public void RemovePendingUpload(string backupId)
        {
            if (string.IsNullOrWhiteSpace(backupId)) return;
            lock (_gate)
            {
                int removed = _state.PendingUploads.RemoveAll(p =>
                    string.Equals(p.BackupId, backupId, StringComparison.Ordinal));
                if (removed > 0)
                {
                    PersistStateLocked();
                }
            }
        }

        public string? ReadProtectedWorkspaceKey()
        {
            lock (_gate)
            {
                if (!File.Exists(_workspaceKeyFilePath))
                {
                    return null;
                }

                try
                {
                    byte[] raw = File.ReadAllBytes(_workspaceKeyFilePath);
                    if (raw.Length == 0)
                    {
                        return null;
                    }

                    byte[] plain = OperatingSystem.IsWindows()
                        ? WindowsDpapiHelper.Unprotect(raw)
                        : raw;
                    return Encoding.UTF8.GetString(plain).Trim();
                }
                catch (Exception ex)
                {
                    _logger?.LogWarning(ex, "Unable to read local DPAPI-protected workspace backup key.");
                    return null;
                }
            }
        }

        public void SaveProtectedWorkspaceKey(string base64Key, string workspaceId)
        {
            if (string.IsNullOrWhiteSpace(base64Key))
            {
                throw new ArgumentException("Workspace recovery key is required.", nameof(base64Key));
            }

            lock (_gate)
            {
                byte[] plain = Encoding.UTF8.GetBytes(base64Key.Trim());
                try
                {
                    byte[] toStore = OperatingSystem.IsWindows()
                        ? WindowsDpapiHelper.Protect(plain)
                        : plain;

                    string tempPath = $"{_workspaceKeyFilePath}.tmp.{Guid.NewGuid():N}";
                    File.WriteAllBytes(tempPath, toStore);
                    File.Move(tempPath, _workspaceKeyFilePath, overwrite: true);

                    if (!string.IsNullOrWhiteSpace(workspaceId))
                    {
                        _state.WorkspaceId = workspaceId.Trim();
                        PersistStateLocked(throwOnError: true);
                    }
                }
                finally
                {
                    CryptographicOperations.ZeroMemory(plain);
                }
            }
        }

        private static string ResolveStateDirectory(IConfiguration configuration, IHostEnvironment? environment)
        {
            string? explicitDir = configuration["Backup:StateDirectory"]
                ?? Environment.GetEnvironmentVariable("CHECKBOOK_BACKUP_STATE_DIR");
            if (!string.IsNullOrWhiteSpace(explicitDir))
            {
                return explicitDir.Trim();
            }

            if (environment != null && string.Equals(environment.EnvironmentName, "Testing", StringComparison.OrdinalIgnoreCase))
            {
                return Path.Combine(Path.GetTempPath(), $"checkbook_sync_test_{Guid.NewGuid():N}");
            }

            string localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            if (!string.IsNullOrWhiteSpace(localAppData))
            {
                return Path.Combine(localAppData, "CheckBook", "SyncState");
            }

            return Path.Combine(Path.GetTempPath(), "CheckBookSyncState");
        }

        private LocalSyncStateModel LoadOrInitializeState(IConfiguration configuration)
        {
            LocalSyncStateModel? loaded = null;
            if (File.Exists(_stateFilePath))
            {
                try
                {
                    string json = File.ReadAllText(_stateFilePath, Encoding.UTF8);
                    loaded = JsonSerializer.Deserialize<LocalSyncStateModel>(json, JsonOptions);
                }
                catch (Exception ex)
                {
                    _logger?.LogWarning(ex, "Corrupt local sync_state.json; reinitializing clean sync state.");
                }
            }

            loaded ??= new LocalSyncStateModel();

            string? configuredDeviceId = configuration["Backup:DeviceId"];
            if (!string.IsNullOrWhiteSpace(configuredDeviceId))
            {
                loaded.DeviceId = SanitizeToken(configuredDeviceId, 48);
            }
            else if (string.IsNullOrWhiteSpace(loaded.DeviceId))
            {
                string machine = SanitizeToken(Environment.MachineName, 24);
                string suffix = Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(4));
                loaded.DeviceId = $"{machine}-{suffix}";
            }

            string? configuredWorkspaceId = configuration["Backup:WorkspaceId"];
            if (!string.IsNullOrWhiteSpace(configuredWorkspaceId))
            {
                loaded.WorkspaceId = SanitizeToken(configuredWorkspaceId, 48);
            }
            else if (string.IsNullOrWhiteSpace(loaded.WorkspaceId))
            {
                string? envKey = configuration["Backup:EncryptionKey"]
                    ?? configuration["CHECKBOOK_BACKUP_ENCRYPTION_KEY"]
                    ?? Environment.GetEnvironmentVariable("CHECKBOOK_BACKUP_ENCRYPTION_KEY");
                loaded.WorkspaceId = !string.IsNullOrWhiteSpace(envKey)
                    ? ComputeWorkspaceIdFromKey(envKey)
                    : $"ws-{Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(6))}";
            }

            loaded.PendingUploads ??= new List<PendingCloudUploadItem>();
            _state = loaded;
            PersistStateLocked();
            return loaded;
        }

        public static string ComputeWorkspaceIdFromKey(string base64Key)
        {
            byte[] hash = SHA256.HashData(Encoding.UTF8.GetBytes($"CheckBookWorkspace:{base64Key.Trim()}"));
            return $"ws-{Convert.ToHexStringLower(hash[..8])}";
        }

        public string? LastPersistenceError { get; private set; }

        private void PersistStateLocked(bool throwOnError = false)
        {
            try
            {
                Directory.CreateDirectory(_stateDir);
                string json = JsonSerializer.Serialize(_state, JsonOptions);
                string tempPath = $"{_stateFilePath}.tmp.{Guid.NewGuid():N}";
                File.WriteAllText(tempPath, json, new UTF8Encoding(false));
                File.Move(tempPath, _stateFilePath, overwrite: true);
                LastPersistenceError = null;
            }
            catch (Exception ex)
            {
                LastPersistenceError = ex.Message;
                _logger?.LogError(ex, "Failed to persist local sync_state.json.");
                if (throwOnError)
                {
                    throw new IOException($"Failed to persist local sync state: {ex.Message}", ex);
                }
            }
        }

        private static string SanitizeToken(string? value, int maxLen)
        {
            if (string.IsNullOrWhiteSpace(value)) return "pc";
            var sb = new StringBuilder(value.Length);
            foreach (char c in value.Trim())
            {
                if (char.IsLetterOrDigit(c) || c == '-' || c == '_')
                {
                    sb.Append(char.ToLowerInvariant(c));
                }
            }
            string cleaned = sb.Length == 0 ? "pc" : sb.ToString();
            return cleaned.Length <= maxLen ? cleaned : cleaned[..maxLen];
        }

        private sealed class LocalSyncStateModel
        {
            public string DeviceId { get; set; } = string.Empty;
            public string WorkspaceId { get; set; } = string.Empty;
            public long ChangeVersion { get; set; }
            public long LastBackedUpChangeVersion { get; set; }
            public string? LastSyncedBackupId { get; set; }
            public string? LastSyncedDriveFileId { get; set; }
            public DateTime? LastCloudBackupAtUtc { get; set; }
            public List<PendingCloudUploadItem> PendingUploads { get; set; } = new();
        }

        private static class WindowsDpapiHelper
        {
            private const int CryptProtectUiForbidden = 0x1;

            [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
            private struct DataBlob
            {
                public int cbData;
                public IntPtr pbData;
            }

            [DllImport("crypt32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
            private static extern bool CryptProtectData(
                ref DataBlob pDataIn,
                string? szDataDescr,
                IntPtr pOptionalEntropy,
                IntPtr pvReserved,
                IntPtr pPromptStruct,
                int dwFlags,
                out DataBlob pDataOut);

            [DllImport("crypt32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
            private static extern bool CryptUnprotectData(
                ref DataBlob pDataIn,
                IntPtr ppszDataDescr,
                IntPtr pOptionalEntropy,
                IntPtr pvReserved,
                IntPtr pPromptStruct,
                int dwFlags,
                out DataBlob pDataOut);

            [DllImport("kernel32.dll", SetLastError = true)]
            private static extern IntPtr LocalFree(IntPtr hMem);

            public static byte[] Protect(byte[] plaintext)
            {
                var input = new DataBlob();
                var output = new DataBlob();
                try
                {
                    input.cbData = plaintext.Length;
                    input.pbData = Marshal.AllocHGlobal(plaintext.Length);
                    Marshal.Copy(plaintext, 0, input.pbData, plaintext.Length);

                    if (!CryptProtectData(ref input, "CheckBookWorkspaceKey", IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, CryptProtectUiForbidden, out output))
                    {
                        throw new CryptographicException($"Windows DPAPI CryptProtectData failed (Win32={Marshal.GetLastWin32Error()}).");
                    }

                    byte[] result = new byte[output.cbData];
                    Marshal.Copy(output.pbData, result, 0, output.cbData);
                    return result;
                }
                finally
                {
                    if (input.pbData != IntPtr.Zero) Marshal.FreeHGlobal(input.pbData);
                    if (output.pbData != IntPtr.Zero) LocalFree(output.pbData);
                }
            }

            public static byte[] Unprotect(byte[] ciphertext)
            {
                var input = new DataBlob();
                var output = new DataBlob();
                try
                {
                    input.cbData = ciphertext.Length;
                    input.pbData = Marshal.AllocHGlobal(ciphertext.Length);
                    Marshal.Copy(ciphertext, 0, input.pbData, ciphertext.Length);

                    if (!CryptUnprotectData(ref input, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, CryptProtectUiForbidden, out output))
                    {
                        throw new CryptographicException($"Windows DPAPI CryptUnprotectData failed (Win32={Marshal.GetLastWin32Error()}).");
                    }

                    byte[] result = new byte[output.cbData];
                    Marshal.Copy(output.pbData, result, 0, output.cbData);
                    return result;
                }
                finally
                {
                    if (input.pbData != IntPtr.Zero) Marshal.FreeHGlobal(input.pbData);
                    if (output.pbData != IntPtr.Zero) LocalFree(output.pbData);
                }
            }
        }
    }
}