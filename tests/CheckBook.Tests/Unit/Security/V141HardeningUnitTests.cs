using System;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Reflection;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using CheckBook.API.Controllers.Accounting;
using CheckBook.API.Controllers.Sales;
using CheckBook.API.Extensions;
using CheckBook.Application.Accounting.DTOs;
using CheckBook.Application.Accounting.Interfaces;
using CheckBook.Application.Common.Interfaces;
using CheckBook.Application.GST.DTOs;
using CheckBook.Application.Sales.DTOs;
using CheckBook.Application.Sales.Interfaces;
using CheckBook.Domain.AI;
using CheckBook.Domain.Accounting;
using CheckBook.Domain.Common;
using CheckBook.Domain.Common.Exceptions;
using CheckBook.Domain.Inventory;
using CheckBook.Domain.Masters;
using CheckBook.Domain.Sales;
using CheckBook.Infrastructure.AI;
using CheckBook.Infrastructure.Accounting.Services;
using CheckBook.Infrastructure.Authentication;
using CheckBook.Infrastructure.Common.Services;
using CheckBook.Infrastructure.GST;
using CheckBook.Infrastructure.Persistence;
using CheckBook.Infrastructure.Sales.Services;
using CheckBook.Tests.Safety;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using Xunit;

namespace CheckBook.Tests.Unit.Security
{
    public class V141HardeningUnitTests
    {
        private sealed class FakeSequenceService : ISequenceService
        {
            private int _seq;
            public Task<string> GetNextDocumentNumberAsync(int companyId, int financialYearId, string documentType, string yearName)
                => Task.FromResult($"{documentType}-{++_seq:0000}");
        }

        private static ApplicationDbContext CreateInMemoryDb(int companyId, string? dbName = null, string role = Roles.Admin)
        {
            var exec = new ExecutionContextImpl();
            exec.Initialize(companyId, 1, ActorType.User, "tester", role, true);
            var options = new DbContextOptionsBuilder<ApplicationDbContext>()
                .UseInMemoryDatabase(dbName ?? $"V141_{Guid.NewGuid():N}")
                .ConfigureWarnings(w => w.Ignore(InMemoryEventId.TransactionIgnoredWarning))
                .Options;
            return new ApplicationDbContext(options, exec);
        }

        [Fact]
        public void F01_VoucherController_ReverseVoucher_UsesRequireAccountantPolicy()
        {
            var method = typeof(VoucherController).GetMethod(nameof(VoucherController.ReverseVoucher));
            Assert.NotNull(method);
            var auth = method!.GetCustomAttribute<AuthorizeAttribute>();
            Assert.NotNull(auth);
            Assert.Equal("RequireAccountant", auth!.Policy);
        }

        [Fact]
        public async Task F04_TradeOrderAndRecurringInvoice_RejectCrossTenantOrInactiveWarehouse()
        {
            var dbName = $"V141_F04_{Guid.NewGuid():N}";
            await using (var setupDb = CreateInMemoryDb(1, dbName, Roles.SuperAdmin))
            {
                setupDb.Companies.AddRange(
                    new Company { Id = 1, CompanyCode = "C1", CompanyName = "Co1", StateCode = "24", IsActive = true },
                    new Company { Id = 2, CompanyCode = "C2", CompanyName = "Co2", StateCode = "24", IsActive = true });
                setupDb.FinancialYears.Add(new FinancialYear
                {
                    Id = 1,
                    CompanyId = 1,
                    YearName = "2026-27",
                    StartDate = new DateTime(2026, 4, 1, 0, 0, 0, DateTimeKind.Utc),
                    EndDate = new DateTime(2027, 3, 31, 0, 0, 0, DateTimeKind.Utc),
                    IsCurrent = true
                });
                var acc1 = new Account { Id = 1, CompanyId = 1, AccountCode = "CUST1", AccountName = "Cust 1", AccountGroup = "Sundry Debtors", IsActive = true };
                var party1 = new Party { Id = 1, CompanyId = 1, PartyName = "Buyer 1", AccountId = 1, StateCode = "24", IsActive = true };
                var prod1 = new Product { Id = 1, CompanyId = 1, ProductCode = "P1", ProductName = "Item 1", Unit = "PCS", SalePrice = 100m, GSTPercent = 18m, IsActive = true };
                var whOtherTenant = new Warehouse { Id = 20, CompanyId = 2, WarehouseCode = "W2", WarehouseName = "Tenant2 Wh", IsActive = true };
                var whInactive = new Warehouse { Id = 11, CompanyId = 1, WarehouseCode = "W1I", WarehouseName = "Inactive Wh", IsActive = false };
                setupDb.Accounts.Add(acc1);
                setupDb.Parties.Add(party1);
                setupDb.Products.Add(prod1);
                setupDb.Warehouses.AddRange(whOtherTenant, whInactive);
                await setupDb.SaveChangesAsync();
            }

            await using var db = CreateInMemoryDb(1, dbName);

            var orderSvc = new TradeOrderService(db, new FakeSequenceService(), new Mock<IInvoiceService>().Object);
            await Assert.ThrowsAsync<ArgumentException>(() => orderSvc.CreateOrderAsync(new TradeOrderCreateUpdateDto
            {
                OrderType = "SalesOrder",
                OrderDate = new DateTime(2026, 5, 1, 0, 0, 0, DateTimeKind.Utc),
                PartyId = 1,
                WarehouseId = 20,
                Items = [new TradeOrderItemCreateDto { ProductId = 1, Quantity = 1, Rate = 100, GSTPercent = 18 }]
            }, 1, "tester"));

            await Assert.ThrowsAsync<ArgumentException>(() => orderSvc.CreateOrderAsync(new TradeOrderCreateUpdateDto
            {
                OrderType = "SalesOrder",
                OrderDate = new DateTime(2026, 5, 1, 0, 0, 0, DateTimeKind.Utc),
                PartyId = 1,
                WarehouseId = 11,
                Items = [new TradeOrderItemCreateDto { ProductId = 1, Quantity = 1, Rate = 100, GSTPercent = 18 }]
            }, 1, "tester"));

            var recSvc = new RecurringInvoiceService(db, new Mock<IInvoiceService>().Object);
            await Assert.ThrowsAsync<ArgumentException>(() => recSvc.CreateAsync(1, new RecurringInvoiceCreateDto
            {
                TemplateName = "Monthly Rent",
                PartyId = 1,
                WarehouseId = 20,
                Frequency = "Monthly",
                Items = [new InvoiceItemCreateDto { ProductId = 1, Quantity = 1, Rate = 100, GSTPercent = 18 }]
            }));
        }

