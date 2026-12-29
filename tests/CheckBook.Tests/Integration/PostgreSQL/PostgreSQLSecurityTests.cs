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
using CheckBook.Infrastructure.Authentication;
using Microsoft.Extensions.Configuration;
using System.IO;
using System;
using System.Threading.Tasks;

namespace CheckBook.Tests
{
    [Trait("Category", "Integration")]
    public class PostgreSQLSecurityTests
    {
        private ApplicationDbContext GetPostgresDbContext(IExecutionContext context)
        {
            var connectionString = CheckBook.Tests.Integration.PostgreSQLIntegrationTestBase.ResolveConnectionString();
            
            var options = new DbContextOptionsBuilder<ApplicationDbContext>()
                .UseNpgsql(connectionString)
                .Options;

            return new ApplicationDbContext(options, context);
        }

        [Fact]
        public async Task Test_10_PostgresCompositeFK_SaleInvoiceItem_Prevents_CrossTenant_Allocation()
        {
            var ctx = new ExecutionContextImpl();
            ctx.Initialize(1, 1, ActorType.User, "user", "role", true);
            using var db = GetPostgresDbContext(ctx);

            var alloc = new FIFOAllocation { CompanyId = 1, SaleInvoiceItemId = 999, InventoryLayerId = 888 };
            db.FIFOAllocations.Add(alloc);

            await Assert.ThrowsAsync<DbUpdateException>(() => db.SaveChangesAsync());
        }

        [Fact]
        public async Task Test_11_PostgresCompositeFK_JournalLine_Requires_Same_CompanyId()
        {
            var ctx = new ExecutionContextImpl();
            ctx.Initialize(1, 1, ActorType.User, "user", "role", true);
            using var db = GetPostgresDbContext(ctx);

            var journal = new Journal { Id = 1, CompanyId = 1, FinancialYearId = 1 };
            var line = new JournalLine { JournalId = 1, CompanyId = 2, AccountId = 1 }; // Mismatched CompanyId
            
            db.Journals.Attach(journal);
            db.JournalLines.Add(line);

            await Assert.ThrowsAsync<TenantContextViolationException>(() => db.SaveChangesAsync());
        }

        [Fact]
        public async Task Test_12_MissingTenantContext_Throws_TenantContextViolationException()
        {
            var ctx = new ExecutionContextImpl();
            using var db = GetPostgresDbContext(ctx);

            var product = new Product { ProductCode = "P1", ProductName = "Product 1", CompanyId = 1 };
            db.Products.Add(product);

            await Assert.ThrowsAsync<TenantContextViolationException>(() => db.SaveChangesAsync());
        }

        [Fact]
        public void Test_13_ExecutionContext_IsImmutable_AfterInitialization()
        {
            var ctx = new ExecutionContextImpl();
            ctx.Initialize(1, 1, ActorType.User, "user", "role", true);
            Assert.Throws<InvalidOperationException>(() => ctx.Initialize(2, 2, ActorType.User, "user2", "role", true));
        }
    }
}

