using System;
using System.Collections.Generic;
using System.IO;
using System.Security.Claims;
using System.Threading.Tasks;
using CheckBook.API.Extensions;
using CheckBook.Application.Common.DTOs;
using CheckBook.Application.Common.Interfaces;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace CheckBook.API.Controllers.Common
{
    [ApiController]
    [Route("api/attachments")]
    [Authorize(Policy = "RequireViewer")]
    public class AttachmentController(IAttachmentService attachmentService) : ControllerBase
    {
        private readonly IAttachmentService _attachmentService = attachmentService;

        [HttpGet]
        public async Task<ActionResult<List<AttachmentDto>>> List([FromQuery] string entityType, [FromQuery] int entityId)
        {
            var companyId = User.GetCompanyId();
            var items = await _attachmentService.ListAsync(companyId, entityType, entityId);
            return Ok(items);
        }

        [HttpPost("upload")]
        [Authorize(Policy = "RequireOperator")]
        [RequestSizeLimit(15 * 1024 * 1024)]
        public async Task<ActionResult<AttachmentDto>> Upload()
        {
            var companyId = User.GetCompanyId();
            var username = User.FindFirst(ClaimTypes.Name)?.Value ?? "System";

            if (Request.HasFormContentType)
            {
                var form = await Request.ReadFormAsync();
                var entityType = form["entityType"].ToString();
                if (!int.TryParse(form["entityId"].ToString(), out int entityId))
                {
                    return BadRequest(new { message = "Valid entityId is required." });
                }

                var file = form.Files.GetFile("file") ?? (form.Files.Count > 0 ? form.Files[0] : null);
                if (file == null)
                {
                    return BadRequest(new { message = "File is required." });
                }

                if (file.Length > 10L * 1024L * 1024L)
                {
                    return BadRequest(new { message = "File exceeds maximum allowed size of 10 MB." });
                }

                using var ms = new MemoryStream();
                await file.CopyToAsync(ms);
                var result = await _attachmentService.UploadAsync(
                    companyId,
                    entityType,
                    entityId,
                    file.FileName,
                    file.ContentType,
                    ms.ToArray(),
                    username);

                return Ok(result);
            }

            var jsonReq = await Request.ReadFromJsonAsync<AttachmentUploadRequest>();
            if (jsonReq == null || string.IsNullOrWhiteSpace(jsonReq.ContentBase64))
            {
                return BadRequest(new { message = "Invalid upload payload or empty content." });
            }

            byte[] bytes;
            try
            {
                var base64 = jsonReq.ContentBase64.Trim();
                var commaIdx = base64.IndexOf(',');
                if (commaIdx >= 0 && base64[..commaIdx].Contains("base64", StringComparison.OrdinalIgnoreCase))
                {
                    base64 = base64[(commaIdx + 1)..];
                }
                bytes = Convert.FromBase64String(base64);
            }
            catch (FormatException)
            {
                return BadRequest(new { message = "Invalid base64 content." });
            }

            var dto = await _attachmentService.UploadAsync(
                companyId,
                jsonReq.EntityType,
                jsonReq.EntityId,
                jsonReq.FileName,
                jsonReq.ContentType,
                bytes,
                username);

            return Ok(dto);
        }

        [HttpGet("{id}/download")]
        public async Task<IActionResult> Download(int id)
        {
            var companyId = User.GetCompanyId();
            var result = await _attachmentService.DownloadAsync(companyId, id);
            if (result == null)
            {
                return NotFound(new { message = "Attachment not found or access denied." });
            }

            return File(result.Bytes, result.ContentType, result.FileName);
        }

        [HttpDelete("{id}")]
        [Authorize(Policy = "RequireOperator")]
        public async Task<IActionResult> Delete(int id)
        {
            var companyId = User.GetCompanyId();
            var username = User.FindFirst(ClaimTypes.Name)?.Value ?? "System";
            await _attachmentService.DeleteAsync(companyId, id, username);
            return NoContent();
        }
    }
}
