using CheckBook.Application.Accounting.DTOs;
using CheckBook.Application.Accounting.Interfaces;
using CheckBook.Application.Common.Interfaces;
using CheckBook.Application.Reports.Accounting.DTOs;
using CheckBook.Application.Reports.Accounting.Interfaces;
using CheckBook.Domain.Accounting;
using CheckBook.Domain.Common;
using CheckBook.Domain.Inventory;
using CheckBook.Domain.Masters;
using CheckBook.Domain.Sales;
using CheckBook.Infrastructure.Accounting.Services;
using CheckBook.Infrastructure.Inventory.Reports.Services;
using CheckBook.Infrastructure.Masters.Services;
using CheckBook.Infrastructure.Persistence;
using CheckBook.Infrastructure.Reports.Taxation;
using CheckBook.Tests.Unit.Services;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Xunit;

namespace CheckBook.Tests.Unit
{
    public class V16P2AccountingAndStockAuditTests
    {
        private sealed class StubSequenceService : ISequenceService
        {
            private int _seq;
            public Task<string> GetNextDocumentNumberAsync(int companyId, int financialYearId, string documentType, string financialYearShort)
                => Task.FromResult($"{documentType.ToUpperInvariant()}-{++_seq:D4}");
        }

        private sealed class StubPeriodLockService : IPeriodLockService
        {
            public Task ValidateVoucherDateAsync(int companyId, DateTime date) => Task.CompletedTask;
        }

        private sealed class StubTrialBalanceService(IEnumerable<TrialBalanceRowDto> rows) : ITrialBalanceService
        {
            private readonly List<TrialBalanceRowDto> _rows = rows.ToList();
            public Task<List<TrialBalanceRowDto>> GetTrialBalanceAsync(int companyId, int financialYearId, DateTime? asOfDate = null)
                => Task.FromResult(_rows);
        }

        private static ApplicationDbContext CreateDbContext(int companyId = 1, string? dbName = null)
        {
            var options = new DbContextOptionsBuilder<ApplicationDbContext>()
                .UseInMemoryDatabase(databaseName: dbName ?? Guid.NewGuid().ToString())
                .ConfigureWarnings(w => w.Ignore(InMemoryEventId.TransactionIgnoredWarning))
                .Options;

            var mockUser = new MockCurrentUserService { CompanyId = companyId, Role = Roles.Admin };
            return new ApplicationDbContext(options, mockUser);
        }

