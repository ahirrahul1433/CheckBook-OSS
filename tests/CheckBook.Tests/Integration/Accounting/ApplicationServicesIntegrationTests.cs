using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using CheckBook.Application.Accounting.DTOs;
using CheckBook.Domain.Accounting;
using CheckBook.Domain.Common;
using CheckBook.Domain.Masters;
using CheckBook.Infrastructure.Accounting.Services;
using CheckBook.Infrastructure.Common.Services;
using CheckBook.Infrastructure.Persistence;
using CheckBook.Infrastructure.Persistence.Services;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace CheckBook.Tests.Integration.Accounting
{
    [Trait("Category", "Integration")]
    public class ApplicationServicesIntegrationTests : PostgreSQLIntegrationTestBase
    {
        private async Task<(int companyId, int fyId, int cashAccId, int salesAccId, int expAccId)> SeedCompanyAndFyAsync(ApplicationDbContext db)
        {
            var suffix = Guid.NewGuid().ToString("N")[..6].ToUpper();
            var company = new Company
            {
                CompanyCode = $"IT{suffix}",
                CompanyName = $"Integration Co {suffix}",
                StateCode = "24",
                IsActive = true
            };
            db.Companies.Add(company);
            await db.SaveChangesAsync();

            var fy = new FinancialYear
            {
                CompanyId = company.Id,
                YearName = $"26-27-{suffix}",
                StartDate = new DateTime(2026, 4, 1, 0, 0, 0, DateTimeKind.Utc),
                EndDate = new DateTime(2027, 3, 31, 0, 0, 0, DateTimeKind.Utc),
                IsCurrent = true,
                IsClosed = false
            };
            db.FinancialYears.Add(fy);

            var cash = new Account { CompanyId = company.Id, AccountCode = $"CSH{suffix}", AccountName = "Cash", AccountGroup = "Assets", Nature = AccountNature.Debit };
            var sales = new Account { CompanyId = company.Id, AccountCode = $"SLS{suffix}", AccountName = "Sales", AccountGroup = "Direct Incomes", Nature = AccountNature.Credit };
            var exp = new Account { CompanyId = company.Id, AccountCode = $"EXP{suffix}", AccountName = "Rent", AccountGroup = "Indirect Expenses", Nature = AccountNature.Debit };
            var cap = new Account { CompanyId = company.Id, AccountCode = $"EQT001", AccountName = "Capital", AccountGroup = "Equity", Nature = AccountNature.Credit };

            db.Accounts.AddRange(cash, sales, exp, cap);
            await db.SaveChangesAsync();

            return (company.Id, fy.Id, cash.Id, sales.Id, exp.Id);
        }

        [Fact]
        public async Task PeriodLock_Prevents_Voucher_Creation_In_Locked_Period()
        {
            var superCtx = CreateExecutionContext(1, role: Roles.SuperAdmin);
            int companyId, fyId, cashId, salesId;
            DateTime fyStart;

            using (var db = GetDbContext(superCtx))
            {
                (companyId, fyId, cashId, salesId, _) = await SeedCompanyAndFyAsync(db);
                var fy = await db.FinancialYears.FirstAsync(f => f.Id == fyId);
                fyStart = fy.StartDate;
                fy.LastLockedDate = fyStart.AddDays(10);
                await db.SaveChangesAsync();
            }

            var tenantCtx = CreateExecutionContext(companyId);
            using (var db = GetDbContext(tenantCtx))
            {
                var voucherService = new VoucherService(db, new SequenceService(db), new PeriodLockService(db));

                await Assert.ThrowsAsync<InvalidOperationException>(() => voucherService.CreateVoucherAsync(new VoucherCreateUpdateDto
                {
                    CompanyId = companyId,
                    FinancialYearId = fyId,
                    VoucherDate = fyStart.AddDays(5),
                    VoucherType = "Journal",
                    Narration = "Locked period attempt",
                    Lines = new List<VoucherLineDto>
                    {
                        new() { AccountId = cashId, Debit = 100m },
                        new() { AccountId = salesId, Credit = 100m }
                    }
                }, "tester"));

                var unlocked = await voucherService.CreateVoucherAsync(new VoucherCreateUpdateDto
                {
                    CompanyId = companyId,
                    FinancialYearId = fyId,
                    VoucherDate = fyStart.AddDays(15),
                    VoucherType = "Journal",
                    Narration = "Unlocked period",
                    Lines = new List<VoucherLineDto>
                    {
                        new() { AccountId = cashId, Debit = 100m },
                        new() { AccountId = salesId, Credit = 100m }
                    }
                }, "tester");
                Assert.True(unlocked.Id > 0);
            }
        }

        [Fact]
        public async Task Financial_Year_Boundary_Test()
        {
            var superCtx = CreateExecutionContext(1, role: Roles.SuperAdmin);
            int companyId, fyId, cashId, salesId;
            DateTime fyStart, fyEnd;

            using (var db = GetDbContext(superCtx))
            {
                (companyId, fyId, cashId, salesId, _) = await SeedCompanyAndFyAsync(db);
                var fy = await db.FinancialYears.FirstAsync(f => f.Id == fyId);
                fyStart = fy.StartDate;
                fyEnd = fy.EndDate;
            }

            var tenantCtx = CreateExecutionContext(companyId);
            using (var db = GetDbContext(tenantCtx))
            {
                var voucherService = new VoucherService(db, new SequenceService(db), new PeriodLockService(db));

                await Assert.ThrowsAsync<ArgumentException>(() => voucherService.CreateVoucherAsync(new VoucherCreateUpdateDto
                {
                    CompanyId = companyId,
                    FinancialYearId = fyId,
                    VoucherDate = fyStart.AddDays(-1),
                    VoucherType = "Journal",
                    Lines = new List<VoucherLineDto>
                    {
                        new() { AccountId = cashId, Debit = 50m },
                        new() { AccountId = salesId, Credit = 50m }
                    }
                }, "tester"));

                await Assert.ThrowsAsync<ArgumentException>(() => voucherService.CreateVoucherAsync(new VoucherCreateUpdateDto
                {
                    CompanyId = companyId,
                    FinancialYearId = fyId,
                    VoucherDate = fyEnd.AddDays(1),
                    VoucherType = "Journal",
                    Lines = new List<VoucherLineDto>
                    {
                        new() { AccountId = cashId, Debit = 50m },
                        new() { AccountId = salesId, Credit = 50m }
                    }
                }, "tester"));
            }
        }

        [Fact]
        public async Task Concurrent_Document_Number_Generation_Test()
        {
            var superCtx = CreateExecutionContext(1, role: Roles.SuperAdmin);
            int companyId, fyId;
            string fyName;

            using (var db = GetDbContext(superCtx))
            {
                (companyId, fyId, _, _, _) = await SeedCompanyAndFyAsync(db);
                var fy = await db.FinancialYears.FirstAsync(f => f.Id == fyId);
                fyName = fy.YearName;
            }

            var tasks = Enumerable.Range(0, 5).Select(_ => Task.Run(async () =>
            {
                var ctx = CreateExecutionContext(companyId);
                using var db = GetDbContext(ctx);
                var seq = new SequenceService(db);
                return await seq.GetNextDocumentNumberAsync(companyId, fyId, DocumentTypes.Journal, fyName);
            }));

            var numbers = await Task.WhenAll(tasks);
            Assert.Equal(5, numbers.Distinct().Count());
        }

        [Fact]
        public async Task Deterministic_Reconciliation_Test()
        {
            var superCtx = CreateExecutionContext(1, role: Roles.SuperAdmin);
            int companyId, fyId, cashId, salesId, expId;
            DateTime fyStart;

            using (var db = GetDbContext(superCtx))
            {
                (companyId, fyId, cashId, salesId, expId) = await SeedCompanyAndFyAsync(db);
                var fy = await db.FinancialYears.FirstAsync(f => f.Id == fyId);
                fyStart = fy.StartDate;
            }

            var tenantCtx = CreateExecutionContext(companyId);
            using (var db = GetDbContext(tenantCtx))
            {
                var voucherService = new VoucherService(db, new SequenceService(db), new PeriodLockService(db));
                var v1 = await voucherService.CreateVoucherAsync(new VoucherCreateUpdateDto
                {
                    CompanyId = companyId,
                    FinancialYearId = fyId,
                    VoucherDate = fyStart.AddDays(1),
                    VoucherType = "Receipt",
                    Narration = "Cash sale",
                    Lines = new List<VoucherLineDto>
                    {
                        new() { AccountId = cashId, Debit = 1000m },
                        new() { AccountId = salesId, Credit = 1000m }
                    }
                }, "tester");
                await voucherService.PostVoucherAsync(v1.Id, companyId, "tester");

                var v2 = await voucherService.CreateVoucherAsync(new VoucherCreateUpdateDto
                {
                    CompanyId = companyId,
                    FinancialYearId = fyId,
                    VoucherDate = fyStart.AddDays(2),
                    VoucherType = "Payment",
                    Narration = "Rent paid",
                    Lines = new List<VoucherLineDto>
                    {
                        new() { AccountId = expId, Debit = 300m },
                        new() { AccountId = cashId, Credit = 300m }
                    }
                }, "tester");
                await voucherService.PostVoucherAsync(v2.Id, companyId, "tester");

                var tbService = new TrialBalanceService(db);
                var plService = new ProfitAndLossService(tbService);
                var bsService = new BalanceSheetService(tbService, plService);

                var tb = await tbService.GetTrialBalanceAsync(companyId, fyId);
                var pl = await plService.GetProfitAndLossAsync(companyId, fyId);
                var bs = await bsService.GetBalanceSheetAsync(companyId, fyId);

                Assert.Equal(tb.Sum(t => t.ClosingDebit ?? 0m), tb.Sum(t => t.ClosingCredit ?? 0m));
                Assert.Equal(700m, pl.NetProfit);
                Assert.Equal(bs.TotalAssets, bs.TotalLiabilities);
            }
        }
    }
}
