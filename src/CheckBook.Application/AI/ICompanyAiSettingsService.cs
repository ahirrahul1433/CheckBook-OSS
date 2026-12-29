using System.Threading;
using System.Threading.Tasks;
using CheckBook.Application.AI.DTOs;

namespace CheckBook.Application.AI
{
    public interface ICompanyAiSettingsService
    {
        Task<CompanyAiSettingsDto> GetSettingsAsync(int companyId, CancellationToken ct = default);
        Task<CompanyAiSettingsDto> UpdateSettingsAsync(int companyId, UpdateCompanyAiSettingsDto dto, string username, CancellationToken ct = default);
    }
}
