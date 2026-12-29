using CheckBook.Application.AI;
using CheckBook.Application.AI.DTOs;
using CheckBook.Application.Accounting.Interfaces;
using CheckBook.Application.Common.Interfaces;
using CheckBook.Application.Dashboard.DTOs;
using CheckBook.Application.Dashboard.Interfaces;
using CheckBook.Application.Masters.Interfaces;
using CheckBook.Application.Reports.Accounting.Interfaces;
using CheckBook.Application.Reports.Inventory.DTOs;
using CheckBook.Application.Reports.Inventory.Interfaces;
using CheckBook.Application.Reports.Purchase.Interfaces;
using CheckBook.Application.Reports.Sales.Interfaces;
using CheckBook.Application.Reports.Taxation.Interfaces;
using CheckBook.Domain.AI;
using CheckBook.Domain.Common;
using CheckBook.Domain.Inventory;
using CheckBook.Domain.Masters;
using CheckBook.Domain.Sales;
using CheckBook.Infrastructure.AI;
using CheckBook.Infrastructure.Inventory.Reports.Services;
using CheckBook.Infrastructure.Inventory.Services;
using CheckBook.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Moq;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Xunit;

namespace CheckBook.Tests.Unit
{
    public class V152InventoryAndCfoFixesTests
    {
        private static ApplicationDbContext CreateDbContext(int companyId = 1, string? dbName = null)
        {
            var options = new DbContextOptionsBuilder<ApplicationDbContext>()
                .UseInMemoryDatabase(databaseName: dbName ?? Guid.NewGuid().ToString())
                .ConfigureWarnings(w => w.Ignore(InMemoryEventId.TransactionIgnoredWarning))
                .Options;

            var ctx = new Mock<IExecutionContext>();
            ctx.Setup(c => c.TenantId).Returns(companyId);
            ctx.Setup(c => c.Role).Returns(Roles.Admin);
            ctx.Setup(c => c.Username).Returns("tester");

            return new ApplicationDbContext(options, ctx.Object);
        }

        [Fact]
        public async Task ProductLedgerAndStockStatement_ReconcileUnallocatedSalesOutward_MatchingCurrentStock()
        {
            using var db = CreateDbContext(1);
            var wh = new Warehouse
            {
                Id = 1, CompanyId = 1, WarehouseCode = "MAIN", WarehouseName = "Main", IsActive = true
            };
            var prod = new Product
            {
                Id = 1, CompanyId = 1, ProductCode = "PRD/0001", ProductName = "Butter Cone",
                Unit = "PCS", PurchasePrice = 123m, SalePrice = 140m,
                CurrentStock = 16m, IsStockItem = true, IsActive = true
            };
            var cust = new Party
            {
                Id = 1, CompanyId = 1, PartyName = "Walk-in Customer", PartyType = "Customer", IsActive = true
            };
            var supp = new Party
            {
                Id = 2, CompanyId = 1, PartyName = "Dairy Supplier", PartyType = "Supplier", IsActive = true
            };

            // Sale of 4 units saved with allowNegativeStock=true BEFORE purchase layer existed (0 FIFOAllocations)
            var unallocatedSale = new Invoice
            {
                Id = 10, CompanyId = 1, FinancialYearId = 1, PartyId = 1, Party = cust, WarehouseId = 1,
                InvoiceType = "Sales", InvoiceNo = "INV-001",
                InvoiceDate = new DateTime(2026, 4, 10, 10, 0, 0, DateTimeKind.Utc),
                IsCancelled = false,
                Items =
                [
                    new InvoiceItem
                    {
                        Id = 100, CompanyId = 1, InvoiceId = 10, ProductId = 1, Product = prod,
                        Quantity = 4m, FreeQuantity = 0m, Rate = 140m
                    }
                ]
            };

            // Cancelled sale must NOT be included
            var cancelledSale = new Invoice
            {
                Id = 11, CompanyId = 1, FinancialYearId = 1, PartyId = 1, Party = cust, WarehouseId = 1,
                InvoiceType = "Sales", InvoiceNo = "INV-CANC",
                InvoiceDate = new DateTime(2026, 4, 10, 12, 0, 0, DateTimeKind.Utc),
                IsCancelled = true,
                Items =
                [
                    new InvoiceItem
                    {
                        Id = 101, CompanyId = 1, InvoiceId = 11, ProductId = 1, Product = prod,
                        Quantity = 9m, FreeQuantity = 0m, Rate = 140m
                    }
                ]
            };

            // Purchase of 20 units arriving afterwards
            var purchase = new Invoice
            {
                Id = 12, CompanyId = 1, FinancialYearId = 1, PartyId = 2, Party = supp, WarehouseId = 1,
                InvoiceType = "Purchase", InvoiceNo = "PUR-001",
                InvoiceDate = new DateTime(2026, 4, 11, 10, 0, 0, DateTimeKind.Utc),
                IsCancelled = false,
                Items =
                [
                    new InvoiceItem
                    {
                        Id = 102, CompanyId = 1, InvoiceId = 12, ProductId = 1, Product = prod,
                        Quantity = 20m, FreeQuantity = 0m, Rate = 123m
                    }
                ]
            };

            var purchaseLayer = new InventoryLayer
            {
                Id = 1, CompanyId = 1, WarehouseId = 1, FinancialYearId = 1, ProductId = 1,
                InvoiceItemId = 102, OriginalQty = 20m, RemainingQty = 20m, CostPrice = 123m,
                LayerDate = purchase.InvoiceDate, IsCancelled = false
            };

            db.Warehouses.Add(wh);
            db.Products.Add(prod);
            db.Parties.AddRange(cust, supp);
            db.Invoices.AddRange(unallocatedSale, cancelledSale, purchase);
            db.InventoryLayers.Add(purchaseLayer);
            await db.SaveChangesAsync();

            var from = new DateTime(2026, 4, 1);
            var to = new DateTime(2026, 4, 30);

            var ledgerEntries = (await new ProductLedgerService(db).GetProductLedgerAsync(
                1, 1, 1, from, to)).ToList();

            Assert.Equal(2, ledgerEntries.Count);
            Assert.Equal("INV-001", ledgerEntries[0].DocumentNo);
            Assert.Equal("Sale/Outward", ledgerEntries[0].Description);
            Assert.Equal(4m, ledgerEntries[0].Outward);
            Assert.Equal(-4m, ledgerEntries[0].Balance);

            Assert.Equal("PUR-001", ledgerEntries[1].DocumentNo);
            Assert.Equal(20m, ledgerEntries[1].Inward);
            Assert.Equal(16m, ledgerEntries[1].Balance);
            Assert.Equal(prod.CurrentStock, ledgerEntries.Last().Balance);

            var stmt = Assert.Single(await new StockStatementService(db).GetStockStatementAsync(1, from, to));
            Assert.Equal(0m, stmt.OpeningQty);
            Assert.Equal(20m, stmt.InwardQty);
            Assert.Equal(4m, stmt.OutwardQty);
            Assert.Equal(16m, stmt.ClosingQty);
            Assert.Equal(prod.CurrentStock, stmt.ClosingQty);
        }

