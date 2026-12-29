using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using CheckBook.API.Extensions;
using CheckBook.Application.Reports.Purchase.DTOs;
using CheckBook.Application.Reports.Purchase.Interfaces;

namespace CheckBook.API.Controllers.Reports.Purchase
{
    [ApiController]
    [Route("api/reports/purchase")]
    [Authorize(Policy = "RequireViewer")]
    public class PurchaseReportController(IPurchaseReportService purchaseReportService) : ControllerBase
    {
        private readonly IPurchaseReportService _purchaseReportService = purchaseReportService;

        [HttpGet("supplier-wise")]
        public async Task<ActionResult<IEnumerable<SupplierWisePurchaseDto>>> GetSupplierWisePurchase([FromQuery] DateTime fromDate, [FromQuery] DateTime toDate)
        {
            var companyId = User.GetCompanyId();
            var report = await _purchaseReportService.GetSupplierWisePurchaseAsync(companyId, fromDate, toDate);
            return Ok(report);
        }

        [HttpGet("product-wise")]
        public async Task<ActionResult<IEnumerable<ProductWisePurchaseDto>>> GetProductWisePurchase([FromQuery] DateTime fromDate, [FromQuery] DateTime toDate)
        {
            var companyId = User.GetCompanyId();
            var report = await _purchaseReportService.GetProductWisePurchaseAsync(companyId, fromDate, toDate);
            return Ok(report);
        }

        [HttpGet("summary")]
        public async Task<ActionResult<IEnumerable<PurchaseSummaryDto>>> GetPurchaseSummary([FromQuery] DateTime fromDate, [FromQuery] DateTime toDate, [FromQuery] string groupBy = "Day")
        {
            var companyId = User.GetCompanyId();
            var report = await _purchaseReportService.GetPurchaseSummaryAsync(companyId, fromDate, toDate, groupBy);
            return Ok(report);
        }

        [HttpGet("tax-summary")]
        public async Task<ActionResult<IEnumerable<PurchaseTaxSummaryDto>>> GetTaxSummary([FromQuery] DateTime fromDate, [FromQuery] DateTime toDate)
        {
            var companyId = User.GetCompanyId();
            var report = await _purchaseReportService.GetTaxSummaryAsync(companyId, fromDate, toDate);
            return Ok(report);
        }
    }
}
