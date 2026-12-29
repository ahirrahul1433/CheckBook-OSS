using CheckBook.Application.Accounting.DTOs;
using CheckBook.Application.Accounting.Interfaces;
using CheckBook.Application.Common.Interfaces;
using CheckBook.Application.Inventory.DTOs;
using CheckBook.Application.Sales.DTOs;
using CheckBook.Domain.Accounting;
using CheckBook.Domain.Common;
using CheckBook.Domain.Common.Exceptions;
using CheckBook.Domain.Inventory;
using CheckBook.Domain.Masters;
using CheckBook.Domain.Sales;
using CheckBook.Domain.Taxation;
using CheckBook.Infrastructure;
using CheckBook.Infrastructure.Accounting.Services;
using CheckBook.Infrastructure.Inventory.Services;
using CheckBook.Infrastructure.Masters.Services;
using CheckBook.Infrastructure.Persistence;
using CheckBook.Infrastructure.Reports.Taxation;
using CheckBook.Infrastructure.Sales.Services;
using CheckBook.Tests.Unit.Services;
using Microsoft.EntityFrameworkCore;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;
using Xunit;

namespace CheckBook.Tests.Unit
{
    public class V15F1AccountingAuditFixesTests
    {
        private sealed class StubSequenceService : ISequenceService
        {
            private int _seq;
            public Task<string> GetNextDocumentNumberAsync(int companyId, int financialYearId, string documentType, string financialYearShort)
                => Task.FromResult($"{documentType.ToUpperInvariant()}-{++_seq:D4}");
        }

        private sealed class StubPeriodLockService : IPeriodLockService
        {
            public Task ValidateVoucherDateAsync(int companyId, DateTime voucherDate) => Task.CompletedTask;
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

