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

public class BalanceSheetServiceTests
{
    private async Task<(ApplicationDbContext, BalanceSheetService)> SetupAsync()
    {
        var options = new DbContextOptionsBuilder<ApplicationDbContext>()
            .UseInMemoryDatabase(databaseName: Guid.NewGuid().ToString()).ConfigureWarnings(w => w.Ignore(Microsoft.EntityFrameworkCore.Diagnostics.InMemoryEventId.TransactionIgnoredWarning))
            .Options;

        var dbContext = new ApplicationDbContext(options, new MockCurrentUserService());
        
        var seedService = new GoldenDataSeedService(dbContext);
        await seedService.SeedGoldenDataAsync(3);

        var tbService = new TrialBalanceService(dbContext);
        var plService = new ProfitAndLossService(tbService);
        var bsService = new BalanceSheetService(tbService, plService);

        return (dbContext, bsService);
    }

    [Fact]
    public async Task GetBalanceSheetAsync_GoldenData_Should_Balance()
    {
        var (dbContext, bsService) = await SetupAsync();
        var company = await dbContext.Companies.SingleAsync(c => c.CompanyName == "Demo Traders");
        var fy = await dbContext.FinancialYears.SingleAsync(f => f.CompanyId == company.Id);

        var report = await bsService.GetBalanceSheetAsync(company.Id, fy.Id, fy.EndDate);

        Assert.NotNull(report);
        Assert.Equal(report.TotalAssets, report.TotalLiabilities);
        
        Assert.Equal(1012700m, report.TotalLiabilities);
    }

    [Fact]
    public async Task GetBalanceSheetAsync_With_Opening_Capital_Flows_Correctly()
    {
        var (dbContext, bsService) = await SetupAsync();
        var company = await dbContext.Companies.SingleAsync(c => c.CompanyName == "Demo Traders");
        var fy = await dbContext.FinancialYears.SingleAsync(f => f.CompanyId == company.Id);

        var report = await bsService.GetBalanceSheetAsync(company.Id, fy.Id, fy.EndDate);
        
        var capGroup = report.Liabilities.FirstOrDefault(g => g.GroupName == "Capital Account");
        Assert.NotNull(capGroup);
        Assert.Equal(1000000m, capGroup.TotalAmount);
    }

    [Fact]
    public async Task GetBalanceSheetAsync_NetProfit_CarryForward()
    {
        var (dbContext, bsService) = await SetupAsync();
        var company = await dbContext.Companies.SingleAsync(c => c.CompanyName == "Demo Traders");
        var fy = await dbContext.FinancialYears.SingleAsync(f => f.CompanyId == company.Id);

        var report = await bsService.GetBalanceSheetAsync(company.Id, fy.Id, fy.EndDate);
        
        var reservesGroup = report.Liabilities.FirstOrDefault(g => g.GroupName == "Reserves & Surplus");
        Assert.NotNull(reservesGroup);
        
        var npRow = reservesGroup.Accounts.FirstOrDefault(a => a.AccountName == "Current Year Profit / (Loss)");
        Assert.NotNull(npRow);
        Assert.Equal(5000m, npRow.Amount);
    }

    [Fact]
    public async Task EmptyAccounts_Should_Not_Appear()
    {
        var (dbContext, bsService) = await SetupAsync();
        var company = await dbContext.Companies.SingleAsync(c => c.CompanyName == "Demo Traders");
        var fy = await dbContext.FinancialYears.SingleAsync(f => f.CompanyId == company.Id);

        var emptyAcc = new Account { CompanyId = company.Id, AccountName = "Empty Bank", AccountCode = "EBANK", AccountGroup = "Bank", Nature = AccountNature.Debit };
        dbContext.Accounts.Add(emptyAcc);
        await dbContext.SaveChangesAsync();

        var report = await bsService.GetBalanceSheetAsync(company.Id, fy.Id, fy.EndDate);
        
        var bankGroup = report.Assets.FirstOrDefault(g => g.GroupName == "Cash & Bank");
        Assert.NotNull(bankGroup);
        Assert.DoesNotContain(bankGroup.Accounts, a => a.AccountId == emptyAcc.Id);
    }
}


