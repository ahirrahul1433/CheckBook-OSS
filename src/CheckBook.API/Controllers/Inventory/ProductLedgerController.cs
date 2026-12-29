using Microsoft.AspNetCore.Mvc;
using CheckBook.Application.Inventory.Interfaces;
using CheckBook.Application.Inventory.DTOs;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Authorization;
using CheckBook.API.Extensions;
using System;

namespace CheckBook.API.Controllers.Inventory
{
    [ApiController]
    [Route("api/[controller]")]
    [Authorize]
    public class ProductLedgerController : ControllerBase
    {
        private readonly IProductLedgerService _productLedgerService;

        public ProductLedgerController(IProductLedgerService productLedgerService)
        {
            _productLedgerService = productLedgerService;
        }

        [HttpGet("{productId}")]
        public async Task<IActionResult> GetLedger(int productId, [FromQuery] int? warehouseId, [FromQuery] DateTime fromDate, [FromQuery] DateTime toDate, CancellationToken ct = default)
        {
            var companyId = User.GetCompanyId();
            var ledger = await _productLedgerService.GetProductLedgerAsync(companyId, productId, warehouseId, fromDate, toDate, ct);
            return Ok(ledger);
        }
    }
}
