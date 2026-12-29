using CheckBook.API.Extensions;
using CheckBook.Application.Sales.DTOs;
using CheckBook.Application.Sales.Interfaces;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using System.Security.Claims;
using System.Threading.Tasks;

namespace CheckBook.API.Controllers.Sales
{
    [ApiController]
    [Route("api/pos")]
    [Authorize(Policy = "RequireOperator")]
    public class PosController(IPosService posService) : ControllerBase
    {
        private readonly IPosService _posService = posService;

        [HttpGet("shift/active")]
        public async Task<IActionResult> GetActiveShift()
        {
            var companyId = User.GetCompanyId();
            var shift = await _posService.GetActiveShiftAsync(companyId);
            return Ok(shift);
        }

        [HttpPost("shift/open")]
        public async Task<ActionResult<PosShiftDto>> OpenShift([FromBody] OpenShiftRequestDto dto)
        {
            var companyId = User.GetCompanyId();
            var username = User.FindFirst(ClaimTypes.Name)?.Value ?? "Cashier";
            var shift = await _posService.OpenShiftAsync(companyId, username, dto);
            return Ok(shift);
        }

        [HttpPost("checkout")]
        public async Task<ActionResult<PosCheckoutResponseDto>> Checkout([FromBody] PosCheckoutRequestDto dto)
        {
            var companyId = User.GetCompanyId();
            var username = User.FindFirst(ClaimTypes.Name)?.Value ?? "Cashier";
            var result = await _posService.CheckoutAsync(companyId, username, dto);
            return Ok(result);
        }

        [HttpPost("shift/close")]
        public async Task<ActionResult<PosShiftDto>> CloseShift([FromBody] CloseShiftRequestDto dto)
        {
            var companyId = User.GetCompanyId();
            var username = User.FindFirst(ClaimTypes.Name)?.Value ?? "Cashier";
            var shift = await _posService.CloseShiftAsync(companyId, username, dto);
            return Ok(shift);
        }
    }
}
