using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using CheckBook.API.Controllers;
using CheckBook.Application.AI;
using CheckBook.Application.Accounting.DTOs;
using CheckBook.Application.Accounting.Interfaces;
using CheckBook.Application.Common.Interfaces;
using CheckBook.Application.Inventory.DTOs;
using CheckBook.Application.Masters.DTOs;
using CheckBook.Application.Sales.DTOs;
using CheckBook.Domain.Accounting;
using CheckBook.Domain.Common;
using CheckBook.Domain.Common.Exceptions;
using CheckBook.Domain.Inventory;
using CheckBook.Domain.Masters;
using CheckBook.Domain.Sales;
using CheckBook.Infrastructure.AI;
using CheckBook.Infrastructure.Accounting.Services;
using CheckBook.Infrastructure.Inventory.Services;
using CheckBook.Infrastructure.Masters.Services;
using CheckBook.Infrastructure.Persistence;
using CheckBook.Infrastructure.Sales.Services;
using CheckBook.Tests.Unit.Services;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Xunit;

namespace CheckBook.Tests.Unit
{
    public class V16U6UpdaterAndDuplicateGuardsTests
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

        private sealed class StubPeriodLockService : IPeriodLockService
        {
            public Task ValidateVoucherDateAsync(int companyId, DateTime voucherDate) => Task.CompletedTask;
        }

        private sealed class StubAuditService : IAuditService
        {
            public Task<List<CheckBook.Domain.Audit.AuditLog>> GetByEntityAsync(int companyId, string entityType, int entityId)
                => Task.FromResult(new List<CheckBook.Domain.Audit.AuditLog>());
            public Task<List<CheckBook.Domain.Audit.AuditLog>> GetByCompanyAsync(int companyId, DateTime? from, DateTime? to, int page, int pageSize)
                => Task.FromResult(new List<CheckBook.Domain.Audit.AuditLog>());
        }

        private sealed class StubAiModelProvider : IAiModelProvider
        {
            public string ProviderName => "Stub";
            public Task<string?> GenerateJsonAsync(string systemPrompt, string userPrompt, CancellationToken ct = default)
                => Task.FromResult<string?>("{}");
            public Task<string?> GenerateTextAsync(string systemPrompt, string userPrompt, CancellationToken ct = default)
                => Task.FromResult<string?>("{}");
            public Task<string?> GenerateMultimodalJsonAsync(string systemPrompt, string userPrompt, byte[] mediaBytes, string mimeType, CancellationToken ct = default)
                => Task.FromResult<string?>("[]");
        }

        private static ApplicationDbContext CreateDbContext(int companyId = 1)
        {
            var options = new DbContextOptionsBuilder<ApplicationDbContext>()
                .UseInMemoryDatabase(databaseName: Guid.NewGuid().ToString())
                .ConfigureWarnings(w => w.Ignore(Microsoft.EntityFrameworkCore.Diagnostics.InMemoryEventId.TransactionIgnoredWarning))
                .Options;

            var mockUser = new MockCurrentUserService { CompanyId = companyId, Role = Roles.Admin };
            return new ApplicationDbContext(options, mockUser);
        }

        [Fact]
        public async Task AppVersion_DirectDownloadAvailable_ReflectsTokenConfiguration()
        {
            var emptyConfig = new ConfigurationBuilder()
                .AddInMemoryCollection(new Dictionary<string, string?>())
                .Build();
            var controllerWithoutToken = new AppVersionController(emptyConfig);
            var resWithout = Assert.IsType<OkObjectResult>((await controllerWithoutToken.GetVersion()).Result);
            var payloadWithout = Assert.IsType<AppVersionResponse>(resWithout.Value);
            Assert.False(payloadWithout.DirectDownloadAvailable);

            var tokenConfig = new ConfigurationBuilder()
                .AddInMemoryCollection(new Dictionary<string, string?>
                {
                    ["GitHub:ReleaseToken"] = "test-release-token"
                })
                .Build();
            var controllerWithToken = new AppVersionController(tokenConfig);
            var resWith = Assert.IsType<OkObjectResult>((await controllerWithToken.GetVersion()).Result);
            var payloadWith = Assert.IsType<AppVersionResponse>(resWith.Value);
            Assert.True(payloadWith.DirectDownloadAvailable);
        }

