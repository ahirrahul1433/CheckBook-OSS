using CheckBook.API.Extensions;
using CheckBook.Application.Accounting.DTOs;
using CheckBook.Application.Accounting.Interfaces;
using CheckBook.Domain.Common;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using System;
using System.Collections.Generic;
using System.Security.Claims;
using System.Threading.Tasks;

namespace CheckBook.API.Controllers.Accounting
{
    [ApiController]
    [Route("api/companies/{companyId}/outstanding")]
    [Authorize(Policy = "RequireViewer")]
    public class OutstandingController(IOutstandingService outstandingService) : ControllerBase
    {
        private readonly IOutstandingService _outstandingService = outstandingService;

        [HttpGet("customer")]
        public async Task<ActionResult<List<OutstandingDto>>> GetCustomerOutstanding(int companyId, [FromQuery] int? partyId, [FromQuery] DateTime? asOfDate, [FromQuery] int? invoiceId, [FromQuery] bool outstandingOnly = true)
        {
            if (!User.IsInRole(Roles.SuperAdmin) && companyId != User.GetCompanyId())
                return Forbid();

            var result = await _outstandingService.GetCustomerOutstandingAsync(companyId, partyId, asOfDate, invoiceId, outstandingOnly);
            return Ok(result);
        }

        [HttpGet("supplier")]
        public async Task<ActionResult<List<OutstandingDto>>> GetSupplierOutstanding(int companyId, [FromQuery] int? partyId, [FromQuery] DateTime? asOfDate, [FromQuery] int? invoiceId, [FromQuery] bool outstandingOnly = true)
        {
            if (!User.IsInRole(Roles.SuperAdmin) && companyId != User.GetCompanyId())
                return Forbid();

            var result = await _outstandingService.GetSupplierOutstandingAsync(companyId, partyId, asOfDate, invoiceId, outstandingOnly);
            return Ok(result);
        }

        [HttpGet("ageing")]
        public async Task<ActionResult<OutstandingAgeingReportDto>> GetOutstandingAgeing(
            int companyId,
            [FromQuery] string type = "Customer",
            [FromQuery] DateTime? asOfDate = null,
            [FromQuery] string? area = null)
        {
            if (!User.IsInRole(Roles.SuperAdmin) && companyId != User.GetCompanyId())
                return Forbid();

            var result = await _outstandingService.GetOutstandingAgeingAsync(companyId, type, asOfDate, area);
            return Ok(result);
        }
    }
}
