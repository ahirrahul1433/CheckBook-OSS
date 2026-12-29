using CheckBook.API.Controllers.Sales;
using CheckBook.Application.Accounting.Interfaces;
using CheckBook.Application.Common.Interfaces;
using CheckBook.Application.Sales.DTOs;
using CheckBook.Domain.Common;
using CheckBook.Domain.Inventory;
using CheckBook.Domain.Masters;
using CheckBook.Domain.Sales;
using CheckBook.Infrastructure.Persistence;
using CheckBook.Infrastructure.Sales.Services;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Moq;
using System;
using System.Collections.Generic;
using System.Security.Claims;
using System.Threading.Tasks;
using Xunit;

namespace CheckBook.Tests.Unit.Services
{
    public class V215InvoiceListOptimizationTests
    {
        private static ApplicationDbContext CreateDbContext(int tenantId = 1)
        {
            var options = new DbContextOptionsBuilder<ApplicationDbContext>()
                .UseInMemoryDatabase(databaseName: Guid.NewGuid().ToString())
                .ConfigureWarnings(w => w.Ignore(InMemoryEventId.TransactionIgnoredWarning))
                .Options;

            var ctx = new Mock<IExecutionContext>();
            ctx.Setup(c => c.TenantId).Returns(tenantId);
            ctx.Setup(c => c.Role).Returns(Roles.Admin);
            ctx.Setup(c => c.Username).Returns("tester");

            return new ApplicationDbContext(options, ctx.Object);
        }

        private static InvoiceService CreateService(ApplicationDbContext db)
            => new(
                db,
                new Mock<ISequenceService>().Object,
                new Mock<IPeriodLockService>().Object,
                new Mock<IAuditService>().Object);

        private static async Task SeedInvoicesAsync(ApplicationDbContext db)
        {
            var partySales = new Party { Id = 1, CompanyId = 1, PartyName = "Alpha Buyer", PartyType = "Customer", AccountId = 1, StateCode = "24", IsActive = true };
            var partyPurchase = new Party { Id = 2, CompanyId = 1, PartyName = "Beta Supplier", PartyType = "Supplier", AccountId = 2, StateCode = "24", IsActive = true };
            var product = new Product { Id = 1, CompanyId = 1, ProductCode = "P1", ProductName = "Widget", Unit = "PCS", SalePrice = 100m, GSTPercent = 18m, IsActive = true };
            db.Parties.AddRange(partySales, partyPurchase);
            db.Products.Add(product);

            db.Invoices.AddRange(
                new Invoice
                {
                    Id = 1,
                    CompanyId = 1,
                    FinancialYearId = 1,
                    PartyId = 1,
                    InvoiceType = "Sales",
                    InvoiceNo = "SAL-001",
                    InvoiceDate = new DateTime(2026, 6, 1, 0, 0, 0, DateTimeKind.Utc),
                    GrossAmount = 100m,
                    TaxAmount = 18m,
                    NetAmount = 118m,
                    Items = [new InvoiceItem { Id = 1, CompanyId = 1, ProductId = 1, Quantity = 1, Rate = 100m, TaxableAmount = 100m, GSTPercent = 18m, Amount = 118m }],
                    AdditionalCharges = [new InvoiceCharge { Id = 1, CompanyId = 1, ChargeName = "Freight", ChargeType = "Freight", Amount = 10m }]
                },
                new Invoice
                {
                    Id = 2,
                    CompanyId = 1,
                    FinancialYearId = 1,
                    PartyId = 1,
                    InvoiceType = "Sales",
                    InvoiceNo = "SAL-002",
                    InvoiceDate = new DateTime(2026, 6, 2, 0, 0, 0, DateTimeKind.Utc),
                    GrossAmount = 200m,
                    TaxAmount = 36m,
                    NetAmount = 236m,
                    Items = [new InvoiceItem { Id = 2, CompanyId = 1, ProductId = 1, Quantity = 2, Rate = 100m, TaxableAmount = 200m, GSTPercent = 18m, Amount = 236m }]
                },
                new Invoice
                {
                    Id = 3,
                    CompanyId = 1,
                    FinancialYearId = 1,
                    PartyId = 2,
                    InvoiceType = "Purchase",
                    InvoiceNo = "PUR-001",
                    InvoiceDate = new DateTime(2026, 6, 3, 0, 0, 0, DateTimeKind.Utc),
                    GrossAmount = 500m,
                    TaxAmount = 90m,
                    NetAmount = 590m,
                    Items = [new InvoiceItem { Id = 3, CompanyId = 1, ProductId = 1, Quantity = 5, Rate = 100m, TaxableAmount = 500m, GSTPercent = 18m, Amount = 590m }],
                    AdditionalCharges = [new InvoiceCharge { Id = 2, CompanyId = 1, ChargeName = "Hamali", ChargeType = "Hamali", Amount = 25m }]
                },
                new Invoice
                {
                    Id = 4,
                    CompanyId = 1,
                    FinancialYearId = 1,
                    PartyId = 1,
                    InvoiceType = "SalesReturn",
                    InvoiceNo = "SR-001",
                    InvoiceDate = new DateTime(2026, 6, 4, 0, 0, 0, DateTimeKind.Utc),
                    GrossAmount = 100m,
                    TaxAmount = 18m,
                    NetAmount = 118m
                });

            await db.SaveChangesAsync();
        }

