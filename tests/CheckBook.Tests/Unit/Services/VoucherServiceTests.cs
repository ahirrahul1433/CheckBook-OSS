using CheckBook.Infrastructure.Common.Services;
using CheckBook.Infrastructure.Persistence;
using CheckBook.Application.Accounting.DTOs;
using CheckBook.Application.Inventory.DTOs;
using CheckBook.Application.Sales.DTOs;
using CheckBook.Application.Masters.DTOs;
using CheckBook.Application.Security.DTOs;
using CheckBook.Application.Reports.Accounting.DTOs;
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

public class VoucherServiceTests
{
    private async Task<(ApplicationDbContext, VoucherService)> SetupAsync()
    {
        var options = new DbContextOptionsBuilder<ApplicationDbContext>()
            .UseInMemoryDatabase(databaseName: Guid.NewGuid().ToString()).ConfigureWarnings(w => w.Ignore(Microsoft.EntityFrameworkCore.Diagnostics.InMemoryEventId.TransactionIgnoredWarning))
            .Options;

        var dbContext = new ApplicationDbContext(options, new MockCurrentUserService());
        
        var seedService = new GoldenDataSeedService(dbContext);
        await seedService.SeedGoldenDataAsync(3);

        var voucherService = new VoucherService(dbContext, new MockSequenceService(), new MockPeriodLockService());

        return (dbContext, voucherService);
    }

    [Fact]
    public async Task CreateVoucherAsync_Balanced_Succeeds()
    {
        var (dbContext, voucherService) = await SetupAsync();
        var company = await dbContext.Companies.SingleAsync(c => c.CompanyName == "Demo Traders");
        var fy = await dbContext.FinancialYears.SingleAsync(f => f.CompanyId == company.Id);
        
        var cashAcc = await dbContext.Accounts.SingleAsync(a => a.AccountCode == "CASH");
        var salesAcc = await dbContext.Accounts.SingleAsync(a => a.AccountCode == "SALES");

        var dto = new VoucherCreateUpdateDto
        {
            CompanyId = company.Id,
            FinancialYearId = fy.Id,
            VoucherDate = fy.StartDate.AddDays(1),
            VoucherType = "Receipt",
            
            Narration = "Test Cash Sales",
            Lines = new List<VoucherLineDto>
            {
                new() { AccountId = cashAcc.Id, Debit = 5000, Credit = 0 },
                new() { AccountId = salesAcc.Id, Debit = 0, Credit = 5000 }
            }
        };

        var result = await voucherService.CreateVoucherAsync(dto, "TestUser");

        Assert.NotNull(result);
        Assert.True(result.Id > 0);
        Assert.Equal(2, result.Lines.Count);
        
        // Ensure Ledger is updated (Integration check)
        var ledgerService = new LedgerService(dbContext);
        var draftLedger = await ledgerService.GetLedgerAsync(company.Id, fy.Id, cashAcc.Id, fy.StartDate, fy.EndDate);
        Assert.Empty(draftLedger.Transactions);
        await voucherService.PostVoucherAsync(result.Id, company.Id, "TestUser");
        var ledger = await ledgerService.GetLedgerAsync(company.Id, fy.Id, cashAcc.Id, fy.StartDate, fy.EndDate);
        Assert.Contains(ledger.Transactions, t => t.Particulars.Contains("Sales") && t.Debit == 5000);
    }

    [Fact]
    public async Task CreateVoucherAsync_Unbalanced_Throws()
    {
        var (dbContext, voucherService) = await SetupAsync();
        var company = await dbContext.Companies.SingleAsync(c => c.CompanyName == "Demo Traders");
        var fy = await dbContext.FinancialYears.SingleAsync(f => f.CompanyId == company.Id);
        
        var cashAcc = await dbContext.Accounts.SingleAsync(a => a.AccountCode == "CASH");
        var salesAcc = await dbContext.Accounts.SingleAsync(a => a.AccountCode == "SALES");

        var dto = new VoucherCreateUpdateDto
        {
            CompanyId = company.Id, FinancialYearId = fy.Id, VoucherDate = fy.StartDate, VoucherType = "Receipt", 
            Lines = new List<VoucherLineDto>
            {
                new() { AccountId = cashAcc.Id, Debit = 5000, Credit = 0 },
                new() { AccountId = salesAcc.Id, Debit = 0, Credit = 4000 } // Unbalanced!
            }
        };

        await Assert.ThrowsAsync<InvalidOperationException>(() => voucherService.CreateVoucherAsync(dto, "TestUser"));
    }

