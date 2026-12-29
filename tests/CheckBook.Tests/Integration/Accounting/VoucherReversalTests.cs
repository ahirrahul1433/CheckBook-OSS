using System;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.EntityFrameworkCore;
using Xunit;
using CheckBook.Domain.Accounting;
using CheckBook.Infrastructure.Authentication;
using CheckBook.Infrastructure.Accounting.Services;
using CheckBook.Application.Accounting.DTOs;
using CheckBook.Application.Accounting.Interfaces;
using CheckBook.Application.Common.Interfaces;
using CheckBook.Infrastructure.Persistence;

namespace CheckBook.Tests.Integration.Accounting
{
    public class DummyPeriodLockService : IPeriodLockService
    {
        public Task ValidateVoucherDateAsync(int companyId, DateTime date) => Task.CompletedTask;
    }

    public class DummySequenceService : ISequenceService
    {
        private static int _counter = 0;
        public Task<string> GetNextDocumentNumberAsync(int companyId, int financialYearId, string documentType, string fyShortName = "") 
        {
            var count = System.Threading.Interlocked.Increment(ref _counter);
            return Task.FromResult($"REV-0{count:D2}-{Guid.NewGuid().ToString("N")[..6]}");
        }
    }

    [Trait("Category", "Integration")]
    [Trait("Category", "PostgreSQL")]
    public class VoucherReversalTests : PostgreSQLIntegrationTestBase
    {
        private readonly int CompanyId;
        private readonly int FYId;
        private readonly int CashAccountId;
        private readonly int SalesAccountId;

        public VoucherReversalTests()
        {
            var rnd = new Random(Guid.NewGuid().GetHashCode());
            CompanyId = Random.Shared.Next(10000000, 999999999);
            FYId = CompanyId;
            CashAccountId = CompanyId;
            SalesAccountId = CompanyId + 1;
        }

        private async Task SetupTestDataAsync()
        {
            var ctx = CreateExecutionContext(CompanyId);
            using var db = GetDbContext(ctx);
            
            if (!await db.Companies.IgnoreQueryFilters().AnyAsync(c => c.Id == CompanyId))
            {
                db.Companies.Add(new CheckBook.Domain.Masters.Company
                { CompanyCode = "T" + Guid.NewGuid().ToString("N").Substring(0, 6).ToUpper(),
                    Id = CompanyId, CompanyName = "Reversal Co", OwnerName = "Owner",
                    MobileNo = "1111111111", Email = "rev@test.com", Address = "N/A",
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
                    Id = CashAccountId, CompanyId = CompanyId, AccountCode = "CASH-REV",
                    AccountName = "Cash", AccountGroup = "Current Assets", Nature = AccountNature.Debit, IsActive = true
                });
                db.Accounts.Add(new CheckBook.Domain.Accounting.Account
                {
                    Id = SalesAccountId, CompanyId = CompanyId, AccountCode = "SALES-REV",
                    AccountName = "Sales", AccountGroup = "Revenue", Nature = AccountNature.Credit, IsActive = true
                });
                await db.SaveChangesAsync();
            }
        }

        private async Task<int> CreatePostedJournalAsync()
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
                VoucherNo = "TEST-REV-001",
                Status = JournalStatus.Posted,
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
        public async Task ReverseVoucher_Should_Create_Reversal_Journal_And_Mark_Original_Reversed()
        {
            int journalId = await CreatePostedJournalAsync();
            var ctx = CreateExecutionContext(CompanyId);
            using var db = GetDbContext(ctx);

            var service = new VoucherService(db, new DummySequenceService(), new DummyPeriodLockService());
            
            var result = await service.ReverseVoucherAsync(journalId, "User error", null, CompanyId, "TestUser");

            Assert.NotNull(result);
            Assert.True(result.IsAutoGenerated);
            Assert.StartsWith("REV-0", result.VoucherNo);
            
            // Check Original
            var original = await db.Journals.AsNoTracking().Include(j => j.Lines).FirstAsync(j => j.Id == journalId);
            Assert.Equal(JournalStatus.Reversed, original.Status);
            
            // Check reversal
            var reversalJournal = await db.Journals.AsNoTracking().Include(j => j.Lines).FirstAsync(j => j.Id == result.Id);
            Assert.Equal(journalId, reversalJournal.ReversedJournalId);
            Assert.Equal(CompanyId, reversalJournal.CompanyId);
            
            var expectedNarration = $"Reversal of {original.VoucherNo}. Reason: User error";
            Assert.Equal(expectedNarration, reversalJournal.Narration);
            
            Assert.NotNull(reversalJournal.Lines);
            Assert.Equal(2, reversalJournal.Lines.Count);
            
            // Reversal lines should be inverted
            var origLine1 = original.Lines!.First();
            var revLine1 = reversalJournal.Lines.First(l => l.AccountId == origLine1.AccountId);
            Assert.Equal(origLine1.Credit, revLine1.Debit);
            Assert.Equal(origLine1.Debit, revLine1.Credit);
        }

