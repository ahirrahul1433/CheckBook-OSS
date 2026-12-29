using CheckBook.API.Controllers.Security;
using CheckBook.Application.Accounting.Interfaces;
using CheckBook.Application.Common.Interfaces;
using CheckBook.Application.Sales.DTOs;
using CheckBook.Application.Security.DTOs;
using CheckBook.Application.Security.Interfaces;
using CheckBook.Domain.Accounting;
using CheckBook.Domain.Common;
using CheckBook.Domain.Common.Exceptions;
using CheckBook.Domain.Inventory;
using CheckBook.Domain.Masters;
using CheckBook.Domain.Sales;
using CheckBook.Domain.Security;
using CheckBook.Infrastructure.Authentication;
using CheckBook.Infrastructure.Persistence;
using CheckBook.Infrastructure.Sales.Services;
using CheckBook.Tests.Unit.Services;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Configuration;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Xunit;

namespace CheckBook.Tests.Unit
{
    public class V16P3PerfGstBatchSecurityTests
    {
        private sealed class StubSequenceService : ISequenceService
        {
            private int _seq;
            public Task<string> GetNextDocumentNumberAsync(int companyId, int financialYearId, string documentType, string financialYearShort)
                => Task.FromResult($"{documentType.ToUpperInvariant()}-{++_seq:D4}");
        }

        private sealed class StubPeriodLockService : IPeriodLockService
        {
            public Task ValidateVoucherDateAsync(int companyId, DateTime date) => Task.CompletedTask;
        }

        private sealed class StubAuditService : IAuditService
        {
            public Task LogAuditAsync(int companyId, string username, string action, string entityType, int entityId, object? oldValues = null, object? newValues = null)
                => Task.CompletedTask;
            public Task<List<CheckBook.Domain.Audit.AuditLog>> GetByEntityAsync(int companyId, string entityType, int entityId)
                => Task.FromResult(new List<CheckBook.Domain.Audit.AuditLog>());
            public Task<List<CheckBook.Domain.Audit.AuditLog>> GetByCompanyAsync(int companyId, DateTime? fromDate, DateTime? toDate, int page = 1, int pageSize = 50)
                => Task.FromResult(new List<CheckBook.Domain.Audit.AuditLog>());
        }

        private sealed class StubUserService : IUserService
        {
            public Task<IEnumerable<UserDto>> GetUsersAsync() => throw new NotImplementedException();
            public Task<UserDto?> GetUserAsync(int id) => throw new NotImplementedException();
            public Task<UserDto> CreateUserAsync(UserCreateDto dto) => throw new NotImplementedException();
            public Task<bool> UpdateUserAsync(int id, UserUpdateDto dto) => throw new NotImplementedException();
            public Task<bool> DeleteUserAsync(int id) => throw new NotImplementedException();
            public Task ChangePasswordAsync(int userId, int? companyId, string currentPassword, string newPassword) => throw new NotImplementedException();
            public Task AdminResetPasswordAsync(int targetUserId, int companyId, string newPassword) => throw new NotImplementedException();
        }

        private sealed class StubCurrentUserService : ICurrentUserService
        {
            public int CompanyId => 1;
            public string Username => "admin";
            public string Role => Roles.Admin;
        }

        private static ApplicationDbContext CreateDbContext(int companyId = 1, string? dbName = null)
        {
            var options = new DbContextOptionsBuilder<ApplicationDbContext>()
                .UseInMemoryDatabase(databaseName: dbName ?? Guid.NewGuid().ToString())
                .ConfigureWarnings(w => w.Ignore(InMemoryEventId.TransactionIgnoredWarning))
                .Options;

            var mockUser = new MockCurrentUserService { CompanyId = companyId, Role = Roles.Admin };
            return new ApplicationDbContext(options, mockUser);
        }

        private static InvoiceService CreateInvoiceService(ApplicationDbContext db)
            => new(db, new StubSequenceService(), new StubPeriodLockService(), new StubAuditService());