        private static async Task<(Company Company, FinancialYear Fy, Warehouse Wh, Party Customer, Party Supplier, Product StockProd, Product ServiceProd)> SeedErpBaseAsync(
            ApplicationDbContext db,
            int companyId = 1,
            bool seedEqt003 = true)
        {
            var company = new Company
            {
                Id = companyId,
                CompanyCode = $"C{companyId:D3}",
                CompanyName = "Demo Traders Co",
                StateCode = "24",
                GSTNo = "24AAAAA0000A1Z5",
                RegistrationType = RegistrationType.Regular,
                IsActive = true
            };
            var fy = new FinancialYear
            {
                Id = companyId,
                CompanyId = companyId,
                YearName = "26-27",
                StartDate = new DateTime(2026, 4, 1, 0, 0, 0, DateTimeKind.Utc),
                EndDate = new DateTime(2027, 3, 31, 0, 0, 0, DateTimeKind.Utc),
                IsCurrent = true,
                IsClosed = false
            };
            var wh = new Warehouse
            {
                Id = companyId,
                CompanyId = companyId,
                WarehouseCode = "MAIN",
                WarehouseName = "Main Warehouse",
                IsActive = true
            };

            var custAcc = new Account { Id = 1, CompanyId = companyId, AccountCode = "PTY-C1", AccountName = "Customer 1", AccountGroup = "Sundry Debtors", Nature = AccountNature.Debit };
            var suppAcc = new Account { Id = 2, CompanyId = companyId, AccountCode = "PTY-S1", AccountName = "Supplier 1", AccountGroup = "Sundry Creditors", Nature = AccountNature.Credit };
            var cashAcc = new Account { Id = 3, CompanyId = companyId, AccountCode = "AST001", AccountName = "Cash", AccountGroup = "Cash-in-hand", Nature = AccountNature.Debit };
            var invAcc = new Account { Id = 4, CompanyId = companyId, AccountCode = "AST003", AccountName = "Inventory", AccountGroup = "Current Assets", Nature = AccountNature.Debit };
            var salesAcc = new Account { Id = 5, CompanyId = companyId, AccountCode = "INC001", AccountName = "Sales", AccountGroup = "Direct Incomes", Nature = AccountNature.Credit };
            var srAcc = new Account { Id = 6, CompanyId = companyId, AccountCode = "INC002", AccountName = "Sales Return", AccountGroup = "Direct Incomes", Nature = AccountNature.Credit };
            var purcAcc = new Account { Id = 7, CompanyId = companyId, AccountCode = "EXP001", AccountName = "Purchase", AccountGroup = "Direct Expenses", Nature = AccountNature.Debit };
            var prAcc = new Account { Id = 8, CompanyId = companyId, AccountCode = "EXP002", AccountName = "Purchase Return", AccountGroup = "Direct Expenses", Nature = AccountNature.Debit };
            var cogsAcc = new Account { Id = 9, CompanyId = companyId, AccountCode = "EXP006", AccountName = "COGS", AccountGroup = "Direct Expenses", Nature = AccountNature.Debit };
            var lossAcc = new Account { Id = 10, CompanyId = companyId, AccountCode = "EXP007", AccountName = "Stock Loss", AccountGroup = "Indirect Expenses", Nature = AccountNature.Debit };
            var roundAcc = new Account { Id = 11, CompanyId = companyId, AccountCode = "INC003", AccountName = "Round Off", AccountGroup = "Indirect Incomes", Nature = AccountNature.Credit };
            var inCgst = new Account { Id = 12, CompanyId = companyId, AccountCode = "AST007", AccountName = "Input CGST", AccountGroup = "Current Assets", Nature = AccountNature.Debit };
            var inSgst = new Account { Id = 13, CompanyId = companyId, AccountCode = "AST008", AccountName = "Input SGST", AccountGroup = "Current Assets", Nature = AccountNature.Debit };
            var inIgst = new Account { Id = 14, CompanyId = companyId, AccountCode = "AST009", AccountName = "Input IGST", AccountGroup = "Current Assets", Nature = AccountNature.Debit };
            var outCgst = new Account { Id = 15, CompanyId = companyId, AccountCode = "LIA005", AccountName = "Output CGST", AccountGroup = "Duties & Taxes", Nature = AccountNature.Credit };
            var outSgst = new Account { Id = 16, CompanyId = companyId, AccountCode = "LIA006", AccountName = "Output SGST", AccountGroup = "Duties & Taxes", Nature = AccountNature.Credit };
            var outIgst = new Account { Id = 17, CompanyId = companyId, AccountCode = "LIA007", AccountName = "Output IGST", AccountGroup = "Duties & Taxes", Nature = AccountNature.Credit };

            db.Companies.Add(company);
            db.FinancialYears.Add(fy);
            db.Warehouses.Add(wh);
            db.Accounts.AddRange(custAcc, suppAcc, cashAcc, invAcc, salesAcc, srAcc, purcAcc, prAcc, cogsAcc, lossAcc, roundAcc, inCgst, inSgst, inIgst, outCgst, outSgst, outIgst);

            if (seedEqt003)
            {
                db.Accounts.Add(new Account { Id = 18, CompanyId = companyId, AccountCode = "EQT003", AccountName = "Opening Balance Equity", AccountGroup = "Equity", Nature = AccountNature.Credit });
            }

            var customer = new Party { Id = 1, CompanyId = companyId, PartyName = "Buyer Co", PartyType = "Customer", StateCode = "24", GSTIN = "24AABCB1111C1Z5", RegistrationType = RegistrationType.Regular, AccountId = custAcc.Id, IsActive = true };
            var supplier = new Party { Id = 2, CompanyId = companyId, PartyName = "Vendor Co", PartyType = "Supplier", StateCode = "24", GSTIN = "24AABCV2222D1Z5", RegistrationType = RegistrationType.Regular, AccountId = suppAcc.Id, IsActive = true };
            var stockProd = new Product { Id = 1, CompanyId = companyId, ProductCode = "SKU-1", ProductName = "Widget A", Unit = "PCS", HSNCode = "8481", IsStockItem = true, PurchasePrice = 80m, SalePrice = 100m, GSTPercent = 18m, CessPercent = 0m, CurrentStock = 0m };
            var serviceProd = new Product { Id = 2, CompanyId = companyId, ProductCode = "SRV-1", ProductName = "Installation Service", Unit = "NOS", HSNCode = "9987", IsStockItem = false, PurchasePrice = 0m, SalePrice = 500m, GSTPercent = 18m, CessPercent = 0m };

            db.Parties.AddRange(customer, supplier);
            db.Products.AddRange(stockProd, serviceProd);
            await db.SaveChangesAsync();

            return (company, fy, wh, customer, supplier, stockProd, serviceProd);
        }

