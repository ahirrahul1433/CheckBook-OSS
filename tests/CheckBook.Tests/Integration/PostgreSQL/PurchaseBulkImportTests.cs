using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using CheckBook.Application.Inventory.DTOs;
using CheckBook.Application.Masters.DTOs;
using CheckBook.Application.Sales.DTOs;
using CheckBook.Domain.Accounting;
using CheckBook.Domain.Inventory;
using CheckBook.Domain.Masters;
using CheckBook.Infrastructure.Accounting.Services;
using CheckBook.Infrastructure.Masters.Services;
using CheckBook.Infrastructure.Persistence.Services;
using CheckBook.Infrastructure.Sales.Services;
using CheckBook.Tests.Integration.Accounting;
using CheckBook.Tests.Unit.Services;
using UglyToad.PdfPig.Content;
using UglyToad.PdfPig.Core;
using UglyToad.PdfPig.Fonts.Standard14Fonts;
using UglyToad.PdfPig.Writer;
using Xunit;
using Microsoft.EntityFrameworkCore;

namespace CheckBook.Tests.Integration.PostgreSQL
{
    [Trait("Category", "Integration")]
    [Trait("Category", "PostgreSQL")]
    public class PurchaseBulkImportTests : PostgreSQLIntegrationTestBase
    {
        [Fact]
        public void StructuredBillPdfParser_Merges_MultiPage_Bills_Skips_CarryForward_And_Separates_Distinct_Bills()
        {
            var builder = new PdfDocumentBuilder();
            var font = builder.AddStandard14Font(Standard14Font.Helvetica);

            // Page 1 of Bill GT/234
            var p1 = builder.AddPage(PageSize.A4);
            p1.AddText("M/s. : SHREE KRISHNA DAIRY", 10, new PdfPoint(40, 780), font);
            p1.AddText("Bill No. : GT/234   Date : 15/11/2026", 10, new PdfPoint(300, 780), font);
            p1.AddText("Sr Product Name Qty Rate Taxable GST% Tax NetAmount", 9, new PdfPoint(40, 740), font);
            p1.AddText("1 LASSI  RS.5 10 80.00 800.00 5 40.00 840.00", 9, new PdfPoint(40, 720), font);
            p1.AddText("2 BUTTERMILK 20 15.00 300.00 5 15.00 315.00", 9, new PdfPoint(40, 700), font);

            // Page 2 of Bill GT/234 (with B/F ==> carry-forward)
            var p2 = builder.AddPage(PageSize.A4);
            p2.AddText("M/s. : SHREE KRISHNA DAIRY", 10, new PdfPoint(40, 780), font);
            p2.AddText("Bill No. : GT/234   Date : 15/11/2026", 10, new PdfPoint(300, 780), font);
            p2.AddText("Sr Product Name Qty Rate Taxable GST% Tax NetAmount", 9, new PdfPoint(40, 740), font);
            p2.AddText("B/F ==> 1155.00", 9, new PdfPoint(40, 720), font);
            p2.AddText("3 GHEE 1L 5 500.00 2500.00 12 300.00 2800.00", 9, new PdfPoint(40, 700), font);
            p2.AddText("Grand Total 3955.00", 10, new PdfPoint(40, 660), font);

            // Page 3: Distinct non-GST Debit Memo bill
            var p3 = builder.AddPage(PageSize.A4);
            p3.AddText("M/s. : PATEL OIL DEPOT", 10, new PdfPoint(40, 780), font);
            p3.AddText("Bill No. : DM/099   Date : 16/11/2026", 10, new PdfPoint(300, 780), font);
            p3.AddText("Sr Product Name Qty Rate NetAmount", 9, new PdfPoint(40, 740), font);
            p3.AddText("1 GROUNDNUT OIL 15KG 2 2200.00 4400.00", 9, new PdfPoint(40, 720), font);
            p3.AddText("Bill Amount 4400.00", 10, new PdfPoint(40, 680), font);

            var pdfBytes = builder.Build();

            var bills = StructuredBillPdfParser.Parse(pdfBytes);
            Assert.Equal(2, bills.Count);

            var gt234 = bills[0];
            Assert.Equal("SHREE KRISHNA DAIRY", gt234.SupplierName);
            Assert.Equal("GT/234", gt234.BillNo);
            Assert.Equal(new DateTime(2026, 11, 15), gt234.BillDate.Date);
            Assert.Equal(3, gt234.Items.Count);
            Assert.Equal("LASSI RS.5", gt234.Items[0].ProductName);
            Assert.Equal(10m, gt234.Items[0].Quantity);
            Assert.Equal(5m, gt234.Items[0].GstPercent);
            Assert.Equal(3955.00m, gt234.GrandTotal);

            var dm099 = bills[1];
            Assert.Equal("PATEL OIL DEPOT", dm099.SupplierName);
            Assert.Equal("DM/099", dm099.BillNo);
            var dmItem = Assert.Single(dm099.Items);
            Assert.Equal("GROUNDNUT OIL 15KG", dmItem.ProductName);
            Assert.Equal(0m, dmItem.GstPercent);
            Assert.Equal(4400.00m, dm099.GrandTotal);
        }

