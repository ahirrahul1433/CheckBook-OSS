using CheckBook.Application.Inventory.DTOs;
using System.Collections.Generic;
using System.Threading.Tasks;

namespace CheckBook.Application.Inventory.Interfaces
{
    public interface IStockAdjustmentService
    {
        Task<int> CreateAdjustmentAsync(StockAdjustmentCreateDto dto, int companyId, string username);
        Task<IEnumerable<StockAdjustmentDto>> GetAdjustmentsAsync(int companyId);
        Task<StockAdjustmentDto?> GetAdjustmentByIdAsync(int id, int companyId);
        Task CancelAdjustmentAsync(int id, int companyId, string username);
    }
}

