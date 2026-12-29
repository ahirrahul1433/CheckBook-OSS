using System;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.EntityFrameworkCore;
using Xunit;
using CheckBook.Domain.Accounting;
using CheckBook.Infrastructure.Authentication;
using CheckBook.Tests.Integration.Security;

namespace CheckBook.Tests.Integration.Accounting
{
    [Trait("Category", "Integration")]
    [Trait("Category", "PostgreSQL")]
    public class DoubleEntryIntegrityTests : PostgreSQLIntegrationTestBase
    {
        private const int CompanyId = 80001;
        private const int FYId = 80001;
        private const int CashAccountId = 80001;
        private const int SalesAccountId = 80002;

        private async Task SetupTestDataAsync()
        {
            var ctx = new ExecutionContextImpl();
            ctx.Initialize(CompanyId, 1, CheckBook.Domain.Common.ActorType.User, "TestUser", "SuperAdmin", true);
            using var db = GetDbContext(ctx);
            
            if (!await db.Companies.IgnoreQueryFilters().AnyAsync(c => c.Id == CompanyId))
            {
                db.Companies.Add(new CheckBook.Domain.Masters.Company
                { CompanyCode = "T" + Guid.NewGuid().ToString("N").Substring(0, 6).ToUpper(),
                    Id = CompanyId, CompanyName = "Double Entry Co", OwnerName = "Owner",
                    MobileNo = "1111111111", Email = "de@test.com", Address = "N/A",
                    GSTNo = "", StateCode = "24", IsActive = true
                });
                await db.SaveChangesAsync();

                db.FinancialYears.Add(new FinancialYear
                {
                    Id = FYId, CompanyId = CompanyId, YearName = "2026-2027",
                    StartDate = new DateTime(2026, 4, 1, 0, 0, 0, DateTimeKind.Utc),
                    EndDate = new DateTime(2027, 3, 31, 0, 0, 0, DateTimeKind.Utc),
                    IsCurrent = true, IsClosed = false
                });

                db.Accounts.Add(new CheckBook.Domain.Accounting.Account
                {
                    Id = CashAccountId, CompanyId = CompanyId, AccountCode = "CASH",
                    AccountName = "Cash", AccountGroup = "Current Assets", Nature = AccountNature.Debit, IsActive = true
                });
                db.Accounts.Add(new CheckBook.Domain.Accounting.Account
                {
                    Id = SalesAccountId, CompanyId = CompanyId, AccountCode = "SALES",
                    AccountName = "Sales", AccountGroup = "Revenue", Nature = AccountNature.Credit, IsActive = true
                });
                await db.SaveChangesAsync();
            }
        }

        [Fact]
        public async Task Database_Rejects_Unbalanced_Journal()
        {
            await SetupTestDataAsync();
            var ctx = CreateExecutionContext(CompanyId);
            using var db = GetDbContext(ctx);

            var journal = new Journal
            {
                CompanyId = CompanyId,
                FinancialYearId = FYId,
                VoucherDate = new DateTime(2026, 5, 1, 0, 0, 0, DateTimeKind.Utc),
                VoucherType = "Journal",
                VoucherNo = $"TEST-1-{Guid.NewGuid().ToString("N")[..8]}",
                Lines = new System.Collections.Generic.List<JournalLine>
                {
                    new JournalLine { AccountId = CashAccountId, CompanyId = CompanyId, Debit = 100, Credit = 0 },
                    new JournalLine { AccountId = SalesAccountId, CompanyId = CompanyId, Debit = 0, Credit = 50 } // Unbalanced!
                }
            };

            db.Journals.Add(journal);
            
            // This SHOULD throw because of a DB Check Constraint.
            await Assert.ThrowsAnyAsync<Exception>(() => db.SaveChangesAsync());
        }

        [Fact]
        public async Task Database_Rejects_Negative_Amounts()
        {
            await SetupTestDataAsync();
            var ctx = CreateExecutionContext(CompanyId);
            using var db = GetDbContext(ctx);

            var journal = new Journal
            {
                CompanyId = CompanyId,
                FinancialYearId = FYId,
                VoucherDate = new DateTime(2026, 5, 1, 0, 0, 0, DateTimeKind.Utc),
                VoucherType = "Journal",
                VoucherNo = $"TEST-2-{Guid.NewGuid().ToString("N")[..8]}",
                Lines = new System.Collections.Generic.List<JournalLine>
                {
                    new JournalLine { AccountId = CashAccountId, CompanyId = CompanyId, Debit = -100, Credit = 0 }, // Negative!
                    new JournalLine { AccountId = SalesAccountId, CompanyId = CompanyId, Debit = 0, Credit = -100 }
                }
            };

            db.Journals.Add(journal);
            
            // This SHOULD throw because of a DB Check Constraint.
            await Assert.ThrowsAnyAsync<Exception>(() => db.SaveChangesAsync());
        }

        [Fact]
        public async Task Database_Rejects_Simultaneous_Debit_And_Credit_On_Same_Line()
        {
            await SetupTestDataAsync();
            var ctx = CreateExecutionContext(CompanyId);
            using var db = GetDbContext(ctx);

            var journal = new Journal
            {
                CompanyId = CompanyId,
                FinancialYearId = FYId,
                VoucherDate = new DateTime(2026, 5, 1, 0, 0, 0, DateTimeKind.Utc),
                VoucherType = "Journal",
                VoucherNo = $"TEST-3-{Guid.NewGuid().ToString("N")[..8]}",
                Lines = new System.Collections.Generic.List<JournalLine>
                {
                    new JournalLine { AccountId = CashAccountId, CompanyId = CompanyId, Debit = 100, Credit = 100 } // Both > 0!
                }
            };

            db.Journals.Add(journal);
            
            // This SHOULD throw because of a DB Check Constraint.
            await Assert.ThrowsAnyAsync<Exception>(() => db.SaveChangesAsync());
        }
    }
}


