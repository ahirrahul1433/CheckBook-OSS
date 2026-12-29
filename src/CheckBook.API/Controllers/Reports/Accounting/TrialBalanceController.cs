using CheckBook.Application.Security.DTOs;
using CheckBook.Application.Inventory.DTOs;
using CheckBook.Application.Sales.DTOs;
using CheckBook.Application.Accounting.DTOs;
using CheckBook.Application.Masters.DTOs;
using CheckBook.Application.Security.Interfaces;
using CheckBook.Application.Reports.Accounting.Interfaces;
using CheckBook.Application.Reports.Accounting.DTOs;
using CheckBook.Application.Accounting.Interfaces;
using CheckBook.Application.Sales.Interfaces;
using CheckBook.Application.Inventory.Interfaces;
using CheckBook.Application.Common.Interfaces;
using CheckBook.API.Extensions;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using System.Collections.Generic;

namespace CheckBook.API.Controllers.Reports.Accounting
{
    [Authorize]
    [ApiController]
    [Route("api/reports/[controller]")]
    public class TrialBalanceController(ITrialBalanceService trialBalanceService) : ControllerBase
    {
        private readonly ITrialBalanceService _trialBalanceService = trialBalanceService;

        [HttpGet]
        public async Task<ActionResult<List<TrialBalanceRowDto>>> GetTrialBalance(
            [FromQuery] int companyId, 
            [FromQuery] int financialYearId, 
            [FromQuery] DateTime? asOfDate)
        {
            if (companyId != User.GetCompanyId()) return Forbid();

            var report = await _trialBalanceService.GetTrialBalanceAsync(companyId, financialYearId, asOfDate);
            return Ok(report);
        }
    }
}
