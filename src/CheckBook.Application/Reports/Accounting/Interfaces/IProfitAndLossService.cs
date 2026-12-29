using CheckBook.Application.Reports.Accounting.DTOs;
using System;
using System.Threading.Tasks;

namespace CheckBook.Application.Reports.Accounting.Interfaces
{
    public interface IProfitAndLossService
    {
        Task<ProfitAndLossReportDto> GetProfitAndLossAsync(int companyId, int financialYearId, DateTime? fromDate = null, DateTime? toDate = null);
    }
}