using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using CheckBook.Application.Accounting.Interfaces;
using CheckBook.Application.Common.Interfaces;
using CheckBook.Application.Masters.DTOs;
using CheckBook.Application.Sales.DTOs;
using CheckBook.Domain.Accounting;
using CheckBook.Domain.Common;
using CheckBook.Domain.Inventory;
using CheckBook.Domain.Masters;
using CheckBook.Domain.Sales;
using CheckBook.Domain.Taxation;
using CheckBook.Infrastructure.Inventory.Reports.Services;
using CheckBook.Infrastructure.Masters.Services;
using CheckBook.Infrastructure.Persistence;
using CheckBook.Infrastructure.Sales.Services;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Moq;
using Xunit;

namespace CheckBook.Tests.Unit.Services
{
    public class Sprint3BTests
    {
        private static ApplicationDbContext CreateDbContext(string role = Roles.Admin, int tenantId = 1)
        {
            var options = new DbContextOptionsBuilder<ApplicationDbContext>()
                .UseInMemoryDatabase(databaseName: Guid.NewGuid().ToString())
                .ConfigureWarnings(w => w.Ignore(InMemoryEventId.TransactionIgnoredWarning))
                .Options;

            var ctx = new Mock<IExecutionContext>();
            ctx.Setup(c => c.TenantId).Returns(tenantId);
            ctx.Setup(c => c.Role).Returns(role);
            ctx.Setup(c => c.Username).Returns("tester");

            return new ApplicationDbContext(options, ctx.Object);
        }

        private static InvoiceService CreateInvoiceService(ApplicationDbContext db)
        {
            var seq = new Mock<ISequenceService>();
            seq.Setup(s => s.GetNextDocumentNumberAsync(It.IsAny<int>(), It.IsAny<int>(), It.IsAny<string>(), It.IsAny<string>()))
                .ReturnsAsync("INV-001");
            var lockSvc = new Mock<IPeriodLockService>();
            var auditSvc = new Mock<IAuditService>();
            return new InvoiceService(db, seq.Object, lockSvc.Object, auditSvc.Object);
        }

        private static async Task<(Company company, FinancialYear fy, Party supplier, Product product)> SeedInvoicePrereqsAsync(ApplicationDbContext db, int creditDays = 30)
        {
            var company = new Company { Id = 1, CompanyName = "Test Co", CompanyCode = "TST", StateCode = "24", RegistrationType = RegistrationType.Regular };
            var fy = new FinancialYear
            {
                Id = 1, CompanyId = 1, YearName = "2026-27", IsCurrent = true, IsClosed = false,
                StartDate = new DateTime(2026, 4, 1, 0, 0, 0, DateTimeKind.Utc),
                EndDate = new DateTime(2027, 3, 31, 0, 0, 0, DateTimeKind.Utc)
            };
            var wh = new Warehouse { Id = 1, CompanyId = 1, WarehouseCode = "MAIN", WarehouseName = "Main", IsActive = true };

            var partyAcc = new Account { Id = 10, CompanyId = 1, AccountName = "Supplier Acc", AccountGroup = "Sundry Creditors" };
            var purcAcc = new Account { Id = 11, CompanyId = 1, AccountName = "Purchase", AccountCode = "EXP001", AccountGroup = "Expenses" };
            var cgstAcc = new Account { Id = 12, CompanyId = 1, AccountName = "Input CGST", AccountCode = "AST007", AccountGroup = "Assets" };
            var sgstAcc = new Account { Id = 13, CompanyId = 1, AccountName = "Input SGST", AccountCode = "AST008", AccountGroup = "Assets" };
            var igstAcc = new Account { Id = 14, CompanyId = 1, AccountName = "Input IGST", AccountCode = "AST009", AccountGroup = "Assets" };
            var invAcc = new Account { Id = 15, CompanyId = 1, AccountName = "Inventory", AccountCode = "AST003", AccountGroup = "Assets" };
            var cogsAcc = new Account { Id = 16, CompanyId = 1, AccountName = "COGS", AccountCode = "EXP006", AccountGroup = "Expenses" };
            var rndAcc = new Account { Id = 17, CompanyId = 1, AccountName = "RoundOff", AccountCode = "INC003", AccountGroup = "Income" };

            var supplier = new Party
            {
                Id = 1, CompanyId = 1, AccountId = 10, PartyName = "Med Supplier", PartyType = "Supplier",
                StateCode = "24", CreditDays = creditDays, IsActive = true
            };
            var product = new Product
            {
                Id = 1, CompanyId = 1, ProductName = "Tablet X", IsStockItem = true, IsActive = true
            };

            db.Companies.Add(company);
            db.FinancialYears.Add(fy);
            db.Warehouses.Add(wh);
            db.Accounts.AddRange(partyAcc, purcAcc, cgstAcc, sgstAcc, igstAcc, invAcc, cogsAcc, rndAcc);
            db.Parties.Add(supplier);
            db.Products.Add(product);
            await db.SaveChangesAsync();

            return (company, fy, supplier, product);
        }

