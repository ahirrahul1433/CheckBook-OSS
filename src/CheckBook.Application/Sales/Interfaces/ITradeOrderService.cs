using CheckBook.Application.Sales.DTOs;
using System.Collections.Generic;
using System.Threading.Tasks;

namespace CheckBook.Application.Sales.Interfaces
{
    public interface ITradeOrderService
    {
        Task<IEnumerable<TradeOrderDto>> GetOrdersAsync(int companyId, string? orderType = null, string? status = null, bool includeCancelled = false);
        Task<TradeOrderDto?> GetOrderAsync(int id, int companyId);
        Task<TradeOrderDto> CreateOrderAsync(TradeOrderCreateUpdateDto dto, int companyId, string username);
        Task<TradeOrderDto> UpdateOrderAsync(int id, TradeOrderCreateUpdateDto dto, int companyId, string username);
        Task CancelOrderAsync(int id, int companyId, string username);
        Task<ConvertOrderToInvoiceResponseDto> ConvertToInvoiceAsync(int id, ConvertOrderToInvoiceRequestDto request, int companyId, string username);
    }
}
