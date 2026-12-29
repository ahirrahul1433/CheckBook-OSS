using CheckBook.Application.Reports.Accounting.DTOs;
using System;
using System.Threading;
using System.Threading.Tasks;

namespace CheckBook.Application.Reports.Accounting.Interfaces
{
    public interface IBalanceSheetService
    {
        Task<BalanceSheetReportDto> GetBalanceSheetAsync(int companyId, int financialYearId, DateTime? asOfDate = null, CancellationToken ct = default);
        Task<ScheduleIIIBalanceSheetDto> GetScheduleIIIBalanceSheetAsync(int companyId, int? financialYearId = null, DateTime? asOfDate = null, CancellationToken ct = default);
    }
}
