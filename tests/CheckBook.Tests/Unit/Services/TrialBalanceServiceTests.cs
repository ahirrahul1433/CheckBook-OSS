using CheckBook.Infrastructure.Common.Services;
using CheckBook.Infrastructure.Persistence;
using CheckBook.Domain.Accounting;
using CheckBook.Domain.Inventory;
using CheckBook.Domain.Sales;
using CheckBook.Domain.Masters;
using CheckBook.Domain.Security;
using CheckBook.Domain.Common;
using CheckBook.Application.Accounting.Interfaces;
using CheckBook.Application.Inventory.Interfaces;
using CheckBook.Application.Sales.Interfaces;
using CheckBook.Application.Masters.Interfaces;
using CheckBook.Application.Security.Interfaces;
using CheckBook.Infrastructure.Accounting.Services;
using CheckBook.Infrastructure.Inventory.Services;
using CheckBook.Infrastructure.Sales.Services;
using CheckBook.Infrastructure.Masters.Services;
using CheckBook.Infrastructure.Security.Services;
using CheckBook.Application.Common.Interfaces;
using CheckBook.Domain.Common.Exceptions;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace CheckBook.Tests;

public class TrialBalanceServiceTests
{
    private async Task<(ApplicationDbContext, TrialBalanceService)> SetupAsync()
    {
        var options = new DbContextOptionsBuilder<ApplicationDbContext>()
            .UseInMemoryDatabase(databaseName: Guid.NewGuid().ToString()).ConfigureWarnings(w => w.Ignore(Microsoft.EntityFrameworkCore.Diagnostics.InMemoryEventId.TransactionIgnoredWarning))
            .Options;

        var dbContext = new ApplicationDbContext(options, new MockCurrentUserService());
        
        var seedService = new GoldenDataSeedService(dbContext);
        await seedService.SeedGoldenDataAsync(3);

        var tbService = new TrialBalanceService(dbContext);

        return (dbContext, tbService);
    }

    // Test 1: Zero Balance Account
    [Fact]
    public async Task ZeroBalance_Should_Have_Null_Closing()
    {
        var (dbContext, tbService) = await SetupAsync();
        var company = await dbContext.Companies.SingleAsync(c => c.CompanyName == "Demo Traders");
        var fy = await dbContext.FinancialYears.SingleAsync(f => f.CompanyId == company.Id);
        
        var acc = new Account { CompanyId = company.Id, AccountName = "Zero Acc", AccountCode = "ZERO", AccountGroup = "Misc", Nature = AccountNature.Debit };
        var cashAcc = await dbContext.Accounts.SingleAsync(a => a.AccountCode == "CASH");
        dbContext.Accounts.Add(acc);
        await dbContext.SaveChangesAsync();

        dbContext.Journals.Add(new Journal
        {
            CompanyId = company.Id, FinancialYearId = fy.Id, VoucherDate = fy.StartDate, VoucherType = "Journal", VoucherNo = "JV-001", Status = JournalStatus.Posted,
            Lines = new List<JournalLine>
            {
                new() { AccountId = acc.Id, Debit = 10000, Credit = 0 },
                new() { AccountId = cashAcc.Id, Debit = 0, Credit = 10000 }
            }
        });
        dbContext.Journals.Add(new Journal
        {
            CompanyId = company.Id, FinancialYearId = fy.Id, VoucherDate = fy.StartDate.AddDays(1), VoucherType = "Journal", VoucherNo = "JV-002", Status = JournalStatus.Posted,
            Lines = new List<JournalLine>
            {
                new() { AccountId = cashAcc.Id, Debit = 10000, Credit = 0 },
                new() { AccountId = acc.Id, Debit = 0, Credit = 10000 }
            }
        });
        await dbContext.SaveChangesAsync();

        var tb = await tbService.GetTrialBalanceAsync(company.Id, fy.Id, fy.EndDate);
        var zeroRow = tb.Single(x => x.AccountId == acc.Id);

        Assert.Null(zeroRow.ClosingDebit);
        Assert.Null(zeroRow.ClosingCredit);
        Assert.Equal(10000m, zeroRow.PeriodDebit);
        Assert.Equal(10000m, zeroRow.PeriodCredit);
    }

