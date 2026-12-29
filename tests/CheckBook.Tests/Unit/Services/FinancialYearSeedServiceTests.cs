using CheckBook.Domain.Masters;
using CheckBook.Domain.Taxation;
using CheckBook.Infrastructure.Accounting.Services;
using CheckBook.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using System;
using System.Threading.Tasks;
using Xunit;

namespace CheckBook.Tests
{
    public class FinancialYearSeedServiceTests
    {
        private static ApplicationDbContext CreateDbContext(string dbName)
        {
            var options = new DbContextOptionsBuilder<ApplicationDbContext>()
                .UseInMemoryDatabase(databaseName: dbName)
                .ConfigureWarnings(w => w.Ignore(Microsoft.EntityFrameworkCore.Diagnostics.InMemoryEventId.TransactionIgnoredWarning))
                .Options;
            var db = new ApplicationDbContext(options, new MockCurrentUserService());
            db.Companies.Add(new Company
            {
                Id = 1,
                CompanyCode = "FYSEED",
                CompanyName = "FY Seed Test Co",
                StateCode = "24",
                IsActive = true,
                RegistrationType = RegistrationType.Regular
            });
            db.SaveChanges();
            return db;
        }

        [Fact]
        public async Task SeedDefaultFinancialYearAsync_JustBeforeMidnightIstOnMarch31_SeedsClosingFy()
        {
            // 2026-03-31 18:29:59 UTC == 2026-03-31 23:59:59 IST (still FY 2025-2026)
            await using var db = CreateDbContext(Guid.NewGuid().ToString());
            var service = new FinancialYearSeedService(
                db,
                () => new DateTime(2026, 3, 31, 18, 29, 59, DateTimeKind.Utc));

            await service.SeedDefaultFinancialYearAsync(1);

            var fy = await db.FinancialYears.SingleAsync(f => f.CompanyId == 1);
            Assert.Equal("2025-2026", fy.YearName);
            Assert.Equal(new DateTime(2025, 4, 1, 0, 0, 0, DateTimeKind.Utc), fy.StartDate);
            Assert.Equal(new DateTime(2026, 3, 31, 23, 59, 59, DateTimeKind.Utc), fy.EndDate);
        }

        [Fact]
        public async Task SeedDefaultFinancialYearAsync_BetweenMidnightAnd0530IstOnApril1_SeedsNewFy()
        {
            // 2026-03-31 18:30:00 UTC == 2026-04-01 00:00:00 IST (already FY 2026-2027)
            await using var db = CreateDbContext(Guid.NewGuid().ToString());
            var service = new FinancialYearSeedService(
                db,
                () => new DateTime(2026, 3, 31, 18, 30, 0, DateTimeKind.Utc));

            await service.SeedDefaultFinancialYearAsync(1);

            var fy = await db.FinancialYears.SingleAsync(f => f.CompanyId == 1);
            Assert.Equal("2026-2027", fy.YearName);
            Assert.Equal(new DateTime(2026, 4, 1, 0, 0, 0, DateTimeKind.Utc), fy.StartDate);
            Assert.Equal(new DateTime(2027, 3, 31, 23, 59, 59, DateTimeKind.Utc), fy.EndDate);
        }
    }
}