    [Fact]
    public async Task CreateVoucherAsync_Outside_FY_Throws()
    {
        var (dbContext, voucherService) = await SetupAsync();
        var company = await dbContext.Companies.SingleAsync(c => c.CompanyName == "Demo Traders");
        var fy = await dbContext.FinancialYears.SingleAsync(f => f.CompanyId == company.Id);
        var cashAcc = await dbContext.Accounts.FirstAsync();

        var dto = new VoucherCreateUpdateDto
        {
            CompanyId = company.Id, FinancialYearId = fy.Id, 
            VoucherDate = fy.EndDate.AddDays(1), // Outside FY
            VoucherType = "Journal", 
            Lines = new List<VoucherLineDto>
            {
                new() { AccountId = cashAcc.Id, Debit = 100, Credit = 0 },
                new() { AccountId = cashAcc.Id, Debit = 0, Credit = 100 }
            }
        };

        await Assert.ThrowsAsync<ArgumentException>(() => voucherService.CreateVoucherAsync(dto, "TestUser"));
    }

    [Fact]
    public async Task UpdateVoucherAsync_Modifies_Successfully()
    {
        var (dbContext, voucherService) = await SetupAsync();
        var company = await dbContext.Companies.SingleAsync(c => c.CompanyName == "Demo Traders");
        var fy = await dbContext.FinancialYears.SingleAsync(f => f.CompanyId == company.Id);
        var cashAcc = await dbContext.Accounts.SingleAsync(a => a.AccountCode == "CASH");
        var salesAcc = await dbContext.Accounts.SingleAsync(a => a.AccountCode == "SALES");

        // Create initial
        var dto = new VoucherCreateUpdateDto
        {
            CompanyId = company.Id, FinancialYearId = fy.Id, VoucherDate = fy.StartDate, VoucherType = "Journal", 
            Lines = new List<VoucherLineDto>
            {
                new() { AccountId = cashAcc.Id, Debit = 100, Credit = 0 },
                new() { AccountId = salesAcc.Id, Debit = 0, Credit = 100 }
            }
        };
        var created = await voucherService.CreateVoucherAsync(dto, "TestUser");

        // Update
        dto.Narration = "Updated Narration";
        dto.Lines[0].Debit = 200;
        dto.Lines[1].Credit = 200;

        var updated = await voucherService.UpdateVoucherAsync(created.Id, dto, "TestUser");

        Assert.Equal("Updated Narration", updated.Narration);
        Assert.Equal(200m, updated.Lines[0].Debit);
    }

    [Fact]
    public async Task DeleteVoucherAsync_Removes_Successfully()
    {
        var (dbContext, voucherService) = await SetupAsync();
        var company = await dbContext.Companies.SingleAsync(c => c.CompanyName == "Demo Traders");
        var fy = await dbContext.FinancialYears.SingleAsync(f => f.CompanyId == company.Id);
        var cashAcc = await dbContext.Accounts.SingleAsync(a => a.AccountCode == "CASH");
        var salesAcc = await dbContext.Accounts.SingleAsync(a => a.AccountCode == "SALES");

        var dto = new VoucherCreateUpdateDto
        {
            CompanyId = company.Id, FinancialYearId = fy.Id, VoucherDate = fy.StartDate, VoucherType = "Journal", 
            Lines = new List<VoucherLineDto>
            {
                new() { AccountId = cashAcc.Id, Debit = 100, Credit = 0 },
                new() { AccountId = salesAcc.Id, Debit = 0, Credit = 100 }
            }
        };
        var created = await voucherService.CreateVoucherAsync(dto, "TestUser");

        await voucherService.DeleteVoucherAsync(created.Id, company.Id);

        await Assert.ThrowsAsync<KeyNotFoundException>(() => voucherService.GetVoucherAsync(created.Id, company.Id));
    }

