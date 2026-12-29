using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using CheckBook.Domain.Accounting;
using CheckBook.Domain.Masters;
using CheckBook.Domain.Sales;
using CheckBook.Infrastructure.Accounting.Services;
using Xunit;

namespace CheckBook.Tests.Integration.PostgreSQL
{
    [Trait("Category", "Integration")]
    [Trait("Category", "PostgreSQL")]
    public class PhaseBAccountingReportsTests : PostgreSQLIntegrationTestBase
    {
        private async Task<(int companyId, int fyId, int cashAccId, int custAccId, int salesAccId)> SeedLedgerFixtureAsync(
            int companyId,
            string city = "Rajkot")
        {
            var ctx = CreateExecutionContext(companyId);
            using var db = GetDbContext(ctx);

            var company = await db.Companies.FindAsync(companyId);
            if (company == null)
            {
                company = new Company
                {
                    Id = companyId,
                    CompanyName = $"PhaseB Co {companyId}",
                    CompanyCode = $"PB{companyId}",
                    IsActive = true
                };
                db.Companies.Add(company);
                await db.SaveChangesAsync();
            }

            var fy = new FinancialYear
            {
                CompanyId = companyId,
                YearName = $"2026-27-{Guid.NewGuid().ToString()[..6]}",
                StartDate = new DateTime(2026, 4, 1, 0, 0, 0, DateTimeKind.Utc),
                EndDate = new DateTime(2027, 3, 31, 0, 0, 0, DateTimeKind.Utc),
                IsCurrent = true,
                IsClosed = false
            };
            db.FinancialYears.Add(fy);

            var cashAcc = new Account
            {
                CompanyId = companyId,
                AccountCode = $"CASH-{Guid.NewGuid().ToString()[..6]}",
                AccountName = "Cash in Hand",
                AccountGroup = "Cash-in-hand",
                IsActive = true
            };
            var custAcc = new Account
            {
                CompanyId = companyId,
                AccountCode = $"CUST-{Guid.NewGuid().ToString()[..6]}",
                AccountName = "Patel Agro",
                AccountGroup = "Sundry Debtors",
                IsActive = true
            };
            var salesAcc = new Account
            {
                CompanyId = companyId,
                AccountCode = $"INC-{Guid.NewGuid().ToString()[..6]}",
                AccountName = "Sales Account",
                AccountGroup = "Direct Incomes",
                IsActive = true
            };
            db.Accounts.AddRange(cashAcc, custAcc, salesAcc);
            await db.SaveChangesAsync();

            db.Parties.Add(new Party
            {
                CompanyId = companyId,
                AccountId = custAcc.Id,
                PartyName = "Patel Agro",
                PartyType = "Customer",
                City = city,
                IsActive = true
            });

            // 1. Prior-period posted journal (Opening for period >= 2026-11-01): Dr Patel Agro 1000, Cr Sales 1000
            db.Journals.Add(new Journal
            {
                CompanyId = companyId,
                FinancialYearId = fy.Id,
                VoucherDate = new DateTime(2026, 10, 15, 0, 0, 0, DateTimeKind.Utc),
                VoucherType = "Sales",
                VoucherNo = $"S-OP-{Guid.NewGuid().ToString()[..5]}",
                Narration = "Opening sale",
                Status = JournalStatus.Posted,
                Lines = new List<JournalLine>
                {
                    new() { AccountId = custAcc.Id, Debit = 1000m, Credit = 0m },
                    new() { AccountId = salesAcc.Id, Debit = 0m, Credit = 1000m }
                }
            });

            // 2. Period posted journal: Receipt Dr Cash 400, Cr Patel Agro 400
            db.Journals.Add(new Journal
            {
                CompanyId = companyId,
                FinancialYearId = fy.Id,
                VoucherDate = new DateTime(2026, 11, 10, 0, 0, 0, DateTimeKind.Utc),
                VoucherType = "Receipt",
                VoucherNo = $"R-PR-{Guid.NewGuid().ToString()[..5]}",
                Narration = "Part payment",
                Status = JournalStatus.Posted,
                Lines = new List<JournalLine>
                {
                    new() { AccountId = cashAcc.Id, Debit = 400m, Credit = 0m },
                    new() { AccountId = custAcc.Id, Debit = 0m, Credit = 400m }
                }
            });

            // 3. Draft journal (must be excluded from all Phase B reports)
            db.Journals.Add(new Journal
            {
                CompanyId = companyId,
                FinancialYearId = fy.Id,
                VoucherDate = new DateTime(2026, 11, 12, 0, 0, 0, DateTimeKind.Utc),
                VoucherType = "Receipt",
                VoucherNo = $"R-DR-{Guid.NewGuid().ToString()[..5]}",
                Narration = "Unposted draft",
                Status = JournalStatus.Draft,
                Lines = new List<JournalLine>
                {
                    new() { AccountId = cashAcc.Id, Debit = 999m, Credit = 0m },
                    new() { AccountId = custAcc.Id, Debit = 0m, Credit = 999m }
                }
            });

            await db.SaveChangesAsync();
            return (companyId, fy.Id, cashAcc.Id, custAcc.Id, salesAcc.Id);
        }

