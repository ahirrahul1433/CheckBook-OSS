using CheckBook.Domain.Inventory;
using CheckBook.Domain.Sales;
using CheckBook.Domain.Security;
using CheckBook.Domain.Masters;
using CheckBook.Domain.Accounting;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.EntityFrameworkCore;
using CheckBook.Application.Masters.Interfaces;
using CheckBook.Application.Reports.Accounting.Interfaces;
using CheckBook.Domain.Common.Exceptions;
using CheckBook.Infrastructure.Accounting.Services;
using CheckBook.Infrastructure.Common.Helpers;
using CheckBook.Infrastructure.Persistence;

namespace CheckBook.Infrastructure.Masters.Services
{
    public class FinancialYearAdminService : IFinancialYearAdminService
    {
        private readonly ApplicationDbContext _context;
        private readonly ITrialBalanceService _trialBalanceService;

        public FinancialYearAdminService(ApplicationDbContext context, ITrialBalanceService? trialBalanceService = null)
        {
            _context = context;
            _trialBalanceService = trialBalanceService ?? new TrialBalanceService(context);
        }

        public async Task<IEnumerable<FinancialYear>> GetFinancialYearsAsync(int companyId)
        {
            return await _context.FinancialYears
                .Where(fy => fy.CompanyId == companyId)
                .ToListAsync();
        }

        public async Task<FinancialYear?> GetFinancialYearAsync(int id, int companyId)
        {
            return await _context.FinancialYears
                .FirstOrDefaultAsync(fy => fy.Id == id && fy.CompanyId == companyId);
        }

        public async Task<bool> HasOverlappingAsync(int companyId, DateTime startDate, DateTime endDate, int? id = null)
        {
            var query = _context.FinancialYears.Where(fy => fy.CompanyId == companyId);
            if (id.HasValue)
            {
                query = query.Where(fy => fy.Id != id.Value);
            }

            return await query.AnyAsync(fy =>
                (startDate >= fy.StartDate && startDate <= fy.EndDate) ||
                (endDate >= fy.StartDate && endDate <= fy.EndDate) ||
                (startDate <= fy.StartDate && endDate >= fy.EndDate));
        }

        public async Task CreateFinancialYearAsync(FinancialYear year)
        {
            var isRelational = _context.Database.IsRelational();
            await using var transaction = isRelational && _context.Database.CurrentTransaction == null
                ? await _context.Database.BeginTransactionAsync()
                : null;

            try
            {
                if (year.IsCurrent && year.CompanyId.HasValue)
                {
                    var others = await _context.FinancialYears
                        .Where(f => f.CompanyId == year.CompanyId && f.IsCurrent)
                        .ToListAsync();
                    foreach (var o in others)
                    {
                        o.IsCurrent = false;
                    }
                }

                _context.FinancialYears.Add(year);
                await _context.SaveChangesAsync();

                // Generate GST Periods for every calendar month covered from StartDate through EndDate
                var periods = new List<CheckBook.Domain.Taxation.GstPeriod>();
                var cursor = new DateTime(year.StartDate.Year, year.StartDate.Month, 1, 0, 0, 0, DateTimeKind.Utc);
                var endLimit = new DateTime(year.EndDate.Year, year.EndDate.Month, 1, 0, 0, 0, DateTimeKind.Utc);
                while (cursor <= endLimit)
                {
                    periods.Add(new CheckBook.Domain.Taxation.GstPeriod
                    {
                        CompanyId = year.CompanyId,
                        FinancialYearId = year.Id,
                        Year = cursor.Year,
                        Month = cursor.Month,
                        StartDate = cursor,
                        EndDate = new DateTime(cursor.Year, cursor.Month, DateTime.DaysInMonth(cursor.Year, cursor.Month), 23, 59, 59, DateTimeKind.Utc),
                        IsClosed = false
                    });
                    cursor = cursor.AddMonths(1);
                }
                _context.GstPeriods.AddRange(periods);
                await _context.SaveChangesAsync();

                if (transaction != null)
                {
                    await transaction.CommitAsync();
                }
            }
            catch
            {
                if (transaction != null)
                {
                    await transaction.RollbackAsync();
                }
                throw;
            }
        }