    [Fact]
    public async Task ContraVoucher_AllowsCashAndBankCombinations_Succeeds()
    {
        var (dbContext, voucherService) = await SetupAsync();
        var company = await dbContext.Companies.SingleAsync(c => c.CompanyName == "Demo Traders");
        var fy = await dbContext.FinancialYears.SingleAsync(f => f.CompanyId == company.Id);

        var cashInHand = new Account { CompanyId = company.Id, AccountCode = "CON-CASH", AccountName = "Main Cash", AccountGroup = "Cash-in-hand", Nature = AccountNature.Debit, IsActive = true };
        var bankHdfc = new Account { CompanyId = company.Id, AccountCode = "CON-HDFC", AccountName = "HDFC Bank", AccountGroup = "Bank Accounts", Nature = AccountNature.Debit, IsActive = true };
        var bankSbi = new Account { CompanyId = company.Id, AccountCode = "CON-SBI", AccountName = "SBI Bank", AccountGroup = "Bank Accounts", Nature = AccountNature.Debit, IsActive = true };
        var legacyAst001 = new Account { CompanyId = company.Id, AccountCode = "AST001", AccountName = "Legacy Cash", AccountGroup = "", Nature = AccountNature.Debit, IsActive = true };
        dbContext.Accounts.AddRange(cashInHand, bankHdfc, bankSbi, legacyAst001);
        await dbContext.SaveChangesAsync();

        // Cash -> Bank
        var cashToBank = await voucherService.CreateVoucherAsync(new VoucherCreateUpdateDto
        {
            CompanyId = company.Id,
            FinancialYearId = fy.Id,
            VoucherDate = fy.StartDate.AddDays(1),
            VoucherType = "Contra",
            Narration = "Cash deposit",
            Lines = new List<VoucherLineDto>
            {
                new() { AccountId = bankHdfc.Id, Debit = 10000m, Credit = 0m },
                new() { AccountId = cashInHand.Id, Debit = 0m, Credit = 10000m }
            }
        }, "TestUser");
        var posted1 = await voucherService.PostVoucherAsync(cashToBank.Id, company.Id, "TestUser");
        Assert.Equal("Posted", posted1.Status);

        // Bank -> Cash
        var bankToCash = await voucherService.CreateVoucherAsync(new VoucherCreateUpdateDto
        {
            CompanyId = company.Id,
            FinancialYearId = fy.Id,
            VoucherDate = fy.StartDate.AddDays(2),
            VoucherType = "Contra",
            Narration = "ATM withdrawal",
            Lines = new List<VoucherLineDto>
            {
                new() { AccountId = legacyAst001.Id, Debit = 5000m, Credit = 0m },
                new() { AccountId = bankHdfc.Id, Debit = 0m, Credit = 5000m }
            }
        }, "TestUser");
        var posted2 = await voucherService.PostVoucherAsync(bankToCash.Id, company.Id, "TestUser");
        Assert.Equal("Posted", posted2.Status);

        // Bank -> Bank
        var bankToBank = await voucherService.CreateVoucherAsync(new VoucherCreateUpdateDto
        {
            CompanyId = company.Id,
            FinancialYearId = fy.Id,
            VoucherDate = fy.StartDate.AddDays(3),
            VoucherType = "Contra",
            Narration = "Inter-bank transfer",
            Lines = new List<VoucherLineDto>
            {
                new() { AccountId = bankSbi.Id, Debit = 25000m, Credit = 0m },
                new() { AccountId = bankHdfc.Id, Debit = 0m, Credit = 25000m }
            }
        }, "TestUser");
        var posted3 = await voucherService.PostVoucherAsync(bankToBank.Id, company.Id, "TestUser");
        Assert.Equal("Posted", posted3.Status);
    }