        [Fact]
        public async Task AiCopilotService_AskAsync_Deterministic_AnswersProductStockForGujlishTypo()
        {
            var dbName = Guid.NewGuid().ToString();
            using (var dbTenant2 = CreateDbContext(2, dbName))
            {
                dbTenant2.Products.Add(new Product
                {
                    Id = 2, CompanyId = 2, ProductCode = "PRD/9999", ProductName = "Butter Cone",
                    Unit = "BOX", CurrentStock = 999m, SalePrice = 500m, PurchasePrice = 400m,
                    IsStockItem = true, IsActive = true
                });
                await dbTenant2.SaveChangesAsync();
            }

            using var db = CreateDbContext(1, dbName);
            db.Products.Add(new Product
            {
                Id = 1, CompanyId = 1, ProductCode = "PRD/0001", ProductName = "Butter Cone",
                Unit = "PCS", CurrentStock = 16m, SalePrice = 140m, PurchasePrice = 123m,
                IsStockItem = true, IsActive = true
            });
            await db.SaveChangesAsync();

            var dash = new Mock<IDashboardService>();
            dash.Setup(x => x.GetDashboardInitAsync(1, It.IsAny<DateTime>()))
                .ReturnsAsync(new DashboardInitDto
                {
                    Kpis = new DashboardKpiDto { StockValue = 1968m }
                });

            var expSvc = new Mock<IExpiringStockService>();
            expSvc.Setup(x => x.GetExpiringStockAsync(1, 30))
                .ReturnsAsync(new List<ExpiringStockDto>());

            var aiProvider = new Mock<IAiModelProvider>();
            aiProvider.Setup(x => x.ProviderName).Returns("MockOffline");
            aiProvider.Setup(x => x.GenerateTextAsync(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<CancellationToken>()))
                .ReturnsAsync((string?)null);

            var service = new AiCopilotService(
                dash.Object,
                new Mock<IOutstandingService>().Object,
                expSvc.Object,
                new Mock<ITrialBalanceService>().Object,
                new Mock<ISalesReportService>().Object,
                new Mock<IPurchaseReportService>().Object,
                new Mock<IGstReportService>().Object,
                new Mock<IBankReconciliationService>().Object,
                new Mock<IAiDraftService>().Object,
                new Mock<IFinancialYearAdminService>().Object,
                aiProvider.Object,
                db);

            var bizDate = new DateTime(2026, 4, 15, 0, 0, 0, DateTimeKind.Utc);
            var response = await service.AskAsync(
                new AiAskRequestDto { Question = "Butter Cone no stoke shu chhe?" },
                1,
                bizDate);

            Assert.Equal("Deterministic", response.ProviderUsed);
            Assert.Contains("Butter Cone (PRD/0001): Current Stock 16.00 PCS", response.Answer);
            Assert.DoesNotContain("999.00", response.Answer);
            Assert.Contains("ApplicationDbContext.Products", response.Citations);

            using var doc = JsonDocument.Parse(response.GroundedFactsJson);
            var matched = doc.RootElement.GetProperty("matchedProducts");
            Assert.Equal(1, matched.GetArrayLength());
            Assert.Equal("PRD/0001", matched[0].GetProperty("ProductCode").GetString());
            Assert.Equal(16m, matched[0].GetProperty("CurrentStock").GetDecimal());
            Assert.Equal("PCS", matched[0].GetProperty("Unit").GetString());
        }
    }
}
