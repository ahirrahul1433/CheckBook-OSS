using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using CheckBook.API.Extensions;
using CheckBook.Application.AI;
using CheckBook.Application.AI.DTOs;
using CheckBook.Domain.AI;
using CheckBook.Domain.Common.Exceptions;
using CheckBook.Infrastructure.AI;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.ModelBinding;

namespace CheckBook.API.Controllers.AI
{
    [ApiController]
    [Route("api/ai")]
    [Authorize]
    public class AiController : ControllerBase
    {
        private readonly IAiDraftService _aiDraftService;
        private readonly IAiCopilotService _copilotService;
        private readonly ICompanyAiSettingsService _settingsService;

        public AiController(
            IAiDraftService aiDraftService,
            IAiCopilotService copilotService,
            ICompanyAiSettingsService settingsService)
        {
            _aiDraftService = aiDraftService;
            _copilotService = copilotService;
            _settingsService = settingsService;
        }

        [HttpGet("settings")]
        [Authorize(Policy = "RequireAdmin")]
        public async Task<ActionResult<CompanyAiSettingsDto>> GetSettings(CancellationToken ct)
        {
            var companyId = User.GetCompanyId();
            var result = await _settingsService.GetSettingsAsync(companyId, ct);
            return Ok(result);
        }

        [HttpPut("settings")]
        [Authorize(Policy = "RequireAdmin")]
        public async Task<ActionResult<CompanyAiSettingsDto>> UpdateSettings(
            [FromBody] UpdateCompanyAiSettingsDto dto,
            CancellationToken ct)
        {
            var companyId = User.GetCompanyId();
            var username = User.Identity?.Name ?? "System";
            var result = await _settingsService.UpdateSettingsAsync(companyId, dto, username, ct);
            return Ok(result);
        }

        [HttpPost("ask")]
        [Authorize(Policy = "RequireViewer")]
        public async Task<ActionResult<AiAskResponseDto>> Ask(
            [FromBody] AiAskRequestDto dto,
            CancellationToken ct)
        {
            var companyId = User.GetCompanyId();
            var businessDate = dto.BusinessDate ?? DateTime.UtcNow.Date;
            var result = await _copilotService.AskAsync(dto, companyId, businessDate, ct);
            return Ok(result);
        }

        [HttpGet("insights")]
        [Authorize(Policy = "RequireViewer")]
        public async Task<ActionResult<AiInsightsResponseDto>> GetInsights(
            [FromQuery] DateTime? businessDate = null,
            CancellationToken ct = default)
        {
            var companyId = User.GetCompanyId();
            var date = businessDate ?? DateTime.UtcNow.Date;
            var result = await _copilotService.GetInsightsAsync(companyId, date, ct);
            return Ok(result);
        }

        [HttpPost("ingest/bank-sms")]
        [Authorize(Policy = "RequireOperator")]
        public async Task<ActionResult<AiDraftResponseDto>> IngestBankSms(
            [FromBody] BankSmsIngestDto dto,
            CancellationToken ct)
        {
            var companyId = User.GetCompanyId();
            var username = User.Identity?.Name ?? "System";
            var result = await _aiDraftService.IngestBankSmsAsync(dto, companyId, username, ct);
            return Ok(result);
        }

        [HttpPost("ingest/order-text")]
        [Authorize(Policy = "RequireOperator")]
        public async Task<ActionResult<AiDraftResponseDto>> IngestOrderText(
            [FromBody] OrderTextIngestDto dto,
            CancellationToken ct)
        {
            var companyId = User.GetCompanyId();
            var username = User.Identity?.Name ?? "System";
            var result = await _aiDraftService.IngestOrderTextAsync(dto, companyId, username, ct);
            return Ok(result);
        }

        [HttpPost("ingest/call-audio")]
        [Authorize(Policy = "RequireOperator")]
        [Consumes("multipart/form-data")]
        [RequestSizeLimit(AiDraftService.MaxMediaSizeBytes + 1024 * 1024)]
        public async Task<ActionResult<AiDraftResponseDto>> IngestCallAudio(
            [FromForm] CallAudioUploadRequest request,
            CancellationToken ct)
        {
            if (request.File == null || request.File.Length == 0)
                return BadRequest(new { message = "Audio file is required." });

            if (request.File.Length > AiDraftService.MaxMediaSizeBytes)
                return BadRequest(new { message = "Audio file exceeds maximum size of 15 MB." });

            byte[] bytes;
            using (var ms = new MemoryStream((int)request.File.Length))
            {
                await request.File.CopyToAsync(ms, ct);
                bytes = ms.ToArray();
            }

            var companyId = User.GetCompanyId();
            var username = User.Identity?.Name ?? "System";
            var dto = new CallAudioIngestDto
            {
                AudioBytes = bytes,
                MimeType = request.File.ContentType ?? string.Empty,
                FileName = request.File.FileName,
                CallerPhone = request.CallerPhone,
                ReceivedAt = request.ReceivedAt
            };

            var result = await _aiDraftService.IngestCallAudioAsync(dto, companyId, username, ct);
            return Ok(result);
        }