    // Test 2: Inactive Account
    [Fact]
    public async Task InactiveAccount_With_Balance_Should_Appear()
    {
        var (dbContext, tbService) = await SetupAsync();
        var company = await dbContext.Companies.SingleAsync(c => c.CompanyName == "Demo Traders");
        var fy = await dbContext.FinancialYears.SingleAsync(f => f.CompanyId == company.Id);
        
        var inactiveAcc = new Account { CompanyId = company.Id, AccountName = "Inactive Acc", AccountCode = "INAC", AccountGroup = "Misc", Nature = AccountNature.Debit, IsActive = false };
        var cashAcc = await dbContext.Accounts.SingleAsync(a => a.AccountCode == "CASH");
        dbContext.Accounts.Add(inactiveAcc);
        await dbContext.SaveChangesAsync();

        dbContext.Journals.Add(new Journal
        {
            CompanyId = company.Id, FinancialYearId = fy.Id, VoucherDate = fy.StartDate, VoucherType = "Journal", VoucherNo = "JV-003", Status = JournalStatus.Posted,
            Lines = new List<JournalLine>
            {
                new() { AccountId = inactiveAcc.Id, Debit = 5000, Credit = 0 },
                new() { AccountId = cashAcc.Id, Debit = 0, Credit = 5000 }
            }
        });
        await dbContext.SaveChangesAsync();

        var tb = await tbService.GetTrialBalanceAsync(company.Id, fy.Id, fy.EndDate);
        
        Assert.Contains(tb, x => x.AccountId == inactiveAcc.Id);
        var row = tb.Single(x => x.AccountId == inactiveAcc.Id);
        Assert.Equal(5000m, row.ClosingDebit);
    }

    // Test 3: Meaningful Empty Account
    [Fact]
    public async Task EmptyAccount_With_Zero_Value_JournalLine_Should_Be_Excluded()
    {
        var (dbContext, tbService) = await SetupAsync();
        var company = await dbContext.Companies.SingleAsync(c => c.CompanyName == "Demo Traders");
        var fy = await dbContext.FinancialYears.SingleAsync(f => f.CompanyId == company.Id);
        
        var emptyAcc = new Account { CompanyId = company.Id, AccountName = "Empty Acc", AccountCode = "EMPT", AccountGroup = "Misc", Nature = AccountNature.Debit };
        var cashAcc = await dbContext.Accounts.SingleAsync(a => a.AccountCode == "CASH");
        dbContext.Accounts.Add(emptyAcc);
        await dbContext.SaveChangesAsync();

        // Adding a JournalLine with 0 values to ensure logic excludes it properly,
        // rather than just passing because it didn't have any lines.
        dbContext.Journals.Add(new Journal
        {
            CompanyId = company.Id, FinancialYearId = fy.Id, VoucherDate = fy.StartDate, VoucherType = "Journal", VoucherNo = "JV-EMPTY", Status = JournalStatus.Posted,
            Lines = new List<JournalLine>
            {
                new() { AccountId = emptyAcc.Id, Debit = 0, Credit = 0 },
                new() { AccountId = cashAcc.Id, Debit = 0, Credit = 0 }
            }
        });
        await dbContext.SaveChangesAsync();

        var tb = await tbService.GetTrialBalanceAsync(company.Id, fy.Id, fy.EndDate);
        
        Assert.DoesNotContain(tb, x => x.AccountId == emptyAcc.Id);
    }

    // Test 4: Opening Balance Account
    [Fact]
    public async Task OpeningBalance_Period_And_Closing_Columns_Correct()
    {
        var (dbContext, tbService) = await SetupAsync();
        var company = await dbContext.Companies.SingleAsync(c => c.CompanyName == "Demo Traders");
        var fy = await dbContext.FinancialYears.SingleAsync(f => f.CompanyId == company.Id);
        var custAcc = await dbContext.Accounts.SingleAsync(a => a.AccountCode == "CUST-A");

        // The Golden Dataset has Invoice 17700 Dr (on FY Start + 10 Days)
        // And Receipt 10000 Cr (on FY Start + 15 Days)
        
        var tb = await tbService.GetTrialBalanceAsync(company.Id, fy.Id, fy.EndDate);
        var row = tb.Single(x => x.AccountId == custAcc.Id);

        // Since fromDate is ALWAYS fy.StartDate in the new logic, these are Period transactions.
        Assert.Null(row.OpeningDebit);
        Assert.Null(row.OpeningCredit);
        
        Assert.Equal(17700m, row.PeriodDebit);
        Assert.Equal(10000m, row.PeriodCredit);

        Assert.Equal(7700m, row.ClosingDebit);
        Assert.Null(row.ClosingCredit);
    }

