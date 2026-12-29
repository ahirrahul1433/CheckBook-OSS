using CheckBook.Application.Accounting.DTOs;
using CheckBook.Application.Sales.DTOs;
using CheckBook.Domain.Accounting;
using CheckBook.Domain.Common.Exceptions;
using CheckBook.Domain.Masters;
using CheckBook.Domain.Sales;
using CheckBook.Domain.Taxation;
using CheckBook.Infrastructure.Accounting.Services;
using CheckBook.Infrastructure.Masters.Services;
using CheckBook.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Xunit;

namespace CheckBook.Tests.Unit.Services
{
    public class V16P0AccountingIntegrityTests
    {
        private static ApplicationDbContext CreateDbContext()
        {
            var options = new DbContextOptionsBuilder<ApplicationDbContext>()
                .UseInMemoryDatabase(databaseName: Guid.NewGuid().ToString())
                .ConfigureWarnings(w => w.Ignore(InMemoryEventId.TransactionIgnoredWarning))
                .Options;

            var db = new ApplicationDbContext(options, new MockCurrentUserService());
            db.Companies.Add(new Company
            {
                Id = 1,
                CompanyCode = "V16P0",
                CompanyName = "V16 P0 Integrity Co",
                StateCode = "24",
                IsActive = true,
                RegistrationType = RegistrationType.Regular
            });
            db.FinancialYears.Add(new FinancialYear
            {
                Id = 1,
                CompanyId = 1,
                YearName = "2026-27",
                StartDate = new DateTime(2026, 4, 1, 0, 0, 0, DateTimeKind.Utc),
                EndDate = new DateTime(2027, 3, 31, 0, 0, 0, DateTimeKind.Utc),
                IsCurrent = true,
                IsClosed = false
            });
            db.SaveChanges();
            return db;
        }

        [Fact]
        public async Task GetPartyBalanceAsync_ReversedPair_NetsToZeroAndMatchesLedgerAndTrialBalance()
        {
            await using var db = CreateDbContext();
            var partyAccount = new Account
            {
                Id = 10,
                CompanyId = 1,
                AccountCode = "PTY-10",
                AccountName = "Alpha Traders",
                AccountGroup = "Sundry Debtors",
                Nature = AccountNature.Debit,
                IsActive = true
            };
            var salesAccount = new Account
            {
                Id = 11,
                CompanyId = 1,
                AccountCode = "SAL-11",
                AccountName = "Sales",
                AccountGroup = "Direct Incomes",
                Nature = AccountNature.Credit,
                IsActive = true
            };
            var party = new Party
            {
                Id = 20,
                CompanyId = 1,
                PartyName = "Alpha Traders",
                PartyType = "Customer",
                AccountId = 10,
                IsActive = true
            };
            db.Accounts.AddRange(partyAccount, salesAccount);
            db.Parties.Add(party);

            var originalJournal = new Journal
            {
                Id = 101,
                CompanyId = 1,
                FinancialYearId = 1,
                VoucherDate = new DateTime(2026, 4, 5, 0, 0, 0, DateTimeKind.Utc),
                VoucherType = "Sales",
                VoucherNo = "SAL-1",
                Status = JournalStatus.Reversed,
                Lines =
                [
                    new JournalLine { Id = 1, CompanyId = 1, AccountId = 10, Debit = 1200m, Credit = 0m },
                    new JournalLine { Id = 2, CompanyId = 1, AccountId = 11, Debit = 0m, Credit = 1200m }
                ]
            };

            var reversalJournal = new Journal
            {
                Id = 102,
                CompanyId = 1,
                FinancialYearId = 1,
                VoucherDate = new DateTime(2026, 4, 5, 0, 0, 0, DateTimeKind.Utc),
                VoucherType = "Sales",
                VoucherNo = "REV-SAL-1",
                Status = JournalStatus.Posted,
                IsReversal = true,
                ReversedJournalId = 101,
                Lines =
                [
                    new JournalLine { Id = 3, CompanyId = 1, AccountId = 10, Debit = 0m, Credit = 1200m },
                    new JournalLine { Id = 4, CompanyId = 1, AccountId = 11, Debit = 1200m, Credit = 0m }
                ]
            };

            db.Journals.AddRange(originalJournal, reversalJournal);
            await db.SaveChangesAsync();

            var partyService = new PartyService(db);
            var ledgerService = new LedgerService(db);
            var trialBalanceService = new TrialBalanceService(db);

            var balance = await partyService.GetPartyBalanceAsync(20, 1);
            var ledger = await ledgerService.GetLedgerAsync(1, 1, 10);
            var trialBalance = await trialBalanceService.GetTrialBalanceAsync(1, 1);

            Assert.NotNull(balance);
            Assert.Equal(0m, balance!.ClosingBalance);
            Assert.Equal("DB", balance.BalanceType);
            Assert.Equal(0m, ledger.ClosingBalance);
            var tbRow = Assert.Single(trialBalance, row => row.AccountId == 10);
            Assert.Null(tbRow.ClosingDebit);
            Assert.Null(tbRow.ClosingCredit);
        }