        [Fact]
        public async Task ReverseVoucher_Twice_Should_Fail()
        {
            var ctx = CreateExecutionContext(CompanyId);
            int journalId = await CreatePostedJournalAsync();

            using (var db1 = GetDbContext(ctx))
            {
                var service1 = new VoucherService(db1, new DummySequenceService(), new DummyPeriodLockService());
                await service1.ReverseVoucherAsync(journalId, "First reason", null, CompanyId, "TestUser");
            }

            using (var db2 = GetDbContext(ctx))
            {
                var service2 = new VoucherService(db2, new DummySequenceService(), new DummyPeriodLockService());
                
                await Assert.ThrowsAsync<InvalidOperationException>(() => service2.ReverseVoucherAsync(journalId, "Second reason", null, CompanyId, "TestUser"));
            }
        }
        
        [Fact]
        public async Task ReverseVoucher_Concurrent_Should_Only_Allow_One()
        {
            var ctx = CreateExecutionContext(CompanyId);
            int journalId = await CreatePostedJournalAsync();

            var task1 = Task.Run(async () => {
                using var db = GetDbContext(ctx);
                var service = new VoucherService(db, new DummySequenceService(), new DummyPeriodLockService());
                return await service.ReverseVoucherAsync(journalId, "Race 1", null, CompanyId, "TestUser");
            });
            
            var task2 = Task.Run(async () => {
                using var db = GetDbContext(ctx);
                var service = new VoucherService(db, new DummySequenceService(), new DummyPeriodLockService());
                return await service.ReverseVoucherAsync(journalId, "Race 2", null, CompanyId, "TestUser");
            });
            
            var allTasks = Task.WhenAll(task1, task2);
            var exception = await Record.ExceptionAsync(() => allTasks);
            
            if (exception == null)
            {
                var j1 = await task1;
                var j2 = await task2;
                throw new Exception($"Both tasks succeeded! Task 1 returned: {j1.VoucherNo}, Task 2 returned: {j2.VoucherNo}");
            }
            
            Assert.NotNull(exception);
            
            // Check that exactly one reversal exists
            using var checkDb = GetDbContext(ctx);
            var reversalCount = await checkDb.Journals.CountAsync(j => j.ReversedJournalId == journalId);
            Assert.Equal(1, reversalCount);
            
            var original = await checkDb.Journals.FirstAsync(j => j.Id == journalId);
            Assert.Equal(JournalStatus.Reversed, original.Status);
            
            // The losing request fails because of the intended reversal uniqueness/concurrency mechanism
            // If it's a unique constraint violation, EF Core wraps it in a DbUpdateException
            if (exception is not Microsoft.EntityFrameworkCore.DbUpdateException && 
                exception is not InvalidOperationException)
            {
                throw new Exception($"Unexpected exception type: {exception.GetType().Name} - {exception.Message}\n{exception.InnerException?.Message}");
            }
            
            // Output exception for verification
            Console.WriteLine($"CONCURRENCY TEST RESULT: One request succeeded. The losing request failed with: {exception.GetType().Name} - {exception.InnerException?.Message ?? exception.Message}");

        }
        [Fact]
        public async Task PostgreSQL_Catalog_Should_Have_Unique_Constraint_For_ReversedJournalId()
        {
            var ctx = CreateExecutionContext(CompanyId);
            using var db = GetDbContext(ctx);

            var query = @"
        SELECT 
            i.relname AS index_name,
            a.attname AS column_name,
            ix.indisunique AS is_unique,
            pg_get_indexdef(i.oid) AS index_def
        FROM pg_class t
        JOIN pg_index ix ON t.oid = ix.indrelid
        JOIN pg_class i ON i.oid = ix.indexrelid
        JOIN pg_attribute a ON a.attrelid = t.oid AND a.attnum = ANY(ix.indkey)
        WHERE t.relkind = 'r' 
          AND t.relname = 'Journals' 
          AND a.attname = 'ReversedJournalId';";
            
            using var command = db.Database.GetDbConnection().CreateCommand();
            command.CommandText = query;
            await db.Database.OpenConnectionAsync();
            using var reader = await command.ExecuteReaderAsync();
            
            bool found = false;
            bool isUnique = false;
            string indexName = "";
            string indexDef = "";
            string allDefs = "";
            while (await reader.ReadAsync())
            {
                indexName = reader.GetString(0);
                isUnique = reader.GetBoolean(2);
                indexDef = reader.GetString(3);
                allDefs += $"[{indexName}, Unique: {isUnique}, Def: {indexDef}] ";
                found = true;
            }
            
            Assert.True(found, "Index on ReversedJournalId not found in PostgreSQL catalog");
            Assert.True(isUnique, $"Index {indexName} on ReversedJournalId is not UNIQUE");
            
            Console.WriteLine($"CATALOG EVIDENCE: Index {indexName}, Unique: {isUnique}, Def: {allDefs}");
        }
        [Fact]
        public async Task ReverseVoucher_ClosedPeriod_Should_Use_Current_Open_FY()
        {
            var ctx = CreateExecutionContext(CompanyId);
            int journalId = await CreatePostedJournalAsync();

            using (var db = GetDbContext(ctx))
            {
                // Close the original FY
                var origFy = await db.FinancialYears.FindAsync(FYId);
                Assert.NotNull(origFy);
                origFy!.IsClosed = true;
                origFy.IsCurrent = false;

                // Create a new current FY
                var newFy = new FinancialYear
                {
                    CompanyId = CompanyId,
                    YearName = "2027-2028",
                    StartDate = new DateTime(2027, 4, 1, 0, 0, 0, DateTimeKind.Utc),
                    EndDate = new DateTime(2028, 3, 31, 0, 0, 0, DateTimeKind.Utc),
                    IsCurrent = true,
                    IsClosed = false
                };
                db.FinancialYears.Add(newFy);
                await db.SaveChangesAsync();

                var service = new VoucherService(db, new DummySequenceService(), new DummyPeriodLockService());

                // Without providing ReversalDate, should throw
                await Assert.ThrowsAsync<InvalidOperationException>(() => service.ReverseVoucherAsync(journalId, "Closed reason", null, CompanyId, "TestUser"));

                // With providing ReversalDate, should succeed
                DateTime reversalDate = new DateTime(2027, 5, 1, 0, 0, 0, DateTimeKind.Utc);
                var result = await service.ReverseVoucherAsync(journalId, "Closed reason", reversalDate, CompanyId, "TestUser");

                Assert.NotNull(result);
                
                var reversalJournal = await db.Journals.AsNoTracking().FirstAsync(j => j.Id == result.Id);
                Assert.Equal(newFy.Id, reversalJournal.FinancialYearId);
                Assert.Equal(reversalDate, reversalJournal.VoucherDate);

                // Original FY must be preserved on original journal
                var original = await db.Journals.AsNoTracking().FirstAsync(j => j.Id == journalId);
                Assert.Equal(FYId, original.FinancialYearId);
            }
        }
        protected ApplicationDbContext GetInterceptedDbContext(IExecutionContext executionContext)
        {
            var options = new Microsoft.EntityFrameworkCore.DbContextOptionsBuilder<ApplicationDbContext>()
                .UseNpgsql(_connectionString)
                .AddInterceptors(new ThrowingInterceptor())
                .Options;

            return new ApplicationDbContext(options, executionContext);
        }

