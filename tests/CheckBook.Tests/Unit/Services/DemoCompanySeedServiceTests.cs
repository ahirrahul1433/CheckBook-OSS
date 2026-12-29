using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using CheckBook.Application.Common.Interfaces;
using CheckBook.Infrastructure.Accounting.Services;
using CheckBook.Infrastructure.Audit;
using CheckBook.Infrastructure.Authentication;
using CheckBook.Infrastructure.Common.Services;
using CheckBook.Infrastructure.Inventory.Services;
using CheckBook.Infrastructure.Masters.Services;
using CheckBook.Infrastructure.Persistence;
using CheckBook.Infrastructure.Persistence.Services;
using CheckBook.Infrastructure.Sales.Services;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace CheckBook.Tests.Unit.Services
{
    public class DemoCompanySeedServiceTests
    {
        private static ServiceProvider CreateServiceProvider(string dbName)
        {
            var services = new ServiceCollection();
            services.AddDbContext<ApplicationDbContext>(options =>
                options.UseInMemoryDatabase(dbName)
                    .ConfigureWarnings(w => w.Ignore(InMemoryEventId.TransactionIgnoredWarning)));

            services.AddScoped<IExecutionContext, ExecutionContextImpl>();
            services.AddScoped<CheckBook.Application.Common.Interfaces.ISequenceService, SequenceService>();
            services.AddScoped<CheckBook.Application.Accounting.Interfaces.IPeriodLockService, PeriodLockService>();
            services.AddScoped<IAuditService, AuditService>();
            services.AddScoped<CheckBook.Application.Accounting.Interfaces.IAccountSeedService, AccountSeedService>();
            services.AddScoped<CheckBook.Application.Accounting.Interfaces.IFinancialYearSeedService, FinancialYearSeedService>();
            services.AddScoped<CheckBook.Application.Inventory.Interfaces.IWarehouseService, WarehouseService>();
            services.AddScoped<CheckBook.Application.Masters.Interfaces.ICompanyService, CompanyService>();
            services.AddScoped<CheckBook.Application.Masters.Interfaces.IProductService, ProductService>();
            services.AddScoped<CheckBook.Application.Masters.Interfaces.IPartyService, PartyService>();
            services.AddScoped<CheckBook.Application.Sales.Interfaces.IInvoiceService, InvoiceService>();
            services.AddScoped<IDemoCompanySeedService, DemoCompanySeedService>();

            return services.BuildServiceProvider();
        }

        [Fact]
        public async Task SeedIfEnabledAsync_CreatesDemoTradersWith5Items5Parties5GstInvoices_AndIsIdempotent()
        {
            var dbName = $"DemoSeed_{Guid.NewGuid():N}";
            using var sp = CreateServiceProvider(dbName);
            var config = new ConfigurationBuilder()
                .AddInMemoryCollection(new Dictionary<string, string?>
                {
                    ["SEED_DEMO_COMPANY"] = "true"
                })
                .Build();

            var created = await DemoCompanySeedService.SeedIfEnabledAsync(
                sp,
                config,
                NullLogger.Instance);
            Assert.True(created);

            using (var verifyScope = sp.CreateScope())
            {
                var db = verifyScope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
                var company = await db.Companies.IgnoreQueryFilters().SingleAsync();
                Assert.Equal("Demo Traders", company.CompanyName);
                Assert.Equal("DEMO", company.CompanyCode);
                Assert.Equal("Ahmedabad", company.City);
                Assert.Equal("24", company.StateCode);
                Assert.Equal("24AAAAA0000A1Z5", company.GSTNo);

                var products = await db.Products.IgnoreQueryFilters().Where(p => p.CompanyId == company.Id).ToListAsync();
                var parties = await db.Parties.IgnoreQueryFilters().Where(p => p.CompanyId == company.Id).ToListAsync();
                var invoices = await db.Invoices.IgnoreQueryFilters().Where(i => i.CompanyId == company.Id).ToListAsync();

                Assert.Equal(5, products.Count);
                Assert.Equal(5, parties.Count);
                Assert.Equal(5, invoices.Count);
                Assert.All(invoices, inv => Assert.True(inv.TaxAmount > 0m));

                var journals = await db.Journals
                    .IgnoreQueryFilters()
                    .Include(j => j.Lines)
                    .Where(j => j.CompanyId == company.Id)
                    .ToListAsync();
                Assert.Equal(5, journals.Count);
                foreach (var j in journals)
                {
                    Assert.Equal(j.Lines!.Sum(l => l.Debit), j.Lines!.Sum(l => l.Credit));
                }
            }

            // Second call must be a safe no-op
            var createdAgain = await DemoCompanySeedService.SeedIfEnabledAsync(
                sp,
                config,
                NullLogger.Instance);
            Assert.False(createdAgain);

            using (var verifyScope2 = sp.CreateScope())
            {
                var db = verifyScope2.ServiceProvider.GetRequiredService<ApplicationDbContext>();
                Assert.Equal(1, await db.Companies.IgnoreQueryFilters().CountAsync());
            }
        }

        [Theory]
        [InlineData(null, null, false)]
        [InlineData("false", null, false)]
        [InlineData("true", null, true)]
        [InlineData(null, "true", true)]
        public void IsDemoSeedEnabled_RespectsConfigurationFlags(string? envFlag, string? sectionFlag, bool expected)
        {
            var dict = new Dictionary<string, string?>();
            if (envFlag != null) dict["SEED_DEMO_COMPANY"] = envFlag;
            if (sectionFlag != null) dict["Seed:DemoCompany"] = sectionFlag;

            var config = new ConfigurationBuilder().AddInMemoryCollection(dict).Build();
            Assert.Equal(expected, DemoCompanySeedService.IsDemoSeedEnabled(config));
        }
    }
}
