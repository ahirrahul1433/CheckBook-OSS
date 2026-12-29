using System;
using System.Collections.Generic;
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
using CheckBook.Application.Accounting.DTOs;
using CheckBook.Application.Accounting.Interfaces;
using CheckBook.Application.Dashboard.DTOs;
using CheckBook.Application.Dashboard.Interfaces;
using CheckBook.Application.Masters.Interfaces;
using CheckBook.Application.Reports.Accounting.DTOs;
using CheckBook.Application.Reports.Accounting.Interfaces;
using CheckBook.Application.Reports.Inventory.DTOs;
using CheckBook.Application.Reports.Inventory.Interfaces;
using CheckBook.Application.Reports.Purchase.DTOs;
using CheckBook.Application.Reports.Purchase.Interfaces;
using CheckBook.Application.Reports.Sales.DTOs;
using CheckBook.Application.Reports.Sales.Interfaces;
using CheckBook.Application.Reports.Taxation.DTOs;
using CheckBook.Application.Reports.Taxation.Interfaces;
using CheckBook.Domain.AI;
using CheckBook.Domain.Accounting;
using CheckBook.Domain.Masters;
using CheckBook.Infrastructure.AI;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Moq;
using Xunit;

namespace CheckBook.Tests.Integration.API
{
    public class Phase11CCopilotTests : IClassFixture<WebApplicationFactory<Program>>
    {
        private readonly WebApplicationFactory<Program> _factory;

        public Phase11CCopilotTests(WebApplicationFactory<Program> factory)
        {
            _factory = factory.WithIsolatedTestPostgres(configureExtraServices: services =>
            {
                services.AddScoped<IAiCopilotService>(_ =>
                    CreateCopilotWithMocks(9999, DateTime.UtcNow.Date).Service);
            });
        }

