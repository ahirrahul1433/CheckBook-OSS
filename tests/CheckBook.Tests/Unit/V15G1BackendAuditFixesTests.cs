using CheckBook.Application.Accounting.DTOs;
using CheckBook.Application.Accounting.Interfaces;
using CheckBook.Application.Common.DTOs;
using CheckBook.Application.Common.Interfaces;
using CheckBook.Application.Masters.DTOs;
using CheckBook.Application.Sales.DTOs;
using CheckBook.Application.Sales.Interfaces;
using CheckBook.Domain.Accounting;
using CheckBook.Domain.Common;
using CheckBook.Domain.Inventory;
using CheckBook.Domain.Masters;
using CheckBook.Domain.Sales;
using CheckBook.Domain.Taxation;
using CheckBook.Infrastructure.Accounting.Services;
using CheckBook.Infrastructure.Inventory.Reports.Services;
using CheckBook.Infrastructure.Persistence;
using CheckBook.Infrastructure.Sales.Services;
using CheckBook.Tests.Unit.Services;
using Microsoft.EntityFrameworkCore;
using System;
using System.Collections.Generic;
using System.ComponentModel.DataAnnotations;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Xunit;

namespace CheckBook.Tests.Unit
{
    public class V15G1BackendAuditFixesTests
    {
        private sealed class StubSequenceService : ISequenceService
        {
            private int _seq;
            public Task<string> GetNextDocumentNumberAsync(int companyId, int financialYearId, string documentType, string financialYearShort)
                => Task.FromResult($"{documentType.ToUpperInvariant()}-{++_seq:D4}");
        }

        private sealed class StubInvoiceService : IInvoiceService
        {
            private readonly Func<InvoiceCreateDto, int, string, bool, Task<int>> _handler;

            public StubInvoiceService(Func<InvoiceCreateDto, int, string, bool, Task<int>> handler)
            {
                _handler = handler;
            }

            public Task<int> CreateInvoiceAsync(InvoiceCreateDto dto, int companyId, string username, bool canOverridePrice = false)
                => _handler(dto, companyId, username, canOverridePrice);

            public Task<IEnumerable<InvoiceDto>> GetInvoicesAsync(int companyId, int? financialYearId = null, DateTime? fromDate = null, DateTime? toDate = null, int? page = null, int? pageSize = null, bool? onlyCancelled = null, string? invoiceType = null, bool summaryOnly = false)
                => throw new NotImplementedException();

            public Task<InvoicePageResult> GetInvoicesPagedAsync(int companyId, int? financialYearId = null, DateTime? fromDate = null, DateTime? toDate = null, int? page = null, int? pageSize = null, bool? onlyCancelled = null, string? invoiceType = null, bool summaryOnly = false)
                => throw new NotImplementedException();

            public Task<InvoiceDetailsDto?> GetInvoiceDetailsAsync(int id, int companyId)
                => throw new NotImplementedException();

            public Task<LastRateDto?> GetLastRateAsync(int companyId, int partyId, int productId, string invoiceType)
                => throw new NotImplementedException();

            public Task UpdateInvoiceAsync(int id, InvoiceCreateDto dto, int companyId, string username, bool canOverridePrice = false)
                => throw new NotImplementedException();

            public Task CancelInvoiceAsync(int id, int companyId, string username)
                => throw new NotImplementedException();

            public Task<AuditActionResultDto> AuditInvoiceAsync(int id, int companyId, string username, string role)
                => throw new NotImplementedException();

            public Task<AuditActionResultDto> UnlockInvoiceAuditAsync(int id, int companyId, string reason, string username)
                => throw new NotImplementedException();

            public Task<string> RenumberInvoiceAsync(int id, int companyId, string newNumber, string? reason, string username)
                => throw new NotImplementedException();
        }

        private static ApplicationDbContext CreateDbContext(int companyId = 1)
        {
            var options = new DbContextOptionsBuilder<ApplicationDbContext>()
                .UseInMemoryDatabase(databaseName: Guid.NewGuid().ToString())
                .ConfigureWarnings(w => w.Ignore(Microsoft.EntityFrameworkCore.Diagnostics.InMemoryEventId.TransactionIgnoredWarning))
                .Options;

            var mockUser = new MockCurrentUserService { CompanyId = companyId, Role = Roles.Admin };
            return new ApplicationDbContext(options, mockUser);
        }

