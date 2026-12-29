using CheckBook.Application.Accounting.DTOs;
using CheckBook.Application.Sales.DTOs;
using CheckBook.Domain.Accounting;
using CheckBook.Domain.Common.Exceptions;
using CheckBook.Domain.Inventory;
using CheckBook.Domain.Masters;
using CheckBook.Domain.Sales;
using CheckBook.Domain.Taxation;
using CheckBook.Infrastructure.Accounting.Services;
using CheckBook.Infrastructure.Audit;
using CheckBook.Infrastructure.Common.Services;
using CheckBook.Infrastructure.Dashboard.Services;
using CheckBook.Infrastructure.Masters.Services;
using CheckBook.Infrastructure.Persistence;
using CheckBook.Infrastructure.Reports.Analytics;
using CheckBook.Infrastructure.Sales.Reports.Services;
using CheckBook.Infrastructure.Sales.Services;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Xunit;

namespace CheckBook.Tests.Unit.Services
{
    public class V16P1AccountingHardeningTests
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
                CompanyCode = "V16P1",
                CompanyName = "V16 P1 Hardening Co",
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
        public async Task ReversedCashBankAndPnlVouchers_NetToZeroOnDashboardAndForecast_MatchingLedgerAndTrialBalance()
        {
            await using var db = CreateDbContext();
            var cashAccount = new Account
            {
                Id = 10,
                CompanyId = 1,
                AccountCode = "AST001",
                AccountName = "Cash",
                AccountGroup = "Cash-in-hand",
                Nature = AccountNature.Debit,
                IsActive = true
            };
            var bankAccount = new Account
            {
                Id = 11,
                CompanyId = 1,
                AccountCode = "AST002",
                AccountName = "HDFC Bank",
                AccountGroup = "Bank Accounts",
                Nature = AccountNature.Debit,
                IsActive = true
            };
            var salesAccount = new Account
            {
                Id = 12,
                CompanyId = 1,
                AccountCode = "INC001",
                AccountName = "Sales",
                AccountGroup = "Direct Incomes",
                Nature = AccountNature.Credit,
                IsActive = true
            };
            var expenseAccount = new Account
            {
                Id = 13,
                CompanyId = 1,
                AccountCode = "EXP009",
                AccountName = "Office Expense",
                AccountGroup = "Indirect Expenses",
                Nature = AccountNature.Debit,
                IsActive = true
            };
            db.Accounts.AddRange(cashAccount, bankAccount, salesAccount, expenseAccount);

            var date = new DateTime(2026, 4, 10, 0, 0, 0, DateTimeKind.Utc);

            // Reversed Cash Sales: Original (Status=Reversed) + Reversal (Status=Posted)
            db.Journals.AddRange(
                new Journal
                {
                    Id = 101,
                    CompanyId = 1,
                    FinancialYearId = 1,
                    VoucherDate = date,
                    VoucherType = "Receipt",
                    VoucherNo = "RCP-1",
                    Status = JournalStatus.Reversed,
                    Lines =
                    [
                        new JournalLine { Id = 1, CompanyId = 1, AccountId = 10, Debit = 1000m, Credit = 0m },
                        new JournalLine { Id = 2, CompanyId = 1, AccountId = 12, Debit = 0m, Credit = 1000m }
                    ]
                },
                new Journal
                {
                    Id = 102,
                    CompanyId = 1,
                    FinancialYearId = 1,
                    VoucherDate = date,
                    VoucherType = "Receipt",
                    VoucherNo = "REV-RCP-1",
                    Status = JournalStatus.Posted,
                    IsReversal = true,
                    ReversedJournalId = 101,
                    Lines =
                    [
                        new JournalLine { Id = 3, CompanyId = 1, AccountId = 10, Debit = 0m, Credit = 1000m },
                        new JournalLine { Id = 4, CompanyId = 1, AccountId = 12, Debit = 1000m, Credit = 0m }
                    ]
                },
                // Reversed Bank Expense: Original (Status=Reversed) + Reversal (Status=Posted)
                new Journal
                {
                    Id = 103,
                    CompanyId = 1,
                    FinancialYearId = 1,
                    VoucherDate = date,
                    VoucherType = "Payment",
                    VoucherNo = "PAY-1",
                    Status = JournalStatus.Reversed,
                    Lines =
                    [
                        new JournalLine { Id = 5, CompanyId = 1, AccountId = 13, Debit = 400m, Credit = 0m },
                        new JournalLine { Id = 6, CompanyId = 1, AccountId = 11, Debit = 0m, Credit = 400m }
                    ]
                },
                new Journal
                {
                    Id = 104,
                    CompanyId = 1,
                    FinancialYearId = 1,
                    VoucherDate = date,
                    VoucherType = "Payment",
                    VoucherNo = "REV-PAY-1",
                    Status = JournalStatus.Posted,
                    IsReversal = true,
                    ReversedJournalId = 103,
                    Lines =
                    [
                        new JournalLine { Id = 7, CompanyId = 1, AccountId = 13, Debit = 0m, Credit = 400m },
                        new JournalLine { Id = 8, CompanyId = 1, AccountId = 11, Debit = 400m, Credit = 0m }
                    ]
                });
            await db.SaveChangesAsync();

            var dashboardService = new DashboardService(db, new OutstandingService(db));
            var forecastService = new ForecastAnalyticsService(db, new OutstandingService(db));
            var ledgerService = new LedgerService(db);
            var trialBalanceService = new TrialBalanceService(db);

            var dash = await dashboardService.GetDashboardInitAsync(1, date);
            var forecast = await forecastService.GetCashFlowForecastAsync(1);
            var cashLedger = await ledgerService.GetLedgerAsync(1, 1, 10);
            var bankLedger = await ledgerService.GetLedgerAsync(1, 1, 11);
            var tb = await trialBalanceService.GetTrialBalanceAsync(1, 1);

            Assert.Equal(0m, dash.Kpis.CashBalance);
            Assert.Equal(0m, dash.Kpis.BankBalance);
            Assert.Equal(0m, dash.Kpis.NetProfit);
            Assert.Equal(0m, forecast.CurrentLiquidBalance);
            Assert.Equal(0m, cashLedger.ClosingBalance);
            Assert.Equal(0m, bankLedger.ClosingBalance);
            Assert.All(tb, row =>
            {
                Assert.Null(row.ClosingDebit);
                Assert.Null(row.ClosingCredit);
            });
        }

