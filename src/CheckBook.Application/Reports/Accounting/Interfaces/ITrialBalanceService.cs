using CheckBook.Application.Reports.Accounting.DTOs;
using System;
using System.Collections.Generic;
using System.Threading.Tasks;

namespace CheckBook.Application.Reports.Accounting.Interfaces
{
    public interface ITrialBalanceService
    {
        Task<List<TrialBalanceRowDto>> GetTrialBalanceAsync(int companyId, int financialYearId, DateTime? asOfDate = null);
    }
}