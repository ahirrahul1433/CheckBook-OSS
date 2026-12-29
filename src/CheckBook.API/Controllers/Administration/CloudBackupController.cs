using CheckBook.Application.Administration.DTOs;
using CheckBook.Application.Administration.Exceptions;
using CheckBook.Application.Administration.Interfaces;
using CheckBook.Domain.Common.Exceptions;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.Extensions.Configuration;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace CheckBook.API.Controllers.Administration
{
    [ApiController]
    [Route("api/backup/cloud")]
    [Authorize]
    [EnableRateLimiting("auth-sensitive")]
    public class CloudBackupController(
        ICloudBackupService cloudBackupService,
        IConfiguration configuration) : ControllerBase
    {
        public const string CronSecretHeaderName = "X-Backup-Cron-Secret";

        private readonly ICloudBackupService _cloudBackupService = cloudBackupService;
        private readonly IConfiguration _configuration = configuration;

        private int? TryGetCompanyId()
            => int.TryParse(User.FindFirst("CompanyId")?.Value, out var cid) && cid > 0 ? cid : null;

        [HttpGet("status")]
        [Authorize(Policy = "RequireSuperAdmin")]
        public async Task<ActionResult<CloudBackupStatusDto>> GetStatus(CancellationToken cancellationToken)
        {
            var status = await _cloudBackupService.GetStatusAsync(cancellationToken);
            return Ok(status);
        }

        [HttpGet("history")]
        [Authorize(Policy = "RequireSuperAdmin")]
        public async Task<ActionResult<List<CloudBackupRecordDto>>> GetHistory(
            [FromQuery] int limit = 100,
            CancellationToken cancellationToken = default)
        {
            var history = await _cloudBackupService.GetHistoryAsync(limit, cancellationToken);
            return Ok(history);
        }

        [HttpGet("check-sync")]
        [Authorize(Policy = "RequireSuperAdmin")]
        public async Task<ActionResult<CloudBackupSyncCheckDto>> CheckSync(CancellationToken cancellationToken)
        {
            var result = await _cloudBackupService.CheckSyncAsync(cancellationToken);
            return Ok(result);
        }

        [HttpPost("shutdown-backup")]
        public async Task<ActionResult<CloudBackupShutdownResultDto>> RunShutdownBackup(CancellationToken cancellationToken)
        {
            try
            {
                string username = User.Identity?.Name ?? "SuperAdmin";
                var result = await _cloudBackupService.RunShutdownBackupAsync(username, cancellationToken);
                return Ok(result);
            }
            catch (BusinessException ex)
            {
                return StatusCode(ex.HttpStatusCode, new { message = ex.Message, errorCode = ex.ErrorCode });
            }
        }

        [HttpPost("process-pending")]
        public async Task<IActionResult> ProcessPendingUploads(CancellationToken cancellationToken)
        {
            string username = User.Identity?.Name ?? "SuperAdmin";
            int uploaded = await _cloudBackupService.ProcessPendingUploadsAsync(username, cancellationToken);
            return Ok(new { uploadedCount = uploaded });
        }

        [HttpGet("workspace-key")]
        [Authorize(Policy = "RequireSuperAdmin")]
        public async Task<ActionResult<WorkspaceKeyStatusDto>> GetWorkspaceKeyStatus(CancellationToken cancellationToken)
        {
            var status = await _cloudBackupService.GetWorkspaceKeyStatusAsync(cancellationToken);
            return Ok(status);
        }

        [HttpPost("workspace-key")]
        [Authorize(Policy = "RequireSuperAdmin")]
        public async Task<ActionResult<WorkspaceKeyStatusDto>> ProvisionWorkspaceKey(
            [FromBody] WorkspaceKeyProvisionRequestDto request,
            CancellationToken cancellationToken)
        {
            try
            {
                string username = User.Identity?.Name ?? "SuperAdmin";
                var status = await _cloudBackupService.ProvisionWorkspaceKeyAsync(request, username, cancellationToken);
                return Ok(status);
            }
            catch (BusinessException ex)
            {
                return StatusCode(ex.HttpStatusCode, new { message = ex.Message, errorCode = ex.ErrorCode });
            }
        }

        [HttpGet("oauth/start")]
        [Authorize(Policy = "RequireSuperAdmin")]
        public async Task<ActionResult<CloudBackupOAuthStartDto>> StartOAuth(CancellationToken cancellationToken)
        {
            try
            {
                string username = User.Identity?.Name ?? "SuperAdmin";
                var result = await _cloudBackupService.BuildOAuthStartUrlAsync(username, cancellationToken);
                return Ok(result);
            }
            catch (BusinessException ex)
            {
                return StatusCode(ex.HttpStatusCode, new { message = ex.Message, errorCode = ex.ErrorCode });
            }
        }

        [HttpGet("oauth/callback")]
        [AllowAnonymous]
        public async Task<IActionResult> OAuthCallback(
            [FromQuery] string? code,
            [FromQuery] string? state,
            [FromQuery] string? error,
            CancellationToken cancellationToken)
        {
            if (!string.IsNullOrWhiteSpace(error))
            {
                return BuildHtmlResult(
                    StatusCodes.Status400BadRequest,
                    "Google Drive Connection Cancelled",
                    $"Google authorization returned an error: {WebUtility.HtmlEncode(error)}");
            }

            if (string.IsNullOrWhiteSpace(code) || string.IsNullOrWhiteSpace(state))
            {
                return BuildHtmlResult(
                    StatusCodes.Status400BadRequest,
                    "Invalid OAuth Callback",
                    "Missing authorization code or state parameter.");
            }

            try
            {
                await _cloudBackupService.CompleteOAuthCallbackAsync(code, state, cancellationToken);
                string? configuredRedirect = _configuration["GoogleDrive:PostConnectRedirectUrl"];
                string redirectTarget = !string.IsNullOrWhiteSpace(configuredRedirect) && configuredRedirect.StartsWith('/')
                    ? configuredRedirect
                    : "/#/app";
                return Redirect(redirectTarget);
            }
            catch (BusinessException ex)
            {
                return BuildHtmlResult(
                    ex.HttpStatusCode,
                    "Google Drive Connection Failed",
                    WebUtility.HtmlEncode(ex.Message));
            }
        }

        [HttpPost("disconnect")]
        [Authorize(Policy = "RequireSuperAdmin")]
        public async Task<IActionResult> Disconnect(CancellationToken cancellationToken)
        {
            string username = User.Identity?.Name ?? "SuperAdmin";
            await _cloudBackupService.DisconnectAsync(username, cancellationToken);
            return Ok(new { message = "Google Drive cloud backup disconnected." });
        }

        [HttpPost("run")]
        [Authorize(Policy = "RequireSuperAdmin")]
        public async Task<IActionResult> RunBackup(CancellationToken cancellationToken)
        {
            try
            {
                string username = User.Identity?.Name ?? "SuperAdmin";
                var record = await _cloudBackupService.RunBackupAsync("Manual", username, cancellationToken);
                return Ok(record);
            }
            catch (BackupToolUnavailableException ex)
            {
                return StatusCode(StatusCodes.Status503ServiceUnavailable, new
                {
                    message = ex.Message,
                    errorCode = "PG_TOOL_UNAVAILABLE"
                });
            }
            catch (BusinessException ex)
            {
                return StatusCode(ex.HttpStatusCode, new
                {
                    message = ex.Message,
                    errorCode = ex.ErrorCode
                });
            }
            catch (TimeoutException)
            {
                return StatusCode(StatusCodes.Status504GatewayTimeout, new
                {
                    message = "Cloud backup timed out. Check server logs for details.",
                    errorCode = "BACKUP_TIMEOUT"
                });
            }
            catch (InvalidOperationException)
            {
                return BadRequest(new
                {
                    message = "Cloud backup could not be completed. Check server logs for details.",
                    errorCode = "CLOUD_BACKUP_FAILED"
                });
            }
        }

        [HttpPost("restore/{recordId:int}")]
        [Authorize(Policy = "RequireSuperAdmin")]
        public async Task<IActionResult> Restore(
            int recordId,
            [FromBody] CloudBackupRestoreRequestDto? request,
            CancellationToken cancellationToken)
        {
            if (request == null || !request.ConfirmOverwrite)
            {
                return BadRequest(new { message = "Restore requires confirmOverwrite = true." });
            }

            try
            {
                int? companyId = TryGetCompanyId();
                string username = User.Identity?.Name ?? "SuperAdmin";
                var result = await _cloudBackupService.RestoreAsync(
                    recordId,
                    request.ConfirmOverwrite,
                    companyId,
                    username,
                    cancellationToken);
                return Ok(result);
            }
            catch (KeyNotFoundException)
            {
                return NotFound(new { message = "Cloud backup record not found." });
            }
            catch (BackupToolUnavailableException ex)
            {
                return StatusCode(StatusCodes.Status503ServiceUnavailable, new
                {
                    message = ex.Message,
                    errorCode = "PG_TOOL_UNAVAILABLE"
                });
            }
            catch (BusinessException ex)
            {
                return StatusCode(ex.HttpStatusCode, new
                {
                    message = ex.Message,
                    errorCode = ex.ErrorCode
                });
            }
            catch (TimeoutException)
            {
                return StatusCode(StatusCodes.Status504GatewayTimeout, new
                {
                    message = "Database restore timed out. Check server logs for details.",
                    errorCode = "RESTORE_TIMEOUT"
                });
            }
            catch (ArgumentException)
            {
                return BadRequest(new { message = "Invalid cloud backup restore request." });
            }
            catch (InvalidOperationException)
            {
                return BadRequest(new { message = "Cloud backup restore could not be completed. Verify integrity and check server logs." });
            }
        }

        [HttpPost("restore-remote/{driveFileId}")]
        [Authorize(Policy = "RequireSuperAdmin")]
        public async Task<IActionResult> RestoreRemote(
            string driveFileId,
            [FromBody] CloudBackupRestoreRequestDto? request,
            CancellationToken cancellationToken)
        {
            if (request == null || !request.ConfirmOverwrite)
            {
                return BadRequest(new { message = "Restore requires confirmOverwrite = true." });
            }

            try
            {
                int? companyId = TryGetCompanyId();
                string username = User.Identity?.Name ?? "SuperAdmin";
                var result = await _cloudBackupService.RestoreRemoteAsync(
                    driveFileId,
                    request.ConfirmOverwrite,
                    companyId,
                    username,
                    request.ForceOverwriteConflict,
                    cancellationToken);
                return Ok(result);
            }
            catch (BackupToolUnavailableException ex)
            {
                return StatusCode(StatusCodes.Status503ServiceUnavailable, new
                {
                    message = ex.Message,
                    errorCode = "PG_TOOL_UNAVAILABLE"
                });
            }
            catch (BusinessException ex)
            {
                return StatusCode(ex.HttpStatusCode, new
                {
                    message = ex.Message,
                    errorCode = ex.ErrorCode
                });
            }
            catch (TimeoutException)
            {
                return StatusCode(StatusCodes.Status504GatewayTimeout, new
                {
                    message = "Database restore timed out. Check server logs for details.",
                    errorCode = "RESTORE_TIMEOUT"
                });
            }
            catch (ArgumentException)
            {
                return BadRequest(new { message = "Invalid remote cloud backup restore request." });
            }
            catch (InvalidOperationException)
            {
                return BadRequest(new { message = "Remote cloud backup restore could not be completed. Verify integrity and check server logs." });
            }
        }

        [HttpPost("scheduled-run")]
        [AllowAnonymous]
        public async Task<IActionResult> ScheduledRun(CancellationToken cancellationToken)
        {
            if (!ValidateCronSecret())
            {
                return Unauthorized(new
                {
                    message = "Invalid or missing backup cron secret.",
                    errorCode = "INVALID_CRON_SECRET"
                });
            }

            try
            {
                var result = await _cloudBackupService.RunScheduledCronBackupAsync(cancellationToken);
                return Ok(result);
            }
            catch (BackupToolUnavailableException ex)
            {
                return StatusCode(StatusCodes.Status503ServiceUnavailable, new
                {
                    message = ex.Message,
                    errorCode = "PG_TOOL_UNAVAILABLE"
                });
            }
            catch (BusinessException ex)
            {
                return StatusCode(ex.HttpStatusCode, new
                {
                    message = ex.Message,
                    errorCode = ex.ErrorCode
                });
            }
            catch (TimeoutException)
            {
                return StatusCode(StatusCodes.Status504GatewayTimeout, new
                {
                    message = "Scheduled cloud backup timed out.",
                    errorCode = "BACKUP_TIMEOUT"
                });
            }
            catch (InvalidOperationException)
            {
                return StatusCode(StatusCodes.Status500InternalServerError, new
                {
                    message = "Scheduled cloud backup failed. Check server logs for details.",
                    errorCode = "CLOUD_BACKUP_FAILED"
                });
            }
        }

        private bool ValidateCronSecret()
        {
            string? expectedSecret = _configuration["Backup:CronSecret"]
                ?? _configuration["CHECKBOOK_BACKUP_CRON_SECRET"]
                ?? Environment.GetEnvironmentVariable("CHECKBOOK_BACKUP_CRON_SECRET");

            if (string.IsNullOrWhiteSpace(expectedSecret))
            {
                return false;
            }

            if (!Request.Headers.TryGetValue(CronSecretHeaderName, out var headerValues))
            {
                return false;
            }

            string? providedSecret = headerValues.FirstOrDefault();
            if (string.IsNullOrWhiteSpace(providedSecret))
            {
                return false;
            }

            byte[] expectedHash = SHA256.HashData(Encoding.UTF8.GetBytes(expectedSecret.Trim()));
            byte[] providedHash = SHA256.HashData(Encoding.UTF8.GetBytes(providedSecret.Trim()));
            return CryptographicOperations.FixedTimeEquals(expectedHash, providedHash);
        }

        private static ContentResult BuildHtmlResult(int statusCode, string title, string bodyMessage)
        {
            string html = $$"""
                <!DOCTYPE html>
                <html lang="en">
                <head>
                  <meta charset="utf-8" />
                  <meta name="viewport" content="width=device-width, initial-scale=1" />
                  <title>{{WebUtility.HtmlEncode(title)}}</title>
                  <style>
                    body { font-family: system-ui, -apple-system, sans-serif; background: #f8fafc; color: #0f172a; display: flex; align-items: center; justify-content: center; min-height: 100vh; margin: 0; }
                    .card { background: #fff; border: 1px solid #e2e8f0; border-radius: 12px; padding: 24px 28px; max-width: 460px; box-shadow: 0 4px 16px rgba(15,23,42,0.06); }
                    h1 { font-size: 18px; margin: 0 0 10px; }
                    p { font-size: 14px; color: #475569; margin: 0 0 18px; line-height: 1.5; }
                    a { display: inline-block; background: #1e293b; color: #fff; text-decoration: none; padding: 8px 14px; border-radius: 8px; font-size: 13px; }
                  </style>
                </head>
                <body>
                  <div class="card">
                    <h1>{{WebUtility.HtmlEncode(title)}}</h1>
                    <p>{{bodyMessage}}</p>
                    <a href="/#/app">Return to CheckBook ERP</a>
                  </div>
                </body>
                </html>
                """;

            return new ContentResult
            {
                StatusCode = statusCode,
                ContentType = "text/html; charset=utf-8",
                Content = html
            };
        }
    }
}
