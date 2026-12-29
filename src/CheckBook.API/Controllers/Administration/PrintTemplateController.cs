using System.Security.Claims;
using System.Threading.Tasks;
using CheckBook.API.Extensions;
using CheckBook.Application.Common.DTOs;
using CheckBook.Application.Common.Interfaces;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace CheckBook.API.Controllers.Administration
{
    [ApiController]
    [Route("api/settings/print-template")]
    [Authorize(Policy = "RequireViewer")]
    public class PrintTemplateController(IPrintTemplateService printTemplateService) : ControllerBase
    {
        private readonly IPrintTemplateService _printTemplateService = printTemplateService;

        [HttpGet]
        public async Task<ActionResult<BillPrintTemplateDto>> Get()
        {
            var companyId = User.GetCompanyId();
            var tpl = await _printTemplateService.GetTemplateAsync(companyId);
            return Ok(tpl);
        }

        [HttpPut]
        [Authorize(Policy = "RequireAdmin")]
        public async Task<ActionResult<BillPrintTemplateDto>> Update([FromBody] BillPrintTemplateDto dto)
        {
            var companyId = User.GetCompanyId();
            var username = User.FindFirst(ClaimTypes.Name)?.Value ?? User.Identity?.Name ?? "Admin";
            var updated = await _printTemplateService.UpdateTemplateAsync(companyId, dto, username);
            return Ok(updated);
        }

        [HttpPost("reset")]
        [Authorize(Policy = "RequireAdmin")]
        public async Task<ActionResult<BillPrintTemplateDto>> Reset()
        {
            var companyId = User.GetCompanyId();
            var username = User.FindFirst(ClaimTypes.Name)?.Value ?? User.Identity?.Name ?? "Admin";
            var reset = await _printTemplateService.ResetTemplateAsync(companyId, username);
            return Ok(reset);
        }
    }
}
