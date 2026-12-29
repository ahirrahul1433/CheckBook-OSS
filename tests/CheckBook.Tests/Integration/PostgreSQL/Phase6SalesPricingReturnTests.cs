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
using CheckBook.Infrastructure.Sales.Services;
using CheckBook.Tests.Integration;
using CheckBook.Infrastructure.Persistence;

namespace CheckBook.Tests.Integration.PostgreSQL
{
    public class PostgresFakeSequenceService : CheckBook.Application.Common.Interfaces.ISequenceService { public Task<string> GetNextSequenceAsync(string sequenceType, int companyId, int? fyId = null) => Task.FromResult("INV-" + Guid.NewGuid().ToString().Substring(0, 8)); public Task<string> GetNextDocumentNumberAsync(int companyId, int fyId, string documentType, string prefix) => Task.FromResult("INV-" + Guid.NewGuid().ToString().Substring(0, 8)); }
    public class PostgresFakePeriodLockService : CheckBook.Application.Accounting.Interfaces.IPeriodLockService { public Task ValidateVoucherDateAsync(int companyId, DateTime date) => Task.CompletedTask; public Task<bool> IsDateLockedAsync(int companyId, DateTime date) => Task.FromResult(false); }
    

    [Trait("Category", "Integration")]
    [Trait("Category", "PostgreSQL")]
    public class Phase6SalesPricingReturnTests : PostgreSQLIntegrationTestBase
    {
        private readonly int CompanyId;
        private readonly int FYId;
        
        public Phase6SalesPricingReturnTests()
        {
            CompanyId = GenerateUniqueCompanyId();
            FYId = CompanyId;
        }

        private async Task<(InvoiceService, ApplicationDbContext)> SetupTestEnvAsync()
        {
            var ctx = CreateExecutionContext(CompanyId);
            var db = GetDbContext(ctx);

            var seq = new PostgresFakeSequenceService();
            var loc = new PostgresFakePeriodLockService();
            var aud = new CheckBook.Tests.Unit.Services.MockAuditService();
            var service = new InvoiceService(db, seq, loc, aud);

            var company = new Company { CompanyCode = "T" + Guid.NewGuid().ToString("N").Substring(0, 6).ToUpper(), Id = CompanyId, CompanyName = "Test Co", StateCode = "27" };
            var fy = new FinancialYear { Id = FYId, CompanyId = CompanyId, StartDate = DateTime.UtcNow.AddDays(-10), EndDate = DateTime.UtcNow.AddDays(300), IsClosed = false, IsCurrent = true };
            
            db.Companies.Add(company);
            db.FinancialYears.Add(fy);
            await db.SaveChangesAsync();

            await db.Accounts.AddRangeAsync(
                new Account { CompanyId = CompanyId, AccountName = "Sales", AccountCode = "INC001" },
                new Account { CompanyId = CompanyId, AccountName = "Sales Return", AccountCode = "INC002" },
                new Account { CompanyId = CompanyId, AccountName = "Output CGST", AccountCode = "LIA005" },
                new Account { CompanyId = CompanyId, AccountName = "Output SGST", AccountCode = "LIA006" },
                new Account { CompanyId = CompanyId, AccountName = "Output IGST", AccountCode = "LIA007" },
                new Account { CompanyId = CompanyId, AccountName = "Purchase", AccountCode = "EXP001" },
                new Account { CompanyId = CompanyId, AccountName = "Purchase Return", AccountCode = "EXP002" },
                new Account { CompanyId = CompanyId, AccountName = "Input CGST", AccountCode = "AST006" },
                new Account { CompanyId = CompanyId, AccountName = "Input SGST", AccountCode = "AST007" },
                new Account { CompanyId = CompanyId, AccountName = "Input IGST", AccountCode = "AST008" },
                new Account { CompanyId = CompanyId, AccountName = "Round Off", AccountCode = "INC003" },
                new Account { CompanyId = CompanyId, AccountName = "Inventory", AccountCode = "AST003" },
                new Account { CompanyId = CompanyId, AccountName = "COGS", AccountCode = "EXP006" }
            );

            await db.SaveChangesAsync();

            return (service, db);
        }

