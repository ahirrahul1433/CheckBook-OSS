using CheckBook.Application.Security.DTOs;
using CheckBook.Application.Inventory.DTOs;
using CheckBook.Application.Sales.DTOs;
using CheckBook.Application.Accounting.DTOs;
using CheckBook.Application.Masters.DTOs;
using CheckBook.Application.Security.Interfaces;
using CheckBook.Application.Reports.Accounting.Interfaces;
using CheckBook.Application.Reports.Accounting.DTOs;
using Microsoft.AspNetCore.Authorization;
using CheckBook.API.Extensions;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using CheckBook.Infrastructure.Persistence;
using CheckBook.Domain.Accounting;
using CheckBook.Domain.Sales;
using CheckBook.Domain.Inventory;
using CheckBook.Domain.Masters;
using CheckBook.Domain.Security;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using CheckBook.Application.Masters.Interfaces;
using System;

namespace CheckBook.API.Controllers.Administration
{
    [Route("api/[controller]")]
    [Authorize(Policy = "RequireViewer")]
    [ApiController]
    public class FinancialYearController(IFinancialYearAdminService financialYearService) : ControllerBase
    {
        private readonly IFinancialYearAdminService _financialYearService = financialYearService;

        private static FinancialYearDto MapToDto(FinancialYear fy) => new()
        {
            Id = fy.Id,
            CompanyId = fy.CompanyId,
            YearName = fy.YearName,
            StartDate = fy.StartDate,
            EndDate = fy.EndDate,
            IsCurrent = fy.IsCurrent,
            IsClosed = fy.IsClosed,
            LastLockedDate = fy.LastLockedDate,
            CreatedAt = fy.CreatedAt
        };

        [HttpGet]
        public async Task<ActionResult<IEnumerable<FinancialYearDto>>> GetFinancialYears()
        {
            var companyId = User.GetCompanyId();
            var years = await _financialYearService.GetFinancialYearsAsync(companyId);

            return Ok(years.Select(MapToDto));
        }

        [HttpGet("{id}")]
        public async Task<ActionResult<FinancialYearDto>> GetFinancialYear(int id)
        {
            var companyId = User.GetCompanyId();
            var year = await _financialYearService.GetFinancialYearAsync(id, companyId);

            if (year == null) return NotFound();

            return Ok(MapToDto(year));
        }

        [HttpPost]
        [Authorize(Policy = "RequireAdmin")]
        public async Task<ActionResult<FinancialYearDto>> PostFinancialYear([FromBody] FinancialYearCreateUpdateDto dto)
        {
            var companyId = User.GetCompanyId();
            var startDate = DateTime.SpecifyKind(dto.StartDate.Date, DateTimeKind.Utc);
            var endDate = DateTime.SpecifyKind(dto.EndDate.Date, DateTimeKind.Utc);

            if (endDate <= startDate)
                return BadRequest("EndDate must be greater than StartDate.");

            var overlapping = await _financialYearService.HasOverlappingAsync(companyId, startDate, endDate);
            if (overlapping)
                return BadRequest("Overlapping Financial Year exists.");

            var existingYears = (await _financialYearService.GetFinancialYearsAsync(companyId)).ToList();
            if (existingYears.Count > 0)
            {
                var latestFy = existingYears.OrderByDescending(f => f.EndDate).First();
                var earliestFy = existingYears.OrderBy(f => f.StartDate).First();

                if (startDate.Date > latestFy.EndDate.Date)
                {
                    var expectedStart = latestFy.EndDate.Date.AddDays(1);
                    var expectedEnd = expectedStart.AddYears(1).AddDays(-1);
                    if (startDate.Date != expectedStart || endDate.Date != expectedEnd)
                    {
                        return BadRequest(
                            $"Next Financial Year must start on {expectedStart:dd/MM/yyyy} and end on {expectedEnd:dd/MM/yyyy} (exact 1-year contiguous span with zero gaps).");
                    }
                }
                else if (endDate.Date < earliestFy.StartDate.Date)
                {
                    var expectedEnd = earliestFy.StartDate.Date.AddDays(-1);
                    var expectedStart = expectedEnd.AddDays(1).AddYears(-1);
                    if (endDate.Date != expectedEnd || startDate.Date != expectedStart)
                    {
                        return BadRequest(
                            $"Previous Financial Year must start on {expectedStart:dd/MM/yyyy} and end on {expectedEnd:dd/MM/yyyy} (exact 1-year contiguous span with zero gaps).");
                    }
                }
                else
                {
                    return BadRequest(
                        $"New Financial Year must be contiguous with existing years (Next FY starting {latestFy.EndDate.Date.AddDays(1):dd/MM/yyyy} or Previous FY ending {earliestFy.StartDate.Date.AddDays(-1):dd/MM/yyyy}).");
                }
            }

            var year = new FinancialYear
            {
                CompanyId = companyId,
                YearName = dto.YearName,
                StartDate = startDate,
                EndDate = endDate,
                IsCurrent = existingYears.Count == 0 || dto.IsCurrent,
                IsClosed = false,
                CreatedAt = DateTime.UtcNow,
                CreatedBy = User.Identity?.Name ?? "System"
            };

            await _financialYearService.CreateFinancialYearAsync(year);

            return CreatedAtAction(nameof(GetFinancialYear), new { id = year.Id }, MapToDto(year));
        }

