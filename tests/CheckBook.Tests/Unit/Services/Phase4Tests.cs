using CheckBook.Application.Inventory.DTOs;
using CheckBook.Domain.Inventory;
using CheckBook.Infrastructure.Inventory.Services;
using CheckBook.Infrastructure.Sales.Services;
using CheckBook.Infrastructure.Persistence;
using CheckBook.Domain.Masters;
using CheckBook.Domain.Accounting;
using CheckBook.Domain.Sales;
using CheckBook.Application.Accounting.DTOs;
using CheckBook.Application.Sales.DTOs;
using CheckBook.Application.Inventory.Interfaces;
using CheckBook.Application.Reports.Inventory.DTOs;
using CheckBook.API.Controllers.Inventory;
using CheckBook.Application.Common.Interfaces;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using System;
using System.Linq;
using System.Threading.Tasks;
using Xunit;
using System.Collections.Generic;
using Microsoft.AspNetCore.Http;
using System.Security.Claims;

namespace CheckBook.Tests.Unit.Services
{
    public class MockAuditService : IAuditService
    {
        public Task LogActionAsync(string entityName, string entityId, string action, string remarks, string oldValue, string newValue) => Task.CompletedTask;
        public Task<System.Collections.Generic.List<CheckBook.Domain.Audit.AuditLog>> GetByEntityAsync(int companyId, string entityType, int entityId) => Task.FromResult(new System.Collections.Generic.List<CheckBook.Domain.Audit.AuditLog>());
        public Task<System.Collections.Generic.List<CheckBook.Domain.Audit.AuditLog>> GetByCompanyAsync(int companyId, DateTime? from, DateTime? to, int page, int pageSize) => Task.FromResult(new System.Collections.Generic.List<CheckBook.Domain.Audit.AuditLog>());
    }

    public class Phase4Tests : IDisposable
    {
        private readonly ApplicationDbContext _context;
        private readonly StockTransferService _transferService;
        private readonly StockAdjustmentService _adjustmentService;
        private readonly InvoiceService _invoiceService;
        private readonly ProductLedgerService _ledgerService;
        private readonly MockSequenceService _sequenceService;
        private readonly MockPeriodLockService _periodLockService;
        private readonly MockCurrentUserService _currentUserService;
        private readonly MockAuditService _auditService;

        public Phase4Tests()
        {
            var options = new DbContextOptionsBuilder<ApplicationDbContext>()
                .UseInMemoryDatabase(databaseName: Guid.NewGuid().ToString())
                .ConfigureWarnings(x => x.Ignore(Microsoft.EntityFrameworkCore.Diagnostics.InMemoryEventId.TransactionIgnoredWarning))
                .Options;
            
            _currentUserService = new MockCurrentUserService { CompanyId = 1, Role = "SuperAdmin" };
            _context = new ApplicationDbContext(options, _currentUserService);
            _sequenceService = new MockSequenceService();
            _periodLockService = new MockPeriodLockService();
            _auditService = new MockAuditService();

            _transferService = new StockTransferService(_context, _sequenceService);
            _adjustmentService = new StockAdjustmentService(_context, _periodLockService, _sequenceService);
            _ledgerService = new ProductLedgerService(_context);
            _invoiceService = new InvoiceService(_context, _sequenceService, _periodLockService, _auditService);
            
            SeedData();
        }

