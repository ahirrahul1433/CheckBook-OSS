using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using CheckBook.Application.AI;
using CheckBook.Application.Masters.DTOs;
using CheckBook.Application.Sales.DTOs;
using CheckBook.Domain.Accounting;
using CheckBook.Domain.AI;
using CheckBook.Domain.Common.Exceptions;
using CheckBook.Domain.Inventory;
using CheckBook.Domain.Masters;
using CheckBook.Domain.Sales;
using CheckBook.Domain.Common;
using CheckBook.Domain.Taxation;
using CheckBook.Infrastructure.Masters.Services;
using CheckBook.Infrastructure.Persistence;
using CheckBook.Infrastructure.Sales.Services;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace CheckBook.Tests.Integration.PostgreSQL
{
    [Trait("Category", "Integration")]
    [Trait("Category", "PostgreSQL")]
    public class Sprint1AFastWinsTests : PostgreSQLIntegrationTestBase
    {
        private sealed class FakeOllamaAiProvider : IAiModelProvider
        {
            public string ProviderName => "Ollama";
            public Task<string?> GenerateJsonAsync(string systemPrompt, string userPrompt, CancellationToken ct = default)
                => Task.FromResult<string?>("{}");
            public Task<string?> GenerateTextAsync(string systemPrompt, string userPrompt, CancellationToken ct = default)
                => Task.FromResult<string?>("ok");
            public Task<string?> GenerateMultimodalJsonAsync(string systemPrompt, string userPrompt, byte[] mediaBytes, string mimeType, CancellationToken ct = default)
                => Task.FromResult<string?>("""{"rows":[{"productName":"Groundnut Oil 1L","productCode":"GNO-1L","hsnCode":"1508","unit":"PCS","gstPercent":5,"purchasePrice":150,"salePrice":180}]}""");
        }

        [Fact]
        public async Task CompanyService_Persists_And_Updates_UpiId()
        {
            int companyId = GenerateUniqueCompanyId();
            var ctx = CreateExecutionContext(companyId, role: Roles.SuperAdmin);
            using var db = GetDbContext(ctx);

            var companyService = new CompanyService(db);
            var code = "UPI" + Guid.NewGuid().ToString("N")[..6].ToUpperInvariant();
            var createdId = await companyService.CreateCompanyAsync(new CompanyCreateDto
            {
                CompanyName = "Demo UPI Co",
                CompanyCode = code,
                City = "Rajkot",
                StateCode = "24",
                UpiId = "demo@okaxis"
            });

            using var db2 = GetDbContext(CreateExecutionContext(createdId));
            var companyService2 = new CompanyService(db2);
            var fetched = await companyService2.GetCompanyAsync(createdId);
            Assert.NotNull(fetched);
            Assert.Equal("demo@okaxis", fetched!.UpiId);

            await companyService2.UpdateCompanyAsync(createdId, new CompanyCreateDto
            {
                CompanyName = "Demo UPI Co",
                CompanyCode = code,
                City = "Rajkot",
                StateCode = "24",
                UpiId = "demotraders@upi"
            });

            var updated = await companyService2.GetCompanyAsync(createdId);
            Assert.Equal("demotraders@upi", updated!.UpiId);
        }

        [Fact]
        public async Task SalesInvoice_With_FreeQuantity_Deducts_TotalStock_Without_Charging_FreeQty()
        {
            int companyId = GenerateUniqueCompanyId();
            int fyId = GenerateUniqueCompanyId();
            var ctx = CreateExecutionContext(companyId, role: Roles.SuperAdmin);
            using var db = GetDbContext(ctx);

            var company = new Company
            {
                Id = companyId,
                CompanyCode = "FQ" + Guid.NewGuid().ToString("N")[..6].ToUpperInvariant(),
                CompanyName = "FreeQty Co",
                StateCode = "24",
                UpiId = "freeqty@upi"
            };
            var fy = new FinancialYear
            {
                Id = fyId,
                CompanyId = companyId,
                StartDate = DateTime.UtcNow.AddDays(-10),
                EndDate = DateTime.UtcNow.AddDays(300),
                IsClosed = false,
                IsCurrent = true
            };
            db.Companies.Add(company);
            db.FinancialYears.Add(fy);
            await db.SaveChangesAsync();

            var accounts = new[]
            {
                new Account { CompanyId = companyId, AccountName = "Sales", AccountCode = "INC001" },
                new Account { CompanyId = companyId, AccountName = "Sales Return", AccountCode = "INC002" },
                new Account { CompanyId = companyId, AccountName = "Output CGST", AccountCode = "LIA005" },
                new Account { CompanyId = companyId, AccountName = "Output SGST", AccountCode = "LIA006" },
                new Account { CompanyId = companyId, AccountName = "Output IGST", AccountCode = "LIA007" },
                new Account { CompanyId = companyId, AccountName = "Purchase", AccountCode = "EXP001" },
                new Account { CompanyId = companyId, AccountName = "Purchase Return", AccountCode = "EXP002" },
                new Account { CompanyId = companyId, AccountName = "COGS", AccountCode = "EXP006" },
                new Account { CompanyId = companyId, AccountName = "Inventory", AccountCode = "AST003" },
                new Account { CompanyId = companyId, AccountName = "Input CGST", AccountCode = "AST007" },
                new Account { CompanyId = companyId, AccountName = "Input SGST", AccountCode = "AST008" },
                new Account { CompanyId = companyId, AccountName = "Input IGST", AccountCode = "AST009" },
                new Account { CompanyId = companyId, AccountName = "Round Off", AccountCode = "INC003" },
                new Account { CompanyId = companyId, AccountName = "Input IGST", AccountCode = "AST006" },
                new Account { CompanyId = companyId, AccountName = "Cost of Goods Sold", AccountCode = "EXP004" },
                new Account { CompanyId = companyId, AccountName = "Sundry Debtors", AccountCode = "AST001" },
                new Account { CompanyId = companyId, AccountName = "Sundry Creditors", AccountCode = "LIA001" }
            };
            await db.Accounts.AddRangeAsync(accounts);
            await db.SaveChangesAsync();

            var debtorGroup = accounts.First(a => a.AccountCode == "AST001");
            var creditorGroup = accounts.First(a => a.AccountCode == "LIA001");
            var custAcc = new Account { CompanyId = companyId, AccountName = "Cust A/c", AccountCode = "C100", ParentAccountId = debtorGroup.Id };
            var suppAcc = new Account { CompanyId = companyId, AccountName = "Supp A/c", AccountCode = "S100", ParentAccountId = creditorGroup.Id };
            db.Accounts.AddRange(custAcc, suppAcc);
            await db.SaveChangesAsync();

            var customer = new Party { CompanyId = companyId, AccountId = custAcc.Id, PartyName = "Retailer A", PartyType = "Customer", StateCode = "24" };
            var supplier = new Party { CompanyId = companyId, AccountId = suppAcc.Id, PartyName = "Mill B", PartyType = "Supplier", StateCode = "24" };
            var warehouse = new Warehouse { CompanyId = companyId, WarehouseCode = "MAIN", WarehouseName = "Main Warehouse", IsActive = true };
            var product = new Product
            {
                CompanyId = companyId,
                ProductCode = "OIL-1",
                ProductName = "Cottonseed Oil 15kg",
                Unit = "TIN",
                GSTPercent = 5m,
                PurchasePrice = 1000m,
                SalePrice = 1200m,
                CurrentStock = 0m,
                IsStockItem = true,
                IsActive = true
            };
            db.Parties.AddRange(customer, supplier);
            db.Warehouses.Add(warehouse);
            db.Products.Add(product);
            await db.SaveChangesAsync();

            var svc = new InvoiceService(
                db,
                new PostgresFakeSequenceService(),
                new PostgresFakePeriodLockService(),
                new CheckBook.Tests.Unit.Services.MockAuditService());

            // Purchase 10 + 2 free = 12 units in stock, billed only for 10 * 1000 = 10,000 + 5% GST = 10,500
            var purchaseId = await svc.CreateInvoiceAsync(new InvoiceCreateDto
            {
                CompanyId = companyId,
                FinancialYearId = fyId,
                PartyId = supplier.Id,
                InvoiceType = "Purchase",
                InvoiceDate = DateTime.UtcNow,
                Items =
                [
                    new InvoiceItemCreateDto
                    {
                        ProductId = product.Id,
                        Quantity = 10m,
                        FreeQuantity = 2m,
                        Rate = 1000m,
                        GSTPercent = 5m,
                        Amount = 10500m
                    }
                ]
            }, companyId, "tester");

            var purchaseDetails = await svc.GetInvoiceDetailsAsync(purchaseId, companyId);
            Assert.NotNull(purchaseDetails);
            Assert.Equal(10000m, purchaseDetails!.TaxableAmount);
            Assert.Equal(10500m, purchaseDetails.NetAmount);
            Assert.Equal(2m, purchaseDetails.Items[0].FreeQuantity);

            var productAfterPurchase = await db.Products.AsNoTracking().FirstAsync(p => p.Id == product.Id);
            Assert.Equal(12m, productAfterPurchase.CurrentStock);

            // Sale 5 + 1 free = 6 units deducted, billed only for 5 * 1200 = 6,000 + 5% GST = 6,300
            var saleId = await svc.CreateInvoiceAsync(new InvoiceCreateDto
            {
                CompanyId = companyId,
                FinancialYearId = fyId,
                PartyId = customer.Id,
                InvoiceType = "Sales",
                InvoiceDate = DateTime.UtcNow,
                Items =
                [
                    new InvoiceItemCreateDto
                    {
                        ProductId = product.Id,
                        Quantity = 5m,
                        FreeQuantity = 1m,
                        Rate = 1200m,
                        GSTPercent = 5m,
                        Amount = 6300m
                    }
                ]
            }, companyId, "tester");

            var saleDetails = await svc.GetInvoiceDetailsAsync(saleId, companyId);
            Assert.NotNull(saleDetails);
            Assert.Equal(6000m, saleDetails!.TaxableAmount);
            Assert.Equal(6300m, saleDetails.NetAmount);
            Assert.Equal(1m, saleDetails.Items[0].FreeQuantity);
            Assert.Equal("freeqty@upi", saleDetails.Company.UpiId);

            var productAfterSale = await db.Products.AsNoTracking().FirstAsync(p => p.Id == product.Id);
            Assert.Equal(6m, productAfterSale.CurrentStock);
        }

        [Fact]
        public async Task BulkImport_Allows_Ollama_When_AllowExternalProvider_Is_False_And_Blocks_Cloud()
        {
            int companyId = GenerateUniqueCompanyId();
            var ctx = CreateExecutionContext(companyId, role: Roles.SuperAdmin);
            using var db = GetDbContext(ctx);

            db.Companies.Add(new Company
            {
                Id = companyId,
                CompanyName = "Ollama Guard Co",
                CompanyCode = "OLM" + Guid.NewGuid().ToString("N")[..6].ToUpperInvariant(),
                IsActive = true
            });
            db.CompanyAiSettings.Add(new CompanyAiSetting
            {
                CompanyId = companyId,
                PrimaryProvider = AiProviderType.Ollama,
                AllowExternalProvider = false
            });
            await db.SaveChangesAsync();

            var svc = new BulkImportService(
                db,
                new ProductService(db),
                new PartyService(db),
                new FakeOllamaAiProvider());

            var fakePdfBytes = new byte[] { 0x25, 0x50, 0x44, 0x46 };
            var res = await svc.ParseAsync(companyId, "Product", fakePdfBytes, "catalog.pdf", "application/pdf");
            Assert.Single(res.Rows);
            Assert.Equal("Groundnut Oil 1L", res.Rows[0].ProductName);

            // Switch to cloud provider with AllowExternalProvider == false -> must still block
            var settings = await db.CompanyAiSettings.FirstAsync(s => s.CompanyId == companyId);
            settings.PrimaryProvider = AiProviderType.Gemini;
            await db.SaveChangesAsync();

            await Assert.ThrowsAsync<BusinessException>(() =>
                svc.ParseAsync(companyId, "Product", fakePdfBytes, "catalog.pdf", "application/pdf"));
        }
    }
}
