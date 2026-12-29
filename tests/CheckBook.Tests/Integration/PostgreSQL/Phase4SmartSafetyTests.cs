using System;
using System.Collections.Generic;
using System.Linq;
using System.Security.Claims;
using System.Text.Json;
using System.Threading.Tasks;
using CheckBook.API.Controllers.Accounting;
using CheckBook.API.Controllers.Reports.Taxation;
using CheckBook.Application.Accounting.DTOs;
using CheckBook.Application.Inventory.DTOs;
using CheckBook.Application.Reports.Taxation.DTOs;
using CheckBook.Application.Sales.DTOs;
using CheckBook.Domain.AI;
using CheckBook.Domain.Accounting;
using CheckBook.Domain.Common;
using CheckBook.Domain.Inventory;
using CheckBook.Domain.Masters;
using CheckBook.Domain.Taxation;
using CheckBook.Infrastructure.Accounting.Services;
using CheckBook.Infrastructure.Masters.Services;
using CheckBook.Infrastructure.Persistence;
using CheckBook.Infrastructure.Reports.Taxation;
using CheckBook.Infrastructure.Sales.Services;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace CheckBook.Tests.Integration.PostgreSQL
{
    [Trait("Category", "Integration")]
    [Trait("Category", "PostgreSQL")]
    public class Phase4SmartSafetyTests : PostgreSQLIntegrationTestBase
    {
        private static async Task<(Company company, FinancialYear fy, Warehouse wh)> SeedCompanyAsync(ApplicationDbContext db, int companyId)
        {
            var company = new Company
            {
                Id = companyId,
                CompanyName = $"Phase4 Co {companyId}",
                CompanyCode = $"P4{companyId}",
                City = "Rajkot",
                PinCode = "360001",
                Address = "150ft Ring Road",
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

        private static ClaimsPrincipal BuildPrincipal(int companyId, string role = Roles.Admin)
        {
            var claims = new[]
            {
                new Claim(ClaimTypes.NameIdentifier, "1"),
                new Claim(ClaimTypes.Name, "phase4tester"),
                new Claim(ClaimTypes.Role, role),
                new Claim("CompanyId", companyId.ToString())
            };
            return new ClaimsPrincipal(new ClaimsIdentity(claims, "TestAuth"));
        }

        [Fact]
        public async Task ReconcileGstr2b_ClassifiesAllFourBuckets_WithFuzzyInvoiceNormalization()
        {
            var rnd = new Random(Guid.NewGuid().GetHashCode());
            int companyId = rnd.Next(100000, 999999);
            var ctx = CreateExecutionContext(companyId);
            using var db = GetDbContext(ctx);
            var (_, fy, _) = await SeedCompanyAsync(db, companyId);

            var partySvc = new PartyService(db);
            var supA = await partySvc.CreatePartyAsync(new PartyCreateDto
            {
                CompanyId = companyId,
                PartyName = "Supplier Alpha Pvt Ltd",
                PartyType = "Supplier",
                GSTIN = "24AABCA1111A1Z1",
                RegistrationType = RegistrationType.Regular,
                StateCode = "24"
            }, "tester");

            var supB = await partySvc.CreatePartyAsync(new PartyCreateDto
            {
                CompanyId = companyId,
                PartyName = "Supplier Beta Traders",
                PartyType = "Supplier",
                GSTIN = "24AABCB2222B1Z2",
                RegistrationType = RegistrationType.Regular,
                StateCode = "24"
            }, "tester");

            var prodSvc = new ProductService(db);
            int prodId = await prodSvc.CreateProductAsync(new ProductCreateDto
            {
                CompanyId = companyId,
                ProductCode = "OIL-5L",
                ProductName = "Groundnut Oil 5L",
                HSNCode = "1508",
                Unit = "PCS",
                PurchasePrice = 1000m,
                SalePrice = 1200m,
                GSTPercent = 5m,
                OpeningStock = 10m
            }, companyId);

            var invSvc = new InvoiceService(
                db,
                new PostgresFakeSequenceService(),
                new PostgresFakePeriodLockService(),
                new CheckBook.Tests.Unit.Services.MockAuditService());

            var periodDate = new DateTime(2026, 11, 10, 0, 0, 0, DateTimeKind.Utc);

            // 1. Matched (with fuzzy invoice number: Books "Supplier Inv: INV-01" vs 2B "INV/001")
            await invSvc.CreateInvoiceAsync(new InvoiceCreateDto
            {
                CompanyId = companyId,
                FinancialYearId = fy.Id,
                InvoiceType = "Purchase",
                InvoiceDate = periodDate,
                PartyId = supA.Id,
                PlaceOfSupply = "24-Gujarat",
                Remarks = "Credit | Supplier Inv: INV-01",
                Items = new List<InvoiceItemCreateDto>
                {
                    new() { ProductId = prodId, Quantity = 10m, Rate = 1000m, GSTPercent = 5m } // taxable 10000, tax 500
                }
            }, companyId, "tester");

            // 2. AmountMismatch (Books taxable 5000, tax 250 vs 2B taxable 4000, tax 200)
            await invSvc.CreateInvoiceAsync(new InvoiceCreateDto
            {
                CompanyId = companyId,
                FinancialYearId = fy.Id,
                InvoiceType = "Purchase",
                InvoiceDate = periodDate.AddDays(1),
                PartyId = supA.Id,
                PlaceOfSupply = "24-Gujarat",
                Remarks = "Credit | Supplier Inv: INV-02",
                Items = new List<InvoiceItemCreateDto>
                {
                    new() { ProductId = prodId, Quantity = 5m, Rate = 1000m, GSTPercent = 5m }
                }
            }, companyId, "tester");

            // 3. MissingIn2B (in Books for supB, absent from 2B JSON -> ITC at risk)
            await invSvc.CreateInvoiceAsync(new InvoiceCreateDto
            {
                CompanyId = companyId,
                FinancialYearId = fy.Id,
                InvoiceType = "Purchase",
                InvoiceDate = periodDate.AddDays(2),
                PartyId = supB.Id,
                PlaceOfSupply = "24-Gujarat",
                Remarks = "Credit | Supplier Inv: BETA-99",
                Items = new List<InvoiceItemCreateDto>
                {
                    new() { ProductId = prodId, Quantity = 4m, Rate = 1000m, GSTPercent = 5m } // taxable 4000, tax 200
                }
            }, companyId, "tester");

            var gstr2bPayload = """
            {
              "data": {
                "gstin": "24AAAAA0000A1Z5",
                "rtnprd": "112026",
                "docdata": {
                  "b2b": [
                    {
                      "ctin": "24AABCA1111A1Z1",
                      "trdnm": "Supplier Alpha Pvt Ltd",
                      "inv": [
                        {
                          "inum": "INV/001",
                          "dt": "10-11-2026",
                          "val": 10500.00,
                          "txval": 10000.00,
                          "igst": 0.00,
                          "cgst": 250.00,
                          "sgst": 250.00
                        },
                        {
                          "inum": "INV-002",
                          "dt": "11-11-2026",
                          "val": 4200.00,
                          "txval": 4000.00,
                          "igst": 0.00,
                          "cgst": 100.00,
                          "sgst": 100.00
                        }
                      ]
                    },
                    {
                      "ctin": "24AABCC3333C1Z3",
                      "trdnm": "Supplier Gamma Co",
                      "inv": [
                        {
                          "inum": "GAM-77",
                          "dt": "15-11-2026",
                          "val": 2100.00,
                          "txval": 2000.00,
                          "igst": 0.00,
                          "cgst": 50.00,
                          "sgst": 50.00
                        }
                      ]
                    }
                  ]
                }
              }
            }
            """;

            var gstSvc = new GstReportService(db);
            var controller = new GstReportController(gstSvc)
            {
                ControllerContext = new ControllerContext
                {
                    HttpContext = new DefaultHttpContext { User = BuildPrincipal(companyId) }
                }
            };

            var wrapperBody = JsonDocument.Parse(JsonSerializer.Serialize(new
            {
                year = 2026,
                month = 11,
                gstr2bJson = gstr2bPayload
            })).RootElement;

            var actionRes = await controller.ReconcileGstr2b(companyId, wrapperBody);
            var okRes = Assert.IsType<OkObjectResult>(actionRes.Result);
            var report = Assert.IsType<Gstr2bReconciliationDto>(okRes.Value);

            Assert.Equal(1, report.MatchedCount);
            Assert.Equal(1, report.AmountMismatchCount);
            Assert.Equal(1, report.MissingIn2BCount);
            Assert.Equal(1, report.MissingInBooksCount);
            Assert.Equal(4, report.Rows.Count);

            Assert.Contains(report.Rows, r => r.Status == "Matched" && r.InvoiceNo == "INV-01" && r.Gstr2bInvoiceNo == "INV/001");
            Assert.Contains(report.Rows, r => r.Status == "AmountMismatch" && r.TaxDifference == 50m);
            Assert.Contains(report.Rows, r => r.Status == "MissingIn2B" && r.InvoiceNo == "BETA-99");
            Assert.Contains(report.Rows, r => r.Status == "MissingInBooks" && r.InvoiceNo == "GAM-77");

            // At-risk ITC = 200 (MissingIn2B) + 50 (excess on AmountMismatch) = 250
            Assert.Equal(250m, report.AtRiskItc);
            Assert.Equal(950m, report.TotalBooksItc);
            Assert.Equal(800m, report.TotalGstr2bItc);
        }

        [Fact]
        public async Task ExportEWayBillJson_ReturnsValidNicPayloadAndFile()
        {
            var rnd = new Random(Guid.NewGuid().GetHashCode());
            int companyId = rnd.Next(100000, 999999);
            var ctx = CreateExecutionContext(companyId);
            using var db = GetDbContext(ctx);
            var (_, fy, _) = await SeedCompanyAsync(db, companyId);

            var partySvc = new PartyService(db);
            var cust = await partySvc.CreatePartyAsync(new PartyCreateDto
            {
                CompanyId = companyId,
                PartyName = "Mega Distributors",
                PartyType = "Customer",
                GSTIN = "24AABCM9999K1Z8",
                RegistrationType = RegistrationType.Regular,
                Address = "Gondal Road",
                City = "Rajkot",
                Pincode = "360002",
                StateCode = "24"
            }, "tester");

            var prodSvc = new ProductService(db);
            int prodId = await prodSvc.CreateProductAsync(new ProductCreateDto
            {
                CompanyId = companyId,
                ProductCode = "GHEE-15K",
                ProductName = "Cow Ghee 15Kg Tin",
                HSNCode = "0405",
                Unit = "TIN",
                PurchasePrice = 6000m,
                SalePrice = 7500m,
                GSTPercent = 12m,
                OpeningStock = 20m
            }, companyId);

            var invSvc = new InvoiceService(
                db,
                new PostgresFakeSequenceService(),
                new PostgresFakePeriodLockService(),
                new CheckBook.Tests.Unit.Services.MockAuditService());

            int invoiceId = await invSvc.CreateInvoiceAsync(new InvoiceCreateDto
            {
                CompanyId = companyId,
                FinancialYearId = fy.Id,
                InvoiceType = "Sales",
                InvoiceDate = new DateTime(2026, 11, 20, 0, 0, 0, DateTimeKind.Utc),
                PartyId = cust.Id,
                PlaceOfSupply = "24-Gujarat",
                Items = new List<InvoiceItemCreateDto>
                {
                    new() { ProductId = prodId, Quantity = 10m, Rate = 7500m, GSTPercent = 12m } // 75000 + 9000 = 84000
                }
            }, companyId, "tester");

            var gstSvc = new GstReportService(db);
            var controller = new GstReportController(gstSvc)
            {
                ControllerContext = new ControllerContext
                {
                    HttpContext = new DefaultHttpContext { User = BuildPrincipal(companyId) }
                }
            };

            var fileResult = Assert.IsType<FileContentResult>(await controller.ExportEWayBillJson(companyId, invoiceId));
            Assert.Equal("application/json", fileResult.ContentType);
            Assert.StartsWith("EWayBill_", fileResult.FileDownloadName);
            Assert.EndsWith(".json", fileResult.FileDownloadName);

            using var doc = JsonDocument.Parse(fileResult.FileContents);
            var root = doc.RootElement;
            Assert.Equal("1.0.0421", root.GetProperty("version").GetString());
            var bills = root.GetProperty("billLists");
            Assert.Equal(1, bills.GetArrayLength());

            var b = bills[0];
            Assert.Equal("O", b.GetProperty("supplyType").GetString());
            Assert.Equal(1, b.GetProperty("subSupplyType").GetInt32());
            Assert.Equal("INV", b.GetProperty("docType").GetString());
            Assert.Equal("20/11/2026", b.GetProperty("docDate").GetString());
            Assert.Equal("24AAAAA0000A1Z5", b.GetProperty("fromGstin").GetString());
            Assert.Equal("24AABCM9999K1Z8", b.GetProperty("toGstin").GetString());
            Assert.Equal(360001, b.GetProperty("fromPincode").GetInt32());
            Assert.Equal(360002, b.GetProperty("toPincode").GetInt32());
            Assert.Equal(24, b.GetProperty("fromStateCode").GetInt32());
            Assert.Equal(24, b.GetProperty("toStateCode").GetInt32());
            Assert.Equal(75000m, b.GetProperty("totalValue").GetDecimal());
            Assert.Equal(4500m, b.GetProperty("cgstValue").GetDecimal());
            Assert.Equal(4500m, b.GetProperty("sgstValue").GetDecimal());
            Assert.Equal(0m, b.GetProperty("igstValue").GetDecimal());
            Assert.Equal(84000m, b.GetProperty("totInvValue").GetDecimal());

            var items = b.GetProperty("itemList");
            Assert.Equal(1, items.GetArrayLength());
            Assert.Equal(405, items[0].GetProperty("hsnCode").GetInt32());
            Assert.Equal(10m, items[0].GetProperty("quantity").GetDecimal());
            Assert.Equal("TIN", items[0].GetProperty("qtyUnit").GetString());

            // Cross-tenant access must return ForbidResult
            var otherController = new GstReportController(gstSvc)
            {
                ControllerContext = new ControllerContext
                {
                    HttpContext = new DefaultHttpContext { User = BuildPrincipal(companyId + 1) }
                }
            };
            Assert.IsType<ForbidResult>(await otherController.ExportEWayBillJson(companyId, invoiceId));
        }

        [Fact]
        public async Task HealthCheck_DetectsNegativeStock_DuplicatePurchases_ExpiringBatches_AiDrafts_And_CreditOverruns()
        {
            var rnd = new Random(Guid.NewGuid().GetHashCode());
            int companyId = rnd.Next(100000, 999999);
            var ctx = CreateExecutionContext(companyId);
            using var db = GetDbContext(ctx);
            var (_, fy, wh) = await SeedCompanyAsync(db, companyId);

            var partySvc = new PartyService(db);
            var supplier = await partySvc.CreatePartyAsync(new PartyCreateDto
            {
                CompanyId = companyId,
                PartyName = "Khodiyar Oil Mill",
                PartyType = "Supplier",
                StateCode = "24"
            }, "tester");

            var customer = await partySvc.CreatePartyAsync(new PartyCreateDto
            {
                CompanyId = companyId,
                PartyName = "Overlimit Kirana",
                PartyType = "Customer",
                CreditLimit = 5000m,
                StateCode = "24"
            }, "tester");

            var prodSvc = new ProductService(db);
            int negProdId = await prodSvc.CreateProductAsync(new ProductCreateDto
            {
                CompanyId = companyId,
                ProductCode = "NEG-01",
                ProductName = "Short Stock Oil",
                HSNCode = "1508",
                Unit = "PCS",
                PurchasePrice = 100m,
                SalePrice = 120m,
                GSTPercent = 5m,
                OpeningStock = 1m
            }, companyId);

            int expProdId = await prodSvc.CreateProductAsync(new ProductCreateDto
            {
                CompanyId = companyId,
                ProductCode = "EXP-01",
                ProductName = "Expiring Batch Ghee",
                HSNCode = "0405",
                Unit = "PCS",
                PurchasePrice = 100m,
                SalePrice = 120m,
                GSTPercent = 5m,
                OpeningStock = 0m
            }, companyId);

            var asOf = new DateTime(2026, 12, 1, 0, 0, 0, DateTimeKind.Utc);

            // Unposted AI Draft
            db.AiDraftSuggestions.Add(new AiDraftSuggestion
            {
                CompanyId = companyId,
                SourceType = AiDraftSourceType.BankSms,
                TargetType = AiDraftTargetType.ReceiptVoucher,
                Status = AiDraftStatus.PendingReview,
                SourceHash = Guid.NewGuid().ToString("N"),
                Summary = "Pending Receipt Rs.2,000",
                ConfidenceScore = 0.90m,
                PayloadJson = "{}"
            });
            await db.SaveChangesAsync();

            var invSvc = new InvoiceService(
                db,
                new PostgresFakeSequenceService(),
                new PostgresFakePeriodLockService(),
                new CheckBook.Tests.Unit.Services.MockAuditService());

            // Two duplicate purchase bills (same supplier, same net amount within 2 days)
            // First purchase also creates an expiring batch within 30 days on expProdId
            await invSvc.CreateInvoiceAsync(new InvoiceCreateDto
            {
                CompanyId = companyId,
                FinancialYearId = fy.Id,
                InvoiceType = "Purchase",
                InvoiceDate = asOf.AddDays(-5),
                PartyId = supplier.Id,
                PlaceOfSupply = "24-Gujarat",
                Items = new List<InvoiceItemCreateDto>
                {
                    new()
                    {
                        ProductId = expProdId,
                        Quantity = 10m,
                        Rate = 100m,
                        GSTPercent = 5m,
                        BatchNo = "EXP-10D",
                        ExpiryDate = asOf.AddDays(10)
                    }
                }
            }, companyId, "tester");

            await invSvc.CreateInvoiceAsync(new InvoiceCreateDto
            {
                CompanyId = companyId,
                FinancialYearId = fy.Id,
                InvoiceType = "Purchase",
                InvoiceDate = asOf.AddDays(-3),
                PartyId = supplier.Id,
                PlaceOfSupply = "24-Gujarat",
                Items = new List<InvoiceItemCreateDto>
                {
                    new() { ProductId = expProdId, Quantity = 10m, Rate = 100m, GSTPercent = 5m }
                }
            }, companyId, "tester");

            // Force negative stock on negProdId
            var prodToNeg = await db.Products.FirstAsync(p => p.Id == negProdId);
            prodToNeg.CurrentStock = -4m;
            await db.SaveChangesAsync();

            // Credit Sales Invoice pushing customer balance (6300) above CreditLimit (5000)
            await invSvc.CreateInvoiceAsync(new InvoiceCreateDto
            {
                CompanyId = companyId,
                FinancialYearId = fy.Id,
                InvoiceType = "Sales",
                InvoiceDate = asOf.AddDays(-1),
                PartyId = customer.Id,
                PlaceOfSupply = "24-Gujarat",
                AllowNegativeStock = true,
                Items = new List<InvoiceItemCreateDto>
                {
                    new() { ProductId = negProdId, Quantity = 50m, Rate = 120m, GSTPercent = 5m } // 6000 + 300 = 6300 > 5000
                }
            }, companyId, "tester");

            var healthSvc = new AccountingHealthService(db);
            var controller = new HealthCheckController(healthSvc)
            {
                ControllerContext = new ControllerContext
                {
                    HttpContext = new DefaultHttpContext { User = BuildPrincipal(companyId) }
                }
            };

            var actionRes = await controller.GetHealthCheck(companyId, asOf);
            var okRes = Assert.IsType<OkObjectResult>(actionRes.Result);
            var report = Assert.IsType<AccountingHealthReportDto>(okRes.Value);

            Assert.Equal(5, report.Checks.Count);
            Assert.True(report.HealthScore < 100);
            Assert.True(report.TotalIssues >= 5);

            var dupCheck = report.Checks.First(c => c.Key == "duplicate_purchases");
            Assert.Equal("Critical", dupCheck.Severity);
            Assert.Equal(1, dupCheck.IssueCount);

            var negCheck = report.Checks.First(c => c.Key == "negative_stock");
            Assert.Equal("Critical", negCheck.Severity);
            Assert.Equal(1, negCheck.IssueCount);
            Assert.Contains(negCheck.Items, i => i.Label == "Short Stock Oil");

            var expCheck = report.Checks.First(c => c.Key == "expiring_batches");
            Assert.Equal("Warning", expCheck.Severity);
            Assert.Equal(1, expCheck.IssueCount);

            var draftCheck = report.Checks.First(c => c.Key == "unposted_ai_drafts");
            Assert.Equal("Warning", draftCheck.Severity);
            Assert.Equal(1, draftCheck.IssueCount);

            var creditCheck = report.Checks.First(c => c.Key == "credit_limit_overruns");
            Assert.Equal("Warning", creditCheck.Severity);
            Assert.Equal(1, creditCheck.IssueCount);
            Assert.Contains(creditCheck.Items, i => i.Label == "Overlimit Kirana");
        }
    }
}