        [Fact]
        public async Task Bug01_BalanceSheet_ClassifiesLiabilityAccountsCorrectly_AndRejectsMissingFy()
        {
            var dbName = Guid.NewGuid().ToString();
            using (var db1 = CreateDbContext(companyId: 1, dbName: dbName))
            {
                db1.FinancialYears.Add(new FinancialYear
                {
                    Id = 1,
                    CompanyId = 1,
                    YearName = "26-27",
                    StartDate = new DateTime(2026, 4, 1, 0, 0, 0, DateTimeKind.Utc),
                    EndDate = new DateTime(2027, 3, 31, 0, 0, 0, DateTimeKind.Utc),
                    IsCurrent = true
                });
                await db1.SaveChangesAsync();
            }

            using var db = CreateDbContext(companyId: 2, dbName: dbName);
            db.AccountGroups.AddRange(
                new AccountGroup { CompanyId = 2, GroupName = "Bank OD", Nature = "Liability", ParentGroupName = "Current Liabilities", IsActive = true },
                new AccountGroup { CompanyId = 2, GroupName = "Sundry Creditors", Nature = "Liability", ParentGroupName = "Current Liabilities", IsActive = true },
                new AccountGroup { CompanyId = 2, GroupName = "Loans (Liability)", Nature = "Liability", ParentGroupName = "Primary", IsActive = true },
                new AccountGroup { CompanyId = 2, GroupName = "Cash-in-hand", Nature = "Asset", ParentGroupName = "Current Assets", IsActive = true }
            );
            await db.SaveChangesAsync();

            var tbRows = new[]
            {
                new TrialBalanceRowDto { AccountId = 1, AccountCode = "AST001", AccountName = "Cash in Hand", AccountGroup = "Cash-in-hand", ClosingDebit = 10000m, ClosingCredit = 0m },
                new TrialBalanceRowDto { AccountId = 2, AccountCode = "LIB001", AccountName = "Bank Overdraft", AccountGroup = "Bank OD", ClosingDebit = 0m, ClosingCredit = 3000m },
                new TrialBalanceRowDto { AccountId = 3, AccountCode = "LIB002", AccountName = "Cash Credit", AccountGroup = "Bank OD", ClosingDebit = 0m, ClosingCredit = 2000m },
                new TrialBalanceRowDto { AccountId = 4, AccountCode = "LIB003", AccountName = "HDFC Bank Loan", AccountGroup = "Loans (Liability)", ClosingDebit = 0m, ClosingCredit = 2500m },
                new TrialBalanceRowDto { AccountId = 5, AccountCode = "LIB004", AccountName = "Computer World", AccountGroup = "Sundry Creditors", ClosingDebit = 0m, ClosingCredit = 2500m }
            };

            var tb = new StubTrialBalanceService(tbRows);
            var pl = new ProfitAndLossService(tb, db);
            var bs = new BalanceSheetService(tb, pl, db);

            // Missing FY for company 2 must throw instead of silently falling back to company 1's FY #1
            await Assert.ThrowsAsync<InvalidOperationException>(() => bs.GetScheduleIIIBalanceSheetAsync(companyId: 2));

            db.FinancialYears.Add(new FinancialYear
            {
                Id = 2,
                CompanyId = 2,
                YearName = "26-27",
                StartDate = new DateTime(2026, 4, 1, 0, 0, 0, DateTimeKind.Utc),
                EndDate = new DateTime(2027, 3, 31, 0, 0, 0, DateTimeKind.Utc),
                IsCurrent = true
            });
            await db.SaveChangesAsync();

            var report = await bs.GetBalanceSheetAsync(companyId: 2, financialYearId: 2);
            Assert.Equal(10000m, report.TotalAssets);
            Assert.Equal(10000m, report.TotalLiabilities);

            var assetNames = report.Assets.SelectMany(g => g.Accounts).Select(a => a.AccountName).ToList();
            var liabNames = report.Liabilities.SelectMany(g => g.Accounts).Select(a => a.AccountName).ToList();

            Assert.Contains("Cash in Hand", assetNames);
            Assert.DoesNotContain("Bank Overdraft", assetNames);
            Assert.DoesNotContain("Cash Credit", assetNames);
            Assert.DoesNotContain("HDFC Bank Loan", assetNames);
            Assert.DoesNotContain("Computer World", assetNames);

            Assert.Contains("Bank Overdraft", liabNames);
            Assert.Contains("Cash Credit", liabNames);
            Assert.Contains("HDFC Bank Loan", liabNames);
            Assert.Contains("Computer World", liabNames);
        }