        [Fact]
        public async Task C01_RunNowAsync_BlocksRapidDuplicateCall_AndPreservesNextRunDateOnFailure()
        {
            using var db = CreateDbContext();
            var fy = new FinancialYear
            {
                Id = 1,
                CompanyId = 1,
                YearName = "26-27",
                StartDate = new DateTime(2026, 4, 1, 0, 0, 0, DateTimeKind.Utc),
                EndDate = new DateTime(2027, 3, 31, 0, 0, 0, DateTimeKind.Utc),
                IsCurrent = true,
                IsClosed = false
            };
            var acc = new Account { Id = 1, CompanyId = 1, AccountCode = "CUST-1", AccountName = "Cust 1", AccountGroup = "Sundry Debtors", Nature = AccountNature.Debit };
            var party = new Party { Id = 1, CompanyId = 1, PartyName = "Cust 1", PartyType = "Customer", AccountId = 1, StateCode = "24", IsActive = true };
            var initialNextRun = new DateTime(2026, 7, 1, 0, 0, 0, DateTimeKind.Utc);

            var recurring = new RecurringInvoice
            {
                Id = 10,
                CompanyId = 1,
                TemplateName = "Monthly Retainer",
                PartyId = 1,
                Frequency = "Monthly",
                NextRunDate = initialNextRun,
                LastRunDate = DateTime.UtcNow.AddSeconds(-5),
                ItemsJson = JsonSerializer.Serialize(new List<InvoiceItemCreateDto>
                {
                    new() { ProductId = 1, Quantity = 1, Rate = 1000m }
                }),
                IsActive = true
            };

            db.FinancialYears.Add(fy);
            db.Accounts.Add(acc);
            db.Parties.Add(party);
            db.RecurringInvoices.Add(recurring);
            await db.SaveChangesAsync();

            var failingInvoiceService = new StubInvoiceService((_, _, _, _) =>
                throw new InvalidOperationException("Simulated invoice creation failure"));
            var svc = new RecurringInvoiceService(db, failingInvoiceService);

            // Rapid duplicate call (< 15s) must be rejected before calling CreateInvoiceAsync
            var dupEx = await Assert.ThrowsAsync<InvalidOperationException>(() => svc.RunNowAsync(10, 1, "admin"));
            Assert.Contains("just executed", dupEx.Message, StringComparison.OrdinalIgnoreCase);

            // Reset LastRunDate beyond 15s and verify CreateInvoiceAsync failure leaves NextRunDate unchanged
            recurring.LastRunDate = DateTime.UtcNow.AddMinutes(-5);
            await db.SaveChangesAsync();

            var failEx = await Assert.ThrowsAsync<InvalidOperationException>(() => svc.RunNowAsync(10, 1, "admin"));
            Assert.Equal("Simulated invoice creation failure", failEx.Message);

            var reloaded = await db.RecurringInvoices.AsNoTracking().FirstAsync(r => r.Id == 10);
            Assert.Equal(initialNextRun, reloaded.NextRunDate);
        }

        [Fact]
        public async Task H01_AccountingHealthService_CreditLimitCheck_NetsReversedOriginalAndPostedReversal()
        {
            using var db = CreateDbContext();
            var acc = new Account { Id = 1, CompanyId = 1, AccountCode = "C1", AccountName = "Customer A", AccountGroup = "Sundry Debtors", Nature = AccountNature.Debit, IsActive = true };
            var party = new Party { Id = 1, CompanyId = 1, PartyName = "Customer A", PartyType = "Customer", AccountId = 1, CreditLimit = 1000m, IsActive = true };
            var cashAcc = new Account { Id = 2, CompanyId = 1, AccountCode = "CASH", AccountName = "Cash", AccountGroup = "Cash-in-Hand", Nature = AccountNature.Debit, IsActive = true };

            var jOrig = new Journal { Id = 1, CompanyId = 1, FinancialYearId = 1, VoucherNo = "INV-1", VoucherType = "Sales", VoucherDate = new DateTime(2026, 5, 1, 0, 0, 0, DateTimeKind.Utc), Status = JournalStatus.Reversed };
            var jRev = new Journal { Id = 2, CompanyId = 1, FinancialYearId = 1, VoucherNo = "REV-1", VoucherType = "Journal", VoucherDate = new DateTime(2026, 5, 2, 0, 0, 0, DateTimeKind.Utc), Status = JournalStatus.Posted };

            db.Accounts.AddRange(acc, cashAcc);
            db.Parties.Add(party);
            db.Journals.AddRange(jOrig, jRev);
            db.JournalLines.AddRange(
                new JournalLine { Id = 1, JournalId = 1, AccountId = 1, Debit = 5000m, Credit = 0m },
                new JournalLine { Id = 2, JournalId = 1, AccountId = 2, Debit = 0m, Credit = 5000m },
                new JournalLine { Id = 3, JournalId = 2, AccountId = 1, Debit = 0m, Credit = 5000m },
                new JournalLine { Id = 4, JournalId = 2, AccountId = 2, Debit = 5000m, Credit = 0m }
            );
            await db.SaveChangesAsync();

            var svc = new AccountingHealthService(db);
            var report = await svc.RunHealthCheckAsync(1, new DateTime(2026, 5, 10, 0, 0, 0, DateTimeKind.Utc));

            var creditCard = report.Checks.First(c => c.Key == "credit_limit_overruns");
            Assert.Equal(0, creditCard.IssueCount);
        }

