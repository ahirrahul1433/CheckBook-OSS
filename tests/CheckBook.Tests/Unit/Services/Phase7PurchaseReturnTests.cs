using CheckBook.Application.Sales.DTOs;
using CheckBook.Domain.Accounting;
using CheckBook.Domain.Inventory;
using CheckBook.Domain.Masters;
using CheckBook.Domain.Sales;
using CheckBook.Infrastructure.Persistence;
using CheckBook.Infrastructure.Sales.Services;
using CheckBook.Application.Accounting.Interfaces;
using CheckBook.Infrastructure.Accounting.Services;
using CheckBook.Infrastructure.Masters.Services;
using CheckBook.Application.Masters.Interfaces;
using CheckBook.Application.Common.Interfaces;
using Microsoft.EntityFrameworkCore;
using CheckBook.Tests;
using Xunit;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;

namespace CheckBook.Tests.Unit.Services
{
    public class Phase7PurchaseReturnTests
    {
        private ApplicationDbContext GetDbContext(string dbName)
        {
            var options = new DbContextOptionsBuilder<ApplicationDbContext>()
                .UseInMemoryDatabase(dbName)
                .ConfigureWarnings(w => w.Ignore(Microsoft.EntityFrameworkCore.Diagnostics.InMemoryEventId.TransactionIgnoredWarning))
                .Options;
            return new ApplicationDbContext(options, new MockCurrentUserService());
        }

        private InvoiceService CreateService(ApplicationDbContext context)
        {
            return new InvoiceService(context, new FakeSequenceService(), new FakePeriodLockService(), new MockAuditService());
        }

        private async Task SetupBasicDataAsync(ApplicationDbContext context)
        {
            var company = new Company { CompanyCode = "T" + Guid.NewGuid().ToString("N").Substring(0, 6).ToUpper(), Id = 1, CompanyName = "Test Co", StateCode = "27" };
            var fy = new FinancialYear { Id = 1, CompanyId = 1, StartDate = new DateTime(2020, 4, 1), EndDate = new DateTime(2030, 3, 31), IsClosed = false, IsCurrent = true };
            var wh = new Warehouse { Id = 1, CompanyId = 1, WarehouseCode = "MAIN" };
            
            var party = new Party { Id = 1, CompanyId = 1, PartyName = "Test Supplier", StateCode = "27", AccountId = 1 };
            var product = new Product { Id = 1, CompanyId = 1, ProductName = "Test Prod", IsStockItem = true, PurchasePrice = 50, GSTPercent = 18 };

            context.Companies.Add(company);
            context.FinancialYears.Add(fy);
            context.Warehouses.Add(wh);
            context.Parties.Add(party);
            context.Products.Add(product);
            
            context.Accounts.Add(new Account { Id = 1, CompanyId = 1, AccountName = "Test Supplier", AccountCode = "PTY001" });
            context.Accounts.Add(new Account { Id = 2, CompanyId = 1, AccountName = "Purchase", AccountCode = "EXP001" });
            context.Accounts.Add(new Account { Id = 3, CompanyId = 1, AccountName = "Purchase Return", AccountCode = "EXP002" });
            context.Accounts.Add(new Account { Id = 4, CompanyId = 1, AccountName = "Inventory", AccountCode = "AST003" });
            context.Accounts.Add(new Account { Id = 5, CompanyId = 1, AccountName = "COGS", AccountCode = "EXP006" });
            context.Accounts.Add(new Account { Id = 6, CompanyId = 1, AccountName = "Input CGST", AccountCode = "AST007" });
            context.Accounts.Add(new Account { Id = 7, CompanyId = 1, AccountName = "Input SGST", AccountCode = "AST008" });
            context.Accounts.Add(new Account { Id = 8, CompanyId = 1, AccountName = "RoundOff", AccountCode = "INC003" });
            
            await context.SaveChangesAsync();
        }