        [Fact]
        public async Task F06_InvoiceService_AlwaysPaginatesDefault100_AndControllerSetsHeaders()
        {
            await using var db = CreateInMemoryDb(1);
            var party = new Party { Id = 1, CompanyId = 1, PartyName = "Buyer", AccountId = 1, StateCode = "24", IsActive = true };
            db.Parties.Add(party);
            for (int i = 1; i <= 115; i++)
            {
                db.Invoices.Add(new Invoice
                {
                    Id = i,
                    CompanyId = 1,
                    FinancialYearId = 1,
                    PartyId = 1,
                    InvoiceType = "Sales",
                    InvoiceNo = $"INV-{i:0000}",
                    InvoiceDate = new DateTime(2026, 5, 1, 0, 0, 0, DateTimeKind.Utc).AddMinutes(i),
                    NetAmount = 100m,
                    GrossAmount = 100m,
                    TaxAmount = 0m
                });
            }
            await db.SaveChangesAsync();

            var invSvc = new InvoiceService(db, new FakeSequenceService(), new Mock<IPeriodLockService>().Object, new Mock<IAuditService>().Object);

            var defaultPage = await invSvc.GetInvoicesPagedAsync(1);
            Assert.Equal(100, defaultPage.Items.Count);
            Assert.Equal(115, defaultPage.TotalCount);
            Assert.True(defaultPage.HasMore);

            var page2 = await invSvc.GetInvoicesPagedAsync(1, page: 2, pageSize: 100);
            Assert.Equal(15, page2.Items.Count);
            Assert.Equal(115, page2.TotalCount);
            Assert.False(page2.HasMore);

            var clampedMax = await invSvc.GetInvoicesPagedAsync(1, page: 1, pageSize: 5000);
            Assert.Equal(500, clampedMax.PageSize);

            var ctrl = new InvoiceController(invSvc)
            {
                ControllerContext = new ControllerContext
                {
                    HttpContext = new DefaultHttpContext
                    {
                        User = new System.Security.Claims.ClaimsPrincipal(new System.Security.Claims.ClaimsIdentity(new[]
                        {
                            new System.Security.Claims.Claim("CompanyId", "1"),
                            new System.Security.Claims.Claim(System.Security.Claims.ClaimTypes.Role, Roles.Admin)
                        }, "Test"))
                    }
                }
            };
            var action = await ctrl.GetInvoices();
            Assert.IsType<OkObjectResult>(action);
            Assert.Equal("115", ctrl.Response.Headers["X-Total-Count"].ToString());
            Assert.Equal("1", ctrl.Response.Headers["X-Page"].ToString());
            Assert.Equal("100", ctrl.Response.Headers["X-Page-Size"].ToString());
            Assert.Equal("true", ctrl.Response.Headers["X-Has-More"].ToString());
        }

