using CheckBook.Domain.Accounting;
using CheckBook.Domain.Common;
using CheckBook.Domain.Common.Exceptions;
using CheckBook.Domain.Masters;
using CheckBook.Infrastructure.Authentication;
using Microsoft.EntityFrameworkCore;
using System;
using System.Linq;
using System.Threading.Tasks;
using Xunit;

namespace CheckBook.Tests.Integration.Security
{
    [Trait("Category", "Integration")]
    [Trait("Category", "PostgreSQL")]
    public class AccountingSecurityTests : PostgreSQLIntegrationTestBase
    {
        private const int TenantA_CompanyId = 70001;
        private const int TenantB_CompanyId = 70002;
        private const int TenantA_FYId = 70001;
        private const int TenantB_FYId = 70002;
        private const int TenantA_AccountId = 70001;
        private const int TenantB_AccountId = 70002;

        private async Task SeedTenantDataAsync(int companyId, int fyId, int accountId)
        {
            var ctx = new ExecutionContextImpl();
            ctx.Initialize(companyId, 1, ActorType.User, "SeedUser", "SuperAdmin", true);
            using var db = GetDbContext(ctx);

            var companyExists = await db.Companies.IgnoreQueryFilters().AnyAsync(c => c.Id == companyId);
            if (companyExists) return;

            db.Companies.Add(new Company
            { CompanyCode = "T" + Guid.NewGuid().ToString("N").Substring(0, 6).ToUpper(),
                Id = companyId,
                CompanyName = $"Test Company {companyId}",
                OwnerName = "Test Owner",
                MobileNo = "0000000000",
                Email = $"test{companyId}@test.com",
                Address = "Test Address",
                GSTNo = "",
                StateCode = "24",
                IsActive = true
            });
            await db.SaveChangesAsync();

            db.FinancialYears.Add(new FinancialYear
            {
                Id = fyId,
                CompanyId = companyId,
                YearName = "2026-2027",
                StartDate = new DateTime(2026, 4, 1, 0, 0, 0, DateTimeKind.Utc),
                EndDate = new DateTime(2027, 3, 31, 0, 0, 0, DateTimeKind.Utc),
                IsCurrent = true,
                IsClosed = false
            });
            await db.SaveChangesAsync();

            db.Accounts.Add(new Account
            {
                Id = accountId,
                CompanyId = companyId,
                AccountCode = $"ACC-{companyId}",
                AccountName = $"Test Account {companyId}",
                AccountGroup = "Current Assets",
                Nature = AccountNature.Debit,
                IsSystem = false,
                IsActive = true,
                OpeningBalance = 0,
                OpeningBalanceType = "Dr"
            });
            await db.SaveChangesAsync();
        }

        private async Task CleanupTestDataAsync()
        {
            var ctx = new ExecutionContextImpl();
            ctx.Initialize(TenantA_CompanyId, 1, ActorType.User, "CleanupUser", "SuperAdmin", true);
            using var db = GetDbContext(ctx);

            await db.Database.ExecuteSqlRawAsync($"DELETE FROM \"JournalLines\" WHERE \"CompanyId\" IN ({TenantA_CompanyId}, {TenantB_CompanyId});");
            await db.Database.ExecuteSqlRawAsync($"DELETE FROM \"Journals\" WHERE \"CompanyId\" IN ({TenantA_CompanyId}, {TenantB_CompanyId});");
            await db.Database.ExecuteSqlRawAsync($"DELETE FROM \"AuditLogs\" WHERE \"CompanyId\" IN ({TenantA_CompanyId}, {TenantB_CompanyId});");
            await db.Database.ExecuteSqlRawAsync($"DELETE FROM \"Accounts\" WHERE \"CompanyId\" IN ({TenantA_CompanyId}, {TenantB_CompanyId});");
            await db.Database.ExecuteSqlRawAsync($"DELETE FROM \"FinancialYears\" WHERE \"CompanyId\" IN ({TenantA_CompanyId}, {TenantB_CompanyId});");
            await db.Database.ExecuteSqlRawAsync($"DELETE FROM \"Companies\" WHERE \"Id\" IN ({TenantA_CompanyId}, {TenantB_CompanyId});");
        }

