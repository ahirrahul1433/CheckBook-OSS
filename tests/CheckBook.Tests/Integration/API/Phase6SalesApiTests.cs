using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Xunit;
using CheckBook.API;
using CheckBook.Application.Sales.DTOs;
using System;
using System.Collections.Generic;

namespace CheckBook.Tests.Integration.API
{
    public class Phase6SalesApiTests : IClassFixture<WebApplicationFactory<Program>>
    {
        private readonly WebApplicationFactory<Program> _factory;

        public Phase6SalesApiTests(WebApplicationFactory<Program> factory)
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
                client.DefaultRequestHeaders.Add("X-Test-Permission", permission);
            
            client.DefaultRequestHeaders.Add("X-Company-Id", "1");
            return client;
        }

        [Fact]
        public async Task CreateSalesInvoice_UnauthorizedOverride_ReturnsForbiddenOrBadRequest()
        {
            // The API logic throws UnauthorizedAccessException in the application layer, which might map to 403 or 400.
            var client = CreateClientWithRole("SalesUser"); // Missing PriceOverride permission

            var dto = new InvoiceCreateDto
            {
                CompanyId = 1, PartyId = 101, InvoiceType = "Sales", InvoiceDate = DateTime.UtcNow,
                Items = new List<InvoiceItemCreateDto>
                {
                    new InvoiceItemCreateDto { ProductId = 101, Quantity = 1, Rate = 50, IsPriceOverridden = true, OverrideReason = "Test" }
                }
            };

            var response = await client.PostAsJsonAsync("/api/invoice", dto);

            // Our exception middleware returns 400 for ArgumentException/UnauthorizedAccessException, or 403.
            Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
            
            
        }

        [Fact]
        public async Task CreateSalesReturn_MissingOriginalInvoiceId_ReturnsBadRequest()
        {
            var client = CreateClientWithRole("Admin", "Sales.Create");

            var dto = new InvoiceCreateDto
            {
                CompanyId = 1, PartyId = 101, InvoiceType = "SalesReturn", InvoiceDate = DateTime.UtcNow,
                OriginalInvoiceId = null, // Missing!
                Items = new List<InvoiceItemCreateDto>
                {
                    new InvoiceItemCreateDto { ProductId = 101, Quantity = 1 }
                }
            };

            var response = await client.PostAsJsonAsync("/api/invoice", dto);

            Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
            
            
        }
    }
}
