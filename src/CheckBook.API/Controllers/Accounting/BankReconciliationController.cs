using System;
using System.Collections.Generic;
using System.Security.Claims;
using System.Threading;
using System.Threading.Tasks;
using CheckBook.API.Extensions;
using CheckBook.Application.Accounting.DTOs;
using CheckBook.Application.Accounting.Interfaces;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace CheckBook.API.Controllers.Accounting
{
    [ApiController]
    [Route("api/accounting/bank-reconciliation")]
    [Authorize(Policy = "RequireViewer")]
    public class BankReconciliationController(
        IBankReconciliationService bankReconciliationService,
        IBankStatementReconService bankStatementReconService) : ControllerBase
    {
        private readonly IBankReconciliationService _bankReconciliationService = bankReconciliationService;
        private readonly IBankStatementReconService _bankStatementReconService = bankStatementReconService;

        [HttpGet("pending-cheques")]
        public async Task<ActionResult<IEnumerable<PendingChequeDto>>> GetPendingCheques([FromQuery] int? bankAccountId = null)
        {
            var companyId = User.GetCompanyId();
            var cheques = await _bankReconciliationService.GetPendingChequesAsync(companyId, bankAccountId);
            return Ok(cheques);
        }

        [HttpPost("{journalId}/reconcile")]
        [Authorize(Policy = "RequireAccountant")]
        public async Task<IActionResult> Reconcile(int journalId, [FromBody] ReconcileChequeDto dto)
        {
            var companyId = User.GetCompanyId();
            await _bankReconciliationService.ReconcileVoucherAsync(journalId, companyId, dto.ClearingDate);
            return NoContent();
        }

        [HttpPost("/api/bank-reconciliation/import-statement")]
        [Authorize(Policy = "RequireAccountant")]
        [RequestSizeLimit(22 * 1024 * 1024)]
        public async Task<ActionResult<BankStatementReconPreviewDto>> ImportStatement(
            [FromBody] BankStatementImportRequestDto dto,
            CancellationToken ct = default)
        {
            var companyId = User.GetCompanyId();
            var preview = await _bankStatementReconService.ImportStatementAsync(dto, companyId, ct);
            return Ok(preview);
        }

        [HttpPost("/api/bank-reconciliation/commit-matches")]
        [Authorize(Policy = "RequireAccountant")]
        public async Task<ActionResult<BankStatementCommitResponseDto>> CommitMatches(
            [FromBody] BankStatementCommitRequestDto dto,
            CancellationToken ct = default)
        {
            var companyId = User.GetCompanyId();
            var username = User.FindFirst(ClaimTypes.Name)?.Value ?? "System";
            var res = await _bankStatementReconService.CommitMatchesAsync(dto, companyId, username, ct);
            return Ok(res);
        }
    }
}
