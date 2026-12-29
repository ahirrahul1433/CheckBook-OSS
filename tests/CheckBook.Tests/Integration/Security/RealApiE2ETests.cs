using System;
using System.Collections.Generic;
using System.Linq;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.EntityFrameworkCore;
using Xunit;
using CheckBook.API;
using CheckBook.Infrastructure.Persistence;
using CheckBook.Domain.Security;
using CheckBook.Domain.Masters;
using CheckBook.Domain.Accounting;
using CheckBook.Domain.Sales;
using CheckBook.Domain.Inventory;
using CheckBook.Application.Security.DTOs;
using CheckBook.Application.Sales.DTOs;

namespace CheckBook.Tests.Integration.Security
{
    public class MutableSeedContext : CheckBook.Application.Common.Interfaces.IExecutionContext
    {
        public int? TenantId { get; set; }
        public int? ActorId => 1;
        public CheckBook.Domain.Common.ActorType Type => CheckBook.Domain.Common.ActorType.User;
        public string Username => "Admin";
        public string Role => "Admin";
        public bool IsAuthenticated => true;

        public void Initialize(int? tenantId, int? actorId, CheckBook.Domain.Common.ActorType type, string username, string role, bool isAuthenticated) 
        {
            TenantId = tenantId;
        }
    }

    [Trait("Category", "Integration")]
    [Trait("Category", "Security")]
    public class RealApiE2ETests : IClassFixture<WebApplicationFactory<Program>>
    {
        private readonly WebApplicationFactory<Program> _factory;
        private readonly string _jwtKey = "SuperSecretKeyWithMinimumLengthOfThirtyTwoBytes!@#";

        public RealApiE2ETests(WebApplicationFactory<Program> factory)
        {
            _factory = factory.WithWebHostBuilder(builder =>
            {
                builder.UseSetting("Jwt:Key", _jwtKey);
                builder.ConfigureAppConfiguration((context, config) =>
                {
                    var inMemorySettings = new Dictionary<string, string?> {
                        {"Jwt:Key", _jwtKey},
                        {"Jwt:Issuer", "TestIssuer"},
                        {"Jwt:Audience", "TestAudience"},
                        {"ConnectionStrings:DefaultConnection", string.Empty},
                        {"DATABASE_URL", string.Empty},
                        {"BOOTSTRAP_ADMIN_ENABLED", "false"},
                        {"RUN_MIGRATIONS_ON_STARTUP", "false"},
                        {"Backup:AutoScheduleEnabled", "false"}
                    };
                    config.AddInMemoryCollection(inMemorySettings);
                });

                builder.ConfigureServices(services =>
                {
                    var ctxDesc = services.SingleOrDefault(d => d.ServiceType == typeof(CheckBook.Application.Common.Interfaces.IExecutionContext));
                    if (ctxDesc != null) services.Remove(ctxDesc);
                    
                    
                    services.AddScoped<CheckBook.Application.Security.Interfaces.IAuthService, CheckBook.Infrastructure.Authentication.AuthService>();
                    services.AddScoped<CheckBook.Application.Security.Interfaces.IUserService, CheckBook.Infrastructure.Security.Services.UserService>();
var mockCtx = new MutableSeedContext();
                    services.AddSingleton<CheckBook.Application.Common.Interfaces.IExecutionContext>(mockCtx);

                    CheckBook.Tests.Integration.API.IsolatedTestApiFactoryExtensions.RemoveDbContextRegistrations(services);

                    services.AddDbContext<ApplicationDbContext>(options =>
                    {
                        options.UseInMemoryDatabase("RealSecurityE2EDb")
                               .ConfigureWarnings(w => w.Ignore(Microsoft.EntityFrameworkCore.Diagnostics.InMemoryEventId.TransactionIgnoredWarning));
                    });

                    var sp = services.BuildServiceProvider();
                    using var scope = sp.CreateScope();
                    var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
                    db.Database.EnsureCreated();
                    SeedAdversarialData(db, mockCtx);
                });
            });
        }

