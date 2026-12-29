using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using CheckBook.Application.AI.DTOs;

namespace CheckBook.Application.AI
{
    public interface IAiCopilotService
    {
        Task<AiInsightsResponseDto> GetInsightsAsync(int companyId, DateTime businessDate, CancellationToken ct = default);
        Task<AiAskResponseDto> AskAsync(AiAskRequestDto dto, int companyId, DateTime businessDate, CancellationToken ct = default);
        Task<IReadOnlyList<AiAnomalyAlertDto>> GetAnomaliesAsync(int companyId, CancellationToken ct = default);
    }
}