        [Fact]
        public async Task PurchaseReturn_FullReturn_Works()
        {
            var dbName = Guid.NewGuid().ToString();
            using var db = GetDbContext(dbName);
            await SetupBasicDataAsync(db);
            var svc = CreateService(db);

            // Purchase 100 qty
            var pDto = new InvoiceCreateDto
            {
                InvoiceDate = DateTime.UtcNow, InvoiceType = "Purchase", PartyId = 1, WarehouseId = 1,
                Items = new List<InvoiceItemCreateDto> { new InvoiceItemCreateDto { ProductId = 1, Quantity = 100, Rate = 50, GSTPercent = 18 } }
            };
            int pInvId = await svc.CreateInvoiceAsync(pDto, 1, "test");
            var pInv = await db.Invoices.Include(i => i.Items).FirstAsync(i => i.Id == pInvId);

            Assert.Equal(100, db.Products.First().CurrentStock);

            // Return 100 qty
            var rDto = new InvoiceCreateDto
            {
                InvoiceDate = DateTime.UtcNow, InvoiceType = "PurchaseReturn", PartyId = 1, WarehouseId = 1, NoteReason = "Damaged",
                Items = new List<InvoiceItemCreateDto> { new InvoiceItemCreateDto { ProductId = 1, Quantity = 100, Rate = 50, GSTPercent = 18, OriginalInvoiceItemId = pInv.Items!.First().Id } }
            };
            int rInvId = await svc.CreateInvoiceAsync(rDto, 1, "test");
            var rInv = await db.Invoices.Include(i => i.Items).FirstAsync(i => i.Id == rInvId);

            Assert.Equal(0, db.Products.First().CurrentStock);
            var layer = db.InventoryLayers.First(l => l.InvoiceItemId == pInv.Items!.First().Id);
            Assert.Equal(0, layer.RemainingQty);
            Assert.True(layer.IsCancelled); // Should be cancelled because full quantity returned
            
            // Check journal credit
            var journal = db.Journals.Include(j => j.Lines).First(j => j.Id == rInv.JournalId);
            var invLine = journal!.Lines!.First(l => l.AccountId == 4); // Inventory AST003
            Assert.Equal(5000, invLine.Credit); // 100 * 50
        }

        [Fact]
        public async Task PurchaseReturn_PartialReturn_Works()
        {
            var dbName = Guid.NewGuid().ToString();
            using var db = GetDbContext(dbName);
            await SetupBasicDataAsync(db);
            var svc = CreateService(db);

            var pDto = new InvoiceCreateDto
            {
                InvoiceDate = DateTime.UtcNow, InvoiceType = "Purchase", PartyId = 1, WarehouseId = 1,
                Items = new List<InvoiceItemCreateDto> { new InvoiceItemCreateDto { ProductId = 1, Quantity = 100, Rate = 50 } }
            };
            int pInvId = await svc.CreateInvoiceAsync(pDto, 1, "test");
            var pInv = await db.Invoices.Include(i => i.Items).FirstAsync(i => i.Id == pInvId);

            var rDto = new InvoiceCreateDto
            {
                InvoiceDate = DateTime.UtcNow, InvoiceType = "PurchaseReturn", PartyId = 1, WarehouseId = 1, NoteReason = "Damaged",
                Items = new List<InvoiceItemCreateDto> { new InvoiceItemCreateDto { ProductId = 1, Quantity = 30, Rate = 50, OriginalInvoiceItemId = pInv.Items!.First().Id } }
            };
            int rInvId = await svc.CreateInvoiceAsync(rDto, 1, "test");
            var rInv = await db.Invoices.Include(i => i.Items).FirstAsync(i => i.Id == rInvId);

            Assert.Equal(70, db.Products.First().CurrentStock);
            var layer = db.InventoryLayers.First(l => l.InvoiceItemId == pInv.Items!.First().Id);
            Assert.Equal(70, layer.RemainingQty);
            Assert.False(layer.IsCancelled); // Only partial return
        }

        [Fact]
        public async Task PurchaseReturn_AfterSalesConsumption_Insufficient_Rejects()
        {
            var dbName = Guid.NewGuid().ToString();
            using var db = GetDbContext(dbName);
            await SetupBasicDataAsync(db);
            var svc = CreateService(db);

            var pDto = new InvoiceCreateDto
            {
                InvoiceDate = DateTime.UtcNow, InvoiceType = "Purchase", PartyId = 1, WarehouseId = 1,
                Items = new List<InvoiceItemCreateDto> { new InvoiceItemCreateDto { ProductId = 1, Quantity = 100, Rate = 50 } }
            };
            int pInvId = await svc.CreateInvoiceAsync(pDto, 1, "test");
            var pInv = await db.Invoices.Include(i => i.Items).FirstAsync(i => i.Id == pInvId);

            // Sell 80
            db.Accounts.Add(new Account { Id = 9, CompanyId = 1, AccountName = "Sales", AccountCode = "INC001" });
            await db.SaveChangesAsync();
            var sDto = new InvoiceCreateDto
            {
                InvoiceDate = DateTime.UtcNow, InvoiceType = "Sales", PartyId = 1, WarehouseId = 1,
                Items = new List<InvoiceItemCreateDto> { new InvoiceItemCreateDto { ProductId = 1, Quantity = 80, Rate = 100 } }
            };
            await svc.CreateInvoiceAsync(sDto, 1, "test");
            
            // Purchase 50 more so total CurrentStock = 70. Bypasses the first validation check.
            var pDto2 = new InvoiceCreateDto
            {
                InvoiceDate = DateTime.UtcNow, InvoiceType = "Purchase", PartyId = 1, WarehouseId = 1,
                Items = new List<InvoiceItemCreateDto> { new InvoiceItemCreateDto { ProductId = 1, Quantity = 50, Rate = 50 } }
            };
            await svc.CreateInvoiceAsync(pDto2, 1, "test");

            // Attempt to return 50 from the FIRST invoice

            var rDto = new InvoiceCreateDto
            {
                InvoiceDate = DateTime.UtcNow, InvoiceType = "PurchaseReturn", PartyId = 1, WarehouseId = 1, NoteReason = "Damaged",
                Items = new List<InvoiceItemCreateDto> { new InvoiceItemCreateDto { ProductId = 1, Quantity = 50, Rate = 50, OriginalInvoiceItemId = pInv.Items!.First().Id } }
            };

            var ex = await Assert.ThrowsAsync<InvalidOperationException>(() => svc.CreateInvoiceAsync(rDto, 1, "test"));
            Assert.Contains("Insufficient returnable quantity", ex.Message);
            Assert.Equal(20, db.Products.First().CurrentStock); // Rollback confirmed
        }