        [HttpPost("ingest/bill-image")]
        [Authorize(Policy = "RequireOperator")]
        [Consumes("multipart/form-data")]
        [RequestSizeLimit(AiDraftService.MaxMediaSizeBytes + 1024 * 1024)]
        public async Task<ActionResult<AiDraftResponseDto>> IngestBillImage(
            [FromForm] BillImageUploadRequest request,
            CancellationToken ct)
        {
            if (request.File == null || request.File.Length == 0)
                return BadRequest(new { message = "Bill image or PDF file is required." });

            if (request.File.Length > AiDraftService.MaxMediaSizeBytes)
                return BadRequest(new { message = "Bill file exceeds maximum size of 15 MB." });

            byte[] bytes;
            using (var ms = new MemoryStream((int)request.File.Length))
            {
                await request.File.CopyToAsync(ms, ct);
                bytes = ms.ToArray();
            }

            var companyId = User.GetCompanyId();
            var username = User.Identity?.Name ?? "System";
            var dto = new BillImageIngestDto
            {
                FileBytes = bytes,
                MimeType = request.File.ContentType ?? string.Empty,
                FileName = request.File.FileName,
                ReceivedAt = request.ReceivedAt
            };

            var result = await _aiDraftService.IngestBillImageAsync(dto, companyId, username, ct);
            return Ok(result);
        }

        public class CallAudioUploadRequest
        {
            public IFormFile? File { get; set; }
            public string? CallerPhone { get; set; }
            public DateTime? ReceivedAt { get; set; }
        }

        public class BillImageUploadRequest
        {
            public IFormFile? File { get; set; }
            public DateTime? ReceivedAt { get; set; }
        }

        [HttpPost("ingest/bank-statement")]
        [Authorize(Policy = "RequireOperator")]
        [Consumes("multipart/form-data")]
        [RequestSizeLimit(AiDraftService.MaxMediaSizeBytes + 1024 * 1024)]
        public async Task<ActionResult<BankStatementIngestResponseDto>> IngestBankStatement(
            [FromForm] BankStatementUploadRequest request,
            CancellationToken ct)
        {
            if (request.File == null || request.File.Length == 0)
                return BadRequest(new { message = "Bank statement CSV or PDF file is required." });

            if (request.File.Length > AiDraftService.MaxMediaSizeBytes)
                return BadRequest(new { message = "Bank statement file exceeds maximum size of 15 MB." });

            byte[] bytes;
            using (var ms = new MemoryStream((int)request.File.Length))
            {
                await request.File.CopyToAsync(ms, ct);
                bytes = ms.ToArray();
            }

            var companyId = User.GetCompanyId();
            var username = User.Identity?.Name ?? "System";
            var dto = new BankStatementIngestDto
            {
                FileBytes = bytes,
                MimeType = request.File.ContentType ?? string.Empty,
                FileName = request.File.FileName
            };

            var result = await _aiDraftService.IngestBankStatementAsync(dto, companyId, username, ct);
            return Ok(result);
        }

        [HttpGet("anomalies")]
        [Authorize(Policy = "RequireViewer")]
        public async Task<ActionResult<IReadOnlyList<AiAnomalyAlertDto>>> GetAnomalies(CancellationToken ct = default)
        {
            var companyId = User.GetCompanyId();
            var result = await _copilotService.GetAnomaliesAsync(companyId, ct);
            return Ok(result);
        }

        public class BankStatementUploadRequest
        {
            public IFormFile? File { get; set; }
        }

        [HttpGet("drafts")]
        [Authorize(Policy = "RequireViewer")]
        public async Task<ActionResult<IReadOnlyList<AiDraftResponseDto>>> GetDrafts(
            [FromQuery] AiDraftStatus? status = null,
            [FromQuery] AiDraftSourceType? sourceType = null,
            CancellationToken ct = default)
        {
            var companyId = User.GetCompanyId();
            var result = await _aiDraftService.GetDraftsAsync(companyId, status, sourceType, ct);
            return Ok(result);
        }

        [HttpPost("drafts/{id:int}/approve")]
        [Authorize(Policy = "RequireAccountant")]
        public async Task<ActionResult<AiDraftResponseDto>> ApproveDraft(
            int id,
            [FromBody(EmptyBodyBehavior = EmptyBodyBehavior.Allow)] AiDraftApproveDto? dto = null,
            CancellationToken ct = default)
        {
            var companyId = User.GetCompanyId();
            var username = User.Identity?.Name ?? "System";
            var result = await _aiDraftService.ApproveDraftAsync(id, companyId, username, dto?.EditedPayloadJson, ct);
            return Ok(result);
        }

        [HttpPost("drafts/{id:int}/reject")]
        [Authorize(Policy = "RequireAccountant")]
        public async Task<ActionResult<AiDraftResponseDto>> RejectDraft(
            int id,
            [FromBody(EmptyBodyBehavior = EmptyBodyBehavior.Allow)] AiDraftRejectDto? dto = null,
            CancellationToken ct = default)
        {
            var companyId = User.GetCompanyId();
            var username = User.Identity?.Name ?? "System";
            var result = await _aiDraftService.RejectDraftAsync(id, companyId, username, dto?.Reason, ct);
            return Ok(result);
        }
    }
}
