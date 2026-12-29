using CheckBook.Application.Administration.DTOs;
using CheckBook.Application.Administration.Exceptions;
using CheckBook.Application.Administration.Interfaces;
using CheckBook.Domain.Common;
using CheckBook.Domain.Common.Exceptions;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using System;
using System.Collections.Generic;
using System.IO;
using System.Threading.Tasks;

namespace CheckBook.API.Controllers.Administration
{
    [ApiController]
    [Route("api/[controller]")]
    [Authorize(Policy = "RequireSuperAdmin")]
    [EnableRateLimiting("auth-sensitive")]
    public class BackupController(IDatabaseBackupService backupService) : ControllerBase
    {
        private readonly IDatabaseBackupService _backupService = backupService;

        private int? TryGetCompanyId()
            => int.TryParse(User.FindFirst("CompanyId")?.Value, out var cid) && cid > 0 ? cid : null;

        [HttpGet("list")]
        public async Task<ActionResult<List<BackupFileDto>>> ListBackups()
        {
            var files = await _backupService.ListBackupsAsync();
            return Ok(files);
        }

        [HttpPost("create")]
        public async Task<ActionResult<BackupFileDto>> CreateBackup()
        {
            try
            {
                string username = User.Identity?.Name ?? "System";
                var created = await _backupService.CreateBackupAsync(null, username);
                return Ok(created);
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
                    message = "Database backup timed out. Try again or increase Backup:ProcessTimeoutSeconds.",
                    errorCode = "BACKUP_TIMEOUT"
                });
            }
            catch (InvalidOperationException)
            {
                return BadRequest(new { message = "Database backup could not be completed. Check server logs for details." });
            }
        }

        [HttpPost("create-and-download")]
        public async Task<IActionResult> CreateAndDownloadZipBackup()
        {
            try
            {
                string username = User.Identity?.Name ?? "System";
                var created = await _backupService.CreateBackupAsync(null, username);
                var (fullPath, resolvedName, contentType) = _backupService.ResolveBackupFileForDownload(created.FileName);
                return PhysicalFile(fullPath, contentType, resolvedName, enableRangeProcessing: true);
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
                    message = "Database backup timed out. Try again or increase Backup:ProcessTimeoutSeconds.",
                    errorCode = "BACKUP_TIMEOUT"
                });
            }
            catch (InvalidOperationException)
            {
                return BadRequest(new { message = "Database backup could not be completed. Check server logs for details." });
            }
        }

        [HttpGet("download/{fileName}")]
        public Task<IActionResult> DownloadBackup(string fileName)
        {
            return Task.FromResult(DownloadByIdentifier(fileName));
        }

        [HttpGet("download")]
        [HttpGet("download-zip")]
        public Task<IActionResult> DownloadBackupByQuery([FromQuery] string path)
        {
            return Task.FromResult(DownloadByIdentifier(path));
        }

        [HttpPost("verify")]
        public async Task<ActionResult<BackupVerificationResultDto>> VerifyBackup([FromBody] BackupVerifyRequestDto request)
        {
            if (request == null || string.IsNullOrWhiteSpace(request.FileName))
            {
                return BadRequest(new { message = "Backup fileName is required." });
            }

            try
            {
                var result = await _backupService.VerifyBackupAsync(request.FileName);
                return Ok(result);
            }
            catch (ArgumentException)
            {
                return BadRequest(new { message = "Invalid backup file identifier." });
            }
            catch (FileNotFoundException)
            {
                return NotFound(new { message = "Backup file not found." });
            }
        }

        [HttpGet("verify")]
        public async Task<ActionResult<BackupVerificationResultDto>> VerifyBackupByQuery([FromQuery] string path)
        {
            if (string.IsNullOrWhiteSpace(path))
            {
                return BadRequest(new { message = "Backup path is required." });
            }

            try
            {
                var result = await _backupService.VerifyBackupAsync(path);
                return Ok(result);
            }
            catch (ArgumentException)
            {
                return BadRequest(new { message = "Invalid backup file identifier." });
            }
            catch (FileNotFoundException)
            {
                return NotFound(new { message = "Backup file not found." });
            }
        }

        [HttpPost("restore")]
        [Authorize(Roles = Roles.SuperAdmin)]
        public async Task<ActionResult<BackupRestoreResultDto>> RestoreBackup([FromBody] BackupRestoreRequestDto request)
        {
            if (request == null || !request.ConfirmOverwrite)
            {
                return BadRequest(new { message = "Restore requires confirmOverwrite = true." });
            }

            try
            {
                int? companyId = TryGetCompanyId();
                string username = User.Identity?.Name ?? "System";
                var result = await _backupService.RestoreBackupAsync(request.FileName, request.ConfirmOverwrite, companyId, username);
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
                return BadRequest(new { message = "Invalid backup restore request." });
            }
            catch (FileNotFoundException)
            {
                return NotFound(new { message = "Backup file not found." });
            }
            catch (InvalidOperationException)
            {
                return BadRequest(new { message = "Database restore could not be completed. Verify integrity and check server logs." });
            }
        }

        private IActionResult DownloadByIdentifier(string fileIdentifier)
        {
            try
            {
                var (fullPath, resolvedName, contentType) = _backupService.ResolveBackupFileForDownload(fileIdentifier);
                return PhysicalFile(fullPath, contentType, resolvedName, enableRangeProcessing: true);
            }
            catch (ArgumentException)
            {
                return BadRequest(new { message = "Invalid backup file identifier." });
            }
            catch (FileNotFoundException)
            {
                return NotFound(new { message = "Backup file not found." });
            }
        }
    }
}
