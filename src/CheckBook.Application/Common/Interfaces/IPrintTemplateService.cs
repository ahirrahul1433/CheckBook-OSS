using System.Threading.Tasks;
using CheckBook.Application.Common.DTOs;

namespace CheckBook.Application.Common.Interfaces
{
    public interface IPrintTemplateService
    {
        Task<BillPrintTemplateDto> GetTemplateAsync(int companyId);
        Task<BillPrintTemplateDto> UpdateTemplateAsync(int companyId, BillPrintTemplateDto dto, string username);
        Task<BillPrintTemplateDto> ResetTemplateAsync(int companyId, string username);
    }
}
