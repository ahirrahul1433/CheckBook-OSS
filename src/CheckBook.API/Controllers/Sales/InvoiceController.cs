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
using CheckBook.API.Extensions;
using CheckBook.Application.Common.DTOs;
using CheckBook.Application.Common.Interfaces;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using System;
using System.Security.Claims;
using System.Threading.Tasks;

namespace CheckBook.API.Controllers.Sales
{
    [ApiController]
    [Route("api/[controller]")]
    [Authorize(Policy = "RequireViewer")]
    public class InvoiceController(IInvoiceService invoiceService) : ControllerBase
    {
        private readonly IInvoiceService _invoiceService = invoiceService;

        [HttpGet]
        public async Task<IActionResult> GetInvoices(
            [FromQuery] int? financialYearId = null,
            [FromQuery] DateTime? fromDate = null,
            [FromQuery] DateTime? toDate = null,
            [FromQuery] int? page = null,
            [FromQuery] int? pageSize = null,
            [FromQuery] bool? onlyCancelled = null,
            [FromQuery] string? invoiceType = null,
            [FromQuery] bool summaryOnly = false)
        {
            var companyId = User.GetCompanyId();
            var paged = await _invoiceService.GetInvoicesPagedAsync(
                companyId,
                financialYearId,
                fromDate,
                toDate,
                page,
                pageSize,
                onlyCancelled,
                invoiceType,
                summaryOnly);
            Response.Headers["X-Total-Count"] = paged.TotalCount.ToString();
            Response.Headers["X-Page"] = paged.Page.ToString();
            Response.Headers["X-Page-Size"] = paged.PageSize.ToString();
            Response.Headers["X-Has-More"] = paged.HasMore ? "true" : "false";
            return Ok(paged.Items);
        }

        [HttpGet("{id}")]
        public async Task<IActionResult> GetInvoice(int id)
        {
            var companyId = User.GetCompanyId();
            var invoice = await _invoiceService.GetInvoiceDetailsAsync(id, companyId);
            
            if (invoice == null)
            {
                return NotFound(new { Message = "Invoice not found or access denied." });
            }
            
            return Ok(invoice);
        }

        [HttpGet("last-rate")]
        public async Task<ActionResult<LastRateDto?>> GetLastRate(
            [FromQuery] int partyId,
            [FromQuery] int productId,
            [FromQuery] string invoiceType = "Sales")
        {
            var companyId = User.GetCompanyId();
            var result = await _invoiceService.GetLastRateAsync(companyId, partyId, productId, invoiceType);
            return Ok(result);
        }

        [HttpPost]
        [Authorize(Policy = "RequireOperator")]
        public async Task<IActionResult> CreateInvoice([FromBody] InvoiceCreateDto dto)
        {
            var companyId = User.GetCompanyId();
            var username = User.FindFirst(ClaimTypes.Name)?.Value ?? "System";
            bool canOverridePrice = User.HasClaim(c => c.Type == ClaimTypes.Role &&
                (c.Value == "Administrator" || c.Value == "Admin" || c.Value == "Accountant" || c.Value == "SuperAdmin"));

            var invoiceId = await _invoiceService.CreateInvoiceAsync(dto, companyId, username, canOverridePrice);
            return Ok(new { Message = "Invoice created successfully!", InvoiceId = invoiceId });
        }

        [HttpPut("{id}")]
        [Authorize(Policy = "RequireAccountant")]
        public async Task<IActionResult> UpdateInvoice(int id, [FromBody] InvoiceCreateDto dto)
        {
            var companyId = User.GetCompanyId();
            var username = User.FindFirst(ClaimTypes.Name)?.Value ?? "System";
            bool canOverridePrice = User.HasClaim(c => c.Type == ClaimTypes.Role &&
                (c.Value == "Administrator" || c.Value == "Admin" || c.Value == "Accountant" || c.Value == "SuperAdmin"));

            await _invoiceService.UpdateInvoiceAsync(id, dto, companyId, username, canOverridePrice);
            return Ok(new { Message = "Invoice updated successfully!", InvoiceId = id });
        }

        [HttpPost("{id}/cancel")]
        [Authorize(Policy = "RequireAccountant")]
        public async Task<IActionResult> CancelInvoice(int id)
        {
            var companyId = User.GetCompanyId();
            var username = User.FindFirst(ClaimTypes.Name)?.Value ?? "System";

            await _invoiceService.CancelInvoiceAsync(id, companyId, username);
            return Ok(new { Message = "Invoice Cancelled Successfully." });
        }

        [HttpDelete("{id}")]
        [Authorize(Policy = "RequireAccountant")]
        public async Task<IActionResult> DeleteInvoice(int id)
        {
            var companyId = User.GetCompanyId();
            var username = User.FindFirst(ClaimTypes.Name)?.Value ?? "System";

            await _invoiceService.CancelInvoiceAsync(id, companyId, username);
            return Ok(new { Message = "Invoice Cancelled Successfully." });
        }

        [HttpPost("{id}/audit")]
        [Authorize(Policy = "RequireAccountant")]
        public async Task<ActionResult<AuditActionResultDto>> AuditInvoice(int id)
        {
            var companyId = User.GetCompanyId();
            var username = User.FindFirst(ClaimTypes.Name)?.Value ?? User.Identity?.Name ?? "System";
            var role = User.FindFirst(ClaimTypes.Role)?.Value ?? string.Empty;
            var result = await _invoiceService.AuditInvoiceAsync(id, companyId, username, role);
            return Ok(result);
        }

        [HttpPost("{id}/unlock-audit")]
        [Authorize(Policy = "RequireAdmin")]
        public async Task<ActionResult<AuditActionResultDto>> UnlockInvoiceAudit(int id, [FromBody] UnlockAuditDto dto)
        {
            var companyId = User.GetCompanyId();
            var username = User.FindFirst(ClaimTypes.Name)?.Value ?? User.Identity?.Name ?? "System";
            var result = await _invoiceService.UnlockInvoiceAuditAsync(id, companyId, dto.Reason, username);
            return Ok(result);
        }

        [HttpPost("{id}/renumber")]
        [Authorize(Policy = "RequireAdmin")]
        public async Task<IActionResult> RenumberInvoice(int id, [FromBody] RenumberDocumentDto dto)
        {
            var companyId = User.GetCompanyId();
            var username = User.FindFirst(ClaimTypes.Name)?.Value ?? User.Identity?.Name ?? "System";
            var newNumber = await _invoiceService.RenumberInvoiceAsync(id, companyId, dto.NewNumber, dto.Reason, username);
            return Ok(new { id, newNumber, message = $"Invoice renumbered to '{newNumber}'." });
        }
    }
}



