using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using CheckBook.Application.Common.Interfaces;
using CheckBook.Domain.Accounting;
using CheckBook.Domain.Common;
using CheckBook.Domain.Masters;
using CheckBook.Domain.Security;
using CheckBook.Infrastructure.Accounting.Services;
using CheckBook.Infrastructure.Masters.Services;
using CheckBook.Infrastructure.Persistence;
using CheckBook.Infrastructure.Security.Services;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Moq;
using Xunit;

namespace CheckBook.Tests.Unit.Services
{
    public class ProductionLockTests
    {
        private static ApplicationDbContext CreateDbContext(string role = Roles.SuperAdmin, int tenantId = 1)
        {
            var options = new DbContextOptionsBuilder<ApplicationDbContext>()
                .UseInMemoryDatabase(databaseName: Guid.NewGuid().ToString())
                .ConfigureWarnings(w => w.Ignore(InMemoryEventId.TransactionIgnoredWarning))
                .Options;

            var ctx = new Mock<IExecutionContext>();
            ctx.Setup(c => c.TenantId).Returns(tenantId);
            ctx.Setup(c => c.Role).Returns(role);
            ctx.Setup(c => c.Username).Returns("tester");

            return new ApplicationDbContext(options, ctx.Object);
        }

        [Fact]
        public async Task CloseFinancialYear_CarriesForwardBalanceSheetAndNetProfit_Idempotently()
        {
            using var db = CreateDbContext();

            var fy1 = new FinancialYear
            {
                Id = 1, CompanyId = 1, YearName = "2025-26", IsCurrent = true, IsClosed = false,
                StartDate = new DateTime(2025, 4, 1, 0, 0, 0, DateTimeKind.Utc),
                EndDate = new DateTime(2026, 3, 31, 0, 0, 0, DateTimeKind.Utc)
            };
            var fy2 = new FinancialYear
            {
                Id = 2, CompanyId = 1, YearName = "2026-27", IsCurrent = false, IsClosed = false,
                StartDate = new DateTime(2026, 4, 1, 0, 0, 0, DateTimeKind.Utc),
                EndDate = new DateTime(2027, 3, 31, 0, 0, 0, DateTimeKind.Utc)
            };

            var cash = new Account { Id = 1, CompanyId = 1, AccountCode = "AST001", AccountName = "Cash", AccountGroup = "Assets", Nature = AccountNature.Debit };
            var sales = new Account { Id = 2, CompanyId = 1, AccountCode = "INC001", AccountName = "Sales", AccountGroup = "Income", Nature = AccountNature.Credit };
            var rent = new Account { Id = 3, CompanyId = 1, AccountCode = "EXP003", AccountName = "Rent", AccountGroup = "Expenses", Nature = AccountNature.Debit };
            var retained = new Account { Id = 4, CompanyId = 1, AccountCode = "EQT003", AccountName = "Opening Balance Equity", AccountGroup = "Equity", Nature = AccountNature.Credit };

            db.FinancialYears.AddRange(fy1, fy2);
            db.Accounts.AddRange(cash, sales, rent, retained);

            db.Journals.AddRange(
                new Journal
                {
                    Id = 1, CompanyId = 1, FinancialYearId = 1, VoucherDate = new DateTime(2025, 5, 1, 0, 0, 0, DateTimeKind.Utc),
                    VoucherType = "Receipt", VoucherNo = "R-1", Status = JournalStatus.Posted,
                    Lines = new List<JournalLine>
                    {
                        new() { CompanyId = 1, AccountId = cash.Id, Debit = 1000m },
                        new() { CompanyId = 1, AccountId = sales.Id, Credit = 1000m }
                    }
                },
                new Journal
                {
                    Id = 2, CompanyId = 1, FinancialYearId = 1, VoucherDate = new DateTime(2025, 5, 2, 0, 0, 0, DateTimeKind.Utc),
                    VoucherType = "Payment", VoucherNo = "P-1", Status = JournalStatus.Posted,
                    Lines = new List<JournalLine>
                    {
                        new() { CompanyId = 1, AccountId = rent.Id, Debit = 400m },
                        new() { CompanyId = 1, AccountId = cash.Id, Credit = 400m }
                    }
                }
            );
            await db.SaveChangesAsync();

            var adminService = new FinancialYearAdminService(db, new TrialBalanceService(db));
            await adminService.CloseFinancialYearAsync(fy1, "admin", fy2.Id);

            Assert.True(fy1.IsClosed);

            var openingJournal = await db.Journals
                .Include(j => j.Lines)
                .FirstOrDefaultAsync(j => j.CompanyId == 1 && j.FinancialYearId == fy2.Id && j.IsOpening);

            Assert.NotNull(openingJournal);
            Assert.Equal(JournalStatus.Posted, openingJournal!.Status);
            Assert.Equal(openingJournal.Lines!.Sum(l => l.Debit), openingJournal.Lines!.Sum(l => l.Credit));
            Assert.Equal(600m, openingJournal.Lines!.Single(l => l.AccountId == cash.Id).Debit);
            Assert.Equal(600m, openingJournal.Lines!.Single(l => l.AccountId == retained.Id).Credit);

            // Idempotency: closing again is blocked
            await Assert.ThrowsAsync<InvalidOperationException>(() => adminService.CloseFinancialYearAsync(fy1, "admin", fy2.Id));
        }

        [Fact]
        public async Task UserService_ChangePassword_And_AdminResetPassword_WorkWithTenantIsolation()
        {
            using var db = CreateDbContext();
            var curUser = new Mock<ICurrentUserService>();
            curUser.Setup(u => u.Role).Returns(Roles.Admin);
            curUser.Setup(u => u.CompanyId).Returns(1);

            db.Users.AddRange(
                new User { Id = 1, CompanyId = 1, FullName = "U1", UserName = "u1", Role = Roles.Operator, IsActive = true, PasswordHash = BCrypt.Net.BCrypt.HashPassword("OldPass123") },
                new User { Id = 2, CompanyId = 2, FullName = "U2", UserName = "u2", Role = Roles.Operator, IsActive = true, PasswordHash = BCrypt.Net.BCrypt.HashPassword("OtherPass1") }
            );
            await db.SaveChangesAsync();

            var service = new UserService(db, curUser.Object);

            // Wrong current password fails
            await Assert.ThrowsAsync<UnauthorizedAccessException>(() => service.ChangePasswordAsync(1, 1, "WrongPass", "NewPass123"));

            // Valid change succeeds
            await service.ChangePasswordAsync(1, 1, "OldPass123", "NewPass123");
            var u1 = await db.Users.FindAsync(1);
            Assert.True(BCrypt.Net.BCrypt.Verify("NewPass123", u1!.PasswordHash));

            // Admin reset for own tenant succeeds
            await service.AdminResetPasswordAsync(1, 1, "AdminReset1");
            Assert.True(BCrypt.Net.BCrypt.Verify("AdminReset1", u1.PasswordHash));

            // Cross-tenant admin reset blocked
            await Assert.ThrowsAsync<UnauthorizedAccessException>(() => service.AdminResetPasswordAsync(2, 1, "AdminReset2"));
        }
    }
}