        [Fact]
        public async Task ParseCsv_And_Commit_PurchaseBills_Creates_Invoices_InventoryLayers_And_Flags_Duplicates()
        {
            int companyId = Random.Shared.Next(10000000, 999999999);
            var ctx = CreateExecutionContext(companyId);
            using var db = GetDbContext(ctx);

            if (!await db.Companies.AnyAsync(c => c.Id == companyId))
            {
                db.Companies.Add(new Company
                {
                    Id = companyId,
                    CompanyName = $"Purchase Import Co {companyId}",
                    CompanyCode = $"PIMP{companyId}",
                    StateCode = "24",
                    IsActive = true
                });
                await db.SaveChangesAsync();
            }

            if (!await db.FinancialYears.AnyAsync(f => f.CompanyId == companyId && !f.IsClosed))
            {
                db.FinancialYears.Add(new FinancialYear
                {
                    CompanyId = companyId,
                    YearName = "2026-27",
                    StartDate = new DateTime(2026, 4, 1, 0, 0, 0, DateTimeKind.Utc),
                    EndDate = new DateTime(2027, 3, 31, 0, 0, 0, DateTimeKind.Utc),
                    IsCurrent = true,
                    IsClosed = false
                });
                await db.SaveChangesAsync();
            }

            if (!await db.Warehouses.AnyAsync(w => w.CompanyId == companyId && w.IsActive))
            {
                db.Warehouses.Add(new Warehouse
                {
                    CompanyId = companyId,
                    WarehouseCode = "MAIN",
                    WarehouseName = "Main Warehouse",
                    IsActive = true
                });
                await db.SaveChangesAsync();
            }

            await new AccountSeedService(db).SeedDefaultAccountsAsync(companyId);

            var partySvc = new PartyService(db);
            var prodSvc = new ProductService(db);
            var existingSupplier = await partySvc.CreatePartyAsync(new PartyCreateDto
            {
                CompanyId = companyId,
                PartyName = $"Existing Mill {Guid.NewGuid().ToString("N")[..4]}",
                PartyType = "Supplier",
                StateCode = "24"
            }, "tester");

            var existingProdId = await prodSvc.CreateProductAsync(new ProductCreateDto
            {
                ProductCode = $"EP-{Guid.NewGuid().ToString("N")[..5]}",
                ProductName = $"Existing Oil Tin {Guid.NewGuid().ToString("N")[..4]}",
                PurchasePrice = 1800m,
                SalePrice = 2000m,
                GSTPercent = 5m,
                IsStockItem = true
            }, companyId);
            var existingProd = await db.Products.FirstAsync(p => p.Id == existingProdId);

            var bill1No = $"PB-{Guid.NewGuid().ToString("N")[..5]}";
            var bill2No = $"PB-{Guid.NewGuid().ToString("N")[..5]}";
            var newSupName = $"New Dairy {Guid.NewGuid().ToString("N")[..4]}";
            var newProdName = $"New Ghee {Guid.NewGuid().ToString("N")[..4]}";

            var csv = "Bill No,Bill Date,Supplier,Product Name,Qty,Rate,GST %\n" +
                      $"{bill1No},15/11/2026,{existingSupplier.PartyName},{existingProd.ProductName},4,1800,5\n" +
                      $"{bill2No},16/11/2026,{newSupName},{newProdName},2,500,0\n";

            var seqSvc = new DummySequenceService();
            var periodLockSvc = new DummyPeriodLockService();
            var invoiceSvc = new InvoiceService(db, seqSvc, periodLockSvc, new MockAuditService());
            var svc = new PurchaseBulkImportService(db, partySvc, prodSvc, invoiceSvc);

            var parsed = await svc.ParseAsync(companyId, Encoding.UTF8.GetBytes(csv), "purchases.csv", "text/csv");
            Assert.Equal("CSV", parsed.DetectedFormat);
            Assert.Equal(2, parsed.TotalBills);
            Assert.Equal(0, parsed.DuplicateCount);
            Assert.False(parsed.Bills[0].IsNewSupplier);
            Assert.False(parsed.Bills[0].Items[0].IsNewProduct);
            Assert.True(parsed.Bills[1].IsNewSupplier);
            Assert.True(parsed.Bills[1].Items[0].IsNewProduct);

            var commit = await svc.CommitAsync(companyId, "tester", new PurchaseBillBulkCommitRequestDto
            {
                AutoCreateMissingMasters = true,
                Bills = parsed.Bills
            });

            Assert.Empty(commit.Errors);
            Assert.Equal(2, commit.ImportedCount);
            Assert.Equal(1, commit.CreatedSuppliersCount);
            Assert.Equal(1, commit.CreatedProductsCount);

            var updatedProd = await db.Products.FirstAsync(p => p.Id == existingProdId);
            Assert.Equal(4m, updatedProd.CurrentStock);

            var layer = await db.InventoryLayers.FirstOrDefaultAsync(l => l.CompanyId == companyId && l.ProductId == existingProdId);
            Assert.NotNull(layer);
            Assert.Equal(4m, layer!.RemainingQty);

            // Re-parsing the same file must detect both bills as duplicates
            var reparsed = await svc.ParseAsync(companyId, Encoding.UTF8.GetBytes(csv), "purchases.csv", "text/csv");
            Assert.Equal(2, reparsed.DuplicateCount);
            Assert.All(reparsed.Bills, b => Assert.True(b.IsDuplicate));
        }

