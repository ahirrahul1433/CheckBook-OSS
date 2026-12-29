using CheckBook.Domain.Common;
using CheckBook.Application.Accounting.DTOs;
using CheckBook.Application.Inventory.DTOs;
using CheckBook.Application.Sales.DTOs;
using CheckBook.Domain.Masters;
using CheckBook.Domain.Accounting;
using CheckBook.Application.Masters.DTOs;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

namespace CheckBook.Application.Masters.Interfaces
{
    public interface IPartyService
    {
        Task<IEnumerable<PartyDto>> GetPartiesAsync(int companyId);
        Task<PartyDto?> GetPartyAsync(int id);
        Task<PartyBalanceDto?> GetPartyBalanceAsync(int id, int companyId);
        Task<PartyBalanceDto> GetPartyBalanceBeforeInvoiceAsync(
            int partyId,
            int invoiceId,
            int companyId,
            CancellationToken ct = default);
        Task<PartyDto> CreatePartyAsync(PartyCreateDto dto, string? username);
        Task UpdatePartyAsync(int id, PartyCreateDto dto, string? username);
        Task DeletePartyAsync(int id);
        Task<BulkDeleteResultDto> BulkDeletePartiesAsync(IReadOnlyCollection<int> ids, int? companyId = null);
    }
}