        private static async Task SeedInvoiceBaseAsync(
            ApplicationDbContext db,
            bool includePurchaseAccount = true,
            string companyStateCode = "24",
            string partyStateCode = "24",
            string partyGstin = "")
        {
            db.Companies.Add(new Company
            {
                Id = 1,
                CompanyCode = "CMP01",
                CompanyName = "Demo Traders",
                StateCode = companyStateCode,
                IsActive = true
            });
            db.FinancialYears.Add(new FinancialYear
            {
                Id = 1,
                CompanyId = 1,
                YearName = "26-27",
                StartDate = new DateTime(2026, 4, 1, 0, 0, 0, DateTimeKind.Utc),
                EndDate = new DateTime(2027, 3, 31, 0, 0, 0, DateTimeKind.Utc),
                IsCurrent = true,
                IsClosed = false
            });
            db.Warehouses.Add(new Warehouse
            {
                Id = 1,
                CompanyId = 1,
                WarehouseCode = "MAIN",
                WarehouseName = "Main",
                IsActive = true
            });
            db.Accounts.AddRange(
                new Account { Id = 1, CompanyId = 1, AccountCode = "PTY01", AccountName = "Party Acc", AccountGroup = "Sundry Debtors", IsActive = true },
                new Account { Id = 2, CompanyId = 1, AccountCode = "INC001", AccountName = "Sales", AccountGroup = "Sales Accounts", IsActive = true },
                new Account { Id = 4, CompanyId = 1, AccountCode = "AST007", AccountName = "Input CGST", AccountGroup = "Current Assets", IsActive = true },
                new Account { Id = 5, CompanyId = 1, AccountCode = "AST008", AccountName = "Input SGST", AccountGroup = "Current Assets", IsActive = true },
                new Account { Id = 6, CompanyId = 1, AccountCode = "AST009", AccountName = "Input IGST", AccountGroup = "Current Assets", IsActive = true },
                new Account { Id = 7, CompanyId = 1, AccountCode = "LIA005", AccountName = "Output CGST", AccountGroup = "Duties & Taxes", IsActive = true },
                new Account { Id = 8, CompanyId = 1, AccountCode = "LIA006", AccountName = "Output SGST", AccountGroup = "Duties & Taxes", IsActive = true },
                new Account { Id = 9, CompanyId = 1, AccountCode = "LIA007", AccountName = "Output IGST", AccountGroup = "Duties & Taxes", IsActive = true },
                new Account { Id = 10, CompanyId = 1, AccountCode = "INC003", AccountName = "Round Off", AccountGroup = "Indirect Incomes", IsActive = true },
                new Account { Id = 11, CompanyId = 1, AccountCode = "AST003", AccountName = "Inventory", AccountGroup = "Stock-in-hand", IsActive = true },
                new Account { Id = 12, CompanyId = 1, AccountCode = "EXP006", AccountName = "COGS", AccountGroup = "Direct Expenses", IsActive = true }
            );
            if (includePurchaseAccount)
            {
                db.Accounts.Add(new Account { Id = 3, CompanyId = 1, AccountCode = "EXP001", AccountName = "Purchase", AccountGroup = "Purchase Accounts", IsActive = true });
            }
            db.Parties.Add(new Party
            {
                Id = 1,
                CompanyId = 1,
                PartyName = "Customer 1",
                PartyType = "Customer",
                AccountId = 1,
                StateCode = partyStateCode,
                GSTIN = partyGstin,
                IsActive = true
            });
            db.Products.Add(new Product
            {
                Id = 1,
                CompanyId = 1,
                ProductCode = "P01",
                ProductName = "Item 1",
                IsStockItem = true,
                CurrentStock = 20m,
                PurchasePrice = 50m,
                SalePrice = 100m,
                GSTPercent = 18m,
                IsActive = true
            });
            await db.SaveChangesAsync();
        }