        private void SeedData()
        {
            _currentUserService.CompanyId = 1;
            
            _context.Companies.Add(new Company { CompanyCode = "T" + Guid.NewGuid().ToString("N").Substring(0, 6).ToUpper(), Id = 1, CompanyName = "Test Co", IsActive = true });
            
            _context.FinancialYears.Add(new FinancialYear { Id = 1, CompanyId = 1, YearName = "26-27", IsCurrent = true, IsClosed = false, StartDate = new DateTime(DateTime.UtcNow.Year, 1, 1), EndDate = new DateTime(DateTime.UtcNow.Year, 12, 31) });
            _context.FinancialYears.Add(new FinancialYear { Id = 2, CompanyId = 1, YearName = "25-26", IsCurrent = false, IsClosed = true, StartDate = new DateTime(DateTime.UtcNow.Year - 1, 1, 1), EndDate = new DateTime(DateTime.UtcNow.Year - 1, 12, 31) });
            
            _context.Accounts.Add(new Account { Id = 1, CompanyId = 1, AccountName = "Sales", AccountCode = "INC001" });
            _context.Accounts.Add(new Account { Id = 2, CompanyId = 1, AccountName = "Cash", AccountCode = "AST001" });
            _context.Accounts.Add(new Account { Id = 3, CompanyId = 1, AccountName = "COGS", AccountCode = "EXP006" });
            _context.Accounts.Add(new Account { Id = 4, CompanyId = 1, AccountName = "Inventory", AccountCode = "AST003" });
            _context.Accounts.Add(new Account { Id = 5, CompanyId = 1, AccountName = "Stock Loss", AccountCode = "EXP007" });
            _context.Accounts.Add(new Account { Id = 6, CompanyId = 1, AccountName = "Opening Balance Equity", AccountCode = "EQT003" });
            
            _context.Parties.Add(new Party { Id = 1, CompanyId = 1, PartyName = "Test Customer", PartyType = "Customer", AccountId = 2 });

            _context.Warehouses.Add(new Warehouse { Id = 1, CompanyId = 1, WarehouseCode = "MAIN", WarehouseName = "Main WH", IsActive = true });
            _context.Warehouses.Add(new Warehouse { Id = 2, CompanyId = 1, WarehouseCode = "W2", WarehouseName = "W2", IsActive = true });
            
            _context.Products.Add(new Product { Id = 1, CompanyId = 1, ProductName = "Item 1", IsStockItem = true, CurrentStock = 0 });
            
            _context.SaveChanges();

            _currentUserService.CompanyId = 2;
            _context.Companies.Add(new Company { CompanyCode = "T" + Guid.NewGuid().ToString("N").Substring(0, 6).ToUpper(), Id = 2, CompanyName = "Other Co", IsActive = true });
            _context.Warehouses.Add(new Warehouse { Id = 3, CompanyId = 2, WarehouseCode = "W3", WarehouseName = "Other WH", IsActive = true });
            _context.Products.Add(new Product { Id = 2, CompanyId = 2, ProductName = "Item 2", IsStockItem = true, CurrentStock = 0 });
            _context.SaveChanges();

            _currentUserService.CompanyId = 1;
        }

        public void Dispose()
        {
            _context.Database.EnsureDeleted();
            _context.Dispose();
        }

        [Fact]
        public async Task CreateTransfer_CrossTenantWarehouse_Throws()
        {
            var dto = new StockTransferCreateDto
            {
                TransferDate = DateTime.UtcNow,
                Remarks = "Test",
                Lines = new List<StockTransferLineCreateDto>
                {
                    new StockTransferLineCreateDto { ProductId = 1, FromWarehouseId = 1, ToWarehouseId = 3, Quantity = 10 }
                }
            };
            await Assert.ThrowsAsync<InvalidOperationException>(() => _transferService.CreateTransferAsync(1, 1, dto, "admin"));
        }

        [Fact]
        public async Task CreateTransfer_SameWarehouse_Throws()
        {
            var dto = new StockTransferCreateDto
            {
                TransferDate = DateTime.UtcNow,
                Remarks = "Test",
                Lines = new List<StockTransferLineCreateDto>
                {
                    new StockTransferLineCreateDto { ProductId = 1, FromWarehouseId = 1, ToWarehouseId = 1, Quantity = 10 }
                }
            };
            await Assert.ThrowsAsync<InvalidOperationException>(() => _transferService.CreateTransferAsync(1, 1, dto, "admin"));
        }

        [Fact]
        public async Task CreateTransfer_InvalidProductOwnership_Throws()
        {
            var dto = new StockTransferCreateDto
            {
                TransferDate = DateTime.UtcNow,
                Remarks = "Test",
                Lines = new List<StockTransferLineCreateDto>
                {
                    new StockTransferLineCreateDto { ProductId = 2, FromWarehouseId = 1, ToWarehouseId = 2, Quantity = 10 }
                }
            };
            await Assert.ThrowsAsync<InvalidOperationException>(() => _transferService.CreateTransferAsync(1, 1, dto, "admin"));
        }

