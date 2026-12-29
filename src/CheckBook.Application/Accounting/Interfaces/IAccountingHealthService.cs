using CheckBook.Application.Accounting.DTOs;
using System;
using System.Threading;
using System.Threading.Tasks;

namespace CheckBook.Application.Accounting.Interfaces
{
    public interface IAccountingHealthService
    {
        Task<AccountingHealthReportDto> RunHealthCheckAsync(int companyId, DateTime? asOfDate = null, CancellationToken ct = default);
    }
}