        [Fact]
        public async Task H02_BankStatementReconService_OpenInvoices_NetsReversedPaymentAndPostedReversal()
        {
            using var db = CreateDbContext();
            var custAcc = new Account { Id = 1, CompanyId = 1, AccountCode = "C1", AccountName = "Customer A", AccountGroup = "Sundry Debtors", Nature = AccountNature.Debit, IsActive = true };
            var bankAcc = new Account { Id = 2, CompanyId = 1, AccountCode = "BANK", AccountName = "HDFC Bank", AccountGroup = "Bank Accounts", Nature = AccountNature.Debit, IsActive = true };
            var salesAcc = new Account { Id = 3, CompanyId = 1, AccountCode = "SAL", AccountName = "Sales", AccountGroup = "Sales Accounts", Nature = AccountNature.Credit, IsActive = true };
            var party = new Party { Id = 1, CompanyId = 1, PartyName = "Customer A", PartyType = "Customer", AccountId = 1, IsActive = true };

            var inv = new Invoice
            {
                Id = 100,
                CompanyId = 1,
                FinancialYearId = 1,
                InvoiceNo = "INV-100",
                InvoiceType = "Sales",
                InvoiceDate = new DateTime(2026, 5, 1, 0, 0, 0, DateTimeKind.Utc),
                PartyId = 1,
                IsCancelled = false
            };

            var jInv = new Journal { Id = 1, CompanyId = 1, FinancialYearId = 1, VoucherNo = "INV-100", VoucherType = "Sales", VoucherDate = new DateTime(2026, 5, 1, 0, 0, 0, DateTimeKind.Utc), Status = JournalStatus.Posted };
            var jPayReversed = new Journal { Id = 2, CompanyId = 1, FinancialYearId = 1, VoucherNo = "RCP-1", VoucherType = "Receipt", VoucherDate = new DateTime(2026, 5, 2, 0, 0, 0, DateTimeKind.Utc), Status = JournalStatus.Reversed };
            var jPayReversal = new Journal { Id = 3, CompanyId = 1, FinancialYearId = 1, VoucherNo = "REV-1", VoucherType = "Journal", VoucherDate = new DateTime(2026, 5, 3, 0, 0, 0, DateTimeKind.Utc), Status = JournalStatus.Posted };

            db.Accounts.AddRange(custAcc, bankAcc, salesAcc);
            db.Parties.Add(party);
            db.Invoices.Add(inv);
            db.Journals.AddRange(jInv, jPayReversed, jPayReversal);
            db.JournalLines.AddRange(
                // Original invoice: Dr Customer 500, Cr Sales 500
                new JournalLine { Id = 1, JournalId = 1, AccountId = 1, InvoiceId = 100, Debit = 500m, Credit = 0m },
                new JournalLine { Id = 2, JournalId = 1, AccountId = 3, Debit = 0m, Credit = 500m },
                // Reversed receipt: Dr Bank 500, Cr Customer 500
                new JournalLine { Id = 3, JournalId = 2, AccountId = 2, Debit = 500m, Credit = 0m },
                new JournalLine { Id = 4, JournalId = 2, AccountId = 1, InvoiceId = 100, Debit = 0m, Credit = 500m },
                // Posted reversal of receipt: Dr Customer 500, Cr Bank 500
                new JournalLine { Id = 5, JournalId = 3, AccountId = 1, InvoiceId = 100, Debit = 500m, Credit = 0m },
                new JournalLine { Id = 6, JournalId = 3, AccountId = 2, Debit = 0m, Credit = 500m }
            );
            await db.SaveChangesAsync();

            var svc = new BankStatementReconService(db, null!);
            var csv = "Date,Narration,Debit,Credit\n2026-05-05,Customer A INV-100,0,500\n";
            var preview = await svc.ImportStatementAsync(new BankStatementImportRequestDto
            {
                BankAccountId = 2,
                FileName = "stmt.csv",
                ContentBase64 = Convert.ToBase64String(Encoding.UTF8.GetBytes(csv))
            }, 1);

            Assert.Single(preview.Lines);
            Assert.Equal(100, preview.Lines[0].SuggestedInvoiceId);
        }

