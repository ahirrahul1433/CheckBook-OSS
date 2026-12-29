using CheckBook.API.Extensions;
using CheckBook.Application.GST.DTOs;
using CheckBook.Application.GST.Interfaces;
using CheckBook.Application.Reports.Taxation.DTOs;
using CheckBook.Application.Reports.Taxation.Interfaces;
using CheckBook.Domain.Common;
using CheckBook.Domain.Common.Exceptions;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using System;
using System.Collections.Generic;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace CheckBook.API.Controllers.Reports.Taxation
{
    [ApiController]
    [Route("api/companies/{companyId}/reports/taxation")]
    [Authorize(Policy = "RequireViewer")]
    public class GstReportController : ControllerBase
    {
        private readonly IGstReportService _gstReportService;
        private readonly ITdsTcsReportService? _tdsTcsReportService;
        private readonly IEInvoiceService? _eInvoiceService;

        [Microsoft.Extensions.DependencyInjection.ActivatorUtilitiesConstructor]
        public GstReportController(
            IGstReportService gstReportService,
            ITdsTcsReportService tdsTcsReportService,
            IEInvoiceService eInvoiceService)
        {
            _gstReportService = gstReportService;
            _tdsTcsReportService = tdsTcsReportService;
            _eInvoiceService = eInvoiceService;
        }

        public GstReportController(IGstReportService gstReportService)
        {
            _gstReportService = gstReportService;
        }

        [HttpGet("gstr1")]
        public async Task<ActionResult<Gstr1SummaryDto>> GetGstr1Summary(int companyId, [FromQuery] int year, [FromQuery] int month)
        {
            if (!User.IsInRole(Roles.SuperAdmin) && companyId != User.GetCompanyId())
                return Forbid();

            var report = await _gstReportService.GetGstr1SummaryAsync(companyId, year, month);
            return Ok(report);
        }

        [HttpGet("gstr3b")]
        public async Task<ActionResult<Gstr3bSummaryDto>> GetGstr3bSummary(int companyId, [FromQuery] int year, [FromQuery] int month)
        {
            if (!User.IsInRole(Roles.SuperAdmin) && companyId != User.GetCompanyId())
                return Forbid();

            var report = await _gstReportService.GetGstr3bSummaryAsync(companyId, year, month);
            return Ok(report);
        }

        [HttpGet("cdnr")]
        public async Task<ActionResult<IEnumerable<CdnrReportDto>>> GetCdnrReport(int companyId, [FromQuery] int year, [FromQuery] int month)
        {
            if (!User.IsInRole(Roles.SuperAdmin) && companyId != User.GetCompanyId())
                return Forbid();

            var report = await _gstReportService.GetCdnrReportAsync(companyId, year, month);
            return Ok(report);
        }

        [HttpGet("gstr1/export-json")]
        public async Task<IActionResult> ExportGstr1Json(int companyId, [FromQuery] int year, [FromQuery] int month)
        {
            if (!User.IsInRole(Roles.SuperAdmin) && companyId != User.GetCompanyId())
                return Forbid();

            var file = await _gstReportService.ExportGstr1JsonAsync(companyId, year, month);
            return File(file.Content, file.ContentType, file.FileName);
        }

        [HttpGet("gstr1/export-excel")]
        public async Task<IActionResult> ExportGstExcel(int companyId, [FromQuery] int year, [FromQuery] int month)
        {
            if (!User.IsInRole(Roles.SuperAdmin) && companyId != User.GetCompanyId())
                return Forbid();

            var file = await _gstReportService.ExportGstExcelAsync(companyId, year, month);
            return File(file.Content, file.ContentType, file.FileName);
        }

        [HttpPost("gstr2b/reconcile")]
        public async Task<ActionResult<Gstr2bReconciliationDto>> ReconcileGstr2b(
            int companyId,
            [FromBody] JsonElement body,
            [FromQuery] int? year = null,
            [FromQuery] int? month = null)
        {
            if (!User.IsInRole(Roles.SuperAdmin) && companyId != User.GetCompanyId())
                return Forbid();

            var parsed = ResolveGstr2bRequest(body, year, month);
            if (parsed.ErrorResult != null)
                return parsed.ErrorResult;

            try
            {
                var result = await _gstReportService.ReconcileGstr2bAsync(companyId, parsed.Year, parsed.Month, parsed.Gstr2bJson!);
                return Ok(result);
            }
            catch (ValidationException ex)
            {
                return BadRequest(new { message = ex.Message });
            }
            catch (ArgumentException)
            {
                return BadRequest(new { message = "Invalid GSTR-2B reconciliation payload." });
            }
        }

        [HttpPost("gstr2b/export-excel")]
        public async Task<IActionResult> ExportGstr2bExcel(
            int companyId,
            [FromBody] JsonElement body,
            [FromQuery] int? year = null,
            [FromQuery] int? month = null)
        {
            if (!User.IsInRole(Roles.SuperAdmin) && companyId != User.GetCompanyId())
                return Forbid();

            var parsed = ResolveGstr2bRequest(body, year, month);
            if (parsed.ErrorResult != null)
                return parsed.ErrorResult;

            try
            {
                var file = await _gstReportService.ExportGstr2bReconciliationExcelAsync(companyId, parsed.Year, parsed.Month, parsed.Gstr2bJson!);
                return File(file.Content, file.ContentType, file.FileName);
            }
            catch (ValidationException ex)
            {
                return BadRequest(new { message = ex.Message });
            }
            catch (ArgumentException)
            {
                return BadRequest(new { message = "Invalid GSTR-2B reconciliation payload." });
            }
        }

        private (int Year, int Month, string? Gstr2bJson, ActionResult? ErrorResult) ResolveGstr2bRequest(
            JsonElement body,
            int? year,
            int? month)
        {
            if (body.ValueKind != JsonValueKind.Object)
                return (0, 0, null, BadRequest(new { message = "Request body must be a JSON object." }));

            int resolvedYear = year ?? 0;
            int resolvedMonth = month ?? 0;
            string? gstr2bJson;

            if (TryGetPropertyCI(body, "gstr2bJson", out var payloadProp))
            {
                if (TryGetPropertyCI(body, "year", out var yrEl) && yrEl.TryGetInt32(out int y))
                    resolvedYear = y;
                if (TryGetPropertyCI(body, "month", out var moEl) && moEl.TryGetInt32(out int m))
                    resolvedMonth = m;

                gstr2bJson = payloadProp.ValueKind == JsonValueKind.String
                    ? payloadProp.GetString()
                    : payloadProp.GetRawText();
            }
            else
            {
                // Raw GSTN GSTR-2B payload passed directly
                gstr2bJson = body.GetRawText();
                if (resolvedYear == 0 || resolvedMonth == 0)
                {
                    TryExtractReturnPeriod(body, ref resolvedYear, ref resolvedMonth);
                }
            }

            if (resolvedYear == 0 || resolvedMonth == 0)
            {
                var now = DateTime.UtcNow;
                if (resolvedYear == 0) resolvedYear = now.Year;
                if (resolvedMonth == 0) resolvedMonth = now.Month;
            }

            if (string.IsNullOrWhiteSpace(gstr2bJson))
                return (0, 0, null, BadRequest(new { message = "GSTR-2B JSON content is required." }));

            return (resolvedYear, resolvedMonth, gstr2bJson, null);
        }

        [HttpGet("ewaybill/{invoiceId:int}/export-json")]
        public async Task<IActionResult> ExportEWayBillJson(int companyId, int invoiceId)
        {
            if (!User.IsInRole(Roles.SuperAdmin) && companyId != User.GetCompanyId())
                return Forbid();

            try
            {
                var file = await _gstReportService.ExportEWayBillJsonAsync(companyId, invoiceId);
                return File(file.Content, file.ContentType, file.FileName);
            }
            catch (KeyNotFoundException)
            {
                return NotFound(new { message = "Invoice not found." });
            }
        }

        [HttpGet("gstr9")]
        public async Task<ActionResult<Gstr9SummaryDto>> GetGstr9Summary(
            int companyId,
            [FromQuery] DateTime? fromDate = null,
            [FromQuery] DateTime? toDate = null)
        {
            if (!User.IsInRole(Roles.SuperAdmin) && companyId != User.GetCompanyId())
                return Forbid();

            var report = await _gstReportService.GetGstr9SummaryAsync(companyId, fromDate, toDate);
            return Ok(report);
        }

        [HttpGet("gstr9/export-excel")]
        public async Task<IActionResult> ExportGstr9Excel(
            int companyId,
            [FromQuery] DateTime? fromDate = null,
            [FromQuery] DateTime? toDate = null)
        {
            if (!User.IsInRole(Roles.SuperAdmin) && companyId != User.GetCompanyId())
                return Forbid();

            var file = await _gstReportService.ExportGstr9ExcelAsync(companyId, fromDate, toDate);
            return File(file.Content, file.ContentType, file.FileName);
        }

        [HttpGet("tds-tcs-summary")]
        public async Task<ActionResult<TdsTcsSummaryDto>> GetTdsTcsSummary(
            int companyId,
            [FromQuery] DateTime? fromDate = null,
            [FromQuery] DateTime? toDate = null,
            CancellationToken ct = default)
        {
            if (!User.IsInRole(Roles.SuperAdmin) && companyId != User.GetCompanyId())
                return Forbid();
            if (_tdsTcsReportService == null)
                return StatusCode(500, new { message = "TDS/TCS report service is not configured." });

            var report = await _tdsTcsReportService.GetTdsTcsSummaryAsync(companyId, fromDate, toDate, ct);
            return Ok(report);
        }

        [HttpGet("tds-tcs-summary/export-excel")]
        public async Task<IActionResult> ExportTdsTcsExcel(
            int companyId,
            [FromQuery] DateTime? fromDate = null,
            [FromQuery] DateTime? toDate = null,
            CancellationToken ct = default)
        {
            if (!User.IsInRole(Roles.SuperAdmin) && companyId != User.GetCompanyId())
                return Forbid();
            if (_tdsTcsReportService == null)
                return StatusCode(500, new { message = "TDS/TCS report service is not configured." });

            var file = await _tdsTcsReportService.ExportTdsTcsExcelAsync(companyId, fromDate, toDate, ct);
            return File(file.Content, file.ContentType, file.FileName);
        }

        [HttpPost("einvoice/{invoiceId:int}/generate")]
        [Authorize(Policy = "RequireAccountant")]
        public async Task<ActionResult<EInvoiceResponseDto>> GenerateEInvoice(
            int companyId,
            int invoiceId,
            CancellationToken ct)
        {
            if (!User.IsInRole(Roles.SuperAdmin) && companyId != User.GetCompanyId())
                return Forbid();
            if (_eInvoiceService == null)
                return StatusCode(500, new { message = "e-Invoice service is not configured." });

            var username = User.Identity?.Name ?? "System";
            var result = await _eInvoiceService.GenerateEInvoiceAsync(companyId, invoiceId, username, ct);
            return Ok(result);
        }

        [HttpPost("einvoice/{invoiceId:int}/cancel")]
        [Authorize(Policy = "RequireAccountant")]
        public async Task<ActionResult<EInvoiceResponseDto>> CancelEInvoice(
            int companyId,
            int invoiceId,
            [FromBody] EInvoiceCancelRequestDto? request,
            CancellationToken ct)
        {
            if (!User.IsInRole(Roles.SuperAdmin) && companyId != User.GetCompanyId())
                return Forbid();
            if (_eInvoiceService == null)
                return StatusCode(500, new { message = "e-Invoice service is not configured." });

            var username = User.Identity?.Name ?? "System";
            var result = await _eInvoiceService.CancelEInvoiceAsync(
                companyId,
                invoiceId,
                request?.Reason ?? "Cancelled by user",
                username,
                ct);
            return Ok(result);
        }

        [HttpPost("ims/{invoiceId:int}/action")]
        [Authorize(Policy = "RequireAccountant")]
        public async Task<ActionResult<ImsActionResponseDto>> SetImsAction(
            int companyId,
            int invoiceId,
            [FromBody] ImsActionRequestDto request,
            CancellationToken ct)
        {
            if (!User.IsInRole(Roles.SuperAdmin) && companyId != User.GetCompanyId())
                return Forbid();
            if (_eInvoiceService == null)
                return StatusCode(500, new { message = "GST IMS service is not configured." });

            var username = User.Identity?.Name ?? "System";
            var result = await _eInvoiceService.SetImsActionAsync(companyId, invoiceId, request, username, ct);
            return Ok(result);
        }

        private static bool TryGetPropertyCI(JsonElement obj, string name, out JsonElement value)
        {
            if (obj.ValueKind == JsonValueKind.Object)
            {
                if (obj.TryGetProperty(name, out value)) return true;
                foreach (var prop in obj.EnumerateObject())
                {
                    if (string.Equals(prop.Name, name, StringComparison.OrdinalIgnoreCase))
                    {
                        value = prop.Value;
                        return true;
                    }
                }
            }
            value = default;
            return false;
        }

        private static void TryExtractReturnPeriod(JsonElement root, ref int year, ref int month)
        {
            string? rtnprd = null;
            if (TryGetPropertyCI(root, "data", out var dataEl) && dataEl.ValueKind == JsonValueKind.Object &&
                TryGetPropertyCI(dataEl, "rtnprd", out var rpEl))
            {
                rtnprd = rpEl.GetString();
            }
            else if (TryGetPropertyCI(root, "rtnprd", out var topRpEl))
            {
                rtnprd = topRpEl.GetString();
            }

            if (!string.IsNullOrWhiteSpace(rtnprd) && rtnprd.Trim().Length == 6 &&
                int.TryParse(rtnprd.Trim()[..2], out int m) &&
                int.TryParse(rtnprd.Trim()[2..], out int y))
            {
                if (month == 0) month = m;
                if (year == 0) year = y;
            }
        }
    }
}
