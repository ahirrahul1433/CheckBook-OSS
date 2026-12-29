using CheckBook.API.Extensions;
using CheckBook.Application.Sales.DTOs;
using CheckBook.Application.Sales.Interfaces;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using System.Collections.Generic;
using System.Security.Claims;
using System.Threading.Tasks;

namespace CheckBook.API.Controllers.Sales
{
    [ApiController]
    [Route("api/recurring-invoices")]
    [Authorize(Policy = "RequireAccountant")]
    public class RecurringInvoiceController(IRecurringInvoiceService recurringService) : ControllerBase
    {
        private readonly IRecurringInvoiceService _recurringService = recurringService;

        [HttpGet]
        public async Task<ActionResult<List<RecurringInvoiceDto>>> GetAll()
        {
            var companyId = User.GetCompanyId();
            var rows = await _recurringService.GetAllAsync(companyId);
            return Ok(rows);
        }

        [HttpPost]
        public async Task<ActionResult<RecurringInvoiceDto>> Create([FromBody] RecurringInvoiceCreateDto dto)
        {
            var companyId = User.GetCompanyId();
            var created = await _recurringService.CreateAsync(companyId, dto);
            return Ok(created);
        }

        [HttpDelete("{id:int}")]
        public async Task<IActionResult> Delete(int id)
        {
            var companyId = User.GetCompanyId();
            await _recurringService.DeleteAsync(id, companyId);
            return Ok(new { Message = "Recurring invoice template deleted." });
        }

        [HttpPost("{id:int}/run-now")]
        public async Task<ActionResult<RecurringRunNowResponseDto>> RunNow(int id)
        {
            var companyId = User.GetCompanyId();
            var username = User.FindFirst(ClaimTypes.Name)?.Value ?? "System";
            var result = await _recurringService.RunNowAsync(id, companyId, username);
            return Ok(result);
        }
    }
}
