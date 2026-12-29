using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.EntityFrameworkCore;
using Xunit;
using CheckBook.Domain.Masters;
using CheckBook.Domain.Sales;
using CheckBook.Domain.Accounting;
using CheckBook.Domain.Inventory;
using CheckBook.Domain.Common;
using CheckBook.Infrastructure.Persistence;
using CheckBook.Infrastructure.Persistence.Services;
using CheckBook.Infrastructure.Accounting.Services;
using CheckBook.Infrastructure.Sales.Services;
using CheckBook.Application.Accounting.DTOs;
using CheckBook.Application.Sales.DTOs;
using CheckBook.Application.Common.Interfaces;

namespace CheckBook.Tests.Integration.Accounting
{
    public class RealSequenceService : ISequenceService
    {
        private int _count = 0;
        public Task<string> GetNextDocumentNumberAsync(int companyId, int fyId, string documentType, string prefix)
        {
            _count++;
            return Task.FromResult($"{prefix}-{documentType}-{_count}");
        }
    }

    public class FinancialYearLockIntegrationTests : IDisposable
    {
        private readonly ApplicationDbContext _db;
        private readonly VoucherService _voucherService;
        private readonly InvoiceService _invoiceService;
        private readonly PeriodLockService _periodLockService;

        public FinancialYearLockIntegrationTests()
        {
            var options = new DbContextOptionsBuilder<ApplicationDbContext>()
                .UseInMemoryDatabase(databaseName: Guid.NewGuid().ToString()).ConfigureWarnings(w => w.Ignore(Microsoft.EntityFrameworkCore.Diagnostics.InMemoryEventId.TransactionIgnoredWarning))
                .Options;

            _db = new ApplicationDbContext(options, new MockExecutionContext());
            
            _periodLockService = new PeriodLockService(_db);
            var sequenceService = new RealSequenceService();
            
            _voucherService = new VoucherService(_db, sequenceService, _periodLockService);
            _invoiceService = new InvoiceService(_db, sequenceService, _periodLockService, new MockAuditService());

            SetupDataAsync().GetAwaiter().GetResult();
        }

        private async Task SetupDataAsync()
        {
            _db.Companies.Add(new Company { CompanyCode = "T" + Guid.NewGuid().ToString("N").Substring(0, 6).ToUpper(), Id = 1, CompanyName = "Test Co", StateCode = "27" });
            
            // FY1: Closed
            _db.FinancialYears.Add(new FinancialYear { Id = 1, CompanyId = 1, StartDate = new DateTime(2022, 4, 1), EndDate = new DateTime(2023, 3, 31), IsClosed = true, YearName = "22-23" });
            
            // FY2: Open, but locked until May 31
            _db.FinancialYears.Add(new FinancialYear { Id = 2, CompanyId = 1, StartDate = new DateTime(2023, 4, 1), EndDate = new DateTime(2024, 3, 31), IsClosed = false, LastLockedDate = new DateTime(2023, 5, 31), YearName = "23-24" });

            _db.Accounts.Add(new Account { Id = 1, CompanyId = 1, AccountName = "Cash", AccountCode = "CASH01" });
            _db.Accounts.Add(new Account { Id = 2, CompanyId = 1, AccountName = "Sales", AccountCode = "SALES01" });

            _db.Parties.Add(new Party { Id = 1, CompanyId = 1, PartyName = "Cust", AccountId = 1 });
            _db.Products.Add(new Product { Id = 1, CompanyId = 1, ProductName = "Item", IsStockItem = false });
            _db.Warehouses.Add(new Warehouse { Id = 1, CompanyId = 1, WarehouseCode = "W1" });

            await _db.SaveChangesAsync();
        }

        [Fact]
        public async Task Transaction_InsideOpenPeriod_Succeeds()
        {
            var dto = new VoucherCreateUpdateDto
            {
                CompanyId = 1,
                FinancialYearId = 2,
                VoucherDate = new DateTime(2023, 6, 15), // After lock date May 31
                VoucherType = "Journal",
                Lines = new List<VoucherLineDto>
                {
                    new VoucherLineDto { AccountId = 1, Debit = 100, Credit = 0 },
                    new VoucherLineDto { AccountId = 2, Debit = 0, Credit = 100 }
                }
            };

            var result = await _voucherService.CreateVoucherAsync(dto, "user");
            Assert.True(result.Id > 0);
        }

