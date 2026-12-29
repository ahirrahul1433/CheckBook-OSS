using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Claims;
using System.Text;
using System.Threading.Tasks;
using CheckBook.API.Controllers.Common;
using CheckBook.API.Controllers.Sales;
using CheckBook.Application.Common.DTOs;
using CheckBook.Application.Inventory.DTOs;
using CheckBook.Application.Sales.DTOs;
using CheckBook.Domain.Accounting;
using CheckBook.Domain.Common;
using CheckBook.Domain.Inventory;
using CheckBook.Domain.Masters;
using CheckBook.Domain.Taxation;
using CheckBook.Infrastructure.Common.Services;
using CheckBook.Infrastructure.Masters.Services;
using CheckBook.Infrastructure.Persistence;
using CheckBook.Infrastructure.Persistence.Services;
using CheckBook.Infrastructure.Sales.Services;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace CheckBook.Tests.Integration.PostgreSQL
{
    [Trait("Category", "Integration")]
    [Trait("Category", "PostgreSQL")]
    public class Phase7FmcgBillingPowerTests : PostgreSQLIntegrationTestBase
    {
        private static async Task<(Company company, FinancialYear fy, Warehouse wh)> SeedCompanyAsync(
            ApplicationDbContext db,
            int companyId)
        {
            var company = new Company
            {
                Id = companyId,
                CompanyName = $"Phase7 Co {companyId}",
                CompanyCode = $"P7{companyId}",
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

        private async Task<int> AllocateUniqueCompanyIdAsync()
        {
            var probeCtx = CreateExecutionContext(1);
            using var probeDb = GetDbContext(probeCtx);
            int candidate = new Random(Guid.NewGuid().GetHashCode()).Next(1000000, 9000000);
            while (await probeDb.Companies.IgnoreQueryFilters().AnyAsync(c => c.Id == candidate))
            {
                candidate++;
            }
            return candidate;
        }

        private static ClaimsPrincipal BuildPrincipal(int companyId, string role = Roles.Admin)
        {
            var claims = new[]
            {
                new Claim(ClaimTypes.NameIdentifier, "1"),
                new Claim(ClaimTypes.Name, "phase7tester"),
                new Claim(ClaimTypes.Role, role),
                new Claim("CompanyId", companyId.ToString())
            };
            return new ClaimsPrincipal(new ClaimsIdentity(claims, "TestAuth"));
        }

        [Fact]
        public async Task TaxInclusive_SalesInvoice_ReverseCalculatesGst_WithZeroDrift_AndBalancedJournal()
        {
            int companyId = await AllocateUniqueCompanyIdAsync();
            var ctx = CreateExecutionContext(companyId);
            using var db = GetDbContext(ctx);
            var (_, fy, _) = await SeedCompanyAsync(db, companyId);

            var partySvc = new PartyService(db);
            var cust = await partySvc.CreatePartyAsync(new PartyCreateDto
            {
                CompanyId = companyId,
                PartyName = "MRP Retail Store",
                PartyType = "Customer",
                RegistrationType = RegistrationType.Unregistered,
                StateCode = "24"
            }, "tester");

            var prodSvc = new ProductService(db);
            int prodId = await prodSvc.CreateProductAsync(new ProductCreateDto
            {
                CompanyId = companyId,
                ProductCode = "BIS-100",
                ProductName = "Biscuit Pack MRP 100",
                HSNCode = "1905",
                Unit = "PCS",
                PurchasePrice = 70m,
                SalePrice = 100m,
                GSTPercent = 18m,
                IsStockItem = true
            }, companyId);

            var invSvc = new InvoiceService(db, new SequenceService(db), new PeriodLockService(db), new CheckBook.Infrastructure.Audit.AuditService(db));

            // Purchase 10 units @ 70
            await invSvc.CreateInvoiceAsync(new InvoiceCreateDto
            {
                FinancialYearId = fy.Id,
                InvoiceType = "Purchase",
                InvoiceDate = new DateTime(2026, 5, 1, 0, 0, 0, DateTimeKind.Utc),
                PartyId = cust.Id,
                Items =
                [
                    new InvoiceItemCreateDto { ProductId = prodId, Quantity = 10, Rate = 70m, GSTPercent = 18m, Amount = 826m }
                ]
            }, companyId, "tester");

            // Tax-inclusive sale of 1 unit at MRP 100 (18% GST) -> Taxable = 84.75, CGST = 7.63, SGST = 7.62 (sum = 100.00 exactly)
            int saleId = await invSvc.CreateInvoiceAsync(new InvoiceCreateDto
            {
                FinancialYearId = fy.Id,
                InvoiceType = "Sales",
                InvoiceDate = new DateTime(2026, 5, 2, 0, 0, 0, DateTimeKind.Utc),
                PartyId = cust.Id,
                IsTaxInclusive = true,
                Items =
                [
                    new InvoiceItemCreateDto { ProductId = prodId, Quantity = 1, Rate = 100m, GSTPercent = 18m, Amount = 100m }
                ]
            }, companyId, "tester", canOverridePrice: true);

            var sale = await db.Invoices
                .Include(i => i.Items!)
                .Include(i => i.Journal!).ThenInclude(j => j.Lines)
                .FirstAsync(i => i.Id == saleId);

            Assert.True(sale.IsTaxInclusive);
            var item = Assert.Single(sale.Items!);
            Assert.Equal(84.74m, item.TaxableAmount);
            Assert.Equal(7.63m, item.CGSTAmount);
            Assert.Equal(7.63m, item.SGSTAmount);
            Assert.Equal(0m, item.IGSTAmount);
            Assert.Equal(100.00m, item.TaxableAmount + item.CGSTAmount + item.SGSTAmount + item.IGSTAmount);
            Assert.Equal(100.00m, sale.NetAmount);

            var lines = sale.Journal!.Lines!;
            Assert.Equal(lines.Sum(l => l.Debit), lines.Sum(l => l.Credit));
        }

        [Fact]
        public async Task BillSundry_FreightAndPacking_UpdatesNetAmount_And_BalancesDoubleEntryJournal()
        {
            int companyId = await AllocateUniqueCompanyIdAsync();
            var ctx = CreateExecutionContext(companyId);
            using var db = GetDbContext(ctx);
            var (_, fy, _) = await SeedCompanyAsync(db, companyId);

            var partySvc = new PartyService(db);
            var cust = await partySvc.CreatePartyAsync(new PartyCreateDto
            {
                CompanyId = companyId,
                PartyName = "Sundry Distributor",
                PartyType = "Customer",
                RegistrationType = RegistrationType.Regular,
                GSTIN = "24AABCU9603R1ZM",
                StateCode = "24"
            }, "tester");

            var prodSvc = new ProductService(db);
            int prodId = await prodSvc.CreateProductAsync(new ProductCreateDto
            {
                CompanyId = companyId,
                ProductCode = "TEA-1KG",
                ProductName = "Masala Tea 1kg",
                HSNCode = "0902",
                Unit = "PCS",
                PurchasePrice = 300m,
                SalePrice = 500m,
                GSTPercent = 5m,
                IsStockItem = true
            }, companyId);

            var invSvc = new InvoiceService(db, new SequenceService(db), new PeriodLockService(db), new CheckBook.Infrastructure.Audit.AuditService(db));
            await invSvc.CreateInvoiceAsync(new InvoiceCreateDto
            {
                FinancialYearId = fy.Id,
                InvoiceType = "Purchase",
                InvoiceDate = new DateTime(2026, 5, 1, 0, 0, 0, DateTimeKind.Utc),
                PartyId = cust.Id,
                Items =
                [
                    new InvoiceItemCreateDto { ProductId = prodId, Quantity = 10, Rate = 300m, GSTPercent = 5m, Amount = 3150m }
                ]
            }, companyId, "tester");

            // Sale: 2 * 500 = 1000 + 50 GST = 1050 + Freight 150 + Packing 50 = 1250
            int saleId = await invSvc.CreateInvoiceAsync(new InvoiceCreateDto
            {
                FinancialYearId = fy.Id,
                InvoiceType = "Sales",
                InvoiceDate = new DateTime(2026, 5, 3, 0, 0, 0, DateTimeKind.Utc),
                PartyId = cust.Id,
                Items =
                [
                    new InvoiceItemCreateDto { ProductId = prodId, Quantity = 2, Rate = 500m, GSTPercent = 5m, Amount = 1050m }
                ],
                AdditionalCharges =
                [
                    new InvoiceChargeDto { ChargeName = "Freight & Forwarding", ChargeType = "Freight", Amount = 150m, GSTPercent = 0m },
                    new InvoiceChargeDto { ChargeName = "Packing Charges", ChargeType = "Packing", Amount = 50m, GSTPercent = 0m }
                ]
            }, companyId, "tester");

            var details = await invSvc.GetInvoiceDetailsAsync(saleId, companyId);
            Assert.NotNull(details);
            Assert.Equal(200m, details!.AdditionalChargesTotal);
            Assert.Equal(2, details.AdditionalCharges.Count);
            Assert.Equal(1250m, details.NetAmount);

            var sale = await db.Invoices
                .Include(i => i.Journal!).ThenInclude(j => j.Lines!).ThenInclude(l => l.Account)
                .FirstAsync(i => i.Id == saleId);

            var lines = sale.Journal!.Lines!;
            Assert.Equal(lines.Sum(l => l.Debit), lines.Sum(l => l.Credit));
            Assert.Contains(lines, l => l.Account!.AccountName == "Freight & Forwarding" && l.Credit == 150m);
            Assert.Contains(lines, l => l.Account!.AccountName == "Packing Charges" && l.Credit == 50m);
        }

        [Fact]
        public async Task PartyPriceList_Upsert_And_Resolve_ReturnsCustomRate_LastSoldRate_And_Scheme()
        {
            int companyId = await AllocateUniqueCompanyIdAsync();
            var ctx = CreateExecutionContext(companyId);
            using var db = GetDbContext(ctx);
            var (_, fy, _) = await SeedCompanyAsync(db, companyId);

            var partySvc = new PartyService(db);
            var cust = await partySvc.CreatePartyAsync(new PartyCreateDto
            {
                CompanyId = companyId,
                PartyName = "Key Account Retailer",
                PartyType = "Customer",
                RegistrationType = RegistrationType.Unregistered,
                StateCode = "24"
            }, "tester");

            var prodSvc = new ProductService(db);
            int prodId = await prodSvc.CreateProductAsync(new ProductCreateDto
            {
                CompanyId = companyId,
                ProductCode = "SOAP-100",
                ProductName = "Herbal Soap 100g",
                HSNCode = "3401",
                Unit = "PCS",
                PurchasePrice = 20m,
                SalePrice = 35m,
                GSTPercent = 18m,
                IsStockItem = true
            }, companyId);

            var invSvc = new InvoiceService(db, new SequenceService(db), new PeriodLockService(db), new CheckBook.Infrastructure.Audit.AuditService(db));
            await invSvc.CreateInvoiceAsync(new InvoiceCreateDto
            {
                FinancialYearId = fy.Id,
                InvoiceType = "Purchase",
                InvoiceDate = new DateTime(2026, 5, 1, 0, 0, 0, DateTimeKind.Utc),
                PartyId = cust.Id,
                Items = [new InvoiceItemCreateDto { ProductId = prodId, Quantity = 50, Rate = 20m, GSTPercent = 18m, Amount = 1180m }]
            }, companyId, "tester");

            // Create a prior sale at ₹32 so lastSoldRate = 32
            await invSvc.CreateInvoiceAsync(new InvoiceCreateDto
            {
                FinancialYearId = fy.Id,
                InvoiceType = "Sales",
                InvoiceDate = new DateTime(2026, 5, 2, 0, 0, 0, DateTimeKind.Utc),
                PartyId = cust.Id,
                Items = [new InvoiceItemCreateDto { ProductId = prodId, Quantity = 5, Rate = 32m, GSTPercent = 18m, Amount = 188.80m, IsPriceOverridden = true, OverrideReason = "Promo" }]
            }, companyId, "tester", canOverridePrice: true);

            var ppSvc = new PartyPriceService(db);
            var controller = new PartyPriceController(ppSvc)
            {
                ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext { User = BuildPrincipal(companyId) } }
            };

            var upsertResult = await controller.Upsert(new PartyPriceUpsertDto
            {
                PartyId = cust.Id,
                ProductId = prodId,
                CustomRate = 30m,
                SchemeBuyQty = 10m,
                SchemeFreeQty = 1m
            });
            var okUpsert = Assert.IsType<OkObjectResult>(upsertResult.Result);
            var savedRule = Assert.IsType<PartyPriceListDto>(okUpsert.Value);
            Assert.Equal(30m, savedRule.CustomRate);
            Assert.Equal(10m, savedRule.SchemeBuyQty);
            Assert.Equal(1m, savedRule.SchemeFreeQty);

            var resolveResult = await controller.Resolve(cust.Id, prodId);
            var okResolve = Assert.IsType<OkObjectResult>(resolveResult.Result);
            var resolved = Assert.IsType<PartyPriceResolveDto>(okResolve.Value);
            Assert.Equal(30m, resolved.CustomRate);
            Assert.Equal(32m, resolved.LastSoldRate);
            Assert.Equal(20m, resolved.PurchaseRate);
            Assert.Equal(10m, resolved.SchemeBuyQty);
            Assert.Equal(1m, resolved.SchemeFreeQty);
        }

        [Fact]
        public async Task AttachmentService_UploadListDownloadDelete_And_RejectsTraversalAndBadExtension()
        {
            int companyId = await AllocateUniqueCompanyIdAsync();
            var ctx = CreateExecutionContext(companyId);
            using var db = GetDbContext(ctx);
            await SeedCompanyAsync(db, companyId);

            string tempRoot = Path.Combine(Path.GetTempPath(), $"cb_phase7_att_{Guid.NewGuid():N}");
            Directory.CreateDirectory(tempRoot);

            try
            {
                var svc = new AttachmentService(db, tempRoot);
                var controller = new AttachmentController(svc)
                {
                    ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext { User = BuildPrincipal(companyId) } }
                };

                byte[] samplePdf = Encoding.UTF8.GetBytes("%PDF-1.4\n%Mock Invoice PDF\n");
                var uploaded = await svc.UploadAsync(companyId, "Invoice", 101, "original_bill.pdf", "application/pdf", samplePdf, "phase7tester");
                Assert.True(uploaded.Id > 0);
                Assert.Equal("original_bill.pdf", uploaded.FileName);

                var listed = await svc.ListAsync(companyId, "Invoice", 101);
                Assert.Single(listed);

                var downloaded = await svc.DownloadAsync(companyId, uploaded.Id);
                Assert.NotNull(downloaded);
                Assert.Equal(samplePdf, downloaded!.Bytes);

                // Path traversal & disallowed extension rejection
                await Assert.ThrowsAsync<ArgumentException>(() =>
                    svc.UploadAsync(companyId, "Invoice", 101, "../../etc/passwd.pdf", "application/pdf", samplePdf, "phase7tester"));
                await Assert.ThrowsAsync<ArgumentException>(() =>
                    svc.UploadAsync(companyId, "Invoice", 101, "malware.exe", "application/octet-stream", samplePdf, "phase7tester"));

                // Delete
                await svc.DeleteAsync(companyId, uploaded.Id, "phase7tester");
                var afterDelete = await svc.ListAsync(companyId, "Invoice", 101);
                Assert.Empty(afterDelete);

                var auditActions = await db.AuditLogs
                    .Where(a => a.CompanyId == companyId && a.EntityType == "DocumentAttachment")
                    .Select(a => a.Action)
                    .ToListAsync();
                Assert.Contains("Create DocumentAttachment", auditActions);
                Assert.Contains("Delete DocumentAttachment", auditActions);
            }
            finally
            {
                if (Directory.Exists(tempRoot))
                {
                    Directory.Delete(tempRoot, recursive: true);
                }
            }
        }
    }
}