    [Fact]
    public async Task ContraVoucher_RejectsExpenseOrPartyAccounts()
    {
        var (dbContext, voucherService) = await SetupAsync();
        var company = await dbContext.Companies.SingleAsync(c => c.CompanyName == "Demo Traders");
        var fy = await dbContext.FinancialYears.SingleAsync(f => f.CompanyId == company.Id);

        var bankAcc = new Account { CompanyId = company.Id, AccountCode = "CON-BNK", AccountName = "Axis Bank", AccountGroup = "Bank Accounts", Nature = AccountNature.Debit, IsActive = true };
        var expAcc = new Account { CompanyId = company.Id, AccountCode = "CON-EXP", AccountName = "Office Rent", AccountGroup = "Indirect Expenses", Nature = AccountNature.Debit, IsActive = true };
        var customerAcc = await dbContext.Accounts.SingleAsync(a => a.AccountCode == "CUST-A");
        var supplierAcc = await dbContext.Accounts.SingleAsync(a => a.AccountCode == "SUPP-A");
        dbContext.Accounts.AddRange(bankAcc, expAcc);
        await dbContext.SaveChangesAsync();

        var expenseEx = await Assert.ThrowsAsync<BusinessException>(() => voucherService.CreateVoucherAsync(new VoucherCreateUpdateDto
        {
            CompanyId = company.Id,
            FinancialYearId = fy.Id,
            VoucherDate = fy.StartDate.AddDays(1),
            VoucherType = "Contra",
            Lines = new List<VoucherLineDto>
            {
                new() { AccountId = expAcc.Id, Debit = 1000m, Credit = 0m },
                new() { AccountId = bankAcc.Id, Debit = 0m, Credit = 1000m }
            }
        }, "TestUser"));
        Assert.Equal("CONTRA_INVALID_ACCOUNT", expenseEx.ErrorCode);

        var customerEx = await Assert.ThrowsAsync<BusinessException>(() => voucherService.CreateVoucherAsync(new VoucherCreateUpdateDto
        {
            CompanyId = company.Id,
            FinancialYearId = fy.Id,
            VoucherDate = fy.StartDate.AddDays(1),
            VoucherType = "contra",
            Lines = new List<VoucherLineDto>
            {
                new() { AccountId = bankAcc.Id, Debit = 2000m, Credit = 0m },
                new() { AccountId = customerAcc.Id, Debit = 0m, Credit = 2000m }
            }
        }, "TestUser"));
        Assert.Equal("CONTRA_INVALID_ACCOUNT", customerEx.ErrorCode);

        var supplierEx = await Assert.ThrowsAsync<BusinessException>(() => voucherService.CreateVoucherAsync(new VoucherCreateUpdateDto
        {
            CompanyId = company.Id,
            FinancialYearId = fy.Id,
            VoucherDate = fy.StartDate.AddDays(1),
            VoucherType = "Contra",
            Lines = new List<VoucherLineDto>
            {
                new() { AccountId = supplierAcc.Id, Debit = 3000m, Credit = 0m },
                new() { AccountId = bankAcc.Id, Debit = 0m, Credit = 3000m }
            }
        }, "TestUser"));
        Assert.Equal("CONTRA_INVALID_ACCOUNT", supplierEx.ErrorCode);
    }

    [Fact]
    public async Task CreateVoucherAsync_SameAccountDebitAndCredit_IsRejected()
    {
        var (dbContext, voucherService) = await SetupAsync();
        var company = await dbContext.Companies.SingleAsync(c => c.CompanyName == "Demo Traders");
        var fy = await dbContext.FinancialYears.SingleAsync(f => f.CompanyId == company.Id);
        var cashAcc = await dbContext.Accounts.SingleAsync(a => a.AccountCode == "CASH");

        var ex = await Assert.ThrowsAsync<BusinessException>(() => voucherService.CreateVoucherAsync(new VoucherCreateUpdateDto
        {
            CompanyId = company.Id,
            FinancialYearId = fy.Id,
            VoucherDate = fy.StartDate.AddDays(1),
            VoucherType = "Journal",
            Lines = new List<VoucherLineDto>
            {
                new() { AccountId = cashAcc.Id, Debit = 1500m, Credit = 0m },
                new() { AccountId = cashAcc.Id, Debit = 0m, Credit = 1500m }
            }
        }, "TestUser"));

        Assert.Equal("SAME_ACCOUNT_DEBIT_CREDIT", ex.ErrorCode);
    }

