using System;
using System.Collections.Generic;
using System.Linq;
using CheckBook.API;
using CheckBook.Infrastructure.Persistence;
using CheckBook.Tests.Safety;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace CheckBook.Tests.Integration.API
{
    internal static class IsolatedTestApiFactoryExtensions
    {
        public const string DefaultTestJwtKey = "TestOnlySuperSecretJwtSigningKey_AtLeast32Chars!";

        public static WebApplicationFactory<Program> WithIsolatedTestPostgres(
            this WebApplicationFactory<Program> factory,
            string jwtKey = DefaultTestJwtKey,
            bool enableTestAuth = true,
            Action<IServiceCollection>? configureExtraServices = null)
        {
            PostgreSQLIntegrationTestBase.EnsureTestDatabaseMigrated();
            var guardedTestConn = TestDatabaseGuard.AssertIsolatedTestDatabase(
                PostgreSQLIntegrationTestBase.ResolveConnectionString());

            return factory.WithWebHostBuilder(builder =>
            {
                builder.UseSetting("Jwt:Key", jwtKey);
                builder.ConfigureAppConfiguration((_, config) =>
                {
                    config.AddInMemoryCollection(new Dictionary<string, string?>
                    {
                        ["ConnectionStrings:DefaultConnection"] = guardedTestConn,
                        ["DATABASE_URL"] = string.Empty,
                        ["Jwt:Key"] = jwtKey,
                        ["BOOTSTRAP_ADMIN_ENABLED"] = "false",
                        ["RUN_MIGRATIONS_ON_STARTUP"] = "false",
                        ["Backup:AutoScheduleEnabled"] = "false"
                    });
                });

                builder.ConfigureTestServices(services =>
                {
                    RemoveDbContextRegistrations(services);
                    services.AddDbContext<ApplicationDbContext>(options =>
                        options.UseNpgsql(guardedTestConn));

                    if (enableTestAuth)
                    {
                        services.AddAuthentication(options =>
                        {
                            options.DefaultAuthenticateScheme = TestAuthHandler.DefaultScheme;
                            options.DefaultChallengeScheme = TestAuthHandler.DefaultScheme;
                        })
                        .AddScheme<AuthenticationSchemeOptions, TestAuthHandler>(
                            TestAuthHandler.DefaultScheme, _ => { });
                    }

                    configureExtraServices?.Invoke(services);
                });
            });
        }

        internal static void RemoveDbContextRegistrations(IServiceCollection services)
        {
            var toRemove = services
                .Where(d =>
                    d.ServiceType == typeof(DbContextOptions<ApplicationDbContext>) ||
                    d.ServiceType == typeof(DbContextOptions) ||
                    (d.ServiceType.IsGenericType &&
                     d.ServiceType.GetGenericTypeDefinition().Name.Contains("IDbContextOptionsConfiguration", StringComparison.Ordinal) &&
                     d.ServiceType.GenericTypeArguments.Contains(typeof(ApplicationDbContext))))
                .ToList();

            foreach (var descriptor in toRemove)
            {
                services.Remove(descriptor);
            }
        }
    }
}
