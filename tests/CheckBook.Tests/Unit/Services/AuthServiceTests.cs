using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Xunit;
using Microsoft.EntityFrameworkCore;
using CheckBook.Domain.Masters;
using CheckBook.Domain.Security;
using CheckBook.Domain.Accounting;
using CheckBook.Infrastructure.Authentication;
using CheckBook.Infrastructure.Persistence;
using CheckBook.Application.Security.DTOs;
using CheckBook.Application.Common.Interfaces;
using CheckBook.Domain.Common;
using Microsoft.Extensions.Configuration;

namespace CheckBook.Tests.Unit.Services
{
    public class AuthServiceTests
    {
        private ApplicationDbContext GetDbContext(string dbName, int companyId = 1)
        {
            var options = new DbContextOptionsBuilder<ApplicationDbContext>()
                .UseInMemoryDatabase(databaseName: dbName)
                .ConfigureWarnings(x => x.Ignore(Microsoft.EntityFrameworkCore.Diagnostics.InMemoryEventId.TransactionIgnoredWarning))
                .Options;

            var ctx = new ExecutionContextImpl();
            ctx.Initialize(companyId, 1, ActorType.User, "user", "role", true);
            return new ApplicationDbContext(options, ctx);
        }

        private IConfiguration GetConfig()
        {
            var config = new Dictionary<string, string?>
            {
                { "Jwt:Key", "SuperSecretKeyForTestingWhichIsLongEnough" },
                { "Jwt:Issuer", "TestIssuer" },
                { "Jwt:Audience", "TestAudience" }
            };
            return new ConfigurationBuilder().AddInMemoryCollection(config).Build();
        }

        [Fact]
        public async Task GetCompanyContextAsync_WrongCompany_ThrowsUnauthorizedAccessException()
        {
            var dbName = Guid.NewGuid().ToString();
            
            // Insert Company 1 data
            using (var db1 = GetDbContext(dbName, 1))
            {
                var company1 = new Company { CompanyCode = Guid.NewGuid().ToString().Substring(0, 8),  Id = 1, CompanyName = "Comp1", IsActive = true, RegistrationType = CheckBook.Domain.Taxation.RegistrationType.Regular };
                var user = new User { Id = 1, CompanyId = 1, UserName = "user1", PasswordHash = "hash", FullName = "U", IsActive = true };
                var fy1 = new FinancialYear { Id = 1, CompanyId = 1, YearName = "25-26", IsCurrent = true };
                db1.Companies.Add(company1);
                db1.Users.Add(user);
                db1.FinancialYears.Add(fy1);
                await db1.SaveChangesAsync();
            }

            // Insert Company 2 data
            using (var db2 = GetDbContext(dbName, 2))
            {
                var company2 = new Company { CompanyCode = Guid.NewGuid().ToString().Substring(0, 8),  Id = 2, CompanyName = "Comp2", IsActive = true, RegistrationType = CheckBook.Domain.Taxation.RegistrationType.Regular };
                var fy2 = new FinancialYear { Id = 2, CompanyId = 2, YearName = "25-26", IsCurrent = true };
                db2.Companies.Add(company2);
                db2.FinancialYears.Add(fy2);
                await db2.SaveChangesAsync();
            }

            // Test as User from Company 1
            using var db = GetDbContext(dbName, 1);
            var authService = new AuthService(db, GetConfig());

            // Valid request
            var context = await authService.GetCompanyContextAsync(1, 1);
            Assert.NotNull(context);
            Assert.Equal(1, context.Company.Id);
            Assert.Equal(1, context.FinancialYear.Id);

            // Adversarial request (user from company 1 asks for company 2 context)
            await Assert.ThrowsAsync<UnauthorizedAccessException>(() => authService.GetCompanyContextAsync(1, 2));
        }
        [Fact]
        public async Task GetCompanyContextAsync_SafeDefaultFyResolution_MultipleFys()
        {
            var dbName = Guid.NewGuid().ToString();
            
            using (var db1 = GetDbContext(dbName, 1))
            {
                var company1 = new Company { CompanyCode = Guid.NewGuid().ToString().Substring(0, 8),  Id = 1, CompanyName = "Comp1", IsActive = true };
                var user = new User { Id = 1, CompanyId = 1, UserName = "u", PasswordHash = "h", FullName = "U", IsActive = true };
                
                var today = DateTime.UtcNow.Date;
                var pastClosed = new FinancialYear { Id = 1, CompanyId = 1, YearName = "Past", StartDate = today.AddYears(-2), EndDate = today.AddYears(-1), IsClosed = true, IsCurrent = false };
                var explicitCurrent = new FinancialYear { Id = 2, CompanyId = 1, YearName = "Current", StartDate = today.AddYears(-1), EndDate = today, IsClosed = false, IsCurrent = true };
                var futureOpen = new FinancialYear { Id = 3, CompanyId = 1, YearName = "Future", StartDate = today.AddDays(1), EndDate = today.AddYears(1), IsClosed = false, IsCurrent = false };
                
                db1.Companies.Add(company1);
                db1.Users.Add(user);
                db1.FinancialYears.AddRange(pastClosed, explicitCurrent, futureOpen);
                await db1.SaveChangesAsync();
            }

            using var db = GetDbContext(dbName, 1);
            var authService = new AuthService(db, GetConfig());
            var context = await authService.GetCompanyContextAsync(1, 1);
            
            // A, C, D: Should pick the one marked explicit current even if others exist
            Assert.Equal(2, context.FinancialYear.Id);
            Assert.Equal("Current", context.FinancialYear.YearName);
        }

