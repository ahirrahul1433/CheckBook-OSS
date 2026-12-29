using CheckBook.Application.Common.Interfaces;
using CheckBook.Application.Reports.Accounting.DTOs;
using CheckBook.Application.Reports.Accounting.Interfaces;
using CheckBook.Application.Accounting.DTOs;
using CheckBook.Application.Accounting.Interfaces;
using CheckBook.Application.Sales.DTOs;
using CheckBook.Application.Sales.Interfaces;
using CheckBook.Application.Inventory.DTOs;
using CheckBook.Application.Inventory.Interfaces;
using CheckBook.Infrastructure.Persistence;
using CheckBook.Domain.Accounting;
using CheckBook.Domain.Sales;
using CheckBook.Domain.Inventory;
using CheckBook.Domain.Masters;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace CheckBook.Infrastructure.Common.Services
{
    public class GoldenDataSeedService : IGoldenDataSeedService
    {
        private readonly ApplicationDbContext _dbContext;
        private readonly Microsoft.Extensions.Configuration.IConfiguration? _configuration;
        private readonly ILogger<GoldenDataSeedService> _logger;

        public GoldenDataSeedService(
            ApplicationDbContext dbContext,
            Microsoft.Extensions.Configuration.IConfiguration configuration,
            ILogger<GoldenDataSeedService>? logger = null)
        {
            _dbContext = dbContext;
            _configuration = configuration;
            _logger = logger ?? NullLogger<GoldenDataSeedService>.Instance;
        }

        public GoldenDataSeedService(
            ApplicationDbContext dbContext,
            ILogger<GoldenDataSeedService>? logger = null)
        {
            _dbContext = dbContext;
            _configuration = null;
            _logger = logger ?? NullLogger<GoldenDataSeedService>.Instance;
        }

        public async Task SeedGoldenDataAsync(int companyId)
        {
            var env = System.Environment.GetEnvironmentVariable("ASPNETCORE_ENVIRONMENT");
            if (env != "Development") throw new System.Exception("Golden data seeding is only permitted in Development environment.");
            
            // 1. Create or Get Company
            var company = await _dbContext.Companies.IgnoreQueryFilters().FirstOrDefaultAsync(c => c.Id == companyId);
            if (company == null)
            {
                company = new Company
                {
                    CompanyCode = "DEMO",
                    CompanyName = "Demo Traders",
                    OwnerName = "Demo Owner",
                    MobileNo = "9999999999",
                    Email = "accounts@demotraders.example",
                    Address = "101 MG Road, Ahmedabad, Gujarat",
                    City = "Ahmedabad",
                    StateCode = "24",
                    GSTNo = "24AAAAA0000A1Z5",
                    IsActive = true,
                    CreatedAt = DateTime.UtcNow,
                    CreatedBy = "System"
                };
                _dbContext.Companies.Add(company);
                await _dbContext.SaveChangesAsync();
            }

            // 2. Create or Get Financial Year (2026-27)
            var fy = await _dbContext.FinancialYears.IgnoreQueryFilters().FirstOrDefaultAsync(f => f.CompanyId == company.Id && f.YearName == "2026-27");
            if (fy == null)
            {
                fy = new FinancialYear
                {
                    CompanyId = company.Id,
                    YearName = "2026-27",
                    StartDate = new DateTime(2026, 4, 1, 0, 0, 0, DateTimeKind.Utc),
                    EndDate = new DateTime(2027, 3, 31, 0, 0, 0, DateTimeKind.Utc),
                    IsCurrent = true,
                    IsClosed = false,
                    CreatedAt = DateTime.UtcNow,
                    CreatedBy = "System"
                };
                _dbContext.FinancialYears.Add(fy);
                await _dbContext.SaveChangesAsync();
            }

            // 3. Seed Master Accounts
            var accountsToSeed = new List<Account>
            {
                new() { AccountName = "Cash", AccountCode = "CASH", AccountGroup = "Current Assets", Nature = AccountNature.Debit },
                new() { AccountName = "Bank", AccountCode = "BANK", AccountGroup = "Current Assets", Nature = AccountNature.Debit },
                new() { AccountName = "Sales", AccountCode = "SALES", AccountGroup = "Direct Incomes", Nature = AccountNature.Credit },
                new() { AccountName = "Purchase", AccountCode = "PURC", AccountGroup = "Direct Expenses", Nature = AccountNature.Debit },
                new() { AccountName = "Customer A", AccountCode = "CUST-A", AccountGroup = "Sundry Debtors", Nature = AccountNature.Debit },
                new() { AccountName = "Supplier A", AccountCode = "SUPP-A", AccountGroup = "Sundry Creditors", Nature = AccountNature.Credit },
                new() { AccountName = "GST Input", AccountCode = "GST-IN", AccountGroup = "Duties & Taxes", Nature = AccountNature.Debit },
                new() { AccountName = "GST Output", AccountCode = "GST-OUT", AccountGroup = "Duties & Taxes", Nature = AccountNature.Credit },
                new() { AccountName = "Capital", AccountCode = "CAP", AccountGroup = "Capital Account", Nature = AccountNature.Credit }
            };

            var accountDict = new Dictionary<string, Account>();
            foreach (var acc in accountsToSeed)
            {
                var existingAcc = await _dbContext.Accounts.IgnoreQueryFilters().FirstOrDefaultAsync(a => a.CompanyId == company.Id && a.AccountCode == acc.AccountCode);
                if (existingAcc == null)
                {
                    acc.CompanyId = company.Id;
                    acc.IsSystem = true;
                    acc.IsActive = true;
                    acc.CreatedAt = DateTime.UtcNow;
                    acc.CreatedBy = "System";
                    _dbContext.Accounts.Add(acc);
                    existingAcc = acc;
                }
                accountDict[existingAcc.AccountCode] = existingAcc;
            }
            await _dbContext.SaveChangesAsync();

            // 4. Seed Development User
            _logger.LogDebug("Checking for Development user seed configuration.");
            string? adminPassword = null;
            if (_configuration != null)
            {
                adminPassword = _configuration["SeedData:AdminPassword"];
                _logger.LogDebug("Seed configuration loaded; admin password configured: {IsConfigured}", !string.IsNullOrEmpty(adminPassword));
            }
            else
            {
                _logger.LogDebug("Seed configuration is not available.");
            }

            if (!string.IsNullOrEmpty(adminPassword))
            {
                _logger.LogDebug("Checking for existing development admin user.");
                var adminUser = await _dbContext.Users.IgnoreQueryFilters().FirstOrDefaultAsync(u => u.UserName == "admin");
                if (adminUser == null)
                {
                    _logger.LogInformation("Creating development admin user.");
                    adminUser = new CheckBook.Domain.Security.User
                    {
                        UserName = "admin",
                        FullName = "System Administrator",
                        Role = "SuperAdmin",
                        PasswordHash = BCrypt.Net.BCrypt.HashPassword(adminPassword),
                        CompanyId = company.Id,
                        IsActive = true
                    };
                    
                    if (_dbContext.Database.IsRelational())
                    {
                        var sql = @"INSERT INTO ""Users"" (""UserName"", ""FullName"", ""Role"", ""PasswordHash"", ""CompanyId"", ""IsActive"", ""TokenVersion"", ""CreatedAt"")
                                    VALUES ({0}, {1}, {2}, {3}, {4}, {5}, {6}, {7})";
                        await _dbContext.Database.ExecuteSqlRawAsync(sql, 
                            adminUser.UserName, adminUser.FullName, adminUser.Role, 
                            adminUser.PasswordHash, adminUser.CompanyId, adminUser.IsActive, 1, DateTime.UtcNow);
                    }
                    else
                    {
                        // Fallback for InMemory tests
                        _dbContext.Users.Add(adminUser);
                        await _dbContext.SaveChangesAsync(); // In memory ignores tenant check if not strictly enforced
                    }
                    
                    _logger.LogInformation("Development admin user created.");
                }
                else 
                {
                    _logger.LogDebug("Development admin user already exists; verifying password sync.");
                    bool isPasswordValid = false;
                    try 
                    {
                        isPasswordValid = BCrypt.Net.BCrypt.Verify(adminPassword, adminUser.PasswordHash);
                    }
                    catch 
                    {
                        isPasswordValid = false;
                    }

                    if (!isPasswordValid)
                    {
                        _logger.LogInformation("Syncing development admin password from configuration.");
                        adminUser.PasswordHash = BCrypt.Net.BCrypt.HashPassword(adminPassword);
                        _dbContext.Users.Update(adminUser);
                        await _dbContext.SaveChangesAsync();
                        _logger.LogInformation("Development admin password synchronized.");
                    }
                    else
                    {
                        _logger.LogDebug("Development admin password is already in sync.");
                    }
                }
            }
            else 
            {
                _logger.LogDebug("SeedData:AdminPassword is empty or null; skipping development admin user seed.");
            }

            // Check if Transactions already seeded
            var anyJournalSeeded = await _dbContext.Journals.IgnoreQueryFilters().AnyAsync(j => j.CompanyId == company.Id && j.FinancialYearId == fy.Id);
            if (anyJournalSeeded)
            {
                return; // Already Seeded
            }

            // 4. Seed Accounting Transactions
            var journals = new List<Journal>();

            // Transaction 1: Opening Capital (Receipt)
            // Dr. Bank 10,00,000 | Cr. Capital 10,00,000
            journals.Add(new Journal
            {
                CompanyId = company.Id,
                FinancialYearId = fy.Id,
                VoucherDate = fy.StartDate,
                VoucherType = "Receipt",
                VoucherNo = "RCPT-001",
                Narration = "Opening Capital Introduced",
                Status = JournalStatus.Posted,
                IsAutoGenerated = false,
                IsOpening = true,
                CreatedAt = DateTime.UtcNow,
                CreatedBy = "System",
                Lines = new List<JournalLine>
                {
                    new() { AccountId = accountDict["BANK"].Id, Debit = 1000000, Credit = 0, Remarks = "Capital Intro" },
                    new() { AccountId = accountDict["CAP"].Id, Debit = 0, Credit = 1000000, Remarks = "Capital Intro" }
                }
            });

            // Transaction 2: Purchase Invoice
            // Purchase 10,000 | GST Input 1,800 | Supplier A 11,800
            journals.Add(new Journal
            {
                CompanyId = company.Id,
                FinancialYearId = fy.Id,
                VoucherDate = fy.StartDate.AddDays(5),
                VoucherType = "Journal",
                VoucherNo = "PURC-001",
                Narration = "Purchase Goods from Supplier A",
                Status = JournalStatus.Posted,
                IsAutoGenerated = true, // As it would come from Invoice Engine
                CreatedAt = DateTime.UtcNow,
                CreatedBy = "System",
                Lines = new List<JournalLine>
                {
                    new() { AccountId = accountDict["PURC"].Id, Debit = 10000, Credit = 0, Remarks = "Goods Purchase" },
                    new() { AccountId = accountDict["GST-IN"].Id, Debit = 1800, Credit = 0, Remarks = "GST Input @ 18%" },
                    new() { AccountId = accountDict["SUPP-A"].Id, Debit = 0, Credit = 11800, Remarks = "Purchase Bill Payable" }
                }
            });

            // Transaction 3: Sales Invoice
            // Customer A 17,700 | Sales 15,000 | GST Output 2,700
            journals.Add(new Journal
            {
                CompanyId = company.Id,
                FinancialYearId = fy.Id,
                VoucherDate = fy.StartDate.AddDays(10),
                VoucherType = "Journal",
                VoucherNo = "SALE-001",
                Narration = "Sale Goods to Customer A",
                Status = JournalStatus.Posted,
                IsAutoGenerated = true, // As it would come from Invoice Engine
                CreatedAt = DateTime.UtcNow,
                CreatedBy = "System",
                Lines = new List<JournalLine>
                {
                    new() { AccountId = accountDict["CUST-A"].Id, Debit = 17700, Credit = 0, Remarks = "Sales Bill Receivable" },
                    new() { AccountId = accountDict["SALES"].Id, Debit = 0, Credit = 15000, Remarks = "Goods Sold" },
                    new() { AccountId = accountDict["GST-OUT"].Id, Debit = 0, Credit = 2700, Remarks = "GST Output @ 18%" }
                }
            });

            // Transaction 4: Customer Receipt
            // Dr. Bank 10,000 | Cr. Customer A 10,000
            journals.Add(new Journal
            {
                CompanyId = company.Id,
                FinancialYearId = fy.Id,
                VoucherDate = fy.StartDate.AddDays(15),
                VoucherType = "Receipt",
                VoucherNo = "RCPT-002",
                Narration = "Part payment received from Customer A",
                Status = JournalStatus.Posted,
                IsAutoGenerated = false,
                CreatedAt = DateTime.UtcNow,
                CreatedBy = "System",
                Lines = new List<JournalLine>
                {
                    new() { AccountId = accountDict["BANK"].Id, Debit = 10000, Credit = 0, Remarks = "Payment Received" },
                    new() { AccountId = accountDict["CUST-A"].Id, Debit = 0, Credit = 10000, Remarks = "Payment Received" }
                }
            });

            // Transaction 5: Supplier Payment
            // Dr. Supplier A 5,000 | Cr. Bank 5,000
            journals.Add(new Journal
            {
                CompanyId = company.Id,
                FinancialYearId = fy.Id,
                VoucherDate = fy.StartDate.AddDays(20),
                VoucherType = "Payment",
                VoucherNo = "PYMT-001",
                Narration = "Part payment paid to Supplier A",
                Status = JournalStatus.Posted,
                IsAutoGenerated = false,
                CreatedAt = DateTime.UtcNow,
                CreatedBy = "System",
                Lines = new List<JournalLine>
                {
                    new() { AccountId = accountDict["SUPP-A"].Id, Debit = 5000, Credit = 0, Remarks = "Payment Paid" },
                    new() { AccountId = accountDict["BANK"].Id, Debit = 0, Credit = 5000, Remarks = "Payment Paid" }
                }
            });

            _dbContext.Journals.AddRange(journals);
            await _dbContext.SaveChangesAsync();

        }
    }
}