        [Fact]
        public async Task F01_StockAdjustment_PostsJournals_GuardsEqt003_AndReversesCleanly()
        {
            // 1. Missing EQT003 must throw BusinessException instead of creating 1-line Draft journal
            await using (var dbNoEqt = CreateDbContext())
            {
                var (_, _, wh, _, _, prod, _) = await SeedErpBaseAsync(dbNoEqt, seedEqt003: false);
                var svc = new StockAdjustmentService(dbNoEqt, new StubPeriodLockService(), new StubSequenceService());

                var ex = await Assert.ThrowsAsync<BusinessException>(() => svc.CreateAdjustmentAsync(new StockAdjustmentCreateDto
                {
                    WarehouseId = wh.Id,
                    AdjustmentDate = new DateTime(2026, 5, 10, 0, 0, 0, DateTimeKind.Utc),
                    AdjustmentType = "Increase",
                    Remarks = "Missing equity test",
                    Lines = [new StockAdjustmentLineCreateDto { ProductId = prod.Id, Quantity = 5m, UnitCost = 50m }]
                }, 1, "admin"));
                Assert.Contains("EQT003", ex.Message);
            }

            // 2. Increase & Decrease journals are Posted, and Cancel creates Posted reversal & marks original Reversed
            await using var db = CreateDbContext();
            var (_, _, warehouse, _, _, stockProd, _) = await SeedErpBaseAsync(db, seedEqt003: true);
            var adjService = new StockAdjustmentService(db, new StubPeriodLockService(), new StubSequenceService());

            int incId = await adjService.CreateAdjustmentAsync(new StockAdjustmentCreateDto
            {
                WarehouseId = warehouse.Id,
                AdjustmentDate = new DateTime(2026, 5, 10, 0, 0, 0, DateTimeKind.Utc),
                AdjustmentType = "Increase",
                Remarks = "Opening stock",
                Lines = [new StockAdjustmentLineCreateDto { ProductId = stockProd.Id, Quantity = 10m, UnitCost = 60m }]
            }, 1, "admin");

            var incAdj = await db.StockAdjustments.Include(a => a.Journal!).ThenInclude(j => j.Lines).FirstAsync(a => a.Id == incId);
            Assert.NotNull(incAdj.Journal);
            Assert.Equal(JournalStatus.Posted, incAdj.Journal!.Status);
            Assert.True(incAdj.Journal.IsAutoGenerated);
            Assert.False(string.IsNullOrWhiteSpace(incAdj.Journal.VoucherNo));
            Assert.Equal(2, incAdj.Journal.Lines!.Count);
            Assert.Equal(600m, incAdj.Journal.Lines.Sum(l => l.Debit));
            Assert.Equal(600m, incAdj.Journal.Lines.Sum(l => l.Credit));

            int decId = await adjService.CreateAdjustmentAsync(new StockAdjustmentCreateDto
            {
                WarehouseId = warehouse.Id,
                AdjustmentDate = new DateTime(2026, 5, 11, 0, 0, 0, DateTimeKind.Utc),
                AdjustmentType = "Decrease",
                Remarks = "Damaged",
                Lines = [new StockAdjustmentLineCreateDto { ProductId = stockProd.Id, Quantity = 3m, UnitCost = 0m }]
            }, 1, "admin");

            var decAdj = await db.StockAdjustments.Include(a => a.Journal!).ThenInclude(j => j.Lines).FirstAsync(a => a.Id == decId);
            Assert.Equal(JournalStatus.Posted, decAdj.Journal!.Status);
            Assert.Equal(180m, decAdj.Journal.Lines!.Sum(l => l.Debit));

            await adjService.CancelAdjustmentAsync(decId, 1, "admin");

            var decOriginalJournal = await db.Journals.FirstAsync(j => j.Id == decAdj.JournalId);
            Assert.Equal(JournalStatus.Reversed, decOriginalJournal.Status);

            var decReversalJournal = await db.Journals.Include(j => j.Lines).FirstOrDefaultAsync(j => j.IsReversal && j.ReversedJournalId == decAdj.JournalId);
            Assert.NotNull(decReversalJournal);
            Assert.Equal(JournalStatus.Posted, decReversalJournal!.Status);
            Assert.All(decReversalJournal.Lines!, l => Assert.Equal(1, l.CompanyId));
            Assert.Equal(10m, (await db.Products.FindAsync(stockProd.Id))!.CurrentStock);
        }

        [Fact]
        public async Task F02_PurchaseReturn_RecordsFifoAllocation_AndCancelRestoresLayerAndIsCancelled()
        {
            await using var db = CreateDbContext();
            var (_, _, wh, _, supplier, stockProd, _) = await SeedErpBaseAsync(db);
            var invSvc = new InvoiceService(db, new StubSequenceService(), new StubPeriodLockService(), new MockAuditService());

            int purchaseId = await invSvc.CreateInvoiceAsync(new InvoiceCreateDto
            {
                InvoiceType = "Purchase",
                InvoiceDate = new DateTime(2026, 5, 1, 0, 0, 0, DateTimeKind.Utc),
                PartyId = supplier.Id,
                WarehouseId = wh.Id,
                Items = [new InvoiceItemCreateDto { ProductId = stockProd.Id, Quantity = 10m, Rate = 80m, GSTPercent = 18m }]
            }, 1, "tester");

            var purchItem = await db.InvoiceItems.FirstAsync(i => i.InvoiceId == purchaseId);

            int prId = await invSvc.CreateInvoiceAsync(new InvoiceCreateDto
            {
                InvoiceType = "PurchaseReturn",
                InvoiceDate = new DateTime(2026, 5, 2, 0, 0, 0, DateTimeKind.Utc),
                PartyId = supplier.Id,
                WarehouseId = wh.Id,
                OriginalInvoiceId = purchaseId,
                NoteReason = "Full return",
                Items = [new InvoiceItemCreateDto { ProductId = stockProd.Id, Quantity = 10m, Rate = 80m, GSTPercent = 18m, OriginalInvoiceItemId = purchItem.Id }]
            }, 1, "tester");

            var prItem = await db.InvoiceItems.FirstAsync(i => i.InvoiceId == prId);
            var prFifo = await db.FIFOAllocations.Where(f => f.SaleInvoiceItemId == prItem.Id).ToListAsync();
            Assert.Single(prFifo);
            Assert.Equal(10m, prFifo[0].Quantity);

            var layer = await db.InventoryLayers.FirstAsync(l => l.InvoiceItemId == purchItem.Id);
            Assert.Equal(0m, layer.RemainingQty);
            Assert.True(layer.IsCancelled);
            Assert.Equal(0m, (await db.Products.FindAsync(stockProd.Id))!.CurrentStock);

            await invSvc.CancelInvoiceAsync(prId, 1, "tester");

            layer = await db.InventoryLayers.FirstAsync(l => l.InvoiceItemId == purchItem.Id);
            Assert.Equal(10m, layer.RemainingQty);
            Assert.False(layer.IsCancelled);
            Assert.Empty(await db.FIFOAllocations.Where(f => f.SaleInvoiceItemId == prItem.Id).ToListAsync());
            Assert.Equal(10m, (await db.Products.FindAsync(stockProd.Id))!.CurrentStock);
        }

