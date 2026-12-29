using CheckBook.Application.Inventory.DTOs;
using System.Collections.Generic;
using System.Threading.Tasks;

namespace CheckBook.Application.Inventory.Interfaces
{
    public interface IWarehouseService
    {
        Task<int> CreateWarehouseAsync(int companyId, WarehouseCreateDto dto, string username);
        Task<WarehouseDto?> GetWarehouseAsync(int companyId, int id);
        Task<WarehouseDto?> GetWarehouseByIdAsync(int id, int companyId);
        Task<IEnumerable<WarehouseDto>> GetAllWarehousesAsync(int companyId);
        Task UpdateWarehouseAsync(int id, int companyId, WarehouseCreateDto dto, string username);
        Task DeleteWarehouseAsync(int id, int companyId, string username);
    }
}
