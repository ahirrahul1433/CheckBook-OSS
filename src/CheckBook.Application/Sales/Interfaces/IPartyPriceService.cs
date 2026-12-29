using System.Collections.Generic;
using System.Threading.Tasks;
using CheckBook.Application.Sales.DTOs;

namespace CheckBook.Application.Sales.Interfaces
{
    public interface IPartyPriceService
    {
        Task<List<PartyPriceListDto>> GetByPartyAsync(int companyId, int? partyId = null);
        Task<PartyPriceListDto> UpsertAsync(int companyId, PartyPriceUpsertDto dto);
        Task DeleteAsync(int companyId, int id);
        Task<PartyPriceResolveDto> ResolveAsync(int companyId, int partyId, int productId);
    }
}
