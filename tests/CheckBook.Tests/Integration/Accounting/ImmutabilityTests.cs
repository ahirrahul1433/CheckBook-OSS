using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.EntityFrameworkCore;
using Xunit;
using CheckBook.Domain.Masters;
using CheckBook.Domain.Sales;
using CheckBook.Domain.Accounting;
using CheckBook.Infrastructure.Persistence;
using CheckBook.Infrastructure.Persistence.Services;
using CheckBook.Infrastructure.Accounting.Services;
using CheckBook.Application.Accounting.DTOs;
using CheckBook.Application.Common.Interfaces;

namespace CheckBook.Tests.Integration.Accounting
{
    public class ImmutabilityTests : IDisposable
    {
        private readonly ApplicationDbContext _db;
        private readonly VoucherService _voucherService;
        private readonly PeriodLockService _periodLockService;

        public ImmutabilityTests()
        {
            var options = new DbContextOptionsBuilder<ApplicationDbContext>()
                .UseInMemoryDatabase(databaseName: Guid.NewGuid().ToString())
                .ConfigureWarnings(w => w.Ignore(Microsoft.EntityFrameworkCore.Diagnostics.InMemoryEventId.TransactionIgnoredWarning))
                .Options;

            _db = new ApplicationDbContext(options, new MockExecutionContext());
            _periodLockService = new PeriodLockService(_db);
            var sequenceService = new RealSequenceService();
            
            _voucherService = new VoucherService(_db, sequenceService, _periodLockService);

            SetupDataAsync().GetAwaiter().GetResult();
        }

        private async Task SetupDataAsync()
        {
            _db.Companies.Add(new Company { CompanyCode = "T" + Guid.NewGuid().ToString("N").Substring(0, 6).ToUpper(), Id = 1, CompanyName = "Test Co", StateCode = "27" });
            _db.FinancialYears.Add(new FinancialYear { Id = 1, CompanyId = 1, StartDate = new DateTime(2023, 4, 1), EndDate = new DateTime(2024, 3, 31), IsClosed = false, YearName = "23-24", IsCurrent = true });

            _db.Accounts.Add(new Account { Id = 1, CompanyId = 1, AccountName = "Cash", AccountCode = "CASH01" });
            _db.Accounts.Add(new Account { Id = 10, CompanyId = 1, AccountName = "Customer XYZ", AccountCode = "CUS01" });

            _db.Parties.Add(new Party { Id = 2, CompanyId = 1, PartyName = "Customer XYZ", AccountId = 10, IsActive = true });

            await _db.SaveChangesAsync();
        }

        [Fact]
        public async Task Posted_Voucher_Cannot_Be_Modified()
        {
            var voucherDto = new VoucherCreateUpdateDto
            {
                CompanyId = 1,
                FinancialYearId = 1,
                VoucherDate = new DateTime(2023, 4, 18),
                VoucherType = "Receipt",
                Lines = new List<VoucherLineDto>
                {
                    new VoucherLineDto { AccountId = 1, Debit = 1000, Credit = 0 }, 
                    new VoucherLineDto { AccountId = 10, Debit = 0, Credit = 1000 }
                }
            };
            var voucher = await _voucherService.CreateVoucherAsync(voucherDto, "test_user");
            await _voucherService.PostVoucherAsync(voucher.Id, 1, "test_user");

            var ex = await Assert.ThrowsAsync<InvalidOperationException>(() => _voucherService.UpdateVoucherAsync(voucher.Id, voucherDto, "test_user"));
            Assert.Contains("posted", ex.Message.ToLower());
        }

        public void Dispose()
        {
            _db.Dispose();
        }
    }
}