        [Fact]
        public async Task FIFO_MultiLayerProvenance_And_CurrentStock_Maintained()
        {
            var product = _context.Products.Find(1);
            
            var adj1 = new StockAdjustmentCreateDto
            {
                WarehouseId = 1,
                AdjustmentDate = DateTime.UtcNow, AdjustmentType = "Increase", Remarks = "A1",
                Lines = new List<StockAdjustmentLineCreateDto> { new StockAdjustmentLineCreateDto { ProductId = 1, Quantity = 10, UnitCost = 100 } }
            };
            var adjId1 = await _adjustmentService.CreateAdjustmentAsync(adj1, 1, "admin");
            
            var adj2 = new StockAdjustmentCreateDto
            {
                WarehouseId = 1,
                AdjustmentDate = DateTime.UtcNow, AdjustmentType = "Increase", Remarks = "A2",
                Lines = new List<StockAdjustmentLineCreateDto> { new StockAdjustmentLineCreateDto { ProductId = 1, Quantity = 5, UnitCost = 120 } }
            };
            await _adjustmentService.CreateAdjustmentAsync(adj2, 1, "admin");

            Assert.Equal(15, product!.CurrentStock); // Invariant check

            var dto = new StockTransferCreateDto
            {
                TransferDate = DateTime.UtcNow,
                Remarks = "Test",
                Lines = new List<StockTransferLineCreateDto>
                {
                    new StockTransferLineCreateDto { ProductId = 1, FromWarehouseId = 1, ToWarehouseId = 2, Quantity = 12 }
                }
            };
            var id = await _transferService.CreateTransferAsync(1, 1, dto, "admin");
            await _transferService.PostTransferAsync(1, 1, id, "admin");

            Assert.Equal(15, product.CurrentStock); // Invariant maintained

            var destLayers = _context.InventoryLayers.Where(l => l.WarehouseId == 2).OrderBy(l => l.CostPrice).ToList();
            Assert.Equal(2, destLayers.Count);
            
            var layer100 = destLayers.Single(l => l.CostPrice == 100);
            Assert.Equal(10, layer100.OriginalQty);
            Assert.Equal(10, layer100.RemainingQty);

            var layer120 = destLayers.Single(l => l.CostPrice == 120);
            Assert.Equal(2, layer120.OriginalQty);
            Assert.Equal(2, layer120.RemainingQty);
        }

        [Fact]
        public async Task NegativeStock_Rejection()
        {
            var dto = new StockTransferCreateDto
            {
                TransferDate = DateTime.UtcNow,
                Remarks = "Test",
                Lines = new List<StockTransferLineCreateDto>
                {
                    new StockTransferLineCreateDto { ProductId = 1, FromWarehouseId = 1, ToWarehouseId = 2, Quantity = 100 }
                }
            };
            var id = await _transferService.CreateTransferAsync(1, 1, dto, "admin");
            await Assert.ThrowsAsync<InvalidOperationException>(() => _transferService.PostTransferAsync(1, 1, id, "admin"));
        }