        [HttpPut("{id}")]
        [Authorize(Policy = "RequireAdmin")]
        public async Task<IActionResult> PutFinancialYear(int id, [FromBody] FinancialYearCreateUpdateDto dto)
        {
            var startDate = DateTime.SpecifyKind(dto.StartDate.Date, DateTimeKind.Utc);
            var endDate = DateTime.SpecifyKind(dto.EndDate.Date, DateTimeKind.Utc);

            if (endDate <= startDate)
                return BadRequest("EndDate must be greater than StartDate.");

            var companyId = User.GetCompanyId();
            var existing = await _financialYearService.GetFinancialYearAsync(id, companyId);

            if (existing == null) return NotFound();

            if (existing.IsClosed)
                return BadRequest("Cannot modify a closed Financial Year.");

            var overlapping = await _financialYearService.HasOverlappingAsync(companyId, startDate, endDate, id);
            if (overlapping)
                return BadRequest("Overlapping Financial Year exists.");

            var allYears = (await _financialYearService.GetFinancialYearsAsync(companyId))
                .OrderBy(f => f.StartDate)
                .ToList();

            if (allYears.Count > 1 &&
                (startDate.Date != existing.StartDate.Date || endDate.Date != existing.EndDate.Date))
            {
                var idx = allYears.FindIndex(f => f.Id == id);
                if (idx > 0 && startDate.Date != allYears[idx - 1].EndDate.Date.AddDays(1))
                {
                    return BadRequest(
                        $"StartDate must be contiguous with previous FY (expected {allYears[idx - 1].EndDate.Date.AddDays(1):dd/MM/yyyy}).");
                }
                if (idx >= 0 && idx < allYears.Count - 1 && endDate.Date != allYears[idx + 1].StartDate.Date.AddDays(-1))
                {
                    return BadRequest(
                        $"EndDate must be contiguous with next FY (expected {allYears[idx + 1].StartDate.Date.AddDays(-1):dd/MM/yyyy}).");
                }
            }

            var updated = new FinancialYear
            {
                Id = id,
                CompanyId = companyId,
                YearName = dto.YearName,
                StartDate = startDate,
                EndDate = endDate,
                IsCurrent = dto.IsCurrent
            };

            await _financialYearService.UpdateFinancialYearAsync(existing, updated);

            return NoContent();
        }

        [HttpDelete("{id}")]
        [Authorize(Policy = "RequireAdmin")]
        public async Task<IActionResult> DeleteFinancialYear(int id)
        {
            var companyId = User.GetCompanyId();
            var year = await _financialYearService.GetFinancialYearAsync(id, companyId);

            if (year == null) return NotFound();

            if (year.IsClosed)
                return BadRequest("Cannot delete a closed Financial Year.");

            await _financialYearService.DeleteFinancialYearAsync(year);

            return NoContent();
        }

        [HttpPost("{id}/close")]
        [Authorize(Policy = "RequireAdmin")]
        public async Task<IActionResult> CloseFinancialYear(int id, [FromQuery] int? targetNextFinancialYearId = null)
        {
            var companyId = User.GetCompanyId();
            var username = User.Identity?.Name ?? "System";

            var year = await _financialYearService.GetFinancialYearAsync(id, companyId);

            if (year == null) return NotFound();

            await _financialYearService.CloseFinancialYearAsync(year, username, targetNextFinancialYearId);

            return Ok(new { Message = "Financial Year Closed successfully." });
        }

        [HttpPost("{id}/lock-period")]
        [Authorize(Policy = "RequireAdmin")]
        public async Task<IActionResult> UpdateLastLockedDate(int id, [FromBody] DateTime lockDate)
        {
            var companyId = User.GetCompanyId();
            var username = User.Identity?.Name ?? "System";

            var year = await _financialYearService.GetFinancialYearAsync(id, companyId);

            if (year == null) return NotFound();

            if (year.IsClosed)
                return BadRequest("Cannot modify lock date for a closed year.");

            if (lockDate < year.StartDate || lockDate > year.EndDate)
                return BadRequest("Lock date must be within the financial year bounds.");

            await _financialYearService.UpdateLastLockedDateAsync(year, lockDate, username);

            return Ok(new { Message = "Period Locked Successfully." });
        }

        [HttpPost("{id}/activate")]
        [Authorize(Policy = "RequireOperator")]
        public async Task<ActionResult<FinancialYearDto>> ActivateFinancialYear(int id)
        {
            var companyId = User.GetCompanyId();
            var activated = await _financialYearService.ActivateFinancialYearAsync(id, companyId);
            if (activated == null) return NotFound();

            return Ok(MapToDto(activated));
        }
    }
}