        [Fact]
        public async Task Perf01_BatchedSystemAccounts_WorksForSalesPurchaseReturns_AndThrowsWhenMissing()
        {
            using var dbMissing = CreateDbContext();
            await SeedInvoiceBaseAsync(dbMissing, includePurchaseAccount: false);
            var svcMissing = CreateInvoiceService(dbMissing);

            var purchaseMissingDto = new InvoiceCreateDto
            {
                CompanyId = 1,
                PartyId = 1,
                InvoiceType = "Purchase",
                InvoiceDate = new DateTime(2026, 5, 1, 0, 0, 0, DateTimeKind.Utc),
                Items = [new InvoiceItemCreateDto { ProductId = 1, Quantity = 1, Rate = 50m, GSTPercent = 18m }]
            };
            var ex = await Assert.ThrowsAsync<InvalidOperationException>(() => svcMissing.CreateInvoiceAsync(purchaseMissingDto, 1, "admin"));
            Assert.Contains("Purchase Account not configured (EXP001)", ex.Message);

            using var db = CreateDbContext();
            await SeedInvoiceBaseAsync(db, includePurchaseAccount: true);
            db.InventoryLayers.Add(new InventoryLayer
            {
                CompanyId = 1,
                WarehouseId = 1,
                FinancialYearId = 1,
                ProductId = 1,
                OriginalQty = 20m,
                RemainingQty = 20m,
                CostPrice = 50m,
                LayerDate = new DateTime(2026, 4, 10, 0, 0, 0, DateTimeKind.Utc)
            });
            await db.SaveChangesAsync();

            var svc = CreateInvoiceService(db);

            // Purchase -> PurchaseReturn (tests fallback EXP002 -> EXP001)
            var purchaseId = await svc.CreateInvoiceAsync(new InvoiceCreateDto
            {
                CompanyId = 1,
                PartyId = 1,
                InvoiceType = "Purchase",
                InvoiceDate = new DateTime(2026, 5, 2, 0, 0, 0, DateTimeKind.Utc),
                Items = [new InvoiceItemCreateDto { ProductId = 1, Quantity = 2, Rate = 50m, GSTPercent = 18m }]
            }, 1, "admin");
            var purchaseItemId = await db.InvoiceItems.Where(i => i.InvoiceId == purchaseId).Select(i => i.Id).FirstAsync();

            var purchaseRetId = await svc.CreateInvoiceAsync(new InvoiceCreateDto
            {
                CompanyId = 1,
                PartyId = 1,
                InvoiceType = "PurchaseReturn",
                OriginalInvoiceId = purchaseId,
                NoteReason = "Damaged",
                InvoiceDate = new DateTime(2026, 5, 3, 0, 0, 0, DateTimeKind.Utc),
                Items = [new InvoiceItemCreateDto { ProductId = 1, OriginalInvoiceItemId = purchaseItemId, Quantity = 1, Rate = 50m, GSTPercent = 18m }]
            }, 1, "admin");
            Assert.True(purchaseRetId > 0);

            // Sales -> SalesReturn (tests fallback INC002 -> INC001)
            var salesId = await svc.CreateInvoiceAsync(new InvoiceCreateDto
            {
                CompanyId = 1,
                PartyId = 1,
                InvoiceType = "Sales",
                InvoiceDate = new DateTime(2026, 5, 4, 0, 0, 0, DateTimeKind.Utc),
                Items = [new InvoiceItemCreateDto { ProductId = 1, Quantity = 2, Rate = 100m, GSTPercent = 18m }]
            }, 1, "admin", canOverridePrice: true);
            var salesItemId = await db.InvoiceItems.Where(i => i.InvoiceId == salesId).Select(i => i.Id).FirstAsync();

            var salesRetId = await svc.CreateInvoiceAsync(new InvoiceCreateDto
            {
                CompanyId = 1,
                PartyId = 1,
                InvoiceType = "SalesReturn",
                OriginalInvoiceId = salesId,
                NoteReason = "Returned",
                InvoiceDate = new DateTime(2026, 5, 5, 0, 0, 0, DateTimeKind.Utc),
                Items = [new InvoiceItemCreateDto { ProductId = 1, OriginalInvoiceItemId = salesItemId, Quantity = 1, Rate = 100m, GSTPercent = 18m }]
            }, 1, "admin", canOverridePrice: true);
            Assert.True(salesRetId > 0);
        }

