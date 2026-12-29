using System.Threading;
using System.Threading.Tasks;
using CheckBook.Application.Masters.DTOs;

namespace CheckBook.Application.Masters.Interfaces
{
    public interface IPurchaseBulkImportService
    {
        Task<PurchaseBillBulkParseResponseDto> ParseAsync(
            int companyId,
            byte[] fileBytes,
            string fileName,
            string contentType,
            CancellationToken ct = default,
            string invoiceType = "Purchase");

        Task<PurchaseBillBulkCommitResponseDto> CommitAsync(
            int companyId,
            string username,
            PurchaseBillBulkCommitRequestDto request,
            CancellationToken ct = default,
            string invoiceType = "Purchase");
    }
}