        [Fact]
        public async Task SalesReturn_LIFO_PostgreSQL_ShouldPreserveProvenanceAndFKConstraints()
        {
            var (service, db) = await SetupTestEnvAsync();

            var partyAcc = new Account { CompanyId = CompanyId, AccountName = "Party", AccountCode = "AST100" };
            db.Accounts.Add(partyAcc);
            await db.SaveChangesAsync();

            var party = new Party { CompanyId = CompanyId, PartyName = "Cust1", StateCode = "27", AccountId = partyAcc.Id };
            var product = new Product { CompanyId = CompanyId, ProductName = "Prod1", IsStockItem = true, SalePrice = 100, GSTPercent = 18, CurrentStock = 10 };
            db.Parties.Add(party); db.Warehouses.Add(new Warehouse { CompanyId = CompanyId, WarehouseCode = "MAIN" });
            db.Products.Add(product);
            await db.SaveChangesAsync();

            // 1. Initial Purchase to establish stock (10 @ 100)
            var purDto = new InvoiceCreateDto
            {
                CompanyId = CompanyId, PartyId = party.Id, InvoiceType = "Purchase", InvoiceDate = DateTime.UtcNow.AddDays(-10),
                Items = new List<InvoiceItemCreateDto>
                {
                    new InvoiceItemCreateDto { ProductId = product.Id, Quantity = 10, Rate = 100, Discount = 0, GSTPercent = 18, Amount = 1180 }
                }
            };
            await service.CreateInvoiceAsync(purDto, FYId, "Admin");
            
            // Initial Purchase 2 to establish newer stock layer (2 @ 120)
            var purDto2 = new InvoiceCreateDto
            {
                CompanyId = CompanyId, PartyId = party.Id, InvoiceType = "Purchase", InvoiceDate = DateTime.UtcNow.AddDays(-9),
                Items = new List<InvoiceItemCreateDto>
                {
                    new InvoiceItemCreateDto { ProductId = product.Id, Quantity = 2, Rate = 120, Discount = 0, GSTPercent = 18, Amount = 283.20m }
                }
            };
            await service.CreateInvoiceAsync(purDto2, FYId, "Admin");

            // 2. Sales Invoice consuming 12 items.
            var salesDto = new InvoiceCreateDto
            {
                CompanyId = CompanyId, PartyId = party.Id, InvoiceType = "Sales", InvoiceDate = DateTime.UtcNow.AddDays(-5),
                Items = new List<InvoiceItemCreateDto>
                {
                    new InvoiceItemCreateDto { ProductId = product.Id, Quantity = 12, Rate = 0, Discount = 0, GSTPercent = 0, Amount = 0 }
                }
            };
            var salesInv = await service.CreateInvoiceAsync(salesDto, FYId, "Admin");
            
            Assert.Equal(10, db.Products.First(p => p.Id == product.Id).CurrentStock);
            var origItemId = db.InvoiceItems.First(i => i.InvoiceId == salesInv).Id;

            // 3. Sales Return of 3 items
            var retDto = new InvoiceCreateDto
            {
                CompanyId = CompanyId, PartyId = party.Id, InvoiceType = "SalesReturn", NoteReason = "Defective", InvoiceDate = DateTime.UtcNow,
                OriginalInvoiceId = salesInv,
                Items = new List<InvoiceItemCreateDto>
                {
                    new InvoiceItemCreateDto { ProductId = product.Id, Quantity = 3, Rate = 0, Discount = 0, GSTPercent = 0, Amount = 0, OriginalInvoiceItemId = origItemId }
                }
            };
            
            var retInv = await service.CreateInvoiceAsync(retDto, FYId, "Admin");

            // 4. Verification
            var updatedProd = await db.Products.FindAsync(product.Id);
            Assert.Equal(13, updatedProd!.CurrentStock);

            var retLayers = await db.InventoryLayers
                .Where(l => l.InvoiceItemId == db.InvoiceItems.First(i => i.InvoiceId == retInv).Id)
                .OrderBy(l => l.Id)
                .ToListAsync();

            Assert.Equal(2, retLayers.Count);
            Assert.Equal(2m, retLayers[0].OriginalQty);
            Assert.Equal(120m, retLayers[0].CostPrice);
            Assert.Equal(1m, retLayers[1].OriginalQty);
            Assert.Equal(100m, retLayers[1].CostPrice);
            
            var retJournal = await db.Journals.Include(j => j.Lines).FirstOrDefaultAsync(j => j.Id == db.Invoices.First(i => i.Id == retInv).JournalId);
            var inventoryLine = retJournal!.Lines!.FirstOrDefault(l => l.AccountId == db.Accounts.First(a => a.AccountCode == "AST003").Id);
            var cogsLine = retJournal.Lines!.FirstOrDefault(l => l.AccountId == db.Accounts.First(a => a.AccountCode == "EXP006").Id);
            
            Assert.NotNull(inventoryLine);
            Assert.NotNull(cogsLine);
            Assert.Equal(340m, inventoryLine.Debit); 
            Assert.Equal(340m, cogsLine.Credit);
            
            var dbRetInv = await db.Invoices.FindAsync(retInv);
            Assert.Equal(salesInv, dbRetInv!.OriginalInvoiceId);
        }
    }
}
