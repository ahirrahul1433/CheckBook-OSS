using CheckBook.Application.Accounting.Interfaces;
using CheckBook.Application.AI;
using CheckBook.Application.Common.Interfaces;
using CheckBook.Application.Inventory.DTOs;
using CheckBook.Application.Inventory.Interfaces;
using CheckBook.Application.Masters.DTOs;
using CheckBook.Application.Masters.Interfaces;
using CheckBook.Application.Sales.DTOs;
using CheckBook.Application.Sales.Interfaces;
using CheckBook.Domain.Accounting;
using CheckBook.Domain.Inventory;
using CheckBook.Domain.Masters;
using CheckBook.Domain.Sales;
using CheckBook.Infrastructure.Accounting.Services;
using CheckBook.Infrastructure.Masters.Services;
using CheckBook.Infrastructure.Persistence;
using CheckBook.Infrastructure.Persistence.Services;
using CheckBook.Infrastructure.Sales.Services;
using Microsoft.EntityFrameworkCore;
using Moq;
using System;
using System.Collections.Generic;
using System.Text;
using System.Threading.Tasks;
using Xunit;

namespace CheckBook.Tests.Unit.Services
{
    public class V16U8BulkImportAndParserTests
    {
        private static ApplicationDbContext CreateDbContext(string dbName)
        {
            var options = new DbContextOptionsBuilder<ApplicationDbContext>()
                .UseInMemoryDatabase(dbName)
                .ConfigureWarnings(w => w.Ignore(Microsoft.EntityFrameworkCore.Diagnostics.InMemoryEventId.TransactionIgnoredWarning))
                .Options;
            return new ApplicationDbContext(options, new MockCurrentUserService());
        }

        [Fact]
        public async Task ProductBulkImport_ParsesAndCommits_SixNewFields()
        {
            using var db = CreateDbContext(nameof(ProductBulkImport_ParsesAndCommits_SixNewFields));
            var captured = new List<ProductCreateDto>();
            var productSvc = new Mock<IProductService>();
            productSvc
                .Setup(x => x.CreateProductAsync(It.IsAny<ProductCreateDto>(), It.IsAny<int>()))
                .Callback<ProductCreateDto, int>((dto, _) => captured.Add(dto))
                .ReturnsAsync(() => captured.Count);

            var svc = new BulkImportService(
                db,
                productSvc.Object,
                new Mock<IPartyService>().Object,
                new Mock<IAiModelProvider>().Object);

            var csv = "ProductName,Category,ProductGroup,UnitsPerBox,VolumePerUnit,SalePrice,MRP,Description\n" +
                      "Amul Gold,Dairy,Milk,24,500ml,32,35,AMUL GOLD 500ML | GOLD MILK\n";
            var bytes = Encoding.UTF8.GetBytes(csv);

            var parsed = await svc.ParseAsync(1, "Product", bytes, "products.csv", "text/csv");
            Assert.Single(parsed.Rows);
            var row = parsed.Rows[0];
            Assert.Equal("Amul Gold", row.ProductName);
            Assert.Equal("Dairy", row.Category);
            Assert.Equal("Milk", row.ProductGroup);
            Assert.Equal(24, row.UnitsPerBox);
            Assert.Equal("500ml", row.VolumePerUnit);
            Assert.Equal(32m, row.SalePrice);
            Assert.Equal(35m, row.MRP);
            Assert.Equal("AMUL GOLD 500ML | GOLD MILK", row.Description);

            var commit = await svc.CommitAsync(1, "admin", new BulkImportCommitRequestDto
            {
                EntityType = "Product",
                Rows = parsed.Rows
            });
            Assert.Equal(1, commit.ImportedCount);
            Assert.Single(captured);
            Assert.Equal("Dairy", captured[0].Category);
            Assert.Equal("Milk", captured[0].ProductGroup);
            Assert.Equal(24m, captured[0].UnitsPerBox);
            Assert.Equal("500ml", captured[0].VolumePerUnit);
            Assert.Equal(35m, captured[0].MRP);
            Assert.Equal("AMUL GOLD 500ML | GOLD MILK", captured[0].Description);
        }

