using CheckBook.Application.Accounting.DTOs;
using CheckBook.Application.Inventory.DTOs;
using CheckBook.Application.Sales.DTOs;
using CheckBook.Domain.Masters;
using CheckBook.Domain.Accounting;
using System.Collections.Generic;
using System.Threading.Tasks;
using CheckBook.Application.Masters.DTOs;

namespace CheckBook.Application.Masters.Interfaces
{
    public interface IProductService
    {
        Task<IEnumerable<ProductDto>> GetProductsAsync(int companyId);
        Task<ProductDto?> GetProductAsync(int id, int companyId);
        Task<int> CreateProductAsync(ProductCreateDto dto, int companyId);
        Task UpdateProductAsync(int id, ProductCreateDto dto, int companyId);
        Task DeleteProductAsync(int id, int companyId);
        Task<BulkDeleteResultDto> BulkDeleteProductsAsync(IReadOnlyCollection<int> ids, int companyId);

        Task<IEnumerable<ProductCategoryDto>> GetCategoriesAsync(int companyId);
        Task<ProductCategoryDto> CreateCategoryAsync(int companyId, ProductMasterNameDto dto);
        Task<ProductCategoryDto?> UpdateCategoryAsync(int id, int companyId, ProductMasterNameDto dto);
        Task DeleteCategoryAsync(int id, int companyId);

        Task<IEnumerable<ProductGroupDto>> GetGroupsAsync(int companyId);
        Task<ProductGroupDto> CreateGroupAsync(int companyId, ProductMasterNameDto dto);
        Task<ProductGroupDto?> UpdateGroupAsync(int id, int companyId, ProductMasterNameDto dto);
        Task DeleteGroupAsync(int id, int companyId);
    }
}
