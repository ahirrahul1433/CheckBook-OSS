using System.Collections.Generic;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Threading.Tasks;
using CheckBook.API;
using CheckBook.Application.Common.DTOs;
using CheckBook.Domain.Masters;
using CheckBook.Infrastructure.Persistence;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace CheckBook.Tests.Integration.API
{
    [Trait("Category", "Integration")]
    [Trait("Category", "PostgreSQL")]
    public class PrintTemplateCanvasApiTests : IClassFixture<WebApplicationFactory<Program>>
    {
        private readonly WebApplicationFactory<Program> _factory;

        public PrintTemplateCanvasApiTests(WebApplicationFactory<Program> factory)
        {
            _factory = factory.WithIsolatedTestPostgres();
        }

        private HttpClient CreateClient(string role)
        {
            var client = _factory.CreateClient(new WebApplicationFactoryClientOptions
            {
                AllowAutoRedirect = false
            });
            client.DefaultRequestHeaders.Authorization =
                new AuthenticationHeaderValue(TestAuthHandler.DefaultScheme);
            client.DefaultRequestHeaders.Add("X-Test-Role", role);
            return client;
        }

        private async Task EnsureCompany9999Async()
        {
            using var scope = _factory.Services.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
            var existing = await db.Companies.IgnoreQueryFilters().FirstOrDefaultAsync(c => c.Id == 9999);
            if (existing == null)
            {
                db.Companies.Add(new Company
                {
                    Id = 9999,
                    CompanyName = "Canvas Test Co",
                    CompanyCode = "CNV9999",
                    StateCode = "24",
                    IsActive = true
                });
                try
                {
                    await db.SaveChangesAsync();
                }
                catch (DbUpdateException)
                {
                    db.ChangeTracker.Clear();
                    await db.Database.ExecuteSqlRawAsync(
                        """UPDATE "Companies" SET "IsActive" = TRUE WHERE "Id" = 9999;""");
                }
            }
            else if (!existing.IsActive)
            {
                existing.IsActive = true;
                await db.SaveChangesAsync();
            }
        }

        [Theory]
        [InlineData("Viewer")]
        [InlineData("Accountant")]
        public async Task UpdatePrintTemplate_NonAdminRoles_ReturnsForbidden(string role)
        {
            var client = CreateClient(role);
            var res = await client.PutAsJsonAsync("/api/settings/print-template", new BillPrintTemplateDto());
            Assert.Equal(HttpStatusCode.Forbidden, res.StatusCode);
        }

        [Fact]
        public async Task Admin_Can_RoundTrip_CanvasLayouts_And_InvalidPayload_ReturnsBadRequest()
        {
            await EnsureCompany9999Async();
            var client = CreateClient("Admin");

            var badRes = await client.PutAsJsonAsync("/api/settings/print-template", new BillPrintTemplateDto
            {
                CanvasLayouts = new Dictionary<string, CanvasPrintLayoutDto>
                {
                    ["BadDocType"] = new CanvasPrintLayoutDto { DocType = "BadDocType" }
                }
            });
            Assert.Equal(HttpStatusCode.BadRequest, badRes.StatusCode);

            var payload = new BillPrintTemplateDto
            {
                DefaultPaperSize = "A4",
                CanvasLayouts = new Dictionary<string, CanvasPrintLayoutDto>
                {
                    ["SalesInvoice"] = new CanvasPrintLayoutDto
                    {
                        DocType = "SalesInvoice",
                        UseCustomCanvas = true,
                        PaperSize = "A4",
                        MarginMm = 8,
                        GridSizeMm = 2,
                        SnapToGrid = true,
                        Elements =
                        [
                            new CanvasElementDto
                            {
                                Id = "doc_title",
                                Type = "field",
                                Label = "Document Title",
                                FieldKey = "doc.title",
                                XMm = 130,
                                YMm = 10,
                                WMm = 65,
                                HMm = 8,
                                FontSizePt = 14,
                                IsBold = true,
                                Align = "right",
                                ColorHex = "#1E3A8A"
                            }
                        ]
                    },
                    ["ReceiptVoucher"] = new CanvasPrintLayoutDto
                    {
                        DocType = "ReceiptVoucher",
                        UseCustomCanvas = true,
                        PaperSize = "A5",
                        MarginMm = 6,
                        GridSizeMm = 2,
                        SnapToGrid = true,
                        Elements =
                        [
                            new CanvasElementDto
                            {
                                Id = "v_no",
                                Type = "field",
                                Label = "Voucher No",
                                FieldKey = "voucher.no",
                                XMm = 10,
                                YMm = 15,
                                WMm = 60,
                                HMm = 6,
                                FontSizePt = 10,
                                IsBold = true,
                                Align = "left",
                                ColorHex = "#111827"
                            }
                        ]
                    }
                }
            };

            var putRes = await client.PutAsJsonAsync("/api/settings/print-template", payload);
            Assert.Equal(HttpStatusCode.OK, putRes.StatusCode);

            var getDto = await client.GetFromJsonAsync<BillPrintTemplateDto>("/api/settings/print-template");
            Assert.NotNull(getDto?.CanvasLayouts);
            Assert.True(getDto!.CanvasLayouts!.ContainsKey("SalesInvoice"));
            Assert.True(getDto.CanvasLayouts.ContainsKey("ReceiptVoucher"));
            Assert.True(getDto.CanvasLayouts["SalesInvoice"].UseCustomCanvas);

            var resetRes = await client.PostAsync("/api/settings/print-template/reset", null);
            Assert.Equal(HttpStatusCode.OK, resetRes.StatusCode);
        }
    }
}
