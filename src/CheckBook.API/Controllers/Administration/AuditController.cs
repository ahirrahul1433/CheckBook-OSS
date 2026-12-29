using CheckBook.API.Extensions;
using CheckBook.Application.Common.Interfaces;
using CheckBook.Application.Masters.DTOs;
using CheckBook.Domain.Audit;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using System;
using System.Collections.Generic;
using System.Threading.Tasks;

namespace CheckBook.API.Controllers.Administration
{
    [ApiController]
    [Route("api/[controller]")]
    [Authorize(Policy = "RequireAdmin")]
    public class AuditController : ControllerBase
    {
        private readonly IAuditService _auditService;
        private readonly IMcaEditLogService? _mcaEditLogService;

        [Microsoft.Extensions.DependencyInjection.ActivatorUtilitiesConstructor]
        public AuditController(IAuditService auditService, IMcaEditLogService mcaEditLogService)
        {
            _auditService = auditService;
            _mcaEditLogService = mcaEditLogService;
        }

        public AuditController(IAuditService auditService)
        {
            _auditService = auditService;
        }

        [HttpGet("edit-log")]
        public async Task<ActionResult<IEnumerable<AuditEditLogDto>>> GetEditLog(
            [FromQuery] string? entityType = null,
            [FromQuery] string? username = null,
            [FromQuery] DateTime? fromDate = null,
            [FromQuery] DateTime? toDate = null,
            [FromQuery] int page = 1,
            [FromQuery] int pageSize = 50)
        {
            if (_mcaEditLogService == null)
                return StatusCode(500, new { message = "MCA Edit Log service is not configured." });

            var companyId = User.GetCompanyId();
            var logs = await _mcaEditLogService.GetEditLogsAsync(
                companyId,
                entityType,
                username,
                fromDate,
                toDate,
                page,
                pageSize);
            return Ok(logs);
        }

        [HttpGet("edit-log/export-excel")]
        public async Task<IActionResult> ExportEditLogExcel(
            [FromQuery] string? entityType = null,
            [FromQuery] string? username = null,
            [FromQuery] DateTime? fromDate = null,
            [FromQuery] DateTime? toDate = null)
        {
            if (_mcaEditLogService == null)
                return StatusCode(500, new { message = "MCA Edit Log service is not configured." });

            var companyId = User.GetCompanyId();
            var bytes = await _mcaEditLogService.ExportEditLogExcelAsync(
                companyId,
                entityType,
                username,
                fromDate,
                toDate);

            return File(
                bytes,
                "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet",
                "MCA_Edit_Log.xlsx");
        }
    }
}
