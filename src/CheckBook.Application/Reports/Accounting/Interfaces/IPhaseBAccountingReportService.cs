using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using CheckBook.Application.Reports.Accounting.DTOs;

namespace CheckBook.Application.Reports.Accounting.Interfaces
{
    public interface IPhaseBAccountingReportService
    {
        Task<List<AccountLedgerListItemDto>> GetLedgerListAsync(
            int companyId,
            DateTime? fromDate,
            DateTime? toDate,
            string? search,
            string? city,
            CancellationToken ct = default);

        Task<AccountLedgerStatementDto?> GetAccountLedgerAsync(
            int companyId,
            int accountId,
            DateTime? fromDate,
            DateTime? toDate,
            CancellationToken ct = default);

        Task<FinancialStatementsDto> GetFinancialStatementsAsync(
            int companyId,
            DateTime? fromDate,
            DateTime? toDate,
            CancellationToken ct = default);

        Task<List<DayBookRowDto>> GetDayBookAsync(
            int companyId,
            DateTime? fromDate,
            DateTime? toDate,
            string? voucherType,
            CancellationToken ct = default);
    }
}
