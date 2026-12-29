using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using CheckBook.API;
using CheckBook.Application.AI;
using CheckBook.Application.AI.DTOs;
using CheckBook.Domain.AI;
using CheckBook.Domain.Common.Exceptions;
using CheckBook.Domain.Masters;
using CheckBook.Infrastructure.AI;
using CheckBook.Infrastructure.Authentication;
using CheckBook.Infrastructure.Persistence;
using CheckBook.Tests.Integration.API;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using Xunit;

namespace CheckBook.Tests.Integration.PostgreSQL
{
    public class Phase11DBYokTests : PostgreSQLIntegrationTestBase, IClassFixture<WebApplicationFactory<Program>>
    {
        private readonly WebApplicationFactory<Program> _factory;

        public Phase11DBYokTests(WebApplicationFactory<Program> factory)
        {
            _factory = factory.WithIsolatedTestPostgres();
        }

        private static int GenerateCompanyId() => new Random(Guid.NewGuid().GetHashCode()).Next(300000, 999999);

        private ApplicationDbContext CreateContext(int companyId)
        {
            var options = new DbContextOptionsBuilder<ApplicationDbContext>()
                .UseNpgsql(_connectionString)
                .Options;

            var exec = new ExecutionContextImpl();
            exec.Initialize(companyId, 1, Domain.Common.ActorType.User, "byok-admin", "Admin", true);
            return new ApplicationDbContext(options, exec);
        }

        private static async Task EnsureCompanyAsync(ApplicationDbContext context, int companyId)
        {
            if (!await context.Companies.AnyAsync(c => c.Id == companyId))
            {
                context.Companies.Add(new Company
                {
                    Id = companyId,
                    CompanyCode = $"BYOK{companyId}",
                    CompanyName = $"BYOK Test Co {companyId}",
                    Address = "Test",
                    StateCode = "27",
                    GSTNo = "27AAAAA0000A1Z5",
                    IsActive = true
                });
                await context.SaveChangesAsync();
            }
        }

        [Fact]
        public async Task UpdateAndGetSettings_EncryptsApiKeyInDb_MasksInDto_AndExcludesFromAuditLogs()
        {
            var companyId = GenerateCompanyId();
            await using var context = CreateContext(companyId);
            await EnsureCompanyAsync(context, companyId);

            var dpProvider = DataProtectionProvider.Create("CheckBook.Tests.BYOK");
            var svc = new CompanyAiSettingsService(context, dpProvider, NullLogger<CompanyAiSettingsService>.Instance);

            const string rawKey = "key-test-secret-99991234";
            var updated = await svc.UpdateSettingsAsync(companyId, new UpdateCompanyAiSettingsDto
            {
                PrimaryProvider = AiProviderType.OpenAiCompatible,
                AllowExternalProvider = true,
                ApiKey = rawKey,
                ModelName = "grok-3-mini",
                CustomEndpointUrl = "https://198.51.100.10/v1/chat/completions"
            }, "admin1");

            Assert.True(updated.HasApiKey);
            Assert.Equal("key-••••1234", updated.ApiKeyMask);
            Assert.Equal(AiProviderType.OpenAiCompatible, updated.PrimaryProvider);

            var dbEntity = await context.CompanyAiSettings.AsNoTracking().FirstAsync(x => x.CompanyId == companyId);
            Assert.NotNull(dbEntity.EncryptedApiKey);
            Assert.NotEqual(rawKey, dbEntity.EncryptedApiKey);
            Assert.DoesNotContain("99991234", dbEntity.EncryptedApiKey, StringComparison.Ordinal);

            var fetched = await svc.GetSettingsAsync(companyId);
            Assert.True(fetched.HasApiKey);
            Assert.Equal("key-••••1234", fetched.ApiKeyMask);

            // Update again with a new key to verify Modified audit log also excludes EncryptedApiKey
            await svc.UpdateSettingsAsync(companyId, new UpdateCompanyAiSettingsDto
            {
                PrimaryProvider = AiProviderType.Anthropic,
                AllowExternalProvider = true,
                ApiKey = "key-ant-another-5678",
                ModelName = "claude-3-5-haiku-latest"
            }, "admin1");

            var auditLogs = await context.AuditLogs
                .AsNoTracking()
                .Where(a => a.CompanyId == companyId && a.EntityType == nameof(CompanyAiSetting))
                .ToListAsync();

            Assert.NotEmpty(auditLogs);
            foreach (var log in auditLogs)
            {
                Assert.DoesNotContain("EncryptedApiKey", log.OldValues ?? string.Empty, StringComparison.OrdinalIgnoreCase);
                Assert.DoesNotContain("EncryptedApiKey", log.NewValues ?? string.Empty, StringComparison.OrdinalIgnoreCase);
                Assert.DoesNotContain(rawKey, log.NewValues ?? string.Empty, StringComparison.Ordinal);
                Assert.DoesNotContain("key-ant-another-5678", log.NewValues ?? string.Empty, StringComparison.Ordinal);
            }
        }

