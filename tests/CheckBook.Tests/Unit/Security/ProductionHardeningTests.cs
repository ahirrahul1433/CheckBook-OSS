using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Http.Json;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using CheckBook.API;
using CheckBook.API.Configuration;
using CheckBook.Application.Security.DTOs;
using CheckBook.Domain.AI;
using CheckBook.Domain.Common;
using CheckBook.Domain.Common.Exceptions;
using CheckBook.Infrastructure.AI;
using CheckBook.Infrastructure.Authentication;
using CheckBook.Infrastructure.Common.Services;
using CheckBook.Infrastructure.Persistence;
using CheckBook.Tests.Integration.API;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using Xunit;

namespace CheckBook.Tests.Unit.Security
{
    public class ProductionHardeningTests
    {
        private sealed class ExternalCallGuardHandler : HttpMessageHandler
        {
            public int ExternalCallCount { get; private set; }
            protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
            {
                var host = request.RequestUri?.Host ?? string.Empty;
                if (!host.Equals("127.0.0.1", StringComparison.OrdinalIgnoreCase) &&
                    !host.Equals("localhost", StringComparison.OrdinalIgnoreCase))
                {
                    ExternalCallCount++;
                    throw new InvalidOperationException("External AI endpoint must not be called when server kill-switch is disabled.");
                }

                // Simulate unavailable local Ollama fallback
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.ServiceUnavailable));
            }
        }

        [Theory]
        [InlineData(null)]
        [InlineData("")]
        [InlineData("   ")]
        [InlineData("too-short-secret")]
        [InlineData("CHANGE_ME_USE_AT_LEAST_32_CHARACTERS_SECRET_KEY")]
        [InlineData("prefix_change_me_at_least_32_characters_long")]
        [InlineData("__OVERRIDDEN_BY_ENV__")]
        public void JwtKeyValidator_RejectsWeakOrPlaceholderSecrets(string? badKey)
        {
            Assert.Throws<InvalidOperationException>(() => JwtKeyValidator.ValidateAndGetKey(badKey));
        }

        [Fact]
        public void JwtKeyValidator_AcceptsStrongSecret()
        {
            const string strong = "StrongProdJwtSigningKey_AtLeast32Characters!";
            Assert.Equal(strong, JwtKeyValidator.ValidateAndGetKey(strong));
        }

        [Fact]
        public async Task HybridAiModelProvider_EnforcesServerAllowExternalKillSwitch_OverCompanySetting()
        {
            var dbName = $"AiKillSwitch_{Guid.NewGuid():N}";
            var dpProvider = DataProtectionProvider.Create("CheckBook.Tests.KillSwitch");
            var protector = dpProvider.CreateProtector(CompanyAiSettingsService.DataProtectionPurpose);

            var services = new ServiceCollection();
            services.AddDbContext<ApplicationDbContext>(opts =>
                opts.UseInMemoryDatabase(dbName)
                    .ConfigureWarnings(w => w.Ignore(InMemoryEventId.TransactionIgnoredWarning)));
            services.AddScoped<CheckBook.Application.Common.Interfaces.IExecutionContext>(_ =>
            {
                var exec = new ExecutionContextImpl();
                exec.Initialize(42, 1, ActorType.User, "admin", Roles.Admin, true);
                return exec;
            });

            using var sp = services.BuildServiceProvider();
            await using (var scope = sp.CreateAsyncScope())
            {
                var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
                db.CompanyAiSettings.Add(new CompanyAiSetting
                {
                    CompanyId = 42,
                    PrimaryProvider = AiProviderType.OpenAiCompatible,
                    AllowExternalProvider = true,
                    EncryptedApiKey = protector.Protect("key-company-secret-1234"),
                    ModelName = "gpt-4o-mini",
                    CustomEndpointUrl = "https://api.openai.com/v1/chat/completions",
                    UpdatedBy = "admin",
                    UpdatedAt = DateTime.UtcNow
                });
                await db.SaveChangesAsync();
            }

            var handler = new ExternalCallGuardHandler();
            var httpFactory = new Mock<IHttpClientFactory>();
            httpFactory.Setup(x => x.CreateClient("AiProvider")).Returns(() => new HttpClient(handler));

            var config = new ConfigurationBuilder()
                .AddInMemoryCollection(new Dictionary<string, string?>
                {
                    ["Ai:PrimaryProvider"] = "Deterministic",
                    ["Ai:AllowExternalProvider"] = "false"
                })
                .Build();

            var execCtx = new ExecutionContextImpl();
            execCtx.Initialize(42, 1, ActorType.User, "admin", Roles.Admin, true);

            var provider = new HybridAiModelProvider(
                httpFactory.Object,
                config,
                NullLogger<HybridAiModelProvider>.Instance,
                dpProvider,
                execCtx,
                sp.GetRequiredService<IServiceScopeFactory>());

            await Assert.ThrowsAsync<BusinessException>(() =>
                provider.GenerateMultimodalJsonAsync("sys", "user", new byte[] { 1, 2, 3 }, "image/png"));

            var textRes = await provider.GenerateJsonAsync("sys", "user");
            Assert.Null(textRes);
            Assert.Equal(0, handler.ExternalCallCount);
        }

        [Fact]
        public async Task AttachmentService_DatabaseStorageMode_UploadsDownloadsDeletes_WithoutWritingToDisk()
        {
            var dbName = $"DbAttachments_{Guid.NewGuid():N}";
            var tempDir = Path.Combine(Path.GetTempPath(), $"checkbook_no_disk_{Guid.NewGuid():N}");
            var options = new DbContextOptionsBuilder<ApplicationDbContext>()
                .UseInMemoryDatabase(dbName)
                .ConfigureWarnings(w => w.Ignore(InMemoryEventId.TransactionIgnoredWarning))
                .Options;

            var exec = new ExecutionContextImpl();
            exec.Initialize(7, 1, ActorType.User, "operator", Roles.Operator, true);

            await using var db = new ApplicationDbContext(options, exec);
            var svc = new AttachmentService(db, tempDir, useDatabaseStorage: true);

            var payload = Encoding.UTF8.GetBytes("%PDF-1.4 sample invoice bytes");
            var uploaded = await svc.UploadAsync(7, "Invoice", 55, "invoice_55.pdf", "application/pdf", payload, "operator");

            Assert.True(uploaded.Id > 0);
            Assert.Equal(payload.LongLength, uploaded.SizeBytes);
            Assert.False(Directory.Exists(tempDir));

            var downloaded = await svc.DownloadAsync(7, uploaded.Id);
            Assert.NotNull(downloaded);
            Assert.Equal(payload, downloaded!.Bytes);
            Assert.Equal("invoice_55.pdf", downloaded.FileName);

            // Ensure FileContent binary payload is excluded from AuditLogs
            var auditLogs = await db.AuditLogs.AsNoTracking().ToListAsync();
            Assert.NotEmpty(auditLogs);
            Assert.All(auditLogs, log =>
                Assert.DoesNotContain("FileContent", log.NewValues ?? string.Empty, StringComparison.OrdinalIgnoreCase));

            await svc.DeleteAsync(7, uploaded.Id, "operator");
            Assert.Null(await svc.DownloadAsync(7, uploaded.Id));
            Assert.False(Directory.Exists(tempDir));
        }

        [Fact]
        public async Task LoginEndpoint_EnforcesFixedWindowRateLimit_Returning429AfterLimit()
        {
            var dbName = $"RateLimitDb_{Guid.NewGuid():N}";
            const string jwtKey = "TestOnlySuperSecretJwtSigningKey_AtLeast32Chars!";

            using var baseFactory = new WebApplicationFactory<Program>();
            using var factory = baseFactory.WithWebHostBuilder(builder =>
            {
                builder.UseSetting("Jwt:Key", jwtKey);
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
                        ["BOOTSTRAP_ADMIN_ENABLED"] = "false",
                        ["RateLimiting:Enabled"] = "true"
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

            var client = factory.CreateClient();
            HttpStatusCode? eleventhStatus = null;
            for (int i = 1; i <= 11; i++)
            {
                var res = await client.PostAsJsonAsync("/api/User/login", new LoginDto
                {
                    UserName = $"nobody_{i}",
                    Password = "WrongPassword123!"
                });
                if (i <= 10)
                {
                    Assert.NotEqual(HttpStatusCode.TooManyRequests, res.StatusCode);
                }
                else
                {
                    eleventhStatus = res.StatusCode;
                }
            }

            Assert.Equal(HttpStatusCode.TooManyRequests, eleventhStatus);
        }
    }
}
