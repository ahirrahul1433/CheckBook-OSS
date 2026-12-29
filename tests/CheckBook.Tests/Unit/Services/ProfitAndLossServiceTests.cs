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

public class ProfitAndLossServiceTests
{
    private async Task<(ApplicationDbContext, ProfitAndLossService)> SetupAsync()
    {
        var options = new DbContextOptionsBuilder<ApplicationDbContext>()
            .UseInMemoryDatabase(databaseName: Guid.NewGuid().ToString()).ConfigureWarnings(w => w.Ignore(Microsoft.EntityFrameworkCore.Diagnostics.InMemoryEventId.TransactionIgnoredWarning))
            .Options;

        var dbContext = new ApplicationDbContext(options, new MockCurrentUserService());
        
        var seedService = new GoldenDataSeedService(dbContext);
        await seedService.SeedGoldenDataAsync(3);

        var tbService = new TrialBalanceService(dbContext);
        var plService = new ProfitAndLossService(tbService);

        return (dbContext, plService);
    }

    [Fact]
    public async Task GetProfitAndLossAsync_GoldenData_Calculates_GrossProfit_Properly()
    {
        var (dbContext, plService) = await SetupAsync();
        var company = await dbContext.Companies.SingleAsync(c => c.CompanyName == "Demo Traders");
        var fy = await dbContext.FinancialYears.SingleAsync(f => f.CompanyId == company.Id);

        var report = await plService.GetProfitAndLossAsync(company.Id, fy.Id, fy.StartDate, fy.EndDate);

        // Golden Data has 15000 Sales and 10000 Purchase
        Assert.NotNull(report);
        Assert.Single(report.DirectIncomes[0].Accounts); // Sales
        Assert.Equal(15000m, report.TotalDirectIncome);
        
        Assert.Single(report.DirectExpenses[0].Accounts); // Purchase
        Assert.Equal(10000m, report.TotalDirectExpense);

        Assert.Equal(5000m, report.GrossProfit);
        Assert.Equal(0m, report.GrossLoss);

        Assert.Empty(report.IndirectIncomes);
        Assert.Empty(report.IndirectExpenses);
        
        Assert.Equal(5000m, report.NetProfit);
        Assert.Equal(0m, report.NetLoss);
    }

    [Fact]
    public async Task GetProfitAndLossAsync_With_Indirect_Items_Calculates_Net_Profit_Correctly()
    {
        var (dbContext, plService) = await SetupAsync();
        var company = await dbContext.Companies.SingleAsync(c => c.CompanyName == "Demo Traders");
        var fy = await dbContext.FinancialYears.SingleAsync(f => f.CompanyId == company.Id);
        
        var bankAcc = await dbContext.Accounts.SingleAsync(a => a.AccountCode == "BANK");

        // Add Salary (Indirect Expense)
        var salaryAcc = new Account { CompanyId = company.Id, AccountName = "Salary", AccountCode = "SAL", AccountGroup = "Indirect Expenses", Nature = AccountNature.Debit };
        dbContext.Accounts.Add(salaryAcc);

        // Add Discount Received (Indirect Income)
        var discAcc = new Account { CompanyId = company.Id, AccountName = "Discount", AccountCode = "DISC", AccountGroup = "Indirect Incomes", Nature = AccountNature.Credit };
        dbContext.Accounts.Add(discAcc);

        await dbContext.SaveChangesAsync();

        dbContext.Journals.Add(new Journal
        {
            CompanyId = company.Id, FinancialYearId = fy.Id, VoucherDate = fy.StartDate.AddDays(25), VoucherType = "Journal", VoucherNo = "JV-SAL", Status = JournalStatus.Posted,
            Lines = new List<JournalLine>
            {
                new() { AccountId = salaryAcc.Id, Debit = 2000, Credit = 0 },
                new() { AccountId = bankAcc.Id, Debit = 0, Credit = 2000 }
            }
        });

        dbContext.Journals.Add(new Journal
        {
            CompanyId = company.Id, FinancialYearId = fy.Id, VoucherDate = fy.StartDate.AddDays(26), VoucherType = "Journal", VoucherNo = "JV-DISC", Status = JournalStatus.Posted,
            Lines = new List<JournalLine>
            {
                new() { AccountId = bankAcc.Id, Debit = 500, Credit = 0 },
                new() { AccountId = discAcc.Id, Debit = 0, Credit = 500 }
            }
        });
        
        await dbContext.SaveChangesAsync();

        var report = await plService.GetProfitAndLossAsync(company.Id, fy.Id, fy.StartDate, fy.EndDate);

        // GP = 5000
        // Indirect Income = 500
        // Indirect Expense = 2000
        // NP = 5000 + 500 - 2000 = 3500

        Assert.Equal(5000m, report.GrossProfit);
        Assert.Equal(500m, report.TotalIndirectIncome);
        Assert.Equal(2000m, report.TotalIndirectExpense);
        
        Assert.Equal(3500m, report.NetProfit);
        Assert.Equal(0m, report.NetLoss);
    }

