using System;

namespace CheckBook.Application.Common.DTOs
{
    public class AttachmentDto
    {
        public int Id { get; set; }
        public int? CompanyId { get; set; }
        public string EntityType { get; set; } = string.Empty;
        public int EntityId { get; set; }
        public string FileName { get; set; } = string.Empty;
        public string ContentType { get; set; } = string.Empty;
        public long SizeBytes { get; set; }
        public string UploadedBy { get; set; } = string.Empty;
        public DateTime UploadedAtUtc { get; set; }
    }

    public class AttachmentUploadRequest
    {
        public string EntityType { get; set; } = string.Empty;
        public int EntityId { get; set; }
        public string FileName { get; set; } = string.Empty;
        public string ContentType { get; set; } = string.Empty;
        public string ContentBase64 { get; set; } = string.Empty;
    }

    public class AttachmentDownloadResult
    {
        public string FileName { get; set; } = string.Empty;
        public string ContentType { get; set; } = "application/octet-stream";
        public byte[] Bytes { get; set; } = Array.Empty<byte>();
    }
}
