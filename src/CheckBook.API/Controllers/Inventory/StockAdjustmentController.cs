using CheckBook.Application.Security.DTOs;
using CheckBook.Application.Inventory.DTOs;
using CheckBook.Application.Sales.DTOs;
using CheckBook.Application.Accounting.DTOs;
using CheckBook.Application.Masters.DTOs;
using CheckBook.Application.Security.Interfaces;
using CheckBook.Application.Reports.Accounting.Interfaces;
using CheckBook.Application.Reports.Accounting.DTOs;
using CheckBook.API.Helpers;
using CheckBook.Application.Accounting.Interfaces;
using CheckBook.Application.Sales.Interfaces;
using CheckBook.Application.Inventory.Interfaces;
using CheckBook.Application.Common.Interfaces;
using CheckBook.API.Extensions;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using System.Security.Claims;
using System.Threading.Tasks;

namespace CheckBook.API.Controllers.Inventory
{
    [ApiController]
    [Route("api/[controller]")]
    [Authorize]
    public class StockAdjustmentController(IStockAdjustmentService stockAdjustmentService) : ControllerBase
    {
        private readonly IStockAdjustmentService _stockAdjustmentService = stockAdjustmentService;

        [HttpGet]
        [Authorize(Policy = "RequireOperator")]
        public async Task<IActionResult> GetAdjustments()
        {
            var companyId = User.GetCompanyId();
            var adjustments = await _stockAdjustmentService.GetAdjustmentsAsync(companyId);
            return Ok(adjustments);
        }

        [HttpGet("{id}")]
        [Authorize(Policy = "RequireOperator")]
        public async Task<IActionResult> GetAdjustmentById(int id)
        {
            var companyId = User.GetCompanyId();
            var adjustment = await _stockAdjustmentService.GetAdjustmentByIdAsync(id, companyId);
            
            if (adjustment == null) return NotFound();
            return Ok(adjustment);
        }

        [HttpPost]
        [Authorize(Policy = "RequireOperator")]
        public async Task<IActionResult> CreateAdjustment(StockAdjustmentCreateDto dto)
        {
            var companyId = User.GetCompanyId();
            var username = User.FindFirstValue(ClaimTypes.Name) ?? "Unknown";

            var id = await _stockAdjustmentService.CreateAdjustmentAsync(dto, companyId, username);
            return CreatedAtAction(nameof(GetAdjustmentById), new { id }, new { id });
        }

        [HttpPost("{id}/cancel")]
        [Authorize(Policy = "RequireAccountant")]
        public async Task<IActionResult> CancelAdjustment(int id)
        {
            var companyId = User.GetCompanyId();
            var username = User.FindFirstValue(ClaimTypes.Name) ?? "Unknown";

            await _stockAdjustmentService.CancelAdjustmentAsync(id, companyId, username);
            return NoContent();
        }
    }
}