        [Fact]
        public async Task F08_BankStatementReconService_RejectsOversizedBase64BeforeDecoding_AndAttributeApplied()
        {
            var method = typeof(BankReconciliationController).GetMethod(nameof(BankReconciliationController.ImportStatement));
            Assert.NotNull(method);
            var limitAttr = method!.GetCustomAttribute<RequestSizeLimitAttribute>();
            Assert.NotNull(limitAttr);

            await using var db = CreateInMemoryDb(1);
            db.Accounts.Add(new Account { Id = 1, CompanyId = 1, AccountCode = "BANK1", AccountName = "Main Bank", AccountGroup = "Bank Accounts", IsActive = true });
            await db.SaveChangesAsync();

            var svc = new BankStatementReconService(db, new Mock<IVoucherService>().Object);

            // > 20,971,520 base64 chars represents > 15 MiB decoded binary
            string oversized = new string('A', 20_971_528);
            var ex = await Assert.ThrowsAsync<ValidationException>(() => svc.ImportStatementAsync(
                new BankStatementImportRequestDto
                {
                    BankAccountId = 1,
                    FileName = "big.csv",
                    ContentBase64 = oversized
                },
                1));

            Assert.Contains("15 MB", ex.Message, StringComparison.OrdinalIgnoreCase);
        }

        [Fact]
        public async Task F09_AiEndpointValidator_EnforcesServerOnlyDockerHost_AndBlocksMetadataOrTenantInternal()
        {
            // Tenant custom Ollama endpoint pointing at host.docker.internal is strictly blocked
            await Assert.ThrowsAsync<BusinessException>(() =>
                AiEndpointValidator.ValidateAndNormalizeAsync(
                    AiProviderType.Ollama,
                    "http://host.docker.internal:11434",
                    CancellationToken.None,
                    (_, _) => Task.FromResult(new[] { IPAddress.Parse("192.168.65.254") }),
                    allowServerLoopback: false,
                    allowServerDockerHost: false));

            // Server config (allowServerDockerHost: true) allows host.docker.internal with Docker RFC1918 IP
            var ok = await AiEndpointValidator.ValidateAndNormalizeAsync(
                AiProviderType.Ollama,
                "http://host.docker.internal:11434",
                CancellationToken.None,
                (_, _) => Task.FromResult(new[] { IPAddress.Parse("192.168.65.254") }),
                allowServerLoopback: true,
                allowServerDockerHost: true);
            Assert.Equal("http://host.docker.internal:11434", ok);

            // Metadata IP via DNS rebinding is STILL blocked even for host.docker.internal
            await Assert.ThrowsAsync<BusinessException>(() =>
                AiEndpointValidator.ValidateAndNormalizeAsync(
                    AiProviderType.Ollama,
                    "http://host.docker.internal:11434",
                    CancellationToken.None,
                    (_, _) => Task.FromResult(new[] { IPAddress.Parse("169.254.169.254") }),
                    allowServerLoopback: true,
                    allowServerDockerHost: true));

            // Direct RFC1918 IP literal remains blocked even with server Docker flag
            await Assert.ThrowsAsync<BusinessException>(() =>
                AiEndpointValidator.ValidateAndNormalizeAsync(
                    AiProviderType.Ollama,
                    "http://192.168.65.254:11434",
                    CancellationToken.None,
                    allowServerLoopback: true,
                    allowServerDockerHost: true));
        }

