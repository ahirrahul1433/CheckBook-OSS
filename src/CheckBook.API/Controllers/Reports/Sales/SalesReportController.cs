using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using CheckBook.API.Extensions;
using CheckBook.Application.Reports.Sales.DTOs;
using CheckBook.Application.Reports.Sales.Interfaces;

namespace CheckBook.API.Controllers.Reports.Sales
{
    [ApiController]
    [Route("api/reports/sales")]
    [Authorize(Policy = "RequireViewer")]
    public class SalesReportController(ISalesReportService salesReportService) : ControllerBase
    {
        private readonly ISalesReportService _salesReportService = salesReportService;

        [HttpGet("customer-wise")]
        public async Task<ActionResult<IEnumerable<CustomerWiseSalesDto>>> GetCustomerWiseSales([FromQuery] DateTime fromDate, [FromQuery] DateTime toDate)
        {
            var companyId = User.GetCompanyId();
            var report = await _salesReportService.GetCustomerWiseSalesAsync(companyId, fromDate, toDate);
            return Ok(report);
        }

        [HttpGet("product-wise")]
        public async Task<ActionResult<IEnumerable<ProductWiseSalesDto>>> GetProductWiseSales([FromQuery] DateTime fromDate, [FromQuery] DateTime toDate)
        {
            var companyId = User.GetCompanyId();
            var report = await _salesReportService.GetProductWiseSalesAsync(companyId, fromDate, toDate);
            return Ok(report);
        }

        [HttpGet("summary")]
        public async Task<ActionResult<IEnumerable<SalesSummaryDto>>> GetSalesSummary([FromQuery] DateTime fromDate, [FromQuery] DateTime toDate, [FromQuery] string groupBy = "Day")
        {
            var companyId = User.GetCompanyId();
            var report = await _salesReportService.GetSalesSummaryAsync(companyId, fromDate, toDate, groupBy);
            return Ok(report);
        }

        [HttpGet("tax-summary")]
        public async Task<ActionResult<IEnumerable<TaxSummaryDto>>> GetTaxSummary([FromQuery] DateTime fromDate, [FromQuery] DateTime toDate)
        {
            var companyId = User.GetCompanyId();
            var report = await _salesReportService.GetTaxSummaryAsync(companyId, fromDate, toDate);
            return Ok(report);
        }

        [HttpGet("/api/companies/{companyId:int}/reports/route-sheet")]
        public async Task<ActionResult<RouteSheetDto>> GetRouteSheet(
            int companyId,
            [FromQuery] string? area,
            [FromQuery] DateTime fromDate,
            [FromQuery] DateTime toDate)
        {
            if (companyId != User.GetCompanyId()) return Forbid();
            var sheet = await _salesReportService.GetRouteSheetAsync(companyId, area, fromDate, toDate);
            return Ok(sheet);
        }
    }
}