        private static (AiCopilotService Service, Mock<IDashboardService> Dash, Mock<IOutstandingService> Out, Mock<IExpiringStockService> Exp, Mock<IAiDraftService> Drafts) CreateCopilotWithMocks(
            int expectedCompanyId,
            DateTime businessDate,
            string? aiTextResponse = null)
        {
            var dash = new Mock<IDashboardService>();
            dash.Setup(x => x.GetDashboardInitAsync(expectedCompanyId, It.IsAny<DateTime>()))
                .ReturnsAsync(new DashboardInitDto
                {
                    Kpis = new DashboardKpiDto
                    {
                        TodaysSales = 12500m,
                        MonthlySales = 245000m,
                        Receivable = 85000m,
                        Payable = 32000m,
                        CashBalance = 18500m,
                        BankBalance = 142000m,
                        StockValue = 310000m,
                        NetProfit = 48750m
                    },
                    PendingActions = new DashboardPendingActionDto
                    {
                        UnpostedVouchers = 2,
                        OverdueReceivables = 1,
                        LowStock = 1,
                        ExpiringStockCount = 1,
                        PendingChequesCount = 3
                    },
                    InventoryAlerts = new List<DashboardInventoryAlertDto>
                    {
                        new() { ProductId = 1, ProductCode = "OIL-5L", ProductName = "Groundnut Oil 5L", CurrentStock = 3m, ReorderLevel = 10m }
                    }
                });

            var outSvc = new Mock<IOutstandingService>();
            outSvc.Setup(x => x.GetCustomerOutstandingAsync(expectedCompanyId, null, It.IsAny<DateTime?>(), null, true))
                .ReturnsAsync(new List<OutstandingDto>
                {
                    new() { InvoiceId = 10, InvoiceNo = "INV-010", InvoiceDate = businessDate.AddDays(-45), OutstandingAmount = 42000m }
                });
            outSvc.Setup(x => x.GetSupplierOutstandingAsync(expectedCompanyId, null, It.IsAny<DateTime?>(), null, true))
                .ReturnsAsync(new List<OutstandingDto>
                {
                    new() { InvoiceId = 20, InvoiceNo = "PUR-020", InvoiceDate = businessDate.AddDays(-10), OutstandingAmount = 32000m }
                });

            var expSvc = new Mock<IExpiringStockService>();
            expSvc.Setup(x => x.GetExpiringStockAsync(expectedCompanyId, 30))
                .ReturnsAsync(new List<ExpiringStockDto>
                {
                    new() { ProductId = 1, ProductName = "Groundnut Oil 5L", BatchNo = "B1", ExpiryDate = businessDate.AddDays(5), RemainingQty = 4m, DaysLeft = 5, Status = "ExpiringSoon" }
                });

            var tbSvc = new Mock<ITrialBalanceService>();
            tbSvc.Setup(x => x.GetTrialBalanceAsync(expectedCompanyId, It.IsAny<int>(), It.IsAny<DateTime?>()))
                .ReturnsAsync(new List<TrialBalanceRowDto>());

            var salesSvc = new Mock<ISalesReportService>();
            salesSvc.Setup(x => x.GetSalesSummaryAsync(expectedCompanyId, It.IsAny<DateTime>(), It.IsAny<DateTime>(), It.IsAny<string>()))
                .ReturnsAsync(new List<SalesSummaryDto>
                {
                    new() { Date = businessDate, InvoiceCount = 12, TotalNetAmount = 245000m }
                });

            var purchSvc = new Mock<IPurchaseReportService>();
            purchSvc.Setup(x => x.GetPurchaseSummaryAsync(expectedCompanyId, It.IsAny<DateTime>(), It.IsAny<DateTime>(), It.IsAny<string>()))
                .ReturnsAsync(new List<PurchaseSummaryDto>());

            var gstSvc = new Mock<IGstReportService>();
            gstSvc.Setup(x => x.GetGstr1SummaryAsync(expectedCompanyId, It.IsAny<int>(), It.IsAny<int>()))
                .ReturnsAsync(new Gstr1SummaryDto { InvoiceCount = 5, TotalTaxableValue = 100000m, TotalCGST = 9000m, TotalSGST = 9000m });
            gstSvc.Setup(x => x.GetGstr3bSummaryAsync(expectedCompanyId, It.IsAny<int>(), It.IsAny<int>()))
                .ReturnsAsync(new Gstr3bSummaryDto { OutwardCGST = 9000m, OutwardSGST = 9000m, EligibleItcCGST = 3000m, EligibleItcSGST = 3000m });

            var bankSvc = new Mock<IBankReconciliationService>();
            bankSvc.Setup(x => x.GetPendingChequesAsync(expectedCompanyId, null))
                .ReturnsAsync(new List<PendingChequeDto>
                {
                    new() { JournalId = 1, VoucherNo = "CHQ-1", Amount = 5000m },
                    new() { JournalId = 2, VoucherNo = "CHQ-2", Amount = 7000m },
                    new() { JournalId = 3, VoucherNo = "CHQ-3", Amount = 2000m }
                });

            var draftSvc = new Mock<IAiDraftService>();
            draftSvc.Setup(x => x.GetDraftsAsync(expectedCompanyId, AiDraftStatus.PendingReview, null, It.IsAny<CancellationToken>()))
                .ReturnsAsync(new List<AiDraftResponseDto>
                {
                    new() { Id = 1, CompanyId = expectedCompanyId, Status = AiDraftStatus.PendingReview },
                    new() { Id = 2, CompanyId = expectedCompanyId, Status = AiDraftStatus.PendingReview }
                });

            var fySvc = new Mock<IFinancialYearAdminService>();
            fySvc.Setup(x => x.GetFinancialYearsAsync(expectedCompanyId))
                .ReturnsAsync(new List<FinancialYear> { new() { Id = 1, CompanyId = expectedCompanyId, IsCurrent = true } });

            var aiProvider = new Mock<IAiModelProvider>();
            aiProvider.Setup(x => x.ProviderName).Returns("MockOffline");
            aiProvider.Setup(x => x.GenerateTextAsync(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<CancellationToken>()))
                .ReturnsAsync(aiTextResponse);

            var service = new AiCopilotService(
                dash.Object, outSvc.Object, expSvc.Object, tbSvc.Object,
                salesSvc.Object, purchSvc.Object, gstSvc.Object, bankSvc.Object,
                draftSvc.Object, fySvc.Object, aiProvider.Object);

            return (service, dash, outSvc, expSvc, draftSvc);
        }