        [Fact]
        public async Task GetPartyBalanceBeforeInvoiceAsync_WhenInvoiceBelongsToDifferentParty_Throws404BusinessException()
        {
            await using var db = CreateDbContext();
            db.Parties.AddRange(
                new Party { Id = 20, CompanyId = 1, PartyName = "Party A", PartyType = "Customer", AccountId = 10, IsActive = true },
                new Party { Id = 21, CompanyId = 1, PartyName = "Party B", PartyType = "Customer", AccountId = 12, IsActive = true });
            db.Invoices.Add(new Invoice
            {
                Id = 201,
                CompanyId = 1,
                FinancialYearId = 1,
                PartyId = 21,
                InvoiceType = "Sales",
                InvoiceNo = "SAL-201",
                InvoiceDate = new DateTime(2026, 4, 5, 0, 0, 0, DateTimeKind.Utc),
                NetAmount = 500m
            });
            await db.SaveChangesAsync();

            var partyService = new PartyService(db);
            var ex = await Assert.ThrowsAsync<BusinessException>(() =>
                partyService.GetPartyBalanceBeforeInvoiceAsync(20, 201, 1));

            Assert.Equal(404, ex.HttpStatusCode);
            Assert.Equal("INVOICE_NOT_FOUND", ex.ErrorCode);
        }

        [Fact]
        public async Task GetPartyBalanceBeforeInvoiceAsync_CancelledInvoiceWithSameDayReversal_ReturnsExactPreInvoiceBalance()
        {
            await using var db = CreateDbContext();
            db.Accounts.AddRange(
                new Account { Id = 10, CompanyId = 1, AccountCode = "PTY-10", AccountName = "Beta Traders", AccountGroup = "Sundry Debtors", Nature = AccountNature.Debit, IsActive = true },
                new Account { Id = 11, CompanyId = 1, AccountCode = "SAL-11", AccountName = "Sales", AccountGroup = "Direct Incomes", Nature = AccountNature.Credit, IsActive = true });
            db.Parties.Add(new Party
            {
                Id = 20,
                CompanyId = 1,
                PartyName = "Beta Traders",
                PartyType = "Customer",
                AccountId = 10,
                IsActive = true
            });

            // Opening balance: 500 DR
            var openingJournal = new Journal
            {
                Id = 100,
                CompanyId = 1,
                FinancialYearId = 1,
                VoucherDate = new DateTime(2026, 4, 1, 0, 0, 0, DateTimeKind.Utc),
                VoucherType = "Opening",
                VoucherNo = "OB-1",
                Status = JournalStatus.Posted,
                IsOpening = true,
                Lines =
                [
                    new JournalLine { Id = 1, CompanyId = 1, AccountId = 10, Debit = 500m, Credit = 0m },
                    new JournalLine { Id = 2, CompanyId = 1, AccountId = 11, Debit = 0m, Credit = 500m }
                ]
            };

            // Cancelled invoice journal on 2026-04-10 (Status = Reversed)
            var cancelledInvoiceJournal = new Journal
            {
                Id = 101,
                CompanyId = 1,
                FinancialYearId = 1,
                VoucherDate = new DateTime(2026, 4, 10, 0, 0, 0, DateTimeKind.Utc),
                VoucherType = "Sales",
                VoucherNo = "SAL-101",
                Status = JournalStatus.Reversed,
                Lines =
                [
                    new JournalLine { Id = 3, CompanyId = 1, AccountId = 10, Debit = 1000m, Credit = 0m },
                    new JournalLine { Id = 4, CompanyId = 1, AccountId = 11, Debit = 0m, Credit = 1000m }
                ]
            };

            // Same-day reversal journal on 2026-04-10 (Status = Posted, higher Id)
            var sameDayReversalJournal = new Journal
            {
                Id = 102,
                CompanyId = 1,
                FinancialYearId = 1,
                VoucherDate = new DateTime(2026, 4, 10, 0, 0, 0, DateTimeKind.Utc),
                VoucherType = "Sales",
                VoucherNo = "REV-SAL-101",
                Status = JournalStatus.Posted,
                IsReversal = true,
                ReversedJournalId = 101,
                Lines =
                [
                    new JournalLine { Id = 5, CompanyId = 1, AccountId = 10, Debit = 0m, Credit = 1000m },
                    new JournalLine { Id = 6, CompanyId = 1, AccountId = 11, Debit = 1000m, Credit = 0m }
                ]
            };

            db.Journals.AddRange(openingJournal, cancelledInvoiceJournal, sameDayReversalJournal);
            db.Invoices.Add(new Invoice
            {
                Id = 201,
                CompanyId = 1,
                FinancialYearId = 1,
                PartyId = 20,
                JournalId = 101,
                InvoiceType = "Sales",
                InvoiceNo = "SAL-101",
                InvoiceDate = new DateTime(2026, 4, 10, 0, 0, 0, DateTimeKind.Utc),
                NetAmount = 1000m,
                IsCancelled = true
            });
            await db.SaveChangesAsync();

            var partyService = new PartyService(db);
            var beforeCancelled = await partyService.GetPartyBalanceBeforeInvoiceAsync(20, 201, 1);

            Assert.Equal(500m, beforeCancelled.ClosingBalance);
            Assert.Equal("DB", beforeCancelled.BalanceType);
        }

