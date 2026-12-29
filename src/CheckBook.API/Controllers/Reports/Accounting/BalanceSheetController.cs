using CheckBook.API.Extensions;
using CheckBook.Application.Reports.Accounting.DTOs;
using CheckBook.Application.Reports.Accounting.Interfaces;
using CheckBook.Domain.Common;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using System;
using System.Threading;
using System.Threading.Tasks;

namespace CheckBook.API.Controllers.Reports.Accounting
{
    [Authorize]
    [ApiController]
    [Route("api/reports/[controller]")]
    public class BalanceSheetController(IBalanceSheetService balanceSheetService) : ControllerBase
    {
        private readonly IBalanceSheetService _balanceSheetService = balanceSheetService;

        [HttpGet("/api/companies/{companyId:int}/reports/accounting/balance-sheet/schedule-iii")]
        public async Task<ActionResult<ScheduleIIIBalanceSheetDto>> GetScheduleIIIBalanceSheet(
            int? companyId,
            [FromQuery] int? financialYearId = null,
            [FromQuery] DateTime? asOfDate = null,
            CancellationToken ct = default)
        {
            int targetCompanyId = companyId ?? User.GetCompanyId();
            if (!User.IsInRole(Roles.SuperAdmin) && targetCompanyId != User.GetCompanyId()) return Forbid();

            var report = await _balanceSheetService.GetScheduleIIIBalanceSheetAsync(targetCompanyId, financialYearId, asOfDate, ct);
            return Ok(report);
        }
    }
}
