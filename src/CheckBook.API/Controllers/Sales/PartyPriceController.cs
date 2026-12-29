using System.Collections.Generic;
using System.Threading.Tasks;
using CheckBook.API.Extensions;
using CheckBook.Application.Sales.DTOs;
using CheckBook.Application.Sales.Interfaces;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace CheckBook.API.Controllers.Sales
{
    [ApiController]
    [Route("api/party-prices")]
    [Authorize(Policy = "RequireViewer")]
    public class PartyPriceController(IPartyPriceService partyPriceService) : ControllerBase
    {
        private readonly IPartyPriceService _partyPriceService = partyPriceService;

        [HttpGet]
        public async Task<ActionResult<List<PartyPriceListDto>>> GetPartyPrices([FromQuery] int? partyId = null)
        {
            var companyId = User.GetCompanyId();
            var list = await _partyPriceService.GetByPartyAsync(companyId, partyId);
            return Ok(list);
        }

        [HttpGet("resolve")]
        public async Task<ActionResult<PartyPriceResolveDto>> Resolve([FromQuery] int partyId, [FromQuery] int productId)
        {
            var companyId = User.GetCompanyId();
            var resolved = await _partyPriceService.ResolveAsync(companyId, partyId, productId);
            return Ok(resolved);
        }

        [HttpPost]
        [Authorize(Policy = "RequireOperator")]
        public async Task<ActionResult<PartyPriceListDto>> Upsert([FromBody] PartyPriceUpsertDto dto)
        {
            var companyId = User.GetCompanyId();
            var saved = await _partyPriceService.UpsertAsync(companyId, dto);
            return Ok(saved);
        }

        [HttpDelete("{id}")]
        [Authorize(Policy = "RequireOperator")]
        public async Task<IActionResult> Delete(int id)
        {
            var companyId = User.GetCompanyId();
            await _partyPriceService.DeleteAsync(companyId, id);
            return NoContent();
        }
    }
}