        [Fact]
        public async Task GetInvoicesPagedAsync_FiltersByInvoiceType_CaseInsensitive_BeforeCountAndPaging()
        {
            await using var db = CreateDbContext();
            await SeedInvoicesAsync(db);
            var svc = CreateService(db);

            var salesPage = await svc.GetInvoicesPagedAsync(1, invoiceType: "sales");
            Assert.Equal(2, salesPage.TotalCount);
            Assert.Equal(2, salesPage.Items.Count);
            Assert.All(salesPage.Items, i => Assert.Equal("Sales", i.InvoiceType));

            var purchasePage = await svc.GetInvoicesPagedAsync(1, invoiceType: "PURCHASE");
            Assert.Equal(1, purchasePage.TotalCount);
            Assert.Single(purchasePage.Items);
            Assert.Equal("PUR-001", purchasePage.Items[0].InvoiceNo);
            Assert.Equal("Beta Supplier", purchasePage.Items[0].PartyName);

            var returnPage = await svc.GetInvoicesPagedAsync(1, invoiceType: "salesreturn");
            Assert.Equal(1, returnPage.TotalCount);
            Assert.Single(returnPage.Items);
            Assert.Equal("SR-001", returnPage.Items[0].InvoiceNo);
        }

        [Fact]
        public async Task GetInvoicesPagedAsync_SummaryOnlyTrue_OmitsItemsAndCharges_WhileKeepingPartyAndTotals()
        {
            await using var db = CreateDbContext();
            await SeedInvoicesAsync(db);
            var svc = CreateService(db);

            var summaryPage = await svc.GetInvoicesPagedAsync(1, invoiceType: "Purchase", summaryOnly: true);
            Assert.Single(summaryPage.Items);
            var summary = summaryPage.Items[0];
            Assert.Equal("PUR-001", summary.InvoiceNo);
            Assert.Equal("Beta Supplier", summary.PartyName);
            Assert.Equal(590m, summary.NetAmount);
            Assert.Empty(summary.Items);
            Assert.Empty(summary.AdditionalCharges);

            // Default summaryOnly=false remains 100% backward compatible
            var fullPage = await svc.GetInvoicesPagedAsync(1, invoiceType: "Purchase", summaryOnly: false);
            Assert.Single(fullPage.Items);
            Assert.Single(fullPage.Items[0].Items);
            Assert.Single(fullPage.Items[0].AdditionalCharges);
        }

        [Fact]
        public async Task InvoiceController_GetInvoices_AppliesInvoiceTypeAndSummaryOnly_AndSetsHeaders()
        {
            await using var db = CreateDbContext();
            await SeedInvoicesAsync(db);
            var svc = CreateService(db);

            var ctrl = new InvoiceController(svc)
            {
                ControllerContext = new ControllerContext
                {
                    HttpContext = new DefaultHttpContext
                    {
                        User = new ClaimsPrincipal(new ClaimsIdentity(
                        [
                            new Claim("CompanyId", "1"),
                            new Claim(ClaimTypes.Role, Roles.Admin)
                        ], "Test"))
                    }
                }
            };

            var action = await ctrl.GetInvoices(invoiceType: "Purchase", summaryOnly: true);
            var ok = Assert.IsType<OkObjectResult>(action);
            var items = Assert.IsType<List<InvoiceDto>>(ok.Value);
            Assert.Single(items);
            Assert.Equal("PUR-001", items[0].InvoiceNo);
            Assert.Empty(items[0].Items);
            Assert.Equal("1", ctrl.Response.Headers["X-Total-Count"].ToString());
        }
    }
}
