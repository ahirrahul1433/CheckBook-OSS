using CheckBook.Infrastructure.Common.Services;
using CheckBook.Infrastructure.Persistence;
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

[Trait("Category", "Integration")]
public class GoldenDatasetTests
{
    private async Task<ApplicationDbContext> GetDbContextAsync()
    {
        // Use a unique database name for each test run to ensure isolation
        var options = new DbContextOptionsBuilder<ApplicationDbContext>()
            .UseInMemoryDatabase(databaseName: Guid.NewGuid().ToString()).ConfigureWarnings(w => w.Ignore(Microsoft.EntityFrameworkCore.Diagnostics.InMemoryEventId.TransactionIgnoredWarning))
            .Options;

        var dbContext = new ApplicationDbContext(options, new MockCurrentUserService());
        
        // Seed the Golden Data
        var seedService = new GoldenDataSeedService(dbContext);
        await seedService.SeedGoldenDataAsync(3);

        return dbContext;
    }

    [Fact]
    public async Task GoldenData_TotalDebit_Equals_TotalCredit()
    {
        // Arrange
        using var dbContext = await GetDbContextAsync();

        // Act
        var totalDebit = await dbContext.JournalLines.SumAsync(jl => jl.Debit);
        var totalCredit = await dbContext.JournalLines.SumAsync(jl => jl.Credit);

        // Assert
        Assert.Equal(totalDebit, totalCredit);
        Assert.True(totalDebit > 0, "Total debit should be greater than 0");
    }

    [Fact]
    public async Task GoldenData_CustomerOutstanding_Is_7700_Dr()
    {
        // Arrange
        using var dbContext = await GetDbContextAsync();
        var customerAcc = await dbContext.Accounts.SingleAsync(a => a.AccountCode == "CUST-A");

        // Act
        var totalDr = await dbContext.JournalLines.Where(jl => jl.AccountId == customerAcc.Id).SumAsync(jl => jl.Debit);
        var totalCr = await dbContext.JournalLines.Where(jl => jl.AccountId == customerAcc.Id).SumAsync(jl => jl.Credit);
        var netBalance = totalDr - totalCr;

        // Assert
        Assert.Equal(7700m, netBalance);
    }

    [Fact]
    public async Task GoldenData_SupplierOutstanding_Is_6800_Cr()
    {
        // Arrange
        using var dbContext = await GetDbContextAsync();
        var supplierAcc = await dbContext.Accounts.SingleAsync(a => a.AccountCode == "SUPP-A");

        // Act
        var totalDr = await dbContext.JournalLines.Where(jl => jl.AccountId == supplierAcc.Id).SumAsync(jl => jl.Debit);
        var totalCr = await dbContext.JournalLines.Where(jl => jl.AccountId == supplierAcc.Id).SumAsync(jl => jl.Credit);
        var netBalance = totalCr - totalDr; // Net Credit Balance

        // Assert
        Assert.Equal(6800m, netBalance);
    }

    [Fact]
    public async Task GoldenData_BankBalance_Is_1005000_Dr()
    {
        // Arrange
        using var dbContext = await GetDbContextAsync();
        var bankAcc = await dbContext.Accounts.SingleAsync(a => a.AccountCode == "BANK");

        // Act
        var totalDr = await dbContext.JournalLines.Where(jl => jl.AccountId == bankAcc.Id).SumAsync(jl => jl.Debit);
        var totalCr = await dbContext.JournalLines.Where(jl => jl.AccountId == bankAcc.Id).SumAsync(jl => jl.Credit);
        var netBalance = totalDr - totalCr;

        // Assert
        Assert.Equal(1005000m, netBalance);
    }

    [Fact]
    public async Task GoldenData_CapitalBalance_Is_1000000_Cr()
    {
        // Arrange
        using var dbContext = await GetDbContextAsync();
        var capitalAcc = await dbContext.Accounts.SingleAsync(a => a.AccountCode == "CAP");

        // Act
        var totalDr = await dbContext.JournalLines.Where(jl => jl.AccountId == capitalAcc.Id).SumAsync(jl => jl.Debit);
        var totalCr = await dbContext.JournalLines.Where(jl => jl.AccountId == capitalAcc.Id).SumAsync(jl => jl.Credit);
        var netBalance = totalCr - totalDr;

        // Assert
        Assert.Equal(1000000m, netBalance);
    }

    [Fact]
    public async Task GoldenData_GSTInput_Is_1800_Dr()
    {
        // Arrange
        using var dbContext = await GetDbContextAsync();
        var gstInAcc = await dbContext.Accounts.SingleAsync(a => a.AccountCode == "GST-IN");

        // Act
        var totalDr = await dbContext.JournalLines.Where(jl => jl.AccountId == gstInAcc.Id).SumAsync(jl => jl.Debit);
        var totalCr = await dbContext.JournalLines.Where(jl => jl.AccountId == gstInAcc.Id).SumAsync(jl => jl.Credit);
        var netBalance = totalDr - totalCr;

        // Assert
        Assert.Equal(1800m, netBalance);
    }

    [Fact]
    public async Task GoldenData_GSTOutput_Is_2700_Cr()
    {
        // Arrange
        using var dbContext = await GetDbContextAsync();
        var gstOutAcc = await dbContext.Accounts.SingleAsync(a => a.AccountCode == "GST-OUT");

        // Act
        var totalDr = await dbContext.JournalLines.Where(jl => jl.AccountId == gstOutAcc.Id).SumAsync(jl => jl.Debit);
        var totalCr = await dbContext.JournalLines.Where(jl => jl.AccountId == gstOutAcc.Id).SumAsync(jl => jl.Credit);
        var netBalance = totalCr - totalDr;

        // Assert
        Assert.Equal(2700m, netBalance);
    }

    [Fact]
    public async Task GoldenData_JournalLevel_Validations_Pass()
    {
        // Arrange
        using var dbContext = await GetDbContextAsync();
        
        // Act
        var journals = await dbContext.Journals.Include(j => j.Lines).ToListAsync();

        // Assert 1: Journal Count = 5
        Assert.Equal(5, journals.Count);

        // Assert 2: Voucher Numbers Unique
        var uniqueVouchers = journals.Select(j => j.VoucherNo).Distinct().Count();
        Assert.Equal(5, uniqueVouchers);

        // Assert 3: Every Journal: Total Debit == Total Credit
        foreach (var journal in journals)
        {
            var journalDr = journal.Lines!.Sum(l => l.Debit);
            var journalCr = journal.Lines!.Sum(l => l.Credit);
            
            Assert.Equal(journalDr, journalCr);
        }
    }
}


