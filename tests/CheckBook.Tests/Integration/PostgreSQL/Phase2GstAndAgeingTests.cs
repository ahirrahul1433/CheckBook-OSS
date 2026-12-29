using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;
using CheckBook.Application.Inventory.DTOs;
using CheckBook.Application.Sales.DTOs;
using CheckBook.Domain.Accounting;
using CheckBook.Domain.Inventory;
using CheckBook.Domain.Masters;
using CheckBook.Domain.Taxation;
using CheckBook.Infrastructure.Accounting.Services;
using CheckBook.Infrastructure.Masters.Services;
using CheckBook.Infrastructure.Persistence;
using CheckBook.Infrastructure.Reports.Taxation;
using CheckBook.Infrastructure.Sales.Services;
using ClosedXML.Excel;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace CheckBook.Tests.Integration.PostgreSQL
{
    [Trait("Category", "Integration")]
    [Trait("Category", "PostgreSQL")]
    public class Phase2GstAndAgeingTests : PostgreSQLIntegrationTestBase
    {
        private static async Task<(Company company, FinancialYear fy, Warehouse wh)> SeedCompanyAsync(ApplicationDbContext db, int companyId)
        {
            var company = new Company
            {
                Id = companyId,
                CompanyName = $"Phase2 Co {companyId}",
                CompanyCode = $"P2{companyId}",
                GSTNo = "24AAAAA0000A1Z5",
                StateCode = "24",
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

            var wh = new Warehouse
            {
                CompanyId = companyId,
                WarehouseCode = "MAIN",
                WarehouseName = "Main Warehouse",
                IsActive = true
            };
            db.Warehouses.Add(wh);

            var accounts = new[]
            {
                new Account { CompanyId = companyId, AccountCode = "INC001", AccountName = "Sales", AccountGroup = "Direct Incomes", IsSystem = true, IsActive = true },
                new Account { CompanyId = companyId, AccountCode = "INC002", AccountName = "Sales Return", AccountGroup = "Direct Incomes", IsSystem = true, IsActive = true },
                new Account { CompanyId = companyId, AccountCode = "EXP001", AccountName = "Purchase", AccountGroup = "Direct Expenses", IsSystem = true, IsActive = true },
                new Account { CompanyId = companyId, AccountCode = "EXP002", AccountName = "Purchase Return", AccountGroup = "Direct Expenses", IsSystem = true, IsActive = true },
                new Account { CompanyId = companyId, AccountCode = "AST003", AccountName = "Inventory", AccountGroup = "Current Assets", IsSystem = true, IsActive = true },
                new Account { CompanyId = companyId, AccountCode = "EXP006", AccountName = "COGS", AccountGroup = "Direct Expenses", IsSystem = true, IsActive = true },
                new Account { CompanyId = companyId, AccountCode = "AST007", AccountName = "Input CGST", AccountGroup = "Duties & Taxes", IsSystem = true, IsActive = true },
                new Account { CompanyId = companyId, AccountCode = "AST008", AccountName = "Input SGST", AccountGroup = "Duties & Taxes", IsSystem = true, IsActive = true },
                new Account { CompanyId = companyId, AccountCode = "AST009", AccountName = "Input IGST", AccountGroup = "Duties & Taxes", IsSystem = true, IsActive = true },
                new Account { CompanyId = companyId, AccountCode = "LIA005", AccountName = "Output CGST", AccountGroup = "Duties & Taxes", IsSystem = true, IsActive = true },
                new Account { CompanyId = companyId, AccountCode = "LIA006", AccountName = "Output SGST", AccountGroup = "Duties & Taxes", IsSystem = true, IsActive = true },
                new Account { CompanyId = companyId, AccountCode = "LIA007", AccountName = "Output IGST", AccountGroup = "Duties & Taxes", IsSystem = true, IsActive = true },
                new Account { CompanyId = companyId, AccountCode = "INC003", AccountName = "Round Off", AccountGroup = "Indirect Expenses", IsSystem = true, IsActive = true },
            };
            db.Accounts.AddRange(accounts);
            await db.SaveChangesAsync();

            return (company, fy, wh);
        }

        [Fact]
        public async Task ExportGstr1Json_And_ExportGstExcel_ProduceValidGstnPayloadAndSixSheets()
        {
            var rnd = new Random(Guid.NewGuid().GetHashCode());
            int companyId = rnd.Next(100000, 999999);
            var ctx = CreateExecutionContext(companyId);
            using var db = GetDbContext(ctx);
            var (_, fy, _) = await SeedCompanyAsync(db, companyId);

            var partySvc = new PartyService(db);
            var regCust = await partySvc.CreatePartyAsync(new PartyCreateDto
            {
                CompanyId = companyId,
                PartyName = "Shree Registered Stores",
                PartyType = "Customer",
                GSTIN = "24AABCS5678G1Z9",
                RegistrationType = RegistrationType.Regular,
                StateCode = "24",
                Area = "West Zone"
            }, "tester");

            var unregCust = await partySvc.CreatePartyAsync(new PartyCreateDto
            {
                CompanyId = companyId,
                PartyName = "Walk-In Retail",
                PartyType = "Customer",
                GSTIN = "",
                RegistrationType = RegistrationType.Unregistered,
                StateCode = "24",
                Area = "East Zone"
            }, "tester");

            var prodSvc = new ProductService(db);
            int prodId = await prodSvc.CreateProductAsync(new ProductCreateDto
            {
                CompanyId = companyId,
                ProductCode = "GHEE-1L",
                ProductName = "Pure Cow Ghee 1L",
                HSNCode = "0405",
                Unit = "PCS",
                PurchasePrice = 400m,
                SalePrice = 500m,
                GSTPercent = 12m,
                OpeningStock = 50m
            }, companyId);

            var invSvc = new InvoiceService(
                db,
                new PostgresFakeSequenceService(),
                new PostgresFakePeriodLockService(),
                new CheckBook.Tests.Unit.Services.MockAuditService());

            var periodDate = new DateTime(2026, 11, 15, 0, 0, 0, DateTimeKind.Utc);
            int b2bInvoiceId = await invSvc.CreateInvoiceAsync(new InvoiceCreateDto
            {
                CompanyId = companyId,
                FinancialYearId = fy.Id,
                InvoiceType = "Sales",
                InvoiceDate = periodDate,
                PartyId = regCust.Id,
                PlaceOfSupply = "24-Gujarat",
                Items = new List<InvoiceItemCreateDto>
                {
                    new() { ProductId = prodId, Quantity = 10m, Rate = 500m, GSTPercent = 12m }
                }
            }, companyId, "tester");

            await invSvc.CreateInvoiceAsync(new InvoiceCreateDto
            {
                CompanyId = companyId,
                FinancialYearId = fy.Id,
                InvoiceType = "Sales",
                InvoiceDate = periodDate.AddDays(1),
                PartyId = unregCust.Id,
                PlaceOfSupply = "24-Gujarat",
                Items = new List<InvoiceItemCreateDto>
                {
                    new() { ProductId = prodId, Quantity = 4m, Rate = 500m, GSTPercent = 12m }
                }
            }, companyId, "tester");

            var b2bEntity = await db.Invoices.Include(i => i.Items).FirstAsync(i => i.Id == b2bInvoiceId);
            int b2bItemId = b2bEntity.Items!.First().Id;

            await invSvc.CreateInvoiceAsync(new InvoiceCreateDto
            {
                CompanyId = companyId,
                FinancialYearId = fy.Id,
                InvoiceType = "SalesReturn",
                InvoiceDate = periodDate.AddDays(2),
                PartyId = regCust.Id,
                PlaceOfSupply = "24-Gujarat",
                OriginalInvoiceId = b2bInvoiceId,
                NoteReason = "Damaged seal",
                Items = new List<InvoiceItemCreateDto>
                {
                    new()
                    {
                        ProductId = prodId,
                        Quantity = 2m,
                        Rate = 500m,
                        GSTPercent = 12m,
                        OriginalInvoiceItemId = b2bItemId
                    }
                }
            }, companyId, "tester");

            var gstSvc = new GstReportService(db);

            // 1. Validate GSTR-1 JSON export
            var jsonFile = await gstSvc.ExportGstr1JsonAsync(companyId, 2026, 11);
            Assert.Equal("application/json", jsonFile.ContentType);
            Assert.Equal("GSTR1_24AAAAA0000A1Z5_112026.json", jsonFile.FileName);
            Assert.NotEmpty(jsonFile.Content);

            using var doc = JsonDocument.Parse(jsonFile.Content);
            var root = doc.RootElement;
            Assert.Equal("24AAAAA0000A1Z5", root.GetProperty("gstin").GetString());
            Assert.Equal("112026", root.GetProperty("fp").GetString());
            Assert.Equal(7840m, root.GetProperty("gt").GetDecimal());

            var b2bArr = root.GetProperty("b2b");
            Assert.Equal(1, b2bArr.GetArrayLength());
            Assert.Equal("24AABCS5678G1Z9", b2bArr[0].GetProperty("ctin").GetString());
            Assert.Equal("24", b2bArr[0].GetProperty("inv")[0].GetProperty("pos").GetString());

            var b2csArr = root.GetProperty("b2cs");
            Assert.Equal(1, b2csArr.GetArrayLength());
            Assert.Equal("INTRA", b2csArr[0].GetProperty("sply_ty").GetString());
            Assert.Equal(2000m, b2csArr[0].GetProperty("txval").GetDecimal());

            var cdnrArr = root.GetProperty("cdnr");
            Assert.Equal(1, cdnrArr.GetArrayLength());
            Assert.Equal("C", cdnrArr[0].GetProperty("nt")[0].GetProperty("ntty").GetString());

            var hsnData = root.GetProperty("hsn").GetProperty("data");
            Assert.Equal(1, hsnData.GetArrayLength());
            Assert.Equal("0405", hsnData[0].GetProperty("hsn_sc").GetString());
            Assert.Equal(14m, hsnData[0].GetProperty("qty").GetDecimal());

            // 2. Validate Multi-Sheet CA-Ready Excel export
            var xlsxFile = await gstSvc.ExportGstExcelAsync(companyId, 2026, 11);
            Assert.Equal("application/vnd.openxmlformats-officedocument.spreadsheetml.sheet", xlsxFile.ContentType);
            Assert.Equal("GST_Return_11_2026.xlsx", xlsxFile.FileName);
            Assert.NotEmpty(xlsxFile.Content);

            using var ms = new MemoryStream(xlsxFile.Content);
            using var wb = new XLWorkbook(ms);
            Assert.Equal(6, wb.Worksheets.Count);
            Assert.True(wb.Worksheets.Contains("Summary"));
            Assert.True(wb.Worksheets.Contains("B2B"));
            Assert.True(wb.Worksheets.Contains("B2C"));
            Assert.True(wb.Worksheets.Contains("CDNR"));
            Assert.True(wb.Worksheets.Contains("HSN Summary"));
            Assert.True(wb.Worksheets.Contains("GSTR-3B"));

            Assert.Equal("Shree Registered Stores", wb.Worksheet("B2B").Cell(2, 1).GetString());
            Assert.Equal("0405", wb.Worksheet("HSN Summary").Cell(2, 1).GetString());
        }

        [Fact]
        public async Task GetOutstandingAgeing_BucketsBillsIntoFourAgeBracketsAndFiltersByArea()
        {
            var rnd = new Random(Guid.NewGuid().GetHashCode());
            int companyId = rnd.Next(100000, 999999);
            var ctx = CreateExecutionContext(companyId);
            using var db = GetDbContext(ctx);
            var (_, fy, _) = await SeedCompanyAsync(db, companyId);

            var partySvc = new PartyService(db);
            var westParty = await partySvc.CreatePartyAsync(new PartyCreateDto
            {
                CompanyId = companyId,
                PartyName = "West Kirana Mart",
                PartyType = "Customer",
                Area = "West Zone",
                MobileNo = "9876543210",
                StateCode = "24"
            }, "tester");

            var eastParty = await partySvc.CreatePartyAsync(new PartyCreateDto
            {
                CompanyId = companyId,
                PartyName = "East Super Bazaar",
                PartyType = "Customer",
                Area = "East Zone",
                MobileNo = "9123456789",
                StateCode = "24"
            }, "tester");

            var prodSvc = new ProductService(db);
            int prodId = await prodSvc.CreateProductAsync(new ProductCreateDto
            {
                CompanyId = companyId,
                ProductCode = "TEA-500",
                ProductName = "Assam Tea 500g",
                Unit = "PCS",
                PurchasePrice = 80m,
                SalePrice = 100m,
                GSTPercent = 0m,
                OpeningStock = 100m
            }, companyId);

            var invSvc = new InvoiceService(
                db,
                new PostgresFakeSequenceService(),
                new PostgresFakePeriodLockService(),
                new CheckBook.Tests.Unit.Services.MockAuditService());

            var asOf = new DateTime(2026, 12, 3, 0, 0, 0, DateTimeKind.Utc);

            // 4 bills across the 4 ageing buckets for West Zone party
            await invSvc.CreateInvoiceAsync(new InvoiceCreateDto
            {
                CompanyId = companyId,
                FinancialYearId = fy.Id,
                InvoiceType = "Sales",
                InvoiceDate = asOf.AddDays(-10),
                PartyId = westParty.Id,
                Items = new List<InvoiceItemCreateDto> { new() { ProductId = prodId, Quantity = 1m, Rate = 100m, GSTPercent = 0m } }
            }, companyId, "tester");

            await invSvc.CreateInvoiceAsync(new InvoiceCreateDto
            {
                CompanyId = companyId,
                FinancialYearId = fy.Id,
                InvoiceType = "Sales",
                InvoiceDate = asOf.AddDays(-45),
                PartyId = westParty.Id,
                Items = new List<InvoiceItemCreateDto> { new() { ProductId = prodId, Quantity = 2m, Rate = 100m, GSTPercent = 0m } }
            }, companyId, "tester");

            await invSvc.CreateInvoiceAsync(new InvoiceCreateDto
            {
                CompanyId = companyId,
                FinancialYearId = fy.Id,
                InvoiceType = "Sales",
                InvoiceDate = asOf.AddDays(-75),
                PartyId = westParty.Id,
                Items = new List<InvoiceItemCreateDto> { new() { ProductId = prodId, Quantity = 3m, Rate = 100m, GSTPercent = 0m } }
            }, companyId, "tester");

            await invSvc.CreateInvoiceAsync(new InvoiceCreateDto
            {
                CompanyId = companyId,
                FinancialYearId = fy.Id,
                InvoiceType = "Sales",
                InvoiceDate = asOf.AddDays(-110),
                PartyId = westParty.Id,
                Items = new List<InvoiceItemCreateDto> { new() { ProductId = prodId, Quantity = 4m, Rate = 100m, GSTPercent = 0m } }
            }, companyId, "tester");

            // 1 bill for East Zone party
            await invSvc.CreateInvoiceAsync(new InvoiceCreateDto
            {
                CompanyId = companyId,
                FinancialYearId = fy.Id,
                InvoiceType = "Sales",
                InvoiceDate = asOf.AddDays(-5),
                PartyId = eastParty.Id,
                Items = new List<InvoiceItemCreateDto> { new() { ProductId = prodId, Quantity = 5m, Rate = 100m, GSTPercent = 0m } }
            }, companyId, "tester");

            var outstandingSvc = new OutstandingService(db);

            // All areas
            var fullReport = await outstandingSvc.GetOutstandingAgeingAsync(companyId, "Customer", asOf, area: null);
            Assert.Contains("West Zone", fullReport.AvailableAreas);
            Assert.Contains("East Zone", fullReport.AvailableAreas);
            Assert.Equal(2, fullReport.Parties.Count);
            Assert.Equal(600m, fullReport.Total0To30);  // 100 (West) + 500 (East)
            Assert.Equal(200m, fullReport.Total31To60);
            Assert.Equal(300m, fullReport.Total61To90);
            Assert.Equal(400m, fullReport.Total90Plus);
            Assert.Equal(1500m, fullReport.TotalOutstanding);

            // Area filter
            var westOnly = await outstandingSvc.GetOutstandingAgeingAsync(companyId, "Customer", asOf, area: "West Zone");
            Assert.Single(westOnly.Parties);
            var w = westOnly.Parties[0];
            Assert.Equal("West Kirana Mart", w.PartyName);
            Assert.Equal(100m, w.Bucket0To30);
            Assert.Equal(200m, w.Bucket31To60);
            Assert.Equal(300m, w.Bucket61To90);
            Assert.Equal(400m, w.Bucket90Plus);
            Assert.Equal(1000m, w.TotalOutstanding);
            Assert.Equal(110, w.OldestBillDays);
            Assert.Equal(4, w.Bills.Count);
            Assert.Contains(w.Bills, b => b.Bucket == "0-30" && b.AgeDays == 10);
            Assert.Contains(w.Bills, b => b.Bucket == "31-60" && b.AgeDays == 45);
            Assert.Contains(w.Bills, b => b.Bucket == "61-90" && b.AgeDays == 75);
            Assert.Contains(w.Bills, b => b.Bucket == "90+" && b.AgeDays == 110);
        }
    }
}