    [Fact]
    public async Task GetProfitAndLossAsync_NetLoss_Scenario_Calculates_Properly()
    {
        var (dbContext, plService) = await SetupAsync();
        var company = await dbContext.Companies.SingleAsync(c => c.CompanyName == "Demo Traders");
        var fy = await dbContext.FinancialYears.SingleAsync(f => f.CompanyId == company.Id);
        
        var bankAcc = await dbContext.Accounts.SingleAsync(a => a.AccountCode == "BANK");

        // Add heavy Indirect Expense to turn GP into Net Loss
        var rentAcc = new Account { CompanyId = company.Id, AccountName = "Rent", AccountCode = "RENT", AccountGroup = "Indirect Expenses", Nature = AccountNature.Debit };
        dbContext.Accounts.Add(rentAcc);
        await dbContext.SaveChangesAsync();

        dbContext.Journals.Add(new Journal
        {
            CompanyId = company.Id, FinancialYearId = fy.Id, VoucherDate = fy.StartDate.AddDays(25), VoucherType = "Payment", VoucherNo = "PYMT-RENT", Status = JournalStatus.Posted,
            Lines = new List<JournalLine>
            {
                new() { AccountId = rentAcc.Id, Debit = 10000, Credit = 0 }, // 10k expense wiping out 5k GP
                new() { AccountId = bankAcc.Id, Debit = 0, Credit = 10000 }
            }
        });
        await dbContext.SaveChangesAsync();

        var report = await plService.GetProfitAndLossAsync(company.Id, fy.Id, fy.StartDate, fy.EndDate);

        Assert.Equal(5000m, report.GrossProfit);
        Assert.Equal(10000m, report.TotalIndirectExpense);
        
        // 5000 GP - 10000 Exp = -5000 => Net Loss 5000
        Assert.Equal(0m, report.NetProfit);
        Assert.Equal(5000m, report.NetLoss);
    }

    [Fact]
    public async Task Empty_Income_Expense_Accounts_Should_Not_Appear()
    {
        var (dbContext, plService) = await SetupAsync();
        var company = await dbContext.Companies.SingleAsync(c => c.CompanyName == "Demo Traders");
        var fy = await dbContext.FinancialYears.SingleAsync(f => f.CompanyId == company.Id);
        
        var emptyIncome = new Account { CompanyId = company.Id, AccountName = "Empty Income", AccountCode = "EINC", AccountGroup = "Indirect Incomes", Nature = AccountNature.Credit };
        var emptyExpense = new Account { CompanyId = company.Id, AccountName = "Empty Exp", AccountCode = "EEXP", AccountGroup = "Direct Expenses", Nature = AccountNature.Debit };
        
        dbContext.Accounts.AddRange(emptyIncome, emptyExpense);
        await dbContext.SaveChangesAsync();

        var report = await plService.GetProfitAndLossAsync(company.Id, fy.Id, fy.StartDate, fy.EndDate);

        // Direct Expenses should only contain "Purchase"
        Assert.Single(report.DirectExpenses[0].Accounts);
        Assert.DoesNotContain(report.DirectExpenses[0].Accounts, a => a.AccountId == emptyExpense.Id);
        
        // Indirect Incomes should be completely empty
        Assert.Empty(report.IndirectIncomes);
    }
}


