using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using CheckBook.Application.Reports.Inventory.DTOs;

namespace CheckBook.Application.Reports.Inventory.Interfaces
{
    public interface IStockStatementService
    {
        Task<IEnumerable<StockStatementDto>> GetStockStatementAsync(int companyId, DateTime fromDate, DateTime toDate, string? category = null);
    }
    
    public interface IStockValuationService
    {
        Task<IEnumerable<StockValuationDto>> GetStockValuationAsync(int companyId, DateTime asOfDate, string? category = null);
    }

    public interface INonMovingStockService
    {
        Task<IEnumerable<NonMovingStockDto>> GetNonMovingStockAsync(int companyId, int minDaysInactive);
    }

    public interface IReorderLevelReportService
    {
        Task<IEnumerable<ReorderLevelDto>> GetReorderLevelReportAsync(int companyId);
    }

    public interface IItemWiseGrossProfitService
    {
        Task<IEnumerable<ItemWiseGrossProfitDto>> GetItemWiseGrossProfitAsync(int companyId, DateTime fromDate, DateTime toDate, string? category = null);
    }
}
