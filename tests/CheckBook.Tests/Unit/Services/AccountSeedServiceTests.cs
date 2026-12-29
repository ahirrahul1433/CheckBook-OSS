using CheckBook.Infrastructure.Persistence;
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
using Microsoft.EntityFrameworkCore;
using System;
using System.Linq;
using System.Threading.Tasks;
using Xunit;

namespace CheckBook.Tests.Unit.Services
{
    public class AccountSeedServiceTests
    {
        private ApplicationDbContext GetDbContext(string dbName)
        {
            var options = new DbContextOptionsBuilder<ApplicationDbContext>()
                .UseInMemoryDatabase(databaseName: dbName)
                .ConfigureWarnings(x => x.Ignore(Microsoft.EntityFrameworkCore.Diagnostics.InMemoryEventId.TransactionIgnoredWarning))
                .Options;
            return new ApplicationDbContext(options, new MockCurrentUserService());
        }

        [Fact]
        public async Task SeedDefaultAccountsAsync_Idempotency_ShouldNotCreateDuplicates()
        {
            var dbName = Guid.NewGuid().ToString();
            var db = GetDbContext(dbName);
            var seeder = new AccountSeedService(db);

            // First run
            await seeder.SeedDefaultAccountsAsync(1);
            int count1 = await db.Accounts.CountAsync(a => a.CompanyId == 1);

            // Second run
            await seeder.SeedDefaultAccountsAsync(1);
            int count2 = await db.Accounts.CountAsync(a => a.CompanyId == 1);

            Assert.True(count1 > 0);
            Assert.Equal(count1, count2); // Counts should be exactly the same

            // Verify AST006 and AST007 exist exactly once
            Assert.Equal(1, await db.Accounts.CountAsync(a => a.AccountCode == "AST006" && a.CompanyId == 1));
            Assert.Equal(1, await db.Accounts.CountAsync(a => a.AccountCode == "AST007" && a.CompanyId == 1));
        }

        [Fact]
        public async Task SeedDefaultAccountsAsync_MissingAccounts_ShouldAppendCorrectly()
        {
            var dbName = Guid.NewGuid().ToString();
            var db = GetDbContext(dbName);
            var seeder = new AccountSeedService(db);

            // First run
            await seeder.SeedDefaultAccountsAsync(1);
            int count1 = await db.Accounts.CountAsync(a => a.CompanyId == 1);

            // Simulate legacy database where AST007-009 don't exist
            var newGstAccounts = await db.Accounts.Where(a => a.CompanyId == 1 && (a.AccountCode == "AST007" || a.AccountCode == "AST008" || a.AccountCode == "AST009")).ToListAsync();
            db.Accounts.RemoveRange(newGstAccounts);
            await db.SaveChangesAsync();

            int countRemoved = await db.Accounts.CountAsync(a => a.CompanyId == 1);
            Assert.Equal(count1 - 3, countRemoved);

            // Run seeder again - it should append the missing accounts
            await seeder.SeedDefaultAccountsAsync(1);
            int countRestored = await db.Accounts.CountAsync(a => a.CompanyId == 1);

            Assert.Equal(count1, countRestored);
            var ast007 = await db.Accounts.FirstAsync(a => a.AccountCode == "AST007" && a.CompanyId == 1);
            var astRoot = await db.Accounts.FirstAsync(a => a.AccountCode == "AST" && a.CompanyId == 1);
            
            // Verify hierarchy restored
            Assert.Equal(astRoot.Id, ast007.ParentAccountId);
        }
    }
}

