using System.Collections.Generic;
using System.Threading.Tasks;
using CheckBook.Application.Common.DTOs;

namespace CheckBook.Application.Common.Interfaces
{
    public interface INumberingSettingsService
    {
        Task<IReadOnlyList<NumberingSeriesDto>> GetAllSeriesAsync(int companyId, int? financialYearId = null);
        Task<NumberingSeriesDto> UpdateSeriesAsync(int companyId, int? financialYearId, string documentType, NumberingSeriesUpdateDto dto, string username);
        Task<IReadOnlyList<NumberingHistoryDto>> GetNumberingHistoryAsync(int companyId, int limit = 50);
    }
}