        [Fact]
        public async Task Transaction_OutsideAllowedPeriod_Fails()
        {
            var dto = new VoucherCreateUpdateDto
            {
                CompanyId = 1,
                FinancialYearId = 2,
                VoucherDate = new DateTime(2023, 5, 10), // Before lock date May 31
                VoucherType = "Journal",
                Lines = new List<VoucherLineDto>
                {
                    new VoucherLineDto { AccountId = 1, Debit = 100, Credit = 0 },
                    new VoucherLineDto { AccountId = 2, Debit = 0, Credit = 100 }
                }
            };

            var ex = await Assert.ThrowsAsync<InvalidOperationException>(() => _voucherService.CreateVoucherAsync(dto, "user"));
            Assert.Contains("locked up to", ex.Message);
            
            // Prove blocked transaction leaves no partial DB changes
            var journals = await _db.Journals.ToListAsync();
            Assert.Empty(journals);
        }

        [Fact]
        public async Task Closed_FY_Posting_Fails()
        {
            var dto = new VoucherCreateUpdateDto
            {
                CompanyId = 1,
                FinancialYearId = 1,
                VoucherDate = new DateTime(2022, 10, 10), // Inside FY1
                VoucherType = "Journal",
                Lines = new List<VoucherLineDto>
                {
                    new VoucherLineDto { AccountId = 1, Debit = 100, Credit = 0 },
                    new VoucherLineDto { AccountId = 2, Debit = 0, Credit = 100 }
                }
            };

            var ex = await Assert.ThrowsAsync<InvalidOperationException>(() => _voucherService.CreateVoucherAsync(dto, "user"));
            Assert.Contains("Cannot post to a closed Financial Year", ex.Message);
        }

        [Fact]
        public async Task Historical_Posted_Voucher_Cannot_Be_Edited()
        {
            var dto = new VoucherCreateUpdateDto
            {
                CompanyId = 1,
                FinancialYearId = 2,
                VoucherDate = new DateTime(2023, 6, 10),
                VoucherType = "Journal",
                Lines = new List<VoucherLineDto>
                {
                    new VoucherLineDto { AccountId = 1, Debit = 100, Credit = 0 },
                    new VoucherLineDto { AccountId = 2, Debit = 0, Credit = 100 }
                }
            };

            var result = await _voucherService.CreateVoucherAsync(dto, "user");
            await _voucherService.PostVoucherAsync(result.Id, 1, "user");

            var updateDto = new VoucherCreateUpdateDto
            {
                CompanyId = 1,
                FinancialYearId = 2,
                VoucherDate = new DateTime(2023, 6, 10),
                VoucherType = "Journal",
                Lines = new List<VoucherLineDto>
                {
                    new VoucherLineDto { AccountId = 1, Debit = 200, Credit = 0 },
                    new VoucherLineDto { AccountId = 2, Debit = 0, Credit = 200 }
                }
            };

            var ex = await Assert.ThrowsAsync<InvalidOperationException>(() => _voucherService.UpdateVoucherAsync(result.Id, updateDto, "user"));
            Assert.Contains("Only Draft vouchers can be edited", ex.Message);
        }

        public void Dispose()
        {
            _db.Dispose();
        }
    }

    public class MockExecutionContext : IExecutionContext
    {
        public int? TenantId => 1;
        public int? ActorId => 1;
        public ActorType Type => ActorType.User;
        public string Username => "test_user";
        public string Role => "Admin";
        public bool IsAuthenticated => true;
        public void Initialize(int? tenantId, int? actorId, ActorType type, string username, string role, bool isAuthenticated) {}
    }
    
    public class MockAuditService : IAuditService
    {
        public Task LogActionAsync(int companyId, string entityName, string entityId, string action, string changedBy, string details) => Task.CompletedTask;
        public Task<System.Collections.Generic.List<CheckBook.Domain.Audit.AuditLog>> GetByEntityAsync(int companyId, string entityName, int entityId) => Task.FromResult(new System.Collections.Generic.List<CheckBook.Domain.Audit.AuditLog>());
        public Task<System.Collections.Generic.List<CheckBook.Domain.Audit.AuditLog>> GetByCompanyAsync(int companyId, DateTime? from, DateTime? to, int page, int pageSize) => Task.FromResult(new System.Collections.Generic.List<CheckBook.Domain.Audit.AuditLog>());
    }
}