        [Fact]
        public async Task H03_PhaseBAccountingReportService_IncludesInactiveAccountsWithPostedLines()
        {
            using var db = CreateDbContext();
            var inactiveExpense = new Account
            {
                Id = 1,
                CompanyId = 1,
                AccountCode = "EXP-OLD",
                AccountName = "Old Rent Expense",
                AccountGroup = "Operating Expenses",
                Nature = AccountNature.Debit,
                IsActive = false
            };
            var activeCash = new Account
            {
                Id = 2,
                CompanyId = 1,
                AccountCode = "CASH",
                AccountName = "Cash",
                AccountGroup = "Cash-in-Hand",
                Nature = AccountNature.Debit,
                IsActive = true
            };
            var inactiveZero = new Account
            {
                Id = 3,
                CompanyId = 1,
                AccountCode = "OLD-ZERO",
                AccountName = "Unused Inactive",
                AccountGroup = "Indirect Expenses",
                Nature = AccountNature.Debit,
                IsActive = false
            };

            var j = new Journal
            {
                Id = 1,
                CompanyId = 1,
                FinancialYearId = 1,
                VoucherNo = "PMT-1",
                VoucherType = "Payment",
                VoucherDate = new DateTime(2026, 5, 10, 0, 0, 0, DateTimeKind.Utc),
                Status = JournalStatus.Posted
            };

            db.Accounts.AddRange(inactiveExpense, activeCash, inactiveZero);
            db.Journals.Add(j);
            db.JournalLines.AddRange(
                new JournalLine { Id = 1, JournalId = 1, AccountId = 1, Debit = 1200m, Credit = 0m },
                new JournalLine { Id = 2, JournalId = 1, AccountId = 2, Debit = 0m, Credit = 1200m }
            );
            await db.SaveChangesAsync();

            var svc = new PhaseBAccountingReportService(db);

            // 1) GetFinancialStatementsAsync: inactive expense included in P&L and cumulativeNetProfit, BS stays balanced
            var fs = await svc.GetFinancialStatementsAsync(1, null, null);
            Assert.Contains(fs.TradingAndPnl.IndirectExpenses, x => x.AccountId == 1 && x.Amount == 1200m);
            Assert.Equal(-1200m, fs.TradingAndPnl.NetProfit);
            Assert.True(fs.BalanceSheet.IsBalanced);

            // 2) GetLedgerListAsync: includes inactive account with lines, excludes inactive account with no lines
            var ledgerList = await svc.GetLedgerListAsync(1, null, null, null, null);
            Assert.Contains(ledgerList, l => l.AccountId == 1);
            Assert.DoesNotContain(ledgerList, l => l.AccountId == 3);

            // 3) GetAccountLedgerAsync: drilling into inactive account returns statement instead of null
            var statement = await svc.GetAccountLedgerAsync(1, 1, null, null);
            Assert.NotNull(statement);
            Assert.Equal(1200m, statement!.ClosingBalance);
        }

        [Fact]
        public async Task H06_TradeOrderService_ConvertToInvoiceAsync_RejectsAlreadyConvertedOrder()
        {
            using var db = CreateDbContext();
            var company = new Company { Id = 1, CompanyCode = "C001", CompanyName = "Test Co", StateCode = "24", IsActive = true };
            var party = new Party { Id = 1, CompanyId = 1, PartyName = "Cust", PartyType = "Customer", AccountId = 1, IsActive = true };
            var prod = new Product { Id = 1, CompanyId = 1, ProductCode = "P1", ProductName = "Prod", IsStockItem = true, IsActive = true };
            var order = new TradeOrder
            {
                Id = 50,
                CompanyId = 1,
                FinancialYearId = 1,
                OrderNo = "SO-0050",
                OrderType = "SalesOrder",
                OrderDate = new DateTime(2026, 5, 1, 0, 0, 0, DateTimeKind.Utc),
                PartyId = 1,
                Status = "Converted",
                ConvertedInvoiceId = 999,
                Items = new List<TradeOrderItem>
                {
                    new() { Id = 1, ProductId = 1, Quantity = 2m, Rate = 100m, LineTotal = 200m }
                }
            };

            db.Companies.Add(company);
            db.Parties.Add(party);
            db.Products.Add(prod);
            db.TradeOrders.Add(order);
            await db.SaveChangesAsync();

            var invoiceSvc = new StubInvoiceService((_, _, _, _) => Task.FromResult(1000));
            var svc = new TradeOrderService(db, new StubSequenceService(), invoiceSvc);

            var ex = await Assert.ThrowsAsync<InvalidOperationException>(() =>
                svc.ConvertToInvoiceAsync(50, new ConvertOrderToInvoiceRequestDto(), 1, "admin"));
            Assert.Contains("already been converted", ex.Message, StringComparison.OrdinalIgnoreCase);
        }

