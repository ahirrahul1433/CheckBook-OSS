using CheckBook.Application.Common.DTOs;
using CheckBook.Application.Sales.DTOs;
using System.Collections.Generic;
using System.Threading.Tasks;


namespace CheckBook.Application.Sales.Interfaces
{
    public sealed record InvoicePageResult(
        IReadOnlyList<InvoiceDto> Items,
        int TotalCount,
        int Page,
        int PageSize)
    {
        public bool HasMore => (long)Page * PageSize < TotalCount;
    }

    public interface IInvoiceService
    {
        Task<IEnumerable<InvoiceDto>> GetInvoicesAsync(
            int companyId,
            int? financialYearId = null,
            DateTime? fromDate = null,
            DateTime? toDate = null,
            int? page = null,
            int? pageSize = null,
            bool? onlyCancelled = null,
            string? invoiceType = null,
            bool summaryOnly = false);
        Task<InvoicePageResult> GetInvoicesPagedAsync(
            int companyId,
            int? financialYearId = null,
            DateTime? fromDate = null,
            DateTime? toDate = null,
            int? page = null,
            int? pageSize = null,
            bool? onlyCancelled = null,
            string? invoiceType = null,
            bool summaryOnly = false);
        Task<InvoiceDetailsDto?> GetInvoiceDetailsAsync(int id, int companyId);
        Task<LastRateDto?> GetLastRateAsync(int companyId, int partyId, int productId, string invoiceType);
        Task<int> CreateInvoiceAsync(InvoiceCreateDto dto, int companyId, string username, bool canOverridePrice = false);
        Task UpdateInvoiceAsync(int id, InvoiceCreateDto dto, int companyId, string username, bool canOverridePrice = false);
        Task CancelInvoiceAsync(int id, int companyId, string username);
        Task<AuditActionResultDto> AuditInvoiceAsync(int id, int companyId, string username, string role);
        Task<AuditActionResultDto> UnlockInvoiceAuditAsync(int id, int companyId, string reason, string username);
        Task<string> RenumberInvoiceAsync(int id, int companyId, string newNumber, string? reason, string username);
    }
}


