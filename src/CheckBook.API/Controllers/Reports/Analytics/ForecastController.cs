using CheckBook.API.Extensions;
using CheckBook.Application.Reports.Analytics.DTOs;
using CheckBook.Application.Reports.Analytics.Interfaces;
using CheckBook.Domain.Common;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using System.Threading;
using System.Threading.Tasks;

namespace CheckBook.API.Controllers.Reports.Analytics
{
    [ApiController]
    [Route("api/companies/{companyId}/analytics")]
    [Authorize(Policy = "RequireViewer")]
    public class ForecastController(IForecastAnalyticsService forecastAnalyticsService) : ControllerBase
    {
        private readonly IForecastAnalyticsService _forecastAnalyticsService = forecastAnalyticsService;

        [HttpGet("demand-forecast")]
        public async Task<ActionResult<DemandForecastReportDto>> GetDemandForecast(
            int companyId,
            [FromQuery] int lookbackDays = 90,
            [FromQuery] int leadTimeDays = 14,
            CancellationToken ct = default)
        {
            if (!User.IsInRole(Roles.SuperAdmin) && companyId != User.GetCompanyId())
                return Forbid();

            var result = await _forecastAnalyticsService.GetDemandForecastAsync(companyId, lookbackDays, leadTimeDays, ct);
            return Ok(result);
        }

        [HttpGet("cashflow-forecast")]
        public async Task<ActionResult<CashFlowForecastDto>> GetCashFlowForecast(
            int companyId,
            [FromQuery] int horizonDays = 90,
            CancellationToken ct = default)
        {
            if (!User.IsInRole(Roles.SuperAdmin) && companyId != User.GetCompanyId())
                return Forbid();

            var result = await _forecastAnalyticsService.GetCashFlowForecastAsync(companyId, horizonDays, ct);
            return Ok(result);
        }
    }
}