    [Fact]
    public async Task GetVouchersAsync_SummaryOnlyAndExcludeInvoiceJournals_ProjectsTotalsAndExcludesSalesPurchase()
    {
        var (dbContext, voucherService) = await SetupAsync();
        var company = await dbContext.Companies.SingleAsync(c => c.CompanyName == "Demo Traders");
        var fy = await dbContext.FinancialYears.SingleAsync(f => f.CompanyId == company.Id);
        var cashAcc = await dbContext.Accounts.SingleAsync(a => a.AccountCode == "CASH");
        var salesAcc = await dbContext.Accounts.SingleAsync(a => a.AccountCode == "SALES");

        dbContext.Journals.AddRange(
            new Journal
            {
                CompanyId = company.Id,
                FinancialYearId = fy.Id,
                VoucherDate = fy.StartDate.AddDays(1),
                VoucherType = "Sales",
                VoucherNo = "SAL-001",
                Status = JournalStatus.Posted,
                Lines = new List<JournalLine>
                {
                    new() { CompanyId = company.Id, AccountId = cashAcc.Id, Debit = 12000m, Credit = 0m },
                    new() { CompanyId = company.Id, AccountId = salesAcc.Id, Debit = 0m, Credit = 12000m }
                }
            },
            new Journal
            {
                CompanyId = company.Id,
                FinancialYearId = fy.Id,
                VoucherDate = fy.StartDate.AddDays(2),
                VoucherType = "Purchase",
                VoucherNo = "PUR-001",
                Status = JournalStatus.Posted,
                Lines = new List<JournalLine>
                {
                    new() { CompanyId = company.Id, AccountId = salesAcc.Id, Debit = 8000m, Credit = 0m },
                    new() { CompanyId = company.Id, AccountId = cashAcc.Id, Debit = 0m, Credit = 8000m }
                }
            },
            new Journal
            {
                CompanyId = company.Id,
                FinancialYearId = fy.Id,
                VoucherDate = fy.StartDate.AddDays(3),
                VoucherType = "Contra",
                VoucherNo = "CON-001",
                Status = JournalStatus.Posted,
                Lines = new List<JournalLine>
                {
                    new() { CompanyId = company.Id, AccountId = cashAcc.Id, Debit = 4500m, Credit = 0m },
                    new() { CompanyId = company.Id, AccountId = salesAcc.Id, Debit = 0m, Credit = 4500m }
                }
            });
        await dbContext.SaveChangesAsync();

        var summaryList = (await voucherService.GetVouchersAsync(
            company.Id,
            summaryOnly: true,
            excludeInvoiceJournals: true)).ToList();

        Assert.DoesNotContain(summaryList, v => v.VoucherType == "Sales" || v.VoucherType == "Purchase");
        var contra = Assert.Single(summaryList, v => v.VoucherNo == "CON-001");
        Assert.Empty(contra.Lines);
        Assert.Equal(4500m, contra.TotalAmount);

        var fullList = (await voucherService.GetVouchersAsync(company.Id)).ToList();
        Assert.Contains(fullList, v => v.VoucherNo == "SAL-001");
        Assert.Contains(fullList, v => v.VoucherNo == "PUR-001");
        var fullContra = Assert.Single(fullList, v => v.VoucherNo == "CON-001");
        Assert.Equal(2, fullContra.Lines.Count);
        Assert.Equal(4500m, fullContra.TotalAmount);
    }
}








