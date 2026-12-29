using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using System.Threading;
using Microsoft.EntityFrameworkCore;
using Xunit;
using CheckBook.Domain.Accounting;
using CheckBook.Domain.Sales;
using CheckBook.Infrastructure.Accounting.Services;
using CheckBook.Application.Accounting.DTOs;
using CheckBook.Application.Accounting.Interfaces;
using CheckBook.Application.Common.Interfaces;
using CheckBook.Infrastructure.Persistence;

namespace CheckBook.Tests.Integration.Accounting
{
    public class OutstandingDummyPeriodLockService : IPeriodLockService
    {
        public Task ValidateVoucherDateAsync(int companyId, DateTime date) => Task.CompletedTask;
    }

    public class OutstandingDummySequenceService : ISequenceService
    {
        private static int _counter = 0;
        public Task<string> GetNextDocumentNumberAsync(int companyId, int financialYearId, string documentType, string fyShortName = "") 
        {
            var count = System.Threading.Interlocked.Increment(ref _counter);
            return Task.FromResult($"DOC-{count:D3}");
        }
    }

    [Trait("Category", "Integration")]
    [Trait("Category", "PostgreSQL")]
    public class OutstandingIntegrationTests : PostgreSQLIntegrationTestBase
    {
        private readonly int CompanyId;
        private readonly int FYId;
        private readonly int CashAccountId;
        private readonly int SalesAccountId;
        private readonly int PartyAccountId;
        private readonly int PartyId;

        public OutstandingIntegrationTests()
        {
            CompanyId = GenerateUniqueCompanyId();
            FYId = GenerateUniqueCompanyId();
            CashAccountId = GenerateUniqueCompanyId();
            SalesAccountId = GenerateUniqueCompanyId();
            PartyAccountId = GenerateUniqueCompanyId();
            PartyId = GenerateUniqueCompanyId();

            var ctx = CreateExecutionContext(CompanyId);
            using var db = GetDbContext(ctx);

            db.Companies.Add(new CheckBook.Domain.Masters.Company 
            { CompanyCode = "T" + Guid.NewGuid().ToString("N").Substring(0, 6).ToUpper(), 
                Id = CompanyId, 
                CompanyName = "Test Co " + CompanyId,
                StateCode = "27"
            });
            db.FinancialYears.Add(new CheckBook.Domain.Accounting.FinancialYear 
            { 
                Id = FYId, 
                CompanyId = CompanyId, 
                StartDate = new DateTime(2025, 4, 1, 0, 0, 0, DateTimeKind.Utc),
                EndDate = new DateTime(2026, 3, 31, 0, 0, 0, DateTimeKind.Utc),
                YearName = "25-26",
                IsClosed = false
            });

            db.Accounts.Add(new CheckBook.Domain.Accounting.Account 
            { 
                Id = CashAccountId, 
                CompanyId = CompanyId, 
                AccountName = "Cash", 
                AccountGroup = "Asset" 
            });
            db.Accounts.Add(new CheckBook.Domain.Accounting.Account 
            { 
                Id = SalesAccountId, 
                CompanyId = CompanyId, 
                AccountName = "Sales", 
                AccountGroup = "Income" 
            });
            db.Accounts.Add(new CheckBook.Domain.Accounting.Account 
            { 
                Id = PartyAccountId, 
                CompanyId = CompanyId, 
                AccountName = "Test Party", 
                AccountGroup = "Asset" 
            });

            db.Parties.Add(new CheckBook.Domain.Sales.Party
            {
                Id = PartyId,
                CompanyId = CompanyId,
                PartyName = "Test Party",
                AccountId = PartyAccountId,
                StateCode = "27"
            });

            db.SaveChanges();
        }

        private VoucherService GetVoucherService(ApplicationDbContext db)
        {
            return new VoucherService(db, new OutstandingDummySequenceService(), new OutstandingDummyPeriodLockService());
        }

        private OutstandingService GetOutstandingService(ApplicationDbContext db)
        {
            return new OutstandingService(db);
        }

