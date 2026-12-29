using System.Security.Claims;

namespace CheckBook.API.Extensions
{
    public static class ClaimsPrincipalExtensions
    {
        public static int GetCompanyId(this ClaimsPrincipal user)
        {
            var companyIdClaim = user.FindFirst("CompanyId")?.Value;
            if (string.IsNullOrEmpty(companyIdClaim) || !int.TryParse(companyIdClaim, out int companyId))
            {
                throw new UnauthorizedAccessException("Invalid or missing CompanyId in token.");
            }
            return companyId;
        }

        public static int? GetOptionalCompanyId(this ClaimsPrincipal user)
        {
            var companyIdClaim = user.FindFirst("CompanyId")?.Value;
            if (string.IsNullOrWhiteSpace(companyIdClaim))
            {
                return null;
            }
            if (!int.TryParse(companyIdClaim, out int companyId) || companyId < 0)
            {
                throw new UnauthorizedAccessException("Invalid CompanyId in token.");
            }
            return companyId == 0 ? null : companyId;
        }

        public static int GetUserId(this ClaimsPrincipal user)
        {
            var userIdClaim = user.FindFirst(ClaimTypes.NameIdentifier)?.Value;
            if (string.IsNullOrEmpty(userIdClaim) || !int.TryParse(userIdClaim, out int userId))
            {
                throw new UnauthorizedAccessException("Invalid or missing UserId in token.");
            }
            return userId;
        }
    }
}
