using System;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.EntityFrameworkCore;
using Xunit;
using CheckBook.Domain.Accounting;

namespace CheckBook.Tests.Integration.Accounting
{
    public partial class PostedVoucherImmutabilityTests
    {
        [Fact]
        public async Task Database_Rejects_Direct_Status_Change_Without_Reversal_Journal()
        {
            int journalId = await CreateJournalAsync();
            var ctx = CreateExecutionContext(CompanyId);
            using var db = GetDbContext(ctx);

            var journal = await db.Journals.FindAsync(journalId);
            journal!.Status = JournalStatus.Reversed;

            var ex = await Assert.ThrowsAsync<InvalidOperationException>(() => db.SaveChangesAsync());
            Assert.Contains("actual reversal journal is being created", ex.Message);
        }

        [Fact]
        public async Task Database_Allows_Valid_Reversal()
        {
            int journalId = await CreateJournalAsync();
            var ctx = CreateExecutionContext(CompanyId);
            using var db = GetDbContext(ctx);

            var original = await db.Journals.Include(j => j.Lines).FirstAsync(j => j.Id == journalId);
            original.Status = JournalStatus.Reversed;

            var reversal = new Journal
            {
                CompanyId = original.CompanyId,
                FinancialYearId = original.FinancialYearId,
                VoucherDate = DateTime.UtcNow,
                VoucherType = original.VoucherType,
                VoucherNo = "REV-" + original.VoucherNo,
                Status = JournalStatus.Posted,
                IsReversal = true,
                ReversedJournalId = original.Id,
                Lines = original.Lines!.Select(l => new JournalLine
                {
                    CompanyId = l.CompanyId,
                    AccountId = l.AccountId,
                    Debit = l.Credit,
                    Credit = l.Debit
                }).ToList()
            };

            db.Journals.Add(reversal);

            // Should pass without throwing
            await db.SaveChangesAsync();
            
            var savedOriginal = await db.Journals.AsNoTracking().FirstAsync(j => j.Id == journalId);
            Assert.Equal(JournalStatus.Reversed, savedOriginal.Status);
        }

        [Fact]
        public async Task Database_Rejects_Malformed_Reversal_Draft_Status()
        {
            int journalId = await CreateJournalAsync();
            var ctx = CreateExecutionContext(CompanyId);
            using var db = GetDbContext(ctx);

            var original = await db.Journals.Include(j => j.Lines).FirstAsync(j => j.Id == journalId);
            original.Status = JournalStatus.Reversed;

            var reversal = new Journal
            {
                CompanyId = original.CompanyId,
                FinancialYearId = original.FinancialYearId,
                VoucherDate = DateTime.UtcNow,
                VoucherType = original.VoucherType,
                VoucherNo = "REV-" + original.VoucherNo,
                Status = JournalStatus.Draft, // MALFORMED!
                IsReversal = true,
                ReversedJournalId = original.Id,
                Lines = original.Lines!.Select(l => new JournalLine
                {
                    CompanyId = l.CompanyId,
                    AccountId = l.AccountId,
                    Debit = l.Credit,
                    Credit = l.Debit
                }).ToList()
            };

            db.Journals.Add(reversal);

            var ex = await Assert.ThrowsAsync<InvalidOperationException>(() => db.SaveChangesAsync());
            Assert.Contains("Reversal journal must be created in Posted status", ex.Message);
        }

        [Fact]
        public async Task Database_Rejects_Duplicate_Reversal_Journals()
        {
            int journalId = await CreateJournalAsync();
            var ctx = CreateExecutionContext(CompanyId);
            using var db = GetDbContext(ctx);

            var original = await db.Journals.Include(j => j.Lines).FirstAsync(j => j.Id == journalId);
            original.Status = JournalStatus.Reversed;

            for (int i = 0; i < 2; i++)
            {
                db.Journals.Add(new Journal
                {
                    CompanyId = original.CompanyId,
                    FinancialYearId = original.FinancialYearId,
                    VoucherDate = DateTime.UtcNow,
                    VoucherType = original.VoucherType,
                    VoucherNo = "REV-" + i,
                    Status = JournalStatus.Posted,
                    IsReversal = true,
                    ReversedJournalId = original.Id,
                    Lines = original.Lines!.Select(l => new JournalLine
                    {
                        CompanyId = l.CompanyId,
                        AccountId = l.AccountId,
                        Debit = l.Credit,
                        Credit = l.Debit
                    }).ToList()
                });
            }

            var ex = await Assert.ThrowsAsync<InvalidOperationException>(() => db.SaveChangesAsync());
            Assert.Contains("Cannot create multiple reversal journals", ex.Message);
        }
        
        [Fact]
        public async Task Database_Rejects_Draft_To_Reversed_Transition()
        {
            await SetupTestDataAsync();
            var ctx = CreateExecutionContext(CompanyId);
            using var db = GetDbContext(ctx);

            var journal = new Journal
            {
                CompanyId = CompanyId,
                FinancialYearId = FYId,
                VoucherDate = DateTime.UtcNow,
                VoucherType = "Journal",
                VoucherNo = "DRAFT-01",
                Status = JournalStatus.Draft,
                Lines = new System.Collections.Generic.List<JournalLine>
                {
                    new JournalLine { AccountId = CashAccountId, CompanyId = CompanyId, Debit = 100, Credit = 0 },
                    new JournalLine { AccountId = SalesAccountId, CompanyId = CompanyId, Debit = 0, Credit = 100 }
                }
            };
            db.Journals.Add(journal);
            await db.SaveChangesAsync();

            journal.Status = JournalStatus.Reversed;
            var ex = await Assert.ThrowsAsync<InvalidOperationException>(() => db.SaveChangesAsync());
            Assert.Contains("Only Posted -> Reversed is allowed", ex.Message);
        }
    }
}