        [Fact]
        public async Task VoucherService_RejectsInactiveAccountOnCreateAndPost_AllowsReverseAfterDeactivation()
        {
            await using var db = CreateDbContext();
            var cashAccount = new Account
            {
                Id = 10,
                CompanyId = 1,
                AccountCode = "CASH",
                AccountName = "Cash",
                AccountGroup = "Cash-in-Hand",
                Nature = AccountNature.Debit,
                IsActive = true
            };
            var expenseAccount = new Account
            {
                Id = 11,
                CompanyId = 1,
                AccountCode = "EXP",
                AccountName = "Office Expense",
                AccountGroup = "Indirect Expenses",
                Nature = AccountNature.Debit,
                IsActive = false
            };
            var activeExpenseAccount = new Account
            {
                Id = 12,
                CompanyId = 1,
                AccountCode = "EXP2",
                AccountName = "Travel Expense",
                AccountGroup = "Indirect Expenses",
                Nature = AccountNature.Debit,
                IsActive = true
            };
            db.Accounts.AddRange(cashAccount, expenseAccount, activeExpenseAccount);
            await db.SaveChangesAsync();

            var voucherService = new VoucherService(db, new MockSequenceService(), new MockPeriodLockService());
            var voucherDate = new DateTime(2026, 4, 15, 0, 0, 0, DateTimeKind.Utc);

            // 1. Creating a voucher targeting an inactive account fails
            var inactiveDto = new VoucherCreateUpdateDto
            {
                CompanyId = 1,
                FinancialYearId = 1,
                VoucherDate = voucherDate,
                VoucherType = "Payment",
                Narration = "Inactive account test",
                Lines =
                [
                    new VoucherLineDto { AccountId = 11, Debit = 250m, Credit = 0m },
                    new VoucherLineDto { AccountId = 10, Debit = 0m, Credit = 250m }
                ]
            };

            var createEx = await Assert.ThrowsAsync<BusinessException>(() =>
                voucherService.CreateVoucherAsync(inactiveDto, "tester"));
            Assert.Equal(400, createEx.HttpStatusCode);
            Assert.Equal("ACCOUNT_INACTIVE", createEx.ErrorCode);

            // 2. Creating a draft with active account succeeds, then deactivating blocks posting
            var validDto = new VoucherCreateUpdateDto
            {
                CompanyId = 1,
                FinancialYearId = 1,
                VoucherDate = voucherDate,
                VoucherType = "Payment",
                Narration = "Deactivate before post",
                Lines =
                [
                    new VoucherLineDto { AccountId = 12, Debit = 300m, Credit = 0m },
                    new VoucherLineDto { AccountId = 10, Debit = 0m, Credit = 300m }
                ]
            };

            var draft = await voucherService.CreateVoucherAsync(validDto, "tester");
            activeExpenseAccount.IsActive = false;
            await db.SaveChangesAsync();

            var postEx = await Assert.ThrowsAsync<BusinessException>(() =>
                voucherService.PostVoucherAsync(draft.Id, 1, "tester"));
            Assert.Equal(400, postEx.HttpStatusCode);
            Assert.Equal("ACCOUNT_INACTIVE", postEx.ErrorCode);

            // 3. Re-activate, post, then deactivate: ReverseVoucherAsync must still succeed
            activeExpenseAccount.IsActive = true;
            await db.SaveChangesAsync();
            var posted = await voucherService.PostVoucherAsync(draft.Id, 1, "tester");

            activeExpenseAccount.IsActive = false;
            await db.SaveChangesAsync();

            var reversed = await voucherService.ReverseVoucherAsync(posted.Id, "Audit correction", null, 1, "tester");
            Assert.Equal(JournalStatus.Posted.ToString(), reversed.Status);
        }