        [Fact]
        public async Task Acc01_OrdinaryGlAccountOpeningBalance_PostsAndUpdatesWithoutDoubleCounting()
        {
            using var db = CreateDbContext(companyId: 1);
            db.FinancialYears.Add(new FinancialYear
            {
                Id = 1,
                CompanyId = 1,
                YearName = "26-27",
                StartDate = new DateTime(2026, 4, 1, 0, 0, 0, DateTimeKind.Utc),
                EndDate = new DateTime(2027, 3, 31, 0, 0, 0, DateTimeKind.Utc),
                IsCurrent = true,
                IsClosed = false
            });
            db.AccountGroups.Add(new AccountGroup
            {
                CompanyId = 1,
                GroupName = "Cash-in-hand",
                Nature = "Asset",
                ParentGroupName = "Current Assets",
                IsSystem = true,
                IsActive = true
            });
            await db.SaveChangesAsync();

            var accountService = new AccountService(db, new StubSequenceService());
            var cashAccount = new Account
            {
                CompanyId = 1,
                AccountCode = "CASH-01",
                AccountName = "Petty Cash",
                AccountGroup = "Cash-in-hand",
                Nature = AccountNature.Debit,
                OpeningBalance = 5000m,
                OpeningBalanceType = "Dr",
                IsActive = true
            };

            await accountService.CreateAccountAsync(cashAccount);

            var obJournal = await db.Journals
                .Include(j => j.Lines)
                .FirstOrDefaultAsync(j => j.VoucherNo == $"OB-ACC-{cashAccount.Id}");

            Assert.NotNull(obJournal);
            Assert.Equal("Opening", obJournal!.VoucherType);
            Assert.Equal(JournalStatus.Posted, obJournal.Status);
            Assert.True(obJournal.IsAutoGenerated);
            Assert.Equal(5000m, obJournal.Lines!.Sum(l => l.Debit));
            Assert.Equal(5000m, obJournal.Lines!.Sum(l => l.Credit));

            var tbService = new TrialBalanceService(db);
            var tbBefore = (await tbService.GetTrialBalanceAsync(1, 1)).ToList();
            var cashRowBefore = tbBefore.Single(r => r.AccountId == cashAccount.Id);
            Assert.Equal(5000m, cashRowBefore.ClosingDebit ?? 0m);
            Assert.Equal(0m, cashRowBefore.ClosingCredit ?? 0m);

            // Update opening balance from 5000 to 8000 -> must reverse old OB and post new 8000 without double-counting
            await accountService.UpdateAccountAsync(cashAccount, new AccountDto
            {
                Id = cashAccount.Id,
                AccountCode = cashAccount.AccountCode,
                AccountName = cashAccount.AccountName,
                AccountGroup = cashAccount.AccountGroup,
                IsActive = true,
                OpeningBalance = 8000m,
                OpeningBalanceType = "Dr"
            });

            var tbAfter = (await tbService.GetTrialBalanceAsync(1, 1)).ToList();
            var cashRowAfter = tbAfter.Single(r => r.AccountId == cashAccount.Id);
            Assert.Equal(8000m, cashRowAfter.ClosingDebit ?? 0m);
            Assert.Equal(0m, cashRowAfter.ClosingCredit ?? 0m);

            var eqRowAfter = tbAfter.Single(r => r.AccountCode == "EQ-OBE");
            Assert.Equal(0m, eqRowAfter.ClosingDebit ?? 0m);
            Assert.Equal(8000m, eqRowAfter.ClosingCredit ?? 0m);
        }

        [Fact]
        public async Task Inv01_StockStatement_CountsStockTransferOutward_SoBalanceReconciles()
        {
            using var db = CreateDbContext(companyId: 1);
            var fromDate = new DateTime(2026, 5, 1, 0, 0, 0, DateTimeKind.Utc);
            var toDate = new DateTime(2026, 5, 31, 23, 59, 59, DateTimeKind.Utc);

            var product = new Product
            {
                Id = 1,
                CompanyId = 1,
                ProductCode = "P001",
                ProductName = "Widget A",
                Category = "General",
                Unit = "PCS",
                IsStockItem = true,
                IsActive = true
            };
            db.Products.Add(product);

            var sourceLayer = new InventoryLayer
            {
                Id = 10,
                CompanyId = 1,
                WarehouseId = 1,
                FinancialYearId = 1,
                ProductId = 1,
                OriginalQty = 10m,
                RemainingQty = 6m,
                CostPrice = 100m,
                LayerDate = new DateTime(2026, 4, 15, 0, 0, 0, DateTimeKind.Utc)
            };
            var transfer = new StockTransfer
            {
                Id = 100,
                CompanyId = 1,
                FinancialYearId = 1,
                TransferNo = "ST-001",
                TransferDate = new DateTime(2026, 5, 10, 0, 0, 0, DateTimeKind.Utc),
                Status = "Posted"
            };
            var transferLine = new StockTransferLine
            {
                Id = 101,
                CompanyId = 1,
                StockTransferId = 100,
                ProductId = 1,
                FromWarehouseId = 1,
                ToWarehouseId = 2,
                Quantity = 4m,
                StockTransfer = transfer
            };
            var destLayer = new InventoryLayer
            {
                Id = 11,
                CompanyId = 1,
                WarehouseId = 2,
                FinancialYearId = 1,
                ProductId = 1,
                OriginalQty = 4m,
                RemainingQty = 4m,
                CostPrice = 100m,
                LayerDate = transfer.TransferDate,
                StockTransferLineId = 101
            };
            var alloc = new FIFOAllocation
            {
                Id = 200,
                CompanyId = 1,
                InventoryLayerId = 10,
                StockTransferLineId = 101,
                Quantity = 4m,
                CostPrice = 100m
            };

            db.InventoryLayers.AddRange(sourceLayer, destLayer);
            db.StockTransfers.Add(transfer);
            db.StockTransferLines.Add(transferLine);
            db.FIFOAllocations.Add(alloc);
            await db.SaveChangesAsync();

            var svc = new StockStatementService(db);
            var rows = (await svc.GetStockStatementAsync(1, fromDate, toDate)).ToList();
            var row = Assert.Single(rows);

            Assert.Equal(10m, row.OpeningQty);
            Assert.Equal(4m, row.InwardQty);
            Assert.Equal(4m, row.OutwardQty);
            Assert.Equal(10m, row.ClosingQty);
            Assert.Equal(1000m, row.ClosingValue);
        }

