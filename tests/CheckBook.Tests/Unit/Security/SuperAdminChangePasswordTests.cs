using System;
using System.Collections.Generic;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Threading.Tasks;
using CheckBook.API;
using CheckBook.Application.Common.Interfaces;
using CheckBook.Application.Security.DTOs;
using CheckBook.Domain.Common;
using CheckBook.Domain.Masters;
using CheckBook.Domain.Security;
using CheckBook.Infrastructure.Persistence;
using CheckBook.Infrastructure.Security.Services;
using CheckBook.Tests.Integration.API;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Moq;
using Xunit;

namespace CheckBook.Tests.Unit.Security
{
    public class SuperAdminChangePasswordTests
    {
        private static ApplicationDbContext CreateInMemoryDb(string dbName, string role = Roles.SuperAdmin, int? tenantId = 1)
        {
            var options = new DbContextOptionsBuilder<ApplicationDbContext>()
                .UseInMemoryDatabase(dbName)
                .ConfigureWarnings(w => w.Ignore(InMemoryEventId.TransactionIgnoredWarning))
                .Options;

            var ctx = new Mock<IExecutionContext>();
            ctx.Setup(c => c.TenantId).Returns(tenantId);
            ctx.Setup(c => c.Role).Returns(role);
            ctx.Setup(c => c.Username).Returns("superadmin");
            ctx.Setup(c => c.ActorId).Returns(10);
            ctx.Setup(c => c.Type).Returns(ActorType.User);
            ctx.Setup(c => c.IsAuthenticated).Returns(true);

            return new ApplicationDbContext(options, ctx.Object);
        }

        [Fact]
        public async Task SuperAdmin_WithNullCompanyId_CanChangeOwnPassword_BeforeAndAfterCompanySelection()
        {
            var dbName = Guid.NewGuid().ToString();
            await using (var seedDb = CreateInMemoryDb(dbName, Roles.SuperAdmin, tenantId: null))
            {
                seedDb.Users.Add(new User
                {
                    Id = 10,
                    CompanyId = null,
                    FullName = "System SuperAdmin",
                    UserName = "superadmin",
                    Role = Roles.SuperAdmin,
                    IsActive = true,
                    PasswordHash = BCrypt.Net.BCrypt.HashPassword("InitialStrongPass_123456!")
                });
                await seedDb.SaveChangesAsync();
            }

            // Before company selection: companyId = null
            await using (var db1 = CreateInMemoryDb(dbName, Roles.SuperAdmin, tenantId: null))
            {
                var cur = new Mock<ICurrentUserService>();
                cur.Setup(u => u.Role).Returns(Roles.SuperAdmin);
                cur.Setup(u => u.CompanyId).Returns(0);

                var svc = new UserService(db1, cur.Object);
                await svc.ChangePasswordAsync(10, null, "InitialStrongPass_123456!", "RotatedStrongPass_123456!");

                var updated = await db1.Users.IgnoreQueryFilters().SingleAsync(u => u.Id == 10);
                Assert.Null(updated.CompanyId);
                Assert.True(BCrypt.Net.BCrypt.Verify("RotatedStrongPass_123456!", updated.PasswordHash));
            }

            // After company selection: JWT has CompanyId = 1, while DB User.CompanyId remains null
            await using (var db2 = CreateInMemoryDb(dbName, Roles.SuperAdmin, tenantId: 1))
            {
                var cur = new Mock<ICurrentUserService>();
                cur.Setup(u => u.Role).Returns(Roles.SuperAdmin);
                cur.Setup(u => u.CompanyId).Returns(1);

                var svc = new UserService(db2, cur.Object);
                await svc.ChangePasswordAsync(10, 1, "RotatedStrongPass_123456!", "FinalStrongPass_123456!");

                var updated = await db2.Users.IgnoreQueryFilters().SingleAsync(u => u.Id == 10);
                Assert.Null(updated.CompanyId);
                Assert.True(BCrypt.Net.BCrypt.Verify("FinalStrongPass_123456!", updated.PasswordHash));
            }
        }

