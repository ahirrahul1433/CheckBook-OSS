using CheckBook.API.Extensions;
using CheckBook.Application.Common.DTOs;
using CheckBook.Application.Common.Interfaces;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using System.Collections.Generic;
using System.Security.Claims;
using System.Threading.Tasks;

namespace CheckBook.API.Controllers.Common
{
    [ApiController]
    [Route("api/approvals")]
    [Authorize]
    public class ApprovalController(IApprovalService approvalService) : ControllerBase
    {
        private readonly IApprovalService _approvalService = approvalService;

        [HttpGet]
        [Authorize(Policy = "RequireViewer")]
        public async Task<ActionResult<List<ApprovalRequestDto>>> GetApprovals([FromQuery] string? status = "Pending")
        {
            var companyId = User.GetCompanyId();
            var items = await _approvalService.GetApprovalsAsync(companyId, status);
            return Ok(items);
        }

        [HttpPost]
        [Authorize(Policy = "RequireOperator")]
        public async Task<ActionResult<ApprovalRequestDto>> Create([FromBody] ApprovalCreateDto dto)
        {
            var companyId = User.GetCompanyId();
            var username = User.FindFirst(ClaimTypes.Name)?.Value ?? "Operator";
            var created = await _approvalService.CreateAsync(companyId, username, dto);
            return Ok(created);
        }

        [HttpPost("{id:int}/approve")]
        [Authorize(Policy = "RequireAdmin")]
        public async Task<ActionResult<ApprovalRequestDto>> Approve(int id, [FromBody] ApprovalDecisionDto? dto = null)
        {
            var companyId = User.GetCompanyId();
            var username = User.FindFirst(ClaimTypes.Name)?.Value ?? "Admin";
            var updated = await _approvalService.ApproveAsync(id, companyId, username, dto?.ReviewNotes);
            return Ok(updated);
        }

        [HttpPost("{id:int}/reject")]
        [Authorize(Policy = "RequireAdmin")]
        public async Task<ActionResult<ApprovalRequestDto>> Reject(int id, [FromBody] ApprovalDecisionDto? dto = null)
        {
            var companyId = User.GetCompanyId();
            var username = User.FindFirst(ClaimTypes.Name)?.Value ?? "Admin";
            var updated = await _approvalService.RejectAsync(id, companyId, username, dto?.ReviewNotes);
            return Ok(updated);
        }
    }
}
