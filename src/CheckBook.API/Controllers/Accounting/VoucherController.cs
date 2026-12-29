using CheckBook.Application.Security.DTOs;
using CheckBook.Application.Inventory.DTOs;
using CheckBook.Application.Sales.DTOs;
using CheckBook.Application.Accounting.DTOs;
using CheckBook.Application.Masters.DTOs;
using CheckBook.Application.Security.Interfaces;
using CheckBook.Application.Reports.Accounting.Interfaces;
using CheckBook.Application.Reports.Accounting.DTOs;
using CheckBook.Application.Accounting.Interfaces;
using CheckBook.Application.Sales.Interfaces;
using CheckBook.Application.Inventory.Interfaces;
using CheckBook.Application.Common.DTOs;
using CheckBook.Application.Common.Interfaces;
using CheckBook.API.Extensions;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using System.Security.Claims;
using System.Threading.Tasks;

namespace CheckBook.API.Controllers.Accounting
{
    [ApiController]
    [Route("api/[controller]")]
    [Authorize(Policy = "RequireViewer")]
    public class VoucherController(IVoucherService voucherService) : ControllerBase
    {
        private readonly IVoucherService _voucherService = voucherService;

        [HttpGet]
        public async Task<ActionResult<IEnumerable<VoucherResponseDto>>> GetVouchers(
            [FromQuery] DateTime? fromDate = null,
            [FromQuery] DateTime? toDate = null,
            [FromQuery] string? voucherType = null,
            [FromQuery] CheckBook.Domain.Accounting.JournalStatus? status = null,
            [FromQuery] bool summaryOnly = false,
            [FromQuery] bool excludeInvoiceJournals = false)
        {
            var companyId = User.GetCompanyId();
            var result = await _voucherService.GetVouchersAsync(
                companyId,
                fromDate,
                toDate,
                voucherType,
                status,
                summaryOnly,
                excludeInvoiceJournals);
            return Ok(result);
        }

        [HttpPost]
        [Authorize(Policy = "RequireOperator")]
        public async Task<IActionResult> CreateVoucher([FromBody] VoucherCreateUpdateDto dto)
        {
            dto.CompanyId = User.GetCompanyId();
            var username = User.Identity?.Name ?? "System";
            var result = await _voucherService.CreateVoucherAsync(dto, username);
            return CreatedAtAction(nameof(GetVoucher), new { id = result.Id }, result);
        }

        [HttpPut("{id}")]
        [Authorize(Policy = "RequireAccountant")]
        public async Task<IActionResult> UpdateVoucher(int id, [FromBody] VoucherCreateUpdateDto dto)
        {
            dto.CompanyId = User.GetCompanyId();
            var username = User.Identity?.Name ?? "System";
            var result = await _voucherService.UpdateVoucherAsync(id, dto, username);
            return Ok(result);
        }

        [HttpPost("{id}/post")]
        [Authorize(Policy = "RequireAccountant")]
        public async Task<ActionResult<VoucherResponseDto>> PostVoucher(int id)
        {
            var companyId = User.GetCompanyId();
            var username = User.Identity?.Name ?? "System";
            var result = await _voucherService.PostVoucherAsync(id, companyId, username);
            return Ok(result);
        }

        [HttpDelete("{id}")]
        [Authorize(Policy = "RequireAdmin")]
        public async Task<IActionResult> DeleteVoucher(int id)
        {
            var companyId = User.GetCompanyId();
            await _voucherService.DeleteVoucherAsync(id, companyId);
            return NoContent();
        }

        [HttpPost("{id}/reverse")]
        [Authorize(Policy = "RequireAccountant")]
        public async Task<ActionResult<VoucherResponseDto>> ReverseVoucher(int id, [FromBody] VoucherReverseDto dto)
        {
            var companyId = User.GetCompanyId();
            var username = User.Identity?.Name ?? "System";
            var result = await _voucherService.ReverseVoucherAsync(id, dto.Reason, dto.ReversalDate, companyId, username);
            return Ok(result);
        }

        [HttpPost("{id}/amend")]
        [Authorize(Policy = "RequireAccountant")]
        public async Task<ActionResult<VoucherResponseDto>> AmendVoucher(int id, [FromBody] VoucherCreateUpdateDto dto)
        {
            var companyId = User.GetCompanyId();
            dto.CompanyId = companyId;
            var username = User.Identity?.Name ?? "System";
            var result = await _voucherService.AmendVoucherAsync(id, dto, companyId, username);
            return Ok(result);
        }

        [HttpGet("{id}")]
        public async Task<IActionResult> GetVoucher(int id)
        {
            var companyId = User.GetCompanyId();
            var result = await _voucherService.GetVoucherAsync(id, companyId);
            return Ok(result);
        }

        [HttpPost("{id}/audit")]
        [Authorize(Policy = "RequireAccountant")]
        public async Task<ActionResult<AuditActionResultDto>> AuditVoucher(int id)
        {
            var companyId = User.GetCompanyId();
            var username = User.Identity?.Name ?? User.FindFirst(ClaimTypes.Name)?.Value ?? "System";
            var role = User.FindFirst(ClaimTypes.Role)?.Value ?? string.Empty;
            var result = await _voucherService.AuditVoucherAsync(id, companyId, username, role);
            return Ok(result);
        }

        [HttpPost("{id}/unlock-audit")]
        [Authorize(Policy = "RequireAdmin")]
        public async Task<ActionResult<AuditActionResultDto>> UnlockVoucherAudit(int id, [FromBody] UnlockAuditDto dto)
        {
            var companyId = User.GetCompanyId();
            var username = User.Identity?.Name ?? User.FindFirst(ClaimTypes.Name)?.Value ?? "System";
            var result = await _voucherService.UnlockVoucherAuditAsync(id, companyId, dto.Reason, username);
            return Ok(result);
        }

        [HttpPost("{id}/renumber")]
        [Authorize(Policy = "RequireAdmin")]
        public async Task<IActionResult> RenumberVoucher(int id, [FromBody] RenumberDocumentDto dto)
        {
            var companyId = User.GetCompanyId();
            var username = User.Identity?.Name ?? User.FindFirst(ClaimTypes.Name)?.Value ?? "System";
            var newNumber = await _voucherService.RenumberVoucherAsync(id, companyId, dto.NewNumber, dto.Reason, username);
            return Ok(new { id, newNumber, message = $"Voucher renumbered to '{newNumber}'." });
        }
    }
}