        [Theory]
        [InlineData(AiProviderType.OpenAiCompatible, "http://169.254.169.254/latest/meta-data")]
        [InlineData(AiProviderType.OpenAiCompatible, "https://169.254.169.254/latest/meta-data")]
        [InlineData(AiProviderType.OpenAiCompatible, "http://127.0.0.1:8080")]
        [InlineData(AiProviderType.Anthropic, "https://127.0.0.1/v1/messages")]
        [InlineData(AiProviderType.Gemini, "https://localhost:8443")]
        [InlineData(AiProviderType.OpenAiCompatible, "https://10.0.0.5/v1")]
        [InlineData(AiProviderType.OpenAiCompatible, "https://172.16.0.10/v1")]
        [InlineData(AiProviderType.OpenAiCompatible, "https://192.168.1.50/v1")]
        [InlineData(AiProviderType.OpenAiCompatible, "http://api.openai.com/v1/chat/completions")]
        public void SsrfValidator_BlocksUnsafeExternalEndpoints(AiProviderType provider, string url)
        {
            Assert.Throws<BusinessException>(() => AiEndpointValidator.ValidateAndNormalize(provider, url));
        }

        [Fact]
        public void SsrfValidator_AllowsLocalOllama_AndHttpsExternalEndpoints()
        {
            // Server-configured local Ollama allows loopback http:// and https://
            Assert.Equal("http://127.0.0.1:11434", AiEndpointValidator.ValidateAndNormalize(AiProviderType.Ollama, "http://127.0.0.1:11434/", allowServerLoopback: true));
            Assert.Equal("https://127.0.0.1:11434", AiEndpointValidator.ValidateAndNormalize(AiProviderType.Ollama, "https://127.0.0.1:11434/", allowServerLoopback: true));

            // Tenant-supplied Ollama endpoints block loopback, private RFC1918, IPv6 loopback, and metadata unconditionally
            Assert.Throws<BusinessException>(() => AiEndpointValidator.ValidateAndNormalize(AiProviderType.Ollama, "http://127.0.0.1:11434/"));
            Assert.Throws<BusinessException>(() => AiEndpointValidator.ValidateAndNormalize(AiProviderType.Ollama, "http://127.0.0.1:5432/"));
            Assert.Throws<BusinessException>(() => AiEndpointValidator.ValidateAndNormalize(AiProviderType.Ollama, "http://10.0.0.1:11434/"));
            Assert.Throws<BusinessException>(() => AiEndpointValidator.ValidateAndNormalize(AiProviderType.Ollama, "http://[::1]:11434/"));
            Assert.Throws<BusinessException>(() => AiEndpointValidator.ValidateAndNormalize(AiProviderType.Ollama, "http://169.254.169.254/latest/meta-data"));
            Assert.Throws<BusinessException>(() => AiEndpointValidator.ValidateAndNormalize(AiProviderType.Ollama, "http://169.254.169.254/latest/meta-data", allowServerLoopback: true));
            Assert.Throws<BusinessException>(() => AiEndpointValidator.ValidateAndNormalize(AiProviderType.Ollama, "http://[fd00:ec2::254]/latest/meta-data", allowServerLoopback: true));

            Assert.Equal("https://api.x.ai/v1/chat/completions", AiEndpointValidator.ValidateAndNormalize(AiProviderType.OpenAiCompatible, "https://api.x.ai/v1/chat/completions"));
        }