        [Fact]
        public async Task UpdatePartyOpeningBalance_ProducesExactReceivableOnDashboard_WithoutDoubleSubtraction()
        {
            await using var db = CreateDbContext();
            var partyService = new PartyService(db);
            var dashboardService = new DashboardService(db, new OutstandingService(db));

            var created = await partyService.CreatePartyAsync(new PartyCreateDto
            {
                CompanyId = 1,
                PartyName = "Delta Retailers",
                PartyType = "Customer",
                MobileNo = "9876543210",
                RegistrationType = RegistrationType.Regular,
                OpeningBalance = 1500m,
                OpeningBalanceType = "Dr"
            }, "tester");

            await partyService.UpdatePartyAsync(created.Id, new PartyCreateDto
            {
                CompanyId = 1,
                PartyName = "Delta Retailers",
                PartyType = "Customer",
                MobileNo = "9876543210",
                RegistrationType = RegistrationType.Regular,
                OpeningBalance = 2200m,
                OpeningBalanceType = "Dr"
            }, "tester2");

            var dash = await dashboardService.GetDashboardInitAsync(1, new DateTime(2026, 4, 15, 0, 0, 0, DateTimeKind.Utc));
            Assert.Equal(2200m, dash.Kpis.Receivable);
            Assert.Equal(0m, dash.Kpis.Payable);
        }