        [Fact]
        public async Task Customer_Partial_Settlement_Works()
        {
            var ctx = CreateExecutionContext(CompanyId);
            using var db = GetDbContext(ctx);

            // 1. Create a dummy sales invoice
            var inv = new Invoice
            {
                CompanyId = CompanyId,
                FinancialYearId = FYId,
                PartyId = PartyId,
                InvoiceType = "Sales",
                InvoiceNo = "INV-001",
                InvoiceDate = new DateTime(2025, 5, 1, 0, 0, 0, DateTimeKind.Utc),
                GrossAmount = 10000,
                NetAmount = 10000,
                Journal = new Journal
                {
                    CompanyId = CompanyId,
                    FinancialYearId = FYId,
                    VoucherDate = new DateTime(2025, 5, 1, 0, 0, 0, DateTimeKind.Utc),
                    VoucherType = "Sales",
                    Status = JournalStatus.Posted,
                    Lines = new List<JournalLine>
                    {
                        new JournalLine { AccountId = PartyAccountId, Debit = 10000, Credit = 0 },
                        new JournalLine { AccountId = SalesAccountId, Debit = 0, Credit = 10000 }
                    }
                }
            };
            inv.Journal.Lines.First(l => l.AccountId == PartyAccountId).Invoice = inv;
            db.Invoices.Add(inv);
            await db.SaveChangesAsync();

            var outSvc = GetOutstandingService(db);
            var initial = await outSvc.GetCustomerOutstandingAsync(CompanyId, PartyId);
            Assert.Single(initial);
            Assert.Equal(10000, initial[0].OutstandingAmount);

            // 2. Make a partial payment of 4000
            var vSvc = GetVoucherService(db);
            var vDto = new VoucherCreateUpdateDto
            {
                CompanyId = CompanyId,
                FinancialYearId = FYId,
                VoucherDate = new DateTime(2025, 5, 2, 0, 0, 0, DateTimeKind.Utc),
                VoucherType = "Receipt",
                Lines = new List<VoucherLineDto>
                {
                    new VoucherLineDto { AccountId = CashAccountId, Debit = 4000, Credit = 0 },
                    new VoucherLineDto { AccountId = PartyAccountId, Debit = 0, Credit = 4000, InvoiceId = inv.Id }
                }
            };

            var draft = await vSvc.CreateVoucherAsync(vDto, "test");
            await vSvc.PostVoucherAsync(draft.Id, CompanyId, "test");

            var after = await outSvc.GetCustomerOutstandingAsync(CompanyId, PartyId);
            Assert.Single(after);
            Assert.Equal(6000, after[0].OutstandingAmount);
            Assert.Equal(4000, after[0].AllocatedAmount);
        }

        [Fact]
        public async Task Customer_Full_Settlement_Works()
        {
            var ctx = CreateExecutionContext(CompanyId);
            using var db = GetDbContext(ctx);

            var inv = new Invoice
            {
                CompanyId = CompanyId,
                FinancialYearId = FYId,
                PartyId = PartyId,
                InvoiceType = "Sales",
                InvoiceNo = "INV-002",
                InvoiceDate = new DateTime(2025, 5, 1, 0, 0, 0, DateTimeKind.Utc),
                GrossAmount = 10000,
                NetAmount = 10000,
                Journal = new Journal
                {
                    CompanyId = CompanyId,
                    FinancialYearId = FYId,
                    VoucherDate = new DateTime(2025, 5, 1, 0, 0, 0, DateTimeKind.Utc),
                    VoucherType = "Sales",
                    Status = JournalStatus.Posted,
                    Lines = new List<JournalLine>
                    {
                        new JournalLine { AccountId = PartyAccountId, Debit = 10000, Credit = 0 },
                        new JournalLine { AccountId = SalesAccountId, Debit = 0, Credit = 10000 }
                    }
                }
            };
            inv.Journal.Lines.First(l => l.AccountId == PartyAccountId).Invoice = inv;
            db.Invoices.Add(inv);
            await db.SaveChangesAsync();

            var vSvc = GetVoucherService(db);
            var vDto = new VoucherCreateUpdateDto
            {
                CompanyId = CompanyId,
                FinancialYearId = FYId,
                VoucherDate = new DateTime(2025, 5, 2, 0, 0, 0, DateTimeKind.Utc),
                VoucherType = "Receipt",
                Lines = new List<VoucherLineDto>
                {
                    new VoucherLineDto { AccountId = CashAccountId, Debit = 10000, Credit = 0 },
                    new VoucherLineDto { AccountId = PartyAccountId, Debit = 0, Credit = 10000, InvoiceId = inv.Id }
                }
            };

            var draft = await vSvc.CreateVoucherAsync(vDto, "test");
            await vSvc.PostVoucherAsync(draft.Id, CompanyId, "test");

            var outSvc = GetOutstandingService(db);
            var after = await outSvc.GetCustomerOutstandingAsync(CompanyId, PartyId, outstandingOnly: true);
            Assert.Empty(after);

            var all = await outSvc.GetCustomerOutstandingAsync(CompanyId, PartyId, outstandingOnly: false);
            Assert.Single(all);
            Assert.Equal(0, all[0].OutstandingAmount);
        }

