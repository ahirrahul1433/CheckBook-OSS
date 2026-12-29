using System;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Text.Json;
using System.Threading.Tasks;
using CheckBook.API;
using CheckBook.API.Configuration;
using CheckBook.Infrastructure.Persistence;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace CheckBook.Tests.Integration.API
{
    public class CloudHostingRoutingTests : IDisposable
    {
        private readonly string _tempWebRoot;

        public CloudHostingRoutingTests()
        {
            _tempWebRoot = Path.Combine(Path.GetTempPath(), $"checkbook_wwwroot_{Guid.NewGuid():N}");
            Directory.CreateDirectory(Path.Combine(_tempWebRoot, "assets"));
            File.WriteAllText(Path.Combine(_tempWebRoot, "index.html"), "<html><body>CHECKBOOK_SPA</body></html>");
            File.WriteAllText(Path.Combine(_tempWebRoot, "assets", "app.js"), "console.log('ok');");
        }

        public void Dispose()
        {
            try
            {
                if (Directory.Exists(_tempWebRoot))
                {
                    Directory.Delete(_tempWebRoot, recursive: true);
                }
            }
            catch
            {
                // Ignore temp cleanup failure
            }
        }

        [Fact]
        public void RenderServerConfiguration_ResolvesPortCorrectly()
        {
            var cfg = new ConfigurationBuilder().Build();

            Assert.Null(RenderServerConfiguration.ResolveListenPort(cfg, _ => null));
            Assert.Equal(8080, RenderServerConfiguration.ResolveListenPort(cfg, k => k == "PORT" ? "8080" : null));
            Assert.Equal(10000, RenderServerConfiguration.ResolveListenPort(cfg, k => k == "RENDER" ? "true" : null));

            Assert.Throws<InvalidOperationException>(() =>
                RenderServerConfiguration.ResolveListenPort(cfg, k => k == "PORT" ? "abc" : null));
            Assert.Throws<InvalidOperationException>(() =>
                RenderServerConfiguration.ResolveListenPort(cfg, k => k == "PORT" ? "70000" : null));
        }

        [Fact]
        public async Task SingleUrlHosting_HealthApiExclusionAndSpaFallback_WorkCorrectly()
        {
            const string jwtKey = "TestOnlySuperSecretJwtSigningKey_AtLeast32Chars!";
            var dbName = $"CloudRoutingDb_{Guid.NewGuid():N}";

            using var baseFactory = new WebApplicationFactory<Program>();
            using var factory = baseFactory.WithWebHostBuilder(builder =>
            {
                builder.UseSetting("Jwt:Key", jwtKey);
                builder.UseSetting("webroot", _tempWebRoot);
                builder.ConfigureAppConfiguration((_, cfg) =>
                {
                    cfg.AddInMemoryCollection(new Dictionary<string, string?>
                    {
                        ["Jwt:Key"] = jwtKey,
                        ["Jwt:Issuer"] = "CheckBookAPI",
                        ["Jwt:Audience"] = "CheckBookApp",
                        ["ConnectionStrings:DefaultConnection"] = string.Empty,
                        ["DATABASE_URL"] = string.Empty,
                        ["RUN_MIGRATIONS_ON_STARTUP"] = "false",
                        ["BOOTSTRAP_ADMIN_ENABLED"] = "false"
                    });
                });
                builder.ConfigureServices(services =>
                {
                    IsolatedTestApiFactoryExtensions.RemoveDbContextRegistrations(services);
                    services.AddDbContext<ApplicationDbContext>(opts =>
                        opts.UseInMemoryDatabase(dbName)
                            .ConfigureWarnings(w => w.Ignore(InMemoryEventId.TransactionIgnoredWarning)));
                });
            });

            var client = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });

            // Health endpoints return 200 JSON with zero secrets
            var liveRes = await client.GetAsync("/health/live");
            Assert.Equal(HttpStatusCode.OK, liveRes.StatusCode);
            var liveJson = await liveRes.Content.ReadAsStringAsync();
            Assert.Contains("Healthy", liveJson, StringComparison.Ordinal);

            var readyRes = await client.GetAsync("/health/ready");
            Assert.Equal(HttpStatusCode.OK, readyRes.StatusCode);
            var readyJson = await readyRes.Content.ReadAsStringAsync();
            Assert.Contains("Healthy", readyJson, StringComparison.Ordinal);
            Assert.DoesNotContain("Password", readyJson, StringComparison.OrdinalIgnoreCase);

            // Unknown /api/* returns JSON 404, never HTML
            var api404 = await client.GetAsync("/api/does-not-exist/123");
            Assert.Equal(HttpStatusCode.NotFound, api404.StatusCode);
            Assert.Equal("application/json", api404.Content.Headers.ContentType?.MediaType);
            var apiBody = await api404.Content.ReadAsStringAsync();
            using (var doc = JsonDocument.Parse(apiBody))
            {
                Assert.False(doc.RootElement.GetProperty("success").GetBoolean());
                Assert.Equal("NOT_FOUND", doc.RootElement.GetProperty("errorCode").GetString());
            }
            Assert.DoesNotContain("CHECKBOOK_SPA", apiBody, StringComparison.Ordinal);

            // Unknown /health/* never falls back to Flutter
            var health404 = await client.GetAsync("/health/unknown");
            Assert.Equal(HttpStatusCode.NotFound, health404.StatusCode);
            Assert.Equal("application/json", health404.Content.Headers.ContentType?.MediaType);

            // Missing static asset returns 404, never index.html
            var missingAsset = await client.GetAsync("/assets/missing.js");
            Assert.Equal(HttpStatusCode.NotFound, missingAsset.StatusCode);

            // Existing static asset returns 200
            var okAsset = await client.GetAsync("/assets/app.js");
            Assert.Equal(HttpStatusCode.OK, okAsset.StatusCode);
            Assert.Contains("console.log('ok')", await okAsset.Content.ReadAsStringAsync(), StringComparison.Ordinal);

            // Root & SPA client routes return index.html
            var rootRes = await client.GetAsync("/");
            Assert.Equal(HttpStatusCode.OK, rootRes.StatusCode);
            Assert.Contains("CHECKBOOK_SPA", await rootRes.Content.ReadAsStringAsync(), StringComparison.Ordinal);

            var spaRouteRes = await client.GetAsync("/login");
            Assert.Equal(HttpStatusCode.OK, spaRouteRes.StatusCode);
            Assert.Contains("CHECKBOOK_SPA", await spaRouteRes.Content.ReadAsStringAsync(), StringComparison.Ordinal);
        }
    }
}
