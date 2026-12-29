using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using CheckBook.Application.Masters.DTOs;

namespace CheckBook.Application.Masters.Interfaces
{
    public interface ICompanyService
    {
        Task<IEnumerable<CompanyDto>> GetCompaniesAsync(int? userCompanyId, string userRole);
        Task<CompanyDto?> GetCompanyAsync(int id);
        Task<int> CreateCompanyAsync(CompanyCreateDto dto);
        Task<int> ProvisionCompanyAsync(CompanyCreateDto dto, string createdBy, CancellationToken ct = default);
        Task<bool> UpdateCompanyAsync(int id, CompanyCreateDto dto);
        Task<bool> DeleteCompanyAsync(int id);
        Task<byte[]> ExportCompanyJsonBackupAsync(int companyId, CancellationToken ct = default);
    }
}
