using CheckBook.API.Extensions;
using CheckBook.Application.Accounting.DTOs;
using CheckBook.Application.Accounting.Interfaces;
using CheckBook.Domain.Common;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

namespace CheckBook.API.Controllers.Accounting
{
    [ApiController]
    [Route("api/companies/{companyId:int}/compliance")]
    [Authorize(Policy = "RequireViewer")]
    public class ComplianceController(IZeroCaComplianceService complianceService) : ControllerBase
    {
        private readonly IZeroCaComplianceService _complianceService = complianceService;

        private bool IsTenantAuthorized(int companyId)
            => User.IsInRole(Roles.SuperAdmin) || companyId == User.GetCompanyId();

        [HttpGet("fixed-assets")]
        public async Task<ActionResult<List<FixedAssetDto>>> GetFixedAssets(int companyId, CancellationToken ct = default)
        {
            if (!IsTenantAuthorized(companyId)) return Forbid();
            return Ok(await _complianceService.GetFixedAssetsAsync(companyId, ct));
        }

        [HttpPost("fixed-assets")]
        [Authorize(Policy = "RequireAccountant")]
        public async Task<ActionResult<FixedAssetDto>> CreateFixedAsset(
            int companyId,
            [FromBody] FixedAssetCreateDto dto,
            CancellationToken ct = default)
        {
            if (!IsTenantAuthorized(companyId)) return Forbid();
            var username = User.Identity?.Name ?? "System";
            var created = await _complianceService.CreateFixedAssetAsync(companyId, dto, username, ct);
            return Ok(created);
        }

        [HttpDelete("fixed-assets/{id:int}")]
        [Authorize(Policy = "RequireAccountant")]
        public async Task<IActionResult> DeleteFixedAsset(int companyId, int id, CancellationToken ct = default)
        {
            if (!IsTenantAuthorized(companyId)) return Forbid();
            var deleted = await _complianceService.DeleteFixedAssetAsync(companyId, id, ct);
            return deleted ? NoContent() : NotFound();
        }

        [HttpPost("fixed-assets/post-depreciation")]
        [Authorize(Policy = "RequireAccountant")]
        public async Task<ActionResult<DepreciationPostingResultDto>> PostDepreciation(
            int companyId,
            [FromQuery] int? financialYearId = null,
            CancellationToken ct = default)
        {
            if (!IsTenantAuthorized(companyId)) return Forbid();
            var username = User.Identity?.Name ?? "System";
            return Ok(await _complianceService.PostDepreciationAsync(companyId, financialYearId, username, ct));
        }

        [HttpGet("calendar")]
        public async Task<ActionResult<TaxCalendarResponseDto>> GetCalendar(
            int companyId,
            [FromQuery] DateTime? asOfDate = null,
            CancellationToken ct = default)
        {
            if (!IsTenantAuthorized(companyId)) return Forbid();
            return Ok(await _complianceService.GetTaxCalendarAsync(companyId, asOfDate, ct));
        }

        [HttpGet("gst-wizard")]
        public async Task<ActionResult<GstWizardResponseDto>> GetGstWizard(
            int companyId,
            [FromQuery] int year,
            [FromQuery] int month,
            CancellationToken ct = default)
        {
            if (!IsTenantAuthorized(companyId)) return Forbid();
            if (year < 2000 || month < 1 || month > 12)
                return BadRequest(new { message = "Valid year and month (1-12) are required." });
            return Ok(await _complianceService.GetGstWizardAsync(companyId, year, month, ct));
        }

        [HttpGet("notice-shield")]
        public async Task<ActionResult<NoticeShieldResponseDto>> GetNoticeShield(
            int companyId,
            [FromQuery] DateTime? fromDate = null,
            [FromQuery] DateTime? toDate = null,
            CancellationToken ct = default)
        {
            if (!IsTenantAuthorized(companyId)) return Forbid();
            return Ok(await _complianceService.GetNoticeShieldAsync(companyId, fromDate, toDate, ct));
        }

        [HttpGet("income-tax-optimizer")]
        public async Task<ActionResult<IncomeTaxOptimizerResponseDto>> GetIncomeTaxOptimizer(
            int companyId,
            [FromQuery] int? financialYearId = null,
            [FromQuery] decimal deductions80C = 0m,
            [FromQuery] decimal deductions80D = 0m,
            CancellationToken ct = default)
        {
            if (!IsTenantAuthorized(companyId)) return Forbid();
            return Ok(await _complianceService.GetIncomeTaxOptimizerAsync(companyId, financialYearId, deductions80C, deductions80D, ct));
        }
    }
}
