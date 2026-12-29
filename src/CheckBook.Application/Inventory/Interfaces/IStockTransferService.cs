using CheckBook.Application.Inventory.DTOs;
using System;
using System.Collections.Generic;
using System.Threading.Tasks;

namespace CheckBook.Application.Inventory.Interfaces
{
    public interface IStockTransferService
    {
        Task<int> CreateTransferAsync(int companyId, int financialYearId, StockTransferCreateDto dto, string username);
        Task PostTransferAsync(int companyId, int financialYearId, int id, string username);
        Task CancelTransferAsync(int companyId, int financialYearId, int id, string username);
        Task<StockTransferDto?> GetTransferAsync(int companyId, int id);
        Task<IEnumerable<StockTransferDto>> GetTransfersAsync(int companyId, DateTime? fromDate = null, DateTime? toDate = null);
        Task<StockTransferDto?> GetTransferByIdAsync(int id, int companyId);
    }
}