        [Fact]
        public async Task Gst01And02_StateCodeNormalization_AndTaxInclusiveOddPaisaSplit_AreExact()
        {
            // 1. Formatted StateCode "24 - Gujarat" vs "24" -> intra-state CGST + SGST + odd-paisa inclusive exactness
            using var db1 = CreateDbContext();
            await SeedInvoiceBaseAsync(db1, companyStateCode: "24", partyStateCode: "24 - Gujarat");
            db1.InventoryLayers.Add(new InventoryLayer
            {
                CompanyId = 1,
                WarehouseId = 1,
                FinancialYearId = 1,
                ProductId = 1,
                OriginalQty = 20m,
                RemainingQty = 20m,
                CostPrice = 50m,
                LayerDate = new DateTime(2026, 4, 10, 0, 0, 0, DateTimeKind.Utc)
            });
            await db1.SaveChangesAsync();

            var svc1 = CreateInvoiceService(db1);
            var invId1 = await svc1.CreateInvoiceAsync(new InvoiceCreateDto
            {
                CompanyId = 1,
                PartyId = 1,
                InvoiceType = "Sales",
                IsTaxInclusive = true,
                InvoiceDate = new DateTime(2026, 5, 10, 0, 0, 0, DateTimeKind.Utc),
                Items =
                [
                    // 100.00 @ 18% inclusive -> initial taxable 84.75, total tax 15.25 (odd paise) -> halfTax = 7.63, CGST == SGST == 7.63, Taxable = 84.74
                    new InvoiceItemCreateDto { ProductId = 1, Quantity = 1, Rate = 100m, GSTPercent = 18m }
                ],
                AdditionalCharges =
                [
                    new InvoiceChargeDto { ChargeName = "Freight", ChargeType = "Freight", Amount = 50m, GSTPercent = 18m }
                ]
            }, 1, "admin", canOverridePrice: true);

            var inv1 = await db1.Invoices.Include(i => i.Items).FirstAsync(i => i.Id == invId1);
            var item1 = Assert.Single(inv1.Items!);
            Assert.Equal(7.63m, item1.CGSTAmount);
            Assert.Equal(7.63m, item1.SGSTAmount);
            Assert.Equal(item1.CGSTAmount, item1.SGSTAmount);
            Assert.Equal(0m, item1.IGSTAmount);
            Assert.Equal(84.74m, item1.TaxableAmount);
            Assert.Equal(100.00m, item1.TaxableAmount + item1.CGSTAmount + item1.SGSTAmount + item1.CessAmount);

            // Charge (50 @ 18% intra-state) also split as CGST 4.50 + SGST 4.50
            Assert.Equal(7.63m + 4.50m, inv1.CGSTAmount);
            Assert.Equal(7.63m + 4.50m, inv1.SGSTAmount);
            Assert.Equal(0m, inv1.IGSTAmount);

            // 2. Blank StateCode with GSTIN prefix fallback ("24ABCDE1234F1Z5" vs "24") -> intra-state CGST + SGST
            using var db2 = CreateDbContext();
            await SeedInvoiceBaseAsync(db2, companyStateCode: "24", partyStateCode: "", partyGstin: "24ABCDE1234F1Z5");
            db2.InventoryLayers.Add(new InventoryLayer
            {
                CompanyId = 1,
                WarehouseId = 1,
                FinancialYearId = 1,
                ProductId = 1,
                OriginalQty = 20m,
                RemainingQty = 20m,
                CostPrice = 50m,
                LayerDate = new DateTime(2026, 4, 10, 0, 0, 0, DateTimeKind.Utc)
            });
            await db2.SaveChangesAsync();

            var svc2 = CreateInvoiceService(db2);
            var invId2 = await svc2.CreateInvoiceAsync(new InvoiceCreateDto
            {
                CompanyId = 1,
                PartyId = 1,
                InvoiceType = "Sales",
                InvoiceDate = new DateTime(2026, 5, 11, 0, 0, 0, DateTimeKind.Utc),
                Items = [new InvoiceItemCreateDto { ProductId = 1, Quantity = 1, Rate = 100m, GSTPercent = 18m }]
            }, 1, "admin", canOverridePrice: true);

            var inv2 = await db2.Invoices.Include(i => i.Items).FirstAsync(i => i.Id == invId2);
            Assert.Equal(9m, inv2.CGSTAmount);
            Assert.Equal(9m, inv2.SGSTAmount);
            Assert.Equal(0m, inv2.IGSTAmount);
        }

