using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using CheckBook.API.Extensions;
using CheckBook.Application.Reports.Accounting.DTOs;
using CheckBook.Application.Reports.Accounting.Interfaces;

namespace CheckBook.API.Controllers.Reports.Accounting
{
    [ApiController]
    [Route("api/reports/accounting/[controller]")]
    [Authorize]
    public class BooksController(IBooksService booksService) : ControllerBase
    {
        private readonly IBooksService _booksService = booksService;

        [HttpGet("cashbook")]
        public async Task<ActionResult<CashBankBookDto>> GetCashBook([FromQuery] DateTime fromDate, [FromQuery] DateTime toDate, [FromQuery] int financialYearId, [FromQuery] int accountId, CancellationToken ct = default)
        {
            var companyId = User.GetCompanyId();
            var result = await _booksService.GetCashBookAsync(companyId, fromDate, toDate, financialYearId, accountId, ct);
            return Ok(result);
        }

        [HttpGet("bankbook")]
        public async Task<ActionResult<CashBankBookDto>> GetBankBook([FromQuery] DateTime fromDate, [FromQuery] DateTime toDate, [FromQuery] int financialYearId, [FromQuery] int accountId, CancellationToken ct = default)
        {
            var companyId = User.GetCompanyId();
            var result = await _booksService.GetBankBookAsync(companyId, fromDate, toDate, financialYearId, accountId, ct);
            return Ok(result);
        }
    }
}