    // Test 5: Proper TB Balancing Validation
    [Fact]
    public async Task TrialBalance_Proper_Balancing_Validation()
    {
        var (dbContext, tbService) = await SetupAsync();
        var company = await dbContext.Companies.SingleAsync(c => c.CompanyName == "Demo Traders");
        var fy = await dbContext.FinancialYears.SingleAsync(f => f.CompanyId == company.Id);

        var tb = await tbService.GetTrialBalanceAsync(company.Id, fy.Id, fy.EndDate);

        var sumOpeningDr = tb.Sum(x => x.OpeningDebit ?? 0m);
        var sumOpeningCr = tb.Sum(x => x.OpeningCredit ?? 0m);

        var sumPeriodDr = tb.Sum(x => x.PeriodDebit);
        var sumPeriodCr = tb.Sum(x => x.PeriodCredit);

        var sumClosingDr = tb.Sum(x => x.ClosingDebit ?? 0m);
        var sumClosingCr = tb.Sum(x => x.ClosingCredit ?? 0m);

        Assert.Equal(sumOpeningDr, sumOpeningCr);
        Assert.Equal(sumPeriodDr, sumPeriodCr);
        Assert.Equal(sumClosingDr, sumClosingCr);
        
        Assert.True(sumClosingDr > 0);
    }

    // Test 6: Cross Financial Year API Validation
    [Fact]
    public async Task GetTrialBalanceAsync_With_Invalid_Dates_Should_Throw()
    {
        var (dbContext, tbService) = await SetupAsync();
        var company = await dbContext.Companies.SingleAsync(c => c.CompanyName == "Demo Traders");
        var fy = await dbContext.FinancialYears.SingleAsync(f => f.CompanyId == company.Id);

        // asOfDate after FY End
        await Assert.ThrowsAsync<ArgumentException>(() => 
            tbService.GetTrialBalanceAsync(company.Id, fy.Id, fy.EndDate.AddDays(1)));

        // asOfDate before FY Start
        await Assert.ThrowsAsync<ArgumentException>(() => 
            tbService.GetTrialBalanceAsync(company.Id, fy.Id, fy.StartDate.AddDays(-1)));
    }

    // Test 7: Opening Credit Balance Test
    [Fact]
    public async Task OpeningCredit_Balance_Calculated_Correctly()
    {
        var (dbContext, tbService) = await SetupAsync();
        var company = await dbContext.Companies.SingleAsync(c => c.CompanyName == "Demo Traders");
        var fy = await dbContext.FinancialYears.SingleAsync(f => f.CompanyId == company.Id);
        
        // Use Capital account which has a 10,00,000 Cr opening balance
        var capAcc = await dbContext.Accounts.SingleAsync(a => a.AccountCode == "CAP");
        var tb = await tbService.GetTrialBalanceAsync(company.Id, fy.Id, fy.EndDate);
        
        var capRow = tb.Single(x => x.AccountId == capAcc.Id);
        
        Assert.Null(capRow.OpeningDebit);
        Assert.Equal(1000000m, capRow.OpeningCredit); // Should correctly identify Opening Cr due to IsOpening flag
        Assert.Equal(0m, capRow.PeriodDebit);
        Assert.Equal(0m, capRow.PeriodCredit); // No period transactions for capital
        Assert.Null(capRow.ClosingDebit);
        Assert.Equal(1000000m, capRow.ClosingCredit);
    }