        [Fact]
        public async Task ParseCsv_And_Commit_SalesBills_Creates_Customer_Deducts_FifoStock_And_Flags_Duplicates()
        {
            int companyId = Random.Shared.Next(10000000, 999999999);
            var ctx = CreateExecutionContext(companyId);
            using var db = GetDbContext(ctx);

            db.Companies.Add(new Company
            {
                Id = companyId,
                CompanyName = $"Sales Import Co {companyId}",
                CompanyCode = $"SIMP{companyId}",
                StateCode = "24",
                IsActive = true
            });
            db.FinancialYears.Add(new FinancialYear
            {
                CompanyId = companyId,
                YearName = "2026-27",
                StartDate = new DateTime(2026, 4, 1, 0, 0, 0, DateTimeKind.Utc),
                EndDate = new DateTime(2027, 3, 31, 0, 0, 0, DateTimeKind.Utc),
                IsCurrent = true,
                IsClosed = false
            });
            db.Warehouses.Add(new Warehouse
            {
                CompanyId = companyId,
                WarehouseCode = "MAIN",
                WarehouseName = "Main Warehouse",
                IsActive = true
            });
            await db.SaveChangesAsync();

            await new AccountSeedService(db).SeedDefaultAccountsAsync(companyId);

            var partySvc = new PartyService(db);
            var prodSvc = new ProductService(db);
            var prodId = await prodSvc.CreateProductAsync(new ProductCreateDto
            {
                ProductCode = $"SP-{Guid.NewGuid().ToString("N")[..5]}",
                ProductName = $"Sales Oil Tin {Guid.NewGuid().ToString("N")[..4]}",
                PurchasePrice = 1800m,
                SalePrice = 2000m,
                GSTPercent = 5m,
                OpeningStock = 10m,
                IsStockItem = true
            }, companyId);
            var prod = await db.Products.FirstAsync(p => p.Id == prodId);

            var billNo = $"SI-{Guid.NewGuid().ToString("N")[..5]}";
            var custName = $"New Retail Mart {Guid.NewGuid().ToString("N")[..4]}";
            var csv = "Bill No,Bill Date,Customer,Product Name,Qty,Rate,GST %\n" +
                      $"{billNo},18/11/2026,{custName},{prod.ProductName},3,2000,5\n";

            var invoiceSvc = new InvoiceService(db, new DummySequenceService(), new DummyPeriodLockService(), new MockAuditService());
            var svc = new PurchaseBulkImportService(db, partySvc, prodSvc, invoiceSvc);

            var parsed = await svc.ParseAsync(companyId, Encoding.UTF8.GetBytes(csv), "sales.csv", "text/csv", invoiceType: "Sales");
            Assert.Equal(1, parsed.TotalBills);
            Assert.True(parsed.Bills[0].IsNewSupplier);
            Assert.False(parsed.Bills[0].Items[0].IsNewProduct);

            var commit = await svc.CommitAsync(companyId, "tester", new PurchaseBillBulkCommitRequestDto
            {
                AutoCreateMissingMasters = true,
                Bills = parsed.Bills
            }, invoiceType: "Sales");

            Assert.Empty(commit.Errors);
            Assert.Equal(1, commit.ImportedCount);
            Assert.Equal(1, commit.CreatedSuppliersCount);

            var createdCust = await db.Parties.FirstOrDefaultAsync(p => p.CompanyId == companyId && p.PartyName == custName);
            Assert.NotNull(createdCust);
            Assert.Equal("Customer", createdCust!.PartyType);

            var updatedProd = await db.Products.FirstAsync(p => p.Id == prodId);
            Assert.Equal(7m, updatedProd.CurrentStock);

            var layer = await db.InventoryLayers.FirstAsync(l => l.CompanyId == companyId && l.ProductId == prodId);
            Assert.Equal(7m, layer.RemainingQty);

            var reparsed = await svc.ParseAsync(companyId, Encoding.UTF8.GetBytes(csv), "sales.csv", "text/csv", invoiceType: "Sales");
            Assert.Equal(1, reparsed.DuplicateCount);
            Assert.True(reparsed.Bills[0].IsDuplicate);
        }