        [Fact]
        public async Task AppVersion_DownloadInstaller_Returns503_WhenTokenMissing()
        {
            var emptyConfig = new ConfigurationBuilder()
                .AddInMemoryCollection(new Dictionary<string, string?>())
                .Build();
            var controller = new AppVersionController(emptyConfig);

            var result = await controller.DownloadInstaller(CancellationToken.None);
            var objectResult = Assert.IsType<ObjectResult>(result);
            Assert.Equal(StatusCodes.Status503ServiceUnavailable, objectResult.StatusCode);
        }

        [Fact]
        public async Task PartyService_BlocksDuplicateActivePartyName_CreateAndUpdate()
        {
            await using var db = CreateDbContext();
            var service = new PartyService(db);

            var p1 = await service.CreatePartyAsync(new PartyCreateDto
            {
                CompanyId = 1,
                PartyName = "Alpha Traders",
                PartyType = "Customer"
            }, "admin");

            await Assert.ThrowsAsync<BusinessException>(() => service.CreatePartyAsync(new PartyCreateDto
            {
                CompanyId = 1,
                PartyName = "  alpha traders  ",
                PartyType = "Supplier"
            }, "admin"));

            var p2 = await service.CreatePartyAsync(new PartyCreateDto
            {
                CompanyId = 1,
                PartyName = "Beta Traders",
                PartyType = "Customer"
            }, "admin");

            await Assert.ThrowsAsync<BusinessException>(() => service.UpdatePartyAsync(p2.Id, new PartyCreateDto
            {
                CompanyId = 1,
                PartyName = "ALPHA TRADERS",
                PartyType = "Customer"
            }, "admin"));

            Assert.NotEqual(p1.Id, p2.Id);
        }

        [Fact]
        public async Task AccountService_BlocksDuplicateActiveAccountName_CreateAndUpdate()
        {
            await using var db = CreateDbContext();
            db.AccountGroups.Add(new AccountGroup
            {
                CompanyId = 1,
                GroupName = "Indirect Expenses",
                Nature = "Expense",
                ParentGroupName = "Primary",
                IsSystem = true,
                IsActive = true
            });
            await db.SaveChangesAsync();

            var service = new AccountService(db, new StubSequenceService());

            var acc1 = new Account
            {
                CompanyId = 1,
                AccountName = "Office Rent",
                AccountGroup = "Indirect Expenses",
                Nature = AccountNature.Debit,
                IsActive = true
            };
            await service.CreateAccountAsync(acc1);

            await Assert.ThrowsAsync<BusinessException>(() => service.CreateAccountAsync(new Account
            {
                CompanyId = 1,
                AccountName = "  office rent ",
                AccountGroup = "Indirect Expenses",
                Nature = AccountNature.Debit,
                IsActive = true
            }));

            var acc2 = new Account
            {
                CompanyId = 1,
                AccountName = "Electricity Bill",
                AccountGroup = "Indirect Expenses",
                Nature = AccountNature.Debit,
                IsActive = true
            };
            await service.CreateAccountAsync(acc2);

            await Assert.ThrowsAsync<BusinessException>(() => service.UpdateAccountAsync(acc2, new AccountDto
            {
                Id = acc2.Id,
                CompanyId = 1,
                AccountName = "OFFICE RENT",
                AccountGroup = "Indirect Expenses"
            }));
        }