        public async Task UpdateFinancialYearAsync(FinancialYear existing, FinancialYear year)
        {
            if (year.IsCurrent && existing.CompanyId.HasValue)
            {
                var others = await _context.FinancialYears
                    .Where(f => f.CompanyId == existing.CompanyId && f.Id != existing.Id && f.IsCurrent)
                    .ToListAsync();
                foreach (var o in others)
                {
                    o.IsCurrent = false;
                }
            }

            existing.YearName = year.YearName;
            existing.StartDate = year.StartDate;
            existing.EndDate = year.EndDate;
            existing.IsCurrent = year.IsCurrent;
            existing.UpdatedAt = DateTime.UtcNow;

            _context.FinancialYears.Update(existing);
            await _context.SaveChangesAsync();
        }

        public async Task<FinancialYear?> ActivateFinancialYearAsync(int id, int companyId)
        {
            var years = await _context.FinancialYears
                .Where(f => f.CompanyId == companyId)
                .ToListAsync();

            var target = years.FirstOrDefault(f => f.Id == id);
            if (target == null) return null;

            foreach (var fy in years)
            {
                fy.IsCurrent = fy.Id == id;
            }

            await _context.SaveChangesAsync();
            return target;
        }

        public async Task DeleteFinancialYearAsync(FinancialYear year)
        {
            _context.FinancialYears.Remove(year);
            await _context.SaveChangesAsync();
        }

