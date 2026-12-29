using CheckBook.API.Extensions;
using CheckBook.Application.Accounting.DTOs;
using CheckBook.Application.Accounting.Interfaces;
using CheckBook.Domain.Common;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using System;
using System.Threading;
using System.Threading.Tasks;

namespace CheckBook.API.Controllers.Accounting
{
    [ApiController]
    [Route("api/companies/{companyId}/health-check")]
    [Authorize(Policy = "RequireViewer")]
    public class HealthCheckController(IAccountingHealthService healthService) : ControllerBase
    {
        private readonly IAccountingHealthService _healthService = healthService;

        [HttpGet]
        public async Task<ActionResult<AccountingHealthReportDto>> GetHealthCheck(
            int companyId,
            [FromQuery] DateTime? asOfDate = null,
            CancellationToken ct = default)
        {
            if (!User.IsInRole(Roles.SuperAdmin) && companyId != User.GetCompanyId())
                return Forbid();

            var report = await _healthService.RunHealthCheckAsync(companyId, asOfDate, ct);
            return Ok(report);
        }
    }
}
