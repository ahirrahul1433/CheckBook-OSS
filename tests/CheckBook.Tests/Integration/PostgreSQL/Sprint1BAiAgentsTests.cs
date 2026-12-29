using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using CheckBook.Application.AI;
using CheckBook.Application.AI.DTOs;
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
using CheckBook.Domain.Accounting;
using CheckBook.Domain.AI;
using CheckBook.Domain.Inventory;
using CheckBook.Domain.Masters;
using CheckBook.Domain.Sales;
using CheckBook.Infrastructure.Accounting.Services;
using CheckBook.Infrastructure.AI;
using CheckBook.Infrastructure.Persistence;
using CheckBook.Infrastructure.Persistence.Services;
using CheckBook.Infrastructure.Sales.Services;
using Microsoft.EntityFrameworkCore;
using Moq;
using Xunit;

namespace CheckBook.Tests.Integration.PostgreSQL
{
    [Trait("Category", "Integration")]
    [Trait("Category", "PostgreSQL")]
    public class Sprint1BAiAgentsTests : PostgreSQLIntegrationTestBase
    {
        private sealed class NullAiProvider : IAiModelProvider
        {
            public string ProviderName => "Deterministic";
            public Task<string?> GenerateJsonAsync(string systemPrompt, string userPrompt, CancellationToken ct = default) => Task.FromResult<string?>(null);
            public Task<string?> GenerateTextAsync(string systemPrompt, string userPrompt, CancellationToken ct = default) => Task.FromResult<string?>(null);
            public Task<string?> GenerateMultimodalJsonAsync(string systemPrompt, string userPrompt, byte[] mediaBytes, string mimeType, CancellationToken ct = default) => Task.FromResult<string?>(null);
        }

        [Fact]
        public async Task IngestBankStatementCsv_MatchesParty_CreatesDraft_And_Deduplicates()
        {
            var rnd = new Random(Guid.NewGuid().GetHashCode());
            int companyId = rnd.Next(100000, 999999);
            var ctx = CreateExecutionContext(companyId);
            using var db = GetDbContext(ctx);

            db.Companies.Add(new Company
            {
                Id = companyId,
                CompanyCode = "BS" + Guid.NewGuid().ToString("N")[..6].ToUpperInvariant(),
                CompanyName = "BankStmt Co",
                StateCode = "24",
                IsActive = true
            });
            db.FinancialYears.Add(new FinancialYear
            {
                CompanyId = companyId,
                StartDate = DateTime.UtcNow.AddDays(-60),
                EndDate = DateTime.UtcNow.AddDays(300),
                IsClosed = false,
                IsCurrent = true
            });
            var bankAcc = new Account { CompanyId = companyId, AccountCode = "AST002", AccountName = "HDFC Bank", AccountGroup = "Asset", IsActive = true };
            var custAcc = new Account { CompanyId = companyId, AccountCode = "AST101", AccountName = "Patel Traders", AccountGroup = "Asset", IsActive = true };
            db.Accounts.AddRange(bankAcc, custAcc);
            await db.SaveChangesAsync();

            var party = new Party
            {
                CompanyId = companyId,
                AccountId = custAcc.Id,
                PartyName = "Patel Traders",
                PartyType = "Customer",
                MobileNo = "9876543210",
                StateCode = "24",
                IsActive = true
            };
            db.Parties.Add(party);
            await db.SaveChangesAsync();

            var seq = new SequenceService(db);
            var lockSvc = new PeriodLockService(db);
            var voucherSvc = new VoucherService(db, seq, lockSvc);
            var invoiceSvc = new InvoiceService(db, seq, lockSvc, new Mock<CheckBook.Application.Common.Interfaces.IAuditService>().Object);
            var draftSvc = new AiDraftService(db, voucherSvc, invoiceSvc, new NullAiProvider());

            var csv = """
                Date,Narration,Debit,Credit,Ref
                2026-12-01,UPI/Patel Traders/9876543210,,15000.00,UTR1001
                2026-12-01,UNKNOWN ATM WITHDRAWAL,2000.00,,UTR1002
                """;
            var bytes = Encoding.UTF8.GetBytes(csv);

            var res1 = await draftSvc.IngestBankStatementAsync(
                new BankStatementIngestDto { FileBytes = bytes, FileName = "stmt.csv", MimeType = "text/csv" },
                companyId,
                "admin");

            Assert.Equal(2, res1.CreatedCount);
            Assert.Equal(0, res1.DuplicateCount);
            Assert.Equal(1, res1.AmbiguousCount);
            Assert.Contains(res1.Drafts, d => d.TargetType == AiDraftTargetType.ReceiptVoucher && d.MatchedPartyId == party.Id);
            Assert.Contains(res1.Drafts, d => d.TargetType == AiDraftTargetType.AmbiguousReview);

            // Second upload of identical CSV must deduplicate both rows
            var res2 = await draftSvc.IngestBankStatementAsync(
                new BankStatementIngestDto { FileBytes = bytes, FileName = "stmt.csv", MimeType = "text/csv" },
                companyId,
                "admin");

            Assert.Equal(0, res2.CreatedCount);
            Assert.Equal(2, res2.DuplicateCount);
        }