        [Fact]
        public async Task Over_Allocation_Rejects()
        {
            var ctx = CreateExecutionContext(CompanyId);
            using var db = GetDbContext(ctx);

            var inv = new Invoice
            {
                CompanyId = CompanyId,
                FinancialYearId = FYId,
                PartyId = PartyId,
                InvoiceType = "Sales",
                InvoiceNo = "INV-003",
                InvoiceDate = new DateTime(2025, 5, 1, 0, 0, 0, DateTimeKind.Utc),
                GrossAmount = 10000,
                NetAmount = 10000,
                Journal = new Journal
                {
                    CompanyId = CompanyId,
                    FinancialYearId = FYId,
                    VoucherDate = new DateTime(2025, 5, 1, 0, 0, 0, DateTimeKind.Utc),
                    VoucherType = "Sales",
                    Status = JournalStatus.Posted,
                    Lines = new List<JournalLine>
                    {
                        new JournalLine { AccountId = PartyAccountId, Debit = 10000, Credit = 0 },
                        new JournalLine { AccountId = SalesAccountId, Debit = 0, Credit = 10000 }
                    }
                }
            };
            inv.Journal.Lines.First(l => l.AccountId == PartyAccountId).Invoice = inv;
            db.Invoices.Add(inv);
            await db.SaveChangesAsync();

            var vSvc = GetVoucherService(db);
            var vDto = new VoucherCreateUpdateDto
            {
                CompanyId = CompanyId,
                FinancialYearId = FYId,
                VoucherDate = new DateTime(2025, 5, 2, 0, 0, 0, DateTimeKind.Utc),
                VoucherType = "Receipt",
                Lines = new List<VoucherLineDto>
                {
                    new VoucherLineDto { AccountId = CashAccountId, Debit = 15000, Credit = 0 },
                    new VoucherLineDto { AccountId = PartyAccountId, Debit = 0, Credit = 15000, InvoiceId = inv.Id }
                }
            };

            await Assert.ThrowsAsync<InvalidOperationException>(() => vSvc.CreateVoucherAsync(vDto, "test"));
        }

        [Fact]
        public async Task Concurrent_Allocations_Cannot_OverSettle_Invoice()
        {
            var ctx = CreateExecutionContext(CompanyId);
            int invoiceId;
            int[] draftIds = new int[2];
            using (var db = GetDbContext(ctx))
            {
                var invoice = new Invoice
                {
                    CompanyId = CompanyId,
                    FinancialYearId = FYId,
                    PartyId = PartyId,
                    InvoiceType = "Sales",
                    InvoiceNo = "INV-RACE-" + Guid.NewGuid().ToString("N")[..8],
                    InvoiceDate = new DateTime(2025, 5, 1, 0, 0, 0, DateTimeKind.Utc),
                    GrossAmount = 1000,
                    NetAmount = 1000,
                    Journal = new Journal
                    {
                        CompanyId = CompanyId,
                        FinancialYearId = FYId,
                        VoucherDate = new DateTime(2025, 5, 1, 0, 0, 0, DateTimeKind.Utc),
                        VoucherType = "Sales",
                        Status = JournalStatus.Posted,
                        Lines = new List<JournalLine>
                        {
                            new() { AccountId = PartyAccountId, Debit = 1000 },
                            new() { AccountId = SalesAccountId, Credit = 1000 }
                        }
                    }
                };
                invoice.Journal.Lines.First(l => l.AccountId == PartyAccountId).Invoice = invoice;
                db.Invoices.Add(invoice);
                await db.SaveChangesAsync();
                invoiceId = invoice.Id;

                for (var i = 0; i < draftIds.Length; i++)
                {
                    var draft = await GetVoucherService(db).CreateVoucherAsync(new VoucherCreateUpdateDto
                    {
                        CompanyId = CompanyId,
                        FinancialYearId = FYId,
                        VoucherDate = new DateTime(2025, 5, 2, 0, 0, 0, DateTimeKind.Utc),
                        VoucherType = "Receipt",
                        Lines = new List<VoucherLineDto>
                        {
                            new() { AccountId = CashAccountId, Debit = 700 },
                            new() { AccountId = PartyAccountId, Credit = 700, InvoiceId = invoiceId }
                        }
                    }, "test");
                    draftIds[i] = draft.Id;
                }
            }

            using var start = new ManualResetEventSlim(false);
            async Task<bool> TryPostAsync(int draftId)
            {
                using var db = GetDbContext(CreateExecutionContext(CompanyId));
                start.Wait();
                try
                {
                    await GetVoucherService(db).PostVoucherAsync(draftId, CompanyId, "test");
                    return true;
                }
                catch (Exception)
                {
                    return false;
                }
            }

            var posts = draftIds.Select(id => Task.Run(() => TryPostAsync(id))).ToArray();
            start.Set();
            var posted = await Task.WhenAll(posts);

            Assert.Single(posted, success => success);
            using var verifyDb = GetDbContext(CreateExecutionContext(CompanyId));
            var outstanding = await GetOutstandingService(verifyDb)
                .GetCustomerOutstandingAsync(CompanyId, PartyId, invoiceId: invoiceId);
            Assert.Single(outstanding);
            Assert.Equal(300m, outstanding[0].OutstandingAmount);
        }
    }
}
