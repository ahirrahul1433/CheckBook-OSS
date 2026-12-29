using CheckBook.API.Extensions;
using CheckBook.Application.Sales.DTOs;
using CheckBook.Application.Sales.Interfaces;
using CheckBook.Domain.Common.Exceptions;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using System;
using System.Collections.Generic;
using System.Security.Claims;
using System.Threading.Tasks;

namespace CheckBook.API.Controllers.Sales
{
    [ApiController]
    [Route("api/orders")]
    [Authorize(Policy = "RequireViewer")]
    public class TradeOrderController(ITradeOrderService tradeOrderService) : ControllerBase
    {
        private readonly ITradeOrderService _tradeOrderService = tradeOrderService;

        [HttpGet]
        public async Task<ActionResult<IEnumerable<TradeOrderDto>>> GetOrders(
            [FromQuery] string? orderType = null,
            [FromQuery] string? status = null,
            [FromQuery] bool includeCancelled = false)
        {
            var companyId = User.GetCompanyId();
            var orders = await _tradeOrderService.GetOrdersAsync(companyId, orderType, status, includeCancelled);
            return Ok(orders);
        }

        [HttpGet("{id:int}")]
        public async Task<ActionResult<TradeOrderDto>> GetOrder(int id)
        {
            var companyId = User.GetCompanyId();
            var order = await _tradeOrderService.GetOrderAsync(id, companyId);
            if (order == null)
                return NotFound(new { message = $"Order #{id} not found." });
            return Ok(order);
        }

        [HttpPost]
        [Authorize(Policy = "RequireOperator")]
        public async Task<ActionResult<TradeOrderDto>> CreateOrder([FromBody] TradeOrderCreateUpdateDto dto)
        {
            var companyId = User.GetCompanyId();
            var username = User.FindFirst(ClaimTypes.Name)?.Value ?? "System";
            try
            {
                var created = await _tradeOrderService.CreateOrderAsync(dto, companyId, username);
                return CreatedAtAction(nameof(GetOrder), new { id = created.Id }, created);
            }
            catch (ValidationException ex)
            {
                return BadRequest(new { message = ex.Message });
            }
            catch (ArgumentException)
            {
                return BadRequest(new { message = "Invalid order details." });
            }
        }

        [HttpPut("{id:int}")]
        [Authorize(Policy = "RequireOperator")]
        public async Task<ActionResult<TradeOrderDto>> UpdateOrder(int id, [FromBody] TradeOrderCreateUpdateDto dto)
        {
            var companyId = User.GetCompanyId();
            var username = User.FindFirst(ClaimTypes.Name)?.Value ?? "System";
            try
            {
                var updated = await _tradeOrderService.UpdateOrderAsync(id, dto, companyId, username);
                return Ok(updated);
            }
            catch (KeyNotFoundException)
            {
                return NotFound(new { message = "Order not found." });
            }
            catch (ValidationException ex)
            {
                return BadRequest(new { message = ex.Message });
            }
            catch (InvalidOperationException)
            {
                return BadRequest(new { message = "Order cannot be updated in its current state." });
            }
            catch (ArgumentException)
            {
                return BadRequest(new { message = "Invalid order details." });
            }
        }

        [HttpPost("{id:int}/cancel")]
        [Authorize(Policy = "RequireOperator")]
        public async Task<IActionResult> CancelOrder(int id)
        {
            var companyId = User.GetCompanyId();
            var username = User.FindFirst(ClaimTypes.Name)?.Value ?? "System";
            try
            {
                await _tradeOrderService.CancelOrderAsync(id, companyId, username);
                return Ok(new { message = "Order cancelled successfully." });
            }
            catch (KeyNotFoundException)
            {
                return NotFound(new { message = "Order not found." });
            }
            catch (InvalidOperationException)
            {
                return BadRequest(new { message = "Order cannot be cancelled in its current state." });
            }
        }

        [HttpPost("{id:int}/convert-to-invoice")]
        [Authorize(Policy = "RequireOperator")]
        public async Task<ActionResult<ConvertOrderToInvoiceResponseDto>> ConvertToInvoice(
            int id,
            [FromBody] ConvertOrderToInvoiceRequestDto? request = null)
        {
            var companyId = User.GetCompanyId();
            var username = User.FindFirst(ClaimTypes.Name)?.Value ?? "System";
            try
            {
                var res = await _tradeOrderService.ConvertToInvoiceAsync(
                    id,
                    request ?? new ConvertOrderToInvoiceRequestDto(),
                    companyId,
                    username);
                return Ok(res);
            }
            catch (KeyNotFoundException)
            {
                return NotFound(new { message = "Order not found." });
            }
            catch (ValidationException ex)
            {
                return BadRequest(new { message = ex.Message });
            }
            catch (InvalidOperationException)
            {
                return BadRequest(new { message = "Order cannot be converted in its current state." });
            }
            catch (ArgumentException)
            {
                return BadRequest(new { message = "Invalid invoice conversion parameters." });
            }
        }
    }
}