        [Fact]
        public async Task StructuredPdf_DebitMemo_FourNumberRow_Maps_Qty_Rate_Taxable_NetAmount_And_Commits_Without_Errors()
        {
            var builder = new PdfDocumentBuilder();
            var font = builder.AddStandard14Font(Standard14Font.Helvetica);

            var page = builder.AddPage(PageSize.A4);
            page.AddText("M/s. : DEMO DAIRY", 10, new PdfPoint(40, 780), font);
            var billNo = $"DM-{Guid.NewGuid().ToString("N")[..5]}";
            page.AddText($"Bill No. : {billNo}   Date : 15/11/2026", 10, new PdfPoint(300, 780), font);
            page.AddText("Sr Product Name Qty Rate Taxable NetAmount", 9, new PdfPoint(40, 740), font);
            page.AddText("1", 9, new PdfPoint(40, 720), font);
            page.AddText("MILK MAWA MALAI RS.5", 9, new PdfPoint(65, 720), font);
            page.AddText("8.000", 9, new PdfPoint(260, 720), font);
            page.AddText("175.37", 9, new PdfPoint(320, 720), font);
            page.AddText("1402.96", 9, new PdfPoint(390, 720), font);
            page.AddText("1402.96", 9, new PdfPoint(470, 720), font);
            page.AddText("Bill Amount 1402.96", 10, new PdfPoint(40, 680), font);

            var pdfBytes = builder.Build();

            int companyId = Random.Shared.Next(10000000, 999999999);
            var ctx = CreateExecutionContext(companyId);
            using var db = GetDbContext(ctx);

            db.Companies.Add(new Company
            {
                Id = companyId,
                CompanyName = $"Structured Co {companyId}",
                CompanyCode = $"MRC{companyId}",
                StateCode = "24",
                IsActive = true
            });
            db.FinancialYears.Add(new FinancialYear
            {
                CompanyId = companyId,
                YearName = "2026-27",
                StartDate = new DateTime(2026, 4, 1, 0, 0, 0, DateTimeKind.Utc),
                EndDate = new DateTime(2027, 3, 31, 0, 0, 0, DateTimeKind.Utc),
                IsCurrent = true,
                IsClosed = false
            });
            db.Warehouses.Add(new Warehouse
            {
                CompanyId = companyId,
                WarehouseCode = "MAIN",
                WarehouseName = "Main Warehouse",
                IsActive = true
            });
            await db.SaveChangesAsync();

            await new AccountSeedService(db).SeedDefaultAccountsAsync(companyId);

            var partySvc = new PartyService(db);
            var prodSvc = new ProductService(db);
            var invoiceSvc = new InvoiceService(db, new DummySequenceService(), new DummyPeriodLockService(), new MockAuditService());
            var svc = new PurchaseBulkImportService(db, partySvc, prodSvc, invoiceSvc);

            var parsed = await svc.ParseAsync(companyId, pdfBytes, "structured_debit_memo.pdf", "application/pdf");
            Assert.Equal("Structured PDF", parsed.DetectedFormat);
            var bill = Assert.Single(parsed.Bills);
            var item = Assert.Single(bill.Items);

            Assert.Equal("MILK MAWA MALAI RS.5", item.ProductName);
            Assert.Equal(8.0m, item.Quantity);
            Assert.Equal(175.37m, item.Rate);
            Assert.Equal(0m, item.GstPercent);
            Assert.Equal(1402.96m, item.NetAmount);

            var commit = await svc.CommitAsync(companyId, "tester", new PurchaseBillBulkCommitRequestDto
            {
                AutoCreateMissingMasters = true,
                Bills = parsed.Bills
            });

            Assert.Empty(commit.Errors);
            Assert.Equal(1, commit.ImportedCount);
        }