        [Fact]
        public async Task CancelTransfer_CreatesImmutableReversal_RestoresFIFO()
        {
            var adj1 = new StockAdjustmentCreateDto
            {
                WarehouseId = 1,
                AdjustmentDate = DateTime.UtcNow, AdjustmentType = "Increase", Remarks = "A1",
                Lines = new List<StockAdjustmentLineCreateDto> { new StockAdjustmentLineCreateDto { ProductId = 1, Quantity = 10, UnitCost = 100 } }
            };
            await _adjustmentService.CreateAdjustmentAsync(adj1, 1, "admin");

            var dto = new StockTransferCreateDto
            {
                TransferDate = DateTime.UtcNow,
                Remarks = "Test",
                Lines = new List<StockTransferLineCreateDto>
                {
                    new StockTransferLineCreateDto { ProductId = 1, FromWarehouseId = 1, ToWarehouseId = 2, Quantity = 6 }
                }
            };
            var id = await _transferService.CreateTransferAsync(1, 1, dto, "admin");
            await _transferService.PostTransferAsync(1, 1, id, "admin");
            
            await _transferService.CancelTransferAsync(1, 1, id, "admin");
            
            var original = _context.StockTransfers.Find(id);
            Assert.NotNull(original);
            Assert.Equal("Cancelled", original!.Status); // History intact
            
            var reversal = _context.StockTransfers.FirstOrDefault(t => t.ReversalOfTransferId == id);
            Assert.NotNull(reversal);
            Assert.Equal("Reversal", reversal.TransferType);
            
            var reversalLine = _context.StockTransferLines.FirstOrDefault(l => l.StockTransferId == reversal.Id);
            Assert.NotNull(reversalLine);
            Assert.Equal(2, reversalLine.FromWarehouseId);
            Assert.Equal(1, reversalLine.ToWarehouseId);
            
            var w1Layer = _context.InventoryLayers.FirstOrDefault(l => l.WarehouseId == 1 && l.CostPrice == 100 && l.RemainingQty == 6);
            Assert.NotNull(w1Layer); 
            var totalW1 = _context.InventoryLayers.Where(l => l.WarehouseId == 1).Sum(l => l.RemainingQty);
            Assert.Equal(10, totalW1); 
            
            var destTotal = _context.InventoryLayers.Where(l => l.WarehouseId == 2).Sum(l => l.RemainingQty);
            Assert.Equal(0, destTotal);
        }

        [Fact]
        public async Task DuplicateCancellation_Rejected()
        {
            var adj1 = new StockAdjustmentCreateDto
            {
                WarehouseId = 1,
                AdjustmentDate = DateTime.UtcNow, AdjustmentType = "Increase", Remarks = "A1",
                Lines = new List<StockAdjustmentLineCreateDto> { new StockAdjustmentLineCreateDto { ProductId = 1, Quantity = 10, UnitCost = 100 } }
            };
            await _adjustmentService.CreateAdjustmentAsync(adj1, 1, "admin");

            var dto = new StockTransferCreateDto
            {
                TransferDate = DateTime.UtcNow,
                Remarks = "Test",
                Lines = new List<StockTransferLineCreateDto>
                {
                    new StockTransferLineCreateDto { ProductId = 1, FromWarehouseId = 1, ToWarehouseId = 2, Quantity = 5 }
                }
            };
            var id = await _transferService.CreateTransferAsync(1, 1, dto, "admin");
            await _transferService.PostTransferAsync(1, 1, id, "admin");
            
            await _transferService.CancelTransferAsync(1, 1, id, "admin");
            await Assert.ThrowsAsync<InvalidOperationException>(() => _transferService.CancelTransferAsync(1, 1, id, "admin"));
        }

        [Fact]
        public async Task DestinationConsumed_Cancellation_Rejected()
        {
            var adj1 = new StockAdjustmentCreateDto
            {
                WarehouseId = 1,
                AdjustmentDate = DateTime.UtcNow, AdjustmentType = "Increase", Remarks = "A1",
                Lines = new List<StockAdjustmentLineCreateDto> { new StockAdjustmentLineCreateDto { ProductId = 1, Quantity = 10, UnitCost = 100 } }
            };
            await _adjustmentService.CreateAdjustmentAsync(adj1, 1, "admin");

            var dto = new StockTransferCreateDto
            {
                TransferDate = DateTime.UtcNow,
                Remarks = "Test",
                Lines = new List<StockTransferLineCreateDto>
                {
                    new StockTransferLineCreateDto { ProductId = 1, FromWarehouseId = 1, ToWarehouseId = 2, Quantity = 5 }
                }
            };
            var id = await _transferService.CreateTransferAsync(1, 1, dto, "admin");
            await _transferService.PostTransferAsync(1, 1, id, "admin");

            var adj2 = new StockAdjustmentCreateDto
            {
                WarehouseId = 2,
                AdjustmentDate = DateTime.UtcNow, AdjustmentType = "Decrease", Remarks = "Consume from dest",
                Lines = new List<StockAdjustmentLineCreateDto> { new StockAdjustmentLineCreateDto { ProductId = 1, Quantity = 2, UnitCost = 100 } }
            };
            await _adjustmentService.CreateAdjustmentAsync(adj2, 1, "admin");

            await Assert.ThrowsAsync<InvalidOperationException>(() => _transferService.CancelTransferAsync(1, 1, id, "admin"));
        }

