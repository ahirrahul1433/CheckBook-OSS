using CheckBook.Application.Reports.Accounting.DTOs;
using System;
using System.Threading.Tasks;

namespace CheckBook.Application.Reports.Accounting.Interfaces
{
    public interface ILedgerService
    {
        Task<LedgerReportDto> GetLedgerAsync(int companyId, int financialYearId, int accountId, DateTime? fromDate = null, DateTime? toDate = null);
    }
}