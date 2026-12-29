using CheckBook.Application.Reports.Accounting.DTOs;
using CheckBook.Application.Reports.Accounting.Interfaces;
using CheckBook.Application.Accounting.DTOs;
using CheckBook.Application.Accounting.Interfaces;
using CheckBook.Application.Sales.DTOs;
using CheckBook.Application.Sales.Interfaces;
using CheckBook.Application.Inventory.DTOs;
using CheckBook.Application.Inventory.Interfaces;
using CheckBook.Application.Common.Interfaces;
using CheckBook.Infrastructure.Administration.Services;
using CheckBook.Infrastructure.Persistence;
using CheckBook.Domain.Accounting;
using CheckBook.Domain.Sales;
using CheckBook.Domain.Inventory;
using CheckBook.Domain.Masters;

namespace CheckBook.Infrastructure.Accounting.Services
{
    public class FinancialYearSeedService : IFinancialYearSeedService
    {
        private readonly ApplicationDbContext _context;
        private readonly Func<DateTime> _utcNowProvider;

        public FinancialYearSeedService(
            ApplicationDbContext context,
            Func<DateTime>? utcNowProvider = null)
        {
            _context = context;
            _utcNowProvider = utcNowProvider ?? (() => DateTime.UtcNow);
        }

        public async Task SeedDefaultFinancialYearAsync(int companyId)
        {
            var utcNow = _utcNowProvider();
            if (utcNow.Kind != DateTimeKind.Utc)
            {
                utcNow = DateTime.SpecifyKind(utcNow, DateTimeKind.Utc);
            }

            // Always resolve Indian Standard Time (Asia/Kolkata, UTC+05:30) so UTC/Linux
            // servers seed the right FY between 00:00 and 05:30 IST on March 31 / April 1.
            var istToday = TimeZoneInfo.ConvertTimeFromUtc(
                utcNow,
                DatabaseBackupService.ResolveIstTimeZone()).Date;

            int startYear =
                istToday.Month >= 4
                ? istToday.Year
                : istToday.Year - 1;

            var fy = new FinancialYear
            {
                CompanyId = companyId,
                YearName = $"{startYear}-{startYear + 1}",

                StartDate = new DateTime(
         startYear,
         4,
         1,
         0,
         0,
         0,
         DateTimeKind.Utc),

                EndDate = new DateTime(
         startYear + 1,
         3,
         31,
         23,
         59,
         59,
         DateTimeKind.Utc),

                IsCurrent = true,
                IsClosed = false
            };

            _context.FinancialYears.Add(fy);

            await _context.SaveChangesAsync();
        }
    }
}