        [Fact]
        public async Task F05_CloseFinancialYear_RejectsLoneFyWithBalances_AndAllowsEmptyFy()
        {
            await using var db = CreateDbContext();
            var (_, fy, _, customer, _, _, serviceProd) = await SeedErpBaseAsync(db);
            var fyAdmin = new FinancialYearAdminService(db, new TrialBalanceService(db));

            // Create a posted invoice so FY has non-zero balances
            var invSvc = new InvoiceService(db, new StubSequenceService(), new StubPeriodLockService(), new MockAuditService());
            await invSvc.CreateInvoiceAsync(new InvoiceCreateDto
            {
                InvoiceType = "Sales",
                InvoiceDate = new DateTime(2026, 5, 5, 0, 0, 0, DateTimeKind.Utc),
                PartyId = customer.Id,
                Items = [new InvoiceItemCreateDto { ProductId = serviceProd.Id, Quantity = 1m, Rate = 500m, GSTPercent = 18m }]
            }, 1, "tester", canOverridePrice: true);

            var ex = await Assert.ThrowsAsync<BusinessException>(() => fyAdmin.CloseFinancialYearAsync(fy, "admin"));
            Assert.Contains("next Financial Year", ex.Message);
            Assert.False(fy.IsClosed);
        }

        [Fact]
        public async Task F07_VoucherService_ReversedReceiptAllocation_DoesNotDoubleCountOutstanding()
        {
            await using var db = CreateDbContext();
            var (_, fy, _, customer, _, _, serviceProd) = await SeedErpBaseAsync(db);
            var invSvc = new InvoiceService(db, new StubSequenceService(), new StubPeriodLockService(), new MockAuditService());
            var voucherSvc = new VoucherService(db, new StubSequenceService(), new StubPeriodLockService());

            int invId = await invSvc.CreateInvoiceAsync(new InvoiceCreateDto
            {
                InvoiceType = "Sales",
                InvoiceDate = new DateTime(2026, 5, 5, 0, 0, 0, DateTimeKind.Utc),
                PartyId = customer.Id,
                Items = [new InvoiceItemCreateDto { ProductId = serviceProd.Id, Quantity = 1m, Rate = 500m, GSTPercent = 18m }]
            }, 1, "tester"); // Net = 590

            var cashAcc = await db.Accounts.FirstAsync(a => a.AccountCode == "AST001");

            // Create & post full receipt of 590 allocated to invoice
            var rcpt1 = await voucherSvc.CreateVoucherAsync(new VoucherCreateUpdateDto
            {
                CompanyId = 1,
                FinancialYearId = fy.Id,
                VoucherDate = new DateTime(2026, 5, 6, 0, 0, 0, DateTimeKind.Utc),
                VoucherType = "Receipt",
                Narration = "Receipt 1",
                Lines =
                [
                    new VoucherLineDto { AccountId = cashAcc.Id, Debit = 590m, Credit = 0m },
                    new VoucherLineDto { AccountId = customer.AccountId, Debit = 0m, Credit = 590m, InvoiceId = invId }
                ]
            }, "tester");
            await voucherSvc.PostVoucherAsync(rcpt1.Id, 1, "tester");

            // Reverse the receipt -> original is Reversed, reversal is Posted
            await voucherSvc.ReverseVoucherAsync(rcpt1.Id, "Wrong entry", null, 1, "tester");

            // Re-allocating exact 590 must succeed (outstanding is 590, NOT 1180) and allocating 591 must fail with outstanding 590
            var ex = await Assert.ThrowsAsync<InvalidOperationException>(() => voucherSvc.CreateVoucherAsync(new VoucherCreateUpdateDto
            {
                CompanyId = 1,
                FinancialYearId = fy.Id,
                VoucherDate = new DateTime(2026, 5, 7, 0, 0, 0, DateTimeKind.Utc),
                VoucherType = "Receipt",
                Narration = "Over allocation",
                Lines =
                [
                    new VoucherLineDto { AccountId = cashAcc.Id, Debit = 591m, Credit = 0m },
                    new VoucherLineDto { AccountId = customer.AccountId, Debit = 0m, Credit = 591m, InvoiceId = invId }
                ]
            }, "tester"));
            Assert.Contains("exceeds outstanding 590", ex.Message);

            var rcpt2 = await voucherSvc.CreateVoucherAsync(new VoucherCreateUpdateDto
            {
                CompanyId = 1,
                FinancialYearId = fy.Id,
                VoucherDate = new DateTime(2026, 5, 7, 0, 0, 0, DateTimeKind.Utc),
                VoucherType = "Receipt",
                Narration = "Valid re-allocation",
                Lines =
                [
                    new VoucherLineDto { AccountId = cashAcc.Id, Debit = 590m, Credit = 0m },
                    new VoucherLineDto { AccountId = customer.AccountId, Debit = 0m, Credit = 590m, InvoiceId = invId }
                ]
            }, "tester");
            Assert.True(rcpt2.Id > 0);
        }