        [Fact]
        public async Task AiSettingsEndpoints_EnforceRequireAdmin_AndReturnMaskedKeyForAdmin()
        {
            const int companyId = 9999; // Matches TestAuthHandler's CompanyId claim
            await using (var setupCtx = CreateContext(companyId))
            {
                await EnsureCompanyAsync(setupCtx, companyId);
            }

            foreach (var role in new[] { "Viewer", "Operator" })
            {
                var client = _factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
                client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue(TestAuthHandler.DefaultScheme);
                client.DefaultRequestHeaders.Add("X-Test-Role", role);
                client.DefaultRequestHeaders.Add("X-Test-CompanyId", companyId.ToString());

                var getRes = await client.GetAsync("/api/ai/settings");
                Assert.Equal(HttpStatusCode.Forbidden, getRes.StatusCode);

                var putRes = await client.PutAsJsonAsync("/api/ai/settings", new UpdateCompanyAiSettingsDto
                {
                    PrimaryProvider = AiProviderType.Gemini,
                    AllowExternalProvider = true,
                    ApiKey = "dummy-gemini-key-1234"
                });
                Assert.Equal(HttpStatusCode.Forbidden, putRes.StatusCode);
            }

            var adminClient = _factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
            adminClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue(TestAuthHandler.DefaultScheme);
            adminClient.DefaultRequestHeaders.Add("X-Test-Role", "Admin");
            adminClient.DefaultRequestHeaders.Add("X-Test-CompanyId", companyId.ToString());

            const string secretKey = "key-live-secret-9876";
            var adminPut = await adminClient.PutAsJsonAsync("/api/ai/settings", new UpdateCompanyAiSettingsDto
            {
                PrimaryProvider = AiProviderType.OpenAiCompatible,
                AllowExternalProvider = true,
                ApiKey = secretKey,
                ModelName = "gpt-4o-mini",
                CustomEndpointUrl = "https://198.51.100.10/v1/chat/completions"
            });
            Assert.Equal(HttpStatusCode.OK, adminPut.StatusCode);

            var adminGet = await adminClient.GetAsync("/api/ai/settings");
            Assert.Equal(HttpStatusCode.OK, adminGet.StatusCode);
            var body = await adminGet.Content.ReadAsStringAsync();
            Assert.DoesNotContain(secretKey, body, StringComparison.Ordinal);

            var dto = JsonSerializer.Deserialize<CompanyAiSettingsDto>(body, new JsonSerializerOptions { PropertyNameCaseInsensitive = true });
            Assert.NotNull(dto);
            Assert.True(dto!.HasApiKey);
            Assert.Equal("key-••••9876", dto.ApiKeyMask);
            Assert.Equal(AiProviderType.OpenAiCompatible, dto.PrimaryProvider);
        }

        private sealed class CapturingHttpMessageHandler : HttpMessageHandler
        {
            private readonly Func<HttpRequestMessage, string, HttpResponseMessage> _responder;
            public HttpRequestMessage? LastRequest { get; private set; }
            public string? LastBody { get; private set; }

            public CapturingHttpMessageHandler(Func<HttpRequestMessage, string, HttpResponseMessage> responder)
            {
                _responder = responder;
            }

            protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
            {
                LastRequest = request;
                LastBody = request.Content != null ? await request.Content.ReadAsStringAsync(cancellationToken) : null;
                return _responder(request, LastBody ?? string.Empty);
            }
        }

        [Fact]
        public async Task HybridProvider_OpenAiCompatibleAndAnthropicAdapters_FormatRequestsAndRejectCallAudio()
        {
            var companyId = GenerateCompanyId();
            var dpProvider = DataProtectionProvider.Create("CheckBook.Tests.BYOK.Adapters");

            var services = new ServiceCollection();
            services.AddDbContext<ApplicationDbContext>(o => o.UseNpgsql(_connectionString));
            services.AddSingleton<IDataProtectionProvider>(dpProvider);
            services.AddScoped<CheckBook.Application.Common.Interfaces.IExecutionContext>(_ =>
            {
                var ctx = new ExecutionContextImpl();
                ctx.Initialize(companyId, 1, Domain.Common.ActorType.User, "admin", "Admin", true);
                return ctx;
            });

            using var sp = services.BuildServiceProvider();
            using (var scope = sp.CreateScope())
            {
                var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
                await EnsureCompanyAsync(db, companyId);
                var settingsSvc = new CompanyAiSettingsService(db, dpProvider, NullLogger<CompanyAiSettingsService>.Instance);
                await settingsSvc.UpdateSettingsAsync(companyId, new UpdateCompanyAiSettingsDto
                {
                    PrimaryProvider = AiProviderType.OpenAiCompatible,
                    AllowExternalProvider = true,
                    ApiKey = "key-grok-test-1234",
                    ModelName = "grok-3-mini",
                    CustomEndpointUrl = "https://198.51.100.10/v1/chat/completions"
                }, "admin");
            }

            var openAiHandler = new CapturingHttpMessageHandler((_, _) => new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent("{\"choices\":[{\"message\":{\"content\":\"{\\\"ok\\\":true}\"}}]}", Encoding.UTF8, "application/json")
            });
            var httpFactory = new Mock<IHttpClientFactory>();
            httpFactory.Setup(x => x.CreateClient("AiProvider")).Returns(() => new HttpClient(openAiHandler));

