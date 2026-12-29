using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using CheckBook.Application.Accounting.DTOs;
using CheckBook.Application.Accounting.Interfaces;
using CheckBook.Application.Common.Interfaces;
using CheckBook.Domain.Accounting;
using CheckBook.Domain.Common;
using CheckBook.Domain.Inventory;
using CheckBook.Domain.Masters;
using CheckBook.Domain.Sales;
using CheckBook.Infrastructure.Accounting.Services;
using CheckBook.Infrastructure.Dashboard.Services;
using CheckBook.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Moq;
using Xunit;

namespace CheckBook.Tests.Unit.Services
{
    public class Sprint3CTests
    {
        private static ApplicationDbContext CreateDbContext(string role = Roles.SuperAdmin, int tenantId = 1)
        {
            var options = new DbContextOptionsBuilder<ApplicationDbContext>()
                .UseInMemoryDatabase(databaseName: Guid.NewGuid().ToString())
                .ConfigureWarnings(w => w.Ignore(InMemoryEventId.TransactionIgnoredWarning))
                .Options;

            var ctx = new Mock<IExecutionContext>();
            ctx.Setup(c => c.TenantId).Returns(tenantId);
            ctx.Setup(c => c.Role).Returns(role);
            ctx.Setup(c => c.Username).Returns("tester");

            return new ApplicationDbContext(options, ctx.Object);
        }

        [Fact]
        public async Task BankReconciliation_ListsPendingCheques_AndReconcilesPostedVoucher()
        {
            using var db = CreateDbContext();
            var fy = new FinancialYear
            {
                Id = 1, CompanyId = 1, YearName = "2026-27", IsCurrent = true, IsClosed = false,
                StartDate = new DateTime(2026, 4, 1, 0, 0, 0, DateTimeKind.Utc),
                EndDate = new DateTime(2027, 3, 31, 0, 0, 0, DateTimeKind.Utc)
            };
            var bankAcc = new Account { Id = 1, CompanyId = 1, AccountName = "Bank", AccountCode = "AST002", AccountGroup = "Bank Accounts" };
            var partyAcc = new Account { Id = 2, CompanyId = 1, AccountName = "Customer", AccountGroup = "Sundry Debtors" };
            db.FinancialYears.Add(fy);
            db.Accounts.AddRange(bankAcc, partyAcc);
            await db.SaveChangesAsync();

            var seq = new Mock<ISequenceService>();
            seq.Setup(s => s.GetNextDocumentNumberAsync(It.IsAny<int>(), It.IsAny<int>(), It.IsAny<string>(), It.IsAny<string>())).ReturnsAsync("RCPT-001");
            var lockSvc = new Mock<IPeriodLockService>();
            var voucherService = new VoucherService(db, seq.Object, lockSvc.Object);

            var chqDate = new DateTime(2026, 5, 10, 0, 0, 0, DateTimeKind.Utc);
            var created = await voucherService.CreateVoucherAsync(new VoucherCreateUpdateDto
            {
                CompanyId = 1,
                FinancialYearId = 1,
                VoucherDate = chqDate,
                VoucherType = "Receipt",
                Narration = "Cheque received",
                InstrumentType = "Cheque",
                InstrumentNo = "CHQ-123456",
                InstrumentDate = chqDate,
                Lines = new List<VoucherLineDto>
                {
                    new() { AccountId = bankAcc.Id, Debit = 5000m, Credit = 0m },
                    new() { AccountId = partyAcc.Id, Debit = 0m, Credit = 5000m }
                }
            }, "tester");

            await voucherService.PostVoucherAsync(created.Id, 1, "tester");

            // Other company cheque must be isolated
            db.Journals.Add(new Journal
            {
                Id = 99, CompanyId = 2, FinancialYearId = 2, VoucherDate = chqDate, VoucherType = "Receipt",
                VoucherNo = "RCPT-C2", Status = JournalStatus.Posted, InstrumentType = "Cheque", InstrumentNo = "CHQ-999",
                Lines = new List<JournalLine>
                {
                    new() { AccountId = bankAcc.Id, Debit = 900m, Credit = 0m },
                    new() { AccountId = partyAcc.Id, Debit = 0m, Credit = 900m }
                }
            });
            await db.SaveChangesAsync();

            var reconService = new BankReconciliationService(db);
            var pending = (await reconService.GetPendingChequesAsync(1)).ToList();
            Assert.Single(pending);
            Assert.Equal("CHQ-123456", pending[0].InstrumentNo);
            Assert.Equal(5000m, pending[0].Amount);

            var clearDate = new DateTime(2026, 5, 12, 0, 0, 0, DateTimeKind.Utc);
            await reconService.ReconcileVoucherAsync(created.Id, 1, clearDate);

            var journal = await db.Journals.FindAsync(created.Id);
            Assert.NotNull(journal);
            Assert.True(journal!.IsReconciled);
            Assert.Equal(clearDate, journal.ClearingDate);
            Assert.Empty(await reconService.GetPendingChequesAsync(1));
        }