        [Fact]
        public async Task ReverseVoucher_AtomicRollback_Should_Not_Leave_Partial_State()
        {
            var ctx = CreateExecutionContext(CompanyId);
            int journalId = await CreatePostedJournalAsync();

            using (var db = GetInterceptedDbContext(ctx))
            {
                var service = new VoucherService(db, new DummySequenceService(), new DummyPeriodLockService());

                // Should throw the exception from interceptor
                var ex = await Assert.ThrowsAsync<InvalidOperationException>(() => service.ReverseVoucherAsync(journalId, "Controlled failure", null, CompanyId, "TestUser"));
                Assert.Equal("Controlled SaveChanges failure", ex.Message);
            }

            // Verify using clean context
            using (var db = GetDbContext(ctx))
            {
                var original = await db.Journals.AsNoTracking().FirstAsync(j => j.Id == journalId);
                // Status must be restored
                Assert.Equal(JournalStatus.Posted, original.Status);

                // No reversal journal must exist
                var reversalsCount = await db.Journals.CountAsync(j => j.ReversedJournalId == journalId);
                Assert.Equal(0, reversalsCount);
            }
        }

        [Fact]
        public async Task ReverseVoucher_Should_Reconcile_Accounting_Properly()
        {
            var ctx = CreateExecutionContext(CompanyId);
            
            // 1. Create the journal (and seed data)
            int journalId = await CreatePostedJournalAsync();

            using (var db = GetDbContext(ctx))
            {
                var trialBalanceService = new CheckBook.Infrastructure.Accounting.Services.TrialBalanceService(db);
                var profitAndLossService = new CheckBook.Infrastructure.Accounting.Services.ProfitAndLossService(trialBalanceService);
                var balanceSheetService = new CheckBook.Infrastructure.Accounting.Services.BalanceSheetService(trialBalanceService, profitAndLossService);

                // 2. Snapshot AFTER journal (BEFORE reversal)
                var tbBefore = await trialBalanceService.GetTrialBalanceAsync(CompanyId, FYId);
                var plBefore = await profitAndLossService.GetProfitAndLossAsync(CompanyId, FYId);
                var bsBefore = await balanceSheetService.GetBalanceSheetAsync(CompanyId, FYId);

                // Verify they are balanced before reversal
                Assert.Equal(tbBefore.Sum(t => t.ClosingDebit ?? 0), tbBefore.Sum(t => t.ClosingCredit ?? 0));
                Assert.Equal(bsBefore.TotalAssets, bsBefore.TotalLiabilities);

                // 3. Reverse the journal
                var voucherService = new VoucherService(db, new DummySequenceService(), new DummyPeriodLockService());
                await voucherService.ReverseVoucherAsync(journalId, "Reconciliation Test", null, CompanyId, "TestUser");

                // 4. Snapshot AFTER reversal
                var tbAfter = await trialBalanceService.GetTrialBalanceAsync(CompanyId, FYId);
                var plAfter = await profitAndLossService.GetProfitAndLossAsync(CompanyId, FYId);
                var bsAfter = await balanceSheetService.GetBalanceSheetAsync(CompanyId, FYId);

                // Verify they are balanced after reversal
                Assert.Equal(tbAfter.Sum(t => t.ClosingDebit ?? 0), tbAfter.Sum(t => t.ClosingCredit ?? 0));
                Assert.Equal(bsAfter.TotalAssets, bsAfter.TotalLiabilities);

                // 5. Verify the reversal correctly negated the journal's impact
                var cashTbBefore = tbBefore.FirstOrDefault(t => t.AccountId == CashAccountId);
                var salesTbBefore = tbBefore.FirstOrDefault(t => t.AccountId == SalesAccountId);

                var cashTbAfter = tbAfter.FirstOrDefault(t => t.AccountId == CashAccountId);
                var salesTbAfter = tbAfter.FirstOrDefault(t => t.AccountId == SalesAccountId);

                var cashDiff = (cashTbBefore?.ClosingDebit ?? 0) - (cashTbBefore?.ClosingCredit ?? 0) 
                             - ((cashTbAfter?.ClosingDebit ?? 0) - (cashTbAfter?.ClosingCredit ?? 0));
                Assert.Equal(100, cashDiff);

                var salesDiff = (salesTbBefore?.ClosingCredit ?? 0) - (salesTbBefore?.ClosingDebit ?? 0)
                              - ((salesTbAfter?.ClosingCredit ?? 0) - (salesTbAfter?.ClosingDebit ?? 0));
                Assert.Equal(100, salesDiff);
            }
        }