            var config = new ConfigurationBuilder()
                .AddInMemoryCollection(new Dictionary<string, string?>
                {
                    ["Ai:AllowExternalProvider"] = "true"
                })
                .Build();
            var execCtx = sp.GetRequiredService<CheckBook.Application.Common.Interfaces.IExecutionContext>();
            var scopeFactory = sp.GetRequiredService<IServiceScopeFactory>();

            var provider = new HybridAiModelProvider(
                httpFactory.Object,
                config,
                NullLogger<HybridAiModelProvider>.Instance,
                dpProvider,
                execCtx,
                scopeFactory);

            var openAiResult = await provider.GenerateJsonAsync("sys", "usr");
            Assert.Equal("{\"ok\":true}", openAiResult);
            Assert.NotNull(openAiHandler.LastRequest);
            Assert.Equal("https://198.51.100.10/v1/chat/completions", openAiHandler.LastRequest!.RequestUri!.ToString());
            Assert.Equal("Bearer", openAiHandler.LastRequest.Headers.Authorization?.Scheme);
            Assert.Equal("key-grok-test-1234", openAiHandler.LastRequest.Headers.Authorization?.Parameter);
            Assert.Contains("\"model\":\"grok-3-mini\"", openAiHandler.LastBody);

            await Assert.ThrowsAsync<BusinessException>(() =>
                provider.GenerateMultimodalJsonAsync("sys", "usr", new byte[] { 1, 2, 3 }, "audio/mp3"));

            // Switch company to Anthropic and test /v1/messages formatting + call-audio rejection
            using (var scope = sp.CreateScope())
            {
                var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
                var settingsSvc = new CompanyAiSettingsService(db, dpProvider, NullLogger<CompanyAiSettingsService>.Instance);
                await settingsSvc.UpdateSettingsAsync(companyId, new UpdateCompanyAiSettingsDto
                {
                    PrimaryProvider = AiProviderType.Anthropic,
                    AllowExternalProvider = true,
                    ApiKey = "key-ant-test-4321",
                    ModelName = "claude-3-5-haiku-latest"
                }, "admin");
            }

            var anthropicHandler = new CapturingHttpMessageHandler((_, _) => new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent("{\"content\":[{\"type\":\"text\",\"text\":\"Hello from Claude\"}]}", Encoding.UTF8, "application/json")
            });
            httpFactory.Setup(x => x.CreateClient("AiProvider")).Returns(() => new HttpClient(anthropicHandler));

            var anthropicResult = await provider.GenerateTextAsync("sys-prompt", "usr-prompt");
            Assert.Equal("Hello from Claude", anthropicResult);
            Assert.NotNull(anthropicHandler.LastRequest);
            Assert.Equal("https://api.anthropic.com/v1/messages", anthropicHandler.LastRequest!.RequestUri!.ToString());
            Assert.Equal("key-ant-test-4321", anthropicHandler.LastRequest.Headers.GetValues("x-api-key").Single());
            Assert.Equal("2023-06-01", anthropicHandler.LastRequest.Headers.GetValues("anthropic-version").Single());
            Assert.Contains("\"model\":\"claude-3-5-haiku-latest\"", anthropicHandler.LastBody);

            await Assert.ThrowsAsync<BusinessException>(() =>
                provider.GenerateMultimodalJsonAsync("sys", "usr", new byte[] { 1, 2, 3 }, "audio/wav"));
        }
    }
}