        [Fact]
        public async Task CancelledReversedSalesInvoice_NetsToZeroReceivableOnRouteCollectionReport_MatchingPartyBalance()
        {
            await using var db = CreateDbContext();
            var partyAccount = new Account
            {
                Id = 10,
                CompanyId = 1,
                AccountCode = "PTY-10",
                AccountName = "Route Customer",
                AccountGroup = "Sundry Debtors",
                Nature = AccountNature.Debit,
                IsActive = true
            };
            var salesAccount = new Account
            {
                Id = 11,
                CompanyId = 1,
                AccountCode = "INC001",
                AccountName = "Sales",
                AccountGroup = "Direct Incomes",
                Nature = AccountNature.Credit,
                IsActive = true
            };
            var party = new Party
            {
                Id = 20,
                CompanyId = 1,
                PartyName = "Route Customer",
                PartyType = "Customer",
                Area = "West Zone",
                AccountId = 10,
                IsActive = true
            };
            db.Accounts.AddRange(partyAccount, salesAccount);
            db.Parties.Add(party);

            var date = new DateTime(2026, 4, 12, 0, 0, 0, DateTimeKind.Utc);
            db.Journals.AddRange(
                new Journal
                {
                    Id = 101,
                    CompanyId = 1,
                    FinancialYearId = 1,
                    VoucherDate = date,
                    VoucherType = "Sales",
                    VoucherNo = "SAL-101",
                    Status = JournalStatus.Reversed,
                    Lines =
                    [
                        new JournalLine { Id = 1, CompanyId = 1, AccountId = 10, Debit = 850m, Credit = 0m },
                        new JournalLine { Id = 2, CompanyId = 1, AccountId = 11, Debit = 0m, Credit = 850m }
                    ]
                },
                new Journal
                {
                    Id = 102,
                    CompanyId = 1,
                    FinancialYearId = 1,
                    VoucherDate = date,
                    VoucherType = "Sales",
                    VoucherNo = "REV-SAL-101",
                    Status = JournalStatus.Posted,
                    IsReversal = true,
                    ReversedJournalId = 101,
                    Lines =
                    [
                        new JournalLine { Id = 3, CompanyId = 1, AccountId = 10, Debit = 0m, Credit = 850m },
                        new JournalLine { Id = 4, CompanyId = 1, AccountId = 11, Debit = 850m, Credit = 0m }
                    ]
                });
            db.Invoices.Add(new Invoice
            {
                Id = 201,
                CompanyId = 1,
                FinancialYearId = 1,
                PartyId = 20,
                JournalId = 101,
                InvoiceType = "Sales",
                InvoiceNo = "SAL-101",
                InvoiceDate = date,
                NetAmount = 850m,
                IsCancelled = true
            });
            await db.SaveChangesAsync();

            var partyService = new PartyService(db);
            var salesReportService = new SalesReportService(db);

            var partyBal = await partyService.GetPartyBalanceAsync(20, 1);
            var routeReport = await salesReportService.GetRouteSheetAsync(1, "West Zone", date, date);

            Assert.NotNull(partyBal);
            Assert.Equal(0m, partyBal!.ClosingBalance);
            Assert.Empty(routeReport.CollectionRows);
        }