        [Fact]
        public async Task BulkImported_PurchaseBill_UpdatesStock_And_CancelsCleanly_RevertingStockAndLayers()
        {
            int companyId = Random.Shared.Next(10000000, 999999999);
            var ctx = CreateExecutionContext(companyId);
            using var db = GetDbContext(ctx);

            db.Companies.Add(new Company
            {
                Id = companyId,
                CompanyName = $"Cancel Test Co {companyId}",
                CompanyCode = $"CNC{companyId}",
                StateCode = "24",
                IsActive = true
            });
            db.FinancialYears.Add(new FinancialYear
            {
                CompanyId = companyId,
                YearName = "2026-27",
                StartDate = new DateTime(2026, 4, 1, 0, 0, 0, DateTimeKind.Utc),
                EndDate = new DateTime(2027, 3, 31, 0, 0, 0, DateTimeKind.Utc),
                IsCurrent = true,
                IsClosed = false
            });
            db.Warehouses.Add(new Warehouse
            {
                CompanyId = companyId,
                WarehouseCode = "MAIN",
                WarehouseName = "Main Warehouse",
                IsActive = true
            });
            await db.SaveChangesAsync();

            await new AccountSeedService(db).SeedDefaultAccountsAsync(companyId);

            var partySvc = new PartyService(db);
            var prodSvc = new ProductService(db);
            var invoiceSvc = new InvoiceService(db, new DummySequenceService(), new DummyPeriodLockService(), new MockAuditService());
            var svc = new PurchaseBulkImportService(db, partySvc, prodSvc, invoiceSvc);

            var billNo = $"PBC-{Guid.NewGuid().ToString("N")[..5]}";
            var supName = $"Cancel Supplier {Guid.NewGuid().ToString("N")[..4]}";
            var prodName = $"Cancel Product {Guid.NewGuid().ToString("N")[..4]}";

            var csv = "Bill No,Bill Date,Supplier,Product Name,Qty,Free Qty,Rate,GST %\n" +
                      $"{billNo},17/11/2026,{supName},{prodName},6,2,100,5\n";

            var parsed = await svc.ParseAsync(companyId, Encoding.UTF8.GetBytes(csv), "cancel_test.csv", "text/csv");
            var commit = await svc.CommitAsync(companyId, "tester", new PurchaseBillBulkCommitRequestDto
            {
                AutoCreateMissingMasters = true,
                Bills = parsed.Bills
            });

            Assert.Empty(commit.Errors);
            Assert.Equal(1, commit.ImportedCount);

            var prod = await db.Products.FirstAsync(p => p.CompanyId == companyId && p.ProductName == prodName);
            Assert.Equal(8m, prod.CurrentStock);

            var invoice = await db.Invoices
                .Include(i => i.Items!)
                .FirstAsync(i => i.CompanyId == companyId && i.DocumentNo == billNo);

            var itemIds = invoice.Items!.Select(i => i.Id).ToList();
            var layer = await db.InventoryLayers.FirstAsync(l => l.CompanyId == companyId && l.InvoiceItemId.HasValue && itemIds.Contains(l.InvoiceItemId.Value));
            Assert.Equal(8m, layer.OriginalQty);
            Assert.Equal(8m, layer.RemainingQty);
            Assert.False(layer.IsCancelled);

            // Cancel the bulk-imported purchase invoice
            await invoiceSvc.CancelInvoiceAsync(invoice.Id, companyId, "tester");

            await db.Entry(prod).ReloadAsync();
            await db.Entry(layer).ReloadAsync();
            await db.Entry(invoice).ReloadAsync();

            Assert.True(invoice.IsCancelled);
            Assert.Equal(0m, prod.CurrentStock);
            Assert.True(layer.IsCancelled);
            Assert.Equal(0m, layer.RemainingQty);
        }

