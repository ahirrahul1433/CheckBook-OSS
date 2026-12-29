using System;
using System.Collections.Generic;
using System.IdentityModel.Tokens.Jwt;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Threading;
using System.Threading.Tasks;
using CheckBook.API;
using CheckBook.Application.Administration.DTOs;
using CheckBook.Application.Administration.Interfaces;
using CheckBook.Application.Common.Interfaces;
using CheckBook.Application.Security.DTOs;
using CheckBook.Domain.Common;
using CheckBook.Domain.Masters;
using CheckBook.Domain.Security;
using CheckBook.Infrastructure.Administration.Services;
using CheckBook.Infrastructure.Authentication;
using CheckBook.Infrastructure.Persistence;
using CheckBook.Tests.Integration.API;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using Npgsql;
using Xunit;

namespace CheckBook.Tests.Unit.Services
{
    public class DesktopStabilityAndRefreshTests
    {
        private const string TestJwtKey = "DesktopStabilityTestJwtKey_AtLeast32Chars!";

        private static WebApplicationFactory<Program> CreateTestApiFactory(string dbName)
        {
            return new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
            {
                builder.UseSetting("Jwt:Key", TestJwtKey);
                builder.ConfigureAppConfiguration((_, cfg) =>
                {
                    cfg.AddInMemoryCollection(new Dictionary<string, string?>
                    {
                        ["Jwt:Key"] = TestJwtKey,
                        ["Jwt:Issuer"] = "CheckBookAPI",
                        ["Jwt:Audience"] = "CheckBookApp",
                        ["ConnectionStrings:DefaultConnection"] = string.Empty,
                        ["DATABASE_URL"] = string.Empty,
                        ["RUN_MIGRATIONS_ON_STARTUP"] = "false",
                        ["BOOTSTRAP_ADMIN_ENABLED"] = "false",
                        ["RateLimiting:Enabled"] = "false",
                        ["Backup:AutoScheduleEnabled"] = "false"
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
        }

        [Fact]
        public async Task LoginAndContext_Issue30DayAccessToken_And365DayRefreshToken()
        {
            var dbName = $"TokenLifetime_{Guid.NewGuid():N}";
            using var factory = CreateTestApiFactory(dbName);
            using (var scope = factory.Services.CreateScope())
            {
                var execCtx = scope.ServiceProvider.GetRequiredService<IExecutionContext>();
                execCtx.Initialize(1, 1, ActorType.System, "test", Roles.SuperAdmin, true);
                var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
                db.Companies.Add(new Company { Id = 1, CompanyCode = "DEMO", CompanyName = "Demo Traders", IsActive = true });
                db.FinancialYears.Add(new Domain.Accounting.FinancialYear { Id = 1, CompanyId = 1, YearName = "26-27", IsCurrent = true });
                db.Users.Add(new User
                {
                    Id = 1,
                    CompanyId = 1,
                    UserName = "admin",
                    PasswordHash = BCrypt.Net.BCrypt.HashPassword("Pass@123"),
                    FullName = "Admin User",
                    Role = Roles.Admin,
                    IsActive = true
                });
                await db.SaveChangesAsync();
            }

            var client = factory.CreateClient();
            var loginRes = await client.PostAsJsonAsync("/api/User/login", new LoginDto
            {
                UserName = "admin",
                Password = "Pass@123"
            });
            loginRes.EnsureSuccessStatusCode();
            var loginBody = await loginRes.Content.ReadFromJsonAsync<LoginResponseDto>();

            Assert.NotNull(loginBody);
            Assert.False(string.IsNullOrWhiteSpace(loginBody!.Token));
            Assert.False(string.IsNullOrWhiteSpace(loginBody.RefreshToken));

            var handler = new JwtSecurityTokenHandler();
            var accessJwt = handler.ReadJwtToken(loginBody.Token);
            var refreshJwt = handler.ReadJwtToken(loginBody.RefreshToken);

            Assert.Equal("access", accessJwt.Claims.FirstOrDefault(c => c.Type == "typ")?.Value);
            Assert.Equal("refresh", refreshJwt.Claims.FirstOrDefault(c => c.Type == "typ")?.Value);

            var accessLifetime = accessJwt.ValidTo - DateTime.UtcNow;
            var refreshLifetime = refreshJwt.ValidTo - DateTime.UtcNow;
            Assert.InRange(accessLifetime.TotalDays, 29.0, 31.0);
            Assert.InRange(refreshLifetime.TotalDays, 364.0, 366.0);

            // Refresh token must NOT be accepted as a Bearer access token
            client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", loginBody.RefreshToken);
            var unauthorizedRes = await client.GetAsync("/api/User/authorized-companies");
            Assert.Equal(HttpStatusCode.Unauthorized, unauthorizedRes.StatusCode);
        }

        [Fact]
        public async Task ConcurrentTokenRefresh_DoesNotRevokeOrCause401Cascade_AndRevokesAfterLogout()
        {
            var dbName = $"ConcurrentRefresh_{Guid.NewGuid():N}";
            using var factory = CreateTestApiFactory(dbName);
            using (var scope = factory.Services.CreateScope())
            {
                var execCtx = scope.ServiceProvider.GetRequiredService<IExecutionContext>();
                execCtx.Initialize(1, 1, ActorType.System, "test", Roles.SuperAdmin, true);
                var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
                db.Companies.Add(new Company { Id = 1, CompanyCode = "DEMO", CompanyName = "Demo Traders", IsActive = true });
                db.FinancialYears.Add(new Domain.Accounting.FinancialYear { Id = 1, CompanyId = 1, YearName = "26-27", IsCurrent = true });
                db.Users.Add(new User
                {
                    Id = 1,
                    CompanyId = 1,
                    UserName = "admin",
                    PasswordHash = BCrypt.Net.BCrypt.HashPassword("Pass@123"),
                    FullName = "Admin User",
                    Role = Roles.Admin,
                    IsActive = true
                });
                await db.SaveChangesAsync();
            }

            var client = factory.CreateClient();
            var loginRes = await client.PostAsJsonAsync("/api/User/login", new LoginDto
            {
                UserName = "admin",
                Password = "Pass@123"
            });
            loginRes.EnsureSuccessStatusCode();
            var loginBody = (await loginRes.Content.ReadFromJsonAsync<LoginResponseDto>())!;

            // Simulate 10 tabs simultaneously refreshing with the exact same refresh token
            var refreshTasks = Enumerable.Range(0, 10).Select(_ =>
                client.PostAsJsonAsync("/api/User/refresh", new RefreshTokenRequestDto
                {
                    RefreshToken = loginBody.RefreshToken,
                    CompanyId = 1
                }));

            var responses = await Task.WhenAll(refreshTasks);
            Assert.All(responses, r => Assert.Equal(HttpStatusCode.OK, r.StatusCode));

            var payloads = await Task.WhenAll(responses.Select(r => r.Content.ReadFromJsonAsync<RefreshTokenResponseDto>()));
            Assert.All(payloads, p =>
            {
                Assert.NotNull(p);
                Assert.False(string.IsNullOrWhiteSpace(p!.Token));
                Assert.False(string.IsNullOrWhiteSpace(p.RefreshToken));
            });

            // All concurrent callers receive the same grace-cached rotated token pair
            var firstToken = payloads[0]!.Token;
            var firstRefresh = payloads[0]!.RefreshToken;
            Assert.All(payloads, p => Assert.Equal(firstToken, p!.Token));
            Assert.All(payloads, p => Assert.Equal(firstRefresh, p!.RefreshToken));

            // New access token works for authenticated requests
            var authedClient = factory.CreateClient();
            authedClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", firstToken);
            var companiesRes = await authedClient.GetAsync("/api/User/authorized-companies");
            Assert.Equal(HttpStatusCode.OK, companiesRes.StatusCode);

            // Explicit logout bumps TokenVersion -> both old and newly rotated refresh tokens fail with 401
            var logoutRes = await authedClient.PostAsync("/api/User/logout", null);
            Assert.Equal(HttpStatusCode.OK, logoutRes.StatusCode);

            var postLogoutRefresh1 = await client.PostAsJsonAsync("/api/User/refresh", new RefreshTokenRequestDto
            {
                RefreshToken = firstRefresh
            });
            Assert.Equal(HttpStatusCode.Unauthorized, postLogoutRefresh1.StatusCode);

            var postLogoutRefresh2 = await client.PostAsJsonAsync("/api/User/refresh", new RefreshTokenRequestDto
            {
                RefreshToken = loginBody.RefreshToken
            });
            Assert.Equal(HttpStatusCode.Unauthorized, postLogoutRefresh2.StatusCode);
        }

        [Fact]
        public async Task RollingBackupHostedService_DoesNotCrashHost_WhenHttpClientTimeoutThrowsTaskCanceledException()
        {
            var trackerMock = new Mock<IBackupChangeTracker>();
            trackerMock.Setup(t => t.GetPendingUploads()).Returns(new List<PendingCloudUploadItem>
            {
                new() { BackupId = "b1", FileName = "ALL-18.zip" }
            });

            var cloudServiceMock = new Mock<ICloudBackupService>();
            cloudServiceMock
                .Setup(c => c.ProcessPendingUploadsAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()))
                .ThrowsAsync(new TaskCanceledException("The request was canceled due to the configured HttpClient.Timeout of 100 seconds elapsing."));

            var services = new ServiceCollection();
            services.AddScoped(_ => cloudServiceMock.Object);
            using var provider = services.BuildServiceProvider();

            var config = new ConfigurationBuilder()
                .AddInMemoryCollection(new Dictionary<string, string?>
                {
                    ["Backup:AutoScheduleEnabled"] = "true"
                })
                .Build();

            var hostEnv = new Mock<IHostEnvironment>();
            hostEnv.SetupGet(e => e.EnvironmentName).Returns("Production");

            var hostedService = new RollingBackupHostedService(
                provider.GetRequiredService<IServiceScopeFactory>(),
                config,
                hostEnv.Object,
                NullLogger<RollingBackupHostedService>.Instance,
                trackerMock.Object);

            using var cts = new CancellationTokenSource();
            await hostedService.StartAsync(cts.Token);
            // Allow startup flush to execute and catch TaskCanceledException
            await Task.Delay(150);
            Assert.False(hostedService.ExecuteTask?.IsFaulted ?? false);

            cts.Cancel();
            await hostedService.StopAsync(CancellationToken.None);
        }

        [Fact]
        public void DatabaseConnectionResolver_ApplyResilienceDefaults_SetsKeepaliveTimeoutCommandTimeoutAndPooling()
        {
            var defaulted = DatabaseConnectionResolver.ApplyResilienceDefaults(
                "Host=127.0.0.1;Port=55432;Database=checkbook_db;Username=checkbook;Password=secret");
            var builder = new NpgsqlConnectionStringBuilder(defaulted);

            Assert.Equal(30, builder.KeepAlive);
            Assert.Equal(15, builder.Timeout);
            Assert.Equal(30, builder.CommandTimeout);
            Assert.True(builder.Pooling);
            Assert.Equal(60, builder.ConnectionIdleLifetime);
            Assert.Equal(10, builder.ConnectionPruningInterval);

            var explicitOverride = DatabaseConnectionResolver.ApplyResilienceDefaults(
                "Host=127.0.0.1;Port=55432;Database=checkbook_db;Username=checkbook;Password=secret;Keepalive=45;Timeout=25;Command Timeout=60");
            var overrideBuilder = new NpgsqlConnectionStringBuilder(explicitOverride);

            Assert.Equal(45, overrideBuilder.KeepAlive);
            Assert.Equal(25, overrideBuilder.Timeout);
            Assert.Equal(60, overrideBuilder.CommandTimeout);
        }
    }
}
