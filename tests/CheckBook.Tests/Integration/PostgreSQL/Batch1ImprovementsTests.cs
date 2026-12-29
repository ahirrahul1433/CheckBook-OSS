using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using CheckBook.API.Configuration;
using CheckBook.Application.Accounting.DTOs;
using CheckBook.Application.Inventory.DTOs;
using CheckBook.Application.Masters.DTOs;
using CheckBook.Application.Sales.DTOs;
using CheckBook.Domain.Accounting;
using CheckBook.Domain.Common;
using CheckBook.Domain.Common.Exceptions;
using CheckBook.Domain.Inventory;
using CheckBook.Domain.Masters;
using CheckBook.Domain.Taxation;
using CheckBook.Infrastructure.Accounting.Services;
using CheckBook.Infrastructure.Audit;
using CheckBook.Infrastructure.Inventory.Services;
using CheckBook.Infrastructure.Masters.Services;
using CheckBook.Infrastructure.Persistence;
using CheckBook.Infrastructure.Persistence.Services;
using CheckBook.Infrastructure.Sales.Services;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Abstractions;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace CheckBook.Tests.Integration.PostgreSQL
{
    [Trait("Category", "Integration")]
    [Trait("Category", "PostgreSQL")]
    public class Batch1ImprovementsTests : PostgreSQLIntegrationTestBase
    {
        private async Task<int> AllocateUniqueCompanyIdAsync()
        {
            var probeCtx = CreateExecutionContext(1);
            using var probeDb = GetDbContext(probeCtx);
            int candidate = new Random(Guid.NewGuid().GetHashCode()).Next(2000000, 9000000);
            while (await probeDb.Companies.IgnoreQueryFilters().AnyAsync(c => c.Id == candidate))
            {
                candidate++;
            }
            return candidate;
        }

        private static async Task<(Company company, FinancialYear fy, Dictionary<string, Account> accounts)> SeedCompanyBaseAsync(
            ApplicationDbContext db,
            int companyId,
            int activeWarehouseCount = 1,
            int inactiveWarehouseCount = 0)
        {
            var company = new Company
            {
                Id = companyId,
                CompanyName = $"Batch1 Co {companyId}",
                CompanyCode = $"B1{companyId}",
                GSTNo = "24AAAAA0000A1Z5",
                StateCode = "24",
                RegistrationType = RegistrationType.Regular,
                IsActive = true
            };
            db.Companies.Add(company);

            var fy = new FinancialYear
            {
                CompanyId = companyId,
                YearName = "2026-27",
                StartDate = new DateTime(2026, 4, 1, 0, 0, 0, DateTimeKind.Utc),
                EndDate = new DateTime(2027, 3, 31, 0, 0, 0, DateTimeKind.Utc),
                IsCurrent = true,
                IsClosed = false
            };
            db.FinancialYears.Add(fy);

            for (int i = 1; i <= activeWarehouseCount; i++)
            {
                db.Warehouses.Add(new Warehouse
                {
                    CompanyId = companyId,
                    WarehouseCode = $"WH{i}",
                    WarehouseName = $"Warehouse {i}",
                    IsActive = true
                });
            }

            for (int i = 1; i <= inactiveWarehouseCount; i++)
            {
                db.Warehouses.Add(new Warehouse
                {
                    CompanyId = companyId,
                    WarehouseCode = $"OLD{i}",
                    WarehouseName = $"Inactive Warehouse {i}",
                    IsActive = false
                });
            }

            await db.SaveChangesAsync();

            await new AccountSeedService(db).SeedDefaultAccountsAsync(companyId);
            var accounts = await db.Accounts
                .Where(a => a.CompanyId == companyId && a.IsActive)
                .ToDictionaryAsync(a => a.AccountCode, a => a);

            return (company, fy, accounts);
        }

        [Fact]
        public async Task SalesDebitVsCash_PostsCorrectDoubleEntry_PartyLedger_And_FifoStock()
        {
            int companyId = await AllocateUniqueCompanyIdAsync();
            var ctx = CreateExecutionContext(companyId);
            using var db = GetDbContext(ctx);
            var (_, fy, accounts) = await SeedCompanyBaseAsync(db, companyId, activeWarehouseCount: 1);

            var partySvc = new PartyService(db);
            var customer = await partySvc.CreatePartyAsync(new PartyCreateDto
            {
                CompanyId = companyId,
                PartyName = "Batch1 Buyer",
                PartyType = "Customer",
                RegistrationType = RegistrationType.Regular,
                GSTIN = "24AABCU9603R1ZM",
                StateCode = "24"
            }, "tester");
            var supplier = await partySvc.CreatePartyAsync(new PartyCreateDto
            {
                CompanyId = companyId,
                PartyName = "Batch1 Vendor",
                PartyType = "Supplier",
                RegistrationType = RegistrationType.Regular,
                GSTIN = "24AABCS1429B1ZS",
                StateCode = "24"
            }, "tester");

            var prodSvc = new ProductService(db);
            int prodId = await prodSvc.CreateProductAsync(new ProductCreateDto
            {
                CompanyId = companyId,
                ProductCode = "B1-OIL",
                ProductName = "Refined Oil 1L",
                HSNCode = "1512",
                Unit = "PCS",
                PurchasePrice = 100m,
                SalePrice = 200m,
                GSTPercent = 18m,
                IsStockItem = true
            }, companyId);

            var invSvc = new InvoiceService(db, new SequenceService(db), new PeriodLockService(db), new AuditService(db));

            // Purchase 10 units @ 100 + 18% GST = 1180 (Credit mode)
            await invSvc.CreateInvoiceAsync(new InvoiceCreateDto
            {
                FinancialYearId = fy.Id,
                InvoiceType = "Purchase",
                InvoiceDate = new DateTime(2026, 6, 1, 0, 0, 0, DateTimeKind.Utc),
                PartyId = supplier.Id,
                SettlementMode = "Credit",
                Remarks = "Credit",
                Items =
                [
                    new InvoiceItemCreateDto { ProductId = prodId, Quantity = 10, Rate = 100m, GSTPercent = 18m, Amount = 1180m }
                ]
            }, companyId, "tester");

            // 1. Sales Debit (on account -> Dr Customer Receivable, Cr Sales + GST)
            var debitSaleId = await invSvc.CreateInvoiceAsync(new InvoiceCreateDto
            {
                FinancialYearId = fy.Id,
                InvoiceType = "Sales",
                InvoiceDate = new DateTime(2026, 6, 5, 0, 0, 0, DateTimeKind.Utc),
                PartyId = customer.Id,
                SettlementMode = "Debit",
                Remarks = "Debit",
                Items =
                [
                    new InvoiceItemCreateDto { ProductId = prodId, Quantity = 2, Rate = 200m, GSTPercent = 18m, Amount = 472m }
                ]
            }, companyId, "tester");

            var debitSale = await db.Invoices.SingleAsync(i => i.Id == debitSaleId);
            var debitLines = await db.JournalLines
                .Where(l => l.CompanyId == companyId && l.JournalId == debitSale.JournalId)
                .ToListAsync();
            var cashAccId = accounts["AST001"].Id;
            var customerAccId = customer.AccountId;

            Assert.Equal(472m, debitLines.Where(l => l.AccountId == customerAccId).Sum(l => l.Debit));
            Assert.Equal(0m, debitLines.Where(l => l.AccountId == cashAccId).Sum(l => l.Debit));
            Assert.Equal(debitLines.Sum(l => l.Debit), debitLines.Sum(l => l.Credit));

            // 2. Sales Cash (Dr Cash AST001, NOT customer receivable)
            var cashSaleId = await invSvc.CreateInvoiceAsync(new InvoiceCreateDto
            {
                FinancialYearId = fy.Id,
                InvoiceType = "Sales",
                InvoiceDate = new DateTime(2026, 6, 6, 0, 0, 0, DateTimeKind.Utc),
                PartyId = customer.Id,
                SettlementMode = "Cash",
                Remarks = "Cash",
                Items =
                [
                    new InvoiceItemCreateDto { ProductId = prodId, Quantity = 3, Rate = 200m, GSTPercent = 18m, Amount = 708m }
                ]
            }, companyId, "tester");

            var cashSale = await db.Invoices.SingleAsync(i => i.Id == cashSaleId);
            var cashLines = await db.JournalLines
                .Where(l => l.CompanyId == companyId && l.JournalId == cashSale.JournalId)
                .ToListAsync();

            Assert.Equal(708m, cashLines.Where(l => l.AccountId == cashAccId).Sum(l => l.Debit));
            Assert.Equal(0m, cashLines.Where(l => l.AccountId == customerAccId).Sum(l => l.Debit));
            Assert.Equal(cashLines.Sum(l => l.Debit), cashLines.Sum(l => l.Credit));

            // Verify FIFO remaining stock: 10 - 2 - 3 = 5
            var remainingStock = await db.InventoryLayers
                .Where(l => l.CompanyId == companyId && l.ProductId == prodId && !l.IsCancelled)
                .SumAsync(l => l.RemainingQty);
            Assert.Equal(5m, remainingStock);
        }

        [Fact]
        public async Task PurchaseCreditVsCash_PostsCorrectDoubleEntry_And_FifoStock()
        {
            int companyId = await AllocateUniqueCompanyIdAsync();
            var ctx = CreateExecutionContext(companyId);
            using var db = GetDbContext(ctx);
            var (_, fy, accounts) = await SeedCompanyBaseAsync(db, companyId, activeWarehouseCount: 1);

            var partySvc = new PartyService(db);
            var supplier = await partySvc.CreatePartyAsync(new PartyCreateDto
            {
                CompanyId = companyId,
                PartyName = "Supplier Co",
                PartyType = "Supplier",
                RegistrationType = RegistrationType.Regular,
                GSTIN = "24AABCS1429B1ZS",
                StateCode = "24"
            }, "tester");

            var prodSvc = new ProductService(db);
            int prodId = await prodSvc.CreateProductAsync(new ProductCreateDto
            {
                CompanyId = companyId,
                ProductCode = "P-CASH",
                ProductName = "Sugar 50Kg",
                HSNCode = "1701",
                Unit = "BAG",
                PurchasePrice = 1000m,
                SalePrice = 1200m,
                GSTPercent = 5m,
                IsStockItem = true
            }, companyId);

            var invSvc = new InvoiceService(db, new SequenceService(db), new PeriodLockService(db), new AuditService(db));
            var cashAccId = accounts["AST001"].Id;
            var supplierAccId = supplier.AccountId;

            // Purchase Credit -> Cr Supplier Account
            var creditPurchId = await invSvc.CreateInvoiceAsync(new InvoiceCreateDto
            {
                FinancialYearId = fy.Id,
                InvoiceType = "Purchase",
                InvoiceDate = new DateTime(2026, 6, 10, 0, 0, 0, DateTimeKind.Utc),
                PartyId = supplier.Id,
                SettlementMode = "Credit",
                Remarks = "Credit",
                Items = [new InvoiceItemCreateDto { ProductId = prodId, Quantity = 2, Rate = 1000m, GSTPercent = 5m, Amount = 2100m }]
            }, companyId, "tester");

            var creditPurch = await db.Invoices.SingleAsync(i => i.Id == creditPurchId);
            var creditLines = await db.JournalLines.Where(l => l.CompanyId == companyId && l.JournalId == creditPurch.JournalId).ToListAsync();
            Assert.Equal(2100m, creditLines.Where(l => l.AccountId == supplierAccId).Sum(l => l.Credit));
            Assert.Equal(0m, creditLines.Where(l => l.AccountId == cashAccId).Sum(l => l.Credit));

            // Purchase Cash -> Cr Cash AST001
            var cashPurchId = await invSvc.CreateInvoiceAsync(new InvoiceCreateDto
            {
                FinancialYearId = fy.Id,
                InvoiceType = "Purchase",
                InvoiceDate = new DateTime(2026, 6, 11, 0, 0, 0, DateTimeKind.Utc),
                PartyId = supplier.Id,
                SettlementMode = "Cash",
                Remarks = "Cash",
                Items = [new InvoiceItemCreateDto { ProductId = prodId, Quantity = 3, Rate = 1000m, GSTPercent = 5m, Amount = 3150m }]
            }, companyId, "tester");

            var cashPurch = await db.Invoices.SingleAsync(i => i.Id == cashPurchId);
            var cashLines = await db.JournalLines.Where(l => l.CompanyId == companyId && l.JournalId == cashPurch.JournalId).ToListAsync();
            Assert.Equal(3150m, cashLines.Where(l => l.AccountId == cashAccId).Sum(l => l.Credit));
            Assert.Equal(0m, cashLines.Where(l => l.AccountId == supplierAccId).Sum(l => l.Credit));

            var totalStock = await db.InventoryLayers.Where(l => l.CompanyId == companyId && l.ProductId == prodId && !l.IsCancelled).SumAsync(l => l.RemainingQty);
            Assert.Equal(5m, totalStock);
        }

        [Fact]
        public async Task SingleActiveWarehouse_AutoSelected_EvenWhenInactiveWarehouseExists()
        {
            int companyId = await AllocateUniqueCompanyIdAsync();
            var ctx = CreateExecutionContext(companyId);
            using var db = GetDbContext(ctx);
            var (_, fy, _) = await SeedCompanyBaseAsync(db, companyId, activeWarehouseCount: 1, inactiveWarehouseCount: 2);

            var activeWh = await db.Warehouses.SingleAsync(w => w.CompanyId == companyId && w.IsActive);

            var partySvc = new PartyService(db);
            var supplier = await partySvc.CreatePartyAsync(new PartyCreateDto
            {
                CompanyId = companyId,
                PartyName = "Single WH Supplier",
                PartyType = "Supplier",
                StateCode = "24"
            }, "tester");
            var prodId = await new ProductService(db).CreateProductAsync(new ProductCreateDto
            {
                CompanyId = companyId,
                ProductCode = "SWH-1",
                ProductName = "Single WH Item",
                Unit = "PCS",
                PurchasePrice = 50m,
                SalePrice = 75m,
                GSTPercent = 0m,
                IsStockItem = true
            }, companyId);

            // Stock Adjustment with null WarehouseId auto-selects the single active warehouse
            var adjSvc = new StockAdjustmentService(db, new PeriodLockService(db), new SequenceService(db));
            var adjId = await adjSvc.CreateAdjustmentAsync(new StockAdjustmentCreateDto
            {
                WarehouseId = null,
                AdjustmentType = "Increase",
                AdjustmentDate = new DateTime(2026, 6, 12, 0, 0, 0, DateTimeKind.Utc),
                Remarks = "Opening adjustment",
                Lines = [new StockAdjustmentLineCreateDto { ProductId = prodId, Quantity = 5, UnitCost = 50m }]
            }, companyId, "tester");

            var savedAdj = await db.StockAdjustments.SingleAsync(a => a.Id == adjId);
            Assert.Equal(activeWh.Id, savedAdj.WarehouseId);

            // Invoice with null WarehouseId auto-selects the single active warehouse
            var invSvc = new InvoiceService(db, new SequenceService(db), new PeriodLockService(db), new AuditService(db));
            var invId = await invSvc.CreateInvoiceAsync(new InvoiceCreateDto
            {
                FinancialYearId = fy.Id,
                WarehouseId = null,
                InvoiceType = "Purchase",
                InvoiceDate = new DateTime(2026, 6, 12, 0, 0, 0, DateTimeKind.Utc),
                PartyId = supplier.Id,
                SettlementMode = "Credit",
                Items = [new InvoiceItemCreateDto { ProductId = prodId, Quantity = 4, Rate = 50m, GSTPercent = 0m, Amount = 200m }]
            }, companyId, "tester");
            var savedInv = await db.Invoices.SingleAsync(i => i.Id == invId);
            Assert.Equal(activeWh.Id, savedInv.WarehouseId);
        }

        [Fact]
        public async Task ZeroOrMultipleWarehousesWithoutSelection_ThrowsValidationException()
        {
            // 1. Zero active warehouses
            int zeroCoId = await AllocateUniqueCompanyIdAsync();
            var zeroCtx = CreateExecutionContext(zeroCoId);
            using (var dbZero = GetDbContext(zeroCtx))
            {
                var (_, fy, _) = await SeedCompanyBaseAsync(dbZero, zeroCoId, activeWarehouseCount: 0, inactiveWarehouseCount: 1);
                var supplier = await new PartyService(dbZero).CreatePartyAsync(new PartyCreateDto
                {
                    CompanyId = zeroCoId,
                    PartyName = "Zero WH Supplier",
                    PartyType = "Supplier",
                    StateCode = "24"
                }, "tester");
                var prodId = await new ProductService(dbZero).CreateProductAsync(new ProductCreateDto
                {
                    CompanyId = zeroCoId,
                    ProductCode = "ZWH-1",
                    ProductName = "Zero WH Item",
                    Unit = "PCS",
                    PurchasePrice = 10m,
                    SalePrice = 20m,
                    IsStockItem = true
                }, zeroCoId);

                var invSvc = new InvoiceService(dbZero, new SequenceService(dbZero), new PeriodLockService(dbZero), new AuditService(dbZero));
                await Assert.ThrowsAsync<ValidationException>(() => invSvc.CreateInvoiceAsync(new InvoiceCreateDto
                {
                    FinancialYearId = fy.Id,
                    WarehouseId = null,
                    InvoiceType = "Purchase",
                    InvoiceDate = new DateTime(2026, 6, 15, 0, 0, 0, DateTimeKind.Utc),
                    PartyId = supplier.Id,
                    Items = [new InvoiceItemCreateDto { ProductId = prodId, Quantity = 1, Rate = 10m, Amount = 10m }]
                }, zeroCoId, "tester"));

                var adjSvc = new StockAdjustmentService(dbZero, new PeriodLockService(dbZero), new SequenceService(dbZero));
                await Assert.ThrowsAsync<ValidationException>(() => adjSvc.CreateAdjustmentAsync(new StockAdjustmentCreateDto
                {
                    WarehouseId = null,
                    AdjustmentType = "Increase",
                    AdjustmentDate = new DateTime(2026, 6, 15, 0, 0, 0, DateTimeKind.Utc),
                    Lines = [new StockAdjustmentLineCreateDto { ProductId = prodId, Quantity = 1, UnitCost = 10m }]
                }, zeroCoId, "tester"));
            }

            // 2. Multiple active warehouses without WarehouseId
            int multiCoId = await AllocateUniqueCompanyIdAsync();
            var multiCtx = CreateExecutionContext(multiCoId);
            using (var dbMulti = GetDbContext(multiCtx))
            {
                var (_, fy, _) = await SeedCompanyBaseAsync(dbMulti, multiCoId, activeWarehouseCount: 2);
                var supplier = await new PartyService(dbMulti).CreatePartyAsync(new PartyCreateDto
                {
                    CompanyId = multiCoId,
                    PartyName = "Multi WH Supplier",
                    PartyType = "Supplier",
                    StateCode = "24"
                }, "tester");
                var prodId = await new ProductService(dbMulti).CreateProductAsync(new ProductCreateDto
                {
                    CompanyId = multiCoId,
                    ProductCode = "MWH-1",
                    ProductName = "Multi WH Item",
                    Unit = "PCS",
                    PurchasePrice = 10m,
                    SalePrice = 20m,
                    IsStockItem = true
                }, multiCoId);

                var invSvc = new InvoiceService(dbMulti, new SequenceService(dbMulti), new PeriodLockService(dbMulti), new AuditService(dbMulti));
                await Assert.ThrowsAsync<ValidationException>(() => invSvc.CreateInvoiceAsync(new InvoiceCreateDto
                {
                    FinancialYearId = fy.Id,
                    WarehouseId = null,
                    InvoiceType = "Purchase",
                    InvoiceDate = new DateTime(2026, 6, 15, 0, 0, 0, DateTimeKind.Utc),
                    PartyId = supplier.Id,
                    Items = [new InvoiceItemCreateDto { ProductId = prodId, Quantity = 1, Rate = 10m, Amount = 10m }]
                }, multiCoId, "tester"));
            }
        }

        [Fact]
        public async Task InvalidDates_RejectedByInvoiceService_And_ValidateQueryDatesFilter()
        {
            int companyId = await AllocateUniqueCompanyIdAsync();
            var ctx = CreateExecutionContext(companyId);
            using var db = GetDbContext(ctx);
            var (_, fy, _) = await SeedCompanyBaseAsync(db, companyId, activeWarehouseCount: 1);

            var customer = await new PartyService(db).CreatePartyAsync(new PartyCreateDto
            {
                CompanyId = companyId,
                PartyName = "Date Test Buyer",
                PartyType = "Customer",
                StateCode = "24"
            }, "tester");
            var prodId = await new ProductService(db).CreateProductAsync(new ProductCreateDto
            {
                CompanyId = companyId,
                ProductCode = "DT-1",
                ProductName = "Service Item",
                Unit = "PCS",
                SalePrice = 100m,
                IsStockItem = false
            }, companyId);

            var invSvc = new InvoiceService(db, new SequenceService(db), new PeriodLockService(db), new AuditService(db));
            await Assert.ThrowsAsync<ValidationException>(() => invSvc.CreateInvoiceAsync(new InvoiceCreateDto
            {
                FinancialYearId = fy.Id,
                InvoiceType = "Sales",
                InvoiceDate = DateTime.MinValue,
                PartyId = customer.Id,
                Items = [new InvoiceItemCreateDto { ProductId = prodId, Quantity = 1, Rate = 100m, Amount = 100m }]
            }, companyId, "tester"));

            await Assert.ThrowsAsync<ValidationException>(() => invSvc.CreateInvoiceAsync(new InvoiceCreateDto
            {
                FinancialYearId = fy.Id,
                InvoiceType = "Sales",
                InvoiceDate = new DateTime(1850, 1, 1, 0, 0, 0, DateTimeKind.Utc),
                PartyId = customer.Id,
                Items = [new InvoiceItemCreateDto { ProductId = prodId, Quantity = 1, Rate = 100m, Amount = 100m }]
            }, companyId, "tester"));

            // Filter check for controller query dates
            var filter = new ValidateQueryDatesFilter();
            var badExecCtx = new ActionExecutingContext(
                new ActionContext(new DefaultHttpContext(), new RouteData(), new ActionDescriptor()),
                new List<IFilterMetadata>(),
                new Dictionary<string, object?> { ["fromDate"] = DateTime.MinValue },
                controller: new object());
            Assert.Throws<ValidationException>(() => filter.OnActionExecuting(badExecCtx));

            var goodExecCtx = new ActionExecutingContext(
                new ActionContext(new DefaultHttpContext(), new RouteData(), new ActionDescriptor()),
                new List<IFilterMetadata>(),
                new Dictionary<string, object?>
                {
                    ["fromDate"] = new DateTime(2026, 4, 1, 0, 0, 0, DateTimeKind.Utc),
                    ["toDate"] = new DateTime(2026, 12, 31, 0, 0, 0, DateTimeKind.Utc)
                },
                controller: new object());
            filter.OnActionExecuting(goodExecCtx);
            Assert.Null(goodExecCtx.Result);
        }
    }
}