        [Fact]
        public async Task CancelPurchaseInvoice_WithDriftedCurrentStock_ReconcilesStockToRemainingLayers()
        {
            int companyId = Random.Shared.Next(10000000, 999999999);
            var ctx = CreateExecutionContext(companyId);
            using var db = GetDbContext(ctx);

            db.Companies.Add(new Company
            {
                Id = companyId,
                CompanyName = $"Drift Co {companyId}",
                CompanyCode = $"DRF{companyId}",
                StateCode = "24",
                IsActive = true
            });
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
            var wh = new Warehouse
            {
                CompanyId = companyId,
                WarehouseCode = "MAIN",
                WarehouseName = "Main Warehouse",
                IsActive = true
            };
            db.Warehouses.Add(wh);
            await db.SaveChangesAsync();

            await new AccountSeedService(db).SeedDefaultAccountsAsync(companyId);

            var partySvc = new PartyService(db);
            var prodSvc = new ProductService(db);
            var invoiceSvc = new InvoiceService(db, new DummySequenceService(), new DummyPeriodLockService(), new MockAuditService());

            var supplier = await partySvc.CreatePartyAsync(new PartyCreateDto
            {
                CompanyId = companyId,
                PartyName = $"Drift Supplier {companyId}",
                PartyType = "Supplier",
                StateCode = "24"
            }, "tester");

            var prodId = await prodSvc.CreateProductAsync(new ProductCreateDto
            {
                ProductCode = $"DRF-{companyId}",
                ProductName = $"Drift Item {companyId}",
                PurchasePrice = 100m,
                SalePrice = 120m,
                GSTPercent = 5m,
                IsStockItem = true
            }, companyId);

            var inv1Id = await invoiceSvc.CreateInvoiceAsync(new InvoiceCreateDto
            {
                CompanyId = companyId,
                FinancialYearId = fy.Id,
                WarehouseId = wh.Id,
                InvoiceType = "Purchase",
                InvoiceNo = $"PB-1-{companyId}",
                InvoiceDate = new DateTime(2026, 11, 10, 0, 0, 0, DateTimeKind.Utc),
                PartyId = supplier.Id,
                Items = new()
                {
                    new InvoiceItemCreateDto { ProductId = prodId, Quantity = 5m, Rate = 100m, GSTPercent = 5m }
                }
            }, companyId, "tester");

            var inv2Id = await invoiceSvc.CreateInvoiceAsync(new InvoiceCreateDto
            {
                CompanyId = companyId,
                FinancialYearId = fy.Id,
                WarehouseId = wh.Id,
                InvoiceType = "Purchase",
                InvoiceNo = $"PB-2-{companyId}",
                InvoiceDate = new DateTime(2026, 11, 11, 0, 0, 0, DateTimeKind.Utc),
                PartyId = supplier.Id,
                Items = new()
                {
                    new InvoiceItemCreateDto { ProductId = prodId, Quantity = 10m, Rate = 100m, GSTPercent = 5m }
                }
            }, companyId, "tester");

            // Simulate drifted CurrentStock (e.g. 0 instead of 15) while inv2's layer is unconsumed
            var prod = await db.Products.FirstAsync(p => p.Id == prodId);
            prod.CurrentStock = 0m;
            await db.SaveChangesAsync();

            await invoiceSvc.CancelInvoiceAsync(inv2Id, companyId, "tester");

            await db.Entry(prod).ReloadAsync();
            var inv2 = await db.Invoices.FirstAsync(i => i.Id == inv2Id);
            Assert.True(inv2.IsCancelled);
            // Reconciled cleanly to inv1's remaining uncancelled layer (5)
            Assert.Equal(5m, prod.CurrentStock);
        }