        [Fact]
        public async Task DashboardWidgets_And_PendingActionCounts_WorkWithTenantIsolation()
        {
            using var db = CreateDbContext();
            var bizDate = new DateTime(2026, 5, 20, 0, 0, 0, DateTimeKind.Utc);

            db.FinancialYears.Add(new FinancialYear
            {
                Id = 1, CompanyId = 1, YearName = "2026-27", IsCurrent = true, IsClosed = false,
                StartDate = new DateTime(2026, 4, 1, 0, 0, 0, DateTimeKind.Utc),
                EndDate = new DateTime(2027, 3, 31, 0, 0, 0, DateTimeKind.Utc)
            });

            var cust1 = new Party { Id = 1, CompanyId = 1, PartyName = "Alpha Corp", PartyType = "Customer" };
            var cust2 = new Party { Id = 2, CompanyId = 1, PartyName = "Beta Ltd", PartyType = "Customer" };
            var custOther = new Party { Id = 3, CompanyId = 2, PartyName = "Other Co", PartyType = "Customer" };
            var prod1 = new Product { Id = 1, CompanyId = 1, ProductName = "Fast Item" };
            var prod2 = new Product { Id = 2, CompanyId = 1, ProductName = "Slow Item" };

            db.Parties.AddRange(cust1, cust2, custOther);
            db.Products.AddRange(prod1, prod2);

            db.Invoices.AddRange(
                new Invoice
                {
                    Id = 1, CompanyId = 1, FinancialYearId = 1, PartyId = 1, Party = cust1,
                    InvoiceType = "Sales", InvoiceNo = "S-1", InvoiceDate = bizDate.AddDays(-5),
                    DueDate = bizDate.AddDays(-5), NetAmount = 2000m, IsCancelled = false,
                    Items = new List<InvoiceItem>
                    {
                        new() { Id = 1, CompanyId = 1, ProductId = 1, Product = prod1, Quantity = 20m, Rate = 100m }
                    }
                },
                new Invoice
                {
                    Id = 2, CompanyId = 1, FinancialYearId = 1, PartyId = 2, Party = cust2,
                    InvoiceType = "Sales", InvoiceNo = "S-2", InvoiceDate = bizDate.AddDays(-2),
                    DueDate = bizDate.AddDays(-2), NetAmount = 500m, IsCancelled = false,
                    Items = new List<InvoiceItem>
                    {
                        new() { Id = 2, CompanyId = 1, ProductId = 2, Product = prod2, Quantity = 5m, Rate = 100m }
                    }
                },
                new Invoice
                {
                    Id = 3, CompanyId = 2, FinancialYearId = 2, PartyId = 3, Party = custOther,
                    InvoiceType = "Sales", InvoiceNo = "S-C2", InvoiceDate = bizDate,
                    NetAmount = 9999m, IsCancelled = false
                }
            );

            db.InventoryLayers.AddRange(
                new InventoryLayer { Id = 1, CompanyId = 1, FinancialYearId = 1, ProductId = 1, RemainingQty = 5, ExpiryDate = bizDate.AddDays(10), IsCancelled = false, InvoiceItemId = 1 },
                new InventoryLayer { Id = 2, CompanyId = 2, FinancialYearId = 2, ProductId = 1, RemainingQty = 5, ExpiryDate = bizDate.AddDays(10), IsCancelled = false, InvoiceItemId = 2 }
            );

            db.Journals.AddRange(
                new Journal
                {
                    Id = 1, CompanyId = 1, FinancialYearId = 1, VoucherDate = bizDate, VoucherType = "Receipt", VoucherNo = "R-1", Status = JournalStatus.Posted, InstrumentType = "Cheque", IsReconciled = false, IsAutoGenerated = false
                },
                new Journal
                {
                    Id = 2, CompanyId = 2, FinancialYearId = 2, VoucherDate = bizDate, VoucherType = "Receipt", VoucherNo = "R-C2", Status = JournalStatus.Posted, InstrumentType = "Cheque", IsReconciled = false, IsAutoGenerated = false
                },
                new Journal
                {
                    Id = 3, CompanyId = 1, FinancialYearId = 1, VoucherDate = bizDate.AddDays(-5), VoucherType = "Sales", VoucherNo = "S-1", Status = JournalStatus.Posted, IsAutoGenerated = true,
                    Lines = new List<JournalLine>
                    {
                        new() { CompanyId = 1, AccountId = 1, InvoiceId = 1, Debit = 2000m, Credit = 0m },
                        new() { CompanyId = 1, AccountId = 2, Debit = 0m, Credit = 2000m }
                    }
                },
                new Journal
                {
                    Id = 4, CompanyId = 1, FinancialYearId = 1, VoucherDate = bizDate.AddDays(-2), VoucherType = "Sales", VoucherNo = "S-2", Status = JournalStatus.Posted, IsAutoGenerated = true,
                    Lines = new List<JournalLine>
                    {
                        new() { CompanyId = 1, AccountId = 1, InvoiceId = 2, Debit = 500m, Credit = 0m },
                        new() { CompanyId = 1, AccountId = 2, Debit = 0m, Credit = 500m }
                    }
                }
            );

            await db.SaveChangesAsync();

            var outstandingService = new OutstandingService(db);
            var dashboardService = new DashboardService(db, outstandingService);

            var init = await dashboardService.GetDashboardInitAsync(1, bizDate);
            Assert.Equal(1, init.PendingActions.ExpiringStockCount);
            Assert.Equal(1, init.PendingActions.PendingChequesCount);

            var widgets = await dashboardService.GetDashboardWidgetsAsync(1, bizDate, days: 30);
            Assert.Equal(2, widgets.TopCustomers.Count);
            Assert.Equal("Alpha Corp", widgets.TopCustomers[0].PartyName);
            Assert.Equal(2000m, widgets.TopCustomers[0].TotalSales);

            Assert.Equal(2, widgets.FastMovingProducts.Count);
            Assert.Equal("Fast Item", widgets.FastMovingProducts[0].ProductName);
            Assert.Equal(20m, widgets.FastMovingProducts[0].QuantitySold);

            Assert.Equal(3, widgets.RecentTransactions.Count); // 2 invoices + 1 manual journal for Company 1 only
            Assert.Equal(2500m, widgets.ReceivableAgeing.Bucket0To30);
        }
    }
}
