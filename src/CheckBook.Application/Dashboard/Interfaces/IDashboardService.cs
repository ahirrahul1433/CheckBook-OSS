using CheckBook.Application.Dashboard.DTOs;
using System;
using System.Collections.Generic;
using System.Threading.Tasks;

namespace CheckBook.Application.Dashboard.Interfaces
{
    public interface IDashboardService
    {
        Task<DashboardInitDto> GetDashboardInitAsync(int companyId, DateTime businessDate);
        Task<IEnumerable<DashboardTrendPointDto>> GetDashboardTrendAsync(int companyId, DateTime businessDate, string period = "Daily");
        Task<DashboardWidgetsDto> GetDashboardWidgetsAsync(int companyId, DateTime businessDate, int days = 30);
    }
}