        [Fact]
        public async Task GetCompanyContextAsync_SafeDefaultFyResolution_FallbackToCoveringToday()
        {
            var dbName = Guid.NewGuid().ToString();
            using (var db1 = GetDbContext(dbName, 1))
            {
                var company1 = new Company { CompanyCode = Guid.NewGuid().ToString().Substring(0, 8),  Id = 1, CompanyName = "Comp1", IsActive = true };
                var user = new User { Id = 1, CompanyId = 1, UserName = "u", PasswordHash = "h", FullName = "U", IsActive = true };
                
                var today = DateTime.UtcNow.Date;
                // None are IsCurrent
                var pastClosed = new FinancialYear { Id = 1, CompanyId = 1, YearName = "Past", StartDate = today.AddYears(-2), EndDate = today.AddDays(-1), IsClosed = true };
                var coveringToday = new FinancialYear { Id = 2, CompanyId = 1, YearName = "Today", StartDate = today.AddMonths(-1), EndDate = today.AddMonths(1), IsClosed = false };
                var futureOpen = new FinancialYear { Id = 3, CompanyId = 1, YearName = "Future", StartDate = today.AddMonths(2), EndDate = today.AddYears(1), IsClosed = false };
                
                db1.Companies.Add(company1);
                db1.Users.Add(user);
                db1.FinancialYears.AddRange(pastClosed, coveringToday, futureOpen);
                await db1.SaveChangesAsync();
            }

            using var db = GetDbContext(dbName, 1);
            var authService = new AuthService(db, GetConfig());
            var context = await authService.GetCompanyContextAsync(1, 1);
            
            // B: Should pick the working FY covering today deterministically
            Assert.Equal(2, context.FinancialYear.Id);
        }

        [Fact]
        public async Task GetCompanyContextAsync_SafeDefaultFyResolution_NoValidFallback_Throws()
        {
            var dbName = Guid.NewGuid().ToString();
            using (var db1 = GetDbContext(dbName, 1))
            {
                var company1 = new Company { CompanyCode = Guid.NewGuid().ToString().Substring(0, 8),  Id = 1, CompanyName = "Comp1", IsActive = true };
                var user = new User { Id = 1, CompanyId = 1, UserName = "u", PasswordHash = "h", FullName = "U", IsActive = true };
                
                var today = DateTime.UtcNow.Date;
                // None are IsCurrent, none cover today
                var pastClosed = new FinancialYear { Id = 1, CompanyId = 1, YearName = "Past", StartDate = today.AddYears(-2), EndDate = today.AddDays(-1), IsClosed = true };
                var futureOpen = new FinancialYear { Id = 2, CompanyId = 1, YearName = "Future", StartDate = today.AddDays(1), EndDate = today.AddYears(1), IsClosed = false };
                
                db1.Companies.Add(company1);
                db1.Users.Add(user);
                db1.FinancialYears.AddRange(pastClosed, futureOpen);
                await db1.SaveChangesAsync();
            }

            using var db = GetDbContext(dbName, 1);
            var authService = new AuthService(db, GetConfig());
            
            // E: No valid default FY exists -> controlled error
            var ex = await Assert.ThrowsAsync<InvalidOperationException>(() => authService.GetCompanyContextAsync(1, 1));
            Assert.Contains("Unable to safely resolve", ex.Message);
        }

        [Fact]
        public async Task GetCompanyContextAsync_SafeDefaultFyResolution_SoleClosedFy_Throws()
        {
            var dbName = Guid.NewGuid().ToString();
            using (var db1 = GetDbContext(dbName, 1))
            {
                var company1 = new Company { CompanyCode = Guid.NewGuid().ToString().Substring(0, 8),  Id = 1, CompanyName = "Comp1", IsActive = true };
                var user = new User { Id = 1, CompanyId = 1, UserName = "u", PasswordHash = "h", FullName = "U", IsActive = true };
                
                var today = DateTime.UtcNow.Date;
                // Exactly 1 FY, but it is closed and not marked current
                var pastClosed = new FinancialYear { Id = 1, CompanyId = 1, YearName = "Past", StartDate = today.AddYears(-2), EndDate = today.AddDays(-1), IsClosed = true };
                
                db1.Companies.Add(company1);
                db1.Users.Add(user);
                db1.FinancialYears.Add(pastClosed);
                await db1.SaveChangesAsync();
            }

            using var db = GetDbContext(dbName, 1);
            var authService = new AuthService(db, GetConfig());
            
            var ex = await Assert.ThrowsAsync<InvalidOperationException>(() => authService.GetCompanyContextAsync(1, 1));
            Assert.Contains("Unable to safely resolve", ex.Message);
        }