        [Theory]
        [InlineData("Sales")]
        [InlineData("Purchase")]
        [InlineData("SalesReturn")]
        [InlineData("PurchaseReturn")]
        public async Task CreateInvoiceAsync_RejectsInactiveLinkedAccountAndInactiveProduct_AllowsCancelAfterDeactivation(string invoiceType)
        {
            await using var db = CreateDbContext();
            var seedService = new GoldenDataSeedService(db);
            await seedService.SeedGoldenDataAsync(1);

            var partyAccount = new Account
            {
                CompanyId = 1,
                AccountCode = "PTY-TEST",
                AccountName = "Test Party Account",
                AccountGroup = "Sundry Debtors",
                Nature = AccountNature.Debit,
                IsActive = true
            };
            db.Accounts.AddRange(
                partyAccount,
                new Account { CompanyId = 1, AccountCode = "INC001", AccountName = "Sales", AccountGroup = "Direct Incomes", Nature = AccountNature.Credit, IsActive = true },
                new Account { CompanyId = 1, AccountCode = "EXP001", AccountName = "Purchase", AccountGroup = "Direct Expenses", Nature = AccountNature.Debit, IsActive = true },
                new Account { CompanyId = 1, AccountCode = "AST003", AccountName = "Inventory", AccountGroup = "Current Assets", Nature = AccountNature.Debit, IsActive = true },
                new Account { CompanyId = 1, AccountCode = "EXP006", AccountName = "COGS", AccountGroup = "Direct Expenses", Nature = AccountNature.Debit, IsActive = true },
                new Account { CompanyId = 1, AccountCode = "LIA005", AccountName = "Output CGST", AccountGroup = "Duties & Taxes", Nature = AccountNature.Credit, IsActive = true },
                new Account { CompanyId = 1, AccountCode = "LIA006", AccountName = "Output SGST", AccountGroup = "Duties & Taxes", Nature = AccountNature.Credit, IsActive = true },
                new Account { CompanyId = 1, AccountCode = "AST007", AccountName = "Input CGST", AccountGroup = "Current Assets", Nature = AccountNature.Debit, IsActive = true },
                new Account { CompanyId = 1, AccountCode = "AST008", AccountName = "Input SGST", AccountGroup = "Current Assets", Nature = AccountNature.Debit, IsActive = true });
            await db.SaveChangesAsync();

            var party = new Party
            {
                CompanyId = 1,
                PartyName = "Test Party",
                PartyType = invoiceType is "Purchase" or "PurchaseReturn" ? "Supplier" : "Customer",
                AccountId = partyAccount.Id,
                StateCode = "24",
                IsActive = true
            };
            var product = new Product
            {
                CompanyId = 1,
                ProductCode = "PROD-TEST",
                ProductName = "Test Product",
                HSNCode = "1001",
                Unit = "PCS",
                PurchasePrice = 80m,
                SalePrice = 100m,
                GSTPercent = 18m,
                IsStockItem = false,
                IsActive = true
            };
            db.Parties.Add(party);
            db.Products.Add(product);
            db.Warehouses.Add(new Warehouse
            {
                CompanyId = 1,
                WarehouseCode = "MAIN",
                WarehouseName = "Main Warehouse",
                IsActive = true
            });
            await db.SaveChangesAsync();

            var fy = await db.FinancialYears.FirstAsync(f => f.CompanyId == 1 && f.IsCurrent);
            var invoiceService = new InvoiceService(
                db,
                new MockSequenceService(),
                new MockPeriodLockService(),
                new AuditService(db));

            int? originalInvoiceId = null;
            int? originalInvoiceItemId = null;
            if (invoiceType == "SalesReturn")
            {
                originalInvoiceId = await invoiceService.CreateInvoiceAsync(new InvoiceCreateDto
                {
                    FinancialYearId = fy.Id,
                    InvoiceType = "Sales",
                    InvoiceDate = fy.StartDate.AddDays(2),
                    PartyId = party.Id,
                    SettlementMode = "Credit",
                    Items =
                    [
                        new InvoiceItemCreateDto
                        {
                            ProductId = product.Id,
                            Quantity = 5,
                            Rate = 100m,
                            GSTPercent = 18m
                        }
                    ]
                }, 1, "tester");
                originalInvoiceItemId = (await db.InvoiceItems.FirstAsync(ii => ii.InvoiceId == originalInvoiceId.Value)).Id;
            }

            var dto = new InvoiceCreateDto
            {
                FinancialYearId = fy.Id,
                InvoiceType = invoiceType,
                InvoiceDate = fy.StartDate.AddDays(5),
                PartyId = party.Id,
                OriginalInvoiceId = originalInvoiceId,
                SettlementMode = "Credit",
                NoteReason = invoiceType is "SalesReturn" or "PurchaseReturn" ? "Defective return" : null,
                Items =
                [
                    new InvoiceItemCreateDto
                    {
                        ProductId = product.Id,
                        OriginalInvoiceItemId = originalInvoiceItemId,
                        Quantity = 2,
                        Rate = 100m,
                        GSTPercent = 18m
                    }
                ]
            };

            // 1. Inactive linked Account -> ACCOUNT_INACTIVE (400)
            partyAccount.IsActive = false;
            await db.SaveChangesAsync();

            var accEx = await Assert.ThrowsAsync<BusinessException>(() =>
                invoiceService.CreateInvoiceAsync(dto, 1, "tester"));
            Assert.Equal(400, accEx.HttpStatusCode);
            Assert.Equal("ACCOUNT_INACTIVE", accEx.ErrorCode);

            // 2. Reactivate account, deactivate product -> PRODUCT_INACTIVE (400)
            partyAccount.IsActive = true;
            product.IsActive = false;
            await db.SaveChangesAsync();

            var prodEx = await Assert.ThrowsAsync<BusinessException>(() =>
                invoiceService.CreateInvoiceAsync(dto, 1, "tester"));
            Assert.Equal(400, prodEx.HttpStatusCode);
            Assert.Equal("PRODUCT_INACTIVE", prodEx.ErrorCode);

            // 3. Reactivate product, create invoice, then deactivate party, account, and product -> CancelInvoiceAsync still succeeds
            product.IsActive = true;
            await db.SaveChangesAsync();

            var createdId = await invoiceService.CreateInvoiceAsync(dto, 1, "tester");

            party.IsActive = false;
            partyAccount.IsActive = false;
            product.IsActive = false;
            await db.SaveChangesAsync();

            await invoiceService.CancelInvoiceAsync(createdId, 1, "tester");
            var cancelled = await db.Invoices.FirstAsync(i => i.Id == createdId);
            Assert.True(cancelled.IsCancelled);
        }
    }
}