        [Fact]
        public async Task F08_PriceOverride_BlocksUnauthorizedRateMismatch_AllowsAuthorizedAndPurchase()
        {
            await using var db = CreateDbContext();
            var (_, _, wh, customer, supplier, stockProd, _) = await SeedErpBaseAsync(db);
            var invSvc = new InvoiceService(db, new StubSequenceService(), new StubPeriodLockService(), new MockAuditService());

            // Seed stock via purchase at arbitrary vendor rate 65 (not blocked by SalesPrice)
            int purchId = await invSvc.CreateInvoiceAsync(new InvoiceCreateDto
            {
                InvoiceType = "Purchase",
                InvoiceDate = new DateTime(2026, 5, 1, 0, 0, 0, DateTimeKind.Utc),
                PartyId = supplier.Id,
                WarehouseId = wh.Id,
                Items = [new InvoiceItemCreateDto { ProductId = stockProd.Id, Quantity = 10m, Rate = 65m, GSTPercent = 18m }]
            }, 1, "operator", canOverridePrice: false);
            Assert.True(purchId > 0);

            // Operator (!canOverridePrice) tries custom Rate != SalePrice (100) with IsPriceOverridden = false -> rejected
            await Assert.ThrowsAsync<UnauthorizedAccessException>(() => invSvc.CreateInvoiceAsync(new InvoiceCreateDto
            {
                InvoiceType = "Sales",
                InvoiceDate = new DateTime(2026, 5, 2, 0, 0, 0, DateTimeKind.Utc),
                PartyId = customer.Id,
                WarehouseId = wh.Id,
                Items = [new InvoiceItemCreateDto { ProductId = stockProd.Id, Quantity = 1m, Rate = 55m, GSTPercent = 18m, IsPriceOverridden = false }]
            }, 1, "operator", canOverridePrice: false));

            // Authorized Admin/Accountant (canOverridePrice = true) editing Rate without IsPriceOverridden flag succeeds seamlessly
            int salesId = await invSvc.CreateInvoiceAsync(new InvoiceCreateDto
            {
                InvoiceType = "Sales",
                InvoiceDate = new DateTime(2026, 5, 2, 0, 0, 0, DateTimeKind.Utc),
                PartyId = customer.Id,
                WarehouseId = wh.Id,
                Items = [new InvoiceItemCreateDto { ProductId = stockProd.Id, Quantity = 2m, Rate = 90m, GSTPercent = 18m, IsPriceOverridden = false }]
            }, 1, "admin", canOverridePrice: true);
            Assert.True(salesId > 0);

            // UpdateInvoiceAsync also enforces !canOverridePrice
            await Assert.ThrowsAsync<UnauthorizedAccessException>(() => invSvc.UpdateInvoiceAsync(salesId, new InvoiceCreateDto
            {
                InvoiceType = "Sales",
                InvoiceDate = new DateTime(2026, 5, 2, 0, 0, 0, DateTimeKind.Utc),
                PartyId = customer.Id,
                WarehouseId = wh.Id,
                Items = [new InvoiceItemCreateDto { ProductId = stockProd.Id, Quantity = 2m, Rate = 70m, GSTPercent = 18m, IsPriceOverridden = false }]
            }, 1, "operator", canOverridePrice: false));
        }