        [Fact]
        public async Task PurchaseReturn_WrongOriginalInvoiceItemId_Rejects()
        {
            var dbName = Guid.NewGuid().ToString();
            using var db = GetDbContext(dbName);
            await SetupBasicDataAsync(db);
            var svc = CreateService(db);

            var pDto = new InvoiceCreateDto
            {
                InvoiceDate = DateTime.UtcNow, InvoiceType = "Purchase", PartyId = 1, WarehouseId = 1,
                Items = new List<InvoiceItemCreateDto> { new InvoiceItemCreateDto { ProductId = 1, Quantity = 100, Rate = 50 } }
            };
            int pInvId = await svc.CreateInvoiceAsync(pDto, 1, "test");
            var pInv = await db.Invoices.Include(i => i.Items).FirstAsync(i => i.Id == pInvId);

            var rDto = new InvoiceCreateDto
            {
                InvoiceDate = DateTime.UtcNow, InvoiceType = "PurchaseReturn", PartyId = 1, WarehouseId = 1, NoteReason = "Damaged",
                Items = new List<InvoiceItemCreateDto> { new InvoiceItemCreateDto { ProductId = 1, Quantity = 30, Rate = 50, OriginalInvoiceItemId = 9999 } }
            };

            var ex = await Assert.ThrowsAsync<InvalidOperationException>(() => svc.CreateInvoiceAsync(rDto, 1, "test"));
            Assert.Contains("Original purchase item not found", ex.Message);
        }
        
        [Fact]
        public async Task PurchaseReturn_NoOriginalInvoiceItemId_Rejects()
        {
            var dbName = Guid.NewGuid().ToString();
            using var db = GetDbContext(dbName);
            await SetupBasicDataAsync(db);
            var svc = CreateService(db);

            var pDto = new InvoiceCreateDto
            {
                InvoiceDate = DateTime.UtcNow, InvoiceType = "Purchase", PartyId = 1, WarehouseId = 1,
                Items = new List<InvoiceItemCreateDto> { new InvoiceItemCreateDto { ProductId = 1, Quantity = 100, Rate = 50 } }
            };
            int pInvId = await svc.CreateInvoiceAsync(pDto, 1, "test");
            var pInv = await db.Invoices.Include(i => i.Items).FirstAsync(i => i.Id == pInvId);

            var rDto = new InvoiceCreateDto
            {
                InvoiceDate = DateTime.UtcNow, InvoiceType = "PurchaseReturn", PartyId = 1, WarehouseId = 1, NoteReason = "Damaged",
                Items = new List<InvoiceItemCreateDto> { new InvoiceItemCreateDto { ProductId = 1, Quantity = 30, Rate = 50 } } // No OriginalInvoiceItemId
            };

            var ex = await Assert.ThrowsAsync<InvalidOperationException>(() => svc.CreateInvoiceAsync(rDto, 1, "test"));
            Assert.Contains("must specify the original purchase item", ex.Message);
        }

