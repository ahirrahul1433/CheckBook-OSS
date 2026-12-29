using CheckBook.Infrastructure.Authentication;
using CheckBook.Domain.Audit;
using CheckBook.Domain.Common;
using Xunit;
using Microsoft.EntityFrameworkCore;
using CheckBook.Infrastructure.Persistence;
using CheckBook.Domain.Accounting;
using CheckBook.Domain.Inventory;
using CheckBook.Domain.Sales;
using CheckBook.Domain.Masters;
using CheckBook.Domain.Security;
using CheckBook.Application.Accounting.Interfaces;
using CheckBook.Application.Inventory.Interfaces;
using CheckBook.Application.Sales.Interfaces;
using CheckBook.Application.Masters.Interfaces;
using CheckBook.Application.Security.Interfaces;
using CheckBook.Infrastructure.Accounting.Services;
using CheckBook.Infrastructure.Inventory.Services;
using CheckBook.Infrastructure.Sales.Services;
using CheckBook.Infrastructure.Masters.Services;
using CheckBook.Infrastructure.Security.Services;
using CheckBook.Application.Common.Interfaces;
using CheckBook.Domain.Common.Exceptions;
using System;
using System.Threading.Tasks;
using System.Linq;

namespace CheckBook.Tests
{
    public class ExecutionContextAdvancedTests
    {
        private ApplicationDbContext GetDbContext(IExecutionContext context)
        {
            var options = new DbContextOptionsBuilder<ApplicationDbContext>()
                .UseInMemoryDatabase(databaseName: Guid.NewGuid().ToString())
                .ConfigureWarnings(x => x.Ignore(Microsoft.EntityFrameworkCore.Diagnostics.InMemoryEventId.TransactionIgnoredWarning))
                .Options;
            
            var dbContext = new ApplicationDbContext(options, context);
            return dbContext;
        }

        [Fact]
        public async Task ModifiedMismatchedEntity_ShouldThrow()
        {
            var ctx = new ExecutionContextImpl();
            ctx.Initialize(5, 1, ActorType.User, "user", "role", true);
            var db = GetDbContext(ctx);

            var user = new User { CompanyId = 5, UserName = "test" };
            db.Users.Add(user);
            await db.SaveChangesAsync();

            // Detach and modify
            db.Entry(user).State = EntityState.Detached;
            user.CompanyId = 7; 
            db.Users.Update(user);

            var ex = await Assert.ThrowsAsync<TenantContextViolationException>(() => db.SaveChangesAsync());
            Assert.Contains("Cross-tenant save attempt detected.", ex.Message);
        }

        [Fact]
        public async Task AuditCompanyId_IsCorrectlyAssigned()
        {
            var ctx = new ExecutionContextImpl();
            ctx.Initialize(5, 1, ActorType.User, "testuser", "role", true);
            var db = GetDbContext(ctx);

            db.Users.Add(new User { CompanyId = 5, UserName = "test" });
            await db.SaveChangesAsync();

            var audit = await db.Set<AuditLog>().FirstOrDefaultAsync();
            Assert.NotNull(audit);
            Assert.Equal(5, audit.CompanyId);
            Assert.Equal("testuser", audit.Username);
        }

    }
}





