using CheckBook.Application.Administration.DTOs;
using CheckBook.Application.Administration.Interfaces;
using CheckBook.Application.Common.Interfaces;
using CheckBook.Domain.Common;
using CheckBook.Domain.Common.Exceptions;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using System;
using System.Threading;
using System.Threading.Tasks;

namespace CheckBook.API.Controllers.Administration
{
    [ApiController]
    [Route("api/backup/company")]
    [EnableRateLimiting("auth-sensitive")]
    public class CompanyBackupController(
        ICompanyBackupService companyBackupService,
        ICurrentUserService currentUserService) : ControllerBase
    {
        private const long MaxUploadBytes = 52_428_800L; // 50 MB

        private readonly ICompanyBackupService _companyBackupService = companyBackupService;
        private readonly ICurrentUserService _currentUserService = currentUserService;

        [HttpGet("{companyId:int}/export")]
        [Authorize(Policy = "RequireAdmin")]
        public async Task<IActionResult> ExportCompanyBackup(
            int companyId,
            CancellationToken cancellationToken)
        {
            if (!string.Equals(_currentUserService.Role, Roles.SuperAdmin, StringComparison.Ordinal) &&
                companyId != _currentUserService.CompanyId)
            {
                return Forbid();
            }

            try
            {
                var (zipBytes, fileName) = await _companyBackupService.ExportCompanyZipAsync(
                    companyId,
                    cancellationToken);

                return File(zipBytes, "application/zip", fileName);
            }
            catch (BusinessException ex)
            {
                return StatusCode(ex.HttpStatusCode, new
                {
                    message = ex.Message,
                    errorCode = ex.ErrorCode
                });
            }
        }

        [HttpPost("restore")]
        [Authorize(Policy = "RequireSuperAdmin")]
        [RequestSizeLimit(MaxUploadBytes)]
        [RequestFormLimits(MultipartBodyLengthLimit = MaxUploadBytes)]
        public async Task<ActionResult<CompanyRestoreResultDto>> RestoreCompanyBackup(
            IFormFile? file,
            [FromForm] CompanyRestoreMode mode = CompanyRestoreMode.RestoreAsNew,
            [FromForm] int? targetCompanyId = null,
            [FromForm] string? overrideCompanyName = null,
            CancellationToken cancellationToken = default)
        {
            if (file == null || file.Length == 0)
            {
                return BadRequest(new
                {
                    message = "A non-empty .zip backup file is required.",
                    errorCode = "INVALID_BACKUP_ARCHIVE"
                });
            }

            if (file.Length > MaxUploadBytes)
            {
                return BadRequest(new
                {
                    message = "Backup archive exceeds maximum allowed size of 50 MB.",
                    errorCode = "BACKUP_TOO_LARGE"
                });
            }

            try
            {
                await using var stream = file.OpenReadStream();
                var result = await _companyBackupService.RestoreCompanyZipAsync(
                    stream,
                    mode,
                    targetCompanyId,
                    overrideCompanyName,
                    cancellationToken);

                return Ok(result);
            }
            catch (BusinessException ex)
            {
                return StatusCode(ex.HttpStatusCode, new
                {
                    message = ex.Message,
                    errorCode = ex.ErrorCode
                });
            }
        }
    }
}
