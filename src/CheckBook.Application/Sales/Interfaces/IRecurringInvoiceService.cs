using CheckBook.Application.Sales.DTOs;
using System.Collections.Generic;
using System.Threading.Tasks;

namespace CheckBook.Application.Sales.Interfaces
{
    public interface IRecurringInvoiceService
    {
        Task<List<RecurringInvoiceDto>> GetAllAsync(int companyId);
        Task<RecurringInvoiceDto> CreateAsync(int companyId, RecurringInvoiceCreateDto dto);
        Task DeleteAsync(int id, int companyId);
        Task<RecurringRunNowResponseDto> RunNowAsync(int id, int companyId, string username);
    }
}
