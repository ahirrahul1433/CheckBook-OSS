using CheckBook.Infrastructure.Authentication;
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

namespace CheckBook.Tests
{
    public class ExecutionContextTests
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
        public void SecondExecutionContextInitialization_ShouldThrow()
        {
            var ctx = new ExecutionContextImpl();
            ctx.Initialize(1, 1, ActorType.User, "user", "role", true);
            Assert.Throws<InvalidOperationException>(() => ctx.Initialize(2, 2, ActorType.System, "sys", "sys", true));
        }

        [Fact]
        public async Task MissingTenantId_TenantOwnedOperation_ShouldThrow()
        {
            var ctx = new ExecutionContextImpl();
            ctx.Initialize(null, 1, ActorType.User, "user", "role", true);
            var db = GetDbContext(ctx);

            db.JournalLines.Add(new JournalLine { AccountId = 1, Debit = 100 });
            var ex = await Assert.ThrowsAsync<TenantContextViolationException>(() => db.SaveChangesAsync());
            Assert.Contains("Cannot save tenant-owned entity without an active execution context", ex.Message);
        }

        [Fact]
        public async Task CompanyIdNull_AssignedFromTenant()
        {
            var ctx = new ExecutionContextImpl();
            ctx.Initialize(5, 1, ActorType.User, "user", "role", true);
            var db = GetDbContext(ctx);

            var line = new JournalLine { AccountId = 1, Debit = 100 };
            db.JournalLines.Add(line);
            await db.SaveChangesAsync();

            Assert.Equal(5, line.CompanyId);
        }

        [Fact]
        public async Task CompanyIdZero_ShouldThrow()
        {
            var ctx = new ExecutionContextImpl();
            ctx.Initialize(5, 1, ActorType.User, "user", "role", true);
            var db = GetDbContext(ctx);

            db.Users.Add(new User { CompanyId = 0, UserName = "test" });
            var ex = await Assert.ThrowsAsync<TenantContextViolationException>(() => db.SaveChangesAsync());
            Assert.Contains("CompanyId=0 is invalid", ex.Message);
        }

        [Fact]
        public async Task MatchingCompanyId_Accepted()
        {
            var ctx = new ExecutionContextImpl();
            ctx.Initialize(5, 1, ActorType.User, "user", "role", true);
            var db = GetDbContext(ctx);

            var user = new User { CompanyId = 5, UserName = "test" };
            db.Users.Add(user);
            await db.SaveChangesAsync();

            Assert.Equal(5, user.CompanyId);
        }

        [Fact]
        public async Task MismatchedCompanyId_ShouldThrow()
        {
            var ctx = new ExecutionContextImpl();
            ctx.Initialize(5, 1, ActorType.User, "user", "role", true);
            var db = GetDbContext(ctx);

            db.Users.Add(new User { CompanyId = 7, UserName = "test" });
            var ex = await Assert.ThrowsAsync<TenantContextViolationException>(() => db.SaveChangesAsync());
            Assert.Contains("Cross-tenant save attempt detected", ex.Message);
        }

        [Fact]
        public async Task AuditActorTypeSystem_ShouldRecord()
        {
            var ctx = new ExecutionContextImpl();
            ctx.Initialize(5, null, ActorType.System, "SystemWorker", "Service", true);
            var db = GetDbContext(ctx);

            db.Users.Add(new User { CompanyId = 5, UserName = "test2" });
            await db.SaveChangesAsync();

            var audit = await db.AuditLogs.FirstAsync();
            Assert.Equal(ActorType.System, audit.ActorType);
            Assert.Equal("SystemWorker", audit.Username);
        }
    }
}





