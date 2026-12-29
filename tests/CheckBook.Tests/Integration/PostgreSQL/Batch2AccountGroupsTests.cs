using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using CheckBook.Application.Accounting.DTOs;
using CheckBook.Application.Masters.DTOs;
using CheckBook.Domain.Accounting;
using CheckBook.Domain.Common.Exceptions;
using CheckBook.Domain.Masters;
using CheckBook.Domain.Common;
using CheckBook.Infrastructure.Accounting.Services;
using CheckBook.Infrastructure.Masters.Services;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace CheckBook.Tests.Integration.PostgreSQL
{
    [Trait("Category", "Integration")]
    [Trait("Category", "PostgreSQL")]
    public class Batch2AccountGroupsTests : PostgreSQLIntegrationTestBase
    {
        [Fact]
        public async Task CreateCompany_ProprietorshipVsPartnership_Seeds17Or19Groups_WithNoAutoReseedOnDelete()
        {
            var unique = GenerateUniqueCompanyId();
            var ctx = CreateExecutionContext(0, role: Roles.SuperAdmin);
            using var db = GetDbContext(ctx);
            var companySvc = new CompanyService(db);

            // 1. Proprietorship gets exact 17 Main Account Groups (no Partnership-only groups)
            int propId = await companySvc.CreateCompanyAsync(new CompanyCreateDto
            {
                CompanyName = $"Prop Co {unique}",
                CompanyCode = $"PR{unique}",
                City = "Rajkot",
                StateCode = "24",
                BusinessType = CompanyBusinessTypes.Proprietorship
            });

            var propEntity = await companySvc.GetCompanyAsync(propId);
            Assert.NotNull(propEntity);
            Assert.Equal(CompanyBusinessTypes.Proprietorship, propEntity!.BusinessType);

            var accSvc = new AccountService(db);
            var propGroups = (await accSvc.GetAccountGroupsAsync(propId)).ToList();
            Assert.Equal(17, propGroups.Count);
            Assert.DoesNotContain(propGroups, g => g.GroupName == "Partner Drawings");
            Assert.DoesNotContain(propGroups, g => g.GroupName == "Partner Remuneration");

            // Deleting an unused seeded group must NOT auto-reseed on subsequent fetch
            var targetToDelete = propGroups.First(g => g.GroupName == "Stock-in-hand");
            await accSvc.DeleteAccountGroupAsync(targetToDelete.Id, propId);

            var afterDelete = (await accSvc.GetAccountGroupsAsync(propId)).ToList();
            Assert.Equal(16, afterDelete.Count);
            Assert.DoesNotContain(afterDelete, g => g.GroupName == "Stock-in-hand");

            // 2. Partnership gets 19 groups (17 Main + Partner Drawings + Partner Remuneration)
            int partId = await companySvc.CreateCompanyAsync(new CompanyCreateDto
            {
                CompanyName = $"Partner Co {unique}",
                CompanyCode = $"PT{unique}",
                City = "Rajkot",
                StateCode = "24",
                BusinessType = CompanyBusinessTypes.Partnership
            });

            var partEntity = await companySvc.GetCompanyAsync(partId);
            Assert.NotNull(partEntity);
            Assert.Equal(CompanyBusinessTypes.Partnership, partEntity!.BusinessType);

            var partGroups = (await accSvc.GetAccountGroupsAsync(partId)).ToList();
            Assert.Equal(19, partGroups.Count);
            Assert.Contains(partGroups, g => g.GroupName == "Partner Drawings");
            Assert.Contains(partGroups, g => g.GroupName == "Partner Remuneration");

            // 3. Updating existing Proprietorship to LLP adds missing 2 Partnership groups ONLY (doesn't resurrect deleted Stock-in-hand)
            await companySvc.UpdateCompanyAsync(propId, new CompanyCreateDto
            {
                CompanyName = propEntity.CompanyName,
                CompanyCode = propEntity.CompanyCode,
                City = "Rajkot",
                StateCode = "24",
                BusinessType = CompanyBusinessTypes.LLP
            });

            var upgradedGroups = (await accSvc.GetAccountGroupsAsync(propId)).ToList();
            Assert.Equal(18, upgradedGroups.Count); // 16 remaining + 2 partnership
            Assert.Contains(upgradedGroups, g => g.GroupName == "Partner Drawings");
            Assert.Contains(upgradedGroups, g => g.GroupName == "Partner Remuneration");
            Assert.DoesNotContain(upgradedGroups, g => g.GroupName == "Stock-in-hand");
        }

        [Fact]
        public async Task AccountGroupInUse_BlocksHardDelete_SupportsDeactivateReactivate_AndBlocksInactiveSelection()
        {
            int companyId = GenerateUniqueCompanyId();
            var ctx = CreateExecutionContext(companyId);
            using var db = GetDbContext(ctx);

            db.Companies.Add(new Company
            {
                Id = companyId,
                CompanyName = $"Lifecycle Co {companyId}",
                CompanyCode = $"LC{companyId}",
                StateCode = "24",
                BusinessType = CompanyBusinessTypes.Proprietorship,
                IsActive = true
            });
            await db.SaveChangesAsync();

            var accSvc = new AccountService(db);
            var customGroup = await accSvc.CreateAccountGroupAsync(companyId, new AccountGroupCreateUpdateDto
            {
                GroupName = "Marketing Spends",
                Nature = "Expense",
                ParentGroupName = "Indirect Expenses"
            });

            // Link an account to this group
            await accSvc.CreateAccountAsync(new Account
            {
                CompanyId = companyId,
                AccountCode = "MKT-001",
                AccountName = "Digital Ads Account",
                AccountGroup = "Marketing Spends",
                IsActive = true
            });

            // Hard delete must throw AccountGroupInUseException
            var ex = await Assert.ThrowsAsync<AccountGroupInUseException>(
                () => accSvc.DeleteAccountGroupAsync(customGroup.Id, companyId));
            Assert.Contains("linked to existing accounts or transactions", ex.Message, StringComparison.OrdinalIgnoreCase);

            // Deactivate instead
            var deactivated = await accSvc.SetAccountGroupActiveAsync(customGroup.Id, companyId, false);
            Assert.NotNull(deactivated);
            Assert.False(deactivated!.IsActive);
            Assert.Equal(1, deactivated.LinkedAccountCount);

            // Default list hides inactive groups; includeInactive: true reveals it
            var activeOnly = (await accSvc.GetAccountGroupsAsync(companyId)).ToList();
            Assert.DoesNotContain(activeOnly, g => g.Id == customGroup.Id);

            var allWithInactive = (await accSvc.GetAccountGroupsAsync(companyId, includeInactive: true)).ToList();
            Assert.Contains(allWithInactive, g => g.Id == customGroup.Id && !g.IsActive);

            // Assigning inactive group to a new account must fail cleanly
            await Assert.ThrowsAsync<BusinessException>(() => accSvc.CreateAccountAsync(new Account
            {
                CompanyId = companyId,
                AccountCode = "MKT-002",
                AccountName = "Blocked Inactive Group Account",
                AccountGroup = "Marketing Spends",
                IsActive = true
            }));

            // Reactivate restores availability
            var reactivated = await accSvc.SetAccountGroupActiveAsync(customGroup.Id, companyId, true);
            Assert.NotNull(reactivated);
            Assert.True(reactivated!.IsActive);

            var activeAfterReactivate = (await accSvc.GetAccountGroupsAsync(companyId)).ToList();
            Assert.Contains(activeAfterReactivate, g => g.Id == customGroup.Id && g.IsActive);
        }

        [Fact]
        public async Task CoreAndPartnershipGroups_ClassifyCorrectly_AcrossPnL_BalanceSheet_ScheduleIII_AndPhaseBStatements()
        {
            int companyId = GenerateUniqueCompanyId();
            var ctx = CreateExecutionContext(companyId);
            using var db = GetDbContext(ctx);

            var company = new Company
            {
                Id = companyId,
                CompanyName = $"Reports Co {companyId}",
                CompanyCode = $"RP{companyId}",
                StateCode = "24",
                BusinessType = CompanyBusinessTypes.Partnership,
                IsActive = true
            };
            db.Companies.Add(company);

            var fy = new FinancialYear
            {
                CompanyId = companyId,
                YearName = "2026-27",
                StartDate = new DateTime(2026, 4, 1, 0, 0, 0, DateTimeKind.Utc),
                EndDate = new DateTime(2027, 3, 31, 0, 0, 0, DateTimeKind.Utc),
                IsCurrent = true
            };
            db.FinancialYears.Add(fy);
            await db.SaveChangesAsync();

            var accSvc = new AccountService(db);
            await accSvc.SeedInitialAccountGroupsAsync(companyId, CompanyBusinessTypes.Partnership);

            var salesAcc = new Account { CompanyId = companyId, AccountCode = "SLS1", AccountName = "Local Sales", AccountGroup = "Sales Accounts", IsActive = true };
            var purchaseAcc = new Account { CompanyId = companyId, AccountCode = "PUR1", AccountName = "Local Purchases", AccountGroup = "Purchase Accounts", IsActive = true };
            var stockAcc = new Account { CompanyId = companyId, AccountCode = "STK1", AccountName = "Opening Stock", AccountGroup = "Stock-in-hand", IsActive = true };
            var capAcc = new Account { CompanyId = companyId, AccountCode = "CAP1", AccountName = "Partner Capital", AccountGroup = "Capital Account", IsActive = true };
            var drawAcc = new Account { CompanyId = companyId, AccountCode = "DRW1", AccountName = "Partner Drawings A/c", AccountGroup = "Partner Drawings", IsActive = true };
            var remunAcc = new Account { CompanyId = companyId, AccountCode = "REM1", AccountName = "Working Partner Salary", AccountGroup = "Partner Remuneration", IsActive = true };
            var bankAcc = new Account { CompanyId = companyId, AccountCode = "BNK1", AccountName = "HDFC Bank", AccountGroup = "Bank Accounts", IsActive = true };

            db.Accounts.AddRange(salesAcc, purchaseAcc, stockAcc, capAcc, drawAcc, remunAcc, bankAcc);
            await db.SaveChangesAsync();

            var journal = new Journal
            {
                CompanyId = companyId,
                FinancialYearId = fy.Id,
                VoucherNo = "JV-B2-001",
                VoucherType = "Journal",
                VoucherDate = new DateTime(2026, 6, 15, 0, 0, 0, DateTimeKind.Utc),
                Narration = "Batch 2 classification verification entry",
                Status = JournalStatus.Posted,
                CreatedBy = "tester",
                Lines = new List<JournalLine>
                {
                    new() { CompanyId = companyId, AccountId = bankAcc.Id, Debit = 50000m, Credit = 0m },
                    new() { CompanyId = companyId, AccountId = capAcc.Id, Debit = 0m, Credit = 50000m },
                    new() { CompanyId = companyId, AccountId = stockAcc.Id, Debit = 10000m, Credit = 0m },
                    new() { CompanyId = companyId, AccountId = capAcc.Id, Debit = 0m, Credit = 10000m },
                    new() { CompanyId = companyId, AccountId = purchaseAcc.Id, Debit = 20000m, Credit = 0m },
                    new() { CompanyId = companyId, AccountId = bankAcc.Id, Debit = 0m, Credit = 20000m },
                    new() { CompanyId = companyId, AccountId = bankAcc.Id, Debit = 35000m, Credit = 0m },
                    new() { CompanyId = companyId, AccountId = salesAcc.Id, Debit = 0m, Credit = 35000m },
                    new() { CompanyId = companyId, AccountId = remunAcc.Id, Debit = 5000m, Credit = 0m },
                    new() { CompanyId = companyId, AccountId = bankAcc.Id, Debit = 0m, Credit = 5000m },
                    new() { CompanyId = companyId, AccountId = drawAcc.Id, Debit = 2000m, Credit = 0m },
                    new() { CompanyId = companyId, AccountId = bankAcc.Id, Debit = 0m, Credit = 2000m },
                }
            };
            db.Journals.Add(journal);
            await db.SaveChangesAsync();

            var tbSvc = new TrialBalanceService(db);
            var pnlSvc = new ProfitAndLossService(tbSvc);
            var bsSvc = new BalanceSheetService(tbSvc, pnlSvc, db);
            var phaseBSvc = new PhaseBAccountingReportService(db);

            // 1. P&L classifies Sales Accounts (35k), Purchase Accounts (20k), Partner Remuneration (5k)
            var pnl = await pnlSvc.GetProfitAndLossAsync(companyId, fy.Id);
            Assert.Equal(35000m, pnl.TotalDirectIncome);
            Assert.Equal(20000m, pnl.TotalDirectExpense);
            Assert.Equal(15000m, pnl.GrossProfit);
            Assert.Equal(5000m, pnl.TotalIndirectExpense);
            Assert.Equal(10000m, pnl.NetProfit);

            // 2. Balance Sheet balances & places Stock-in-hand on Assets and Partner Drawings on Liabilities/Capital
            var bs = await bsSvc.GetBalanceSheetAsync(companyId, fy.Id);
            Assert.Equal(bs.TotalAssets, bs.TotalLiabilities);
            Assert.Contains(bs.Assets, g => g.GroupName == "Current Assets" && g.Accounts.Any(a => a.AccountName == "Opening Stock"));
            Assert.Contains(bs.Liabilities, g => g.GroupName == "Capital Account" && g.Accounts.Any(a => a.AccountName == "Partner Drawings A/c"));

            // 3. Schedule III Balance Sheet matches & places Stock-in-hand + Drawings cleanly
            var sch3 = await bsSvc.GetScheduleIIIBalanceSheetAsync(companyId, fy.Id);
            Assert.Equal(sch3.TotalAssets, sch3.TotalEquityAndLiabilities);

            // 4. Phase B Statements place Sales/Purchase/Remuneration in P&L & Drawings on Liabilities side
            var stmts = await phaseBSvc.GetFinancialStatementsAsync(companyId, fy.StartDate, fy.EndDate);
            Assert.Contains(stmts.TradingAndPnl.DirectIncomes, l => l.AccountName == "Local Sales");
            Assert.Contains(stmts.TradingAndPnl.DirectExpenses, l => l.AccountName == "Local Purchases");
            Assert.Contains(stmts.TradingAndPnl.IndirectExpenses, l => l.AccountName == "Working Partner Salary");
            Assert.Equal(10000m, stmts.TradingAndPnl.NetProfit);
            Assert.Contains(stmts.BalanceSheet.Liabilities, g => g.Accounts.Any(a => a.AccountName == "Partner Drawings A/c"));
        }
    }
}
