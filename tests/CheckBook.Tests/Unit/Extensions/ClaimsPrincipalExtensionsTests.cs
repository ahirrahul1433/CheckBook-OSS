using System.Security.Claims;
using CheckBook.API.Extensions;
using Xunit;

namespace CheckBook.Tests
{
    public class ClaimsPrincipalExtensionsTests
    {
        [Fact]
        public void GetCompanyId_ReturnsValidId_WhenClaimExists()
        {
            var claims = new[] { new Claim("CompanyId", "99") };
            var identity = new ClaimsIdentity(claims, "TestAuth");
            var user = new ClaimsPrincipal(identity);

            int companyId = user.GetCompanyId();

            Assert.Equal(99, companyId);
        }

        [Fact]
        public void GetCompanyId_ThrowsUnauthorized_WhenClaimMissing()
        {
            var user = new ClaimsPrincipal(new ClaimsIdentity());

            Assert.Throws<UnauthorizedAccessException>(() => user.GetCompanyId());
        }

        [Fact]
        public void GetUserId_ReturnsValidId_WhenClaimExists()
        {
            var claims = new[] { new Claim(ClaimTypes.NameIdentifier, "42") };
            var identity = new ClaimsIdentity(claims, "TestAuth");
            var user = new ClaimsPrincipal(identity);

            int userId = user.GetUserId();

            Assert.Equal(42, userId);
        }

        [Fact]
        public void GetUserId_ThrowsUnauthorized_WhenClaimMissing()
        {
            var user = new ClaimsPrincipal(new ClaimsIdentity());

            Assert.Throws<UnauthorizedAccessException>(() => user.GetUserId());
        }
    }
}