        [Fact]
        public async Task ProductService_BlocksDuplicateNameAndBarcode_CreateAndUpdate()
        {
            await using var db = CreateDbContext();
            var service = new ProductService(db, new StubSequenceService());

            var id1 = await service.CreateProductAsync(new ProductCreateDto
            {
                ProductCode = "P-001",
                ProductName = "Steel Bolt",
                Barcode = "BAR-100",
                GSTPercent = 18,
                PurchasePrice = 10,
                SalePrice = 15
            }, 1);

            await Assert.ThrowsAsync<BusinessException>(() => service.CreateProductAsync(new ProductCreateDto
            {
                ProductCode = "P-002",
                ProductName = "  steel bolt ",
                GSTPercent = 18,
                PurchasePrice = 10,
                SalePrice = 15
            }, 1));

            await Assert.ThrowsAsync<BusinessException>(() => service.CreateProductAsync(new ProductCreateDto
            {
                ProductCode = "P-003",
                ProductName = "Copper Nut",
                Barcode = " bar-100 ",
                GSTPercent = 18,
                PurchasePrice = 10,
                SalePrice = 15
            }, 1));

            var id2 = await service.CreateProductAsync(new ProductCreateDto
            {
                ProductCode = "P-004",
                ProductName = "Brass Washer",
                Barcode = "BAR-200",
                GSTPercent = 18,
                PurchasePrice = 10,
                SalePrice = 15
            }, 1);

            await Assert.ThrowsAsync<BusinessException>(() => service.UpdateProductAsync(id2, new ProductCreateDto
            {
                ProductCode = "P-004",
                ProductName = "STEEL BOLT",
                Barcode = "BAR-200",
                GSTPercent = 18,
                PurchasePrice = 10,
                SalePrice = 15
            }, 1));

            await Assert.ThrowsAsync<BusinessException>(() => service.UpdateProductAsync(id2, new ProductCreateDto
            {
                ProductCode = "P-004",
                ProductName = "Brass Washer",
                Barcode = "bar-100",
                GSTPercent = 18,
                PurchasePrice = 10,
                SalePrice = 15
            }, 1));

            Assert.NotEqual(id1, id2);
        }

        [Fact]
        public async Task InvoiceService_BlocksDuplicateActiveInvoiceNumber_CaseInsensitive()
        {
            await using var db = CreateDbContext();
            var fy = new FinancialYear
            {
                CompanyId = 1,
                YearName = "2026-27",
                StartDate = new DateTime(2026, 4, 1, 0, 0, 0, DateTimeKind.Utc),
                EndDate = new DateTime(2027, 3, 31, 0, 0, 0, DateTimeKind.Utc),
                IsCurrent = true,
                IsClosed = false
            };
            db.Companies.Add(new Company { Id = 1, CompanyName = "Demo Traders", StateCode = "24" });
            db.Warehouses.Add(new Warehouse { CompanyId = 1, WarehouseName = "Main Warehouse", WarehouseCode = "WH-01", IsActive = true });
            db.FinancialYears.Add(fy);
            var partyAcc = new Account { CompanyId = 1, AccountName = "Customer A", AccountGroup = "Sundry Debtors", IsActive = true };
            var salesAcc = new Account { CompanyId = 1, AccountCode = "INC001", AccountName = "Sales Account", AccountGroup = "Sales Accounts", IsActive = true };
            var purchaseAcc = new Account { CompanyId = 1, AccountCode = "EXP001", AccountName = "Purchase Account", AccountGroup = "Purchase Accounts", IsActive = true };
            var invAcc = new Account { CompanyId = 1, AccountCode = "AST003", AccountName = "Inventory Asset", AccountGroup = "Stock-in-hand", IsActive = true };
            var cogsAcc = new Account { CompanyId = 1, AccountCode = "EXP006", AccountName = "COGS", AccountGroup = "Direct Expenses", IsActive = true };
            var roundOffAcc = new Account { CompanyId = 1, AccountCode = "INC003", AccountName = "Round Off", AccountGroup = "Indirect Incomes", IsActive = true };
            db.Accounts.AddRange(partyAcc, salesAcc, purchaseAcc, invAcc, cogsAcc, roundOffAcc);
            await db.SaveChangesAsync();

            var party = new Party { CompanyId = 1, AccountId = partyAcc.Id, PartyName = "Customer A", PartyType = "Customer", StateCode = "24", IsActive = true };
            var prod = new Product { CompanyId = 1, ProductCode = "P1", ProductName = "Item 1", Unit = "PCS", SalePrice = 100, PurchasePrice = 50, GSTPercent = 0, IsStockItem = false, IsActive = true };
            db.Parties.Add(party);
            db.Products.Add(prod);
            await db.SaveChangesAsync();

            var service = new InvoiceService(db, new StubSequenceService(), new StubPeriodLockService(), new StubAuditService());

            var dto = new InvoiceCreateDto
            {
                PartyId = party.Id,
                InvoiceType = "Sales",
                InvoiceNo = "INV-101",
                InvoiceDate = new DateTime(2026, 5, 1, 0, 0, 0, DateTimeKind.Utc),
                Items = [new InvoiceItemCreateDto { ProductId = prod.Id, Quantity = 1, Rate = 100, GSTPercent = 0 }]
            };

            var inv1Id = await service.CreateInvoiceAsync(dto, 1, "admin", canOverridePrice: true);

            await Assert.ThrowsAsync<DuplicateDocumentNumberException>(() => service.CreateInvoiceAsync(new InvoiceCreateDto
            {
                PartyId = party.Id,
                InvoiceType = "Sales",
                InvoiceNo = "inv-101",
                InvoiceDate = new DateTime(2026, 5, 2, 0, 0, 0, DateTimeKind.Utc),
                Items = [new InvoiceItemCreateDto { ProductId = prod.Id, Quantity = 1, Rate = 100, GSTPercent = 0 }]
            }, 1, "admin", canOverridePrice: true));

            // Cancelled invoice should not block reuse
            await service.CancelInvoiceAsync(inv1Id, 1, "admin");
            var inv2Id = await service.CreateInvoiceAsync(new InvoiceCreateDto
            {
                PartyId = party.Id,
                InvoiceType = "Sales",
                InvoiceNo = "inv-101",
                InvoiceDate = new DateTime(2026, 5, 3, 0, 0, 0, DateTimeKind.Utc),
                Items = [new InvoiceItemCreateDto { ProductId = prod.Id, Quantity = 1, Rate = 100, GSTPercent = 0 }]
            }, 1, "admin", canOverridePrice: true);
            Assert.True(inv2Id > inv1Id);
        }

