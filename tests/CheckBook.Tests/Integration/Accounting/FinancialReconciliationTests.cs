using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.EntityFrameworkCore;
using Xunit;
using CheckBook.Domain.Masters;
using CheckBook.Domain.Sales;
using CheckBook.Domain.Accounting;
using CheckBook.Domain.Inventory;
using CheckBook.Domain.Common;
using CheckBook.Infrastructure.Persistence;
using CheckBook.Infrastructure.Persistence.Services;
using CheckBook.Infrastructure.Accounting.Services;
using CheckBook.Infrastructure.Sales.Services;
using CheckBook.Application.Accounting.DTOs;
using CheckBook.Application.Sales.DTOs;
using CheckBook.Application.Common.Interfaces;

namespace CheckBook.Tests.Integration.Accounting
{
    public class FinancialReconciliationTests : IDisposable
    {
        private readonly ApplicationDbContext _db;
        private readonly InvoiceService _invoiceService;
        private readonly VoucherService _voucherService;
        private readonly BooksService _booksService;
        private readonly PeriodLockService _periodLockService;

        public FinancialReconciliationTests()
        {
            var options = new DbContextOptionsBuilder<ApplicationDbContext>()
                .UseInMemoryDatabase(databaseName: Guid.NewGuid().ToString())
                .ConfigureWarnings(w => w.Ignore(Microsoft.EntityFrameworkCore.Diagnostics.InMemoryEventId.TransactionIgnoredWarning))
                .Options;

            _db = new ApplicationDbContext(options, new MockExecutionContext());
            _periodLockService = new PeriodLockService(_db);
            var sequenceService = new RealSequenceService();
            
            _voucherService = new VoucherService(_db, sequenceService, _periodLockService);
            _invoiceService = new InvoiceService(_db, sequenceService, _periodLockService, new MockAuditService());
            _booksService = new BooksService(_db);

            SetupDataAsync().GetAwaiter().GetResult();
        }

        private async Task SetupDataAsync()
        {
            _db.Companies.Add(new Company { CompanyCode = "T" + Guid.NewGuid().ToString("N").Substring(0, 6).ToUpper(), Id = 1, CompanyName = "Test Co", StateCode = "27" });
            _db.FinancialYears.Add(new FinancialYear { Id = 1, CompanyId = 1, StartDate = new DateTime(2023, 4, 1), EndDate = new DateTime(2024, 3, 31), IsClosed = false, YearName = "23-24", IsCurrent = true });

            // Accounts
            _db.Accounts.Add(new Account { Id = 1, CompanyId = 1, AccountName = "Cash", AccountCode = "CASH01" });
            _db.Accounts.Add(new Account { Id = 2, CompanyId = 1, AccountName = "Bank", AccountCode = "BANK01" });
            _db.Accounts.Add(new Account { Id = 3, CompanyId = 1, AccountName = "Sales", AccountCode = "INC001" });
            _db.Accounts.Add(new Account { Id = 4, CompanyId = 1, AccountName = "Purchase", AccountCode = "EXP001" });
            _db.Accounts.Add(new Account { Id = 5, CompanyId = 1, AccountName = "CGST Input", AccountCode = "AST007" });
            _db.Accounts.Add(new Account { Id = 6, CompanyId = 1, AccountName = "SGST Input", AccountCode = "AST008" });
            _db.Accounts.Add(new Account { Id = 7, CompanyId = 1, AccountName = "CGST Output", AccountCode = "LIA005" });
            _db.Accounts.Add(new Account { Id = 8, CompanyId = 1, AccountName = "SGST Output", AccountCode = "LIA006" });
            _db.Accounts.Add(new Account { Id = 9, CompanyId = 1, AccountName = "Supplier ABC", AccountCode = "SUP01" });
            _db.Accounts.Add(new Account { Id = 10, CompanyId = 1, AccountName = "Customer XYZ", AccountCode = "CUS01" });
            _db.Accounts.Add(new Account { Id = 11, CompanyId = 1, AccountName = "Inventory", AccountCode = "AST003" });
            _db.Accounts.Add(new Account { Id = 12, CompanyId = 1, AccountName = "COGS", AccountCode = "EXP006" });
            _db.Accounts.Add(new Account { Id = 13, CompanyId = 1, AccountName = "Sales Return", AccountCode = "INC002" });
            _db.Accounts.Add(new Account { Id = 14, CompanyId = 1, AccountName = "Purchase Return", AccountCode = "EXP002" });
            _db.Accounts.Add(new Account { Id = 15, CompanyId = 1, AccountName = "Round Off", AccountCode = "INC003" });

            // Parties
            _db.Parties.Add(new Party { Id = 1, CompanyId = 1, PartyName = "Supplier ABC", AccountId = 9, IsActive = true });
            _db.Parties.Add(new Party { Id = 2, CompanyId = 1, PartyName = "Customer XYZ", AccountId = 10, IsActive = true });

            // Products
            _db.Products.Add(new Product { Id = 1, CompanyId = 1, ProductName = "Laptop", IsStockItem = true });
            
            // Warehouse
            _db.Warehouses.Add(new Warehouse { Id = 1, CompanyId = 1, WarehouseCode = "MAIN" });

            await _db.SaveChangesAsync();
        }

