using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.EntityFrameworkCore;
using Xunit;
using CheckBook.Domain.Sales;
using CheckBook.Domain.Masters;
using CheckBook.Domain.Accounting;
using CheckBook.Domain.Inventory;
using CheckBook.Application.Sales.DTOs;
using CheckBook.Application.Inventory.DTOs;
using CheckBook.Infrastructure.Sales.Services;
using CheckBook.Tests.Integration.Accounting;
using CheckBook.Tests.Integration;
using CheckBook.Infrastructure.Persistence;

namespace CheckBook.Tests.Integration.PostgreSQL
{
    [Trait("Category", "Integration")]
    [Trait("Category", "PostgreSQL")]
    public class Phase5PurchaseTests : PostgreSQLIntegrationTestBase
    {
        private readonly int CompanyId;
        private readonly int FYId;
        
        public Phase5PurchaseTests()
        {
            var rnd = new Random(Guid.NewGuid().GetHashCode());
            CompanyId = rnd.Next(100000, 999999);
            FYId = CompanyId;
        }

        private async Task<(InvoiceService, ApplicationDbContext)> SetupTestEnvAsync()
        {
            var ctx = CreateExecutionContext(CompanyId);
            var db = GetDbContext(ctx);

            var seq = new DummySequenceService();
            var loc = new DummyPeriodLockService();
            
            // Seed Company and FY
            db.Companies.Add(new Company { CompanyCode = "T" + Guid.NewGuid().ToString("N").Substring(0, 6).ToUpper(), Id = CompanyId, CompanyName = "Test Co", IsActive = true, StateCode = "27" });
            db.FinancialYears.Add(new FinancialYear { 
                Id = FYId, CompanyId = CompanyId, YearName = "Current", 
                IsCurrent = true, IsClosed = false, 
                StartDate = DateTime.UtcNow.AddMonths(-1), EndDate = DateTime.UtcNow.AddMonths(11) 
            });
            await db.SaveChangesAsync();

            var svc = new InvoiceService(db, seq, loc, new CheckBook.Tests.Unit.Services.MockAuditService());
            return (svc, db);
        }

        [Fact]
        public async Task PurchaseInvoice_Should_Implement_Phase5_Policies()
        {
            var (svc, db) = await SetupTestEnvAsync();

            // 1. Setup Master Data
            var partyAcct = new Account { CompanyId = CompanyId, AccountName = "Supplier A Acct" };
            var party = new Party { CompanyId = CompanyId, PartyName = "Supplier A", PartyType = "Supplier", Account = partyAcct, StateCode = "27" };
            var mainWh = new Warehouse { CompanyId = CompanyId, WarehouseCode = "MAIN", WarehouseName = "Main WH" };
            
            // Accounts

            db.Parties.Add(party);
            db.Warehouses.Add(mainWh);
            var reqAccts = new[] { "EXP006", "INC001", "AST006", "LIA006", "INC004", "EXP008", "EXP007", "AST008", "AST009", "LIA005", "LIA007" };
            foreach(var c in reqAccts) { db.Accounts.Add(new Account { CompanyId = CompanyId, AccountCode = c, AccountName = c }); }
            var invAcct = new Account { CompanyId = CompanyId, AccountCode = "AST003", AccountName = "Inventory" };
            var purAcct = new Account { CompanyId = CompanyId, AccountCode = "EXP001", AccountName = "Purchase" };
            var cgstAcct = new Account { CompanyId = CompanyId, AccountCode = "AST007", AccountName = "Input CGST" };
            var roundAcct = new Account { CompanyId = CompanyId, AccountCode = "INC003", AccountName = "Round Off" };
            var apAcct = new Account { CompanyId = CompanyId, AccountCode = "LIA001", AccountName = "AP" };
            db.Accounts.AddRange(invAcct, purAcct, cgstAcct, roundAcct, apAcct);
            
            var stockProd = new Product { CompanyId = CompanyId, ProductName = "Stock", IsStockItem = true };
            var nonStockProd = new Product { CompanyId = CompanyId, ProductName = "NonStock", IsStockItem = false };
            db.Products.AddRange(stockProd, nonStockProd);

            await db.SaveChangesAsync();

            // 2. Create Purchase DTO
            var dto = new InvoiceCreateDto
            {
                PartyId = party.Id,
                InvoiceType = "Purchase",
                InvoiceDate = DateTime.UtcNow,
Items = new List<InvoiceItemCreateDto>
                {
new InvoiceItemCreateDto { ProductId = stockProd.Id, Quantity = 10, Rate = 100.52m, Discount = 5m, GSTPercent = 18m, Amount = 1180.24m }, 
new InvoiceItemCreateDto { ProductId = nonStockProd.Id, Quantity = 1, Rate = 500m, Discount = 0m, GSTPercent = 18m, Amount = 590m } 
                }
            };
            // Gross = 1500 + 135.2 = 1635.2 -> Rounded = 1635, RoundOff = -0.2 (Expense INC003 debited or credited)

            // 3. Execute
            var invoiceId = await svc.CreateInvoiceAsync(dto, CompanyId, "admin");

            // 4. Verify Database state
            var saved = await db.Invoices
                .Include(i => i.Journal!).ThenInclude(j => j.Lines)
                .Include(i => i.Items!)
                .FirstOrDefaultAsync(i => i.Id == invoiceId);

            Assert.NotNull(saved);
            Assert.Equal(mainWh.Id, saved.WarehouseId); // MAIN fallback
            
            // Check Accounting
            var jLines = saved.Journal!.Lines!;
            
            var stockLine = jLines.SingleOrDefault(l => l.AccountId == invAcct.Id);
            Assert.NotNull(stockLine);
            Assert.Equal(1000.20m, stockLine.Debit); // Stock cost

            var nonStockLine = jLines.SingleOrDefault(l => l.AccountId == purAcct.Id);
            Assert.NotNull(nonStockLine);
            Assert.Equal(500m, nonStockLine.Debit); // Non-stock cost

            var apLine = jLines.SingleOrDefault(l => l.AccountId == partyAcct.Id);
            Assert.NotNull(apLine);
            Assert.Equal(1770m, apLine.Credit); // Rounded AP
            Assert.Equal(saved.Id, apLine.InvoiceId); // AP Bill Link

            var roundLine = jLines.SingleOrDefault(l => l.AccountId == roundAcct.Id);
            Assert.NotNull(roundLine);
            Assert.Equal(0.24m, roundLine.Credit); // Round Off

            // Check Inventory Layer
            var stockItemId = saved.Items!.First(i => i.ProductId == stockProd.Id).Id;
            var layer = await db.InventoryLayers.SingleOrDefaultAsync(l => l.InvoiceItemId == stockItemId);
            Assert.NotNull(layer);
            Assert.Equal(10m, layer.RemainingQty);
            Assert.False(layer.IsCancelled);
            
            var prod = await db.Products.FindAsync(stockProd.Id);
            Assert.Equal(10m, prod!.CurrentStock);

            // 5. Test Cancellation Immutability
            await svc.CancelInvoiceAsync(invoiceId, CompanyId, "admin");

            var layerAfter = await db.InventoryLayers.FindAsync(layer.Id);
            Assert.True(layerAfter!.IsCancelled);
            Assert.Equal(0m, layerAfter.RemainingQty);

            var prodAfter = await db.Products.FindAsync(stockProd.Id);
            Assert.Equal(0m, prodAfter!.CurrentStock);
        }
    }
}
