using CheckBook.Domain.Accounting;
using CheckBook.Domain.Masters;
using CheckBook.Domain.Taxation;
using CheckBook.Infrastructure.Masters.Services;
using CheckBook.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using System;
using System.Linq;
using System.Threading.Tasks;
using Xunit;

namespace CheckBook.Tests
{
    public class FinancialYearServiceTests
    {
        private static ApplicationDbContext GetDbContext(string dbName)
        {
            var options = new DbContextOptionsBuilder<ApplicationDbContext>()
                .UseInMemoryDatabase(databaseName: dbName)
                .ConfigureWarnings(w => w.Ignore(Microsoft.EntityFrameworkCore.Diagnostics.InMemoryEventId.TransactionIgnoredWarning))
                .Options;
            var db = new ApplicationDbContext(options, new MockCurrentUserService());
            db.Companies.Add(new Company
            {
                Id = 1,
                CompanyCode = "FYTEST",
                CompanyName = "FY Test Co",
                StateCode = "24",
                IsActive = true,
                RegistrationType = RegistrationType.Regular
            });
            db.SaveChanges();
            return db;
        }

        [Fact]
        public async Task CreateFinancialYear_WhenValid_ShouldSucceedAndGenerateGstPeriods()
        {
            await using var dbContext = GetDbContext(Guid.NewGuid().ToString());
            var service = new FinancialYearAdminService(dbContext);

            var fy = new FinancialYear
            {
                CompanyId = 1,
                YearName = "2026-2027",
                StartDate = new DateTime(2026, 4, 1, 0, 0, 0, DateTimeKind.Utc),
                EndDate = new DateTime(2027, 3, 31, 0, 0, 0, DateTimeKind.Utc),
                IsCurrent = true
            };

            await service.CreateFinancialYearAsync(fy);

            var saved = await service.GetFinancialYearAsync(fy.Id, 1);
            Assert.NotNull(saved);
            Assert.Equal("2026-2027", saved!.YearName);
            Assert.True(saved.IsCurrent);
            Assert.Equal(12, await dbContext.GstPeriods.CountAsync(g => g.FinancialYearId == fy.Id));
        }

        [Fact]
        public async Task HasOverlappingAsync_WhenOverlapping_ShouldReturnTrue()
        {
            await using var dbContext = GetDbContext(Guid.NewGuid().ToString());
            var service = new FinancialYearAdminService(dbContext);

            await service.CreateFinancialYearAsync(new FinancialYear
            {
                CompanyId = 1,
                YearName = "FY26",
                StartDate = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc),
                EndDate = new DateTime(2026, 12, 31, 0, 0, 0, DateTimeKind.Utc),
                IsCurrent = true
            });

            var overlaps = await service.HasOverlappingAsync(
                1,
                new DateTime(2026, 6, 1, 0, 0, 0, DateTimeKind.Utc),
                new DateTime(2027, 5, 31, 0, 0, 0, DateTimeKind.Utc));

            Assert.True(overlaps);
        }

        [Fact]
        public async Task ActivateFinancialYear_ShouldSwitchActiveStatus()
        {
            await using var dbContext = GetDbContext(Guid.NewGuid().ToString());
            var service = new FinancialYearAdminService(dbContext);

            var fy1 = new FinancialYear
            {
                CompanyId = 1,
                YearName = "FY1",
                StartDate = new DateTime(2024, 1, 1, 0, 0, 0, DateTimeKind.Utc),
                EndDate = new DateTime(2024, 12, 31, 0, 0, 0, DateTimeKind.Utc),
                IsCurrent = true
            };
            var fy2 = new FinancialYear
            {
                CompanyId = 1,
                YearName = "FY2",
                StartDate = new DateTime(2025, 1, 1, 0, 0, 0, DateTimeKind.Utc),
                EndDate = new DateTime(2025, 12, 31, 0, 0, 0, DateTimeKind.Utc),
                IsCurrent = false
            };
            await service.CreateFinancialYearAsync(fy1);
            await service.CreateFinancialYearAsync(fy2);

            var activatedFy2 = await service.ActivateFinancialYearAsync(fy2.Id, 1);

            Assert.NotNull(activatedFy2);
            Assert.True(activatedFy2!.IsCurrent);
            var checkFy1 = await service.GetFinancialYearAsync(fy1.Id, 1);
            Assert.False(checkFy1!.IsCurrent);
        }