        [Fact]
        public async Task GetCompanyContextAsync_SuperAdminSwitchToCompany2_IssuesScopedJwtWithCompanyId2()
        {
            var dbName = Guid.NewGuid().ToString();

            using (var db1 = GetDbContext(dbName, 1))
            {
                var company1 = new Company { CompanyCode = Guid.NewGuid().ToString().Substring(0, 8), Id = 1, CompanyName = "Comp1", IsActive = true, RegistrationType = CheckBook.Domain.Taxation.RegistrationType.Regular };
                var superAdmin = new User { Id = 1, CompanyId = 1, UserName = "superadmin", PasswordHash = "hash", FullName = "Super Admin", Role = Roles.SuperAdmin, IsActive = true };
                var fy1 = new FinancialYear { Id = 1, CompanyId = 1, YearName = "25-26", IsCurrent = true };
                db1.Companies.Add(company1);
                db1.Users.Add(superAdmin);
                db1.FinancialYears.Add(fy1);
                await db1.SaveChangesAsync();
            }

            using (var db2 = GetDbContext(dbName, 2))
            {
                var company2 = new Company { CompanyCode = Guid.NewGuid().ToString().Substring(0, 8), Id = 2, CompanyName = "Comp2", IsActive = true, RegistrationType = CheckBook.Domain.Taxation.RegistrationType.Regular };
                var fy2 = new FinancialYear { Id = 2, CompanyId = 2, YearName = "25-26", IsCurrent = true };
                db2.Companies.Add(company2);
                db2.FinancialYears.Add(fy2);
                await db2.SaveChangesAsync();
            }

            using var db = GetDbContext(dbName, 1);
            var authService = new AuthService(db, GetConfig());

            var context = await authService.GetCompanyContextAsync(1, 2);

            Assert.NotNull(context);
            Assert.Equal(2, context.Company.Id);
            Assert.False(string.IsNullOrWhiteSpace(context.Token));

            var handler = new System.IdentityModel.Tokens.Jwt.JwtSecurityTokenHandler();
            var jwt = handler.ReadJwtToken(context.Token);
            Assert.Equal("2", jwt.Claims.FirstOrDefault(c => c.Type == "CompanyId")?.Value);
        }

        [Fact]
        public async Task LoginAsync_TrimsLeadingAndTrailingWhitespaceInUserName_Succeeds()
        {
            var dbName = Guid.NewGuid().ToString();
            using (var db1 = GetDbContext(dbName, 1))
            {
                db1.Companies.Add(new Company { CompanyCode = "DEMO", Id = 1, CompanyName = "Comp1", IsActive = true });
                db1.Users.Add(new User
                {
                    Id = 1,
                    CompanyId = 1,
                    UserName = "admin",
                    PasswordHash = BCrypt.Net.BCrypt.HashPassword("Pass@123"),
                    FullName = "Admin User",
                    Role = Roles.Admin,
                    IsActive = true
                });
                await db1.SaveChangesAsync();
            }

            using var db = GetDbContext(dbName, 1);
            var authService = new AuthService(db, GetConfig());

            var res = await authService.LoginAsync(new LoginDto
            {
                UserName = "  admin \t ",
                Password = "Pass@123"
            });

            Assert.Equal("admin", res.UserName);
            Assert.False(string.IsNullOrWhiteSpace(res.Token));

            var resUpper = await authService.LoginAsync(new LoginDto
            {
                UserName = " ADMIN ",
                Password = "Pass@123"
            });
            Assert.Equal("admin", resUpper.UserName);
        }

        [Fact]
        public async Task LoginAsync_DoesNotTrimPassword_RejectsTrailingSpacePassword()
        {
            var dbName = Guid.NewGuid().ToString();
            using (var db1 = GetDbContext(dbName, 1))
            {
                db1.Companies.Add(new Company { CompanyCode = "DEMO", Id = 1, CompanyName = "Comp1", IsActive = true });
                db1.Users.Add(new User
                {
                    Id = 1,
                    CompanyId = 1,
                    UserName = "admin",
                    PasswordHash = BCrypt.Net.BCrypt.HashPassword("Pass@123"),
                    FullName = "Admin User",
                    Role = Roles.Admin,
                    IsActive = true
                });
                await db1.SaveChangesAsync();
            }

            using var db = GetDbContext(dbName, 1);
            var authService = new AuthService(db, GetConfig());

            await Assert.ThrowsAsync<InvalidOperationException>(() => authService.LoginAsync(new LoginDto
            {
                UserName = "admin",
                Password = "Pass@123 "
            }));
        }