        [Fact]
        public async Task ReverseVoucher_CrossTenant_Should_Fail()
        {
            var ctx2 = CreateExecutionContext(99999);     // Company 2
            
            int journalId = await CreatePostedJournalAsync(); // Creates under Company 1

            using (var db = GetDbContext(ctx2))
            {
                var sequenceService = new DummySequenceService();
                var periodLockService = new DummyPeriodLockService();
                var voucherService = new VoucherService(db, sequenceService, periodLockService);

                var ex = await Assert.ThrowsAsync<System.Collections.Generic.KeyNotFoundException>(
                    () => voucherService.ReverseVoucherAsync(journalId, "Cross-tenant test", null, 99999, "Hacker")
                );

                Assert.Contains("not found", ex.Message.ToLower());
            }
        }

        [Fact]
        public async Task AmendVoucherAsync_Reverses_Old_And_Posts_Amended_Voucher_Atomically()
        {
            var ctx = CreateExecutionContext(CompanyId);
            int journalId = await CreatePostedJournalAsync();

            using var db = GetDbContext(ctx);
            var orig = await db.Journals.Include(j => j.Lines).FirstAsync(j => j.Id == journalId);
            var acc1 = orig.Lines!.First().AccountId;
            var acc2 = orig.Lines!.Last().AccountId;

            var service = new VoucherService(db, new DummySequenceService(), new DummyPeriodLockService());
            var amended = await service.AmendVoucherAsync(journalId, new VoucherCreateUpdateDto
            {
                CompanyId = CompanyId,
                FinancialYearId = orig.FinancialYearId,
                VoucherDate = orig.VoucherDate,
                VoucherType = orig.VoucherType,
                Narration = "Amended amount",
                Lines = new List<VoucherLineDto>
                {
                    new VoucherLineDto { AccountId = acc1, Debit = 750m, Credit = 0m },
                    new VoucherLineDto { AccountId = acc2, Debit = 0m, Credit = 750m }
                }
            }, CompanyId, "TestUser");

            Assert.Equal("Posted", amended.Status);
            Assert.NotEqual(journalId, amended.Id);
            Assert.Equal(750m, amended.Lines.Sum(l => l.Debit));

            var reloadedOrig = await db.Journals.AsNoTracking().FirstAsync(j => j.Id == journalId);
            Assert.Equal(JournalStatus.Reversed, reloadedOrig.Status);

            var reversal = await db.Journals.AsNoTracking().FirstOrDefaultAsync(j => j.ReversedJournalId == journalId);
            Assert.NotNull(reversal);
            Assert.Contains("Edited by user", reversal!.Narration);
        }
    }

