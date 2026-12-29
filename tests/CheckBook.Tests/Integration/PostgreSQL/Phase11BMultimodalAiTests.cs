using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using CheckBook.API;
using CheckBook.Application.AI;
using CheckBook.Application.AI.DTOs;
using CheckBook.Application.Sales.DTOs;
using CheckBook.Domain.AI;
using CheckBook.Domain.Accounting;
using CheckBook.Domain.Common.Exceptions;
using CheckBook.Domain.Inventory;
using CheckBook.Domain.Masters;
using CheckBook.Domain.Sales;
using CheckBook.Infrastructure.AI;
using CheckBook.Infrastructure.Accounting.Services;
using CheckBook.Infrastructure.Persistence;
using CheckBook.Infrastructure.Persistence.Services;
using CheckBook.Infrastructure.Sales.Services;
using CheckBook.Tests.Integration.API;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace CheckBook.Tests.Integration.PostgreSQL
{
    public class Phase11BMultimodalAiTests : PostgreSQLIntegrationTestBase
    {
        private static int GenerateCompanyId() => GenerateUniqueCompanyId();

        private sealed class FakeAiModelProvider : IAiModelProvider
        {
            public string? JsonResponse { get; set; }
            public string? MultimodalJsonResponse { get; set; }
            public string ProviderName => "FakeTestProvider";

            public Task<string?> GenerateJsonAsync(string systemPrompt, string userPrompt, CancellationToken ct = default)
                => Task.FromResult(JsonResponse);

            public Task<string?> GenerateTextAsync(string systemPrompt, string userPrompt, CancellationToken ct = default)
                => Task.FromResult<string?>(null);

            public Task<string?> GenerateMultimodalJsonAsync(string systemPrompt, string userPrompt, byte[] mediaBytes, string mimeType, CancellationToken ct = default)
                => Task.FromResult(MultimodalJsonResponse);
        }

        private sealed class DummyHttpClientFactory : IHttpClientFactory
        {
            public HttpClient CreateClient(string name) => new HttpClient();
        }

        private async Task<(int FyId, int WarehouseId, int CustomerId, int SupplierId, int ProductId)> SetupCompanyForInvoicesAsync(
            ApplicationDbContext context,
            int companyId)
        {
            context.Companies.Add(new Company
            {
                Id = companyId,
                CompanyCode = $"AI11B{companyId}",
                CompanyName = $"AI 11B Co {companyId}",
                Address = "Test",
                StateCode = "27",
                GSTNo = "27AAAAA0000A1Z5",
                IsActive = true
            });

            var fy = new FinancialYear
            {
                CompanyId = companyId,
                YearName = $"FY-{DateTime.UtcNow.Year}",
                StartDate = new DateTime(DateTime.UtcNow.Year, 1, 1, 0, 0, 0, DateTimeKind.Utc),
                EndDate = new DateTime(DateTime.UtcNow.Year, 12, 31, 23, 59, 59, DateTimeKind.Utc),
                IsCurrent = true,
                IsClosed = false
            };
            context.FinancialYears.Add(fy);

            var wh = new Warehouse
            {
                CompanyId = companyId,
                WarehouseCode = "MAIN",
                WarehouseName = "Main Warehouse",
                IsActive = true
            };
            context.Warehouses.Add(wh);

            var seedSvc = new AccountSeedService(context);
            await seedSvc.SeedDefaultAccountsAsync(companyId);
            await context.SaveChangesAsync();

            var arAcc = await context.Accounts.FirstAsync(a => a.CompanyId == companyId && a.AccountCode == "AST004");
            var apAcc = await context.Accounts.FirstAsync(a => a.CompanyId == companyId && a.AccountCode == "LIA001");

            var customer = new Party
            {
                CompanyId = companyId,
                AccountId = arAcc.Id,
                PartyName = "Patel Kirana Store",
                PartyType = "Customer",
                MobileNo = "9876543210",
                StateCode = "27",
                IsActive = true
            };
            var supplier = new Party
            {
                CompanyId = companyId,
                AccountId = apAcc.Id,
                PartyName = "Gujarat Agro Distributors",
                PartyType = "Supplier",
                GSTIN = "27BBBBB1111B1Z9",
                MobileNo = "9123456780",
                StateCode = "27",
                IsActive = true
            };
            context.Parties.AddRange(customer, supplier);

            var product = new Product
            {
                CompanyId = companyId,
                ProductCode = "OIL-5L",
                ProductName = "Groundnut Oil 5L",
                Unit = "TIN",
                PurchasePrice = 800m,
                SalePrice = 950m,
                GSTPercent = 5m,
                IsStockItem = true,
                IsActive = true
            };
            context.Products.Add(product);
            await context.SaveChangesAsync();

            return (fy.Id, wh.Id, customer.Id, supplier.Id, product.Id);
        }

        private static AiDraftService CreateDraftService(ApplicationDbContext context, IAiModelProvider provider)
        {
            var seq = new SequenceService(context);
            var periodLock = new PeriodLockService(context);
            var voucherService = new VoucherService(context, seq, periodLock);
            var invoiceService = new InvoiceService(context, seq, periodLock, new CheckBook.Tests.Unit.Services.MockAuditService());
            return new AiDraftService(context, voucherService, invoiceService, provider);
        }

        [Fact]
        public async Task IngestCallAudio_ValidatesLimits_MatchesCallerPhone_HandlesAmbiguous_AndEnforcesDedup()
        {
            var companyId = GenerateCompanyId();
            var execCtx = CreateExecutionContext(companyId);
            await using var context = GetDbContext(execCtx);
            var (_, _, customerId, _, productId) = await SetupCompanyForInvoicesAsync(context, companyId);

            var fakeAi = new FakeAiModelProvider
            {
                MultimodalJsonResponse = """
                {
                  "isOrder": true,
                  "partyHint": "some unclear voice",
                  "summary": "Customer ordered 4 tins of Groundnut Oil 5L",
                  "items": [{ "productHint": "Groundnut Oil 5L", "quantity": 4 }]
                }
                """
            };
            var service = CreateDraftService(context, fakeAi);

            // 1. Reject > 15 MB
            var oversized = new byte[(15 * 1024 * 1024) + 1];
            await Assert.ThrowsAsync<BusinessException>(() =>
                service.IngestCallAudioAsync(new CallAudioIngestDto
                {
                    AudioBytes = oversized,
                    MimeType = "audio/mpeg",
                    CallerPhone = "+91-9876543210"
                }, companyId, "op1"));

            // 2. Reject invalid mime type
            await Assert.ThrowsAsync<BusinessException>(() =>
                service.IngestCallAudioAsync(new CallAudioIngestDto
                {
                    AudioBytes = new byte[] { 1, 2, 3, 4 },
                    MimeType = "application/x-msdownload",
                    CallerPhone = "9876543210"
                }, companyId, "op1"));

            // 3. Valid order audio matches CallerPhone -> SalesInvoice draft
            var audioBytes = new byte[] { 10, 20, 30, 40, 50 };
            var draft = await service.IngestCallAudioAsync(new CallAudioIngestDto
            {
                AudioBytes = audioBytes,
                MimeType = "audio/ogg; codecs=opus",
                CallerPhone = "+91 98765 43210"
            }, companyId, "op1");

            Assert.Equal(AiDraftSourceType.CallAudio, draft.SourceType);
            Assert.Equal(AiDraftTargetType.SalesInvoice, draft.TargetType);
            Assert.Equal(AiDraftStatus.PendingReview, draft.Status);
            Assert.Equal(customerId, draft.MatchedPartyId);

            var invDto = JsonSerializer.Deserialize<InvoiceCreateDto>(draft.PayloadJson)!;
            Assert.Equal("Sales", invDto.InvoiceType);
            Assert.Equal(customerId, invDto.PartyId);
            Assert.Single(invDto.Items);
            Assert.Equal(productId, invDto.Items[0].ProductId);
            Assert.Equal(4m, invDto.Items[0].Quantity);

            // 4. Duplicate SourceHash blocked
            await Assert.ThrowsAsync<BusinessException>(() =>
                service.IngestCallAudioAsync(new CallAudioIngestDto
                {
                    AudioBytes = audioBytes,
                    MimeType = "audio/ogg",
                    CallerPhone = "9876543210"
                }, companyId, "op1"));

            // 5. Non-order call -> AmbiguousReview
            fakeAi.MultimodalJsonResponse = """
            {
              "isOrder": false,
              "summary": "Personal greeting call, no items ordered.",
              "items": []
            }
            """;
            var ambiguous = await service.IngestCallAudioAsync(new CallAudioIngestDto
            {
                AudioBytes = new byte[] { 99, 98, 97, 96 },
                MimeType = "audio/mp3",
                CallerPhone = "9876543210"
            }, companyId, "op1");

            Assert.Equal(AiDraftTargetType.AmbiguousReview, ambiguous.TargetType);
            Assert.Equal("{}", ambiguous.PayloadJson);
            await Assert.ThrowsAsync<BusinessException>(() =>
                service.ApproveDraftAsync(ambiguous.Id, companyId, "acc1"));
        }

        [Fact]
        public async Task IngestOrderText_DeterministicFallback_CreatesSalesInvoiceDraft()
        {
            var companyId = GenerateCompanyId();
            var execCtx = CreateExecutionContext(companyId);
            await using var context = GetDbContext(execCtx);
            var (_, _, customerId, _, productId) = await SetupCompanyForInvoicesAsync(context, companyId);

            // Fake AI returns null -> exercises deterministic regex fallback
            var service = CreateDraftService(context, new FakeAiModelProvider { JsonResponse = null });

            var draft = await service.IngestOrderTextAsync(new OrderTextIngestDto
            {
                RawText = "5 pcs Groundnut Oil 5L",
                CallerPhone = "9876543210"
            }, companyId, "op1");

            Assert.Equal(AiDraftSourceType.OrderText, draft.SourceType);
            Assert.Equal(AiDraftTargetType.SalesInvoice, draft.TargetType);
            Assert.Equal(customerId, draft.MatchedPartyId);

            var invDto = JsonSerializer.Deserialize<InvoiceCreateDto>(draft.PayloadJson)!;
            Assert.Single(invDto.Items);
            Assert.Equal(productId, invDto.Items[0].ProductId);
            Assert.Equal(5m, invDto.Items[0].Quantity);
        }

        [Fact]
        public async Task IngestBillImage_MatchesGstinSupplier_AndBlocksDuplicateBillNo()
        {
            var companyId = GenerateCompanyId();
            var execCtx = CreateExecutionContext(companyId);
            await using var context = GetDbContext(execCtx);
            var (_, _, _, supplierId, productId) = await SetupCompanyForInvoicesAsync(context, companyId);

            var fakeAi = new FakeAiModelProvider
            {
                MultimodalJsonResponse = """
                {
                  "isOrder": true,
                  "supplierName": "Gujarat Agro",
                  "supplierGstin": "27BBBBB1111B1Z9",
                  "billNo": "BILL-2026-001",
                  "billDate": "2026-11-29",
                  "summary": "Purchase bill for 10 tins Groundnut Oil 5L",
                  "items": [
                    {
                      "productName": "Groundnut Oil 5L",
                      "quantity": 10,
                      "rate": 790,
                      "discount": 50,
                      "batchNo": "BATCH-NOV-01",
                      "expiryDate": "2027-11-29"
                    }
                  ]
                }
                """
            };
            var service = CreateDraftService(context, fakeAi);

            var draft = await service.IngestBillImageAsync(new BillImageIngestDto
            {
                FileBytes = new byte[] { 1, 3, 5, 7, 9 },
                MimeType = "image/jpeg",
                FileName = "bill1.jpg"
            }, companyId, "op1");

            Assert.Equal(AiDraftSourceType.BillImage, draft.SourceType);
            Assert.Equal(AiDraftTargetType.PurchaseInvoice, draft.TargetType);
            Assert.Equal("BILL-2026-001", draft.ExternalReference);
            Assert.Equal(supplierId, draft.MatchedPartyId);

            var invDto = JsonSerializer.Deserialize<InvoiceCreateDto>(draft.PayloadJson)!;
            Assert.Equal("Purchase", invDto.InvoiceType);
            Assert.Equal(supplierId, invDto.PartyId);
            Assert.Equal(productId, invDto.Items[0].ProductId);
            Assert.Equal(10m, invDto.Items[0].Quantity);
            Assert.Equal(790m, invDto.Items[0].Rate);
            Assert.Equal("BATCH-NOV-01", invDto.Items[0].BatchNo);

            // Different image bytes, same Bill No -> blocked
            await Assert.ThrowsAsync<BusinessException>(() =>
                service.IngestBillImageAsync(new BillImageIngestDto
                {
                    FileBytes = new byte[] { 2, 4, 6, 8, 10 },
                    MimeType = "application/pdf",
                    FileName = "bill1.pdf"
                }, companyId, "op1"));
        }

        [Fact]
        public async Task ApproveInvoiceDrafts_PostgreSqlAtomicCommit_AndRollbackOnInsufficientStock()
        {
            var companyId = GenerateCompanyId();
            var execCtx = CreateExecutionContext(companyId);
            await using var context = GetDbContext(execCtx);
            await SetupCompanyForInvoicesAsync(context, companyId);

            var fakeAi = new FakeAiModelProvider();
            var service = CreateDraftService(context, fakeAi);

            // 1. Sales order BEFORE any stock exists -> Approve MUST fail and rollback cleanly
            fakeAi.JsonResponse = """
            {
              "isOrder": true,
              "partyHint": "Patel Kirana Store",
              "summary": "Order 3 tins",
              "items": [{ "productHint": "Groundnut Oil 5L", "quantity": 3 }]
            }
            """;
            var salesDraft = await service.IngestOrderTextAsync(new OrderTextIngestDto
            {
                RawText = "3 Groundnut Oil 5L",
                CallerPhone = "9876543210"
            }, companyId, "op1");

            await Assert.ThrowsAsync<InvalidOperationException>(() =>
                service.ApproveDraftAsync(salesDraft.Id, companyId, "acc1"));

            await using (var verifyRollbackCtx = GetDbContext(execCtx))
            {
                var reloadedSales = await verifyRollbackCtx.AiDraftSuggestions.FirstAsync(x => x.Id == salesDraft.Id);
                Assert.Equal(AiDraftStatus.PendingReview, reloadedSales.Status);
                Assert.Null(reloadedSales.CreatedEntityId);
                Assert.Empty(await verifyRollbackCtx.Invoices.Where(i => i.CompanyId == companyId).ToListAsync());
            }

            // 2. Purchase bill draft -> Approve creates real Invoice + InventoryLayer + Journal
            fakeAi.MultimodalJsonResponse = """
            {
              "isOrder": true,
              "supplierGstin": "27BBBBB1111B1Z9",
              "billNo": "BILL-STOCK-101",
              "summary": "10 tins purchase",
              "items": [{ "productName": "Groundnut Oil 5L", "quantity": 10, "rate": 800, "batchNo": "B101", "expiryDate": "2027-12-31" }]
            }
            """;
            var purchaseDraft = await service.IngestBillImageAsync(new BillImageIngestDto
            {
                FileBytes = new byte[] { 11, 22, 33, 44 },
                MimeType = "image/png"
            }, companyId, "op1");

            var approvedPurchase = await service.ApproveDraftAsync(purchaseDraft.Id, companyId, "acc1");
            Assert.Equal(AiDraftStatus.Approved, approvedPurchase.Status);
            Assert.Equal("Invoice", approvedPurchase.CreatedEntityType);
            Assert.NotNull(approvedPurchase.CreatedEntityId);

            // 3. Now Sales order approval succeeds with real FIFO consumption + Journal
            var approvedSales = await service.ApproveDraftAsync(salesDraft.Id, companyId, "acc1");
            Assert.Equal(AiDraftStatus.Approved, approvedSales.Status);
            Assert.Equal("Invoice", approvedSales.CreatedEntityType);
            Assert.NotNull(approvedSales.CreatedEntityId);

            await using var verifyCtx = GetDbContext(execCtx);
            var layers = await verifyCtx.InventoryLayers.Where(l => l.CompanyId == companyId).ToListAsync();
            Assert.Single(layers);
            Assert.Equal(7m, layers[0].RemainingQty);

            var journals = await verifyCtx.Journals.Where(j => j.CompanyId == companyId && j.Status == JournalStatus.Posted).ToListAsync();
            Assert.Equal(2, journals.Count);
        }

        [Fact]
        public async Task HybridAiModelProvider_AllowExternalProviderFalse_BlocksMultimodalExternalCall()
        {
            var config = new ConfigurationBuilder()
                .AddInMemoryCollection(new Dictionary<string, string?>
                {
                    ["Ai:PrimaryProvider"] = "Gemini",
                    ["Ai:AllowExternalProvider"] = "false",
                    ["Ai:GeminiApiKey"] = "fake-key-should-never-be-used",
                    ["Ai:GeminiModel"] = "gemini-3.5-flash-lite"
                })
                .Build();

            var provider = new HybridAiModelProvider(
                new DummyHttpClientFactory(),
                config,
                NullLogger<HybridAiModelProvider>.Instance);

            await Assert.ThrowsAsync<BusinessException>(() =>
                provider.GenerateMultimodalJsonAsync("sys", "user", new byte[] { 1, 2, 3 }, "audio/mpeg"));
        }
    }

    public class Phase11BMultimodalAuthTests : IClassFixture<WebApplicationFactory<Program>>
    {
        private readonly WebApplicationFactory<Program> _factory;

        public Phase11BMultimodalAuthTests(WebApplicationFactory<Program> factory)
        {
            _factory = factory.WithIsolatedTestPostgres();
        }

        private HttpClient CreateClientWithRole(string role)
        {
            var client = _factory.CreateClient(new WebApplicationFactoryClientOptions
            {
                AllowAutoRedirect = false
            });
            client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue(TestAuthHandler.DefaultScheme);
            client.DefaultRequestHeaders.Add("X-Test-Role", role);
            return client;
        }

        [Fact]
        public async Task MultimodalEndpoints_Viewer_GetsForbidden()
        {
            var viewer = CreateClientWithRole("Viewer");

            var orderRes = await viewer.PostAsJsonAsync("/api/ai/ingest/order-text", new OrderTextIngestDto { RawText = "5 oil" });
            Assert.Equal(HttpStatusCode.Forbidden, orderRes.StatusCode);

            using var audioContent = new MultipartFormDataContent();
            audioContent.Add(new ByteArrayContent(new byte[] { 1, 2, 3 }), "File", "test.mp3");
            var audioRes = await viewer.PostAsync("/api/ai/ingest/call-audio", audioContent);
            Assert.Equal(HttpStatusCode.Forbidden, audioRes.StatusCode);

            using var billContent = new MultipartFormDataContent();
            billContent.Add(new ByteArrayContent(new byte[] { 1, 2, 3 }), "File", "bill.jpg");
            var billRes = await viewer.PostAsync("/api/ai/ingest/bill-image", billContent);
            Assert.Equal(HttpStatusCode.Forbidden, billRes.StatusCode);
        }
    }
}