        [Fact]
        public async Task H07_StockValuationService_ReconstructsHistoricalQtyBeforeSale_AndIgnoresCancelledAllocations()
        {
            using var db = CreateDbContext();
            var prod = new Product
            {
                Id = 1,
                CompanyId = 1,
                ProductCode = "P1",
                ProductName = "Widget",
                Category = "Hardware",
                IsStockItem = true,
                IsActive = true,
                CurrentStock = 0m
            };

            // Layer created on May 1 with OriginalQty = 10 @ 50, now fully sold (RemainingQty = 0)
            var layer = new InventoryLayer
            {
                Id = 10,
                CompanyId = 1,
                ProductId = 1,
                WarehouseId = 1,
                LayerDate = new DateTime(2026, 5, 1, 0, 0, 0, DateTimeKind.Utc),
                OriginalQty = 10m,
                RemainingQty = 0m,
                CostPrice = 50m,
                IsCancelled = false
            };

            var validSaleAfterAsOf = new Invoice
            {
                Id = 1,
                CompanyId = 1,
                FinancialYearId = 1,
                InvoiceNo = "INV-1",
                InvoiceType = "Sales",
                InvoiceDate = new DateTime(2026, 5, 15, 0, 0, 0, DateTimeKind.Utc),
                PartyId = 1,
                IsCancelled = false
            };
            var validSaleItem = new InvoiceItem { Id = 1, InvoiceId = 1, Invoice = validSaleAfterAsOf, ProductId = 1, Quantity = 10m };

            var cancelledSaleAfterAsOf = new Invoice
            {
                Id = 2,
                CompanyId = 1,
                FinancialYearId = 1,
                InvoiceNo = "INV-2",
                InvoiceType = "Sales",
                InvoiceDate = new DateTime(2026, 5, 16, 0, 0, 0, DateTimeKind.Utc),
                PartyId = 1,
                IsCancelled = true
            };
            var cancelledSaleItem = new InvoiceItem { Id = 2, InvoiceId = 2, Invoice = cancelledSaleAfterAsOf, ProductId = 1, Quantity = 5m };

            db.Products.Add(prod);
            db.InventoryLayers.Add(layer);
            db.Invoices.AddRange(validSaleAfterAsOf, cancelledSaleAfterAsOf);
            db.InvoiceItems.AddRange(validSaleItem, cancelledSaleItem);
            db.FIFOAllocations.AddRange(
                new FIFOAllocation { Id = 1, CompanyId = 1, InventoryLayerId = 10, SaleInvoiceItemId = 1, Quantity = 10m },
                new FIFOAllocation { Id = 2, CompanyId = 1, InventoryLayerId = 10, SaleInvoiceItemId = 2, Quantity = 5m }
            );
            await db.SaveChangesAsync();

            var svc = new StockValuationService(db);
            // As of May 10 (before the May 15 sale), historical qty should be 10 and value 500
            var rows = (await svc.GetStockValuationAsync(1, new DateTime(2026, 5, 10, 0, 0, 0, DateTimeKind.Utc))).ToList();

            Assert.Single(rows);
            Assert.Equal(10m, rows[0].CurrentStock);
            Assert.Equal(50m, rows[0].AvgCostPrice);
            Assert.Equal(500m, rows[0].TotalValue);
        }

        [Fact]
        public void F02_CompanyCreateDto_BusinessType_ValidatesLengthAndDefault()
        {
            var validDto = new CompanyCreateDto();
            Assert.Equal("Proprietorship", validDto.BusinessType);
            Assert.True(Validator.TryValidateObject(validDto, new ValidationContext(validDto), new List<ValidationResult>(), validateAllProperties: true));

            var invalidDto = new CompanyCreateDto
            {
                BusinessType = new string('X', 31)
            };
            var results = new List<ValidationResult>();
            bool isValid = Validator.TryValidateObject(invalidDto, new ValidationContext(invalidDto), results, validateAllProperties: true);
            Assert.False(isValid);
            Assert.Contains(results, r => r.MemberNames.Contains(nameof(CompanyCreateDto.BusinessType)));
        }
    }
}