        [Fact]
        public async Task GetInsightsAsync_DetectsAllActionableCategories_WithStrictCompanyIsolation()
        {
            const int companyId = 101;
            var bizDate = new DateTime(2026, 11, 29, 0, 0, 0, DateTimeKind.Utc);
            var (service, dash, outSvc, expSvc, drafts) = CreateCopilotWithMocks(companyId, bizDate);

            var result = await service.GetInsightsAsync(companyId, bizDate);

            Assert.Equal(2, result.PendingDraftsCount);
            Assert.Contains(result.Insights, i => i.Category == "Receivables" && i.Severity == "High");
            Assert.Contains(result.Insights, i => i.Category == "InventoryExpiry" && i.Severity == "High");
            Assert.Contains(result.Insights, i => i.Category == "LowStock");
            Assert.Contains(result.Insights, i => i.Category == "BankReconciliation");
            Assert.Contains(result.Insights, i => i.Category == "AiDraftInbox");

            dash.Verify(x => x.GetDashboardInitAsync(companyId, It.IsAny<DateTime>()), Times.Once);
            outSvc.Verify(x => x.GetCustomerOutstandingAsync(companyId, null, It.IsAny<DateTime?>(), null, true), Times.Once);
            expSvc.Verify(x => x.GetExpiringStockAsync(companyId, 30), Times.Once);
            drafts.Verify(x => x.GetDraftsAsync(companyId, AiDraftStatus.PendingReview, null, It.IsAny<CancellationToken>()), Times.Once);
        }

        [Fact]
        public async Task AskAsync_WhenAiOffline_FallsBackToDeterministicGroundedFacts_WithZeroHallucination()
        {
            const int companyId = 101;
            var bizDate = new DateTime(2026, 11, 29, 0, 0, 0, DateTimeKind.Utc);
            var (service, _, _, _, _) = CreateCopilotWithMocks(companyId, bizDate, aiTextResponse: null);

            var response = await service.AskAsync(
                new AiAskRequestDto { Question = "What are my sales, receivables, and bank balance?" },
                companyId,
                bizDate);

            Assert.Equal("Deterministic", response.ProviderUsed);
            Assert.Contains("245,000.00", response.Answer);
            Assert.Contains("42,000.00", response.Answer);
            Assert.Contains("142,000.00", response.Answer);
            Assert.Contains("IDashboardService.GetDashboardInitAsync", response.Citations);
            Assert.Contains("IOutstandingService.GetCustomerOutstandingAsync", response.Citations);

            using var doc = JsonDocument.Parse(response.GroundedFactsJson);
            Assert.Equal(245000m, doc.RootElement.GetProperty("monthlySales").GetDecimal());
            Assert.Equal(42000m, doc.RootElement.GetProperty("receivableTotal").GetDecimal());
            Assert.Equal(142000m, doc.RootElement.GetProperty("bankBalance").GetDecimal());
        }

        [Fact]
        public async Task CopilotEndpoints_EnforceAuth_AndReturn200ForViewer()
        {
            var unauthClient = _factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
            var unauthInsights = await unauthClient.GetAsync("/api/ai/insights");
            Assert.Equal(HttpStatusCode.Unauthorized, unauthInsights.StatusCode);

            var unauthAsk = await unauthClient.PostAsJsonAsync("/api/ai/ask", new AiAskRequestDto { Question = "sales" });
            Assert.Equal(HttpStatusCode.Unauthorized, unauthAsk.StatusCode);

            var viewerClient = _factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
            viewerClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue(TestAuthHandler.DefaultScheme);
            viewerClient.DefaultRequestHeaders.Add("X-Test-Role", "Viewer");

            var okInsights = await viewerClient.GetAsync("/api/ai/insights");
            Assert.Equal(HttpStatusCode.OK, okInsights.StatusCode);

            var okAsk = await viewerClient.PostAsJsonAsync("/api/ai/ask", new AiAskRequestDto { Question = "pending drafts" });
            Assert.Equal(HttpStatusCode.OK, okAsk.StatusCode);
        }
    }
}