        private void SeedAdversarialData(ApplicationDbContext db, MutableSeedContext ctx)
        {
            if (db.Companies.Any()) return;

            ctx.TenantId = 1;
            db.Companies.Add(new Company { CompanyCode = "T" + Guid.NewGuid().ToString("N").Substring(0, 6).ToUpper(), Id = 1, CompanyName = "Company A", StateCode = "27" });
            db.FinancialYears.Add(new FinancialYear { Id = 1, CompanyId = 1, StartDate = new DateTime(2023, 4, 1), EndDate = new DateTime(2024, 3, 31), IsClosed = false, YearName = "23-24", IsCurrent = true });
            db.Users.Add(new User { Id = 1, CompanyId = 1, UserName = "usera", PasswordHash = BCrypt.Net.BCrypt.HashPassword("passA"), FullName = "User A", Role = "Admin", IsActive = true });
            db.Accounts.Add(new Account { Id = 1, CompanyId = 1, AccountName = "Sales", AccountCode = "INC001" });
            db.Accounts.Add(new Account { Id = 2, CompanyId = 1, AccountName = "Customer A", AccountCode = "CUS01" });
            db.Accounts.Add(new Account { Id = 3, CompanyId = 1, AccountName = "Inventory", AccountCode = "AST003" });
            db.Accounts.Add(new Account { Id = 4, CompanyId = 1, AccountName = "COGS", AccountCode = "EXP006" });
            db.Parties.Add(new Party { Id = 1, CompanyId = 1, PartyName = "Customer A", AccountId = 2, IsActive = true });
            db.Products.Add(new Product { Id = 1, CompanyId = 1, ProductName = "Laptop", IsStockItem = true });
            db.SaveChanges();

            ctx.TenantId = 2;
            db.Companies.Add(new Company { CompanyCode = "T" + Guid.NewGuid().ToString("N").Substring(0, 6).ToUpper(), Id = 2, CompanyName = "Company B", StateCode = "27" });
            db.FinancialYears.Add(new FinancialYear { Id = 2, CompanyId = 2, StartDate = new DateTime(2023, 4, 1), EndDate = new DateTime(2024, 3, 31), IsClosed = false, YearName = "23-24", IsCurrent = true });
            db.Users.Add(new User { Id = 2, CompanyId = 2, UserName = "userb", PasswordHash = BCrypt.Net.BCrypt.HashPassword("passB"), FullName = "User B", Role = "Admin", IsActive = true });
            db.Accounts.Add(new Account { Id = 11, CompanyId = 2, AccountName = "Sales B", AccountCode = "INC001" });
            db.Accounts.Add(new Account { Id = 12, CompanyId = 2, AccountName = "Customer B", AccountCode = "CUS01" });
            db.Accounts.Add(new Account { Id = 13, CompanyId = 2, AccountName = "Inventory B", AccountCode = "AST003" });
            db.Accounts.Add(new Account { Id = 14, CompanyId = 2, AccountName = "COGS B", AccountCode = "EXP006" });
            db.Parties.Add(new Party { Id = 2, CompanyId = 2, PartyName = "Customer B", AccountId = 12, IsActive = true });
            db.Products.Add(new Product { Id = 2, CompanyId = 2, ProductName = "Desktop", IsStockItem = true });
            db.SaveChanges();
            
            ctx.TenantId = null;
        }

        private async Task<HttpClient> CreateAuthenticatedClient(string username, string password, int companyId)
        {
            var client = _factory.CreateClient();
            var response = await client.PostAsJsonAsync("/api/user/login", new LoginDto { UserName = username, Password = password,  });
            if(!response.IsSuccessStatusCode) { var err = await response.Content.ReadAsStringAsync(); throw new Exception(err); }

            var result = await response.Content.ReadFromJsonAsync<LoginResponseDto>() ?? throw new InvalidOperationException("Failed to deserialize LoginResponseDto.");
            client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", result.Token);
            return client;
        }

        [Fact]
        public async Task Company_A_Cannot_Create_Transaction_For_Company_B_Entities()
        {
            var clientA = await CreateAuthenticatedClient("usera", "passA", 1);

            var saleDto = new InvoiceCreateDto
            {
                CompanyId = 2,
                FinancialYearId = 2, 
                PartyId = 2,
                InvoiceDate = new DateTime(2023, 4, 15),
                InvoiceType = "Sales",
                Items = new List<InvoiceItemCreateDto>
                {
                    new InvoiceItemCreateDto { ProductId = 2, Quantity = 1, Rate = 5000, Amount = 5000 }
                }
            };

            var response = await clientA.PostAsJsonAsync("/api/sales/invoice", saleDto);
            
            Assert.False(response.IsSuccessStatusCode);
        }
    }
}

