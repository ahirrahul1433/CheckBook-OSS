using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using CheckBook.Application.Reports.Accounting.DTOs;

namespace CheckBook.Application.Reports.Accounting.Interfaces
{
    public interface IBooksService
    {
        Task<IEnumerable<DaybookEntryDto>> GetDaybookAsync(int companyId, DateTime fromDate, DateTime toDate, int financialYearId, CancellationToken ct = default);
        Task<CashBankBookDto> GetCashBookAsync(int companyId, DateTime fromDate, DateTime toDate, int financialYearId, int accountId, CancellationToken ct = default);
        Task<CashBankBookDto> GetBankBookAsync(int companyId, DateTime fromDate, DateTime toDate, int financialYearId, int accountId, CancellationToken ct = default);
    }
}
