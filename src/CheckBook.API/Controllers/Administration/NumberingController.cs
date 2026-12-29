using System.Collections.Generic;
using System.Threading.Tasks;
using CheckBook.API.Extensions;
using CheckBook.Application.Common.DTOs;
using CheckBook.Application.Common.Interfaces;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace CheckBook.API.Controllers.Administration
{
    [ApiController]
    [Route("api/settings/numbering")]
    [Authorize(Policy = "RequireViewer")]
    public class NumberingController(INumberingSettingsService numberingService) : ControllerBase
    {
        private readonly INumberingSettingsService _numberingService = numberingService;

        [HttpGet]
        public async Task<ActionResult<IReadOnlyList<NumberingSeriesDto>>> GetAllSeries([FromQuery] int? financialYearId = null)
        {
            var companyId = User.GetCompanyId();
            var list = await _numberingService.GetAllSeriesAsync(companyId, financialYearId);
            return Ok(list);
        }

        [HttpPut("{documentType}")]
        [Authorize(Policy = "RequireAdmin")]
        public async Task<ActionResult<NumberingSeriesDto>> UpdateSeries(
            string documentType,
            [FromBody] NumberingSeriesUpdateDto dto,
            [FromQuery] int? financialYearId = null)
        {
            var companyId = User.GetCompanyId();
            var username = User.Identity?.Name ?? "Admin";
            var updated = await _numberingService.UpdateSeriesAsync(companyId, financialYearId, documentType, dto, username);
            return Ok(updated);
        }

        [HttpGet("history")]
        [Authorize(Policy = "RequireAdmin")]
        public async Task<ActionResult<IReadOnlyList<NumberingHistoryDto>>> GetHistory([FromQuery] int limit = 50)
        {
            var companyId = User.GetCompanyId();
            var list = await _numberingService.GetNumberingHistoryAsync(companyId, limit);
            return Ok(list);
        }
    }
}
