using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using CheckBook.Application.Common.Interfaces;
using CheckBook.Domain.Common;
using CheckBook.Domain.Inventory;
using CheckBook.Domain.Masters;
using CheckBook.Domain.Sales;
using CheckBook.Infrastructure.Persistence;
using CheckBook.Infrastructure.Purchase.Reports.Services;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Moq;
using Xunit;

namespace CheckBook.Tests.Unit.Services
{
    public class PurchaseReportServiceTests
    {
        private static ApplicationDbContext CreateDbContext()
        {
            var options = new DbContextOptionsBuilder<ApplicationDbContext>()
                .UseInMemoryDatabase(databaseName: Guid.NewGuid().ToString())
                .ConfigureWarnings(w => w.Ignore(InMemoryEventId.TransactionIgnoredWarning))
                .Options;

            var ctx = new Mock<IExecutionContext>();
            ctx.Setup(c => c.TenantId).Returns(1);
            ctx.Setup(c => c.Role).Returns(Roles.SuperAdmin);
            ctx.Setup(c => c.Username).Returns("tester");

            return new ApplicationDbContext(options, ctx.Object);
        }

        [Fact]
        public async Task PurchaseReports_CalculateNetPurchases_AndIsolateCompany()
        {
            using var db = CreateDbContext();
            var service = new PurchaseReportService(db);

            var d1 = new DateTime(2026, 4, 10, 0, 0, 0, DateTimeKind.Utc);
            var d2 = new DateTime(2026, 4, 12, 0, 0, 0, DateTimeKind.Utc);

            var supplier1 = new Party { Id = 1, CompanyId = 1, PartyName = "Supplier One", PartyType = "Supplier" };
            var supplier2 = new Party { Id = 2, CompanyId = 2, PartyName = "Other Co Supplier", PartyType = "Supplier" };
            var product1 = new Product { Id = 1, CompanyId = 1, ProductName = "Widget A" };
            var product2 = new Product { Id = 2, CompanyId = 2, ProductName = "Other Co Widget" };

            db.Parties.AddRange(supplier1, supplier2);
            db.Products.AddRange(product1, product2);

            db.Invoices.AddRange(
                new Invoice
                {
                    Id = 1, CompanyId = 1, FinancialYearId = 1, PartyId = 1, Party = supplier1,
                    InvoiceType = "Purchase", InvoiceNo = "PUR-1", InvoiceDate = d1, IsCancelled = false,
                    GrossAmount = 1000m, DiscountAmount = 100m, CGSTAmount = 81m, SGSTAmount = 81m, IGSTAmount = 0m, NetAmount = 1062m,
                    Items = new List<InvoiceItem>
                    {
                        new() { Id = 1, CompanyId = 1, ProductId = 1, Product = product1, Quantity = 10m, Rate = 100m, Discount = 100m }
                    }
                },
                new Invoice
                {
                    Id = 2, CompanyId = 1, FinancialYearId = 1, PartyId = 1, Party = supplier1,
                    InvoiceType = "PurchaseReturn", InvoiceNo = "PR-1", InvoiceDate = d2, IsCancelled = false,
                    GrossAmount = 200m, DiscountAmount = 0m, CGSTAmount = 18m, SGSTAmount = 18m, IGSTAmount = 0m, NetAmount = 236m,
                    Items = new List<InvoiceItem>
                    {
                        new() { Id = 2, CompanyId = 1, ProductId = 1, Product = product1, Quantity = 2m, Rate = 100m, Discount = 0m }
                    }
                },
                new Invoice
                {
                    Id = 3, CompanyId = 1, FinancialYearId = 1, PartyId = 1, Party = supplier1,
                    InvoiceType = "Purchase", InvoiceNo = "PUR-CANCELLED", InvoiceDate = d1, IsCancelled = true,
                    GrossAmount = 5000m, DiscountAmount = 0m, CGSTAmount = 450m, SGSTAmount = 450m, IGSTAmount = 0m, NetAmount = 5900m,
                    Items = new List<InvoiceItem>
                    {
                        new() { Id = 3, CompanyId = 1, ProductId = 1, Product = product1, Quantity = 50m, Rate = 100m, Discount = 0m }
                    }
                },
                new Invoice
                {
                    Id = 4, CompanyId = 2, FinancialYearId = 2, PartyId = 2, Party = supplier2,
                    InvoiceType = "Purchase", InvoiceNo = "PUR-C2", InvoiceDate = d1, IsCancelled = false,
                    GrossAmount = 9000m, DiscountAmount = 0m, CGSTAmount = 0m, SGSTAmount = 0m, IGSTAmount = 1620m, NetAmount = 10620m,
                    Items = new List<InvoiceItem>
                    {
                        new() { Id = 4, CompanyId = 2, ProductId = 2, Product = product2, Quantity = 90m, Rate = 100m, Discount = 0m }
                    }
                }
            );
            await db.SaveChangesAsync();

            var from = new DateTime(2026, 4, 1, 0, 0, 0, DateTimeKind.Utc);
            var to = new DateTime(2026, 4, 30, 0, 0, 0, DateTimeKind.Utc);

            var supplierWise = (await service.GetSupplierWisePurchaseAsync(1, from, to)).ToList();
            Assert.Single(supplierWise);
            Assert.Equal(1, supplierWise[0].InvoiceCount);
            Assert.Equal(800m, supplierWise[0].TotalGrossAmount);
            Assert.Equal(100m, supplierWise[0].TotalDiscount);
            Assert.Equal(126m, supplierWise[0].TotalTaxAmount);
            Assert.Equal(826m, supplierWise[0].TotalNetAmount);

            var productWise = (await service.GetProductWisePurchaseAsync(1, from, to)).ToList();
            Assert.Single(productWise);
            Assert.Equal(8m, productWise[0].TotalQuantity);
            Assert.Equal(700m, productWise[0].TotalPurchaseValue);

            var summary = (await service.GetPurchaseSummaryAsync(1, from, to, "Month")).ToList();
            Assert.Single(summary);
            Assert.Equal(826m, summary[0].TotalNetAmount);

            var taxSummary = (await service.GetTaxSummaryAsync(1, from, to)).ToList();
            Assert.Equal(2, taxSummary.Count);
            Assert.Equal(63m, taxSummary.Single(t => t.TaxType == "CGST").TotalTaxAmount);
            Assert.Equal(63m, taxSummary.Single(t => t.TaxType == "SGST").TotalTaxAmount);
        }
    }
}
