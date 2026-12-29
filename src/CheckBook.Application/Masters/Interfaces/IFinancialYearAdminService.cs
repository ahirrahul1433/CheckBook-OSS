using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using CheckBook.Domain.Accounting;
using CheckBook.Domain.Masters;

namespace CheckBook.Application.Masters.Interfaces
{
    public interface IFinancialYearAdminService
    {
        Task<IEnumerable<FinancialYear>> GetFinancialYearsAsync(int companyId);
        Task<FinancialYear?> GetFinancialYearAsync(int id, int companyId);
        Task<bool> HasOverlappingAsync(int companyId, DateTime startDate, DateTime endDate, int? id = null);
        Task CreateFinancialYearAsync(FinancialYear year);
        Task UpdateFinancialYearAsync(FinancialYear existing, FinancialYear year);
        Task<FinancialYear?> ActivateFinancialYearAsync(int id, int companyId);
        Task DeleteFinancialYearAsync(FinancialYear year);
        Task CloseFinancialYearAsync(FinancialYear year, string username, int? targetNextFinancialYearId = null);
        Task UpdateLastLockedDateAsync(FinancialYear year, DateTime lockDate, string username);
    }
}
