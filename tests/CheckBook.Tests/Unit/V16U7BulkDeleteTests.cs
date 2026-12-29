using System;
using System.Linq;
using System.Threading.Tasks;
using CheckBook.Application.Common.Interfaces;
using CheckBook.Application.Inventory.DTOs;
using CheckBook.Application.Masters.DTOs;
using CheckBook.Application.Sales.DTOs;
using CheckBook.Domain.Common;
using CheckBook.Domain.Inventory;
using CheckBook.Domain.Sales;
using CheckBook.Infrastructure.Masters.Services;
using CheckBook.Infrastructure.Persistence;
using CheckBook.Tests.Unit.Services;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace CheckBook.Tests.Unit
{
    public class V16U7BulkDeleteTests
    {
        private sealed class StubSequenceService : ISequenceService
        {
            private int _seq;
            public Task<string> GetNextDocumentNumberAsync(
                int companyId,
                int financialYearId,
                string documentType,
                string financialYearShort = "")
                => Task.FromResult($"{documentType.ToUpperInvariant()}-{++_seq:D4}");
        }

        private static ApplicationDbContext CreateDbContext(int companyId = 1, string? dbName = null)
        {
            var options = new DbContextOptionsBuilder<ApplicationDbContext>()
                .UseInMemoryDatabase(databaseName: dbName ?? Guid.NewGuid().ToString())
                .ConfigureWarnings(w => w.Ignore(Microsoft.EntityFrameworkCore.Diagnostics.InMemoryEventId.TransactionIgnoredWarning))
                .Options;

            var mockUser = new MockCurrentUserService { CompanyId = companyId, Role = Roles.Admin };
            return new ApplicationDbContext(options, mockUser);
        }

        [Fact]
        public async Task PartyService_BulkDeletePartiesAsync_SoftDeletesPartiesAndLinkedAccounts_AndReportsCounts()
        {
            var dbName = Guid.NewGuid().ToString();
            int otherCompanyPartyId;
            int otherCompanyAccountId;
            await using (var db2 = CreateDbContext(companyId: 2, dbName: dbName))
            {
                var service2 = new PartyService(db2);
                var pOther = await service2.CreatePartyAsync(new PartyCreateDto
                {
                    CompanyId = 2,
                    PartyName = "Other Company Party",
                    PartyType = "Customer"
                }, "admin");
                otherCompanyPartyId = pOther.Id;
                otherCompanyAccountId = pOther.AccountId;
            }

            await using var db = CreateDbContext(companyId: 1, dbName: dbName);
            var service = new PartyService(db);

            var p1 = await service.CreatePartyAsync(new PartyCreateDto
            {
                CompanyId = 1,
                PartyName = "Bulk Party 1",
                PartyType = "Customer"
            }, "admin");

            var p2 = await service.CreatePartyAsync(new PartyCreateDto
            {
                CompanyId = 1,
                PartyName = "Bulk Party 2",
                PartyType = "Supplier"
            }, "admin");

            var result = await service.BulkDeletePartiesAsync(
                [p1.Id, p2.Id, otherCompanyPartyId, 99999, p1.Id],
                companyId: 1);

            Assert.Equal(2, result.DeletedCount);
            Assert.Equal(2, result.FailedCount); // otherCompanyPartyId + 99999

            var parties = await db.Parties.IgnoreQueryFilters().ToListAsync();
            Assert.False(parties.First(p => p.Id == p1.Id).IsActive);
            Assert.False(parties.First(p => p.Id == p2.Id).IsActive);
            Assert.True(parties.First(p => p.Id == otherCompanyPartyId).IsActive);

            var accounts = await db.Accounts.IgnoreQueryFilters().ToListAsync();
            Assert.False(accounts.First(a => a.Id == p1.AccountId).IsActive);
            Assert.False(accounts.First(a => a.Id == p2.AccountId).IsActive);
            Assert.True(accounts.First(a => a.Id == otherCompanyAccountId).IsActive);
        }

        [Fact]
        public async Task ProductService_BulkDeleteProductsAsync_SoftDeletesUnusedAndSkipsInUse()
        {
            await using var db = CreateDbContext();
            var service = new ProductService(db, new StubSequenceService());

            var prod1 = await service.CreateProductAsync(new ProductCreateDto
            {
                ProductCode = "BLK-01",
                ProductName = "Unused Product 1",
                GSTPercent = 18,
                PurchasePrice = 10,
                SalePrice = 20
            }, 1);

            var prod2 = await service.CreateProductAsync(new ProductCreateDto
            {
                ProductCode = "BLK-02",
                ProductName = "Unused Product 2",
                GSTPercent = 18,
                PurchasePrice = 10,
                SalePrice = 20
            }, 1);

            var prodInUse = await service.CreateProductAsync(new ProductCreateDto
            {
                ProductCode = "BLK-03",
                ProductName = "In-Use Product",
                GSTPercent = 18,
                PurchasePrice = 10,
                SalePrice = 20
            }, 1);

            var invoice = new Invoice
            {
                CompanyId = 1,
                InvoiceNo = "INV-BLK-1",
                InvoiceType = "Sales",
                InvoiceDate = DateTime.UtcNow
            };
            db.Invoices.Add(invoice);
            await db.SaveChangesAsync();

            db.InvoiceItems.Add(new InvoiceItem
            {
                CompanyId = 1,
                InvoiceId = invoice.Id,
                ProductId = prodInUse,
                Quantity = 1,
                Rate = 20
            });
            await db.SaveChangesAsync();

            var result = await service.BulkDeleteProductsAsync(
                [prod1, prod2, prodInUse, 88888],
                companyId: 1);

            Assert.Equal(2, result.DeletedCount);
            Assert.Equal(2, result.FailedCount); // prodInUse + 88888

            var products = await db.Products.IgnoreQueryFilters().ToListAsync();
            Assert.False(products.First(p => p.Id == prod1).IsActive);
            Assert.False(products.First(p => p.Id == prod2).IsActive);
            Assert.True(products.First(p => p.Id == prodInUse).IsActive);
        }
    }
}
