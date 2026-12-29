using CheckBook.Application.Security.DTOs;

namespace CheckBook.Application.Security.Interfaces
{
    /// <summary>
    /// Handles user authentication and JWT token generation.
    /// Extracted from UserController to enforce separation of concerns.
    /// </summary>
    public interface IAuthService
    {
        Task<LoginResponseDto> LoginAsync(LoginDto dto);
        Task<RefreshTokenResponseDto> RefreshTokenAsync(RefreshTokenRequestDto dto, CancellationToken cancellationToken = default);
        Task LogoutAsync(int userId);
        Task<IEnumerable<CheckBook.Application.Masters.DTOs.CompanyDto>> GetAuthorizedCompaniesAsync(int userId);
        Task<CompanyContextResponseDto> GetCompanyContextAsync(int userId, int companyId);
    }
}