        public async Task CloseFinancialYearAsync(FinancialYear year, string username, int? targetNextFinancialYearId = null)
        {
            if (year.IsClosed)
                throw new InvalidOperationException("Financial Year is already closed.");

            var companyId = year.CompanyId ?? throw new InvalidOperationException("Financial Year is missing CompanyId.");

            var isRelational = _context.Database.IsRelational();
            await using var transaction = isRelational && _context.Database.CurrentTransaction == null
                ? await _context.Database.BeginTransactionAsync()
                : null;

            try
            {
                FinancialYear? nextFy = null;
                if (targetNextFinancialYearId.HasValue)
                {
                    nextFy = await _context.FinancialYears
                        .FirstOrDefaultAsync(f => f.Id == targetNextFinancialYearId.Value && f.CompanyId == companyId);
                    if (nextFy == null)
                        throw new KeyNotFoundException("Target next Financial Year not found.");
                    if (nextFy.Id == year.Id)
                        throw new InvalidOperationException("Target next Financial Year must differ from the closing Financial Year.");
                    if (nextFy.IsClosed)
                        throw new InvalidOperationException("Target next Financial Year is already closed.");
                }
                else
                {
                    nextFy = await _context.FinancialYears
                        .Where(f => f.CompanyId == companyId && f.StartDate > year.EndDate && !f.IsClosed)
                        .OrderBy(f => f.StartDate)
                        .FirstOrDefaultAsync();
                }

                var tbRows = await _trialBalanceService.GetTrialBalanceAsync(companyId, year.Id, year.EndDate);
                var accountGroups = await _context.AccountGroups
                    .AsNoTracking()
                    .Where(g => g.CompanyId == companyId)
                    .Select(g => new { g.GroupName, g.Nature, g.ParentGroupName })
                    .ToListAsync();
                var groupClassification = accountGroups
                    .GroupBy(g => g.GroupName, StringComparer.OrdinalIgnoreCase)
                    .ToDictionary(g => g.Key, g => (g.First().Nature, g.First().ParentGroupName), StringComparer.OrdinalIgnoreCase);
                var lines = new List<JournalLine>();
                decimal netProfit = 0m;

                if (tbRows.Count > 0)
                {
                    foreach (var row in tbRows)
                    {
                        decimal dr = row.ClosingDebit ?? 0m;
                        decimal cr = row.ClosingCredit ?? 0m;

                        groupClassification.TryGetValue(row.AccountGroup ?? string.Empty, out var groupInfo);
                        if (AccountingGroupHelper.IsPnLGroup(row.AccountGroup, groupInfo.Nature, groupInfo.ParentGroupName))
                        {
                            netProfit += cr - dr;
                        }
                        else if (dr > 0m || cr > 0m)
                        {
                            lines.Add(new JournalLine
                            {
                                CompanyId = companyId,
                                AccountId = row.AccountId,
                                Debit = dr,
                                Credit = cr,
                                Remarks = $"Opening carry-forward from FY {year.YearName}"
                            });
                        }
                    }
                }

                if (nextFy == null)
                {
                    if (lines.Count > 0 || netProfit != 0m)
                    {
                        throw new BusinessException("Please create the next Financial Year before closing so opening balances can be carried forward.");
                    }
                }
                else
                {
                    bool openingExists = await _context.Journals
                        .AnyAsync(j => j.CompanyId == companyId &&
                                       j.FinancialYearId == nextFy.Id &&
                                       j.IsOpening &&
                                       j.Status == JournalStatus.Posted &&
                                       !j.IsReversal);
                    if (openingExists)
                        throw new InvalidOperationException($"Opening carry-forward journal already exists for Financial Year '{nextFy.YearName}'.");

                    if (netProfit != 0m)
                    {
                        var retainedAcc = await _context.Accounts
                            .FirstOrDefaultAsync(a => a.CompanyId == companyId && (a.AccountCode == "EQT003" || a.AccountCode == "EQT001"))
                            ?? await _context.Accounts
                                .FirstOrDefaultAsync(a => a.CompanyId == companyId && a.AccountGroup == "Equity");

                        if (retainedAcc == null)
                            throw new InvalidOperationException("No Equity / Retained Earnings account (EQT003/EQT001) found for profit/loss carry-forward.");

                        lines.Add(new JournalLine
                        {
                            CompanyId = companyId,
                            AccountId = retainedAcc.Id,
                            Debit = netProfit < 0m ? Math.Abs(netProfit) : 0m,
                            Credit = netProfit > 0m ? netProfit : 0m,
                            Remarks = $"Net {(netProfit >= 0m ? "Profit" : "Loss")} carry-forward from FY {year.YearName}"
                        });
                    }

                    if (lines.Count > 0)
                    {
                        _context.Journals.Add(new Journal
                        {
                            CompanyId = companyId,
                            FinancialYearId = nextFy.Id,
                            VoucherDate = nextFy.StartDate,
                            VoucherType = "Journal",
                            VoucherNo = $"OPEN-{nextFy.YearName}",
                            Narration = $"Opening Balance Carry-Forward from FY {year.YearName}",
                            Status = JournalStatus.Posted,
                            IsAutoGenerated = true,
                            IsOpening = true,
                            CreatedAt = DateTime.UtcNow,
                            CreatedBy = username,
                            Lines = lines
                        });
                    }
                }

                year.IsClosed = true;
                year.UpdatedAt = DateTime.UtcNow;
                year.UpdatedBy = username;

                _context.FinancialYears.Update(year);
                await _context.SaveChangesAsync();

                if (transaction != null)
                {
                    await transaction.CommitAsync();
                }
            }
            catch
            {
                if (transaction != null)
                {
                    await transaction.RollbackAsync();
                }
                throw;
            }
        }

        public async Task UpdateLastLockedDateAsync(FinancialYear year, DateTime lockDate, string username)
        {
            year.LastLockedDate = lockDate;
            year.LockedAt = DateTime.UtcNow;
            year.LockedBy = username;

            _context.FinancialYears.Update(year);
            await _context.SaveChangesAsync();
        }
    }
}