        [Fact]
        public async Task ApplicationLayer_CrossTenant_JournalLine_Rejects_Via_TenantInvariant()
        {
            await CleanupTestDataAsync();
            try
            {
                await SeedTenantDataAsync(TenantA_CompanyId, TenantA_FYId, TenantA_AccountId);
                await SeedTenantDataAsync(TenantB_CompanyId, TenantB_FYId, TenantB_AccountId);

                var ctxA = CreateExecutionContext(TenantA_CompanyId);
                using var db = GetDbContext(ctxA);

                var account = new Account { CompanyId = TenantB_CompanyId, AccountCode = "SEC-001", AccountName = "Test", AccountGroup = "Test", Nature = AccountNature.Debit, IsActive = true }; 
                db.Accounts.Add(account);

                var ex = await Assert.ThrowsAsync<TenantContextViolationException>(
                    () => db.SaveChangesAsync());
                Assert.Contains("Cross-tenant save attempt detected", ex.Message);
            }
            finally
            {
                await CleanupTestDataAsync();
            }
        }

        [Fact]
        public async Task DatabaseLayer_CompositeFK_Prevents_JournalLine_Referencing_OtherTenant_Account()
        {
            await CleanupTestDataAsync();
            try
            {
                await SeedTenantDataAsync(TenantA_CompanyId, TenantA_FYId, TenantA_AccountId);
                await SeedTenantDataAsync(TenantB_CompanyId, TenantB_FYId, TenantB_AccountId);

                var ctxA = CreateExecutionContext(TenantA_CompanyId);
                using var db = GetDbContext(ctxA);

                var journal = new Journal
                {
                    CompanyId = TenantA_CompanyId,
                    FinancialYearId = TenantA_FYId,
                    VoucherDate = new DateTime(2026, 6, 15, 0, 0, 0, DateTimeKind.Utc),
                    VoucherType = "Journal",
                    VoucherNo = "SEC-TEST-002",
                    Narration = "DB FK security test"
                };
                db.Journals.Add(journal);
                await db.SaveChangesAsync();

                var line = new JournalLine
                {
                    CompanyId = TenantA_CompanyId,
                    JournalId = journal.Id,
                    AccountId = TenantB_AccountId,
                    Debit = 500,
                    Credit = 0,
                    Remarks = "Attempt to reference cross-tenant account"
                };
                var balancingLine = new JournalLine
                {
                    CompanyId = TenantA_CompanyId,
                    JournalId = journal.Id,
                    AccountId = TenantA_AccountId,
                    Debit = 0,
                    Credit = 500,
                    Remarks = "Balancing same-tenant line so DB composite FK is tested"
                };
                db.JournalLines.AddRange(line, balancingLine);

                await Assert.ThrowsAsync<DbUpdateException>(() => db.SaveChangesAsync());
            }
            finally
            {
                await CleanupTestDataAsync();
            }
        }