    public class ThrowingInterceptor : Microsoft.EntityFrameworkCore.Diagnostics.SaveChangesInterceptor
    {
        public override Microsoft.EntityFrameworkCore.Diagnostics.InterceptionResult<int> SavingChanges(Microsoft.EntityFrameworkCore.Diagnostics.DbContextEventData eventData, Microsoft.EntityFrameworkCore.Diagnostics.InterceptionResult<int> result)
        {
            var entries = eventData.Context!.ChangeTracker.Entries().ToList();
            if (entries.Any(e => e.Entity is Journal j && j.IsReversal && e.State == EntityState.Added))
            {
                throw new InvalidOperationException("Controlled SaveChanges failure");
            }
            return base.SavingChanges(eventData, result);
        }
        
        public override System.Threading.Tasks.ValueTask<Microsoft.EntityFrameworkCore.Diagnostics.InterceptionResult<int>> SavingChangesAsync(Microsoft.EntityFrameworkCore.Diagnostics.DbContextEventData eventData, Microsoft.EntityFrameworkCore.Diagnostics.InterceptionResult<int> result, System.Threading.CancellationToken cancellationToken = default)
        {
            var entries = eventData.Context!.ChangeTracker.Entries().ToList();
            if (entries.Any(e => e.Entity is Journal j && j.IsReversal && e.State == EntityState.Added))
            {
                throw new InvalidOperationException("Controlled SaveChanges failure");
            }
            return base.SavingChangesAsync(eventData, result, cancellationToken);
        }
    }
}
