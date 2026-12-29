using CheckBook.Application.Sales.DTOs;
using CheckBook.Application.Inventory.DTOs;
using CheckBook.Application.Accounting.DTOs;
using CheckBook.Domain.Common;
using CheckBook.Application.Masters.DTOs;
using CheckBook.Application.Masters.Interfaces;
using Microsoft.AspNetCore.Authorization;
using CheckBook.API.Extensions;
using Microsoft.AspNetCore.Mvc;

namespace CheckBook.API.Controllers.Masters
{
    [Route("api/[controller]")]
    [Authorize(Policy = "RequireViewer")]
    [ApiController]
    public class PartyController(IPartyService partyService) : ControllerBase
    {
        private readonly IPartyService _partyService = partyService;

        [HttpGet]
        public async Task<ActionResult<IEnumerable<PartyDto>>> GetParties()
        {
            int companyId = User.GetCompanyId();
            var parties = await _partyService.GetPartiesAsync(companyId);

            return Ok(parties);
        }

        [HttpGet("{id}")]
        public async Task<ActionResult<PartyDto>> GetParty(int id)
        {
            var party = await _partyService.GetPartyAsync(id);

            if (party == null)
                return NotFound();

            if (party.CompanyId != User.GetCompanyId())
                return Forbid();

            return Ok(party);
        }

        [HttpGet("{id}/balance")]
        public async Task<ActionResult<PartyBalanceDto>> GetPartyBalance(int id)
        {
            var balance = await _partyService.GetPartyBalanceAsync(id, User.GetCompanyId());
            if (balance == null)
                return NotFound();

            return Ok(balance);
        }

        [HttpGet("{partyId:int}/balance-before-invoice/{invoiceId:int}")]
        public async Task<ActionResult<PartyBalanceDto>> GetPartyBalanceBeforeInvoice(
            int partyId,
            int invoiceId,
            CancellationToken ct)
        {
            var balance = await _partyService.GetPartyBalanceBeforeInvoiceAsync(
                partyId,
                invoiceId,
                User.GetCompanyId(),
                ct);
            return Ok(balance);
        }

        [HttpPost]
        [Authorize(Policy = "RequireAccountant")]
        public async Task<ActionResult<PartyDto>> CreateParty(PartyCreateDto dto)
        {
            dto.CompanyId = User.GetCompanyId();

            var party = await _partyService.CreatePartyAsync(dto, User.Identity?.Name);

            return CreatedAtAction(nameof(GetParty), new { id = party.Id }, party);
        }

        [HttpPut("{id}")]
        [Authorize(Policy = "RequireAccountant")]
        public async Task<IActionResult> UpdateParty(int id, PartyCreateDto dto)
        {
            var party = await _partyService.GetPartyAsync(id);
            if (party == null) return NotFound();
            if (party.CompanyId != User.GetCompanyId()) return Forbid();

            dto.CompanyId = User.GetCompanyId();
            await _partyService.UpdatePartyAsync(id, dto, User.Identity?.Name);
            return NoContent();
        }

        [HttpDelete("{id}")]
        [Authorize(Policy = "RequireAdmin")]
        public async Task<IActionResult> DeleteParty(int id)
        {
            var party = await _partyService.GetPartyAsync(id);
            if (party == null) return NotFound();
            if (party.CompanyId != User.GetCompanyId()) return Forbid();

            await _partyService.DeletePartyAsync(id);
            return NoContent();
        }

        [HttpPost("bulk-delete")]
        [Authorize(Policy = "RequireAdmin")]
        public async Task<ActionResult<BulkDeleteResultDto>> BulkDeleteParties([FromBody] BulkDeleteRequestDto request)
        {
            var result = await _partyService.BulkDeletePartiesAsync(
                request?.Ids ?? [],
                User.GetCompanyId());
            return Ok(result);
        }
    }
}
