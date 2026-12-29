using CheckBook.Domain.Accounting;
using CheckBook.Domain.Common.Exceptions;
using CheckBook.Domain.Masters;
using CheckBook.Domain.Sales;
using CheckBook.Domain.Taxation;
using CheckBook.Infrastructure.Masters.Services;
using CheckBook.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using System;
using System.Threading.Tasks;
using Xunit;

namespace CheckBook.Tests
{
    public class PartyBalanceBeforeInvoiceTests
    {
        private static ApplicationDbContext CreateDbContext(string dbName)
        {
            var options = new DbContextOptionsBuilder<ApplicationDbContext>()
                .UseInMemoryDatabase(databaseName: dbName)
                .ConfigureWarnings(w => w.Ignore(Microsoft.EntityFrameworkCore.Diagnostics.InMemoryEventId.TransactionIgnoredWarning))
                .Options;
            var db = new ApplicationDbContext(options, new MockCurrentUserService());
            db.Companies.Add(new Company
            {
                Id = 1,
                CompanyCode = "HISTBAL",
                CompanyName = "Historical Balance Co",
                StateCode = "24",
                IsActive = true,
                RegistrationType = RegistrationType.Regular
            });
            db.SaveChanges();
            return db;
        }

        [Fact]
        public async Task GetPartyBalanceBeforeInvoiceAsync_ReturnsExactHistoricalBalanceUnaffectedByLaterTransactions()
        {
            await using var db = CreateDbContext(Guid.NewGuid().ToString());
            var account = new Account
            {
                Id = 10,
                CompanyId = 1,
                AccountCode = "PTY-10",
                AccountName = "Patel Traders",
                AccountGroup = "Sundry Debtors",
                Nature = AccountNature.Debit,
                IsActive = true
            };
            var offsetAccount = new Account
            {
                Id = 11,
                CompanyId = 1,
                AccountCode = "OFFSET-11",
                AccountName = "Sales / Cash Offset",
                AccountGroup = "Direct Incomes",
                Nature = AccountNature.Credit,
                IsActive = true
            };
            var party = new Party
            {
                Id = 20,
                CompanyId = 1,
                PartyName = "Patel Traders",
                PartyType = "Customer",
                AccountId = 10,
                IsActive = true
            };
            db.Accounts.AddRange(account, offsetAccount);
            db.Parties.Add(party);

            // Opening balance journal: 500 DR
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
                    new JournalLine { Id = 1, AccountId = 10, Debit = 500m, Credit = 0m },
                    new JournalLine { Id = 11, AccountId = 11, Debit = 0m, Credit = 500m }
                ]
            };

            // Invoice #1: 1000 DR on 2026-04-05
            var inv1Journal = new Journal
            {
                Id = 101,
                CompanyId = 1,
                FinancialYearId = 1,
                VoucherDate = new DateTime(2026, 4, 5, 0, 0, 0, DateTimeKind.Utc),
                VoucherType = "Sales",
                VoucherNo = "SAL-1",
                Status = JournalStatus.Posted,
                Lines =
                [
                    new JournalLine { Id = 2, AccountId = 10, Debit = 1000m, Credit = 0m },
                    new JournalLine { Id = 12, AccountId = 11, Debit = 0m, Credit = 1000m }
                ]
            };

            // Receipt payment: 400 CR on 2026-04-07
            var receiptJournal = new Journal
            {
                Id = 102,
                CompanyId = 1,
                FinancialYearId = 1,
                VoucherDate = new DateTime(2026, 4, 7, 0, 0, 0, DateTimeKind.Utc),
                VoucherType = "Receipt",
                VoucherNo = "RCP-1",
                Status = JournalStatus.Posted,
                Lines =
                [
                    new JournalLine { Id = 3, AccountId = 10, Debit = 0m, Credit = 400m },
                    new JournalLine { Id = 13, AccountId = 11, Debit = 400m, Credit = 0m }
                ]
            };

            // Invoice #2: 600 DR on 2026-04-10
            var inv2Journal = new Journal
            {
                Id = 103,
                CompanyId = 1,
                FinancialYearId = 1,
                VoucherDate = new DateTime(2026, 4, 10, 0, 0, 0, DateTimeKind.Utc),
                VoucherType = "Sales",
                VoucherNo = "SAL-2",
                Status = JournalStatus.Posted,
                Lines =
                [
                    new JournalLine { Id = 4, AccountId = 10, Debit = 600m, Credit = 0m },
                    new JournalLine { Id = 14, AccountId = 11, Debit = 0m, Credit = 600m }
                ]
            };

            db.Journals.AddRange(openingJournal, inv1Journal, receiptJournal, inv2Journal);

            var invoice1 = new Invoice
            {
                Id = 201,
                CompanyId = 1,
                FinancialYearId = 1,
                PartyId = 20,
                JournalId = 101,
                InvoiceType = "Sales",
                InvoiceNo = "SAL-1",
                InvoiceDate = new DateTime(2026, 4, 5, 0, 0, 0, DateTimeKind.Utc),
                NetAmount = 1000m
            };
            var invoice2 = new Invoice
            {
                Id = 202,
                CompanyId = 1,
                FinancialYearId = 1,
                PartyId = 20,
                JournalId = 103,
                InvoiceType = "Sales",
                InvoiceNo = "SAL-2",
                InvoiceDate = new DateTime(2026, 4, 10, 0, 0, 0, DateTimeKind.Utc),
                NetAmount = 600m
            };
            db.Invoices.AddRange(invoice1, invoice2);
            await db.SaveChangesAsync();

            var service = new PartyService(db);

            // Before Invoice #1: only opening balance (500 DB)
            var beforeInv1 = await service.GetPartyBalanceBeforeInvoiceAsync(20, 201, 1);
            Assert.Equal(500m, beforeInv1.ClosingBalance);
            Assert.Equal("DB", beforeInv1.BalanceType);

            // Before Invoice #2: opening (500) + Invoice #1 (1000) - Receipt (400) = 1100 DB
            var beforeInv2 = await service.GetPartyBalanceBeforeInvoiceAsync(20, 202, 1);
            Assert.Equal(1100m, beforeInv2.ClosingBalance);
            Assert.Equal("DB", beforeInv2.BalanceType);
        }

        [Fact]
        public async Task GetPartyBalanceBeforeInvoiceAsync_WhenMissingPartyOrInvoice_Throws404BusinessException()
        {
            await using var db = CreateDbContext(Guid.NewGuid().ToString());
            var service = new PartyService(db);

            var exParty = await Assert.ThrowsAsync<BusinessException>(() =>
                service.GetPartyBalanceBeforeInvoiceAsync(999, 1, 1));
            Assert.Equal(404, exParty.HttpStatusCode);

            db.Parties.Add(new Party
            {
                Id = 20,
                CompanyId = 1,
                PartyName = "Patel Traders",
                PartyType = "Customer",
                AccountId = 10,
                IsActive = true
            });
            await db.SaveChangesAsync();

            var exInvoice = await Assert.ThrowsAsync<BusinessException>(() =>
                service.GetPartyBalanceBeforeInvoiceAsync(20, 999, 1));
            Assert.Equal(404, exInvoice.HttpStatusCode);
        }
    }
}