        [Fact]
        public async Task PurchaseBulkImport_UsesDocumentNo_AutoInvoiceNo_AndAliasMatching()
        {
            using var db = CreateDbContext(nameof(PurchaseBulkImport_UsesDocumentNo_AutoInvoiceNo_AndAliasMatching));
            db.FinancialYears.Add(new FinancialYear
            {
                Id = 1,
                CompanyId = 1,
                YearName = "2026-27",
                StartDate = new DateTime(2026, 4, 1, 0, 0, 0, DateTimeKind.Utc),
                EndDate = new DateTime(2027, 3, 31, 0, 0, 0, DateTimeKind.Utc),
                IsCurrent = true,
                IsClosed = false
            });
            db.Warehouses.Add(new Warehouse
            {
                Id = 1,
                CompanyId = 1,
                WarehouseCode = "MAIN",
                WarehouseName = "Main",
                IsActive = true
            });
            db.Parties.Add(new Party
            {
                Id = 10,
                CompanyId = 1,
                PartyName = "ABC Distributors",
                PartyType = "Supplier",
                IsActive = true
            });
            db.Products.Add(new Product
            {
                Id = 20,
                CompanyId = 1,
                ProductCode = "PRD-1",
                ProductName = "Amul Gold 500ml",
                Description = "GOLD MILK POUCH | AMUL GOLD 500",
                IsActive = true
            });
            await db.SaveChangesAsync();

            var createdInvoices = new List<InvoiceCreateDto>();
            var invoiceSvc = new Mock<IInvoiceService>();
            invoiceSvc
                .Setup(x => x.CreateInvoiceAsync(It.IsAny<InvoiceCreateDto>(), It.IsAny<int>(), It.IsAny<string>(), It.IsAny<bool>()))
                .Callback<InvoiceCreateDto, int, string, bool>((dto, _, _, _) => createdInvoices.Add(dto))
                .ReturnsAsync(() => createdInvoices.Count);

            var svc = new PurchaseBulkImportService(
                db,
                new Mock<IPartyService>().Object,
                new Mock<IProductService>().Object,
                invoiceSvc.Object);

            var csv = "BillNo,BillDate,SupplierName,ProductName,Qty,Rate,GSTPercent,NetAmount\n" +
                      "SUP-901,10/04/2026,ABC Distributors,GOLD MILK POUCH,5,30,5,157.50\n";
            var preview = await svc.ParseAsync(1, Encoding.UTF8.GetBytes(csv), "bills.csv", "text/csv", invoiceType: "Purchase");
            Assert.Single(preview.Bills);
            Assert.Equal(20, preview.Bills[0].Items[0].MatchedProductId);
            Assert.False(preview.Bills[0].IsDuplicate);

            var commit = await svc.CommitAsync(1, "admin", new PurchaseBillBulkCommitRequestDto
            {
                Bills = preview.Bills
            }, invoiceType: "Purchase");
            Assert.Equal(1, commit.ImportedCount);
            Assert.Single(createdInvoices);
            Assert.Equal(string.Empty, createdInvoices[0].InvoiceNo);
            Assert.Equal("SUP-901", createdInvoices[0].DocumentNo);
        }

        [Fact]
        public void StructuredBillPdfParser_ExtractsTopHeaderSupplier_AndWrappedItemName()
        {
            var lines = new[]
            {
                "TAX INVOICE",
                "SHREE GANESH TRADERS Invoice No. TI-442",
                "GSTIN: 24ABCDE1234F1Z5 Date: 12/04/2026",
                "M/s. Demo Traders",
                "Sr. Particulars Qty Rate Amount",
                "1 Amul Butter Pasteurised 10 50.00 500.00",
                "500g Family Pack",
                "Total GSTIN: 24ABCDE1234F1Z5 500.00"
            };

            var (supplier, billNo, _, _) = StructuredBillPdfParser.ExtractPageHeaderAndTotalFromText(lines, "Demo Traders");
            Assert.Equal("SHREE GANESH TRADERS", supplier);
            Assert.Equal("TI-442", billNo);

            var items = StructuredBillPdfParser.ExtractPageItemsFromText(lines);
            Assert.Single(items);
            Assert.Equal("Amul Butter Pasteurised 500g Family Pack", items[0].ProductName);
        }

