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
    public partial class PostedVoucherImmutabilityTests : PostgreSQLIntegrationTestBase
    {
        private const int CompanyId = 80003;
        private const int FYId = 80003;
        private const int CashAccountId = 80003;
        private const int SalesAccountId = 80004;

        private async Task SetupTestDataAsync()
        {
            var ctx = new ExecutionContextImpl();
            ctx.Initialize(CompanyId, 1, CheckBook.Domain.Common.ActorType.User, "TestUser", "SuperAdmin", true);
            using var db = GetDbContext(ctx);
            
            if (!await db.Companies.IgnoreQueryFilters().AnyAsync(c => c.Id == CompanyId))
            {
                db.Companies.Add(new CheckBook.Domain.Masters.Company
                { CompanyCode = "T" + Guid.NewGuid().ToString("N").Substring(0, 6).ToUpper(),
                    Id = CompanyId, CompanyName = "Immutability Co", OwnerName = "Owner",
                    MobileNo = "1111111111", Email = "im@test.com", Address = "N/A",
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
                    Id = CashAccountId, CompanyId = CompanyId, AccountCode = "CASH-IM",
                    AccountName = "Cash", AccountGroup = "Current Assets", Nature = AccountNature.Debit, IsActive = true
                });
                db.Accounts.Add(new CheckBook.Domain.Accounting.Account
                {
                    Id = SalesAccountId, CompanyId = CompanyId, AccountCode = "SALES-IM",
                    AccountName = "Sales", AccountGroup = "Revenue", Nature = AccountNature.Credit, IsActive = true
                });
                await db.SaveChangesAsync();
            }
        }

        private async Task<int> CreateJournalAsync()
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
                VoucherNo = $"TEST-IM-{Guid.NewGuid().ToString("N")[..8]}",
                Status = CheckBook.Domain.Accounting.JournalStatus.Posted,
                Lines = new System.Collections.Generic.List<JournalLine>
                {
                    new JournalLine { AccountId = CashAccountId, CompanyId = CompanyId, Debit = 100, Credit = 0 },
                    new JournalLine { AccountId = SalesAccountId, CompanyId = CompanyId, Debit = 0, Credit = 100 }
                }
            };

            db.Journals.Add(journal);
            await db.SaveChangesAsync();
            return journal.Id;
        }

        [Fact]
        public async Task Database_Rejects_Deleting_Posted_Journal()
        {
            int journalId = await CreateJournalAsync();
            var ctx = CreateExecutionContext(CompanyId);
            using var db = GetDbContext(ctx);

            var journal = await db.Journals.FindAsync(journalId);
            db.Journals.Remove(journal!);

            await Assert.ThrowsAsync<InvalidOperationException>(() => db.SaveChangesAsync());
        }

        [Fact]
        public async Task Database_Rejects_Deleting_Posted_JournalLine()
        {
            int journalId = await CreateJournalAsync();
            var ctx = CreateExecutionContext(CompanyId);
            using var db = GetDbContext(ctx);

            var journal = await db.Journals.Include(j => j.Lines).FirstAsync(j => j.Id == journalId);
            var firstLine = journal.Lines!.First();
            db.JournalLines.Remove(firstLine);

            await Assert.ThrowsAsync<InvalidOperationException>(() => db.SaveChangesAsync());
        }

        [Fact]
        public async Task Database_Rejects_Modifying_Posted_JournalLine()
        {
            int journalId = await CreateJournalAsync();
            var ctx = CreateExecutionContext(CompanyId);
            using var db = GetDbContext(ctx);

            var journal = await db.Journals.Include(j => j.Lines).FirstAsync(j => j.Id == journalId);
            var firstLine = journal.Lines!.First();
            firstLine.Debit = 200; // Modify amount

            await Assert.ThrowsAsync<InvalidOperationException>(() => db.SaveChangesAsync());
        }

        [Fact]
        public async Task Database_Rejects_Modifying_Critical_Journal_Fields()
        {
            int journalId = await CreateJournalAsync();
            var ctx = CreateExecutionContext(CompanyId);
            using var db = GetDbContext(ctx);

            var journal = await db.Journals.FindAsync(journalId);
            journal!.VoucherDate = new DateTime(2026, 6, 1, 0, 0, 0, DateTimeKind.Utc); // Modify date

            await Assert.ThrowsAsync<InvalidOperationException>(() => db.SaveChangesAsync());
        }

        [Fact]
        public async Task Database_Allows_Modifying_Narration()
        {
            int journalId = await CreateJournalAsync();
            var ctx = CreateExecutionContext(CompanyId);
            using var db = GetDbContext(ctx);

            var journal = await db.Journals.FindAsync(journalId);
            journal!.Narration = "Updated Narration";

            await db.SaveChangesAsync(); // Should not throw
            
            var updated = await db.Journals.AsNoTracking().FirstAsync(j => j.Id == journalId);
            Assert.Equal("Updated Narration", updated.Narration);
        }
    }
}