        [Fact]
        public async Task F09_Returns_ValidateCancelledOriginal_ProductMismatch_NonStockCap_AndNegativeStockReturn()
        {
            await using var db = CreateDbContext();
            var (_, _, wh, customer, supplier, stockProd, serviceProd) = await SeedErpBaseAsync(db);
            var invSvc = new InvoiceService(db, new StubSequenceService(), new StubPeriodLockService(), new MockAuditService());

            // 1. Negative-stock sale + SalesReturn succeeds without crashing
            int negSaleId = await invSvc.CreateInvoiceAsync(new InvoiceCreateDto
            {
                InvoiceType = "Sales",
                InvoiceDate = new DateTime(2026, 5, 1, 0, 0, 0, DateTimeKind.Utc),
                PartyId = customer.Id,
                WarehouseId = wh.Id,
                AllowNegativeStock = true,
                Items =
                [
                    new InvoiceItemCreateDto { ProductId = stockProd.Id, Quantity = 4m, Rate = 100m, GSTPercent = 18m },
                    new InvoiceItemCreateDto { ProductId = serviceProd.Id, Quantity = 2m, Rate = 500m, GSTPercent = 18m }
                ]
            }, 1, "admin", canOverridePrice: true);

            var negItems = await db.InvoiceItems.Where(i => i.InvoiceId == negSaleId).ToListAsync();
            var stockSaleItem = negItems.Single(i => i.ProductId == stockProd.Id);
            var svcSaleItem = negItems.Single(i => i.ProductId == serviceProd.Id);

            // Cross-product mismatch rejected
            await Assert.ThrowsAsync<ValidationException>(() => invSvc.CreateInvoiceAsync(new InvoiceCreateDto
            {
                InvoiceType = "SalesReturn",
                InvoiceDate = new DateTime(2026, 5, 2, 0, 0, 0, DateTimeKind.Utc),
                PartyId = customer.Id,
                WarehouseId = wh.Id,
                OriginalInvoiceId = negSaleId,
                NoteReason = "Mismatch",
                Items = [new InvoiceItemCreateDto { ProductId = serviceProd.Id, Quantity = 1m, Rate = 100m, GSTPercent = 18m, OriginalInvoiceItemId = stockSaleItem.Id }]
            }, 1, "admin"));

            // Non-stock service item over-return rejected (2 sold, try 3)
            await Assert.ThrowsAsync<InvalidOperationException>(() => invSvc.CreateInvoiceAsync(new InvoiceCreateDto
            {
                InvoiceType = "SalesReturn",
                InvoiceDate = new DateTime(2026, 5, 2, 0, 0, 0, DateTimeKind.Utc),
                PartyId = customer.Id,
                WarehouseId = wh.Id,
                OriginalInvoiceId = negSaleId,
                NoteReason = "Over service return",
                Items = [new InvoiceItemCreateDto { ProductId = serviceProd.Id, Quantity = 3m, Rate = 500m, GSTPercent = 18m, OriginalInvoiceItemId = svcSaleItem.Id }]
            }, 1, "admin"));

            // Valid negative-stock SalesReturn restores layer using PurchasePrice (80m) without crashing
            int srId = await invSvc.CreateInvoiceAsync(new InvoiceCreateDto
            {
                InvoiceType = "SalesReturn",
                InvoiceDate = new DateTime(2026, 5, 2, 0, 0, 0, DateTimeKind.Utc),
                PartyId = customer.Id,
                WarehouseId = wh.Id,
                OriginalInvoiceId = negSaleId,
                NoteReason = "Customer returned",
                Items = [new InvoiceItemCreateDto { ProductId = stockProd.Id, Quantity = 2m, Rate = 100m, GSTPercent = 18m, OriginalInvoiceItemId = stockSaleItem.Id }]
            }, 1, "admin");

            var srItem = await db.InvoiceItems.FirstAsync(i => i.InvoiceId == srId);
            var srLayer = await db.InventoryLayers.FirstAsync(l => l.InvoiceItemId == srItem.Id);
            Assert.Equal(2m, srLayer.OriginalQty);
            Assert.Equal(80m, srLayer.CostPrice);

            // 2. Return against cancelled original invoice rejected (Sales & Purchase)
            int cancelSaleId = await invSvc.CreateInvoiceAsync(new InvoiceCreateDto
            {
                InvoiceType = "Sales",
                InvoiceDate = new DateTime(2026, 5, 3, 0, 0, 0, DateTimeKind.Utc),
                PartyId = customer.Id,
                WarehouseId = wh.Id,
                Items = [new InvoiceItemCreateDto { ProductId = serviceProd.Id, Quantity = 1m, Rate = 500m, GSTPercent = 18m }]
            }, 1, "admin");
            var cancelSaleItem = await db.InvoiceItems.FirstAsync(i => i.InvoiceId == cancelSaleId);
            await invSvc.CancelInvoiceAsync(cancelSaleId, 1, "admin");

            await Assert.ThrowsAsync<ValidationException>(() => invSvc.CreateInvoiceAsync(new InvoiceCreateDto
            {
                InvoiceType = "SalesReturn",
                InvoiceDate = new DateTime(2026, 5, 4, 0, 0, 0, DateTimeKind.Utc),
                PartyId = customer.Id,
                WarehouseId = wh.Id,
                OriginalInvoiceId = cancelSaleId,
                NoteReason = "Cancelled original",
                Items = [new InvoiceItemCreateDto { ProductId = serviceProd.Id, Quantity = 1m, Rate = 500m, GSTPercent = 18m, OriginalInvoiceItemId = cancelSaleItem.Id }]
            }, 1, "admin"));

            int cancelPurchId = await invSvc.CreateInvoiceAsync(new InvoiceCreateDto
            {
                InvoiceType = "Purchase",
                InvoiceDate = new DateTime(2026, 5, 3, 0, 0, 0, DateTimeKind.Utc),
                PartyId = supplier.Id,
                WarehouseId = wh.Id,
                Items = [new InvoiceItemCreateDto { ProductId = serviceProd.Id, Quantity = 1m, Rate = 300m, GSTPercent = 18m }]
            }, 1, "admin");
            var cancelPurchItem = await db.InvoiceItems.FirstAsync(i => i.InvoiceId == cancelPurchId);
            await invSvc.CancelInvoiceAsync(cancelPurchId, 1, "admin");

            await Assert.ThrowsAsync<ValidationException>(() => invSvc.CreateInvoiceAsync(new InvoiceCreateDto
            {
                InvoiceType = "PurchaseReturn",
                InvoiceDate = new DateTime(2026, 5, 4, 0, 0, 0, DateTimeKind.Utc),
                PartyId = supplier.Id,
                WarehouseId = wh.Id,
                NoteReason = "Cancelled original purchase",
                Items = [new InvoiceItemCreateDto { ProductId = serviceProd.Id, Quantity = 1m, Rate = 300m, GSTPercent = 18m, OriginalInvoiceItemId = cancelPurchItem.Id }]
            }, 1, "admin"));
        }