        [Fact]
        public void F10_TestDatabaseGuard_BlocksRemoteHostEvenWhenDatabaseNameMatches()
        {
            var ex = Assert.Throws<InvalidOperationException>(() =>
                TestDatabaseGuard.AssertIsolatedTestDatabase(
                    "Host=ep-remote.neon.tech;Port=5432;Database=checkbook_db_test;Username=prod;Password=topsecret_pw"));

            Assert.Contains("non-loopback", ex.Message, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("topsecret_pw", ex.Message, StringComparison.Ordinal);
        }

        [Fact]
        public async Task F15_AttachmentService_DerivesSafeContentTypeFromExtension_NeverSpoofedHeader()
        {
            await using var db = CreateInMemoryDb(1);
            var svc = new AttachmentService(db, Path.Combine(Path.GetTempPath(), $"att_{Guid.NewGuid():N}"), useDatabaseStorage: true);

            byte[] pdfBytes = Encoding.UTF8.GetBytes("%PDF-1.4\n%SafeContent");
            var uploaded = await svc.UploadAsync(1, "Invoice", 10, "bill.pdf", "text/html", pdfBytes, "tester");
            Assert.Equal("application/pdf", uploaded.ContentType);

            var dl = await svc.DownloadAsync(1, uploaded.Id);
            Assert.NotNull(dl);
            Assert.Equal("application/pdf", dl!.ContentType);

            // Legacy row with potentially dangerous ContentType and non-image/pdf extension falls back to octet-stream
            var legacy = new DocumentAttachment
            {
                CompanyId = 1,
                EntityType = "Invoice",
                EntityId = 10,
                FileName = "script.html",
                StoredFileName = "script.html",
                ContentType = "text/html",
                SizeBytes = 12,
                FileContent = Encoding.UTF8.GetBytes("<html></html>"),
                UploadedBy = "legacy",
                UploadedAtUtc = DateTime.UtcNow
            };
            db.DocumentAttachments.Add(legacy);
            await db.SaveChangesAsync();

            var legacyDl = await svc.DownloadAsync(1, legacy.Id);
            Assert.NotNull(legacyDl);
            Assert.Equal("application/octet-stream", legacyDl!.ContentType);
        }

        [Fact]
        public async Task EInvoice_MissingStateCodePincodeOrPlaceOfSupply_ThrowsWithoutMumbaiDefaults()
        {
            await using var db = CreateInMemoryDb(1);
            var company = new Company { Id = 1, CompanyCode = "C1", CompanyName = "Gujarat Co", Address = "101 MG Road", City = "Ahmedabad", GSTNo = "24AAAAA0000A1Z5", StateCode = "24", PinCode = string.Empty, IsActive = true };
            var party = new Party { Id = 1, CompanyId = 1, PartyName = "Buyer Co", AccountId = 1, GSTIN = "24AABCU9603R1ZM", StateCode = "24", Pincode = "380009", IsActive = true };
            var inv = new Invoice
            {
                Id = 1,
                CompanyId = 1,
                Company = company,
                PartyId = 1,
                Party = party,
                InvoiceType = "Sales",
                InvoiceNo = "INV-1",
                InvoiceDate = new DateTime(2026, 7, 1, 0, 0, 0, DateTimeKind.Utc),
                NetAmount = 118m,
                Items = [new InvoiceItem { Id = 1, CompanyId = 1, Quantity = 1, Rate = 100, TaxableAmount = 100, GSTPercent = 18 }]
            };
            db.Companies.Add(company);
            db.Parties.Add(party);
            db.Invoices.Add(inv);
            await db.SaveChangesAsync();

            var eInv = new EInvoiceService(db, new SandboxEInvoiceProvider());

            // 1. Missing Seller PinCode throws ValidationException instead of "400001"
            var exSellerPin = await Assert.ThrowsAsync<ValidationException>(() => eInv.GenerateEInvoiceAsync(1, 1, "tester"));
            Assert.Contains("Company.PinCode", exSellerPin.Message, StringComparison.Ordinal);

            // 2. Missing Seller StateCode throws ValidationException instead of "27"
            company.PinCode = "380001";
            company.StateCode = "";
            var exSellerState = await Assert.ThrowsAsync<ValidationException>(() => eInv.GenerateEInvoiceAsync(1, 1, "tester"));
            Assert.Contains("Company.StateCode", exSellerState.Message, StringComparison.Ordinal);

            // 3. Missing Buyer Pincode throws ValidationException instead of "400001"
            company.StateCode = "24";
            party.Pincode = "";
            var exBuyerPin = await Assert.ThrowsAsync<ValidationException>(() => eInv.GenerateEInvoiceAsync(1, 1, "tester"));
            Assert.Contains("Party.Pincode", exBuyerPin.Message, StringComparison.Ordinal);

            // 4. Missing Buyer StateCode throws ValidationException instead of "27"
            party.Pincode = "380009";
            party.StateCode = "";
            var exBuyerState = await Assert.ThrowsAsync<ValidationException>(() => eInv.GenerateEInvoiceAsync(1, 1, "tester"));
            Assert.Contains("Party.StateCode", exBuyerState.Message, StringComparison.Ordinal);

            // 5. Missing Seller Address throws ValidationException
            party.StateCode = "24";
            company.Address = "";
            var exSellerAddr = await Assert.ThrowsAsync<ValidationException>(() => eInv.GenerateEInvoiceAsync(1, 1, "tester"));
            Assert.Contains("Company.Address", exSellerAddr.Message, StringComparison.Ordinal);
            company.Address = "101 MG Road";

            // 6. Export LUT foreign buyer with StateCode "96" and blank Pincode succeeds without fabricated pincode
            party.StateCode = "96";
            party.Pincode = string.Empty;
            inv.IsExportLut = true;
            inv.LutNumber = "AD240426000123A";
            var exportRes = await eInv.GenerateEInvoiceAsync(1, 1, "tester");
            Assert.DoesNotContain("400001", exportRes.PayloadJson ?? string.Empty, StringComparison.Ordinal);
            Assert.Contains("\"Pos\": \"96\"", exportRes.PayloadJson ?? string.Empty, StringComparison.Ordinal);
        }
    }
}
