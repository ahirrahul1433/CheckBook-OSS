using System.Collections.Generic;
using System.Threading.Tasks;
using CheckBook.Application.Security.DTOs;

namespace CheckBook.Application.Security.Interfaces
{
    public interface IUserService
    {
        Task<IEnumerable<UserDto>> GetUsersAsync();
        Task<UserDto?> GetUserAsync(int id);
        Task<UserDto> CreateUserAsync(UserCreateDto dto);
        Task<bool> UpdateUserAsync(int id, UserUpdateDto dto);
        Task<bool> DeleteUserAsync(int id);
        Task ChangePasswordAsync(int userId, int? companyId, string currentPassword, string newPassword);
        Task AdminResetPasswordAsync(int targetUserId, int companyId, string newPassword);
    }
}