        [Fact]
        public async Task PurchaseBulkImport_AlwaysSetsAllowNegativeStockFalse_EvenWhenRequested()
        {
            using var db = CreateDbContext(nameof(PurchaseBulkImport_AlwaysSetsAllowNegativeStockFalse_EvenWhenRequested));
            db.FinancialYears.Add(new FinancialYear
            {
                Id = 1,
                CompanyId = 1,
                YearName = "2026-27",
                StartDate = new DateTime(2026, 4, 1, 0, 0, 0, DateTimeKind.Utc),
                EndDate = new DateTime(2027, 3, 31, 0, 0, 0, DateTimeKind.Utc),
                IsCurrent = true,
                IsClosed = false
            });
            db.Warehouses.Add(new Warehouse
            {
                Id = 1,
                CompanyId = 1,
                WarehouseCode = "MAIN",
                WarehouseName = "Main",
                IsActive = true
            });
            db.Parties.Add(new Party
            {
                Id = 10,
                CompanyId = 1,
                PartyName = "ABC Distributors",
                PartyType = "Supplier",
                IsActive = true
            });
            db.Products.Add(new Product
            {
                Id = 20,
                CompanyId = 1,
                ProductCode = "PRD-1",
                ProductName = "Amul Gold 500ml",
                IsActive = true
            });
            await db.SaveChangesAsync();

            var createdInvoices = new List<InvoiceCreateDto>();
            var invoiceSvc = new Mock<IInvoiceService>();
            invoiceSvc
                .Setup(x => x.CreateInvoiceAsync(It.IsAny<InvoiceCreateDto>(), It.IsAny<int>(), It.IsAny<string>(), It.IsAny<bool>()))
                .Callback<InvoiceCreateDto, int, string, bool>((dto, _, _, _) => createdInvoices.Add(dto))
                .ReturnsAsync(() => createdInvoices.Count);

            var svc = new PurchaseBulkImportService(
                db,
                new Mock<IPartyService>().Object,
                new Mock<IProductService>().Object,
                invoiceSvc.Object);

            var csv = "BillNo,BillDate,SupplierName,ProductName,Qty,Rate,GSTPercent,NetAmount\n" +
                      "SUP-902,10/04/2026,ABC Distributors,Amul Gold 500ml,5,30,5,157.50\n";
            var preview = await svc.ParseAsync(1, Encoding.UTF8.GetBytes(csv), "bills.csv", "text/csv", invoiceType: "Purchase");

            var commit = await svc.CommitAsync(1, "admin", new PurchaseBillBulkCommitRequestDto
            {
                AllowNegativeStock = true,
                Bills = preview.Bills
            }, invoiceType: "Purchase");

            Assert.Equal(1, commit.ImportedCount);
            Assert.Single(createdInvoices);
            Assert.False(createdInvoices[0].AllowNegativeStock);
        }

