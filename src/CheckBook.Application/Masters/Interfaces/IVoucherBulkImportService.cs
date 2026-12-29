using System.Threading;
using System.Threading.Tasks;
using CheckBook.Application.Masters.DTOs;

namespace CheckBook.Application.Masters.Interfaces
{
    public interface IVoucherBulkImportService
    {
        Task<VoucherBulkParseResponseDto> ParseAsync(
            int companyId,
            byte[] fileBytes,
            string fileName,
            string contentType,
            CancellationToken ct = default,
            int? financialYearId = null);

        Task<VoucherBulkCommitResponseDto> CommitAsync(
            int companyId,
            string username,
            VoucherBulkCommitRequestDto request,
            CancellationToken ct = default);
    }
}
