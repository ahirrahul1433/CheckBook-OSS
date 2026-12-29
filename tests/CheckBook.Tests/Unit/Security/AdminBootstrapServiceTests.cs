using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using CheckBook.Domain.Common;
using CheckBook.Domain.Security;
using CheckBook.Infrastructure.Authentication;
using CheckBook.Infrastructure.Persistence;
using CheckBook.Infrastructure.Security.Services;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using Xunit;

namespace CheckBook.Tests.Unit.Security
{
    public class AdminBootstrapServiceTests
    {
        private sealed class CapturingLogger : ILogger
        {
            public List<string> Messages { get; } = new();
            public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
            public bool IsEnabled(LogLevel logLevel) => true;
            public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
                => Messages.Add(formatter(state, exception));
        }

        private static DbContextOptions<ApplicationDbContext> CreateInMemoryOptions() =>
            new DbContextOptionsBuilder<ApplicationDbContext>()
                .UseInMemoryDatabase(Guid.NewGuid().ToString())
                .ConfigureWarnings(w => w.Ignore(InMemoryEventId.TransactionIgnoredWarning))
                .Options;

        [Fact]
        public async Task Bootstrap_WhenDisabled_DoesNotCreateUsers()
        {
            var options = CreateInMemoryOptions();
            var config = new ConfigurationBuilder()
                .AddInMemoryCollection(new Dictionary<string, string?>
                {
                    ["BOOTSTRAP_ADMIN_ENABLED"] = "false",
                    ["BOOTSTRAP_ADMIN_PASSWORD"] = "VeryStrongBootstrapPassword_2026!"
                })
                .Build();
            var logger = new CapturingLogger();

            var created = await AdminBootstrapService.BootstrapSuperAdminIfEnabledAsync(options, config, logger);

            Assert.False(created);
            await using var db = new ApplicationDbContext(options, new ExecutionContextImpl());
            Assert.False(await db.Users.IgnoreQueryFilters().AnyAsync());
        }

        [Fact]
        public async Task Bootstrap_WhenEnabledAndEmpty_CreatesSuperAdmin_AndNeverLogsPassword()
        {
            var options = CreateInMemoryOptions();
            const string secret = "VeryStrongBootstrapPassword_24PlusChars!";
            var config = new ConfigurationBuilder()
                .AddInMemoryCollection(new Dictionary<string, string?>
                {
                    ["BOOTSTRAP_ADMIN_ENABLED"] = "true",
                    ["BOOTSTRAP_ADMIN_PASSWORD"] = secret,
                    ["BOOTSTRAP_ADMIN_USERNAME"] = "rootadmin",
                    ["BOOTSTRAP_ADMIN_FULLNAME"] = "Root SuperAdmin"
                })
                .Build();
            var logger = new CapturingLogger();

            var created = await AdminBootstrapService.BootstrapSuperAdminIfEnabledAsync(options, config, logger);

            Assert.True(created);
            await using var db = new ApplicationDbContext(options, new ExecutionContextImpl());
            var user = await db.Users.IgnoreQueryFilters().SingleAsync();
            Assert.Null(user.CompanyId);
            Assert.Equal("rootadmin", user.UserName);
            Assert.Equal("Root SuperAdmin", user.FullName);
            Assert.Equal(Roles.SuperAdmin, user.Role);
            Assert.True(user.IsActive);
            Assert.True(BCrypt.Net.BCrypt.Verify(secret, user.PasswordHash));
            Assert.All(logger.Messages, m => Assert.DoesNotContain(secret, m, StringComparison.Ordinal));
        }

        [Fact]
        public async Task Bootstrap_WhenUsersAlreadyExist_IncludingInactive_IsIdempotentAndDoesNotOverwrite()
        {
            var options = CreateInMemoryOptions();
            var exec = new ExecutionContextImpl();
            exec.Initialize(1, 1, ActorType.User, "seed", Roles.Admin, true);

            var originalHash = BCrypt.Net.BCrypt.HashPassword("OriginalUserPass_12345");
            await using (var seedDb = new ApplicationDbContext(options, exec))
            {
                seedDb.Users.Add(new User
                {
                    CompanyId = 1,
                    UserName = "existing",
                    FullName = "Existing User",
                    Role = Roles.Admin,
                    IsActive = false, // Even inactive users must prevent re-bootstrap
                    PasswordHash = originalHash
                });
                await seedDb.SaveChangesAsync();
            }

            var config = new ConfigurationBuilder()
                .AddInMemoryCollection(new Dictionary<string, string?>
                {
                    ["BOOTSTRAP_ADMIN_ENABLED"] = "true",
                    ["BOOTSTRAP_ADMIN_PASSWORD"] = "NewBootstrapPassword_24PlusChars!"
                })
                .Build();

            var created = await AdminBootstrapService.BootstrapSuperAdminIfEnabledAsync(options, config, new CapturingLogger());

            Assert.False(created);
            await using var verifyDb = new ApplicationDbContext(options, new ExecutionContextImpl());
            var users = await verifyDb.Users.IgnoreQueryFilters().ToListAsync();
            Assert.Single(users);
            Assert.Equal("existing", users[0].UserName);
            Assert.Equal(originalHash, users[0].PasswordHash);
        }

        [Theory]
        [InlineData(null)]
        [InlineData("")]
        [InlineData("TooShortPassword123")]
        public async Task Bootstrap_WhenEmptyAndPasswordMissingOrWeak_ThrowsWithoutLeakingSecret(string? badPassword)
        {
            var options = CreateInMemoryOptions();
            var config = new ConfigurationBuilder()
                .AddInMemoryCollection(new Dictionary<string, string?>
                {
                    ["BOOTSTRAP_ADMIN_ENABLED"] = "true",
                    ["BOOTSTRAP_ADMIN_PASSWORD"] = badPassword
                })
                .Build();

            var ex = await Assert.ThrowsAsync<InvalidOperationException>(() =>
                AdminBootstrapService.BootstrapSuperAdminIfEnabledAsync(options, config, new CapturingLogger()));

            if (!string.IsNullOrEmpty(badPassword))
            {
                Assert.DoesNotContain(badPassword, ex.Message, StringComparison.Ordinal);
            }
        }
    }
}
