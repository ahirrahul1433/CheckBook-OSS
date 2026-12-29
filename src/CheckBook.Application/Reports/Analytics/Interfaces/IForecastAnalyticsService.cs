using CheckBook.Application.Reports.Analytics.DTOs;
using System.Threading;
using System.Threading.Tasks;

namespace CheckBook.Application.Reports.Analytics.Interfaces
{
    public interface IForecastAnalyticsService
    {
        Task<DemandForecastReportDto> GetDemandForecastAsync(int companyId, int lookbackDays = 90, int leadTimeDays = 14, CancellationToken ct = default);
        Task<CashFlowForecastDto> GetCashFlowForecastAsync(int companyId, int horizonDays = 90, CancellationToken ct = default);
    }
}
