using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using CheckBook.API.Extensions;
using CheckBook.Application.Reports.Accounting.DTOs;
using CheckBook.Application.Reports.Accounting.Interfaces;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace CheckBook.API.Controllers.Reports.Accounting
{
    [ApiController]
    [Route("api/reports/accounting")]
    [Authorize(Policy = "RequireViewer")]
    public class AccountingReportsController(IPhaseBAccountingReportService reportService) : ControllerBase
    {
        private readonly IPhaseBAccountingReportService _reportService = reportService;

        [HttpGet("ledger-list")]
        public async Task<ActionResult<List<AccountLedgerListItemDto>>> GetLedgerList(
            [FromQuery] DateTime? fromDate = null,
            [FromQuery] DateTime? toDate = null,
            [FromQuery] string? search = null,
            [FromQuery] string? city = null,
            CancellationToken ct = default)
        {
            var companyId = User.GetCompanyId();
            var result = await _reportService.GetLedgerListAsync(companyId, fromDate, toDate, search, city, ct);
            return Ok(result);
        }

        [HttpGet("ledger/{accountId}")]
        public async Task<ActionResult<AccountLedgerStatementDto>> GetAccountLedger(
            int accountId,
            [FromQuery] DateTime? fromDate = null,
            [FromQuery] DateTime? toDate = null,
            CancellationToken ct = default)
        {
            var companyId = User.GetCompanyId();
            var result = await _reportService.GetAccountLedgerAsync(companyId, accountId, fromDate, toDate, ct);
            if (result == null) return NotFound();
            return Ok(result);
        }

        [HttpGet("financial-statements")]
        public async Task<ActionResult<FinancialStatementsDto>> GetFinancialStatements(
            [FromQuery] DateTime? fromDate = null,
            [FromQuery] DateTime? toDate = null,
            CancellationToken ct = default)
        {
            var companyId = User.GetCompanyId();
            var result = await _reportService.GetFinancialStatementsAsync(companyId, fromDate, toDate, ct);
            return Ok(result);
        }

        [HttpGet("day-book")]
        public async Task<ActionResult<List<DayBookRowDto>>> GetDayBook(
            [FromQuery] DateTime? fromDate = null,
            [FromQuery] DateTime? toDate = null,
            [FromQuery] string? voucherType = null,
            CancellationToken ct = default)
        {
            var companyId = User.GetCompanyId();
            var result = await _reportService.GetDayBookAsync(companyId, fromDate, toDate, voucherType, ct);
            return Ok(result);
        }
    }
}