        [Fact]
        public async Task Acc03AndMas01_CustomGroupNatureExpense_ClassifiesIntoPnL_AndRenameSyncsAccounts()
        {
            using var db = CreateDbContext(companyId: 1);
            var group = new AccountGroup
            {
                Id = 50,
                CompanyId = 1,
                GroupName = "Marketing Spends",
                Nature = "Expense",
                ParentGroupName = "Indirect Expenses",
                IsSystem = false,
                IsActive = true
            };
            var mktAccount = new Account
            {
                Id = 500,
                CompanyId = 1,
                AccountCode = "EXP-MKT",
                AccountName = "Digital Ads",
                AccountGroup = "Marketing Spends",
                Nature = AccountNature.Debit,
                IsActive = true
            };
            var cashAccount = new Account
            {
                Id = 501,
                CompanyId = 1,
                AccountCode = "CASH-01",
                AccountName = "Cash",
                AccountGroup = "Cash-in-hand",
                Nature = AccountNature.Debit,
                IsActive = true
            };
            db.AccountGroups.Add(group);
            db.Accounts.AddRange(mktAccount, cashAccount);
            await db.SaveChangesAsync();

            var tb = new StubTrialBalanceService(new[]
            {
                new TrialBalanceRowDto { AccountId = 500, AccountCode = "EXP-MKT", AccountName = "Digital Ads", AccountGroup = "Marketing Spends", ClosingDebit = 1200m, ClosingCredit = 0m },
                new TrialBalanceRowDto { AccountId = 501, AccountCode = "CASH-01", AccountName = "Cash", AccountGroup = "Cash-in-hand", ClosingDebit = 0m, ClosingCredit = 1200m }
            });

            var plService = new ProfitAndLossService(tb, db);
            var pl = await plService.GetProfitAndLossAsync(1, 1);

            Assert.Equal(1200m, pl.TotalIndirectExpense);
            Assert.Equal(1200m, pl.NetLoss);
            Assert.Contains(pl.IndirectExpenses, g => g.GroupName == "Marketing Spends" && g.TotalAmount == 1200m);

            var bsService = new BalanceSheetService(tb, plService, db);
            var bs = await bsService.GetBalanceSheetAsync(1, 1);
            var assetNames = bs.Assets.SelectMany(g => g.Accounts).Select(a => a.AccountName).ToList();
            Assert.DoesNotContain("Digital Ads", assetNames);

            // Rename AccountGroup -> linked Account.AccountGroup must update in same transaction
            var accountService = new AccountService(db, new StubSequenceService());
            var updatedGroup = await accountService.UpdateAccountGroupAsync(50, 1, new AccountGroupCreateUpdateDto
            {
                GroupName = "Growth & Marketing",
                Nature = "Expense",
                ParentGroupName = "Indirect Expenses"
            });

            Assert.NotNull(updatedGroup);
            Assert.Equal("Growth & Marketing", updatedGroup!.GroupName);
            var reloadedAccount = await db.Accounts.AsNoTracking().FirstAsync(a => a.Id == 500);
            Assert.Equal("Growth & Marketing", reloadedAccount.AccountGroup);
        }