        [Fact]
        public async Task CrossFY_Cancellation_UsesOpenFY()
        {
            var adj1 = new StockAdjustmentCreateDto
            {
                WarehouseId = 1,
                AdjustmentDate = DateTime.UtcNow, AdjustmentType = "Increase", Remarks = "A1",
                Lines = new List<StockAdjustmentLineCreateDto> { new StockAdjustmentLineCreateDto { ProductId = 1, Quantity = 10, UnitCost = 100 } }
            };
            await _adjustmentService.CreateAdjustmentAsync(adj1, 1, "admin");

            var fy2 = await _context.FinancialYears.FindAsync(2);
            fy2!.IsClosed = false;
            await _context.SaveChangesAsync();

            var dto = new StockTransferCreateDto
            {
                TransferDate = fy2.StartDate.AddMonths(3),
                Remarks = "Test",
                Lines = new List<StockTransferLineCreateDto>
                {
                    new StockTransferLineCreateDto { ProductId = 1, FromWarehouseId = 1, ToWarehouseId = 2, Quantity = 5 }
                }
            };
            var id = await _transferService.CreateTransferAsync(1, 2, dto, "admin"); // Created while FY 2 was open
            await _transferService.PostTransferAsync(1, 2, id, "admin"); // Posted in FY 2

            fy2.IsClosed = true;
            await _context.SaveChangesAsync();
            
            // Verify original transfer creates destination layers
            var destLayers = _context.InventoryLayers.Where(l => l.StockTransferLineId != null && l.FinancialYearId == 2).ToList();
            Assert.NotEmpty(destLayers);

            await _transferService.CancelTransferAsync(1, 1, id, "admin"); // Cancelling in Open FY 1
            
            var reversal = _context.StockTransfers.FirstOrDefault(t => t.ReversalOfTransferId == id);
            Assert.NotNull(reversal);
            Assert.Equal(1, reversal.FinancialYearId); // Reversal should use open FY
        }

        [Fact]
        public async Task StockAdjustment_WarehouseBinding_And_NegativeIsolation()
        {
            var adj1 = new StockAdjustmentCreateDto
            {
                WarehouseId = 1,
                AdjustmentDate = DateTime.UtcNow, AdjustmentType = "Increase", Remarks = "A1",
                Lines = new List<StockAdjustmentLineCreateDto> { new StockAdjustmentLineCreateDto { ProductId = 1, Quantity = 10, UnitCost = 100 } }
            };
            await _adjustmentService.CreateAdjustmentAsync(adj1, 1, "admin");

            var adj2 = new StockAdjustmentCreateDto
            {
                WarehouseId = 2,
                AdjustmentDate = DateTime.UtcNow, AdjustmentType = "Decrease", Remarks = "A2",
                Lines = new List<StockAdjustmentLineCreateDto> { new StockAdjustmentLineCreateDto { ProductId = 1, Quantity = 5, UnitCost = 0 } }
            };
            // Throws because WH 2 has no stock!
            await Assert.ThrowsAsync<InvalidOperationException>(() => _adjustmentService.CreateAdjustmentAsync(adj2, 1, "admin"));
        }