        [Fact]
        public async Task CreateAndUpdatePartyAsync_MaintainsOpeningBalanceConsistencyAcrossServices()
        {
            await using var db = CreateDbContext();
            var partyService = new PartyService(db);
            var ledgerService = new LedgerService(db);
            var trialBalanceService = new TrialBalanceService(db);

            var created = await partyService.CreatePartyAsync(new PartyCreateDto
            {
                CompanyId = 1,
                PartyName = "Gamma Enterprises",
                PartyType = "Customer",
                MobileNo = "9876543210",
                RegistrationType = RegistrationType.Regular,
                OpeningBalance = 1500m,
                OpeningBalanceType = "Dr"
            }, "tester");

            var balanceAfterCreate = await partyService.GetPartyBalanceAsync(created.Id, 1);
            var ledgerAfterCreate = await ledgerService.GetLedgerAsync(1, 1, created.AccountId);
            var tbAfterCreate = await trialBalanceService.GetTrialBalanceAsync(1, 1);
            var tbRowAfterCreate = Assert.Single(tbAfterCreate, r => r.AccountId == created.AccountId);

            Assert.NotNull(balanceAfterCreate);
            Assert.Equal(1500m, balanceAfterCreate!.ClosingBalance);
            Assert.Equal("DB", balanceAfterCreate.BalanceType);
            Assert.Equal(1500m, ledgerAfterCreate.OpeningBalance);
            Assert.Equal(1500m, ledgerAfterCreate.ClosingBalance);
            Assert.Equal(1500m, tbRowAfterCreate.OpeningDebit);
            Assert.Equal(1500m, tbRowAfterCreate.ClosingDebit);

            // Update opening balance to 2200 Cr and verify single OB journal without double-counting
            await partyService.UpdatePartyAsync(created.Id, new PartyCreateDto
            {
                CompanyId = 1,
                PartyName = "Gamma Enterprises",
                PartyType = "Customer",
                MobileNo = "9876543210",
                RegistrationType = RegistrationType.Regular,
                OpeningBalance = 2200m,
                OpeningBalanceType = "Cr"
            }, "tester2");

            var activeObJournalCount = await db.Journals.CountAsync(j =>
                j.CompanyId == 1 &&
                j.IsOpening &&
                j.Status == JournalStatus.Posted &&
                !j.IsReversal &&
                j.VoucherNo.StartsWith($"OB-PTY-{created.Id}"));
            Assert.Equal(1, activeObJournalCount);

            var balanceAfterUpdate = await partyService.GetPartyBalanceAsync(created.Id, 1);
            var ledgerAfterUpdate = await ledgerService.GetLedgerAsync(1, 1, created.AccountId);
            var tbAfterUpdate = await trialBalanceService.GetTrialBalanceAsync(1, 1);
            var tbRowAfterUpdate = Assert.Single(tbAfterUpdate, r => r.AccountId == created.AccountId);

            Assert.NotNull(balanceAfterUpdate);
            Assert.Equal(2200m, balanceAfterUpdate!.ClosingBalance);
            Assert.Equal("CR", balanceAfterUpdate.BalanceType);
            Assert.Equal(2200m, ledgerAfterUpdate.OpeningBalance);
            Assert.Equal("Cr", ledgerAfterUpdate.OpeningBalanceType);
            Assert.Equal(2200m, ledgerAfterUpdate.ClosingBalance);
            Assert.Equal(2200m, tbRowAfterUpdate.OpeningCredit);
            Assert.Equal(2200m, tbRowAfterUpdate.ClosingCredit);
        }
    }
}