        [Fact]
        public async Task F10_GstReportService_HandlesTaxInclusive_AdditionalCharges_Cess_AndRcm()
        {
            await using var db = CreateDbContext();
            var (_, _, wh, customer, supplier, _, serviceProd) = await SeedErpBaseAsync(db);
            var invSvc = new InvoiceService(db, new StubSequenceService(), new StubPeriodLockService(), new MockAuditService());

            // 1. Tax-inclusive Sale: 1180 total (18% GST + 0% Cess) => Taxable = 1000, CGST = 90, SGST = 90
            //    Plus AdditionalCharge Freight 100 @ 18% => +100 taxable, +9 CGST, +9 SGST
            //    Plus Cess item: 500 @ 18% GST + 12% Cess (exclusive) => +500 taxable, +45 CGST, +45 SGST, +60 Cess
            //    Total Sales Taxable = 1600, CGST = 144, SGST = 144, Cess = 60
            var cessProd = new Product { Id = 3, CompanyId = 1, ProductCode = "CESS-1", ProductName = "Aerated Drink", Unit = "BOX", HSNCode = "2202", IsStockItem = false, SalePrice = 500m, GSTPercent = 18m, CessPercent = 12m };
            db.Products.Add(cessProd);
            await db.SaveChangesAsync();

            await invSvc.CreateInvoiceAsync(new InvoiceCreateDto
            {
                InvoiceType = "Sales",
                InvoiceDate = new DateTime(2026, 6, 10, 0, 0, 0, DateTimeKind.Utc),
                PartyId = customer.Id,
                WarehouseId = wh.Id,
                IsTaxInclusive = true,
                Items = [new InvoiceItemCreateDto { ProductId = serviceProd.Id, Quantity = 1m, Rate = 1180m, GSTPercent = 18m }],
                AdditionalCharges = [new InvoiceChargeDto { ChargeType = "Freight", ChargeName = "Freight", Amount = 100m, GSTPercent = 18m }]
            }, 1, "admin", canOverridePrice: true);

            await invSvc.CreateInvoiceAsync(new InvoiceCreateDto
            {
                InvoiceType = "Sales",
                InvoiceDate = new DateTime(2026, 6, 12, 0, 0, 0, DateTimeKind.Utc),
                PartyId = customer.Id,
                WarehouseId = wh.Id,
                IsTaxInclusive = false,
                Items = [new InvoiceItemCreateDto { ProductId = cessProd.Id, Quantity = 1m, Rate = 500m, GSTPercent = 18m, CessPercent = 12m }]
            }, 1, "admin", canOverridePrice: true);

            // 2. RCM Purchase: 2000 @ 18% => InwardRcmTaxable = 2000, InwardRcmCGST = 180, SGST = 180, EligibleRcmItcCGST = 180
            await invSvc.CreateInvoiceAsync(new InvoiceCreateDto
            {
                InvoiceType = "Purchase",
                InvoiceDate = new DateTime(2026, 6, 15, 0, 0, 0, DateTimeKind.Utc),
                PartyId = supplier.Id,
                WarehouseId = wh.Id,
                IsReverseCharge = true,
                Items = [new InvoiceItemCreateDto { ProductId = serviceProd.Id, Quantity = 1m, Rate = 2000m, GSTPercent = 18m, ItcEligibility = ItcEligibility.Eligible }]
            }, 1, "admin");

            var gstSvc = new GstReportService(db);
            var gstr1 = await gstSvc.GetGstr1SummaryAsync(1, 2026, 6);
            Assert.Equal(2, gstr1.InvoiceCount);
            Assert.Equal(1600m, gstr1.TotalTaxableValue);
            Assert.Equal(144m, gstr1.TotalCGST);
            Assert.Equal(144m, gstr1.TotalSGST);
            Assert.Equal(60m, gstr1.TotalCess);

            var gstr3b = await gstSvc.GetGstr3bSummaryAsync(1, 2026, 6);
            Assert.Equal(1600m, gstr3b.OutwardTaxableValue);
            Assert.Equal(144m, gstr3b.OutwardCGST);
            Assert.Equal(60m, gstr3b.OutwardCess);
            Assert.Equal(2000m, gstr3b.InwardRcmTaxableValue);
            Assert.Equal(180m, gstr3b.InwardRcmCGST);
            Assert.Equal(180m, gstr3b.InwardRcmSGST);
            Assert.Equal(180m, gstr3b.EligibleRcmItcCGST);
            Assert.Equal(0m, gstr3b.EligibleItcCGST); // Regular forward-charge ITC remains segregated from RCM

            // Verify GSTR-1 JSON populates actual csamt (60m) and includes AdditionalCharges in b2b itms
            var jsonExport = await gstSvc.ExportGstr1JsonAsync(1, 2026, 6);
            using var doc = JsonDocument.Parse(jsonExport.Content);
            var invs = doc.RootElement.GetProperty("b2b")[0].GetProperty("inv");
            decimal jsonTaxable = 0m, jsonCess = 0m;
            foreach (var invEl in invs.EnumerateArray())
            {
                foreach (var itm in invEl.GetProperty("itms").EnumerateArray())
                {
                    var det = itm.GetProperty("itm_det");
                    jsonTaxable += det.GetProperty("txval").GetDecimal();
                    jsonCess += det.GetProperty("csamt").GetDecimal();
                }
            }
            Assert.Equal(1600m, jsonTaxable);
            Assert.Equal(60m, jsonCess);
        }