        [Fact]
        public async Task Inv02_BatchTargetedFifo_ConsumesMatchingBatchFirst_AndFallsBackToStandardFifoWhenEmpty()
        {
            using var db = CreateDbContext();
            await SeedInvoiceBaseAsync(db);

            // Older layer: BATCH-A @ cost 40, Newer layer: BATCH-B @ cost 60
            var layerA = new InventoryLayer
            {
                Id = 101,
                CompanyId = 1,
                WarehouseId = 1,
                FinancialYearId = 1,
                ProductId = 1,
                OriginalQty = 10m,
                RemainingQty = 10m,
                CostPrice = 40m,
                BatchNo = "BATCH-A",
                LayerDate = new DateTime(2026, 4, 1, 0, 0, 0, DateTimeKind.Utc)
            };
            var layerB = new InventoryLayer
            {
                Id = 102,
                CompanyId = 1,
                WarehouseId = 1,
                FinancialYearId = 1,
                ProductId = 1,
                OriginalQty = 10m,
                RemainingQty = 10m,
                CostPrice = 60m,
                BatchNo = "BATCH-B",
                LayerDate = new DateTime(2026, 4, 5, 0, 0, 0, DateTimeKind.Utc)
            };
            db.InventoryLayers.AddRange(layerA, layerB);
            await db.SaveChangesAsync();

            var svc = CreateInvoiceService(db);

            // 1. Sell 3 units targeting BATCH-B -> must consume from layerB (not older layerA)
            var invBatchId = await svc.CreateInvoiceAsync(new InvoiceCreateDto
            {
                CompanyId = 1,
                PartyId = 1,
                InvoiceType = "Sales",
                InvoiceDate = new DateTime(2026, 5, 10, 0, 0, 0, DateTimeKind.Utc),
                Items = [new InvoiceItemCreateDto { ProductId = 1, Quantity = 3m, Rate = 100m, GSTPercent = 18m, BatchNo = "batch-b" }]
            }, 1, "admin", canOverridePrice: true);

            var invBatchItemId = await db.InvoiceItems.Where(i => i.InvoiceId == invBatchId).Select(i => i.Id).FirstAsync();
            var batchAlloc = await db.FIFOAllocations.SingleAsync(a => a.SaleInvoiceItemId == invBatchItemId);
            Assert.Equal(102, batchAlloc.InventoryLayerId);
            Assert.Equal(3m, batchAlloc.Quantity);
            Assert.Equal(10m, (await db.InventoryLayers.FindAsync(101))!.RemainingQty);
            Assert.Equal(7m, (await db.InventoryLayers.FindAsync(102))!.RemainingQty);

            // 2. Sell 2 units with empty BatchNo -> must consume from oldest layerA in standard FIFO order
            var invFifoId = await svc.CreateInvoiceAsync(new InvoiceCreateDto
            {
                CompanyId = 1,
                PartyId = 1,
                InvoiceType = "Sales",
                InvoiceDate = new DateTime(2026, 5, 11, 0, 0, 0, DateTimeKind.Utc),
                Items = [new InvoiceItemCreateDto { ProductId = 1, Quantity = 2m, Rate = 100m, GSTPercent = 18m, BatchNo = null }]
            }, 1, "admin", canOverridePrice: true);

            var invFifoItemId = await db.InvoiceItems.Where(i => i.InvoiceId == invFifoId).Select(i => i.Id).FirstAsync();
            var fifoAlloc = await db.FIFOAllocations.SingleAsync(a => a.SaleInvoiceItemId == invFifoItemId);
            Assert.Equal(101, fifoAlloc.InventoryLayerId);
            Assert.Equal(2m, fifoAlloc.Quantity);
            Assert.Equal(8m, (await db.InventoryLayers.FindAsync(101))!.RemainingQty);
        }