        [Fact]
        public async Task PurchaseInvoice_PersistsBatchExpiry_And_ComputesDueDateFromCreditDays()
        {
            using var db = CreateDbContext();
            var (_, _, supplier, product) = await SeedInvoicePrereqsAsync(db, creditDays: 45);
            var invoiceService = CreateInvoiceService(db);

            var invDate = new DateTime(2026, 5, 1, 0, 0, 0, DateTimeKind.Utc);
            var mfgDate = new DateTime(2026, 1, 15, 0, 0, 0, DateTimeKind.Utc);
            var expDate = DateTime.UtcNow.Date.AddDays(10);

            var invoiceId = await invoiceService.CreateInvoiceAsync(new InvoiceCreateDto
            {
                CompanyId = 1,
                PartyId = supplier.Id,
                InvoiceType = "Purchase",
                InvoiceDate = invDate,
                Items = new List<InvoiceItemCreateDto>
                {
                    new()
                    {
                        ProductId = product.Id,
                        Quantity = 10,
                        Rate = 100,
                        GSTPercent = 18,
                        BatchNo = "BATCH-001",
                        MfgDate = mfgDate,
                        ExpiryDate = expDate
                    }
                }
            }, companyId: 1, username: "tester");

            var savedInvoice = await db.Invoices.Include(i => i.Items).FirstAsync(i => i.Id == invoiceId);
            Assert.Equal(invDate.Date.AddDays(45), savedInvoice.DueDate);
            var savedItem = Assert.Single(savedInvoice.Items!);
            Assert.Equal("BATCH-001", savedItem.BatchNo);
            Assert.Equal(expDate, savedItem.ExpiryDate);

            var layer = await db.InventoryLayers.FirstAsync(l => l.InvoiceItemId == savedItem.Id);
            Assert.Equal("BATCH-001", layer.BatchNo);
            Assert.Equal(mfgDate, layer.MfgDate);
            Assert.Equal(expDate, layer.ExpiryDate);
        }

        [Fact]
        public async Task ExpiringStockService_ReturnsStatusAndIsolatesTenant()
        {
            using var db = CreateDbContext(role: Roles.SuperAdmin);
            var p1 = new Product { Id = 1, CompanyId = 1, ProductName = "Med A" };
            var p2 = new Product { Id = 2, CompanyId = 2, ProductName = "Other Co Med" };
            db.Products.AddRange(p1, p2);

            var today = DateTime.UtcNow.Date;
            db.InventoryLayers.AddRange(
                new InventoryLayer { Id = 1, CompanyId = 1, ProductId = 1, Product = p1, BatchNo = "B-EXP", RemainingQty = 5, ExpiryDate = today.AddDays(-2), IsCancelled = false, InvoiceItemId = 1 },
                new InventoryLayer { Id = 2, CompanyId = 1, ProductId = 1, Product = p1, BatchNo = "B-CRIT", RemainingQty = 8, ExpiryDate = today.AddDays(10), IsCancelled = false, InvoiceItemId = 2 },
                new InventoryLayer { Id = 3, CompanyId = 1, ProductId = 1, Product = p1, BatchNo = "B-WARN", RemainingQty = 12, ExpiryDate = today.AddDays(25), IsCancelled = false, InvoiceItemId = 3 },
                new InventoryLayer { Id = 4, CompanyId = 1, ProductId = 1, Product = p1, BatchNo = "B-FAR", RemainingQty = 20, ExpiryDate = today.AddDays(90), IsCancelled = false, InvoiceItemId = 4 },
                new InventoryLayer { Id = 5, CompanyId = 2, ProductId = 2, Product = p2, BatchNo = "B-C2", RemainingQty = 9, ExpiryDate = today.AddDays(5), IsCancelled = false, InvoiceItemId = 5 }
            );
            await db.SaveChangesAsync();

            var service = new ExpiringStockService(db);
            var results = (await service.GetExpiringStockAsync(1, withinDays: 30)).ToList();

            Assert.Equal(3, results.Count);
            Assert.Equal("B-EXP", results[0].BatchNo);
            Assert.Equal("Expired", results[0].Status);
            Assert.Equal("B-CRIT", results[1].BatchNo);
            Assert.Equal("Critical", results[1].Status);
            Assert.Equal("B-WARN", results[2].BatchNo);
            Assert.Equal("Warning", results[2].Status);
        }

        [Fact]
        public async Task CompanyService_DefaultsAndPersistsTimezone()
        {
            using var db = CreateDbContext(role: Roles.SuperAdmin);
            var service = new CompanyService(db);

            var idDefault = await service.CreateCompanyAsync(new CompanyCreateDto
            {
                CompanyName = "Default TZ Co",
                CompanyCode = "TZ1",
                Timezone = ""
            });
            var dtoDefault = await service.GetCompanyAsync(idDefault);
            Assert.NotNull(dtoDefault);
            Assert.Equal("Asia/Kolkata", dtoDefault!.Timezone);

            var idCustom = await service.CreateCompanyAsync(new CompanyCreateDto
            {
                CompanyName = "Dubai Co",
                CompanyCode = "TZ2",
                Timezone = "Asia/Dubai"
            });
            var dtoCustom = await service.GetCompanyAsync(idCustom);
            Assert.Equal("Asia/Dubai", dtoCustom!.Timezone);
        }
    }
}
