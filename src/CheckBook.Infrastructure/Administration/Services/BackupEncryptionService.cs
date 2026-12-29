using CheckBook.Application.Administration.Interfaces;
using CheckBook.Domain.Common.Exceptions;
using Microsoft.Extensions.Configuration;
using System;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace CheckBook.Infrastructure.Administration.Services
{
    /// <summary>
    /// Encrypts and decrypts backup ZIP payloads using AES-256-GCM with envelope format:
    /// Magic ("CBKENC01", 8 bytes) + Nonce (12 bytes) + GCM Tag (16 bytes) + Ciphertext.
    /// </summary>
    public sealed class BackupEncryptionService : IBackupEncryptionService
    {
        public static readonly byte[] EnvelopeMagic = Encoding.ASCII.GetBytes("CBKENC01");
        public const int MagicSize = 8;
        public const int NonceSize = 12;
        public const int TagSize = 16;
        public const int HeaderSize = MagicSize + NonceSize + TagSize;
        public const int RequiredKeyBytes = 32;

        private readonly IConfiguration _configuration;
        private readonly IBackupChangeTracker? _syncState;

        public BackupEncryptionService(
            IConfiguration configuration,
            IBackupChangeTracker? syncState = null)
        {
            _configuration = configuration ?? throw new ArgumentNullException(nameof(configuration));
            _syncState = syncState;
        }

        public bool IsKeyConfigured()
        {
            var raw = ResolveRawKey();
            if (string.IsNullOrWhiteSpace(raw))
            {
                return false;
            }

            try
            {
                var bytes = Convert.FromBase64String(raw.Trim());
                var valid = bytes.Length == RequiredKeyBytes;
                CryptographicOperations.ZeroMemory(bytes);
                return valid;
            }
            catch (FormatException)
            {
                return false;
            }
        }

        public Task<byte[]> EncryptAsync(byte[] plaintext, CancellationToken cancellationToken = default)
        {
            ArgumentNullException.ThrowIfNull(plaintext);
            cancellationToken.ThrowIfCancellationRequested();

            byte[] key = LoadValidatedMasterKey();
            try
            {
                var output = new byte[HeaderSize + plaintext.Length];
                var outSpan = output.AsSpan();

                EnvelopeMagic.CopyTo(outSpan[..MagicSize]);
                var nonceSpan = outSpan.Slice(MagicSize, NonceSize);
                var tagSpan = outSpan.Slice(MagicSize + NonceSize, TagSize);
                var cipherSpan = outSpan[HeaderSize..];

                RandomNumberGenerator.Fill(nonceSpan);

                using var aes = new AesGcm(key, TagSize);
                aes.Encrypt(nonceSpan, plaintext, cipherSpan, tagSpan);

                return Task.FromResult(output);
            }
            finally
            {
                CryptographicOperations.ZeroMemory(key);
            }
        }

        public async Task<byte[]> EncryptAsync(Stream plaintextStream, CancellationToken cancellationToken = default)
        {
            ArgumentNullException.ThrowIfNull(plaintextStream);

            using var ms = new MemoryStream();
            await plaintextStream.CopyToAsync(ms, cancellationToken);
            return await EncryptAsync(ms.ToArray(), cancellationToken);
        }

        public Task<byte[]> DecryptAsync(byte[] encryptedPackage, CancellationToken cancellationToken = default)
        {
            ArgumentNullException.ThrowIfNull(encryptedPackage);
            cancellationToken.ThrowIfCancellationRequested();

            if (encryptedPackage.Length < HeaderSize)
            {
                throw new BusinessException(
                    "Encrypted backup package is truncated or invalid.",
                    "BACKUP_DECRYPTION_FAILED",
                    400);
            }

            var packageSpan = encryptedPackage.AsSpan();
            if (!CryptographicOperations.FixedTimeEquals(packageSpan[..MagicSize], EnvelopeMagic))
            {
                throw new BusinessException(
                    "Invalid encrypted backup header; expected CBKENC01 envelope.",
                    "BACKUP_INVALID_MAGIC",
                    400);
            }

            byte[] key = LoadValidatedMasterKey();
            var plaintext = new byte[encryptedPackage.Length - HeaderSize];
            try
            {
                var nonceSpan = packageSpan.Slice(MagicSize, NonceSize);
                var tagSpan = packageSpan.Slice(MagicSize + NonceSize, TagSize);
                var cipherSpan = packageSpan[HeaderSize..];

                using var aes = new AesGcm(key, TagSize);
                aes.Decrypt(nonceSpan, cipherSpan, tagSpan, plaintext);

                return Task.FromResult(plaintext);
            }
            catch (CryptographicException ex)
            {
                CryptographicOperations.ZeroMemory(plaintext);
                throw new BusinessException(
                    "Backup decryption failed: wrong encryption key or tampered/corrupted archive.",
                    ex,
                    "BACKUP_DECRYPTION_FAILED",
                    400);
            }
            finally
            {
                CryptographicOperations.ZeroMemory(key);
            }
        }

        public async Task<byte[]> DecryptAsync(Stream encryptedStream, CancellationToken cancellationToken = default)
        {
            ArgumentNullException.ThrowIfNull(encryptedStream);

            using var ms = new MemoryStream();
            await encryptedStream.CopyToAsync(ms, cancellationToken);
            return await DecryptAsync(ms.ToArray(), cancellationToken);
        }

        private string? ResolveRawKey()
        {
            string? localWorkspaceKey = _syncState?.ReadProtectedWorkspaceKey();
            if (!string.IsNullOrWhiteSpace(localWorkspaceKey))
            {
                return localWorkspaceKey;
            }

            return _configuration["Backup:EncryptionKey"]
                ?? _configuration["CHECKBOOK_BACKUP_ENCRYPTION_KEY"]
                ?? Environment.GetEnvironmentVariable("CHECKBOOK_BACKUP_ENCRYPTION_KEY");
        }

        private byte[] LoadValidatedMasterKey()
        {
            string? rawKey = ResolveRawKey();
            if (string.IsNullOrWhiteSpace(rawKey))
            {
                throw new BusinessException(
                    "Backup encryption master key is not configured. Set Backup:EncryptionKey or CHECKBOOK_BACKUP_ENCRYPTION_KEY to a 32-byte Base64 string.",
                    "BACKUP_ENCRYPTION_KEY_MISSING",
                    500);
            }

            byte[] keyBytes;
            try
            {
                keyBytes = Convert.FromBase64String(rawKey.Trim());
            }
            catch (FormatException ex)
            {
                throw new BusinessException(
                    "Backup encryption master key is not valid Base64.",
                    ex,
                    "BACKUP_ENCRYPTION_KEY_INVALID",
                    500);
            }

            if (keyBytes.Length != RequiredKeyBytes)
            {
                CryptographicOperations.ZeroMemory(keyBytes);
                throw new BusinessException(
                    $"Backup encryption master key must decode to exactly {RequiredKeyBytes} bytes (256 bits).",
                    "BACKUP_ENCRYPTION_KEY_INVALID",
                    500);
            }

            return keyBytes;
        }
    }
}