        [Fact]
        public async Task Sec01_LogoutAsync_IncrementsTokenVersion_AndEvictsValidationCache()
        {
            using var db = CreateDbContext();
            var user = new User
            {
                Id = 10,
                CompanyId = 1,
                FullName = "Admin User",
                UserName = "admin",
                PasswordHash = BCrypt.Net.BCrypt.HashPassword("CorrectPass@123"),
                Role = Roles.Admin,
                IsActive = true,
                TokenVersion = 1
            };
            db.Users.Add(user);
            await db.SaveChangesAsync();

            var config = new ConfigurationBuilder()
                .AddInMemoryCollection(new Dictionary<string, string?>
                {
                    ["Jwt:Key"] = "SuperSecretKeyForTestingWhichIsLongEnough_12345!",
                    ["Jwt:Issuer"] = "CheckBookAPI",
                    ["Jwt:Audience"] = "CheckBookApp"
                })
                .Build();
            var cache = new MemoryCache(new MemoryCacheOptions());
            var validationCache = new AuthValidationCache(cache, config);
            validationCache.SetUser(10, new CachedUserAuthSnapshot(true, 1, Roles.Admin, 1));

            var authService = new AuthService(db, config, cache, validationCache);

            await authService.LogoutAsync(10);
            var reloaded = await db.Users.AsNoTracking().FirstAsync(u => u.Id == 10);
            Assert.Equal(2, reloaded.TokenVersion);
            Assert.False(validationCache.TryGetUser(10, out _));
        }

        [Fact]
        public async Task Sec02_LoginAsync_LocksAfter5FailuresWithAccountLocked_AndClearsOnSuccess()
        {
            using var db = CreateDbContext();
            var passwordHash = BCrypt.Net.BCrypt.HashPassword("CorrectPass@123");
            var user = new User
            {
                Id = 10,
                CompanyId = 1,
                FullName = "Admin User",
                UserName = "admin",
                PasswordHash = passwordHash,
                Role = Roles.Admin,
                IsActive = true,
                TokenVersion = 1
            };
            db.Users.Add(user);
            await db.SaveChangesAsync();

            var config = new ConfigurationBuilder()
                .AddInMemoryCollection(new Dictionary<string, string?>
                {
                    ["Jwt:Key"] = "SuperSecretKeyForTestingWhichIsLongEnough_12345!",
                    ["Jwt:Issuer"] = "CheckBookAPI",
                    ["Jwt:Audience"] = "CheckBookApp"
                })
                .Build();
            var cache = new MemoryCache(new MemoryCacheOptions());
            var validationCache = new AuthValidationCache(cache, config);
            var authService = new AuthService(db, config, cache, validationCache);

            // 1. 4 failed attempts followed by 1 valid login must succeed AND clear the failure counter
            for (int i = 0; i < 4; i++)
            {
                await Assert.ThrowsAsync<InvalidOperationException>(() =>
                    authService.LoginAsync(new LoginDto { UserName = "admin", Password = "WrongPassword" }));
            }

            var okResp = await authService.LoginAsync(new LoginDto { UserName = "admin", Password = "CorrectPass@123" });
            Assert.False(string.IsNullOrWhiteSpace(okResp.Token));

            // Because counter was cleared on valid login, 1 more failed attempt must NOT lock yet
            await Assert.ThrowsAsync<InvalidOperationException>(() =>
                authService.LoginAsync(new LoginDto { UserName = "admin", Password = "WrongPassword" }));

            // 4 more failed attempts (total 5 since valid login) -> subsequent attempt is locked with ACCOUNT_LOCKED
            for (int i = 0; i < 4; i++)
            {
                await Assert.ThrowsAsync<InvalidOperationException>(() =>
                    authService.LoginAsync(new LoginDto { UserName = "admin", Password = "WrongPassword" }));
            }

            var lockEx = await Assert.ThrowsAsync<BusinessException>(() =>
                authService.LoginAsync(new LoginDto { UserName = "admin", Password = "CorrectPass@123" }));
            Assert.Equal("ACCOUNT_LOCKED", lockEx.ErrorCode);
            Assert.Equal(429, lockEx.HttpStatusCode);

            // UserController.Login maps ACCOUNT_LOCKED to HTTP 429
            var controller = new UserController(new StubUserService(), authService, new StubCurrentUserService());
            var controllerResult = await controller.Login(new LoginDto { UserName = "admin", Password = "CorrectPass@123" });
            var objResult = Assert.IsType<ObjectResult>(controllerResult);
            Assert.Equal(StatusCodes.Status429TooManyRequests, objResult.StatusCode);
        }
    }
}
