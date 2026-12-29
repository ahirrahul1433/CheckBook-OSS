using System.Threading;
using System.Threading.Tasks;
using CheckBook.Application.Masters.DTOs;

namespace CheckBook.Application.Masters.Interfaces
{
    public interface IBulkImportService
    {
        Task<BulkImportParseResponseDto> ParseAsync(
            int companyId,
            string entityType,
            byte[] fileBytes,
            string fileName,
            string contentType,
            CancellationToken ct = default);

        Task<BulkImportCommitResponseDto> CommitAsync(
            int companyId,
            string username,
            BulkImportCommitRequestDto request,
            CancellationToken ct = default);
    }
}
