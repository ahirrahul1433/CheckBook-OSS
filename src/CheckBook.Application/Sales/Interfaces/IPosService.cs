using CheckBook.Application.Sales.DTOs;
using System.Threading.Tasks;

namespace CheckBook.Application.Sales.Interfaces
{
    public interface IPosService
    {
        Task<PosShiftDto?> GetActiveShiftAsync(int companyId);
        Task<PosShiftDto> OpenShiftAsync(int companyId, string username, OpenShiftRequestDto dto);
        Task<PosCheckoutResponseDto> CheckoutAsync(int companyId, string username, PosCheckoutRequestDto dto);
        Task<PosShiftDto> CloseShiftAsync(int companyId, string username, CloseShiftRequestDto dto);
    }
}