        [Fact]
        public async Task TransactionRollback_FailedCrossTenant_NoPartialJournalPersisted()
        {
            await CleanupTestDataAsync();
            try
            {
                await SeedTenantDataAsync(TenantA_CompanyId, TenantA_FYId, TenantA_AccountId);
                await SeedTenantDataAsync(TenantB_CompanyId, TenantB_FYId, TenantB_AccountId);

                var ctxA = CreateExecutionContext(TenantA_CompanyId);

                using (var db = GetDbContext(ctxA))
                {
                    var journal = new Journal
                    {
                        CompanyId = TenantA_CompanyId,
                        FinancialYearId = TenantA_FYId,
                        VoucherDate = new DateTime(2026, 6, 15, 0, 0, 0, DateTimeKind.Utc),
                        VoucherType = "Journal",
                        VoucherNo = "SEC-TEST-003-ROLLBACK",
                        Narration = "Rollback test",
                        Lines = new System.Collections.Generic.List<JournalLine>
                        {
                            new JournalLine
                            {
                                CompanyId = TenantA_CompanyId,
                                AccountId = TenantA_AccountId,
                                Debit = 100,
                                Credit = 0,
                                Remarks = "Valid debit"
                            },
                            new JournalLine
                            {
                                CompanyId = TenantB_CompanyId,
                                AccountId = TenantB_AccountId,
                                Debit = 0,
                                Credit = 100,
                                Remarks = "Cross-tenant credit"
                            }
                        }
                    };

                    db.Journals.Add(journal);

                    await Assert.ThrowsAsync<DbUpdateException>(() => db.SaveChangesAsync());
                }

                using (var verifyDb = GetDbContext(ctxA))
                {
                    var orphanJournal = await verifyDb.Journals.IgnoreQueryFilters()
                        .FirstOrDefaultAsync(j => j.VoucherNo == "SEC-TEST-003-ROLLBACK");
                    Assert.Null(orphanJournal);

                    var orphanLines = await verifyDb.JournalLines.IgnoreQueryFilters()
                        .Where(jl => jl.Remarks == "Valid debit" || jl.Remarks == "Cross-tenant credit")
                        .ToListAsync();
                    Assert.Empty(orphanLines);

                    var orphanAudit = await verifyDb.AuditLogs.IgnoreQueryFilters()
                        .Where(a => a.Action.Contains("SEC-TEST-003-ROLLBACK"))
                        .ToListAsync();
                    Assert.Empty(orphanAudit);
                }

                var ctxB = CreateExecutionContext(TenantB_CompanyId);
                using (var verifyDbB = GetDbContext(ctxB))
                {
                    var tenantBAccount = await verifyDbB.Accounts
                        .FirstOrDefaultAsync(a => a.Id == TenantB_AccountId);
                    Assert.NotNull(tenantBAccount);
                    Assert.Equal(TenantB_CompanyId, tenantBAccount!.CompanyId);
                    Assert.Equal(0m, tenantBAccount.OpeningBalance);
                }
            }
            finally
            {
                await CleanupTestDataAsync();
            }
        }

        [Fact]
        public async Task QueryFilter_TenantA_SeesOnly_OwnAccounts()
        {
            await CleanupTestDataAsync();
            try
            {
                await SeedTenantDataAsync(TenantA_CompanyId, TenantA_FYId, TenantA_AccountId);
                await SeedTenantDataAsync(TenantB_CompanyId, TenantB_FYId, TenantB_AccountId);

                var ctxA = CreateExecutionContext(TenantA_CompanyId);
                using (var db = GetDbContext(ctxA))
                {
                    var accounts = await db.Accounts.ToListAsync();
                    Assert.Contains(accounts, a => a.Id == TenantA_AccountId);
                    Assert.DoesNotContain(accounts, a => a.Id == TenantB_AccountId);
                    Assert.All(accounts, a => Assert.Equal(TenantA_CompanyId, a.CompanyId));
                }

                var ctxB = CreateExecutionContext(TenantB_CompanyId);
                using (var db = GetDbContext(ctxB))
                {
                    var accounts = await db.Accounts.ToListAsync();
                    Assert.Contains(accounts, a => a.Id == TenantB_AccountId);
                    Assert.DoesNotContain(accounts, a => a.Id == TenantA_AccountId);
                    Assert.All(accounts, a => Assert.Equal(TenantB_CompanyId, a.CompanyId));
                }
            }
            finally
            {
                await CleanupTestDataAsync();
            }
        }