        [Fact]
        public async Task UpdateInvoiceAsync_Updates_PurchaseAndSales_Items_Stock_And_BalancedJournals()
        {
            int companyId = Random.Shared.Next(10000000, 999999999);
            var ctx = CreateExecutionContext(companyId);
            using var db = GetDbContext(ctx);

            db.Companies.Add(new Company
            {
                Id = companyId,
                CompanyName = $"Upd Co {companyId}",
                CompanyCode = $"UPD{companyId}",
                StateCode = "24",
                IsActive = true
            });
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
            var wh = new Warehouse
            {
                CompanyId = companyId,
                WarehouseCode = "MAIN",
                WarehouseName = "Main Warehouse",
                IsActive = true
            };
            db.Warehouses.Add(wh);
            await db.SaveChangesAsync();

            await new AccountSeedService(db).SeedDefaultAccountsAsync(companyId);

            var partySvc = new PartyService(db);
            var prodSvc = new ProductService(db);
            var invoiceSvc = new InvoiceService(db, new DummySequenceService(), new DummyPeriodLockService(), new MockAuditService());

            var supplier = await partySvc.CreatePartyAsync(new PartyCreateDto
            {
                CompanyId = companyId,
                PartyName = $"Upd Supplier {companyId}",
                PartyType = "Supplier",
                StateCode = "24"
            }, "tester");

            var customer = await partySvc.CreatePartyAsync(new PartyCreateDto
            {
                CompanyId = companyId,
                PartyName = $"Upd Customer {companyId}",
                PartyType = "Customer",
                StateCode = "24"
            }, "tester");

            var prodId = await prodSvc.CreateProductAsync(new ProductCreateDto
            {
                ProductCode = $"UPD-{companyId}",
                ProductName = $"Upd Item {companyId}",
                PurchasePrice = 100m,
                SalePrice = 150m,
                GSTPercent = 5m,
                IsStockItem = true
            }, companyId);

            var purchaseId = await invoiceSvc.CreateInvoiceAsync(new InvoiceCreateDto
            {
                CompanyId = companyId,
                FinancialYearId = fy.Id,
                WarehouseId = wh.Id,
                InvoiceType = "Purchase",
                InvoiceNo = $"PU-{companyId}",
                InvoiceDate = new DateTime(2026, 11, 10, 0, 0, 0, DateTimeKind.Utc),
                PartyId = supplier.Id,
                Items = new()
                {
                    new InvoiceItemCreateDto { ProductId = prodId, Quantity = 10m, Rate = 100m, GSTPercent = 5m }
                }
            }, companyId, "tester");

            // Update purchase qty from 10 -> 12
            await invoiceSvc.UpdateInvoiceAsync(purchaseId, new InvoiceCreateDto
            {
                CompanyId = companyId,
                FinancialYearId = fy.Id,
                WarehouseId = wh.Id,
                InvoiceType = "Purchase",
                InvoiceNo = $"PU-{companyId}",
                InvoiceDate = new DateTime(2026, 11, 10, 0, 0, 0, DateTimeKind.Utc),
                PartyId = supplier.Id,
                Items = new()
                {
                    new InvoiceItemCreateDto { ProductId = prodId, Quantity = 12m, Rate = 100m, GSTPercent = 5m }
                }
            }, companyId, "tester");

            var prod = await db.Products.FirstAsync(p => p.Id == prodId);
            Assert.Equal(12m, prod.CurrentStock);

            var salesId = await invoiceSvc.CreateInvoiceAsync(new InvoiceCreateDto
            {
                CompanyId = companyId,
                FinancialYearId = fy.Id,
                WarehouseId = wh.Id,
                InvoiceType = "Sales",
                InvoiceNo = $"SL-{companyId}",
                InvoiceDate = new DateTime(2026, 11, 12, 0, 0, 0, DateTimeKind.Utc),
                PartyId = customer.Id,
                Items = new()
                {
                    new InvoiceItemCreateDto { ProductId = prodId, Quantity = 3m, Rate = 150m, GSTPercent = 5m }
                }
            }, companyId, "tester");

            // Update sales qty from 3 -> 5
            await invoiceSvc.UpdateInvoiceAsync(salesId, new InvoiceCreateDto
            {
                CompanyId = companyId,
                FinancialYearId = fy.Id,
                WarehouseId = wh.Id,
                InvoiceType = "Sales",
                InvoiceNo = $"SL-{companyId}",
                InvoiceDate = new DateTime(2026, 11, 12, 0, 0, 0, DateTimeKind.Utc),
                PartyId = customer.Id,
                Items = new()
                {
                    new InvoiceItemCreateDto { ProductId = prodId, Quantity = 5m, Rate = 150m, GSTPercent = 5m }
                }
            }, companyId, "tester");

            await db.Entry(prod).ReloadAsync();
            Assert.Equal(7m, prod.CurrentStock);

            var salesInv = await db.Invoices
                .Include(i => i.Journal!).ThenInclude(j => j.Lines)
                .FirstAsync(i => i.Id == salesId);
            Assert.NotNull(salesInv.Journal);
            Assert.Equal(salesInv.Journal!.Lines!.Sum(l => l.Debit), salesInv.Journal.Lines!.Sum(l => l.Credit));
        }