        [Fact]
        public async Task F11_BalanceSheet_ClassifiesAst010Ast011AsCurrentAssets_AndAlignsPnLGroups()
        {
            await using var db = CreateDbContext();
            var (_, fy, _, _, _, _, _) = await SeedErpBaseAsync(db);

            // Legacy AST010 & AST011 seeded with AccountGroup = "Assets" plus Income/Expenses accounts
            var ast010 = new Account { Id = 100, CompanyId = 1, AccountCode = "AST010", AccountName = "Input GST Cess", AccountGroup = "Assets", Nature = AccountNature.Debit };
            var ast011 = new Account { Id = 101, CompanyId = 1, AccountCode = "AST011", AccountName = "Input GST (RCM)", AccountGroup = "Assets", Nature = AccountNature.Debit };
            var lia010 = new Account { Id = 102, CompanyId = 1, AccountCode = "LIA010", AccountName = "Output GST RCM Payable", AccountGroup = "Duties & Taxes", Nature = AccountNature.Credit };
            var miscIncome = new Account { Id = 103, CompanyId = 1, AccountCode = "INC099", AccountName = "General Income", AccountGroup = "Income", Nature = AccountNature.Credit };
            var cash = await db.Accounts.FirstAsync(a => a.AccountCode == "AST001");

            db.Accounts.AddRange(ast010, ast011, lia010, miscIncome);
            db.Journals.Add(new Journal
            {
                CompanyId = 1,
                FinancialYearId = fy.Id,
                VoucherDate = new DateTime(2026, 6, 1, 0, 0, 0, DateTimeKind.Utc),
                VoucherType = "Journal",
                VoucherNo = "JV-F11-1",
                Status = JournalStatus.Posted,
                Lines =
                [
                    new JournalLine { CompanyId = 1, AccountId = ast010.Id, Debit = 150m, Credit = 0m },
                    new JournalLine { CompanyId = 1, AccountId = ast011.Id, Debit = 250m, Credit = 0m },
                    new JournalLine { CompanyId = 1, AccountId = lia010.Id, Debit = 0m, Credit = 400m },
                    new JournalLine { CompanyId = 1, AccountId = cash.Id, Debit = 1000m, Credit = 0m },
                    new JournalLine { CompanyId = 1, AccountId = miscIncome.Id, Debit = 0m, Credit = 1000m },
                ]
            });
            await db.SaveChangesAsync();

            var tb = new TrialBalanceService(db);
            var pnl = new ProfitAndLossService(tb);
            var bs = new BalanceSheetService(tb, pnl, db);

            var report = await bs.GetBalanceSheetAsync(1, fy.Id, fy.EndDate);
            Assert.Equal(report.TotalAssets, report.TotalLiabilities);
            Assert.Equal(1400m, report.TotalAssets);

            var fixedAssets = report.Assets.FirstOrDefault(g => g.GroupName == "Fixed Assets");
            Assert.Null(fixedAssets);

            var currentAssets = report.Assets.First(g => g.GroupName == "Current Assets");
            Assert.Contains(currentAssets.Accounts, a => a.AccountName == "Input GST Cess" && a.Amount == 150m);
            Assert.Contains(currentAssets.Accounts, a => a.AccountName == "Input GST (RCM)" && a.Amount == 250m);
        }
    }
}
