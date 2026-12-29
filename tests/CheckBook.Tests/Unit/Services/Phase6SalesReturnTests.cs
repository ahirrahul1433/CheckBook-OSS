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
    public class FakePeriodLockService : IPeriodLockService { public Task ValidateVoucherDateAsync(int companyId, DateTime date) => Task.CompletedTask; public Task<bool> IsDateLockedAsync(int companyId, DateTime date) => Task.FromResult(false); }
    public class FakeSequenceService : ISequenceService { public Task<string> GetNextSequenceAsync(string sequenceType, int companyId, int? fyId = null) => Task.FromResult("INV-001"); public Task<string> GetNextDocumentNumberAsync(int companyId, int fyId, string documentType, string prefix) => Task.FromResult("INV-001"); }

    public class Phase6SalesReturnTests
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
            
            var party = new Party { Id = 1, CompanyId = 1, PartyName = "Test Party", StateCode = "27" };
            var product = new Product { Id = 1, CompanyId = 1, ProductName = "Test Prod", IsStockItem = true, SalePrice = 150, GSTPercent = 18 };

            context.Companies.Add(company);
            context.FinancialYears.Add(fy);
            context.Warehouses.Add(wh);
            context.Parties.Add(party);
            context.Products.Add(product);
            
            var accParty = new Account { Id = 1, CompanyId = 1, AccountName = "Test Party", AccountCode = "PTY001" };
            party.AccountId = 1;
            
            var accSales = new Account { Id = 2, CompanyId = 1, AccountName = "Sales", AccountCode = "INC001" };
            var accCgst = new Account { Id = 3, CompanyId = 1, AccountName = "Output CGST", AccountCode = "LIA005" };
            var accSgst = new Account { Id = 4, CompanyId = 1, AccountName = "Output SGST", AccountCode = "LIA006" };
            var accCogs = new Account { Id = 5, CompanyId = 1, AccountName = "COGS", AccountCode = "EXP006" };
            var accInv = new Account { Id = 6, CompanyId = 1, AccountName = "Inventory", AccountCode = "AST003" };
            var accRound = new Account { Id = 7, CompanyId = 1, AccountName = "RoundOff", AccountCode = "INC003" };
            var accSalesReturn = new Account { Id = 8, CompanyId = 1, AccountName = "Sales Return", AccountCode = "INC002" };
            
            context.Accounts.AddRange(accParty, accSales, accCgst, accSgst, accCogs, accInv, accRound, accSalesReturn);
            
            await context.SaveChangesAsync();
        }

        [Fact]
        public async Task SalesReturn_LIFO_RestoresCorrectHistoricalCost()
        {
            var dbName = Guid.NewGuid().ToString();
            using var context = GetDbContext(dbName);
            await SetupBasicDataAsync(context);
            var service = CreateService(context);
            
            // Add initial inventory layers
            context.InventoryLayers.Add(new InventoryLayer { Id = 1, CompanyId = 1, WarehouseId = 1, FinancialYearId = 1, ProductId = 1, CostPrice = 100, RemainingQty = 10, LayerDate = DateTime.UtcNow });
            context.InventoryLayers.Add(new InventoryLayer { Id = 2, CompanyId = 1, WarehouseId = 1, FinancialYearId = 1, ProductId = 1, CostPrice = 120, RemainingQty = 2, LayerDate = DateTime.UtcNow });
            context.Products.First().CurrentStock = 12;
            await context.SaveChangesAsync();
            
            var saleDto = new InvoiceCreateDto { InvoiceType = "Sales", PartyId = 1, InvoiceDate = DateTime.UtcNow, Items = new List<InvoiceItemCreateDto> { new InvoiceItemCreateDto { ProductId = 1, Quantity = 12, Rate = 150, Amount = 2124 } } };
            var saleId = await service.CreateInvoiceAsync(saleDto, 1, "System");
            var saleItem = await context.InvoiceItems.FirstOrDefaultAsync(i => i.InvoiceId == saleId);
            
            var returnDto = new InvoiceCreateDto { InvoiceType = "SalesReturn", NoteReason = "Defective", PartyId = 1, OriginalInvoiceId = saleId, InvoiceDate = DateTime.UtcNow, Items = new List<InvoiceItemCreateDto> { new InvoiceItemCreateDto { ProductId = 1, Quantity = 3, Rate = 150, Amount = 531, OriginalInvoiceItemId = saleItem!.Id } } };
            var returnId = await service.CreateInvoiceAsync(returnDto, 1, "System");
            
            var newLayers = await context.InventoryLayers.Where(l => l.InvoiceItemId != null && l.InvoiceItem!.InvoiceId == returnId).OrderBy(l => l.Id).ToListAsync();
            Assert.Equal(2, newLayers.Count);
            
            Assert.Equal(120, newLayers[0].CostPrice);
            Assert.Equal(2, newLayers[0].OriginalQty);
            Assert.Equal(100, newLayers[1].CostPrice);
            Assert.Equal(1, newLayers[1].OriginalQty);
        }

        [Fact]
        public async Task SalesReturn_RejectsDuplicateReturns()
        {
            var dbName = Guid.NewGuid().ToString();
            using var context = GetDbContext(dbName);
            await SetupBasicDataAsync(context);
            var service = CreateService(context);
            
            context.InventoryLayers.Add(new InventoryLayer { Id = 1, CompanyId = 1, WarehouseId = 1, FinancialYearId = 1, ProductId = 1, CostPrice = 100, RemainingQty = 10 });
            context.Products.First().CurrentStock = 10;
            await context.SaveChangesAsync();
            
            var saleDto = new InvoiceCreateDto { InvoiceType = "Sales", PartyId = 1, InvoiceDate = DateTime.UtcNow, Items = new List<InvoiceItemCreateDto> { new InvoiceItemCreateDto { ProductId = 1, Quantity = 5, Rate = 150, Amount = 885 } } };
            var saleId = await service.CreateInvoiceAsync(saleDto, 1, "System");
            var saleItem = await context.InvoiceItems.FirstAsync(i => i.InvoiceId == saleId);
            
            var returnDto = new InvoiceCreateDto { InvoiceType = "SalesReturn", NoteReason = "Defective", PartyId = 1, OriginalInvoiceId = saleId, InvoiceDate = DateTime.UtcNow, Items = new List<InvoiceItemCreateDto> { new InvoiceItemCreateDto { ProductId = 1, Quantity = 5, Rate = 150, Amount = 885, OriginalInvoiceItemId = saleItem.Id } } };
            await service.CreateInvoiceAsync(returnDto, 1, "System"); 
            
            var returnDto2 = new InvoiceCreateDto { InvoiceType = "SalesReturn", NoteReason = "Defective", PartyId = 1, OriginalInvoiceId = saleId, InvoiceDate = DateTime.UtcNow, Items = new List<InvoiceItemCreateDto> { new InvoiceItemCreateDto { ProductId = 1, Quantity = 1, Rate = 150, Amount = 177, OriginalInvoiceItemId = saleItem.Id } } };
            
            var ex = await Assert.ThrowsAsync<InvalidOperationException>(() => service.CreateInvoiceAsync(returnDto2, 1, "System"));
            Assert.Contains("Return quantity exceeds original sold quantity", ex.Message);
        }
        
        [Fact]
        public async Task Sales_UsesBackendPrice_And_RejectsOverride_IfUnauthorized()
        {
            var dbName = Guid.NewGuid().ToString();
            using var context = GetDbContext(dbName);
            await SetupBasicDataAsync(context);
            var service = CreateService(context);
            
            context.InventoryLayers.Add(new InventoryLayer { Id = 1, CompanyId = 1, WarehouseId = 1, FinancialYearId = 1, ProductId = 1, CostPrice = 100, RemainingQty = 10 });
            context.Products.First().CurrentStock = 10;
            await context.SaveChangesAsync();
            
            var saleDto = new InvoiceCreateDto { InvoiceType = "Sales", PartyId = 1, InvoiceDate = DateTime.UtcNow, Items = new List<InvoiceItemCreateDto> { new InvoiceItemCreateDto { ProductId = 1, Quantity = 1, Rate = 150, GSTPercent = 18, Amount = 177, IsPriceOverridden = true, OverrideReason = "Test" } } };
            await Assert.ThrowsAsync<UnauthorizedAccessException>(() => service.CreateInvoiceAsync(saleDto, 1, "System", canOverridePrice: false));
            
            var saleId = await service.CreateInvoiceAsync(saleDto, 1, "System", canOverridePrice: true);
            var saleItem = await context.InvoiceItems.FirstAsync(i => i.InvoiceId == saleId);
            Assert.True(saleItem.IsPriceOverridden);
            Assert.Equal("Test", saleItem.OverrideReason);
        }
    }
}
