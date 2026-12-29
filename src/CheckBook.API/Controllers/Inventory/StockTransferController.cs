using Microsoft.AspNetCore.Mvc;
using CheckBook.Application.Inventory.Interfaces;
using CheckBook.Application.Inventory.DTOs;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Authorization;
using CheckBook.API.Extensions;
using System.Security.Claims;
using System;
using System.Linq;

namespace CheckBook.API.Controllers.Inventory
{
    [ApiController]
    [Route("api/[controller]")]
    [Authorize(Policy = "RequireViewer")]
    public class StockTransferController : ControllerBase
    {
        private readonly IStockTransferService _stockTransferService;

        public StockTransferController(IStockTransferService stockTransferService)
        {
            _stockTransferService = stockTransferService;
        }

        [HttpGet]
        public async Task<ActionResult<IEnumerable<StockTransferDto>>> GetAll([FromQuery] DateTime? fromDate = null, [FromQuery] DateTime? toDate = null)
        {
            var companyId = User.GetCompanyId();
            var transfers = await _stockTransferService.GetTransfersAsync(companyId, fromDate, toDate);
            return Ok(transfers);
        }

        [HttpGet("{id}")]
        public async Task<ActionResult<StockTransferDto>> GetById(int id)
        {
            var companyId = User.GetCompanyId();
            var transfer = await _stockTransferService.GetTransferByIdAsync(id, companyId);
            if (transfer == null) return NotFound();
            return Ok(transfer);
        }

        private int GetFinancialYearId()
        {
            if (Request.Headers.TryGetValue("X-Financial-Year", out var values) && int.TryParse(values.FirstOrDefault(), out int fyId))
            {
                return fyId;
            }
            throw new InvalidOperationException("X-Financial-Year header is required.");
        }

        [HttpPost]
        [Authorize(Policy = "RequireOperator")]
        public async Task<IActionResult> Create([FromBody] StockTransferCreateDto dto)
        {
            var companyId = User.GetCompanyId();
            var fyId = GetFinancialYearId();
            var username = User.FindFirstValue(ClaimTypes.Name) ?? "System";
            
            var id = await _stockTransferService.CreateTransferAsync(companyId, fyId, dto, username);
            return Ok(new { Id = id });
        }

        [HttpPost("{id}/post")]
        [Authorize(Policy = "RequireAccountant")]
        public async Task<IActionResult> Post(int id)
        {
            var companyId = User.GetCompanyId();
            var fyId = GetFinancialYearId();
            var username = User.FindFirstValue(ClaimTypes.Name) ?? "System";
            
            await _stockTransferService.PostTransferAsync(companyId, fyId, id, username);
            return Ok();
        }

        [HttpPost("{id}/cancel")]
        [Authorize(Policy = "RequireAccountant")]
        public async Task<IActionResult> Cancel(int id)
        {
            var companyId = User.GetCompanyId();
            var fyId = GetFinancialYearId();
            var username = User.FindFirstValue(ClaimTypes.Name) ?? "System";
            
            await _stockTransferService.CancelTransferAsync(companyId, fyId, id, username);
            return Ok();
        }
    }
}
