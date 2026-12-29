using CheckBook.Application.GST.DTOs;
using System.Threading;
using System.Threading.Tasks;

namespace CheckBook.Application.GST.Interfaces
{
    public interface IEInvoiceService
    {
        Task<EInvoiceResponseDto> GenerateEInvoiceAsync(int companyId, int invoiceId, string username, CancellationToken ct = default);
        Task<EInvoiceResponseDto> CancelEInvoiceAsync(int companyId, int invoiceId, string reason, string username, CancellationToken ct = default);
        Task<ImsActionResponseDto> SetImsActionAsync(int companyId, int invoiceId, ImsActionRequestDto request, string username, CancellationToken ct = default);
    }
}