        [Fact]
        public async Task VoucherService_BlocksDuplicateActiveVoucherNumber_WithinType_CaseInsensitive()
        {
            await using var db = CreateDbContext();
            var fy = new FinancialYear
            {
                CompanyId = 1,
                YearName = "2026-27",
                StartDate = new DateTime(2026, 4, 1, 0, 0, 0, DateTimeKind.Utc),
                EndDate = new DateTime(2027, 3, 31, 0, 0, 0, DateTimeKind.Utc),
                IsCurrent = true,
                IsClosed = false
            };
            db.FinancialYears.Add(fy);
            var cashAcc = new Account { CompanyId = 1, AccountName = "Cash", AccountGroup = "Cash-in-hand", IsActive = true };
            var expAcc = new Account { CompanyId = 1, AccountName = "Rent", AccountGroup = "Indirect Expenses", IsActive = true };
            db.Accounts.AddRange(cashAcc, expAcc);
            await db.SaveChangesAsync();

            var service = new VoucherService(db, new StubSequenceService(), new StubPeriodLockService());
            var voucherDate = new DateTime(2026, 5, 1, 0, 0, 0, DateTimeKind.Utc);

            var v1 = await service.CreateVoucherAsync(new VoucherCreateUpdateDto
            {
                CompanyId = 1,
                FinancialYearId = fy.Id,
                VoucherType = "Payment",
                VoucherNo = "PAY-001",
                VoucherDate = voucherDate,
                Lines =
                [
                    new VoucherLineDto { AccountId = expAcc.Id, Debit = 500, Credit = 0 },
                    new VoucherLineDto { AccountId = cashAcc.Id, Debit = 0, Credit = 500 }
                ]
            }, "admin");

            await Assert.ThrowsAsync<DuplicateDocumentNumberException>(() => service.CreateVoucherAsync(new VoucherCreateUpdateDto
            {
                CompanyId = 1,
                FinancialYearId = fy.Id,
                VoucherType = "Payment",
                VoucherNo = "pay-001",
                VoucherDate = voucherDate,
                Lines =
                [
                    new VoucherLineDto { AccountId = expAcc.Id, Debit = 200, Credit = 0 },
                    new VoucherLineDto { AccountId = cashAcc.Id, Debit = 0, Credit = 200 }
                ]
            }, "admin"));

            var v2 = await service.CreateVoucherAsync(new VoucherCreateUpdateDto
            {
                CompanyId = 1,
                FinancialYearId = fy.Id,
                VoucherType = "Payment",
                VoucherNo = "PAY-002",
                VoucherDate = voucherDate,
                Lines =
                [
                    new VoucherLineDto { AccountId = expAcc.Id, Debit = 100, Credit = 0 },
                    new VoucherLineDto { AccountId = cashAcc.Id, Debit = 0, Credit = 100 }
                ]
            }, "admin");

            await Assert.ThrowsAsync<DuplicateDocumentNumberException>(() => service.UpdateVoucherAsync(v2.Id, new VoucherCreateUpdateDto
            {
                CompanyId = 1,
                FinancialYearId = fy.Id,
                VoucherType = "Payment",
                VoucherNo = "pay-001",
                VoucherDate = voucherDate,
                Lines =
                [
                    new VoucherLineDto { AccountId = expAcc.Id, Debit = 100, Credit = 0 },
                    new VoucherLineDto { AccountId = cashAcc.Id, Debit = 0, Credit = 100 }
                ]
            }, "admin"));

            Assert.NotEqual(v1.Id, v2.Id);
        }