        [Fact]
        public async Task SuperAdmin_CannotChangeAnotherTenantUserPassword_ViaNullableCompanyIdWorkaround()
        {
            var dbName = Guid.NewGuid().ToString();
            await using (var seedDb = CreateInMemoryDb(dbName, Roles.SuperAdmin, tenantId: 1))
            {
                seedDb.Users.Add(new User
                {
                    Id = 20,
                    CompanyId = 1,
                    FullName = "Tenant Operator",
                    UserName = "op1",
                    Role = Roles.Operator,
                    IsActive = true,
                    PasswordHash = BCrypt.Net.BCrypt.HashPassword("OperatorPass123!")
                });
                await seedDb.SaveChangesAsync();
            }

            await using var db = CreateInMemoryDb(dbName, Roles.SuperAdmin, tenantId: null);
            var cur = new Mock<ICurrentUserService>();
            cur.Setup(u => u.Role).Returns(Roles.SuperAdmin);
            cur.Setup(u => u.CompanyId).Returns(0);

            var svc = new UserService(db, cur.Object);
            await Assert.ThrowsAsync<KeyNotFoundException>(() =>
                svc.ChangePasswordAsync(20, null, "OperatorPass123!", "TamperedPass123!"));
        }

        [Fact]
        public async Task RegularUser_WithNullCompanyId_IsBlockedFromChangingPassword()
        {
            var dbName = Guid.NewGuid().ToString();
            await using (var seedDb = CreateInMemoryDb(dbName, Roles.SuperAdmin, tenantId: 1))
            {
                seedDb.Users.Add(new User
                {
                    Id = 30,
                    CompanyId = 1,
                    FullName = "Tenant User",
                    UserName = "user1",
                    Role = Roles.Operator,
                    IsActive = true,
                    PasswordHash = BCrypt.Net.BCrypt.HashPassword("UserPass123!")
                });
                await seedDb.SaveChangesAsync();
            }

            await using var db = CreateInMemoryDb(dbName, Roles.Operator, tenantId: 1);
            var cur = new Mock<ICurrentUserService>();
            cur.Setup(u => u.Role).Returns(Roles.Operator);
            cur.Setup(u => u.CompanyId).Returns(1);

            var svc = new UserService(db, cur.Object);
            await Assert.ThrowsAsync<KeyNotFoundException>(() =>
                svc.ChangePasswordAsync(30, null, "UserPass123!", "NewUserPass123!"));
        }

        [Fact]
        public async Task Api_SuperAdmin_EndToEnd_Login_And_ChangePassword_WorksWithoutCompanyId()
        {
            var dbName = $"SuperAdminE2E_{Guid.NewGuid():N}";
            const string jwtKey = "SuperSecretTestJwtSigningKey_AtLeast32BytesLong!";
            const string initialPassword = "BootstrapSuperSecretPassword_2026!";
            const string newPassword = "ChangedSuperSecretPassword_2026!";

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
                        ["BOOTSTRAP_ADMIN_ENABLED"] = "true",
                        ["BOOTSTRAP_ADMIN_PASSWORD"] = initialPassword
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

            // 1. Login with bootstrapped SuperAdmin (CompanyId == null in DB)
            var loginRes = await client.PostAsJsonAsync("/api/User/login", new LoginDto
            {
                UserName = AdminBootstrapService.DefaultBootstrapUsername,
                Password = initialPassword
            });
            Assert.Equal(HttpStatusCode.OK, loginRes.StatusCode);
            var loginDto = await loginRes.Content.ReadFromJsonAsync<LoginResponseDto>();
            Assert.NotNull(loginDto);
            Assert.Equal(0, loginDto!.CompanyId);
            Assert.Equal(Roles.SuperAdmin, loginDto.Role);

            // 2. Change password immediately without selecting a company
            client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", loginDto.Token);
            var changeRes = await client.PostAsJsonAsync("/api/User/change-password", new ChangePasswordDto
            {
                CurrentPassword = initialPassword,
                NewPassword = newPassword
            });
            Assert.Equal(HttpStatusCode.NoContent, changeRes.StatusCode);

            // 3. Old password fails, new password succeeds
            var oldLoginRes = await client.PostAsJsonAsync("/api/User/login", new LoginDto
            {
                UserName = AdminBootstrapService.DefaultBootstrapUsername,
                Password = initialPassword
            });
            Assert.Equal(HttpStatusCode.Unauthorized, oldLoginRes.StatusCode);

            var newLoginRes = await client.PostAsJsonAsync("/api/User/login", new LoginDto
            {
                UserName = AdminBootstrapService.DefaultBootstrapUsername,
                Password = newPassword
            });
            Assert.Equal(HttpStatusCode.OK, newLoginRes.StatusCode);
        }
    }
}
