using CheckBook.Application.Dashboard.DTOs;
using CheckBook.Application.Dashboard.Interfaces;
using CheckBook.API.Extensions;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using System;
using System.Collections.Generic;
using System.Threading.Tasks;

namespace CheckBook.API.Controllers.Dashboard
{
    [ApiController]
    [Route("api/[controller]")]
    [Authorize(Policy = "RequireViewer")]
    public class DashboardController : ControllerBase
    {
        private readonly IDashboardService _dashboardService;

        public DashboardController(IDashboardService dashboardService)
        {
            _dashboardService = dashboardService;
        }

        [HttpGet("init")]
        public async Task<ActionResult<DashboardInitDto>> GetInit([FromQuery] DateTime? businessDate = null)
        {
            var companyId = User.GetCompanyId();
            var resolvedDate = ResolveBusinessDate(businessDate);
            var result = await _dashboardService.GetDashboardInitAsync(companyId, resolvedDate);
            return Ok(result);
        }

        [HttpGet("trend")]
        public async Task<ActionResult<IEnumerable<DashboardTrendPointDto>>> GetTrend([FromQuery] string period = "Daily", [FromQuery] DateTime? businessDate = null)
        {
            var companyId = User.GetCompanyId();
            var resolvedDate = ResolveBusinessDate(businessDate);
            var result = await _dashboardService.GetDashboardTrendAsync(companyId, resolvedDate, period);
            return Ok(result);
        }

        [HttpGet("widgets")]
        public async Task<ActionResult<DashboardWidgetsDto>> GetWidgets([FromQuery] DateTime? businessDate = null, [FromQuery] int days = 30)
        {
            var companyId = User.GetCompanyId();
            var resolvedDate = ResolveBusinessDate(businessDate);
            var result = await _dashboardService.GetDashboardWidgetsAsync(companyId, resolvedDate, days);
            return Ok(result);
        }

        private DateTime ResolveBusinessDate(DateTime? businessDate)
        {
            DateTime resolvedDate;
            if (businessDate.HasValue)
            {
                resolvedDate = businessDate.Value.Date;
            }
            else if (Request.Headers.TryGetValue("X-BusinessDate", out var bizDateStr) && DateTime.TryParse(bizDateStr, out var parsedDate))
            {
                resolvedDate = parsedDate.Date;
            }
            else
            {
                resolvedDate = DateTime.UtcNow.Date;
            }

            return DateTime.SpecifyKind(resolvedDate, DateTimeKind.Utc);
        }
    }
}
