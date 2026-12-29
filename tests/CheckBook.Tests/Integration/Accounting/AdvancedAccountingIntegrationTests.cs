using System;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.EntityFrameworkCore;
using Xunit;
using CheckBook.Domain.Accounting;
using CheckBook.Domain.Masters;
using CheckBook.Infrastructure.Authentication;

namespace CheckBook.Tests.Integration.Accounting
{
    public partial class PostedVoucherImmutabilityTests
    {
        [Fact]
        public async Task Cross_Company_Adversarial_Test()
        {
            await SetupTestDataAsync();
            var otherCompanyId = CompanyId + 1;
            
            var ctxAdmin = CreateExecutionContext(CompanyId, 1, CheckBook.Domain.Common.ActorType.User, "Admin", "SuperAdmin");
            using var dbAdmin = GetDbContext(ctxAdmin);
            
            if (!await dbAdmin.Companies.IgnoreQueryFilters().AnyAsync(c => c.Id == otherCompanyId))
            {
                dbAdmin.Companies.Add(new Company { CompanyCode = "T" + Guid.NewGuid().ToString("N").Substring(0, 6).ToUpper(), Id = otherCompanyId, CompanyName = "Other", OwnerName = "O", MobileNo = "22", Email = "e@m.c", Address = "A", GSTNo = "", StateCode = "24", IsActive = true });
                await dbAdmin.SaveChangesAsync();
            }

            var ctx2 = CreateExecutionContext(otherCompanyId);
            using var db2 = GetDbContext(ctx2);
            var otherAccount = new Account { Id = 90002, CompanyId = otherCompanyId, AccountName = "Evil Account", AccountGroup = "Sundry Debtors", OpeningBalance = 0, OpeningBalanceType = "Dr", IsActive = true };
            if (!await db2.Accounts.AnyAsync(a => a.Id == 90002)) {
                db2.Accounts.Add(otherAccount);
                await db2.SaveChangesAsync();
            }

            var ctx1 = CreateExecutionContext(CompanyId);
            using var db1 = GetDbContext(ctx1);

            var journal = new Journal
            {
                CompanyId = CompanyId, FinancialYearId = FYId, VoucherDate = DateTime.UtcNow,
                VoucherType = "Journal", VoucherNo = "XCOMP-02", Status = JournalStatus.Posted,
                Lines = new System.Collections.Generic.List<JournalLine>
                {
                    new JournalLine { AccountId = 90002, CompanyId = otherCompanyId, Debit = 500, Credit = 0 }, 
                    new JournalLine { AccountId = SalesAccountId, CompanyId = CompanyId, Debit = 0, Credit = 500 }
                }
            };
            db1.Journals.Add(journal);

            var ex = await Assert.ThrowsAsync<DbUpdateException>(() => db1.SaveChangesAsync());
            Assert.Contains("FK_JournalLines_Accounts", ex.InnerException?.Message ?? ex.Message);
        }
    }
}
