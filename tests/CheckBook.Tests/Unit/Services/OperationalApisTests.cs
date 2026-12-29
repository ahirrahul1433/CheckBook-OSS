using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using CheckBook.Application.Accounting.Interfaces;
using CheckBook.Application.Common.Interfaces;
using CheckBook.Application.Inventory.DTOs;
using CheckBook.Domain.Accounting;
using CheckBook.Domain.Common;
using CheckBook.Domain.Inventory;
using CheckBook.Infrastructure.Accounting.Services;
using CheckBook.Infrastructure.Inventory.Services;
using CheckBook.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Moq;
using Xunit;

namespace CheckBook.Tests.Unit.Services
{
    public class OperationalApisTests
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
        public async Task VoucherService_GetVouchersAsync_FiltersAndOrdersCorrectly()
        {
            using var db = CreateDbContext();
            var seqMock = new Mock<ISequenceService>();
            var lockMock = new Mock<IPeriodLockService>();
            var service = new VoucherService(db, seqMock.Object, lockMock.Object);

            var d1 = new DateTime(2026, 4, 1, 0, 0, 0, DateTimeKind.Utc);
            var d2 = new DateTime(2026, 4, 5, 0, 0, 0, DateTimeKind.Utc);

            db.Journals.AddRange(
                new Journal { Id = 1, CompanyId = 1, FinancialYearId = 1, VoucherDate = d1, VoucherType = "Payment", VoucherNo = "PY-1", Status = JournalStatus.Draft },
                new Journal { Id = 2, CompanyId = 1, FinancialYearId = 1, VoucherDate = d2, VoucherType = "Receipt", VoucherNo = "RC-1", Status = JournalStatus.Posted },
                new Journal { Id = 3, CompanyId = 2, FinancialYearId = 2, VoucherDate = d2, VoucherType = "Receipt", VoucherNo = "RC-2", Status = JournalStatus.Posted }
            );
            await db.SaveChangesAsync();

            var allC1 = (await service.GetVouchersAsync(1)).ToList();
            Assert.Equal(2, allC1.Count);
            Assert.Equal(2, allC1[0].Id); // Ordered by VoucherDate desc

            var filtered = (await service.GetVouchersAsync(1, voucherType: "Receipt", status: JournalStatus.Posted)).ToList();
            Assert.Single(filtered);
            Assert.Equal("RC-1", filtered[0].VoucherNo);
        }

        [Fact]
        public async Task StockTransferService_GetTransfersAndById_IsolatesCompany()
        {
            using var db = CreateDbContext();
            var seqMock = new Mock<ISequenceService>();
            var service = new StockTransferService(db, seqMock.Object);

            var d1 = new DateTime(2026, 4, 10, 0, 0, 0, DateTimeKind.Utc);
            db.StockTransfers.AddRange(
                new StockTransfer
                {
                    Id = 1, CompanyId = 1, FinancialYearId = 1, TransferNo = "ST-1", TransferDate = d1, Status = "Posted",
                    Lines = new List<StockTransferLine> { new() { Id = 1, CompanyId = 1, ProductId = 1, FromWarehouseId = 1, ToWarehouseId = 2, Quantity = 5 } }
                },
                new StockTransfer { Id = 2, CompanyId = 2, FinancialYearId = 2, TransferNo = "ST-2", TransferDate = d1, Status = "Draft" }
            );
            await db.SaveChangesAsync();

            var list = (await service.GetTransfersAsync(1, d1.AddDays(-1), d1.AddDays(1))).ToList();
            Assert.Single(list);
            Assert.Equal("ST-1", list[0].TransferNo);
            Assert.Single(list[0].Lines);

            Assert.NotNull(await service.GetTransferByIdAsync(1, 1));
            Assert.Null(await service.GetTransferByIdAsync(2, 1));
        }

        [Fact]
        public async Task WarehouseService_CrudAndDeleteProtection_Works()
        {
            using var db = CreateDbContext();
            var service = new WarehouseService(db);

            var id = await service.CreateWarehouseAsync(1, new WarehouseCreateDto { WarehouseCode = "WH1", WarehouseName = "Main" }, "admin");
            var fetched = await service.GetWarehouseByIdAsync(id, 1);
            Assert.NotNull(fetched);
            Assert.Equal("Main", fetched!.WarehouseName);

            await service.UpdateWarehouseAsync(id, 1, new WarehouseCreateDto { WarehouseCode = "WH1", WarehouseName = "Updated Main" }, "admin");
            var updated = await service.GetWarehouseByIdAsync(id, 1);
            Assert.Equal("Updated Main", updated!.WarehouseName);

            // Add remaining stock layer -> delete must be blocked
            db.InventoryLayers.Add(new InventoryLayer
            {
                CompanyId = 1, WarehouseId = id, FinancialYearId = 1, ProductId = 1,
                OriginalQty = 10, RemainingQty = 4, CostPrice = 50, LayerDate = DateTime.UtcNow, IsCancelled = false, InvoiceItemId = 1
            });
            await db.SaveChangesAsync();

            await Assert.ThrowsAsync<InvalidOperationException>(() => service.DeleteWarehouseAsync(id, 1, "admin"));

            // Zero out remaining stock -> soft-delete succeeds
            var layer = await db.InventoryLayers.FirstAsync(l => l.WarehouseId == id);
            layer.RemainingQty = 0;
            await db.SaveChangesAsync();

            await service.DeleteWarehouseAsync(id, 1, "admin");
            Assert.Null(await service.GetWarehouseByIdAsync(id, 1));
            Assert.Empty(await service.GetAllWarehousesAsync(1));
        }
    }
}
