using System;
using System.Collections.Generic;
using System.IO;
using System.Threading.Tasks;
using CheckBook.API.Extensions;
using CheckBook.API.Middleware;
using CheckBook.Application.Accounting.DTOs;
using CheckBook.Application.Accounting.Interfaces;
using CheckBook.Application.Common.Interfaces;
using CheckBook.Application.Security.DTOs;
using CheckBook.Domain.Accounting;
using CheckBook.Domain.Common;
using CheckBook.Domain.Masters;
using CheckBook.Domain.Sales;
using CheckBook.Domain.Taxation;
using CheckBook.Infrastructure;
using CheckBook.Infrastructure.Accounting.Services;
using CheckBook.Infrastructure.Authentication;
using CheckBook.Infrastructure.Persistence;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace CheckBook.Tests.Unit
{
    public class V15BResilienceAndSecurityTests
    {
        private static ApplicationDbContext CreateDbContext(int companyId = 1)
        {
            var options = new DbContextOptionsBuilder<ApplicationDbContext>()
                .UseInMemoryDatabase(databaseName: Guid.NewGuid().ToString())
                .ConfigureWarnings(w => w.Ignore(Microsoft.EntityFrameworkCore.Diagnostics.InMemoryEventId.TransactionIgnoredWarning))
                .Options;

            var ctx = new ExecutionContextImpl();
            ctx.Initialize(companyId, 1, ActorType.User, "tester", Roles.Admin, true);
            return new ApplicationDbContext(options, ctx);
        }

        private static IConfiguration BuildJwtConfig(Dictionary<string, string?>? extra = null)
        {
            var values = new Dictionary<string, string?>
            {
                ["Jwt:Key"] = "V15BTestOnlySuperSecretJwtSigningKey_AtLeast32Chars!",
                ["Jwt:Issuer"] = "CheckBookAPI",
                ["Jwt:Audience"] = "CheckBookApp",
            };
            if (extra != null)
            {
                foreach (var kv in extra)
                {
                    values[kv.Key] = kv.Value;
                }
            }
            return new ConfigurationBuilder().AddInMemoryCollection(values).Build();
        }

        private sealed class StubSequenceService : ISequenceService
        {
            private int _seq;
            public Task<string> GetNextDocumentNumberAsync(int companyId, int financialYearId, string documentType, string financialYearShort)
                => Task.FromResult($"{documentType.ToUpperInvariant()}-{++_seq:D4}");
        }

        private sealed class StubPeriodLockService : IPeriodLockService
        {
            public Task ValidateVoucherDateAsync(int companyId, DateTime voucherDate) => Task.CompletedTask;
        }

        private sealed class StubHostEnvironment : IHostEnvironment
        {
            public string EnvironmentName { get; set; } = Environments.Production;
            public string ApplicationName { get; set; } = "CheckBook.API";
            public string ContentRootPath { get; set; } = AppContext.BaseDirectory;
            public IFileProvider ContentRootFileProvider { get; set; } = new NullFileProvider();
        }

        private sealed class StartedHttpResponseFeature : IHttpResponseFeature
        {
            public int StatusCode { get; set; } = StatusCodes.Status200OK;
            public string? ReasonPhrase { get; set; }
            public IHeaderDictionary Headers { get; set; } = new HeaderDictionary();
            public Stream Body { get; set; } = new MemoryStream();
            public bool HasStarted => true;
            public void OnStarting(Func<object, Task> callback, object state) { }
            public void OnCompleted(Func<object, Task> callback, object state) { }
        }

        [Fact]
        public async Task AuthService_Login_NonExistentUser_ThrowsInvalidOperationException_WithoutSaltParseException()
        {
            await using var db = CreateDbContext();
            var authService = new AuthService(db, BuildJwtConfig());

            var ex = await Assert.ThrowsAsync<InvalidOperationException>(() =>
                authService.LoginAsync(new LoginDto
                {
                    UserName = "non_existent_user_v15b",
                    Password = "AnyPassword@123"
                }));

            Assert.Equal("Invalid Username or Password.", ex.Message);
        }

        [Fact]
        public async Task ExceptionMiddleware_SkipsStatusAndBodyWrite_WhenResponseHasStarted()
        {
            var middleware = new ExceptionMiddleware(
                next: _ => throw new InvalidOperationException("Mid-stream failure"),
                logger: NullLogger<ExceptionMiddleware>.Instance,
                env: new StubHostEnvironment());

            var context = new DefaultHttpContext();
            var startedFeature = new StartedHttpResponseFeature();
            context.Features.Set<IHttpResponseFeature>(startedFeature);

            await middleware.InvokeAsync(context);

            Assert.Equal(StatusCodes.Status200OK, context.Response.StatusCode);
            Assert.Null(context.Response.ContentType);
            Assert.Equal(0, startedFeature.Body.Length);
        }

        [Fact]
        public void AuthValidationCache_CachesValidSnapshots_AndEvictsByUserIdAndCompanyId()
        {
            using var memoryCache = new MemoryCache(new MemoryCacheOptions());
            var cache = new AuthValidationCache(memoryCache, BuildJwtConfig(new Dictionary<string, string?>
            {
                ["Auth:TokenValidationCacheSeconds"] = "30"
            }));

            Assert.True(cache.IsEnabled);

            var snapshot = new CachedUserAuthSnapshot(true, 3, Roles.Accountant, 42);
            cache.SetUser(7, snapshot);
            Assert.True(cache.TryGetUser(7, out var cachedUser));
            Assert.Equal(snapshot, cachedUser);

            // Inactive snapshots must not be cached
            cache.SetUser(8, new CachedUserAuthSnapshot(false, 1, Roles.Viewer, 42));
            Assert.False(cache.TryGetUser(8, out _));

            cache.SetCompanyActive(42, true);
            Assert.True(cache.TryGetCompanyActive(42, out var isActive));
            Assert.True(isActive);

            // Inactive company flag must not be cached
            cache.SetCompanyActive(43, false);
            Assert.False(cache.TryGetCompanyActive(43, out _));

            cache.EvictUser(7);
            Assert.False(cache.TryGetUser(7, out _));

            cache.EvictCompany(42);
            Assert.False(cache.TryGetCompanyActive(42, out _));

            // TTL <= 0 bypasses cache
            var disabledCache = new AuthValidationCache(memoryCache, BuildJwtConfig(new Dictionary<string, string?>
            {
                ["Auth:TokenValidationCacheSeconds"] = "0"
            }));
            Assert.False(disabledCache.IsEnabled);
            disabledCache.SetUser(9, snapshot);
            Assert.False(disabledCache.TryGetUser(9, out _));
        }

        [Fact]
        public async Task VoucherService_BatchInvoiceAllocation_HandlesMultipleLines_AndRejectsOverAllocation()
        {
            const int companyId = 1;
            await using var db = CreateDbContext(companyId);

            db.Companies.Add(new Company
            {
                Id = companyId,
                CompanyCode = "V15BCO",
                CompanyName = "V15B Test Co",
                StateCode = "24",
                IsActive = true,
                RegistrationType = RegistrationType.Regular
            });

            var fyStart = new DateTime(2026, 4, 1, 0, 0, 0, DateTimeKind.Utc);
            var fy = new FinancialYear
            {
                Id = 1,
                CompanyId = companyId,
                YearName = "2026-27",
                StartDate = fyStart,
                EndDate = new DateTime(2027, 3, 31, 0, 0, 0, DateTimeKind.Utc),
                IsCurrent = true,
                IsClosed = false
            };
            db.FinancialYears.Add(fy);

            var cashAcc = new Account { Id = 1, CompanyId = companyId, AccountCode = "CASH", AccountName = "Cash", AccountGroup = "Cash-in-Hand", IsActive = true };
            var partyAcc = new Account { Id = 2, CompanyId = companyId, AccountCode = "CUST01", AccountName = "Party One", AccountGroup = "Sundry Debtors", IsActive = true };
            var salesAcc = new Account { Id = 3, CompanyId = companyId, AccountCode = "SALES", AccountName = "Sales", AccountGroup = "Sales Accounts", IsActive = true };
            db.Accounts.AddRange(cashAcc, partyAcc, salesAcc);

            var party = new Party { Id = 1, CompanyId = companyId, PartyName = "Party One", AccountId = partyAcc.Id, StateCode = "24", IsActive = true };
            db.Parties.Add(party);

            var inv1 = new Invoice
            {
                Id = 10,
                CompanyId = companyId,
                PartyId = party.Id,
                FinancialYearId = fy.Id,
                InvoiceType = "Sales",
                InvoiceNo = "INV-010",
                InvoiceDate = fyStart.AddDays(1),
                NetAmount = 1000m
            };
            var inv2 = new Invoice
            {
                Id = 11,
                CompanyId = companyId,
                PartyId = party.Id,
                FinancialYearId = fy.Id,
                InvoiceType = "Sales",
                InvoiceNo = "INV-011",
                InvoiceDate = fyStart.AddDays(1),
                NetAmount = 500m
            };
            db.Invoices.AddRange(inv1, inv2);

            var inv1Journal = new Journal
            {
                Id = 100,
                CompanyId = companyId,
                FinancialYearId = fy.Id,
                VoucherDate = fyStart.AddDays(1),
                VoucherType = "Sales",
                VoucherNo = "SLS-010",
                Status = JournalStatus.Posted,
                Lines = new List<JournalLine>
                {
                    new() { CompanyId = companyId, AccountId = partyAcc.Id, Debit = 1000m, Credit = 0m, InvoiceId = inv1.Id },
                    new() { CompanyId = companyId, AccountId = salesAcc.Id, Debit = 0m, Credit = 1000m }
                }
            };
            var inv2Journal = new Journal
            {
                Id = 101,
                CompanyId = companyId,
                FinancialYearId = fy.Id,
                VoucherDate = fyStart.AddDays(1),
                VoucherType = "Sales",
                VoucherNo = "SLS-011",
                Status = JournalStatus.Posted,
                Lines = new List<JournalLine>
                {
                    new() { CompanyId = companyId, AccountId = partyAcc.Id, Debit = 500m, Credit = 0m, InvoiceId = inv2.Id },
                    new() { CompanyId = companyId, AccountId = salesAcc.Id, Debit = 0m, Credit = 500m }
                }
            };
            db.Journals.AddRange(inv1Journal, inv2Journal);
            await db.SaveChangesAsync();

            var voucherService = new VoucherService(db, new StubSequenceService(), new StubPeriodLockService());

            // Valid multi-invoice receipt (two lines allocating against inv1 and inv2)
            var validDto = new VoucherCreateUpdateDto
            {
                CompanyId = companyId,
                FinancialYearId = fy.Id,
                VoucherDate = fyStart.AddDays(2),
                VoucherType = "Receipt",
                Narration = "Batch receipt",
                Lines = new List<VoucherLineDto>
                {
                    new() { AccountId = cashAcc.Id, Debit = 900m, Credit = 0m },
                    new() { AccountId = partyAcc.Id, Debit = 0m, Credit = 600m, InvoiceId = inv1.Id },
                    new() { AccountId = partyAcc.Id, Debit = 0m, Credit = 300m, InvoiceId = inv2.Id }
                }
            };
            var created = await voucherService.CreateVoucherAsync(validDto, "tester");
            Assert.Equal(3, created.Lines.Count);

            // Split lines referencing the SAME invoice whose cumulative credit exceeds outstanding (1000) must fail
            var sameInvoiceOverDto = new VoucherCreateUpdateDto
            {
                CompanyId = companyId,
                FinancialYearId = fy.Id,
                VoucherDate = fyStart.AddDays(2),
                VoucherType = "Receipt",
                Narration = "Over-allocated same invoice",
                Lines = new List<VoucherLineDto>
                {
                    new() { AccountId = cashAcc.Id, Debit = 1100m, Credit = 0m },
                    new() { AccountId = partyAcc.Id, Debit = 0m, Credit = 600m, InvoiceId = inv1.Id },
                    new() { AccountId = partyAcc.Id, Debit = 0m, Credit = 500m, InvoiceId = inv1.Id }
                }
            };
            var overEx = await Assert.ThrowsAsync<InvalidOperationException>(() =>
                voucherService.CreateVoucherAsync(sameInvoiceOverDto, "tester"));
            Assert.Contains("exceeds outstanding", overEx.Message);
        }

        [Fact]
        public void DiContainer_ValidateOnBuild_InDevelopment_Succeeds()
        {
            var builder = WebApplication.CreateBuilder(new WebApplicationOptions
            {
                EnvironmentName = Environments.Development
            });
            builder.Configuration.AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["ConnectionStrings:DefaultConnection"] = "Host=localhost;Port=5432;Database=checkbook_db_test;Username=postgres;Password=dummy",
                ["Jwt:Key"] = "V15C1TestOnlySuperSecretJwtSigningKey_AtLeast32Chars!",
                ["Jwt:Issuer"] = "CheckBookAPI",
                ["Jwt:Audience"] = "CheckBookApp",
                ["DATA_PROTECTION_KEY"] = "V15C1TestOnlyDataProtectionKey_AtLeast24Chars!"
            });

            builder.Services.AddInfrastructure(builder.Configuration, builder.Environment);
            builder.Services.AddCheckBookApiServices(builder.Configuration, builder.Environment);
            builder.Services.AddCheckBookAuth(builder.Configuration, builder.Environment);
            builder.Host.UseDefaultServiceProvider(options =>
            {
                options.ValidateScopes = true;
                options.ValidateOnBuild = true;
            });

            using var app = builder.Build();
            Assert.NotNull(app.Services.GetRequiredService<IAuthValidationCache>());
        }
    }
}
