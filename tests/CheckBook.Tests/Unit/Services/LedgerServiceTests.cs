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

public class LedgerServiceTests
{
    private async Task<(ApplicationDbContext, LedgerService)> SetupAsync()
    {
        var options = new DbContextOptionsBuilder<ApplicationDbContext>()
            .UseInMemoryDatabase(databaseName: Guid.NewGuid().ToString()).ConfigureWarnings(w => w.Ignore(Microsoft.EntityFrameworkCore.Diagnostics.InMemoryEventId.TransactionIgnoredWarning))
            .Options;

        var dbContext = new ApplicationDbContext(options, new MockCurrentUserService());
        
        var seedService = new GoldenDataSeedService(dbContext);
        await seedService.SeedGoldenDataAsync(3);

        var ledgerService = new LedgerService(dbContext);

        return (dbContext, ledgerService);
    }

    [Fact]
    public async Task GetLedgerAsync_Invalid_FinancialYear_Throws()
    {
        var (dbContext, ledgerService) = await SetupAsync();
        var company = await dbContext.Companies.SingleAsync(c => c.CompanyName == "Demo Traders");
        var fy = await dbContext.FinancialYears.SingleAsync(f => f.CompanyId == company.Id);
        
        await Assert.ThrowsAsync<ArgumentException>(() => 
            ledgerService.GetLedgerAsync(company.Id, fy.Id + 99, 1, fy.StartDate, fy.EndDate));
    }

    [Fact]
    public async Task GetLedgerAsync_Wrong_CompanyId_Throws_Unauthorized()
    {
        var (dbContext, ledgerService) = await SetupAsync();
        var company = await dbContext.Companies.SingleAsync(c => c.CompanyName == "Demo Traders");
        var fy = await dbContext.FinancialYears.SingleAsync(f => f.CompanyId == company.Id);
        
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => 
            ledgerService.GetLedgerAsync(company.Id + 99, fy.Id, 1, fy.StartDate, fy.EndDate));
    }

    [Fact]
    public async Task GetLedgerAsync_Invalid_Date_Range_Throws()
    {
        var (dbContext, ledgerService) = await SetupAsync();
        var company = await dbContext.Companies.SingleAsync(c => c.CompanyName == "Demo Traders");
        var fy = await dbContext.FinancialYears.SingleAsync(f => f.CompanyId == company.Id);
        var custAcc = await dbContext.Accounts.SingleAsync(a => a.AccountCode == "CUST-A");
        
        // FromDate > ToDate
        await Assert.ThrowsAsync<ArgumentException>(() => 
            ledgerService.GetLedgerAsync(company.Id, fy.Id, custAcc.Id, fy.EndDate, fy.StartDate));
            
        // Outside FY
        await Assert.ThrowsAsync<ArgumentException>(() => 
            ledgerService.GetLedgerAsync(company.Id, fy.Id, custAcc.Id, fy.StartDate.AddDays(-1), fy.EndDate));
    }

    [Fact]
    public async Task GetLedgerAsync_EmptyLedger_Returns_EmptyTransactions()
    {
        var (dbContext, ledgerService) = await SetupAsync();
        var company = await dbContext.Companies.SingleAsync(c => c.CompanyName == "Demo Traders");
        var fy = await dbContext.FinancialYears.SingleAsync(f => f.CompanyId == company.Id);
        
        var emptyAcc = new Account { CompanyId = company.Id, AccountName = "Empty Acc", AccountCode = "EMPT", AccountGroup = "Misc", Nature = AccountNature.Debit };
        dbContext.Accounts.Add(emptyAcc);
        await dbContext.SaveChangesAsync();

        var report = await ledgerService.GetLedgerAsync(company.Id, fy.Id, emptyAcc.Id, fy.StartDate, fy.EndDate);

        Assert.NotNull(report);
        Assert.Equal(0m, report.OpeningBalance);
        Assert.Equal(0m, report.ClosingBalance);
        Assert.Empty(report.Transactions);
    }

    [Fact]
    public async Task GetLedgerAsync_CustomerA_FullFY_Calculates_Correctly()
    {
        var (dbContext, ledgerService) = await SetupAsync();
        var company = await dbContext.Companies.SingleAsync(c => c.CompanyName == "Demo Traders");
        var fy = await dbContext.FinancialYears.SingleAsync(f => f.CompanyId == company.Id);
        var customerAcc = await dbContext.Accounts.SingleAsync(a => a.AccountCode == "CUST-A");

        var report = await ledgerService.GetLedgerAsync(company.Id, fy.Id, customerAcc.Id, fy.StartDate, fy.EndDate);

        Assert.NotNull(report);
        Assert.Equal(0m, report.OpeningBalance);
        Assert.Equal(17700m, report.TotalDebit);
        Assert.Equal(10000m, report.TotalCredit);
        Assert.Equal(7700m, report.ClosingBalance);
        Assert.Equal("Dr", report.ClosingBalanceType);
        Assert.Equal(2, report.Transactions.Count);
        
        // Check JournalId presence
        Assert.True(report.Transactions[0].JournalId > 0);
    }

    [Fact]
    public async Task GetLedgerAsync_CustomerA_With_OpeningBalance_Calculates_Correctly()
    {
        var (dbContext, ledgerService) = await SetupAsync();
        var company = await dbContext.Companies.SingleAsync(c => c.CompanyName == "Demo Traders");
        var fy = await dbContext.FinancialYears.SingleAsync(f => f.CompanyId == company.Id);
        var customerAcc = await dbContext.Accounts.SingleAsync(a => a.AccountCode == "CUST-A");

        var fromDate = fy.StartDate.AddDays(12);
        var report = await ledgerService.GetLedgerAsync(company.Id, fy.Id, customerAcc.Id, fromDate, fy.EndDate);

        Assert.NotNull(report);
        Assert.Equal(17700m, report.OpeningBalance);
        Assert.Equal("Dr", report.OpeningBalanceType);
        Assert.Single(report.Transactions); 
        Assert.Equal(0m, report.TotalDebit);
        Assert.Equal(10000m, report.TotalCredit);
        Assert.Equal(7700m, report.ClosingBalance);
        Assert.Equal("Dr", report.ClosingBalanceType);
    }

    [Fact]
    public async Task GetLedgerAsync_Capital_Calculates_Correctly()
    {
        var (dbContext, ledgerService) = await SetupAsync();
        var company = await dbContext.Companies.SingleAsync(c => c.CompanyName == "Demo Traders");
        var fy = await dbContext.FinancialYears.SingleAsync(f => f.CompanyId == company.Id);
        var capitalAcc = await dbContext.Accounts.SingleAsync(a => a.AccountCode == "CAP");

        // Use period starting after fy.StartDate
        var report = await ledgerService.GetLedgerAsync(company.Id, fy.Id, capitalAcc.Id, fy.StartDate.AddDays(1), fy.EndDate);

        // Since Capital was seeded with IsOpening = true on fy.StartDate
        // It must be included in OpeningBalance, NOT in period transactions!
        Assert.NotNull(report);
        Assert.Equal(1000000m, report.OpeningBalance);
        Assert.Equal("Cr", report.OpeningBalanceType);
        Assert.Empty(report.Transactions); // Because it was IsOpening = true, it fell into Opening bucket!
        Assert.Equal(0m, report.TotalDebit);
        Assert.Equal(0m, report.TotalCredit);
        Assert.Equal(1000000m, report.ClosingBalance);
        Assert.Equal("Cr", report.ClosingBalanceType);
    }
}