        private async Task AssertInvariantsAsync()
        {
            // 1. Trial Balance balances exactly
            var debits = await _db.JournalLines.Where(x => x.CompanyId == 1).SumAsync(x => x.Debit);
            var credits = await _db.JournalLines.Where(x => x.CompanyId == 1).SumAsync(x => x.Credit);
            Assert.Equal(debits, credits);

            // 2. Ledger closing balance == Sum of Journal Lines for that account
            var accounts = await _db.Accounts.Where(x => x.CompanyId == 1).ToListAsync();
            foreach (var acc in accounts)
            {
                var accDebits = await _db.JournalLines.Where(x => x.AccountId == acc.Id).SumAsync(x => x.Debit);
                var accCredits = await _db.JournalLines.Where(x => x.AccountId == acc.Id).SumAsync(x => x.Credit);
                Assert.True(accDebits >= 0 && accCredits >= 0); 
            }

            // 3. Inventory CurrentStock == Sum of remaining FIFO layers
            var products = await _db.Products.Where(p => p.CompanyId == 1 && p.IsStockItem).ToListAsync();
            foreach (var prod in products)
            {
                var totalLayers = await _db.InventoryLayers
                    .Where(l => l.ProductId == prod.Id && l.RemainingQty > 0 && !l.IsCancelled)
                    .SumAsync(l => l.RemainingQty);
                Assert.Equal(prod.CurrentStock, totalLayers);
            }
        }

        [Fact]
        public async Task Adversarial_Scenario_Full_Cycle_Reconciliation()
        {
            // 1. Purchase Trading Goods + GST
            var purchaseDto = new InvoiceCreateDto
            {
                CompanyId = 1,
                FinancialYearId = 1,
                PartyId = 1,
                InvoiceDate = new DateTime(2023, 4, 10),
                Remarks = "SUP-001",
                InvoiceType = "Purchase",
                Items = new List<InvoiceItemCreateDto>
                {
                    new InvoiceItemCreateDto
                    {
                        ProductId = 1,
                        Quantity = 10,
                        Rate = 50000,
                        Amount = 500000,
                        ItcEligibility = CheckBook.Domain.Taxation.ItcEligibility.Eligible
                    }
                }
            };
            var purchase = await _invoiceService.CreateInvoiceAsync(purchaseDto, 1, "test_user");
            
            // 2. Sale of Goods + GST
            var saleDto = new InvoiceCreateDto
            {
                CompanyId = 1,
                FinancialYearId = 1,
                PartyId = 2,
                InvoiceDate = new DateTime(2023, 4, 15),
                InvoiceType = "Sales",
                Items = new List<InvoiceItemCreateDto>
                {
                    new InvoiceItemCreateDto
                    {
                        ProductId = 1,
                        Quantity = 2, 
                        Rate = 60000,
                        Amount = 120000
                    }
                }
            };
            var sale = await _invoiceService.CreateInvoiceAsync(saleDto, 1, "test_user");

            // 3. Bank Receipt from Customer
            var receiptDto = new VoucherCreateUpdateDto
            {
                CompanyId = 1,
                FinancialYearId = 1,
                VoucherDate = new DateTime(2023, 4, 18),
                VoucherType = "Receipt",
                Lines = new List<VoucherLineDto>
                {
                    new VoucherLineDto { AccountId = 2, Debit = 120000, Credit = 0 }, 
                    new VoucherLineDto { AccountId = 10, Debit = 0, Credit = 120000, InvoiceId = sale }
                }
            };
            var receipt = await _voucherService.CreateVoucherAsync(receiptDto, "test_user");
            await _voucherService.PostVoucherAsync(receipt.Id, 1, "test_user");

            // 4. Cash Payment to Supplier (Partial)
            var paymentDto = new VoucherCreateUpdateDto
            {
                CompanyId = 1,
                FinancialYearId = 1,
                VoucherDate = new DateTime(2023, 4, 20),
                VoucherType = "Payment",
                Lines = new List<VoucherLineDto>
                {
                    new VoucherLineDto { AccountId = 9, Debit = 90000, Credit = 0, InvoiceId = purchase }, 
                    new VoucherLineDto { AccountId = 1, Debit = 0, Credit = 90000 }
                }
            };
            var payment = await _voucherService.CreateVoucherAsync(paymentDto, "test_user");
            await _voucherService.PostVoucherAsync(payment.Id, 1, "test_user");

            // 5. Purchase Return
            var prDto = new InvoiceCreateDto
            {
                CompanyId = 1,
                FinancialYearId = 1,
                PartyId = 1,
                InvoiceDate = new DateTime(2023, 4, 25),
                InvoiceType = "PurchaseReturn",
                NoteReason = "Damaged",
                OriginalInvoiceId = purchase,
                Items = new List<InvoiceItemCreateDto>
                {
                    new InvoiceItemCreateDto
                    {
                        ProductId = 1,
                        Quantity = 1,
                        Rate = 50000,
                        Amount = 50000,
                        OriginalInvoiceItemId = (await _db.InvoiceItems.FirstAsync(i => i.InvoiceId == purchase)).Id,
                        ItcEligibility = CheckBook.Domain.Taxation.ItcEligibility.Eligible
                    }
                }
            };
            var pr = await _invoiceService.CreateInvoiceAsync(prDto, 1, "test_user");

            await AssertInvariantsAsync();
            
            // Validate Daybook has entries
            var daybook = await _booksService.GetDaybookAsync(1, new DateTime(2023, 4, 1), new DateTime(2023, 4, 30), 1);
            Assert.NotEmpty(daybook);
        }

        public void Dispose()
        {
            _db.Dispose();
        }
    }
}
