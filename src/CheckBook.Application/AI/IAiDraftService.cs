using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using CheckBook.Application.AI.DTOs;
using CheckBook.Domain.AI;

namespace CheckBook.Application.AI
{
    public interface IAiDraftService
    {
        Task<AiDraftResponseDto> IngestBankSmsAsync(BankSmsIngestDto dto, int companyId, string username, CancellationToken ct = default);
        Task<AiDraftResponseDto> IngestOrderTextAsync(OrderTextIngestDto dto, int companyId, string username, CancellationToken ct = default);
        Task<AiDraftResponseDto> IngestCallAudioAsync(CallAudioIngestDto dto, int companyId, string username, CancellationToken ct = default);
        Task<AiDraftResponseDto> IngestBillImageAsync(BillImageIngestDto dto, int companyId, string username, CancellationToken ct = default);
        Task<BankStatementIngestResponseDto> IngestBankStatementAsync(BankStatementIngestDto dto, int companyId, string username, CancellationToken ct = default);
        Task<IReadOnlyList<AiDraftResponseDto>> GetDraftsAsync(int companyId, AiDraftStatus? status = null, AiDraftSourceType? sourceType = null, CancellationToken ct = default);
        Task<AiDraftResponseDto> ApproveDraftAsync(int draftId, int companyId, string username, string? editedPayloadJson = null, CancellationToken ct = default);
        Task<AiDraftResponseDto> RejectDraftAsync(int draftId, int companyId, string username, string? reason = null, CancellationToken ct = default);
    }
}
