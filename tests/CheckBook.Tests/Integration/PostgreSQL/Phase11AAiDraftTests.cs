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
using CheckBook.Application.Accounting.DTOs;
using CheckBook.Domain.AI;
using CheckBook.Domain.Accounting;
using CheckBook.Domain.Common.Exceptions;
using CheckBook.Domain.Masters;
using CheckBook.Domain.Sales;
using CheckBook.Domain.Taxation;
using CheckBook.Infrastructure.AI;
using CheckBook.Infrastructure.Accounting.Services;
using CheckBook.Infrastructure.Audit;
using CheckBook.Infrastructure.Persistence;
using CheckBook.Infrastructure.Persistence.Services;
using CheckBook.Infrastructure.Sales.Services;
using CheckBook.Tests.Integration.API;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace CheckBook.Tests.Integration.PostgreSQL
{
    public class Phase11AAiDraftTests : PostgreSQLIntegrationTestBase
    {
        private static int GenerateCompanyId() => GenerateUniqueCompanyId();

        private sealed class DeterministicOnlyAiProvider : IAiModelProvider
        {
            public string ProviderName => "DeterministicTest";
            public Task<string?> GenerateJsonAsync(string systemPrompt, string userPrompt, CancellationToken ct = default)
                => Task.FromResult<string?>(null);
            public Task<string?> GenerateTextAsync(string systemPrompt, string userPrompt, CancellationToken ct = default)
                => Task.FromResult<string?>(null);
            public Task<string?> GenerateMultimodalJsonAsync(string systemPrompt, string userPrompt, byte[] mediaBytes, string mimeType, CancellationToken ct = default)
                => Task.FromResult<string?>(null);
        }

        private async Task<(int FyId, int BankAccountId, int PartyId, int PartyAccountId)> SetupCompanyAsync(
            ApplicationDbContext context,
            int companyId)
        {
            var company = new Company
            {
                Id = companyId,
                CompanyCode = $"AI{companyId}",
                CompanyName = $"AI Test Co {companyId}",
                Address = "Test",
                StateCode = "27",
                GSTNo = "27AAAAA0000A1Z5",
                IsActive = true
            };
            context.Companies.Add(company);

            var fyStart = new DateTime(DateTime.UtcNow.Year, 1, 1, 0, 0, 0, DateTimeKind.Utc);
            var fyEnd = new DateTime(DateTime.UtcNow.Year, 12, 31, 23, 59, 59, DateTimeKind.Utc);
            var fy = new FinancialYear
            {
                CompanyId = companyId,
                YearName = $"FY-{DateTime.UtcNow.Year}",
                StartDate = fyStart,
                EndDate = fyEnd,
                IsClosed = false
            };
            context.FinancialYears.Add(fy);

            var bankAccount = new Account
            {
                CompanyId = companyId,
                AccountCode = "AST002",
                AccountName = "Bank Account",
                AccountGroup = "Assets",
                Nature = AccountNature.Debit,
                IsSystem = true,
                IsActive = true
            };
            var arAccount = new Account
            {
                CompanyId = companyId,
                AccountCode = "AST004",
                AccountName = "Accounts Receivable",
                AccountGroup = "Assets",
                Nature = AccountNature.Debit,
                IsSystem = true,
                IsActive = true
            };
            var apAccount = new Account
            {
                CompanyId = companyId,
                AccountCode = "LIA001",
                AccountName = "Accounts Payable",
                AccountGroup = "Liabilities",
                Nature = AccountNature.Credit,
                IsSystem = true,
                IsActive = true
            };
            var partyAccount = new Account
            {
                CompanyId = companyId,
                AccountCode = $"PTY{companyId}",
                AccountName = "Sharma Traders Ledger",
                AccountGroup = "Assets",
                Nature = AccountNature.Debit,
                IsSystem = false,
                IsActive = true
            };
            context.Accounts.AddRange(bankAccount, arAccount, apAccount, partyAccount);
            await context.SaveChangesAsync();

            var party = new Party
            {
                CompanyId = companyId,
                AccountId = partyAccount.Id,
                PartyName = "Sharma Traders",
                PartyType = "Both",
                IsActive = true
            };
            context.Parties.Add(party);
            await context.SaveChangesAsync();

            return (fy.Id, bankAccount.Id, party.Id, partyAccount.Id);
        }

        private static AiDraftService CreateDraftService(ApplicationDbContext context)
        {
            var seq = new SequenceService(context);
            var periodLock = new PeriodLockService(context);
            var voucherService = new VoucherService(context, seq, periodLock);
            var invoiceService = new InvoiceService(context, seq, periodLock, new CheckBook.Tests.Unit.Services.MockAuditService());
            return new AiDraftService(context, voucherService, invoiceService, new DeterministicOnlyAiProvider());
        }

        [Fact]
        public async Task IngestBankSms_CreditAndDebit_CreatePendingReviewDrafts()
        {
            var companyId = GenerateCompanyId();
            var execCtx = CreateExecutionContext(companyId);
            await using var context = GetDbContext(execCtx);
            var (_, bankAccId, partyId, partyAccId) = await SetupCompanyAsync(context, companyId);
            var service = CreateDraftService(context);

            var creditSms = new BankSmsIngestDto
            {
                RawText = $"Rs. 15,000.00 credited to A/c XX1234 from Sharma Traders via UPI Ref 412345678901 on {DateTime.UtcNow:dd-MM-yyyy}"
            };
            var creditDraft = await service.IngestBankSmsAsync(creditSms, companyId, "operator1");

            Assert.Equal(AiDraftTargetType.ReceiptVoucher, creditDraft.TargetType);
            Assert.Equal(AiDraftStatus.PendingReview, creditDraft.Status);
            Assert.Equal("412345678901", creditDraft.ExternalReference);
            Assert.Equal(partyId, creditDraft.MatchedPartyId);

            var creditVoucher = JsonSerializer.Deserialize<VoucherCreateUpdateDto>(creditDraft.PayloadJson)!;
            Assert.Equal("Receipt", creditVoucher.VoucherType);
            Assert.Equal(2, creditVoucher.Lines.Count);
            Assert.Equal(15000m, creditVoucher.Lines.Sum(l => l.Debit));
            Assert.Equal(15000m, creditVoucher.Lines.Sum(l => l.Credit));
            Assert.Contains(creditVoucher.Lines, l => l.AccountId == bankAccId && l.Debit == 15000m);
            Assert.Contains(creditVoucher.Lines, l => l.AccountId == partyAccId && l.Credit == 15000m);

            var debitSms = new BankSmsIngestDto
            {
                RawText = $"INR 4,500.00 debited from A/c XX1234 to Sharma Traders via NEFT UTR HDFC9876543210 on {DateTime.UtcNow:dd-MM-yyyy}"
            };
            var debitDraft = await service.IngestBankSmsAsync(debitSms, companyId, "operator1");

            Assert.Equal(AiDraftTargetType.PaymentVoucher, debitDraft.TargetType);
            Assert.Equal(AiDraftStatus.PendingReview, debitDraft.Status);
            Assert.Equal("HDFC9876543210", debitDraft.ExternalReference);

            var debitVoucher = JsonSerializer.Deserialize<VoucherCreateUpdateDto>(debitDraft.PayloadJson)!;
            Assert.Equal("Payment", debitVoucher.VoucherType);
            Assert.Equal(4500m, debitVoucher.Lines.Sum(l => l.Debit));
            Assert.Equal(4500m, debitVoucher.Lines.Sum(l => l.Credit));
        }

        [Theory]
        [InlineData("Rs. 2,500.00 reversed to A/c XX1234 Ref REV99887766")]
        [InlineData("UPI txn of Rs. 1,200.00 failed due to insufficient funds Ref 5566778899")]
        [InlineData("Rs. 177.00 debited from A/c XX1234 towards SMS charges & bank charges")]
        [InlineData("Rs. 10,000.00 debited from A/c XX1234 for self transfer to own account XX5678")]
        public async Task IngestBankSms_AmbiguousPatterns_FlaggedAndBlockedFromPosting(string rawSms)
        {
            var companyId = GenerateCompanyId();
            var execCtx = CreateExecutionContext(companyId);
            await using var context = GetDbContext(execCtx);
            await SetupCompanyAsync(context, companyId);
            var service = CreateDraftService(context);

            var draft = await service.IngestBankSmsAsync(new BankSmsIngestDto { RawText = rawSms }, companyId, "operator1");

            Assert.Equal(AiDraftTargetType.AmbiguousReview, draft.TargetType);
            Assert.Equal(AiDraftStatus.PendingReview, draft.Status);
            Assert.Equal("{}", draft.PayloadJson);

            await Assert.ThrowsAsync<BusinessException>(() =>
                service.ApproveDraftAsync(draft.Id, companyId, "accountant1"));
        }

        [Fact]
        public async Task ApproveDraft_CrossTenantAccountInjection_RejectedByServerValidation()
        {
            var companyA = GenerateCompanyId();
            var companyB = GenerateCompanyId();

            await using var ctxB = GetDbContext(CreateExecutionContext(companyB));
            var (_, bankAccB, _, partyAccB) = await SetupCompanyAsync(ctxB, companyB);

            await using var ctxA = GetDbContext(CreateExecutionContext(companyA));
            var (fyA, _, _, partyAccA) = await SetupCompanyAsync(ctxA, companyA);
            var serviceA = CreateDraftService(ctxA);

            var draft = await serviceA.IngestBankSmsAsync(new BankSmsIngestDto
            {
                RawText = $"Rs. 5,000.00 credited to A/c XX1234 from Sharma Traders Ref UTRCROSS001 on {DateTime.UtcNow:dd-MM-yyyy}"
            }, companyA, "operator1");

            var maliciousDto = new VoucherCreateUpdateDto
            {
                CompanyId = companyB, // spoofed tenant
                FinancialYearId = fyA,
                VoucherDate = DateTime.UtcNow,
                VoucherType = "Receipt",
                Narration = "Cross-tenant injection",
                Lines = new List<VoucherLineDto>
                {
                    new() { AccountId = bankAccB, Debit = 5000m, Credit = 0 },
                    new() { AccountId = partyAccA, Debit = 0, Credit = 5000m }
                }
            };

            await Assert.ThrowsAsync<BusinessException>(() =>
                serviceA.ApproveDraftAsync(draft.Id, companyA, "accountant1", JsonSerializer.Serialize(maliciousDto)));

            await using var verifyCtx = GetDbContext(CreateExecutionContext(companyA));
            var reloaded = await verifyCtx.AiDraftSuggestions.FirstAsync(x => x.Id == draft.Id);
            Assert.Equal(AiDraftStatus.PendingReview, reloaded.Status);
            Assert.Null(reloaded.CreatedEntityId);
        }

        [Fact]
        public async Task IngestBankSms_DuplicateSourceHash_AndDuplicateUtr_AndExistingJournalInstrumentNo_Blocked()
        {
            var companyId = GenerateCompanyId();
            var execCtx = CreateExecutionContext(companyId);
            await using var context = GetDbContext(execCtx);
            var (fyId, bankAccId, _, partyAccId) = await SetupCompanyAsync(context, companyId);
            var service = CreateDraftService(context);

            var sms1 = $"Rs. 8,000.00 credited to A/c XX1234 from Sharma Traders Ref UTRDUP112233 on {DateTime.UtcNow:dd-MM-yyyy}";
            await service.IngestBankSmsAsync(new BankSmsIngestDto { RawText = sms1 }, companyId, "operator1");

            // 1. Exact duplicate SMS (SourceHash)
            await Assert.ThrowsAsync<BusinessException>(() =>
                service.IngestBankSmsAsync(new BankSmsIngestDto { RawText = sms1 }, companyId, "operator1"));

            // 2. Different text, same UTR (ExternalReference)
            var smsSameUtr = $"INR 8000 credited A/c XX1234 UTR UTRDUP112233 from Sharma Traders";
            await Assert.ThrowsAsync<BusinessException>(() =>
                service.IngestBankSmsAsync(new BankSmsIngestDto { RawText = smsSameUtr }, companyId, "operator1"));

            // 3. Existing posted Journal with InstrumentNo
            var existingJournal = new Journal
            {
                CompanyId = companyId,
                FinancialYearId = fyId,
                VoucherDate = DateTime.UtcNow,
                VoucherType = "Receipt",
                VoucherNo = "RCPT-EXISTING-1",
                Narration = "Already posted",
                Status = JournalStatus.Posted,
                InstrumentType = "UPI",
                InstrumentNo = "UTREXISTING999",
                Lines = new List<JournalLine>
                {
                    new() { CompanyId = companyId, AccountId = bankAccId, Debit = 1000m, Credit = 0 },
                    new() { CompanyId = companyId, AccountId = partyAccId, Debit = 0, Credit = 1000m }
                }
            };
            context.Journals.Add(existingJournal);
            await context.SaveChangesAsync();

            var smsExistingJournal = $"Rs. 1,000.00 credited to A/c XX1234 from Sharma Traders Ref UTREXISTING999";
            await Assert.ThrowsAsync<BusinessException>(() =>
                service.IngestBankSmsAsync(new BankSmsIngestDto { RawText = smsExistingJournal }, companyId, "operator1"));
        }

        [Fact]
        public async Task ApproveDraft_WhenVoucherServiceFails_RollsBackAtomically()
        {
            var companyId = GenerateCompanyId();
            var execCtx = CreateExecutionContext(companyId);
            await using var context = GetDbContext(execCtx);
            var (fyId, _, _, _) = await SetupCompanyAsync(context, companyId);
            var service = CreateDraftService(context);

            var now = DateTime.UtcNow;
            var draft = await service.IngestBankSmsAsync(new BankSmsIngestDto
            {
                RawText = $"Rs. 12,000.00 credited to A/c XX1234 from Sharma Traders Ref UTRROLLBACK1 on {now:dd-MM-yyyy}"
            }, companyId, "operator1");

            // Lock the GST period so PeriodLockService throws inside VoucherService.CreateVoucherAsync
            context.GstPeriods.Add(new GstPeriod
            {
                CompanyId = companyId,
                FinancialYearId = fyId,
                Year = now.Year,
                Month = now.Month,
                IsClosed = true
            });
            await context.SaveChangesAsync();

            await Assert.ThrowsAsync<InvalidOperationException>(() =>
                service.ApproveDraftAsync(draft.Id, companyId, "accountant1"));

            await using var verifyCtx = GetDbContext(CreateExecutionContext(companyId));
            var reloaded = await verifyCtx.AiDraftSuggestions.FirstAsync(x => x.Id == draft.Id);
            Assert.Equal(AiDraftStatus.PendingReview, reloaded.Status);
            Assert.Null(reloaded.CreatedEntityId);
            Assert.Empty(await verifyCtx.Journals.Where(j => j.CompanyId == companyId).ToListAsync());
        }

        [Fact]
        public async Task ApproveDraft_ConcurrentAndStaleXmin_EnforcesConcurrencyAndSingleJournal()
        {
            var companyId = GenerateCompanyId();
            var execCtx = CreateExecutionContext(companyId);
            int draftId;

            await using (var setupCtx = GetDbContext(execCtx))
            {
                await SetupCompanyAsync(setupCtx, companyId);
                var setupSvc = CreateDraftService(setupCtx);
                var draft = await setupSvc.IngestBankSmsAsync(new BankSmsIngestDto
                {
                    RawText = $"Rs. 9,500.00 credited to A/c XX1234 from Sharma Traders Ref UTRCONC123 on {DateTime.UtcNow:dd-MM-yyyy}"
                }, companyId, "operator1");
                draftId = draft.Id;
            }

            // 1. Prove PostgreSQL shadow xmin detects stale concurrent update
            await using (var ctx1 = GetDbContext(execCtx))
            await using (var ctx2 = GetDbContext(execCtx))
            {
                var d1 = await ctx1.AiDraftSuggestions.FirstAsync(x => x.Id == draftId);
                var d2 = await ctx2.AiDraftSuggestions.FirstAsync(x => x.Id == draftId);

                d1.Summary = "Updated by user 1";
                await ctx1.SaveChangesAsync();

                d2.Summary = "Updated by user 2";
                await Assert.ThrowsAsync<DbUpdateConcurrencyException>(() => ctx2.SaveChangesAsync());
            }

            // 2. Prove concurrent ApproveDraftAsync creates at most 1 Posted Journal
            await using var approveCtx1 = GetDbContext(execCtx);
            await using var approveCtx2 = GetDbContext(execCtx);
            var svc1 = CreateDraftService(approveCtx1);
            var svc2 = CreateDraftService(approveCtx2);

            var t1 = Task.Run(() => svc1.ApproveDraftAsync(draftId, companyId, "acc1"));
            var t2 = Task.Run(() => svc2.ApproveDraftAsync(draftId, companyId, "acc2"));

            var results = await Task.WhenAll(
                t1.ContinueWith(t => (Success: t.IsCompletedSuccessfully, Ex: t.Exception?.GetBaseException())),
                t2.ContinueWith(t => (Success: t.IsCompletedSuccessfully, Ex: t.Exception?.GetBaseException())));

            Assert.Equal(1, results.Count(r => r.Success));
            Assert.Equal(1, results.Count(r => !r.Success && r.Ex != null));

            await using var verifyCtx = GetDbContext(execCtx);
            var postedJournals = await verifyCtx.Journals
                .Where(j => j.CompanyId == companyId && j.Status == JournalStatus.Posted)
                .ToListAsync();
            Assert.Single(postedJournals);
        }
    }

    public class Phase11AAiAuthorizationTests : IClassFixture<WebApplicationFactory<Program>>
    {
        private readonly WebApplicationFactory<Program> _factory;

        public Phase11AAiAuthorizationTests(WebApplicationFactory<Program> factory)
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
        public async Task AiEndpoints_Viewer_GetsForbiddenOnIngestAndApprove_AndAllowedOnGetDrafts()
        {
            var viewer = CreateClientWithRole("Viewer");

            var ingestRes = await viewer.PostAsJsonAsync("/api/ai/ingest/bank-sms", new BankSmsIngestDto { RawText = "Rs. 100 credited" });
            Assert.Equal(HttpStatusCode.Forbidden, ingestRes.StatusCode);

            var approveRes = await viewer.PostAsync("/api/ai/drafts/9999/approve", null);
            Assert.Equal(HttpStatusCode.Forbidden, approveRes.StatusCode);

            var rejectRes = await viewer.PostAsync("/api/ai/drafts/9999/reject", null);
            Assert.Equal(HttpStatusCode.Forbidden, rejectRes.StatusCode);

            var getRes = await viewer.GetAsync("/api/ai/drafts");
            Assert.NotEqual(HttpStatusCode.Forbidden, getRes.StatusCode);
            Assert.NotEqual(HttpStatusCode.Unauthorized, getRes.StatusCode);
        }

        [Fact]
        public async Task AiEndpoints_OperatorAndAccountant_EnforceRolePolicies()
        {
            var op = CreateClientWithRole("Operator");
            var opApprove = await op.PostAsync("/api/ai/drafts/9999/approve", null);
            Assert.Equal(HttpStatusCode.Forbidden, opApprove.StatusCode);

            var opIngest = await op.PostAsJsonAsync("/api/ai/ingest/bank-sms", new BankSmsIngestDto { RawText = "Rs. 100 credited" });
            Assert.NotEqual(HttpStatusCode.Forbidden, opIngest.StatusCode);
            Assert.NotEqual(HttpStatusCode.Unauthorized, opIngest.StatusCode);

            var acc = CreateClientWithRole("Accountant");
            var accApprove = await acc.PostAsync("/api/ai/drafts/9999/approve", null);
            Assert.NotEqual(HttpStatusCode.Forbidden, accApprove.StatusCode);
            Assert.NotEqual(HttpStatusCode.Unauthorized, accApprove.StatusCode);
        }
    }
}
