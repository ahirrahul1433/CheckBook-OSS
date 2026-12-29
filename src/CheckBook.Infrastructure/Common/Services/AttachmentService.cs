using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using CheckBook.Application.Common.DTOs;
using CheckBook.Application.Common.Interfaces;
using CheckBook.Domain.Common;
using CheckBook.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;

namespace CheckBook.Infrastructure.Common.Services
{
    public class AttachmentService(
        ApplicationDbContext context,
        string contentRootPath,
        bool useDatabaseStorage = false) : IAttachmentService
    {
        public const long MaxFileSizeBytes = 10L * 1024L * 1024L;

        private static readonly HashSet<string> AllowedExtensions = new(StringComparer.OrdinalIgnoreCase)
        {
            ".pdf", ".png", ".jpg", ".jpeg", ".webp"
        };

        private static readonly HashSet<string> AllowedEntityTypes = new(StringComparer.OrdinalIgnoreCase)
        {
            "Invoice", "Voucher", "TradeOrder"
        };

        private readonly ApplicationDbContext _context = context;
        private readonly string _storageDir = Path.GetFullPath(Path.Combine(contentRootPath, "Uploads", "Attachments"));
        private readonly bool _useDatabaseStorage = useDatabaseStorage;

        public static bool ShouldUseDatabaseStorage(IConfiguration configuration, bool isDevelopment)
        {
            ArgumentNullException.ThrowIfNull(configuration);

            var mode = configuration["Attachments:StorageMode"];
            if (string.IsNullOrWhiteSpace(mode))
            {
                return !isDevelopment;
            }

            if (string.Equals(mode.Trim(), "Database", StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }

            if (string.Equals(mode.Trim(), "FileSystem", StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }

            throw new InvalidOperationException(
                $"Invalid Attachments:StorageMode value '{mode}'. Expected 'Database' or 'FileSystem'.");
        }

        public async Task<List<AttachmentDto>> ListAsync(int companyId, string entityType, int entityId)
        {
            var normalizedType = NormalizeEntityType(entityType);
            return await _context.DocumentAttachments
                .AsNoTracking()
                .Where(a => a.CompanyId == companyId && a.EntityType == normalizedType && a.EntityId == entityId)
                .OrderByDescending(a => a.UploadedAtUtc)
                .Select(a => new AttachmentDto
                {
                    Id = a.Id,
                    CompanyId = a.CompanyId,
                    EntityType = a.EntityType,
                    EntityId = a.EntityId,
                    FileName = a.FileName,
                    ContentType = a.ContentType,
                    SizeBytes = a.SizeBytes,
                    UploadedBy = a.UploadedBy,
                    UploadedAtUtc = a.UploadedAtUtc
                })
                .ToListAsync();
        }

        public async Task<AttachmentDto> UploadAsync(
            int companyId,
            string entityType,
            int entityId,
            string fileName,
            string contentType,
            byte[] contentBytes,
            string username)
        {
            var normalizedType = NormalizeEntityType(entityType);
            if (entityId <= 0)
                throw new ArgumentException("Valid EntityId is required.");

            if (contentBytes == null || contentBytes.Length == 0)
                throw new ArgumentException("File content cannot be empty.");

            if (contentBytes.Length > MaxFileSizeBytes)
                throw new ArgumentException("File exceeds maximum allowed size of 10 MB.");

            var sanitizedFileName = ValidateAndSanitizeFileName(fileName);
            var ext = Path.GetExtension(sanitizedFileName).ToLowerInvariant();
            if (!AllowedExtensions.Contains(ext))
                throw new ArgumentException($"File extension '{ext}' is not allowed. Allowed: .pdf, .png, .jpg, .jpeg, .webp.");

            if (!MatchesMagicBytes(ext, contentBytes))
                throw new ArgumentException($"File content does not match declared '{ext}' format.");

            var resolvedContentType = InferContentType(ext);

            var storedFileName = $"{Guid.NewGuid():N}{ext}";
            string? fullPath = null;
            if (!_useDatabaseStorage)
            {
                fullPath = ResolveSafePath(storedFileName);
                Directory.CreateDirectory(_storageDir);
                await File.WriteAllBytesAsync(fullPath, contentBytes);
            }

            try
            {
                var entity = new DocumentAttachment
                {
                    CompanyId = companyId,
                    EntityType = normalizedType,
                    EntityId = entityId,
                    FileName = sanitizedFileName,
                    StoredFileName = storedFileName,
                    ContentType = resolvedContentType,
                    SizeBytes = contentBytes.LongLength,
                    FileContent = _useDatabaseStorage ? contentBytes : null,
                    UploadedBy = string.IsNullOrWhiteSpace(username) ? "System" : username.Trim(),
                    UploadedAtUtc = DateTime.UtcNow
                };

                _context.DocumentAttachments.Add(entity);
                await _context.SaveChangesAsync();

                return new AttachmentDto
                {
                    Id = entity.Id,
                    CompanyId = entity.CompanyId,
                    EntityType = entity.EntityType,
                    EntityId = entity.EntityId,
                    FileName = entity.FileName,
                    ContentType = entity.ContentType,
                    SizeBytes = entity.SizeBytes,
                    UploadedBy = entity.UploadedBy,
                    UploadedAtUtc = entity.UploadedAtUtc
                };
            }
            catch
            {
                if (fullPath != null && File.Exists(fullPath))
                {
                    File.Delete(fullPath);
                }
                throw;
            }
        }

        public async Task<AttachmentDownloadResult?> DownloadAsync(int companyId, int id)
        {
            var attachment = await _context.DocumentAttachments
                .AsNoTracking()
                .FirstOrDefaultAsync(a => a.Id == id && a.CompanyId == companyId);

            if (attachment == null) return null;

            byte[] bytes;
            if (attachment.FileContent != null && attachment.FileContent.Length > 0)
            {
                bytes = attachment.FileContent;
            }
            else if (_useDatabaseStorage)
            {
                throw new FileNotFoundException("Stored attachment content not found in database.");
            }
            else
            {
                var fullPath = ResolveSafePath(attachment.StoredFileName);
                if (!File.Exists(fullPath))
                    throw new FileNotFoundException("Stored attachment file not found on disk.");

                bytes = await File.ReadAllBytesAsync(fullPath);
            }

            return new AttachmentDownloadResult
            {
                FileName = attachment.FileName,
                ContentType = InferContentType(Path.GetExtension(attachment.FileName)),
                Bytes = bytes
            };
        }

        public async Task DeleteAsync(int companyId, int id, string username)
        {
            var attachment = await _context.DocumentAttachments
                .FirstOrDefaultAsync(a => a.Id == id && a.CompanyId == companyId);

            if (attachment == null)
                throw new KeyNotFoundException("Attachment not found or access denied.");

            string? fullPath = _useDatabaseStorage ? null : ResolveSafePath(attachment.StoredFileName);

            _context.DocumentAttachments.Remove(attachment);
            await _context.SaveChangesAsync();

            if (fullPath != null && File.Exists(fullPath))
            {
                File.Delete(fullPath);
            }
        }

        private string ResolveSafePath(string storedFileName)
        {
            if (string.IsNullOrWhiteSpace(storedFileName) ||
                storedFileName.Contains("..", StringComparison.Ordinal) ||
                storedFileName.IndexOfAny(['/', '\\']) >= 0)
            {
                throw new ArgumentException("Invalid stored file path.");
            }

            var combined = Path.GetFullPath(Path.Combine(_storageDir, storedFileName));
            var baseWithSep = _storageDir.EndsWith(Path.DirectorySeparatorChar)
                ? _storageDir
                : _storageDir + Path.DirectorySeparatorChar;

            if (!combined.StartsWith(baseWithSep, StringComparison.OrdinalIgnoreCase))
                throw new UnauthorizedAccessException("Path traversal attempt detected.");

            return combined;
        }

        private static string ValidateAndSanitizeFileName(string fileName)
        {
            if (string.IsNullOrWhiteSpace(fileName))
                throw new ArgumentException("FileName is required.");

            if (fileName.Contains("..", StringComparison.Ordinal) ||
                fileName.Contains('/') ||
                fileName.Contains('\\'))
            {
                throw new ArgumentException("Invalid file name: path separators and traversal sequences are not allowed.");
            }

            var clean = Path.GetFileName(fileName).Trim();
            if (string.IsNullOrWhiteSpace(clean) || clean.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0)
                throw new ArgumentException("Invalid characters in file name.");

            return clean.Length > 255 ? clean[^255..] : clean;
        }

        private static string NormalizeEntityType(string entityType)
        {
            if (string.IsNullOrWhiteSpace(entityType))
                throw new ArgumentException("EntityType is required.");

            var match = AllowedEntityTypes.FirstOrDefault(t => t.Equals(entityType.Trim(), StringComparison.OrdinalIgnoreCase));
            if (match == null)
                throw new ArgumentException($"Unsupported EntityType '{entityType}'. Allowed: Invoice, Voucher, TradeOrder.");

            return match;
        }

        private static bool MatchesMagicBytes(string ext, byte[] bytes)
        {
            if (bytes.Length < 4) return false;

            return ext.ToLowerInvariant() switch
            {
                ".pdf" => bytes[0] == 0x25 && bytes[1] == 0x50 && bytes[2] == 0x44 && bytes[3] == 0x46, // %PDF
                ".png" => bytes.Length >= 8 &&
                          bytes[0] == 0x89 && bytes[1] == 0x50 && bytes[2] == 0x4E && bytes[3] == 0x47 &&
                          bytes[4] == 0x0D && bytes[5] == 0x0A && bytes[6] == 0x1A && bytes[7] == 0x0A,
                ".jpg" or ".jpeg" => bytes[0] == 0xFF && bytes[1] == 0xD8 && bytes[2] == 0xFF,
                ".webp" => bytes.Length >= 12 &&
                           bytes[0] == (byte)'R' && bytes[1] == (byte)'I' && bytes[2] == (byte)'F' && bytes[3] == (byte)'F' &&
                           bytes[8] == (byte)'W' && bytes[9] == (byte)'E' && bytes[10] == (byte)'B' && bytes[11] == (byte)'P',
                _ => false
            };
        }

        private static string InferContentType(string ext) => ext.ToLowerInvariant() switch
        {
            ".pdf" => "application/pdf",
            ".png" => "image/png",
            ".jpg" or ".jpeg" => "image/jpeg",
            ".webp" => "image/webp",
            _ => "application/octet-stream"
        };
    }
}