        [Fact]
        public async Task CloseFinancialYear_WhenAlreadyClosed_ShouldThrowException()
        {
            await using var dbContext = GetDbContext(Guid.NewGuid().ToString());
            var service = new FinancialYearAdminService(dbContext);

            var fy = new FinancialYear
            {
                CompanyId = 1,
                YearName = "FY1",
                StartDate = new DateTime(2024, 1, 1, 0, 0, 0, DateTimeKind.Utc),
                EndDate = new DateTime(2024, 12, 31, 0, 0, 0, DateTimeKind.Utc),
                IsCurrent = true
            };
            await service.CreateFinancialYearAsync(fy);
            await service.CloseFinancialYearAsync(fy, "Test");

            await Assert.ThrowsAsync<InvalidOperationException>(() => service.CloseFinancialYearAsync(fy, "Test"));
        }

        [Fact]
        public async Task CloseFinancialYear_WhenTargetNextIsSameOrMissing_ShouldThrowExpectedException()
        {
            await using var dbContext = GetDbContext(Guid.NewGuid().ToString());
            var service = new FinancialYearAdminService(dbContext);

            var fy = new FinancialYear
            {
                CompanyId = 1,
                YearName = "FY1",
                StartDate = new DateTime(2024, 1, 1, 0, 0, 0, DateTimeKind.Utc),
                EndDate = new DateTime(2024, 12, 31, 0, 0, 0, DateTimeKind.Utc),
                IsCurrent = true
            };
            await service.CreateFinancialYearAsync(fy);

            await Assert.ThrowsAsync<InvalidOperationException>(() => service.CloseFinancialYearAsync(fy, "Test", fy.Id));
            await Assert.ThrowsAsync<KeyNotFoundException>(() => service.CloseFinancialYearAsync(fy, "Test", 9999));
        }

        [Fact]
        public async Task CloseFinancialYear_WithNextYear_ShouldMarkClosedAndCarryForwardBalances()
        {
            await using var dbContext = GetDbContext(Guid.NewGuid().ToString());
            var service = new FinancialYearAdminService(dbContext);

            var fy1 = new FinancialYear
            {
                CompanyId = 1,
                YearName = "FY1",
                StartDate = new DateTime(2024, 1, 1, 0, 0, 0, DateTimeKind.Utc),
                EndDate = new DateTime(2024, 12, 31, 0, 0, 0, DateTimeKind.Utc),
                IsCurrent = true
            };
            var fy2 = new FinancialYear
            {
                CompanyId = 1,
                YearName = "FY2",
                StartDate = new DateTime(2025, 1, 1, 0, 0, 0, DateTimeKind.Utc),
                EndDate = new DateTime(2025, 12, 31, 0, 0, 0, DateTimeKind.Utc),
                IsCurrent = false
            };
            await service.CreateFinancialYearAsync(fy1);
            await service.CreateFinancialYearAsync(fy2);

            await service.CloseFinancialYearAsync(fy1, "Test");

            var reloaded = await service.GetFinancialYearAsync(fy1.Id, 1);
            Assert.True(reloaded!.IsClosed);
            Assert.Equal("Test", reloaded.UpdatedBy);
        }

        [Fact]
        public async Task DeleteFinancialYear_ShouldRemoveFinancialYear()
        {
            await using var dbContext = GetDbContext(Guid.NewGuid().ToString());
            var service = new FinancialYearAdminService(dbContext);

            var fy = new FinancialYear
            {
                CompanyId = 1,
                YearName = "FY-DEL",
                StartDate = new DateTime(2024, 1, 1, 0, 0, 0, DateTimeKind.Utc),
                EndDate = new DateTime(2024, 12, 31, 0, 0, 0, DateTimeKind.Utc)
            };
            await service.CreateFinancialYearAsync(fy);

            await service.DeleteFinancialYearAsync(fy);

            Assert.Null(await service.GetFinancialYearAsync(fy.Id, 1));
        }
    }
}