        private sealed class FakeCurrentUserService : ICurrentUserService
        {
            public int CompanyId { get; set; } = 1;
            public string Username { get; set; } = "superadmin";
            public string Role { get; set; } = Roles.SuperAdmin;
        }

        [Fact]
        public async Task UserService_CreateUserAsync_TrimsUserNameAndFullName()
        {
            var dbName = Guid.NewGuid().ToString();
            using (var db1 = GetDbContext(dbName, 1))
            {
                db1.Companies.Add(new Company { CompanyCode = "DEMO", Id = 1, CompanyName = "Comp1", IsActive = true });
                await db1.SaveChangesAsync();
            }

            using var db = GetDbContext(dbName, 1);
            var currentUser = new FakeCurrentUserService();
            var userService = new CheckBook.Infrastructure.Security.Services.UserService(db, currentUser);

            var created = await userService.CreateUserAsync(new UserCreateDto
            {
                CompanyId = 1,
                FullName = "  Cashier One  ",
                UserName = "  cashier01  ",
                Password = "Secret@123",
                Role = Roles.Operator
            });

            Assert.Equal("cashier01", created.UserName);
            Assert.Equal("Cashier One", created.FullName);

            await Assert.ThrowsAsync<CheckBook.Domain.Common.Exceptions.BusinessException>(() =>
                userService.CreateUserAsync(new UserCreateDto
                {
                    CompanyId = 1,
                    FullName = "Duplicate",
                    UserName = " CASHIER01 ",
                    Password = "Secret@123",
                    Role = Roles.Operator
                }));
        }

        [Fact]
        public async Task LoginAsync_SuperAdminWithInactiveDefaultCompany_IssuesUnscopedTokenWithZeroCompanyId()
        {
            var dbName = Guid.NewGuid().ToString();
            using (var db1 = GetDbContext(dbName, 1))
            {
                db1.Companies.Add(new Company { CompanyCode = "DEL1", Id = 1, CompanyName = "Deleted Co", IsActive = false });
                db1.Companies.Add(new Company { CompanyCode = "ACT2", Id = 2, CompanyName = "Active Co", IsActive = true });
                db1.Users.Add(new User
                {
                    Id = 1,
                    CompanyId = 1,
                    UserName = "superadmin",
                    PasswordHash = BCrypt.Net.BCrypt.HashPassword("Pass@123"),
                    FullName = "Super Admin",
                    Role = Roles.SuperAdmin,
                    IsActive = true
                });
                await db1.SaveChangesAsync();
            }

            using var db = GetDbContext(dbName, 1);
            var authService = new AuthService(db, GetConfig());

            var res = await authService.LoginAsync(new LoginDto
            {
                UserName = "superadmin",
                Password = "Pass@123"
            });

            Assert.Equal(0, res.CompanyId);
            var handler = new System.IdentityModel.Tokens.Jwt.JwtSecurityTokenHandler();
            var jwt = handler.ReadJwtToken(res.Token);
            Assert.Equal(string.Empty, jwt.Claims.FirstOrDefault(c => c.Type == "CompanyId")?.Value);
        }

        [Fact]
        public async Task LoginAsync_SuperAdminWithActiveDefaultCompany_PreservesCompanyIdInToken()
        {
            var dbName = Guid.NewGuid().ToString();
            using (var db1 = GetDbContext(dbName, 1))
            {
                db1.Companies.Add(new Company { CompanyCode = "ACT1", Id = 1, CompanyName = "Active Co", IsActive = true });
                db1.Users.Add(new User
                {
                    Id = 1,
                    CompanyId = 1,
                    UserName = "superadmin",
                    PasswordHash = BCrypt.Net.BCrypt.HashPassword("Pass@123"),
                    FullName = "Super Admin",
                    Role = Roles.SuperAdmin,
                    IsActive = true
                });
                await db1.SaveChangesAsync();
            }

            using var db = GetDbContext(dbName, 1);
            var authService = new AuthService(db, GetConfig());

            var res = await authService.LoginAsync(new LoginDto
            {
                UserName = "superadmin",
                Password = "Pass@123"
            });

            Assert.Equal(1, res.CompanyId);
            var handler = new System.IdentityModel.Tokens.Jwt.JwtSecurityTokenHandler();
            var jwt = handler.ReadJwtToken(res.Token);
            Assert.Equal("1", jwt.Claims.FirstOrDefault(c => c.Type == "CompanyId")?.Value);
        }
    }
}