        [Fact]
        public async Task GetAnomalies_Detects_DuplicatePurchase_And_NegativeStock()
        {
            var rnd = new Random(Guid.NewGuid().GetHashCode());
            int companyId = rnd.Next(100000, 999999);
            var ctx = CreateExecutionContext(companyId);
            using var db = GetDbContext(ctx);

            db.Companies.Add(new Company
            {
                Id = companyId,
                CompanyCode = "AN" + Guid.NewGuid().ToString("N")[..6].ToUpperInvariant(),
                CompanyName = "Anomaly Co",
                StateCode = "24",
                IsActive = true
            });
            var fy = new FinancialYear
            {
                CompanyId = companyId,
                StartDate = DateTime.UtcNow.AddDays(-60),
                EndDate = DateTime.UtcNow.AddDays(300),
                IsClosed = false,
                IsCurrent = true
            };
            db.FinancialYears.Add(fy);
            var suppAcc = new Account { CompanyId = companyId, AccountCode = "LIA101", AccountName = "Supplier A", AccountGroup = "Liability", IsActive = true };
            db.Accounts.Add(suppAcc);
            await db.SaveChangesAsync();

            var supplier = new Party
            {
                CompanyId = companyId,
                AccountId = suppAcc.Id,
                PartyName = "Khodiyar Oil Mill",
                PartyType = "Supplier",
                StateCode = "24",
                IsActive = true
            };
            db.Parties.Add(supplier);
            db.Products.Add(new Product
            {
                CompanyId = companyId,
                ProductName = "Negative Stock Item",
                ProductCode = "NEG-1",
                Unit = "PCS",
                IsStockItem = true,
                CurrentStock = -4m,
                IsActive = true
            });
            await db.SaveChangesAsync();

            var d1 = DateTime.UtcNow.Date.AddDays(-2);
            db.Invoices.AddRange(
                new Invoice { CompanyId = companyId, FinancialYearId = fy.Id, PartyId = supplier.Id, InvoiceType = "Purchase", InvoiceNo = "PUR-001", InvoiceDate = d1, NetAmount = 25000m, CreatedAt = DateTime.UtcNow },
                new Invoice { CompanyId = companyId, FinancialYearId = fy.Id, PartyId = supplier.Id, InvoiceType = "Purchase", InvoiceNo = "PUR-002", InvoiceDate = d1.AddDays(1), NetAmount = 25000m, CreatedAt = DateTime.UtcNow }
            );
            await db.SaveChangesAsync();

            var copilot = CreateMinimalCopilot(db);
            var anomalies = await copilot.GetAnomaliesAsync(companyId);

            Assert.Contains(anomalies, a => a.Category == "DuplicatePurchase" && a.Severity == "High");
            Assert.Contains(anomalies, a => a.Category == "NegativeStock" && a.Severity == "High");
        }

        [Fact]
        public async Task AskAsync_Populates_VerifiedLinks_CheckBookAssure()
        {
            var rnd = new Random(Guid.NewGuid().GetHashCode());
            int companyId = rnd.Next(100000, 999999);
            var ctx = CreateExecutionContext(companyId);
            using var db = GetDbContext(ctx);

            var copilot = CreateMinimalCopilot(db);
            var res = await copilot.AskAsync(
                new AiAskRequestDto { Question = "What are my sales and outstanding receivables?" },
                companyId,
                DateTime.UtcNow.Date);

            Assert.Contains(res.VerifiedLinks, l => l.RouteKey == "reports:sales");
            Assert.Contains(res.VerifiedLinks, l => l.RouteKey == "reports:outstanding");
        }

        private static AiCopilotService CreateMinimalCopilot(ApplicationDbContext db)
        {
            var dash = new Mock<IDashboardService>();
            dash.Setup(x => x.GetDashboardInitAsync(It.IsAny<int>(), It.IsAny<DateTime>()))
                .ReturnsAsync(new DashboardInitDto());

            var outSvc = new Mock<IOutstandingService>();
            outSvc.Setup(x => x.GetCustomerOutstandingAsync(It.IsAny<int>(), null, It.IsAny<DateTime?>(), null, true))
                .ReturnsAsync([]);
            outSvc.Setup(x => x.GetSupplierOutstandingAsync(It.IsAny<int>(), null, It.IsAny<DateTime?>(), null, true))
                .ReturnsAsync([]);

            var salesSvc = new Mock<ISalesReportService>();
            salesSvc.Setup(x => x.GetSalesSummaryAsync(It.IsAny<int>(), It.IsAny<DateTime>(), It.IsAny<DateTime>(), It.IsAny<string>()))
                .ReturnsAsync(new List<SalesSummaryDto>());

            return new AiCopilotService(
                dash.Object,
                outSvc.Object,
                new Mock<IExpiringStockService>().Object,
                new Mock<ITrialBalanceService>().Object,
                salesSvc.Object,
                new Mock<IPurchaseReportService>().Object,
                new Mock<IGstReportService>().Object,
                new Mock<IBankReconciliationService>().Object,
                new Mock<IAiDraftService>().Object,
                new Mock<IFinancialYearAdminService>().Object,
                new NullAiProvider(),
                db);
        }
    }
}