        [Fact]
        public async Task Bug02_Gstr1Summary_NetsSalesReturnCreditNotes_AndReconcilesWithGstr3b()
        {
            using var db = CreateDbContext(companyId: 1);
            var invDate = new DateTime(2026, 6, 15, 0, 0, 0, DateTimeKind.Utc);

            db.Invoices.AddRange(
                new Invoice
                {
                    Id = 1,
                    CompanyId = 1,
                    FinancialYearId = 1,
                    InvoiceType = "Sales",
                    InvoiceNo = "INV-001",
                    InvoiceDate = invDate,
                    GrossAmount = 1000m,
                    TaxAmount = 180m,
                    CGSTAmount = 90m,
                    SGSTAmount = 90m,
                    NetAmount = 1180m,
                    Items = new List<InvoiceItem>
                    {
                        new InvoiceItem { TaxableAmount = 1000m, CGSTAmount = 90m, SGSTAmount = 90m, IGSTAmount = 0m, CessAmount = 0m }
                    }
                },
                new Invoice
                {
                    Id = 2,
                    CompanyId = 1,
                    FinancialYearId = 1,
                    InvoiceType = "SalesReturn",
                    InvoiceNo = "CN-001",
                    InvoiceDate = invDate,
                    GrossAmount = 200m,
                    TaxAmount = 36m,
                    CGSTAmount = 18m,
                    SGSTAmount = 18m,
                    NetAmount = 236m,
                    Items = new List<InvoiceItem>
                    {
                        new InvoiceItem { TaxableAmount = 200m, CGSTAmount = 18m, SGSTAmount = 18m, IGSTAmount = 0m, CessAmount = 0m }
                    }
                }
            );
            await db.SaveChangesAsync();

            var gstService = new GstReportService(db);
            var gstr1 = await gstService.GetGstr1SummaryAsync(1, 2026, 6);
            var gstr3b = await gstService.GetGstr3bSummaryAsync(1, 2026, 6);

            Assert.Equal(2, gstr1.InvoiceCount);
            Assert.Equal(800m, gstr1.TotalTaxableValue);
            Assert.Equal(72m, gstr1.TotalCGST);
            Assert.Equal(72m, gstr1.TotalSGST);
            Assert.Equal(gstr3b.OutwardTaxableValue, gstr1.TotalTaxableValue);
            Assert.Equal(gstr3b.OutwardCGST, gstr1.TotalCGST);
            Assert.Equal(gstr3b.OutwardSGST, gstr1.TotalSGST);
            Assert.Equal(gstr3b.OutwardIGST, gstr1.TotalIGST);
            Assert.Equal(gstr3b.OutwardCess, gstr1.TotalCess);
        }