    // Test 8: ToDate Boundary Test
    [Fact]
    public async Task Transactions_On_ToDate_Boundary_Are_Included()
    {
        var (dbContext, tbService) = await SetupAsync();
        var company = await dbContext.Companies.SingleAsync(c => c.CompanyName == "Demo Traders");
        var fy = await dbContext.FinancialYears.SingleAsync(f => f.CompanyId == company.Id);
        var cashAcc = await dbContext.Accounts.SingleAsync(a => a.AccountCode == "CASH");
        var salesAcc = await dbContext.Accounts.SingleAsync(a => a.AccountCode == "SALES");

        var boundaryDate = fy.StartDate.AddDays(25);
        
        // BEFORE state
        var tbBefore = await tbService.GetTrialBalanceAsync(company.Id, fy.Id, boundaryDate);
        var cashRowBefore = tbBefore.SingleOrDefault(x => x.AccountId == cashAcc.Id);
        var periodDebitBefore = cashRowBefore?.PeriodDebit ?? 0m;
        
        // Add transaction ON boundary date
        dbContext.Journals.Add(new Journal
        {
            CompanyId = company.Id, FinancialYearId = fy.Id, VoucherDate = boundaryDate, VoucherType = "Journal", VoucherNo = "JV-BNDRY", Status = JournalStatus.Posted,
            Lines = new List<JournalLine>
            {
                new() { AccountId = cashAcc.Id, Debit = 999, Credit = 0 },
                new() { AccountId = salesAcc.Id, Debit = 0, Credit = 999 }
            }
        });
        await dbContext.SaveChangesAsync();

        // AFTER state
        var tbAfter = await tbService.GetTrialBalanceAsync(company.Id, fy.Id, boundaryDate);
        var cashRowAfter = tbAfter.Single(x => x.AccountId == cashAcc.Id);

        // Assert strictly the difference
        Assert.Equal(periodDebitBefore + 999m, cashRowAfter.PeriodDebit);
    }

    // Test 9: Cross Company Validation Test
    [Fact]
    public async Task GetTrialBalanceAsync_With_Mismatched_CompanyId_Should_Throw_Unauthorized()
    {
        var (dbContext, tbService) = await SetupAsync();
        var company = await dbContext.Companies.SingleAsync(c => c.CompanyName == "Demo Traders");
        var fy = await dbContext.FinancialYears.SingleAsync(f => f.CompanyId == company.Id);

        var maliciousCompanyId = company.Id + 99; // Mismatched

        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => 
            tbService.GetTrialBalanceAsync(maliciousCompanyId, fy.Id, fy.EndDate));
    }

    // Test 10: Draft journals excluded & invalid FinancialYearId throws ArgumentException
    [Fact]
    public async Task DraftJournals_Excluded_And_InvalidFinancialYear_ThrowsArgumentException()
    {
        var (dbContext, tbService) = await SetupAsync();
        var company = await dbContext.Companies.SingleAsync(c => c.CompanyName == "Demo Traders");
        var fy = await dbContext.FinancialYears.SingleAsync(f => f.CompanyId == company.Id);
        var cashAcc = await dbContext.Accounts.SingleAsync(a => a.AccountCode == "CASH");
        var draftOnlyAcc = new Account { CompanyId = company.Id, AccountName = "Draft Only Acc", AccountCode = "DRFT", AccountGroup = "Misc", Nature = AccountNature.Debit };
        dbContext.Accounts.Add(draftOnlyAcc);
        await dbContext.SaveChangesAsync();

        dbContext.Journals.Add(new Journal
        {
            CompanyId = company.Id, FinancialYearId = fy.Id, VoucherDate = fy.StartDate.AddDays(2), VoucherType = "Journal", VoucherNo = "JV-DRAFT", Status = JournalStatus.Draft,
            Lines = new List<JournalLine>
            {
                new() { AccountId = draftOnlyAcc.Id, Debit = 5000, Credit = 0 },
                new() { AccountId = cashAcc.Id, Debit = 0, Credit = 5000 }
            }
        });
        await dbContext.SaveChangesAsync();

        var tb = await tbService.GetTrialBalanceAsync(company.Id, fy.Id, fy.EndDate);
        Assert.DoesNotContain(tb, x => x.AccountId == draftOnlyAcc.Id);

        await Assert.ThrowsAsync<ArgumentException>(() =>
            tbService.GetTrialBalanceAsync(company.Id, financialYearId: 999999));
    }
}





