using System;
using System.Security.Claims;
using System.Threading.Tasks;
using CheckBook.API.Controllers.Accounting;
using CheckBook.API.Controllers.Reports.Taxation;
using CheckBook.Application.Accounting.Interfaces;
using CheckBook.Application.Common.Interfaces;
using CheckBook.Application.Reports.Taxation.Interfaces;
using CheckBook.Domain.Common;
using CheckBook.Domain.Security;
using CheckBook.Infrastructure.Persistence;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Moq;
using Xunit;

namespace CheckBook.Tests.Unit.Security
{
    public class Sprint1SecurityTests
    {
        private static ClaimsPrincipal BuildUserPrincipal(int companyId, string role = Roles.Viewer)
        {
            var identity = new ClaimsIdentity(new[]
            {
                new Claim(ClaimTypes.NameIdentifier, "10"),
                new Claim(ClaimTypes.Name, "tenant1_user"),
                new Claim(ClaimTypes.Role, role),
                new Claim("CompanyId", companyId.ToString()),
            }, "TestAuth");
            return new ClaimsPrincipal(identity);
        }

        [Fact]
        public async Task OutstandingController_CrossTenantCompanyId_ReturnsForbid()
        {
            var service = new Mock<IOutstandingService>();
            var controller = new OutstandingController(service.Object)
            {
                ControllerContext = new ControllerContext
                {
                    HttpContext = new DefaultHttpContext { User = BuildUserPrincipal(1) }
                }
            };

            var res1 = await controller.GetCustomerOutstanding(2, null, null, null);
            var res2 = await controller.GetSupplierOutstanding(2, null, null, null);

            Assert.IsType<ForbidResult>(res1.Result);
            Assert.IsType<ForbidResult>(res2.Result);
        }

        [Fact]
        public async Task GstReportController_CrossTenantCompanyId_ReturnsForbid()
        {
            var service = new Mock<IGstReportService>();
            var controller = new GstReportController(service.Object)
            {
                ControllerContext = new ControllerContext
                {
                    HttpContext = new DefaultHttpContext { User = BuildUserPrincipal(1) }
                }
            };

            var res1 = await controller.GetGstr1Summary(2, 2026, 4);
            var res2 = await controller.GetGstr3bSummary(2, 2026, 4);
            var res3 = await controller.GetCdnrReport(2, 2026, 4);

            Assert.IsType<ForbidResult>(res1.Result);
            Assert.IsType<ForbidResult>(res2.Result);
            Assert.IsType<ForbidResult>(res3.Result);
        }

        [Fact]
        public async Task AuditLogs_UserCreateAndUpdate_NeverContainPasswordHash()
        {
            var execCtx = new Mock<IExecutionContext>();
            execCtx.SetupGet(x => x.TenantId).Returns(1);
            execCtx.SetupGet(x => x.ActorId).Returns(1);
            execCtx.SetupGet(x => x.Type).Returns(ActorType.User);
            execCtx.SetupGet(x => x.Username).Returns("admin");
            execCtx.SetupGet(x => x.Role).Returns(Roles.Admin);
            execCtx.SetupGet(x => x.IsAuthenticated).Returns(true);

            var options = new DbContextOptionsBuilder<ApplicationDbContext>()
                .UseInMemoryDatabase($"AuditPasswordHashTest_{Guid.NewGuid()}")
                .ConfigureWarnings(w => w.Ignore(InMemoryEventId.TransactionIgnoredWarning))
                .Options;

            await using var db = new ApplicationDbContext(options, execCtx.Object);
            var user = new User
            {
                FullName = "Test User",
                UserName = "testuser",
                PasswordHash = "SECRET_HASH_VALUE_12345",
                Role = Roles.Viewer,
                CompanyId = 1
            };
            db.Users.Add(user);
            await db.SaveChangesAsync();

            user.PasswordHash = "NEW_SECRET_HASH_67890";
            user.FullName = "Test User Updated";
            await db.SaveChangesAsync();

            var logs = await db.AuditLogs.AsNoTracking().ToListAsync();
            Assert.NotEmpty(logs);
            foreach (var log in logs)
            {
                var oldVals = log.OldValues ?? string.Empty;
                var newVals = log.NewValues ?? string.Empty;
                Assert.DoesNotContain("PasswordHash", oldVals, StringComparison.OrdinalIgnoreCase);
                Assert.DoesNotContain("PasswordHash", newVals, StringComparison.OrdinalIgnoreCase);
                Assert.DoesNotContain("SECRET_HASH_VALUE_12345", newVals);
                Assert.DoesNotContain("NEW_SECRET_HASH_67890", oldVals);
                Assert.DoesNotContain("NEW_SECRET_HASH_67890", newVals);
            }
        }
    }
}