        [Fact]
        public async Task SalesBulkImport_AllowNegativeStock_RespectsToggle_And_DecrementsStockBelowZero()
        {
            int companyId = Random.Shared.Next(10000000, 999999999);
            var ctx = CreateExecutionContext(companyId);
            using var db = GetDbContext(ctx);

            db.Companies.Add(new Company
            {
                Id = companyId,
                CompanyName = $"Neg Stock Co {companyId}",
                CompanyCode = $"NSC{companyId}",
                StateCode = "24",
                IsActive = true
            });
            db.FinancialYears.Add(new FinancialYear
            {
                CompanyId = companyId,
                YearName = "2026-27",
                StartDate = new DateTime(2026, 4, 1, 0, 0, 0, DateTimeKind.Utc),
                EndDate = new DateTime(2027, 3, 31, 0, 0, 0, DateTimeKind.Utc),
                IsCurrent = true,
                IsClosed = false
            });
            db.Warehouses.Add(new Warehouse
            {
                CompanyId = companyId,
                WarehouseCode = "MAIN",
                WarehouseName = "Main Warehouse",
                IsActive = true
            });
            await db.SaveChangesAsync();

            await new AccountSeedService(db).SeedDefaultAccountsAsync(companyId);

            var partySvc = new PartyService(db);
            var prodSvc = new ProductService(db);
            var prodId = await prodSvc.CreateProductAsync(new ProductCreateDto
            {
                ProductCode = $"NS-{Guid.NewGuid().ToString("N")[..5]}",
                ProductName = $"Ghee Tin {Guid.NewGuid().ToString("N")[..4]}",
                PurchasePrice = 1800m,
                SalePrice = 2000m,
                GSTPercent = 5m,
                OpeningStock = 2m,
                IsStockItem = true
            }, companyId);
            var prod = await db.Products.FirstAsync(p => p.Id == prodId);

            var billNo = $"SNEG-{Guid.NewGuid().ToString("N")[..5]}";
            var custName = $"Bulk Mart {Guid.NewGuid().ToString("N")[..4]}";
            var csv = "Bill No,Bill Date,Customer,Product Name,Qty,Rate,GST %\n" +
                      $"{billNo},18/11/2026,{custName},{prod.ProductName},5,2000,5\n";

            var invoiceSvc = new InvoiceService(db, new DummySequenceService(), new DummyPeriodLockService(), new MockAuditService());
            var svc = new PurchaseBulkImportService(db, partySvc, prodSvc, invoiceSvc);

            var parsed = await svc.ParseAsync(companyId, Encoding.UTF8.GetBytes(csv), "sales_neg.csv", "text/csv", invoiceType: "Sales");
            Assert.Equal(1, parsed.TotalBills);

            var skipped = await svc.CommitAsync(companyId, "tester", new PurchaseBillBulkCommitRequestDto
            {
                AutoCreateMissingMasters = true,
                AllowNegativeStock = false,
                Bills = parsed.Bills
            }, invoiceType: "Sales");

            Assert.Equal(0, skipped.ImportedCount);
            Assert.Equal(1, skipped.SkippedCount);
            Assert.Contains(skipped.Errors, e => e.Contains("Insufficient stock", StringComparison.OrdinalIgnoreCase));

            await db.Entry(prod).ReloadAsync();
            Assert.Equal(2m, prod.CurrentStock);

            var committed = await svc.CommitAsync(companyId, "tester", new PurchaseBillBulkCommitRequestDto
            {
                AutoCreateMissingMasters = true,
                AllowNegativeStock = true,
                Bills = parsed.Bills
            }, invoiceType: "Sales");

            Assert.Empty(committed.Errors);
            Assert.Equal(1, committed.ImportedCount);
            Assert.Equal(0, committed.SkippedCount);

            await db.Entry(prod).ReloadAsync();
            Assert.Equal(-3m, prod.CurrentStock);
        }
    }
}