        [Fact]
        public async Task PurchaseReturn_MultipleLayers_ReturnsExactOriginal()
        {
            var dbName = Guid.NewGuid().ToString();
            using var db = GetDbContext(dbName);
            await SetupBasicDataAsync(db);
            var svc = CreateService(db);

            // Purchase 1 (Rate 50)
            var pDto1 = new InvoiceCreateDto
            {
                InvoiceDate = DateTime.UtcNow.AddDays(-2), InvoiceType = "Purchase", PartyId = 1, WarehouseId = 1,
                Items = new List<InvoiceItemCreateDto> { new InvoiceItemCreateDto { ProductId = 1, Quantity = 100, Rate = 50 } }
            };
            int pInv1Id = await svc.CreateInvoiceAsync(pDto1, 1, "test");
            var pInv1 = await db.Invoices.Include(i => i.Items).FirstAsync(i => i.Id == pInv1Id);

            // Purchase 2 (Rate 60)
            var pDto2 = new InvoiceCreateDto
            {
                InvoiceDate = DateTime.UtcNow.AddDays(-1), InvoiceType = "Purchase", PartyId = 1, WarehouseId = 1,
                Items = new List<InvoiceItemCreateDto> { new InvoiceItemCreateDto { ProductId = 1, Quantity = 100, Rate = 60 } }
            };
            int pInv2Id = await svc.CreateInvoiceAsync(pDto2, 1, "test");
            var pInv2 = await db.Invoices.Include(i => i.Items).FirstAsync(i => i.Id == pInv2Id);

            // Return from Purchase 2 (Rate 60)
            var rDto = new InvoiceCreateDto
            {
                InvoiceDate = DateTime.UtcNow, InvoiceType = "PurchaseReturn", PartyId = 1, WarehouseId = 1, NoteReason = "Damaged",
                Items = new List<InvoiceItemCreateDto> { new InvoiceItemCreateDto { ProductId = 1, Quantity = 30, Rate = 60, OriginalInvoiceItemId = pInv2.Items!.First().Id } }
            };
            int rInvId = await svc.CreateInvoiceAsync(rDto, 1, "test");
            var rInv = await db.Invoices.Include(i => i.Items).FirstAsync(i => i.Id == rInvId);

            Assert.Equal(170, db.Products.First().CurrentStock);
            
            

            var layer1 = db.InventoryLayers.First(l => l.InvoiceItemId == pInv1.Items!.First().Id);
            Assert.Equal(100, layer1.RemainingQty); // Untouched

            var layer2 = db.InventoryLayers.First(l => l.InvoiceItemId == pInv2.Items!.First().Id);
            Assert.Equal(70, layer2.RemainingQty); // Traced exactly to Purchase 2
            
            // Check journal credit
            var journal = db.Journals.Include(j => j.Lines).First(j => j.Id == rInv.JournalId);
            var invLine = journal!.Lines!.First(l => l.AccountId == 4); // Inventory AST003
            
            Assert.Equal(1800, invLine.Credit); // 30 * 60 = 1800

        }
        
        [Fact]
        public async Task PurchaseReturn_TotalReturnedQty_Exceeds_Original_Rejects()
        {
            var dbName = Guid.NewGuid().ToString();
            using var db = GetDbContext(dbName);
            await SetupBasicDataAsync(db);
            var svc = CreateService(db);

            var pDto = new InvoiceCreateDto
            {
                InvoiceDate = DateTime.UtcNow, InvoiceType = "Purchase", PartyId = 1, WarehouseId = 1,
                Items = new List<InvoiceItemCreateDto> { new InvoiceItemCreateDto { ProductId = 1, Quantity = 100, Rate = 50 } }
            };
            int pInvId = await svc.CreateInvoiceAsync(pDto, 1, "test");
            var pInv = await db.Invoices.Include(i => i.Items).FirstAsync(i => i.Id == pInvId);

            // First return 60
            var rDto1 = new InvoiceCreateDto
            {
                InvoiceDate = DateTime.UtcNow, InvoiceType = "PurchaseReturn", PartyId = 1, WarehouseId = 1, NoteReason = "Damaged",
                Items = new List<InvoiceItemCreateDto> { new InvoiceItemCreateDto { ProductId = 1, Quantity = 60, Rate = 50, OriginalInvoiceItemId = pInv.Items!.First().Id } }
            };
            await svc.CreateInvoiceAsync(rDto1, 1, "test");
            
            // Second return 50 (total 110 > 100)
            var pDto2 = new InvoiceCreateDto
            {
                InvoiceDate = DateTime.UtcNow, InvoiceType = "Purchase", PartyId = 1, WarehouseId = 1,
                Items = new List<InvoiceItemCreateDto> { new InvoiceItemCreateDto { ProductId = 1, Quantity = 50, Rate = 50 } }
            };
            await svc.CreateInvoiceAsync(pDto2, 1, "test");
            
            var rDto2 = new InvoiceCreateDto

            {
                InvoiceDate = DateTime.UtcNow, InvoiceType = "PurchaseReturn", PartyId = 1, WarehouseId = 1, NoteReason = "Damaged",
                Items = new List<InvoiceItemCreateDto> { new InvoiceItemCreateDto { ProductId = 1, Quantity = 50, Rate = 50, OriginalInvoiceItemId = pInv.Items!.First().Id } }
            };

            var ex = await Assert.ThrowsAsync<InvalidOperationException>(() => svc.CreateInvoiceAsync(rDto2, 1, "test"));
            Assert.Contains("Insufficient returnable quantity", ex.Message);
        }
    }
}