        [Fact]
        public async Task Acc02Bug04Bug09_JournalLineReparentingAndVoucherGuards_AreEnforced()
        {
            using var db = CreateDbContext(companyId: 1);
            db.FinancialYears.AddRange(
                new FinancialYear
                {
                    Id = 1,
                    CompanyId = 1,
                    YearName = "25-26",
                    StartDate = new DateTime(2025, 4, 1, 0, 0, 0, DateTimeKind.Utc),
                    EndDate = new DateTime(2026, 3, 31, 0, 0, 0, DateTimeKind.Utc),
                    IsCurrent = false,
                    IsClosed = true
                },
                new FinancialYear
                {
                    Id = 2,
                    CompanyId = 1,
                    YearName = "26-27",
                    StartDate = new DateTime(2026, 4, 1, 0, 0, 0, DateTimeKind.Utc),
                    EndDate = new DateTime(2027, 3, 31, 0, 0, 0, DateTimeKind.Utc),
                    IsCurrent = true,
                    IsClosed = false
                }
            );
            db.Accounts.AddRange(
                new Account { Id = 1, CompanyId = 1, AccountCode = "A1", AccountName = "Cash", AccountGroup = "Cash-in-hand", IsActive = true },
                new Account { Id = 2, CompanyId = 1, AccountCode = "A2", AccountName = "Sales", AccountGroup = "Sales Accounts", IsActive = true }
            );
            var postedJournal = new Journal
            {
                Id = 10,
                CompanyId = 1,
                FinancialYearId = 2,
                VoucherType = "Journal",
                VoucherNo = "JV-001",
                VoucherDate = new DateTime(2026, 5, 1, 0, 0, 0, DateTimeKind.Utc),
                Status = JournalStatus.Posted,
                Lines = new List<JournalLine>
                {
                    new JournalLine { Id = 101, CompanyId = 1, AccountId = 1, Debit = 500m, Credit = 0m },
                    new JournalLine { Id = 102, CompanyId = 1, AccountId = 2, Debit = 0m, Credit = 500m }
                }
            };
            var draftJournal = new Journal
            {
                Id = 11,
                CompanyId = 1,
                FinancialYearId = 2,
                VoucherType = "Journal",
                VoucherNo = "JV-002",
                VoucherDate = new DateTime(2026, 5, 2, 0, 0, 0, DateTimeKind.Utc),
                Status = JournalStatus.Draft,
                Lines = new List<JournalLine>
                {
                    new JournalLine { Id = 103, CompanyId = 1, AccountId = 1, Debit = 100m, Credit = 0m },
                    new JournalLine { Id = 104, CompanyId = 1, AccountId = 2, Debit = 0m, Credit = 100m }
                }
            };
            var autoSalesJournal = new Journal
            {
                Id = 12,
                CompanyId = 1,
                FinancialYearId = 2,
                VoucherType = "Sales",
                VoucherNo = "SAL-001",
                VoucherDate = new DateTime(2026, 5, 3, 0, 0, 0, DateTimeKind.Utc),
                Status = JournalStatus.Posted,
                IsAutoGenerated = true,
                Lines = new List<JournalLine>
                {
                    new JournalLine { Id = 105, CompanyId = 1, AccountId = 1, Debit = 100m, Credit = 0m },
                    new JournalLine { Id = 106, CompanyId = 1, AccountId = 2, Debit = 0m, Credit = 100m }
                }
            };
            var closedFyPostedJournal = new Journal
            {
                Id = 13,
                CompanyId = 1,
                FinancialYearId = 1,
                VoucherType = "Journal",
                VoucherNo = "JV-OLD",
                VoucherDate = new DateTime(2025, 6, 1, 0, 0, 0, DateTimeKind.Utc),
                Status = JournalStatus.Posted,
                Lines = new List<JournalLine>
                {
                    new JournalLine { Id = 107, CompanyId = 1, AccountId = 1, Debit = 200m, Credit = 0m },
                    new JournalLine { Id = 108, CompanyId = 1, AccountId = 2, Debit = 0m, Credit = 200m }
                }
            };
            db.Journals.AddRange(postedJournal, draftJournal, autoSalesJournal, closedFyPostedJournal);
            await db.SaveChangesAsync();

            // 1. Re-parenting a JournalLine out of a Posted journal into a Draft journal must be blocked
            var lineToMove = await db.JournalLines.FirstAsync(l => l.Id == 101);
            lineToMove.JournalId = 11;
            await Assert.ThrowsAsync<InvalidOperationException>(() => db.SaveChangesAsync());
            db.Entry(lineToMove).State = EntityState.Unchanged;

            var voucherService = new VoucherService(db, new StubSequenceService(), new StubPeriodLockService());
            var baseDto = new VoucherCreateUpdateDto
            {
                CompanyId = 1,
                FinancialYearId = 2,
                VoucherDate = new DateTime(2026, 5, 5, 0, 0, 0, DateTimeKind.Utc),
                VoucherType = "Journal",
                Narration = "Test",
                Lines = new List<VoucherLineDto>()
            };

            // 2. Negative line rejected
            baseDto.Lines = new List<VoucherLineDto>
            {
                new() { AccountId = 1, Debit = -100m, Credit = 0m },
                new() { AccountId = 2, Debit = 0m, Credit = -100m }
            };
            await Assert.ThrowsAsync<InvalidOperationException>(() => voucherService.CreateVoucherAsync(baseDto, "admin"));

            // 3. Dual-sided line rejected
            baseDto.Lines = new List<VoucherLineDto>
            {
                new() { AccountId = 1, Debit = 100m, Credit = 50m },
                new() { AccountId = 2, Debit = 0m, Credit = 50m }
            };
            await Assert.ThrowsAsync<InvalidOperationException>(() => voucherService.CreateVoucherAsync(baseDto, "admin"));

            // 4. Zero-value line rejected
            baseDto.Lines = new List<VoucherLineDto>
            {
                new() { AccountId = 1, Debit = 100m, Credit = 0m },
                new() { AccountId = 2, Debit = 0m, Credit = 100m },
                new() { AccountId = 1, Debit = 0m, Credit = 0m }
            };
            await Assert.ThrowsAsync<InvalidOperationException>(() => voucherService.CreateVoucherAsync(baseDto, "admin"));

            // 5. Reversing auto-generated Sales journal blocked
            await Assert.ThrowsAsync<InvalidOperationException>(() =>
                voucherService.ReverseVoucherAsync(12, "Mistake", null, 1, "admin"));

            // 6. Reversing into a closed FY blocked
            await Assert.ThrowsAsync<InvalidOperationException>(() =>
                voucherService.ReverseVoucherAsync(13, "Correction", new DateTime(2025, 7, 1, 0, 0, 0, DateTimeKind.Utc), 1, "admin"));
        }
    }
}
