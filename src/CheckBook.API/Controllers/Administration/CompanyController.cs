using CheckBook.Application.Common.Interfaces;
using CheckBook.Application.Masters.DTOs;
using CheckBook.Application.Masters.Interfaces;
using CheckBook.Domain.Common;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using System;
using System.Collections.Generic;
using System.Threading.Tasks;

namespace CheckBook.API.Controllers.Administration
{
    [Route("api/[controller]")]
    [ApiController]
    [Authorize(Policy = "RequireAdmin")]
    public class CompanyController(
        ICompanyService companyService,
        ICurrentUserService currentUserService) : ControllerBase
    {
        private readonly ICompanyService _companyService = companyService;
        private readonly ICurrentUserService _currentUserService = currentUserService;

        [HttpGet]
        public async Task<ActionResult<IEnumerable<CompanyDto>>> GetCompanies()
        {
            var companies = await _companyService.GetCompaniesAsync(
                _currentUserService.CompanyId,
                _currentUserService.Role
            );

            return Ok(companies);
        }

        [HttpGet("{id}")]
        public async Task<ActionResult<CompanyDto>> GetCompany(int id)
        {
            if (_currentUserService.Role != Roles.SuperAdmin && id != _currentUserService.CompanyId)
                return Forbid();

            var company = await _companyService.GetCompanyAsync(id);

            if (company == null)
                return NotFound();

            return Ok(company);
        }

        [HttpPost]
        [Authorize(Policy = "RequireSuperAdmin")]
        public async Task<ActionResult<CompanyDto>> CreateCompany(CompanyCreateDto dto)
        {
            if (dto.FinancialYearStartDate.HasValue != dto.FinancialYearEndDate.HasValue)
            {
                return BadRequest(new { Message = "Both Financial Year Start Date and End Date are required when specifying a custom Financial Year." });
            }

            if (dto.FinancialYearStartDate.HasValue && dto.FinancialYearEndDate.HasValue &&
                dto.FinancialYearEndDate.Value.Date <= dto.FinancialYearStartDate.Value.Date)
            {
                return BadRequest(new { Message = "Financial Year End Date must be after Start Date." });
            }

            var companyId = await _companyService.ProvisionCompanyAsync(
                dto,
                User.Identity?.Name ?? "System",
                HttpContext.RequestAborted);

            return CreatedAtAction(nameof(GetCompany), new { id = companyId }, new { Id = companyId, Message = "Company Created Successfully" });
        }

        [HttpPut("{id}")]
        public async Task<IActionResult> UpdateCompany(int id, CompanyCreateDto dto)
        {
            if (_currentUserService.Role != Roles.SuperAdmin && id != _currentUserService.CompanyId)
                return Forbid();

            var result = await _companyService.UpdateCompanyAsync(id, dto);

            if (!result)
                return NotFound();

            return NoContent();
        }

        [HttpDelete("{id}")]
        [Authorize(Policy = "RequireSuperAdmin")]
        public async Task<IActionResult> DeleteCompany(int id)
        {
            var result = await _companyService.DeleteCompanyAsync(id);

            if (!result)
                return NotFound();

            return NoContent();
        }

        [HttpPost("backup")]
        [EnableRateLimiting("auth-sensitive")]
        public async Task<IActionResult> DownloadBackup()
        {
            var companyId = _currentUserService.CompanyId;
            if (companyId <= 0)
                return BadRequest(new { Message = "Company context is required for backup." });

            var timestamp = DateTime.UtcNow.ToString("yyyyMMdd_HHmmss");
            var jsonBytes = await _companyService.ExportCompanyJsonBackupAsync(companyId, HttpContext.RequestAborted);

            return File(jsonBytes, "application/json", $"checkbook_company_{companyId}_backup_{timestamp}.json");
        }
    }
}
