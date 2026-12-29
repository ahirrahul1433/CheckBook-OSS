using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Xunit;
using CheckBook.API;

namespace CheckBook.Tests.Integration.API
{
    public class VoucherAuthorizationTests : IClassFixture<WebApplicationFactory<Program>>
    {
        private readonly WebApplicationFactory<Program> _factory;

        public VoucherAuthorizationTests(WebApplicationFactory<Program> factory)
        {
            _factory = factory.WithIsolatedTestPostgres();
        }

        private HttpClient CreateClientWithRole(string role, string permission = "")
        {
            var client = _factory.CreateClient(new WebApplicationFactoryClientOptions
            {
                AllowAutoRedirect = false
            });

            client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue(TestAuthHandler.DefaultScheme);
            client.DefaultRequestHeaders.Add("X-Test-Role", role);
            if (!string.IsNullOrEmpty(permission))
            {
                client.DefaultRequestHeaders.Add("X-Test-Permission", permission);
            }

            return client;
        }

        [Theory]
        [InlineData("Viewer")]
        [InlineData("Operator")] // Operator shouldn't be able to Post, only Accountant
        public async Task PostVoucher_UnauthorizedRoles_ReturnsForbidden(string role)
        {
            var client = CreateClientWithRole(role);
            var response = await client.PostAsync("/api/Voucher/2147483647/post", null);

            Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        }

        [Fact]
        public async Task PostVoucher_AuthorizedRole_Accountant_ReachesController()
        {
            var client = CreateClientWithRole("Accountant");
            var response = await client.PostAsync("/api/Voucher/2147483647/post", null);

            // If it reaches the controller, it will likely return 404 or 400, but NOT 401 or 403.
            Assert.NotEqual(HttpStatusCode.Forbidden, response.StatusCode);
            Assert.NotEqual(HttpStatusCode.Unauthorized, response.StatusCode);
        }

        [Theory]
        [InlineData("Viewer")]
        [InlineData("Operator")]
        [InlineData("Accountant")] // Accountant shouldn't be able to Delete, only Admin
        public async Task DeleteVoucher_UnauthorizedRoles_ReturnsForbidden(string role)
        {
            var client = CreateClientWithRole(role);
            var response = await client.DeleteAsync("/api/Voucher/2147483647");

            Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        }

        [Fact]
        public async Task DeleteVoucher_AuthorizedRole_Admin_ReachesController()
        {
            var client = CreateClientWithRole("Admin");
            var response = await client.DeleteAsync("/api/Voucher/2147483647");

            Assert.NotEqual(HttpStatusCode.Forbidden, response.StatusCode);
            Assert.NotEqual(HttpStatusCode.Unauthorized, response.StatusCode);
        }

        [Theory]
        [InlineData("Viewer")]
        [InlineData("Operator")]
        public async Task ReverseVoucher_UnauthorizedRoles_ReturnForbidden(string role)
        {
            var client = CreateClientWithRole(role);
            var content = new System.Net.Http.StringContent("{\"reason\":\"test\"}", System.Text.Encoding.UTF8, "application/json");
            var response = await client.PostAsync("/api/Voucher/2147483647/reverse", content);

            Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        }

        [Theory]
        [InlineData("Accountant")]
        [InlineData("Admin")]
        [InlineData("SuperAdmin")]
        public async Task ReverseVoucher_AuthorizedRoles_ReachController(string role)
        {
            var client = CreateClientWithRole(role);
            var content = new System.Net.Http.StringContent("{\"reason\":\"test\"}", System.Text.Encoding.UTF8, "application/json");
            var response = await client.PostAsync("/api/Voucher/2147483647/reverse", content);

            Assert.NotEqual(HttpStatusCode.Forbidden, response.StatusCode);
            Assert.NotEqual(HttpStatusCode.Unauthorized, response.StatusCode);
        }
    }
}