        [Fact]
        public async Task IgnoreQueryFilters_ExposesBothTenants_ProvingFilterIsReal()
        {
            await CleanupTestDataAsync();
            try
            {
                await SeedTenantDataAsync(TenantA_CompanyId, TenantA_FYId, TenantA_AccountId);
                await SeedTenantDataAsync(TenantB_CompanyId, TenantB_FYId, TenantB_AccountId);

                var ctxA = CreateExecutionContext(TenantA_CompanyId);
                using var db = GetDbContext(ctxA);

                var filteredCount = await db.Accounts
                    .Where(a => a.Id == TenantA_AccountId || a.Id == TenantB_AccountId)
                    .CountAsync();

                var unfilteredCount = await db.Accounts.IgnoreQueryFilters()
                    .Where(a => a.Id == TenantA_AccountId || a.Id == TenantB_AccountId)
                    .CountAsync();

                Assert.Equal(1, filteredCount);
                Assert.Equal(2, unfilteredCount);
            }
            finally
            {
                await CleanupTestDataAsync();
            }
        }

        [Fact]
        public async Task QueryFilter_Journals_TenantIsolation()
        {
            await CleanupTestDataAsync();
            try
            {
                await SeedTenantDataAsync(TenantA_CompanyId, TenantA_FYId, TenantA_AccountId);
                await SeedTenantDataAsync(TenantB_CompanyId, TenantB_FYId, TenantB_AccountId);

                var ctxA = CreateExecutionContext(TenantA_CompanyId);
                using (var db = GetDbContext(ctxA))
                {
                    db.Journals.Add(new Journal
                    {
                        CompanyId = TenantA_CompanyId,
                        FinancialYearId = TenantA_FYId,
                        VoucherDate = new DateTime(2026, 6, 15, 0, 0, 0, DateTimeKind.Utc),
                        VoucherType = "Journal",
                        VoucherNo = "SEC-TEST-QF-A",
                        Narration = "Tenant A journal for QF test"
                    });
                    await db.SaveChangesAsync();
                }

                var ctxB = CreateExecutionContext(TenantB_CompanyId);
                using (var db = GetDbContext(ctxB))
                {
                    db.Journals.Add(new Journal
                    {
                        CompanyId = TenantB_CompanyId,
                        FinancialYearId = TenantB_FYId,
                        VoucherDate = new DateTime(2026, 6, 15, 0, 0, 0, DateTimeKind.Utc),
                        VoucherType = "Journal",
                        VoucherNo = "SEC-TEST-QF-B",
                        Narration = "Tenant B journal for QF test"
                    });
                    await db.SaveChangesAsync();
                }

                using (var db = GetDbContext(ctxA))
                {
                    var journals = await db.Journals
                        .Where(j => j.VoucherNo == "SEC-TEST-QF-A" || j.VoucherNo == "SEC-TEST-QF-B")
                        .ToListAsync();
                    Assert.Single(journals);
                    Assert.Equal("SEC-TEST-QF-A", journals[0].VoucherNo);
                }

                using (var db = GetDbContext(ctxB))
                {
                    var journals = await db.Journals
                        .Where(j => j.VoucherNo == "SEC-TEST-QF-A" || j.VoucherNo == "SEC-TEST-QF-B")
                        .ToListAsync();
                    Assert.Single(journals);
                    Assert.Equal("SEC-TEST-QF-B", journals[0].VoucherNo);
                }
            }
            finally
            {
                await CleanupTestDataAsync();
            }
        }

        [Fact]
        public async Task MissingTenantContext_Rejects_AccountSave()
        {
            var ctx = CreateUninitializedContext();
            using var db = GetDbContext(ctx);

            var account = new Account
            {
                CompanyId = TenantA_CompanyId,
                AccountCode = "NO-CTX",
                AccountName = "No Context Account",
                AccountGroup = "Test",
                Nature = AccountNature.Debit,
                IsActive = true
            };
            db.Accounts.Add(account);

            await Assert.ThrowsAsync<TenantContextViolationException>(() => db.SaveChangesAsync()); } } }