        [Fact]
        public async Task SalesBulkImport_AllowNegativeStockToggle_SkipsWhenFalse_AndDecrementsBelowZeroWhenTrue()
        {
            using var db = CreateDbContext(nameof(SalesBulkImport_AllowNegativeStockToggle_SkipsWhenFalse_AndDecrementsBelowZeroWhenTrue));
            db.Companies.Add(new Company
            {
                Id = 1,
                CompanyName = "Demo Traders",
                CompanyCode = "DEMO",
                StateCode = "24",
                IsActive = true
            });
            db.FinancialYears.Add(new FinancialYear
            {
                Id = 1,
                CompanyId = 1,
                YearName = "2026-27",
                StartDate = new DateTime(2026, 4, 1, 0, 0, 0, DateTimeKind.Utc),
                EndDate = new DateTime(2027, 3, 31, 0, 0, 0, DateTimeKind.Utc),
                IsCurrent = true,
                IsClosed = false
            });
            db.Warehouses.Add(new Warehouse
            {
                Id = 1,
                CompanyId = 1,
                WarehouseCode = "MAIN",
                WarehouseName = "Main Warehouse",
                IsActive = true
            });
            await db.SaveChangesAsync();

            await new AccountSeedService(db).SeedDefaultAccountsAsync(1);

            var seqSvc = new Mock<ISequenceService>();
            seqSvc.Setup(s => s.GetNextDocumentNumberAsync(It.IsAny<int>(), It.IsAny<int>(), It.IsAny<string>(), It.IsAny<string>()))
                  .ReturnsAsync("DOC-0001");
            var periodLockSvc = new Mock<IPeriodLockService>();
            periodLockSvc.Setup(p => p.ValidateVoucherDateAsync(It.IsAny<int>(), It.IsAny<DateTime>()))
                         .Returns(Task.CompletedTask);
            var auditSvc = new Mock<IAuditService>();

            var partySvc = new PartyService(db);
            var prodSvc = new ProductService(db, seqSvc.Object);
            var invoiceSvc = new InvoiceService(db, seqSvc.Object, periodLockSvc.Object, auditSvc.Object);

            var prodId = await prodSvc.CreateProductAsync(new ProductCreateDto
            {
                ProductCode = "SKU-NEG-1",
                ProductName = "Butter Tin 1kg",
                PurchasePrice = 400m,
                SalePrice = 500m,
                GSTPercent = 5m,
                OpeningStock = 2m,
                IsStockItem = true
            }, 1);

            var svc = new PurchaseBulkImportService(db, partySvc, prodSvc, invoiceSvc);
            var csv = "Bill No,Bill Date,Customer,Product Name,Qty,Rate,GST %\n" +
                      "SI-NEG-01,18/11/2026,Retail Customer,Butter Tin 1kg,5,500,5\n";

            var parsed = await svc.ParseAsync(1, Encoding.UTF8.GetBytes(csv), "sales.csv", "text/csv", invoiceType: "Sales");
            Assert.Single(parsed.Bills);

            // 1) AllowNegativeStock = false -> bill must be skipped with insufficient stock error
            var skippedCommit = await svc.CommitAsync(1, "admin", new PurchaseBillBulkCommitRequestDto
            {
                AutoCreateMissingMasters = true,
                AllowNegativeStock = false,
                Bills = parsed.Bills
            }, invoiceType: "Sales");

            Assert.Equal(0, skippedCommit.ImportedCount);
            Assert.Equal(1, skippedCommit.SkippedCount);
            Assert.Contains(skippedCommit.Errors, e => e.Contains("Insufficient stock", StringComparison.OrdinalIgnoreCase));

            var prodAfterSkip = await db.Products.AsNoTracking().FirstAsync(p => p.Id == prodId);
            Assert.Equal(2m, prodAfterSkip.CurrentStock);

            // 2) AllowNegativeStock = true -> bill imports cleanly and decrements stock below zero (2 - 5 = -3)
            var allowedCommit = await svc.CommitAsync(1, "admin", new PurchaseBillBulkCommitRequestDto
            {
                AutoCreateMissingMasters = true,
                AllowNegativeStock = true,
                Bills = parsed.Bills
            }, invoiceType: "Sales");

            Assert.Empty(allowedCommit.Errors);
            Assert.Equal(1, allowedCommit.ImportedCount);
            Assert.Equal(0, allowedCommit.SkippedCount);

            var prodAfterImport = await db.Products.AsNoTracking().FirstAsync(p => p.Id == prodId);
            Assert.Equal(-3m, prodAfterImport.CurrentStock);
        }
    }
}
