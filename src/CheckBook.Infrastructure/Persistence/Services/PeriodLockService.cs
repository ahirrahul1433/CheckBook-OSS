using CheckBook.Application.Reports.Accounting.DTOs;
using CheckBook.Application.Reports.Accounting.Interfaces;
using CheckBook.Application.Accounting.Interfaces;
using Microsoft.EntityFrameworkCore;
using System;
using CheckBook.Application.Accounting.DTOs;
using CheckBook.Application.Sales.DTOs;
using CheckBook.Application.Sales.Interfaces;
using CheckBook.Application.Inventory.DTOs;
using CheckBook.Application.Inventory.Interfaces;
using CheckBook.Application.Common.Interfaces;
using System.Threading.Tasks;

namespace CheckBook.Infrastructure.Persistence.Services
{
    public class PeriodLockService(ApplicationDbContext context) : IPeriodLockService
    {
        private readonly ApplicationDbContext _context = context;

        public async Task ValidateVoucherDateAsync(int companyId, DateTime date)
        {
            var fy = await _context.FinancialYears.FirstOrDefaultAsync(f => f.CompanyId == companyId && date.Date >= f.StartDate.Date && date.Date <= f.EndDate.Date);

            if (fy == null)
            {
                throw new InvalidOperationException("Financial year not found.");
            }

            if (fy.IsClosed)
            {
                throw new InvalidOperationException($"Financial Year '{fy.YearName}' is fully closed. No entries are permitted.");
            }

            if (fy.LastLockedDate.HasValue && date.Date <= fy.LastLockedDate.Value.Date)
            {
                throw new InvalidOperationException($"Accounting period is locked up to {fy.LastLockedDate.Value:dd-MMM-yyyy}. Cannot modify entry on {date:dd-MMM-yyyy}.");
            }
            
            // Phase 7: GST Period checking
            var gstPeriod = await _context.GstPeriods.FirstOrDefaultAsync(g => g.CompanyId == companyId && g.FinancialYearId == fy.Id && g.Year == date.Year && g.Month == date.Month);
            if (gstPeriod != null && gstPeriod.IsClosed)
            {
                throw new InvalidOperationException($"GST Period for {date:MMM yyyy} is closed. Cannot modify tax-impacting entries.");
            }
        }
    }
}




