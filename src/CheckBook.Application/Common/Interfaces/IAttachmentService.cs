using System.Collections.Generic;
using System.Threading.Tasks;
using CheckBook.Application.Common.DTOs;

namespace CheckBook.Application.Common.Interfaces
{
    public interface IAttachmentService
    {
        Task<List<AttachmentDto>> ListAsync(int companyId, string entityType, int entityId);
        Task<AttachmentDto> UploadAsync(int companyId, string entityType, int entityId, string fileName, string contentType, byte[] contentBytes, string username);
        Task<AttachmentDownloadResult?> DownloadAsync(int companyId, int id);
        Task DeleteAsync(int companyId, int id, string username);
    }
}
