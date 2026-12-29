using System.Collections.Generic;
using System.Threading.Tasks;
using CheckBook.API.Extensions;
using CheckBook.Application.Reports.Inventory.DTOs;
using CheckBook.Application.Reports.Inventory.Interfaces;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace CheckBook.API.Controllers.Reports.Inventory
{
    [ApiController]
    [Route("api/reports/inventory")]
    [Authorize(Policy = "RequireViewer")]
    public class InventoryReportController(IExpiringStockService expiringStockService) : ControllerBase
    {
        private readonly IExpiringStockService _expiringStockService = expiringStockService;

        [HttpGet("ExpiringStock")]
        public async Task<ActionResult<IEnumerable<ExpiringStockDto>>> GetExpiringStock([FromQuery] int withinDays = 30)
        {
            var companyId = User.GetCompanyId();
            var report = await _expiringStockService.GetExpiringStockAsync(companyId, withinDays);
            return Ok(report);
        }
    }
}
