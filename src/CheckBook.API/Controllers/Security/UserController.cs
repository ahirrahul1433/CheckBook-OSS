using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Mvc;
using CheckBook.Domain.Security;
using CheckBook.Application.Security.DTOs;
using CheckBook.Application.Security.Interfaces;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.RateLimiting;
using CheckBook.API.Extensions;
using CheckBook.Application.Common.Interfaces;
using CheckBook.Domain.Common.Exceptions;
using Microsoft.AspNetCore.Http;

namespace CheckBook.API.Controllers.Security
{
    [Route("api/[controller]")]
    [ApiController]
    [Authorize]
    public class UserController(IUserService userService, IAuthService authService, ICurrentUserService currentUserService) : ControllerBase
    {
        private readonly IUserService _userService = userService;
        private readonly IAuthService _authService = authService;
        private readonly ICurrentUserService _currentUserService = currentUserService;

        [HttpGet]
        [Authorize(Policy = "RequireAdmin")]
        public async Task<ActionResult<IEnumerable<UserDto>>> GetUsers()
        {
            var users = await _userService.GetUsersAsync();
            return Ok(users);
        }

        [HttpGet("{id}")]
        [Authorize(Policy = "RequireAdmin")]
        public async Task<ActionResult<UserDto>> GetUser(int id)
        {
            try
            {
                var user = await _userService.GetUserAsync(id);
                if (user == null)
                    return NotFound();
                
                return Ok(user);
            }
            catch (UnauthorizedAccessException)
            {
                return Forbid();
            }
        }

        [HttpPost]
        [Authorize(Policy = "RequireAdmin")]
        public async Task<ActionResult<UserDto>> CreateUser(UserCreateDto dto)
        {
            var user = await _userService.CreateUserAsync(dto);
            return CreatedAtAction(nameof(GetUser), new { id = user.Id }, user);
        }

        [HttpPut("{id}")]
        [Authorize(Policy = "RequireAdmin")]
        public async Task<IActionResult> UpdateUser(int id, UserUpdateDto dto)
        {
            try
            {
                var success = await _userService.UpdateUserAsync(id, dto);
                if (!success)
                    return NotFound();

                return NoContent();
            }
            catch (UnauthorizedAccessException)
            {
                return Forbid();
            }
        }

        [HttpDelete("{id}")]
        [Authorize(Policy = "RequireAdmin")]
        public async Task<IActionResult> DeleteUser(int id)
        {
            try
            {
                var success = await _userService.DeleteUserAsync(id);
                if (!success)
                    return NotFound();

                return NoContent();
            }
            catch (UnauthorizedAccessException)
            {
                return Forbid();
            }
        }

        [HttpPost("change-password")]
        [EnableRateLimiting("auth-sensitive")]
        public async Task<IActionResult> ChangePassword([FromBody] ChangePasswordDto dto)
        {
            var userId = User.GetUserId();
            var companyId = User.IsInRole(CheckBook.Domain.Common.Roles.SuperAdmin)
                ? User.GetOptionalCompanyId()
                : User.GetCompanyId();
            await _userService.ChangePasswordAsync(userId, companyId, dto.CurrentPassword, dto.NewPassword);
            return NoContent();
        }

        [HttpPost("{id}/reset-password")]
        [Authorize(Policy = "RequireAdmin")]
        [EnableRateLimiting("auth-sensitive")]
        public async Task<IActionResult> AdminResetPassword(int id, [FromBody] AdminResetPasswordDto dto)
        {
            var companyId = User.IsInRole(CheckBook.Domain.Common.Roles.SuperAdmin)
                ? (User.GetOptionalCompanyId() ?? 0)
                : User.GetCompanyId();
            await _userService.AdminResetPasswordAsync(id, companyId, dto.NewPassword);
            return NoContent();
        }

        [HttpPost("login")]
        [AllowAnonymous]
        [EnableRateLimiting("login")]
        public async Task<ActionResult> Login(LoginDto dto)
        {
            try
            {
                var response = await _authService.LoginAsync(dto);
                return Ok(response);
            }
            catch (BusinessException ex) when (string.Equals(ex.ErrorCode, "ACCOUNT_LOCKED", StringComparison.Ordinal))
            {
                return StatusCode(StatusCodes.Status429TooManyRequests, new
                {
                    success = false,
                    message = ex.Message,
                    errorCode = ex.ErrorCode
                });
            }
            catch (InvalidOperationException)
            {
                return Unauthorized(new
                {
                    success = false,
                    message = "Invalid username or password.",
                    errorCode = "INVALID_CREDENTIALS"
                });
            }
            catch (UnauthorizedAccessException)
            {
                return Unauthorized(new
                {
                    success = false,
                    message = "Invalid username or password.",
                    errorCode = "INVALID_CREDENTIALS"
                });
            }
        }

        [HttpPost("refresh")]
        [AllowAnonymous]
        [EnableRateLimiting("auth-sensitive")]
        public async Task<ActionResult> Refresh(
            [FromBody] RefreshTokenRequestDto dto,
            System.Threading.CancellationToken cancellationToken)
        {
            try
            {
                var response = await _authService.RefreshTokenAsync(dto, cancellationToken);
                return Ok(response);
            }
            catch (UnauthorizedAccessException)
            {
                return Unauthorized(new
                {
                    success = false,
                    message = "Session is no longer valid. Please login again.",
                    errorCode = "INVALID_REFRESH_TOKEN"
                });
            }
        }

        [HttpPost("logout")]
        [Authorize]
        public async Task<ActionResult> Logout()
        {
            var userId = User.GetUserId();
            await _authService.LogoutAsync(userId);
            return Ok(new { success = true, message = "Logged out successfully." });
        }

        [HttpGet("authorized-companies")]
        [Authorize]
        public async Task<ActionResult> GetAuthorizedCompanies()
        {
            if (User.Identity == null || !User.Identity.IsAuthenticated)
                return Unauthorized();

            var userIdClaim = User.FindFirst(System.Security.Claims.ClaimTypes.NameIdentifier)?.Value;
            if (string.IsNullOrEmpty(userIdClaim) || !int.TryParse(userIdClaim, out int userId))
                return Unauthorized();

            try
            {
                var companies = await _authService.GetAuthorizedCompaniesAsync(userId);
                return Ok(companies);
            }
            catch (UnauthorizedAccessException)
            {
                return Unauthorized();
            }
        }

        [HttpPost("context")]
        [Authorize]
        public async Task<ActionResult> GetCompanyContext(CompanyContextRequestDto dto)
        {
            if (User.Identity == null || !User.Identity.IsAuthenticated)
                return Unauthorized();

            var userIdClaim = User.FindFirst(System.Security.Claims.ClaimTypes.NameIdentifier)?.Value;
            if (string.IsNullOrEmpty(userIdClaim) || !int.TryParse(userIdClaim, out int userId))
                return Unauthorized();

            try
            {
                var context = await _authService.GetCompanyContextAsync(userId, dto.CompanyId);
                return Ok(context);
            }
            catch (UnauthorizedAccessException)
            {
                return StatusCode(StatusCodes.Status403Forbidden, new
                {
                    success = false,
                    message = "You do not have permission to access this company.",
                    errorCode = "FORBIDDEN"
                });
            }
            catch (InvalidOperationException)
            {
                return BadRequest(new
                {
                    success = false,
                    message = "Unable to switch company context.",
                    errorCode = "INVALID_COMPANY_CONTEXT"
                });
            }
        }
    }
}
