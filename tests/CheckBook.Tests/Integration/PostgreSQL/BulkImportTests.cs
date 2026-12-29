using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using CheckBook.Application.AI;
using CheckBook.Application.Masters.DTOs;
using CheckBook.Application.Sales.DTOs;
using CheckBook.Domain.Accounting;
using CheckBook.Domain.Inventory;
using CheckBook.Domain.Masters;
using CheckBook.Infrastructure.Accounting.Services;
using CheckBook.Infrastructure.Dashboard.Services;
using CheckBook.Infrastructure.Masters.Services;
using ClosedXML.Excel;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace CheckBook.Tests.Integration.PostgreSQL
{
    [Trait("Category", "Integration")]
    [Trait("Category", "PostgreSQL")]
    public class BulkImportTests : PostgreSQLIntegrationTestBase
    {
        private sealed class StubAiProvider : IAiModelProvider
        {
            public string ProviderName => "Stub";
            public Task<string?> GenerateJsonAsync(string systemPrompt, string userPrompt, CancellationToken ct = default) => Task.FromResult<string?>(null);
            public Task<string?> GenerateTextAsync(string systemPrompt, string userPrompt, CancellationToken ct = default) => Task.FromResult<string?>(null);
            public Task<string?> GenerateMultimodalJsonAsync(string systemPrompt, string userPrompt, byte[] mediaBytes, string mimeType, CancellationToken ct = default) => Task.FromResult<string?>(null);
        }

        [Fact]
        public async Task ParseCsv_And_Commit_Products_Flags_Duplicates_And_Saves_Valid_Rows()
        {
            int companyId = 9201;
            var ctx = CreateExecutionContext(companyId);
            using var db = GetDbContext(ctx);

            if (!await db.Companies.AnyAsync(c => c.Id == companyId))
            {
                db.Companies.Add(new Company { Id = companyId, CompanyName = "Import Co", CompanyCode = "IMP9201", IsActive = true });
                await db.SaveChangesAsync();
            }

            var existingCode = $"EX-{Guid.NewGuid().ToString("N")[..5]}";
            db.Products.Add(new Product
            {
                CompanyId = companyId,
                ProductCode = existingCode,
                ProductName = "Existing Oil 5L",
                Unit = "TIN",
                SalePrice = 900m,
                IsActive = true
            });
            await db.SaveChangesAsync();

            var newCode = $"NW-{Guid.NewGuid().ToString("N")[..5]}";
            var csv = $"Item,Code,HSN,GST,Purc Rate,Rate,Unit\n" +
                      $"Existing Oil 5L,{existingCode},1508,5,800,900,TIN\n" +
                      $"Groundnut Cake {newCode},{newCode},2306,5,1100,1250,BAG\n";

            var svc = new BulkImportService(
                db,
                new ProductService(db),
                new PartyService(db),
                new StubAiProvider());

            var parsed = await svc.ParseAsync(companyId, "Product", Encoding.UTF8.GetBytes(csv), "products.csv", "text/csv");
            Assert.Equal("Product", parsed.EntityType);
            Assert.Equal("CSV", parsed.SourceFormat);
            Assert.Equal(2, parsed.Rows.Count);
            Assert.True(parsed.Rows[0].IsDuplicate);
            Assert.False(parsed.Rows[1].IsDuplicate);
            Assert.Empty(parsed.Rows[1].ValidationErrors);

            var commit = await svc.CommitAsync(companyId, "tester", new BulkImportCommitRequestDto
            {
                EntityType = "Product",
                Rows = parsed.Rows.Where(r => !r.IsDuplicate).ToList()
            });

            Assert.Empty(commit.Errors);
            Assert.Equal(1, commit.ImportedCount);
            Assert.Equal(0, commit.SkippedCount);
            Assert.True(await db.Products.AnyAsync(p => p.CompanyId == companyId && p.ProductCode == newCode));
        }

        [Fact]
        public async Task ParseXlsx_And_Commit_Customers_Creates_Party_And_Linked_Account()
        {
            int companyId = 9202;
            var ctx = CreateExecutionContext(companyId);
            using var db = GetDbContext(ctx);

            if (!await db.Companies.AnyAsync(c => c.Id == companyId))
            {
                db.Companies.Add(new Company { Id = companyId, CompanyName = "Import Party Co", CompanyCode = "IMP9202", IsActive = true });
                await db.SaveChangesAsync();
            }

            byte[] xlsxBytes;
            using (var wb = new XLWorkbook())
            {
                var ws = wb.Worksheets.Add("Customers");
                ws.Cell(1, 1).Value = "Account Name";
                ws.Cell(1, 2).Value = "City Name";
                ws.Cell(1, 3).Value = "Mobile";
                ws.Cell(1, 4).Value = "GSTIN";
                ws.Cell(1, 5).Value = "CreditDays";
                ws.Cell(1, 6).Value = "Opening";

                ws.Cell(2, 1).Value = $"Kisan Agro {Guid.NewGuid().ToString("N")[..4]}";
                ws.Cell(2, 2).Value = "Rajkot";
                ws.Cell(2, 3).Value = "9876543210";
                ws.Cell(2, 4).Value = "24AABCK1234F1Z5";
                ws.Cell(2, 5).Value = 15;
                ws.Cell(2, 6).Value = 5000;

                using var ms = new MemoryStream();
                wb.SaveAs(ms);
                xlsxBytes = ms.ToArray();
            }

            var svc = new BulkImportService(
                db,
                new ProductService(db),
                new PartyService(db),
                new StubAiProvider());

            var parsed = await svc.ParseAsync(companyId, "Customer", xlsxBytes, "customers.xlsx", "");
            Assert.Equal("XLSX", parsed.SourceFormat);
            var row = Assert.Single(parsed.Rows);
            Assert.Equal("Rajkot", row.City);
            Assert.Equal("24", row.StateCode);
            Assert.Equal(15, row.CreditDays);
            Assert.Equal(5000m, row.OpeningBalance);

            var commit = await svc.CommitAsync(companyId, "tester", new BulkImportCommitRequestDto
            {
                EntityType = "Customer",
                Rows = parsed.Rows
            });

            Assert.Empty(commit.Errors);
            Assert.Equal(1, commit.ImportedCount);
            var party = await db.Parties.FirstOrDefaultAsync(p => p.CompanyId == companyId && p.PartyName == row.PartyName);
            Assert.NotNull(party);
            Assert.True(party!.AccountId > 0);
            Assert.Equal("Rajkot", party.City);
        }

        [Fact]
        public async Task ParseXlsx_StructuredExportStyle_AutoDetects_HeaderRow_And_Parses_DbCr_Balances()
        {
            int companyId = 9203;
            var ctx = CreateExecutionContext(companyId);
            using var db = GetDbContext(ctx);

            if (!await db.Companies.AnyAsync(c => c.Id == companyId))
            {
                db.Companies.Add(new Company { Id = companyId, CompanyName = "Structured Import Co", CompanyCode = "IMP9203", IsActive = true });
                await db.SaveChangesAsync();
            }

            byte[] xlsxBytes;
            using (var wb = new XLWorkbook())
            {
                var ws = wb.Worksheets.Add("Accounts");
                // 3 title/blank rows before Row 4 headers
                ws.Cell(1, 1).Value = "DEMO TRADERS - LEGACY EXPORT";
                ws.Cell(2, 1).Value = "Customer Outstanding List as on 01-12-2026";
                // Row 3 intentionally left blank

                // Row 4 headers
                ws.Cell(4, 1).Value = "ACCOUNT NAME";
                ws.Cell(4, 2).Value = "CITY";
                ws.Cell(4, 3).Value = "CUSTOMER NAME";
                ws.Cell(4, 4).Value = "MOBILE NO.";
                ws.Cell(4, 5).Value = "OPENING";

                // Row 5 & 6 data rows
                ws.Cell(5, 1).Value = "Shree Ganesh Traders";
                ws.Cell(5, 2).Value = "Rajkot";
                ws.Cell(5, 3).Value = "Rameshbhai Patel";
                ws.Cell(5, 4).Value = "9825011223";
                ws.Cell(5, 5).Value = "34,963.00 DB";

                ws.Cell(6, 1).Value = "Khodiyar Agro Agency";
                ws.Cell(6, 2).Value = "Gondal";
                ws.Cell(6, 3).Value = "Sureshbhai";
                ws.Cell(6, 4).Value = "9825044556";
                ws.Cell(6, 5).Value = "2.00 CR";

                using var ms = new MemoryStream();
                wb.SaveAs(ms);
                xlsxBytes = ms.ToArray();
            }

            var svc = new BulkImportService(
                db,
                new ProductService(db),
                new PartyService(db),
                new StubAiProvider());

            var parsed = await svc.ParseAsync(companyId, "Customer", xlsxBytes, "legacy_customers.xlsx", "");
            Assert.Equal("XLSX", parsed.SourceFormat);
            Assert.Equal(2, parsed.Rows.Count);

            // Account Name must win over Customer Name, and DB/CR balances must be signed properly
            Assert.Equal(5, parsed.Rows[0].RowNumber);
            Assert.Equal("Shree Ganesh Traders", parsed.Rows[0].PartyName);
            Assert.Equal("Rajkot", parsed.Rows[0].City);
            Assert.Equal("9825011223", parsed.Rows[0].MobileNo);
            Assert.Equal(34963.00m, parsed.Rows[0].OpeningBalance);

            Assert.Equal(6, parsed.Rows[1].RowNumber);
            Assert.Equal("Khodiyar Agro Agency", parsed.Rows[1].PartyName);
            Assert.Equal("Gondal", parsed.Rows[1].City);
            Assert.Equal("9825044556", parsed.Rows[1].MobileNo);
            Assert.Equal(-2.00m, parsed.Rows[1].OpeningBalance);
        }

        [Fact]
        public async Task CreateParty_WithOpeningBalance_Posts_Balanced_OpeningJournal_And_Updates_Dashboard()
        {
            int companyId = 9204;
            var ctx = CreateExecutionContext(companyId);
            using var db = GetDbContext(ctx);

            if (!await db.Companies.AnyAsync(c => c.Id == companyId))
            {
                db.Companies.Add(new Company { Id = companyId, CompanyName = "Opening Bal Co", CompanyCode = "IMP9204", IsActive = true });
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

            var partySvc = new PartyService(db);
            var cust = await partySvc.CreatePartyAsync(new PartyCreateDto
            {
                CompanyId = companyId,
                PartyName = $"OB Customer {Guid.NewGuid().ToString("N")[..4]}",
                PartyType = "Customer",
                OpeningBalance = 12500m
            }, "tester");

            var supp = await partySvc.CreatePartyAsync(new PartyCreateDto
            {
                CompanyId = companyId,
                PartyName = $"OB Supplier {Guid.NewGuid().ToString("N")[..4]}",
                PartyType = "Supplier",
                OpeningBalance = 4300m
            }, "tester");

            var custJournal = await db.Journals
                .Include(j => j.Lines)
                .FirstOrDefaultAsync(j => j.CompanyId == companyId && j.VoucherNo == $"OB-PTY-{cust.Id}");
            Assert.NotNull(custJournal);
            Assert.Equal("Opening", custJournal!.VoucherType);
            Assert.Equal(JournalStatus.Posted, custJournal.Status);
            Assert.Equal(12500m, custJournal.Lines!.Sum(l => l.Debit));
            Assert.Equal(12500m, custJournal.Lines!.Sum(l => l.Credit));

            var dashSvc = new DashboardService(db, new OutstandingService(db));
            var init = await dashSvc.GetDashboardInitAsync(companyId, new DateTime(2026, 12, 1, 0, 0, 0, DateTimeKind.Utc));
            Assert.True(init.Kpis.Receivable >= 12500m);
            Assert.True(init.Kpis.Payable >= 4300m);
        }

        [Fact]
        public async Task ParseXls_StructuredProductExport_Imports_Rates_OpeningStock_And_FifoLayer()
        {
            int companyId = 9205;
            var ctx = CreateExecutionContext(companyId);
            using var db = GetDbContext(ctx);

            if (!await db.Companies.AnyAsync(c => c.Id == companyId))
            {
                db.Companies.Add(new Company { Id = companyId, CompanyName = "Structured Prod Co", CompanyCode = "IMP9205", IsActive = true });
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
            }

            if (!await db.Warehouses.AnyAsync(w => w.CompanyId == companyId && w.IsActive))
            {
                db.Warehouses.Add(new Warehouse
                {
                    CompanyId = companyId,
                    WarehouseCode = "MAIN",
                    WarehouseName = "Main Godown",
                    IsActive = true
                });
            }
            await db.SaveChangesAsync();

            byte[] xlsBytes;
            using (var wb = new XLWorkbook())
            {
                var ws = wb.Worksheets.Add("Products");
                ws.Cell(1, 1).Value = "DEMO TRADERS - STOCK LIST";
                ws.Cell(2, 1).Value = "Sr";
                ws.Cell(2, 2).Value = "Product Name";
                ws.Cell(2, 3).Value = "Op. Qty";
                ws.Cell(2, 4).Value = "Purch. Rate";
                ws.Cell(2, 5).Value = "Sales Rate";

                ws.Cell(3, 1).Value = 1;
                ws.Cell(3, 2).Value = $"Refined Groundnut Oil {Guid.NewGuid().ToString("N")[..4]}";
                ws.Cell(3, 3).Value = 25;
                ws.Cell(3, 4).Value = 2100.50;
                ws.Cell(3, 5).Value = 2350.00;

                using var ms = new MemoryStream();
                wb.SaveAs(ms);
                xlsBytes = ms.ToArray();
            }

            var svc = new BulkImportService(
                db,
                new ProductService(db),
                new PartyService(db),
                new StubAiProvider());

            var parsed = await svc.ParseAsync(companyId, "Product", xlsBytes, "products.xls", "");
            Assert.Equal("XLS", parsed.SourceFormat);
            var row = Assert.Single(parsed.Rows);
            Assert.Equal(25m, row.OpeningStock);
            Assert.Equal(2100.50m, row.PurchasePrice);
            Assert.Equal(2350.00m, row.SalePrice);

            var commit = await svc.CommitAsync(companyId, "tester", new BulkImportCommitRequestDto
            {
                EntityType = "Product",
                Rows = parsed.Rows
            });

            Assert.Empty(commit.Errors);
            Assert.Equal(1, commit.ImportedCount);
            var prod = await db.Products.FirstOrDefaultAsync(p => p.CompanyId == companyId && p.ProductName == row.ProductName);
            Assert.NotNull(prod);
            Assert.Equal(25m, prod!.CurrentStock);

            var layer = await db.InventoryLayers.FirstOrDefaultAsync(l => l.CompanyId == companyId && l.ProductId == prod.Id);
            Assert.NotNull(layer);
            Assert.Equal(25m, layer!.OriginalQty);
            Assert.Equal(25m, layer.RemainingQty);
            Assert.Equal(2100.50m, layer.CostPrice);
        }
    }
}