        [Fact]
        public async Task LedgerList_And_DrillDown_Compute_Accurate_Opening_Closing_And_Exclude_Drafts()
        {
            int tenantId = Random.Shared.Next(200000, 500000);
            int otherTenantId = tenantId + 1;
            var (_, _, cashAccId, custAccId, _) = await SeedLedgerFixtureAsync(tenantId, "Gondal");

            var ctx = CreateExecutionContext(tenantId);
            using var db = GetDbContext(ctx);
            var svc = new PhaseBAccountingReportService(db);

            var from = new DateTime(2026, 11, 1, 0, 0, 0, DateTimeKind.Utc);
            var to = new DateTime(2026, 11, 30, 0, 0, 0, DateTimeKind.Utc);

            var list = await svc.GetLedgerListAsync(tenantId, from, to, null, "Gondal");
            var custRow = Assert.Single(list);
            Assert.Equal(custAccId, custRow.AccountId);
            Assert.Equal("Gondal", custRow.City);
            Assert.Equal(1000m, custRow.OpeningBalance);
            Assert.Equal("DB", custRow.OpeningType);
            Assert.Equal(0m, custRow.PeriodDebit);
            Assert.Equal(400m, custRow.PeriodCredit);
            Assert.Equal(600m, custRow.ClosingBalance);
            Assert.Equal("DB", custRow.ClosingType);

            var stmt = await svc.GetAccountLedgerAsync(tenantId, custAccId, from, to);
            Assert.NotNull(stmt);
            Assert.Equal(1000m, stmt!.OpeningBalance);
            Assert.Equal(600m, stmt.ClosingBalance);
            Assert.Single(stmt.Transactions);
            Assert.Equal("Cash in Hand", stmt.Transactions[0].Particulars);
            Assert.Equal(600m, stmt.Transactions[0].RunningBalance);
            Assert.Equal("DB", stmt.Transactions[0].RunningType);

            // Tenant isolation check: different tenant cannot read tenantId's account
            var otherCtx = CreateExecutionContext(otherTenantId);
            using var otherDb = GetDbContext(otherCtx);
            var otherSvc = new PhaseBAccountingReportService(otherDb);
            var crossTenant = await otherSvc.GetAccountLedgerAsync(otherTenantId, cashAccId, from, to);
            Assert.Null(crossTenant);
        }

        [Fact]
        public async Task FinancialStatements_And_DayBook_Return_Balanced_BS_And_Posted_Vouchers()
        {
            int tenantId = Random.Shared.Next(500001, 900000);
            await SeedLedgerFixtureAsync(tenantId, "Jamnagar");

            var ctx = CreateExecutionContext(tenantId);
            using var db = GetDbContext(ctx);
            var svc = new PhaseBAccountingReportService(db);

            var fs = await svc.GetFinancialStatementsAsync(tenantId, null, null);
            Assert.Equal(1000m, fs.TradingAndPnl.GrossProfit);
            Assert.Equal(1000m, fs.TradingAndPnl.NetProfit);
            Assert.Equal(100m, fs.TradingAndPnl.NetProfitPercent);
            Assert.True(fs.BalanceSheet.IsBalanced);
            Assert.Equal(1000m, fs.BalanceSheet.TotalAssets);
            Assert.Equal(1000m, fs.BalanceSheet.TotalLiabilities);

            var dayBook = await svc.GetDayBookAsync(
                tenantId,
                new DateTime(2026, 11, 1, 0, 0, 0, DateTimeKind.Utc),
                new DateTime(2026, 11, 30, 0, 0, 0, DateTimeKind.Utc),
                "Receipt");

            var entry = Assert.Single(dayBook);
            Assert.Equal("Receipt", entry.VoucherType);
            Assert.Equal("Patel Agro", entry.AccountName);
            Assert.Equal(400m, entry.Credit);
            Assert.Equal(0m, entry.Debit);
            Assert.Equal(400m, entry.Amount);
        }
    }
}
