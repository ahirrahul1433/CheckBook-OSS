using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using CheckBook.API.Extensions;
using CheckBook.Application.Reports.Inventory.DTOs;
using CheckBook.Application.Reports.Inventory.Interfaces;

namespace CheckBook.API.Controllers.Reports.Inventory
{
    [ApiController]
    [Route("api/reports/inventory/[controller]")]
    [Authorize(Policy = "RequireViewer")]
    public class StockStatementController(IStockStatementService stockStatementService) : ControllerBase
    {
        private readonly IStockStatementService _stockStatementService = stockStatementService;

        [HttpGet]
        public async Task<ActionResult<IEnumerable<StockStatementDto>>> GetStockStatement([FromQuery] DateTime fromDate, [FromQuery] DateTime toDate, [FromQuery] string? category = null)
        {
            var companyId = User.GetCompanyId();
            var report = await _stockStatementService.GetStockStatementAsync(companyId, fromDate, toDate, category);
            return Ok(report);
        }
    }

    [ApiController]
    [Route("api/reports/inventory/[controller]")]
    [Authorize(Policy = "RequireViewer")]
    public class StockValuationController(IStockValuationService stockValuationService) : ControllerBase
    {
        private readonly IStockValuationService _stockValuationService = stockValuationService;

        [HttpGet]
        public async Task<ActionResult<IEnumerable<StockValuationDto>>> GetStockValuation([FromQuery] DateTime asOfDate, [FromQuery] string? category = null)
        {
            var companyId = User.GetCompanyId();
            var report = await _stockValuationService.GetStockValuationAsync(companyId, asOfDate, category);
            return Ok(report);
        }
    }

    [ApiController]
    [Route("api/reports/inventory/[controller]")]
    [Authorize(Policy = "RequireViewer")]
    public class NonMovingStockController(INonMovingStockService nonMovingStockService) : ControllerBase
    {
        private readonly INonMovingStockService _nonMovingStockService = nonMovingStockService;

        [HttpGet]
        public async Task<ActionResult<IEnumerable<NonMovingStockDto>>> GetNonMovingStock([FromQuery] int minDaysInactive = 90)
        {
            var companyId = User.GetCompanyId();
            var report = await _nonMovingStockService.GetNonMovingStockAsync(companyId, minDaysInactive);
            return Ok(report);
        }
    }

    [ApiController]
    [Route("api/reports/inventory/[controller]")]
    [Authorize(Policy = "RequireViewer")]
    public class ReorderLevelReportController(IReorderLevelReportService reorderLevelReportService) : ControllerBase
    {
        private readonly IReorderLevelReportService _reorderLevelReportService = reorderLevelReportService;

        [HttpGet]
        public async Task<ActionResult<IEnumerable<ReorderLevelDto>>> GetReorderLevelReport()
        {
            var companyId = User.GetCompanyId();
            var report = await _reorderLevelReportService.GetReorderLevelReportAsync(companyId);
            return Ok(report);
        }
    }

    [ApiController]
    [Route("api/reports/inventory/[controller]")]
    [Authorize(Policy = "RequireViewer")]
    public class ItemWiseGrossProfitController(IItemWiseGrossProfitService itemWiseGrossProfitService) : ControllerBase
    {
        private readonly IItemWiseGrossProfitService _itemWiseGrossProfitService = itemWiseGrossProfitService;

        [HttpGet]
        public async Task<ActionResult<IEnumerable<ItemWiseGrossProfitDto>>> GetItemWiseGrossProfit([FromQuery] DateTime fromDate, [FromQuery] DateTime toDate, [FromQuery] string? category = null)
        {
            var companyId = User.GetCompanyId();
            var report = await _itemWiseGrossProfitService.GetItemWiseGrossProfitAsync(companyId, fromDate, toDate, category);
            return Ok(report);
        }
    }
}