        [Fact]
        public async Task ProductLedger_Integrity()
        {
            var adj1 = new StockAdjustmentCreateDto
            {
                WarehouseId = 1,
                AdjustmentDate = DateTime.UtcNow, AdjustmentType = "Increase", Remarks = "A1",
                Lines = new List<StockAdjustmentLineCreateDto> { new StockAdjustmentLineCreateDto { ProductId = 1, Quantity = 20, UnitCost = 100 } }
            };
            await _adjustmentService.CreateAdjustmentAsync(adj1, 1, "admin");

            var dto = new StockTransferCreateDto
            {
                TransferDate = DateTime.UtcNow,
                Remarks = "Test",
                Lines = new List<StockTransferLineCreateDto>
                {
                    new StockTransferLineCreateDto { ProductId = 1, FromWarehouseId = 1, ToWarehouseId = 2, Quantity = 5 }
                }
            };
            var id = await _transferService.CreateTransferAsync(1, 1, dto, "admin");
            await _transferService.PostTransferAsync(1, 1, id, "admin");

            var adj2 = new StockAdjustmentCreateDto
            {
                WarehouseId = 1,
                AdjustmentDate = DateTime.UtcNow, AdjustmentType = "Decrease", Remarks = "A2",
                Lines = new List<StockAdjustmentLineCreateDto> { new StockAdjustmentLineCreateDto { ProductId = 1, Quantity = 5, UnitCost = 0 } }
            };
            var adj2Id = await _adjustmentService.CreateAdjustmentAsync(adj2, 1, "admin");
            var adj2Saved = await _context.StockAdjustments.Include(a => a.Journal).FirstAsync(a => a.Id == adj2Id);
            Assert.NotNull(adj2Saved.Journal);
            Assert.Equal(JournalStatus.Posted, adj2Saved.Journal!.Status);

            var ledgerReport = await _ledgerService.GetProductLedgerAsync(1, 1, null, DateTime.MinValue, DateTime.MaxValue);
            var ledgerList = ledgerReport.ToList();
            
            // Check Positive Adj (Inward)
            Assert.Contains(ledgerList, l => l.DocumentType == "Adjustment" && l.Inward == 20);
            
            // Check Transfer Out
            Assert.Contains(ledgerList, l => l.DocumentType == "Transfer" && l.Outward == 5);
            
            // Check Transfer In
            Assert.Contains(ledgerList, l => l.DocumentType == "Transfer" && l.Inward == 5);
            
            // Check Negative Adj (Outward)
            Assert.Contains(ledgerList, l => l.DocumentType == "Adjustment" && l.Outward == 5);
            
            Assert.Equal(15, ledgerList.Last().Balance);
        }

        [Fact]
        public async Task Invoice_Requires_MAIN_Warehouse()
        {
            var invoiceDto = new InvoiceCreateDto
            {
                PartyId = 1, InvoiceDate = DateTime.UtcNow, 
                InvoiceType = "Sales",
                Items = new List<InvoiceItemCreateDto>
                {
                    new InvoiceItemCreateDto { ProductId = 1, Quantity = 1, Rate = 200 }
                }
            };
            
            // Attempting to create invoice without stock in MAIN warehouse
            // Will throw insufficient stock from MAIN
            var ex = await Assert.ThrowsAsync<InvalidOperationException>(() => _invoiceService.CreateInvoiceAsync(invoiceDto, 1, "admin"));
            Assert.Contains("Insufficient stock", ex.Message);
        }

        [Fact]
        public async Task ApiController_TenantChecks()
        {
            var controller = new StockTransferController(_transferService);
            var user = new ClaimsPrincipal(new ClaimsIdentity(new[]
            {
                new Claim("CompanyId", "1"),
                new Claim(ClaimTypes.Name, "admin")
            }, "mock"));
            
            var httpContext = new DefaultHttpContext { User = user };
            httpContext.Request.Headers["X-Financial-Year"] = "1";
            controller.ControllerContext = new ControllerContext { HttpContext = httpContext };

            var dto = new StockTransferCreateDto
            {
                TransferDate = DateTime.UtcNow,
                Remarks = "Test",
                Lines = new List<StockTransferLineCreateDto>
                {
                    new StockTransferLineCreateDto { ProductId = 1, FromWarehouseId = 1, ToWarehouseId = 3, Quantity = 10 }
                }
            };
            
            await Assert.ThrowsAsync<InvalidOperationException>(() => controller.Create(dto));
        }
    }
}