        [Fact]
        public async Task BulkImportService_FlagsAndSkipsDuplicates_InPreviewAndCommit()
        {
            await using var db = CreateDbContext();
            var productService = new ProductService(db, new StubSequenceService());
            var partyService = new PartyService(db);

            await productService.CreateProductAsync(new ProductCreateDto
            {
                ProductCode = "SKU-1",
                ProductName = "Existing Item",
                GSTPercent = 18,
                PurchasePrice = 10,
                SalePrice = 20
            }, 1);

            var bulkService = new BulkImportService(db, productService, partyService, new StubAiModelProvider());
            var csv = "ProductName,ProductCode,GSTPercent,PurchasePrice,SalePrice\n" +
                      "existing item,SKU-NEW,18,10,20\n" +
                      "Fresh Item,SKU-2,18,12,24\n" +
                      "fresh item,SKU-3,18,12,24\n";

            var parsed = await bulkService.ParseAsync(
                1,
                "Product",
                Encoding.UTF8.GetBytes(csv),
                "items.csv",
                "text/csv");

            Assert.Equal(3, parsed.Rows.Count);
            Assert.True(parsed.Rows[0].IsDuplicate);
            Assert.False(parsed.Rows[1].IsDuplicate);
            Assert.True(parsed.Rows[2].IsDuplicate);

            var commit1 = await bulkService.CommitAsync(1, "admin", new BulkImportCommitRequestDto
            {
                EntityType = "Product",
                Rows = parsed.Rows
            });

            Assert.Equal(1, commit1.ImportedCount);
            Assert.Equal(2, commit1.SkippedCount);

            // Retry commit with same rows -> 0 imported, all 3 skipped
            var commit2 = await bulkService.CommitAsync(1, "admin", new BulkImportCommitRequestDto
            {
                EntityType = "Product",
                Rows = parsed.Rows
            });
            Assert.Equal(0, commit2.ImportedCount);
            Assert.Equal(3, commit2.SkippedCount);
        }

        [Fact]
        public async Task PartyAndBulkImport_AllowSharedMobileNumber_AcrossDistinctPartyNames()
        {
            await using var db = CreateDbContext();
            var productService = new ProductService(db, new StubSequenceService());
            var partyService = new PartyService(db);

            await partyService.CreatePartyAsync(new PartyCreateDto
            {
                CompanyId = 1,
                PartyName = "Shop Branch 1",
                PartyType = "Customer",
                MobileNo = "9876543210"
            }, "admin");

            var bulkService = new BulkImportService(db, productService, partyService, new StubAiModelProvider());
            var csv = "PartyName,MobileNo\n" +
                      "Shop Branch 2,9876543210\n" +
                      "Shop Branch 3,9876543210\n";

            var parsed = await bulkService.ParseAsync(
                1,
                "Customer",
                Encoding.UTF8.GetBytes(csv),
                "customers.csv",
                "text/csv");

            Assert.Equal(2, parsed.Rows.Count);
            Assert.All(parsed.Rows, r => Assert.False(r.IsDuplicate));

            var commit = await bulkService.CommitAsync(1, "admin", new BulkImportCommitRequestDto
            {
                EntityType = "Customer",
                Rows = parsed.Rows
            });

            Assert.Equal(2, commit.ImportedCount);
            Assert.Equal(0, commit.SkippedCount);
        }
    }
}
