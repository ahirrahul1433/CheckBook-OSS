using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using CheckBook.Application.Common.Interfaces;
using CheckBook.Application.Inventory.DTOs;
using CheckBook.Application.Masters.DTOs;
using CheckBook.Application.Masters.Interfaces;
using CheckBook.Application.Sales.DTOs;
using CheckBook.Application.Sales.Interfaces;
using CheckBook.Domain.Common;
using CheckBook.Domain.Masters;
using CheckBook.Domain.Taxation;
using CheckBook.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace CheckBook.Infrastructure.Common.Services
{
    /// <summary>
    /// Idempotent demo company seeder triggered when SEED_DEMO_COMPANY=true (or Seed:DemoCompany=true).
    /// Creates a fictional "Demo Traders" company with 5 sample items, 5 sample parties, and 5 sample GST invoices.
    /// </summary>
    public class DemoCompanySeedService : IDemoCompanySeedService
    {
        public const string DemoCompanyCode = "DEMO";
        public const string DemoCompanyName = "Demo Traders";
        public const string DemoCompanyGstin = "24AAAAA0000A1Z5";

        private readonly ApplicationDbContext _dbContext;
        private readonly IExecutionContext _executionContext;
        private readonly ICompanyService _companyService;
        private readonly IProductService _productService;
        private readonly IPartyService _partyService;
        private readonly IInvoiceService _invoiceService;
        private readonly IServiceScopeFactory? _scopeFactory;
        private readonly ILogger<DemoCompanySeedService> _logger;

        public DemoCompanySeedService(
            ApplicationDbContext dbContext,
            IExecutionContext executionContext,
            ICompanyService companyService,
            IProductService productService,
            IPartyService partyService,
            IInvoiceService invoiceService,
            IServiceScopeFactory? scopeFactory = null,
            ILogger<DemoCompanySeedService>? logger = null)
        {
            _dbContext = dbContext;
            _executionContext = executionContext;
            _companyService = companyService;
            _productService = productService;
            _partyService = partyService;
            _invoiceService = invoiceService;
            _scopeFactory = scopeFactory;
            _logger = logger ?? NullLogger<DemoCompanySeedService>.Instance;
        }

        public static bool IsDemoSeedEnabled(IConfiguration configuration)
        {
            var raw = configuration["SEED_DEMO_COMPANY"]
                ?? Environment.GetEnvironmentVariable("SEED_DEMO_COMPANY")
                ?? configuration["Seed:DemoCompany"];

            if (string.IsNullOrWhiteSpace(raw))
                return false;

            var normalized = raw.Trim();
            return string.Equals(normalized, "true", StringComparison.OrdinalIgnoreCase) ||
                   string.Equals(normalized, "1", StringComparison.OrdinalIgnoreCase) ||
                   string.Equals(normalized, "yes", StringComparison.OrdinalIgnoreCase);
        }

        public static async Task<bool> SeedIfEnabledAsync(
            IServiceProvider serviceProvider,
            IConfiguration configuration,
            ILogger logger,
            CancellationToken ct = default)
        {
            if (!IsDemoSeedEnabled(configuration))
                return false;

            var scopeFactory = serviceProvider.GetRequiredService<IServiceScopeFactory>();
            using var provisionScope = scopeFactory.CreateScope();
            var seeder = (DemoCompanySeedService)provisionScope.ServiceProvider.GetRequiredService<IDemoCompanySeedService>();
            var seeded = await seeder.SeedDemoCompanyAsync(ct);
            if (seeded)
            {
                logger.LogInformation("Seeded fictional demo company '{CompanyName}' (SEED_DEMO_COMPANY=true).", DemoCompanyName);
            }
            return seeded;
        }

        public async Task<bool> SeedDemoCompanyAsync(CancellationToken ct = default)
        {
            var hasAnyCompany = await _dbContext.Companies
                .IgnoreQueryFilters()
                .AnyAsync(ct);

            if (hasAnyCompany)
            {
                _logger.LogDebug("Demo company seed skipped: database already contains companies.");
                return false;
            }

            if (string.IsNullOrEmpty(_executionContext.Role))
            {
                _executionContext.Initialize(null, 0, ActorType.System, "DemoSeeder", Roles.SuperAdmin, true);
            }

            var companyId = await _companyService.ProvisionCompanyAsync(
                new CompanyCreateDto
                {
                    CompanyCode = DemoCompanyCode,
                    CompanyName = DemoCompanyName,
                    BusinessType = CompanyBusinessTypes.Proprietorship,
                    OwnerName = "Demo Owner",
                    MobileNo = "9999990000",
                    Email = "accounts@demotraders.example",
                    Address = "101 MG Road, Navrangpura, Ahmedabad, Gujarat",
                    City = "Ahmedabad",
                    PinCode = "380009",
                    PAN = "AAAAA0000A",
                    StateCode = "24",
                    GSTNo = DemoCompanyGstin,
                    UpiId = "demotraders@upi",
                    RegistrationType = RegistrationType.Regular,
                    Timezone = "Asia/Kolkata"
                },
                "DemoSeeder",
                ct);

            if (_scopeFactory != null)
            {
                using var tenantScope = _scopeFactory.CreateScope();
                var tenantExec = tenantScope.ServiceProvider.GetRequiredService<IExecutionContext>();
                tenantExec.Initialize(companyId, 0, ActorType.System, "DemoSeeder", Roles.Admin, true);
                var tenantSeeder = (DemoCompanySeedService)tenantScope.ServiceProvider.GetRequiredService<IDemoCompanySeedService>();
                await tenantSeeder.SeedSampleDataForCompanyAsync(companyId, ct);
            }
            else
            {
                await SeedSampleDataForCompanyAsync(companyId, ct);
            }

            return true;
        }

        internal async Task SeedSampleDataForCompanyAsync(int companyId, CancellationToken ct = default)
        {
            var fy = await _dbContext.FinancialYears
                .Where(f => f.CompanyId == companyId && !f.IsClosed)
                .OrderByDescending(f => f.IsCurrent)
                .ThenByDescending(f => f.StartDate)
                .FirstAsync(ct);

            var baseDate = fy.StartDate.Date;
            if (DateTime.UtcNow.Date >= fy.StartDate.Date && DateTime.UtcNow.Date <= fy.EndDate.Date)
            {
                baseDate = DateTime.UtcNow.Date > fy.StartDate.Date.AddDays(5)
                    ? DateTime.UtcNow.Date.AddDays(-5)
                    : fy.StartDate.Date;
            }

            // 1. Seed 5 sample items (with opening stock so FIFO layers exist immediately)
            var itemSpecs = new[]
            {
                new ProductCreateDto
                {
                    CompanyId = companyId, ProductCode = "DEMO-001", ProductName = "Sample Refined Groundnut Oil 15L Tin",
                    Category = "FMCG", ProductGroup = "Edible Oils", Unit = "TIN", UnitsPerBox = 1,
                    PurchasePrice = 2100m, SalePrice = 2400m, MRP = 2600m, GSTPercent = 5m, ReorderLevel = 15m,
                    OpeningStock = 50m, OpeningStockDate = fy.StartDate.Date, HSNCode = "15089091", Barcode = "8901000000011"
                },
                new ProductCreateDto
                {
                    CompanyId = companyId, ProductCode = "DEMO-002", ProductName = "Sample Basmati Rice 25Kg Bag",
                    Category = "Grains", ProductGroup = "Staples", Unit = "BAG", UnitsPerBox = 1,
                    PurchasePrice = 1800m, SalePrice = 2150m, MRP = 2350m, GSTPercent = 5m, ReorderLevel = 20m,
                    OpeningStock = 60m, OpeningStockDate = fy.StartDate.Date, HSNCode = "10063020", Barcode = "8901000000028"
                },
                new ProductCreateDto
                {
                    CompanyId = companyId, ProductCode = "DEMO-003", ProductName = "Sample Wireless Barcode Scanner",
                    Category = "Hardware", ProductGroup = "POS Gear", Unit = "PCS", UnitsPerBox = 1,
                    PurchasePrice = 1450m, SalePrice = 1950m, MRP = 2499m, GSTPercent = 18m, ReorderLevel = 10m,
                    OpeningStock = 40m, OpeningStockDate = fy.StartDate.Date, HSNCode = "84716090", Barcode = "8901000000035"
                },
                new ProductCreateDto
                {
                    CompanyId = companyId, ProductCode = "DEMO-004", ProductName = "Sample Thermal Receipt Roll 80mm",
                    Category = "Consumables", ProductGroup = "POS Paper", Unit = "ROLL", UnitsPerBox = 10,
                    PurchasePrice = 45m, SalePrice = 75m, MRP = 95m, GSTPercent = 12m, ReorderLevel = 50m,
                    OpeningStock = 200m, OpeningStockDate = fy.StartDate.Date, HSNCode = "48025590", Barcode = "8901000000042"
                },
                new ProductCreateDto
                {
                    CompanyId = companyId, ProductCode = "DEMO-005", ProductName = "Sample Office Laser Printer",
                    Category = "Electronics", ProductGroup = "Printers", Unit = "PCS", UnitsPerBox = 1,
                    PurchasePrice = 11500m, SalePrice = 14500m, MRP = 16999m, GSTPercent = 18m, ReorderLevel = 5m,
                    OpeningStock = 25m, OpeningStockDate = fy.StartDate.Date, HSNCode = "84433210", Barcode = "8901000000059"
                }
            };

            var productIds = new List<int>(itemSpecs.Length);
            foreach (var item in itemSpecs)
            {
                productIds.Add(await _productService.CreateProductAsync(item, companyId));
            }

            // 2. Seed 5 sample parties (3 Customers + 2 Suppliers across intra-state 24 & inter-state 27)
            var partySpecs = new[]
            {
                new PartyCreateDto
                {
                    CompanyId = companyId, PartyName = "Alpha Retail Mart", PartyType = "Customer",
                    MobileNo = "9900000001", Email = "alpha@demotraders.example", Address = "12 CG Road, Ahmedabad",
                    City = "Ahmedabad", State = "Gujarat", StateCode = "24", Pincode = "380009",
                    GSTIN = "24AABCA1111A1Z5", PAN = "AABCA1111A", RegistrationType = RegistrationType.Regular, CreditDays = 15
                },
                new PartyCreateDto
                {
                    CompanyId = companyId, PartyName = "Beta Superstore", PartyType = "Customer",
                    MobileNo = "9900000002", Email = "beta@demotraders.example", Address = "44 Ring Road, Surat",
                    City = "Surat", State = "Gujarat", StateCode = "24", Pincode = "395002",
                    GSTIN = "24AABCB2222B1Z5", PAN = "AABCB2222B", RegistrationType = RegistrationType.Regular, CreditDays = 30
                },
                new PartyCreateDto
                {
                    CompanyId = companyId, PartyName = "Gamma Distributors", PartyType = "Customer",
                    MobileNo = "9900000003", Email = "gamma@demotraders.example", Address = "88 Link Road, Mumbai",
                    City = "Mumbai", State = "Maharashtra", StateCode = "27", Pincode = "400053",
                    GSTIN = "27AABCG3333C1Z5", PAN = "AABCG3333C", RegistrationType = RegistrationType.Regular, CreditDays = 30
                },
                new PartyCreateDto
                {
                    CompanyId = companyId, PartyName = "Delta Wholesale Supply", PartyType = "Supplier",
                    MobileNo = "9900000004", Email = "delta@demotraders.example", Address = "19 Alkapuri, Vadodara",
                    City = "Vadodara", State = "Gujarat", StateCode = "24", Pincode = "390007",
                    GSTIN = "24AABCD4444D1Z5", PAN = "AABCD4444D", RegistrationType = RegistrationType.Regular, CreditDays = 30
                },
                new PartyCreateDto
                {
                    CompanyId = companyId, PartyName = "Omega Tech Imports", PartyType = "Supplier",
                    MobileNo = "9900000005", Email = "omega@demotraders.example", Address = "55 FC Road, Pune",
                    City = "Pune", State = "Maharashtra", StateCode = "27", Pincode = "411004",
                    GSTIN = "27AABCO5555E1Z5", PAN = "AABCO5555E", RegistrationType = RegistrationType.Regular, CreditDays = 45
                }
            };

            var partyIds = new List<int>(partySpecs.Length);
            foreach (var party in partySpecs)
            {
                var created = await _partyService.CreatePartyAsync(party, "DemoSeeder");
                partyIds.Add(created.Id);
            }

            // 3. Seed 5 sample GST invoices (2 Purchase + 3 Sales covering CGST+SGST & IGST)
            var invoiceSpecs = new[]
            {
                new InvoiceCreateDto
                {
                    CompanyId = companyId,
                    FinancialYearId = fy.Id,
                    InvoiceType = "Purchase",
                    DocumentNo = "DEMO-PUR-001",
                    InvoiceDate = baseDate,
                    PlaceOfSupply = "24-Gujarat",
                    PartyId = partyIds[3],
                    Remarks = "Demo intra-state GST purchase",
                    Items =
                    [
                        new InvoiceItemCreateDto { ProductId = productIds[0], Quantity = 10, Rate = 2100m, GSTPercent = 5m },
                        new InvoiceItemCreateDto { ProductId = productIds[1], Quantity = 10, Rate = 1800m, GSTPercent = 5m }
                    ]
                },
                new InvoiceCreateDto
                {
                    CompanyId = companyId,
                    FinancialYearId = fy.Id,
                    InvoiceType = "Purchase",
                    DocumentNo = "DEMO-PUR-002",
                    InvoiceDate = baseDate.AddDays(1),
                    PlaceOfSupply = "27-Maharashtra",
                    PartyId = partyIds[4],
                    Remarks = "Demo inter-state IGST purchase",
                    Items =
                    [
                        new InvoiceItemCreateDto { ProductId = productIds[2], Quantity = 10, Rate = 1450m, GSTPercent = 18m },
                        new InvoiceItemCreateDto { ProductId = productIds[3], Quantity = 50, Rate = 45m, GSTPercent = 12m }
                    ]
                },
                new InvoiceCreateDto
                {
                    CompanyId = companyId,
                    FinancialYearId = fy.Id,
                    InvoiceType = "Sales",
                    InvoiceDate = baseDate.AddDays(2),
                    PlaceOfSupply = "24-Gujarat",
                    PartyId = partyIds[0],
                    Remarks = "Demo intra-state CGST+SGST invoice",
                    Items =
                    [
                        new InvoiceItemCreateDto { ProductId = productIds[0], Quantity = 5, Rate = 2400m, GSTPercent = 5m },
                        new InvoiceItemCreateDto { ProductId = productIds[3], Quantity = 20, Rate = 75m, GSTPercent = 12m }
                    ]
                },
                new InvoiceCreateDto
                {
                    CompanyId = companyId,
                    FinancialYearId = fy.Id,
                    InvoiceType = "Sales",
                    InvoiceDate = baseDate.AddDays(3),
                    PlaceOfSupply = "24-Gujarat",
                    PartyId = partyIds[1],
                    Remarks = "Demo intra-state CGST+SGST retail supply",
                    Items =
                    [
                        new InvoiceItemCreateDto { ProductId = productIds[1], Quantity = 8, Rate = 2150m, GSTPercent = 5m },
                        new InvoiceItemCreateDto { ProductId = productIds[2], Quantity = 4, Rate = 1950m, GSTPercent = 18m }
                    ]
                },
                new InvoiceCreateDto
                {
                    CompanyId = companyId,
                    FinancialYearId = fy.Id,
                    InvoiceType = "Sales",
                    InvoiceDate = baseDate.AddDays(4),
                    PlaceOfSupply = "27-Maharashtra",
                    PartyId = partyIds[2],
                    Remarks = "Demo inter-state IGST supply",
                    Items =
                    [
                        new InvoiceItemCreateDto { ProductId = productIds[4], Quantity = 2, Rate = 14500m, GSTPercent = 18m },
                        new InvoiceItemCreateDto { ProductId = productIds[2], Quantity = 5, Rate = 1950m, GSTPercent = 18m }
                    ]
                }
            };

            foreach (var inv in invoiceSpecs)
            {
                await _invoiceService.CreateInvoiceAsync(inv, companyId, "DemoSeeder");
            }
        }
    }
}
