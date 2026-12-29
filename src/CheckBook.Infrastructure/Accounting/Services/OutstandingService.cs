using CheckBook.Application.Accounting.DTOs;
using CheckBook.Application.Accounting.Interfaces;
using CheckBook.Infrastructure.Common.Helpers;
using CheckBook.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;

namespace CheckBook.Infrastructure.Accounting.Services
{
    public class OutstandingService(ApplicationDbContext dbContext) : IOutstandingService
    {
        private readonly ApplicationDbContext _context = dbContext;

        private async Task<List<OutstandingDto>> GetOutstandingInternalAsync(int companyId, int? partyId, DateTime? asOfDate, int? invoiceId, bool outstandingOnly, string[] invoiceTypes)
        {
            var query = _context.Invoices
                .AsNoTracking()
                .Where(i => i.CompanyId == companyId && !i.IsCancelled && invoiceTypes.Contains(i.InvoiceType));

            var asOfEndUtc = asOfDate.HasValue ? UtcDateRange.ToUtcEnd(asOfDate.Value) : (DateTime?)null;

            if (partyId.HasValue)
            {
                query = query.Where(i => i.PartyId == partyId.Value);
            }
            if (asOfEndUtc.HasValue)
            {
                query = query.Where(i => i.InvoiceDate <= asOfEndUtc.Value);
            }
            if (invoiceId.HasValue)
            {
                query = query.Where(i => i.Id == invoiceId.Value);
            }

            var invoices = await query
                .Select(i => new
                {
                    i.Id,
                    i.InvoiceNo,
                    i.InvoiceDate,
                    i.InvoiceType,
                    i.PartyId,
                    PartyAccountId = i.Party != null ? i.Party.AccountId : 0,
                    i.NetAmount
                })
                .ToListAsync();
            var result = new List<OutstandingDto>();

            var totalsMap = new Dictionary<(int InvoiceId, int AccountId), (decimal Debit, decimal Credit)>();
            var fallbackTotalsMap = new Dictionary<int, (decimal Debit, decimal Credit)>();

            if (invoices.Count > 0)
            {
                var invoiceIds = invoices.Select(i => i.Id).ToList();

                var journalQuery = _context.JournalLines
                    .AsNoTracking()
                    .Where(jl => jl.Journal!.CompanyId == companyId &&
                                 (jl.Journal.Status == CheckBook.Domain.Accounting.JournalStatus.Posted ||
                                  jl.Journal.Status == CheckBook.Domain.Accounting.JournalStatus.Reversed) &&
                                 jl.InvoiceId != null &&
                                 invoiceIds.Contains(jl.InvoiceId.Value));

                if (asOfEndUtc.HasValue)
                {
                    journalQuery = journalQuery.Where(jl => jl.Journal!.VoucherDate <= asOfEndUtc.Value);
                }

                var totalsByInvoiceAndAccount = await journalQuery
                    .GroupBy(jl => new { InvoiceId = jl.InvoiceId!.Value, jl.AccountId })
                    .Select(g => new
                    {
                        g.Key.InvoiceId,
                        g.Key.AccountId,
                        Debit = g.Sum(x => x.Debit),
                        Credit = g.Sum(x => x.Credit)
                    })
                    .ToListAsync();

                foreach (var row in totalsByInvoiceAndAccount)
                {
                    totalsMap[(row.InvoiceId, row.AccountId)] = (row.Debit, row.Credit);
                }
                foreach (var grp in totalsByInvoiceAndAccount.GroupBy(x => x.InvoiceId))
                {
                    fallbackTotalsMap[grp.Key] = (grp.Sum(x => x.Debit), grp.Sum(x => x.Credit));
                }
            }

            foreach (var inv in invoices)
            {
                decimal totalDebit = 0m;
                decimal totalCredit = 0m;
                if (inv.PartyAccountId > 0)
                {
                    if (totalsMap.TryGetValue((inv.Id, inv.PartyAccountId), out var totals))
                    {
                        totalDebit = totals.Debit;
                        totalCredit = totals.Credit;
                    }
                }
                else if (fallbackTotalsMap.TryGetValue(inv.Id, out var fb))
                {
                    totalDebit = fb.Debit;
                    totalCredit = fb.Credit;
                }

                decimal totalAmount = inv.NetAmount;
                decimal allocatedAmount = 0;
                decimal outstandingAmount = 0;

                if (inv.InvoiceType == "Sales" || inv.InvoiceType == "SalesReturn")
                {
                    // Customer side: Sales (Debit) increases receivable (+); SalesReturn (Credit) reduces receivable (-)
                    outstandingAmount = totalDebit - totalCredit;
                    allocatedAmount = inv.InvoiceType == "Sales" ? totalCredit : totalDebit;
                }
                else if (inv.InvoiceType == "Purchase" || inv.InvoiceType == "PurchaseReturn")
                {
                    // Supplier side: Purchase (Credit) increases payable (+); PurchaseReturn (Debit) reduces payable (-)
                    outstandingAmount = totalCredit - totalDebit;
                    allocatedAmount = inv.InvoiceType == "Purchase" ? totalDebit : totalCredit;
                }

                // If somehow it's over-allocated (which shouldn't happen with our validation, but just in case), 
                // outstanding could be negative. We preserve exact remaining balance logic as requested.

                if (!outstandingOnly || outstandingAmount != 0)
                {
                    result.Add(new OutstandingDto
                    {
                        InvoiceId = inv.Id,
                        InvoiceNo = inv.InvoiceNo,
                        InvoiceDate = inv.InvoiceDate,
                        InvoiceType = inv.InvoiceType,
                        PartyId = inv.PartyId,
                        AccountId = inv.PartyAccountId,
                        TotalAmount = totalAmount,
                        AllocatedAmount = allocatedAmount,
                        OutstandingAmount = outstandingAmount
                    });
                }
            }

            // F-04 + H-01 + H-02: Include active Party Opening Balances (including child Debtor/Creditor groups)
            // and net posted unallocated (on-account) Receipt/Payment movements against those opening balances.
            if (!invoiceId.HasValue)
            {
                bool isCustomerSide = invoiceTypes.Contains("Sales");
                var companyGroups = await _context.AccountGroups
                    .AsNoTracking()
                    .Where(g => g.CompanyId == companyId && g.IsActive)
                    .Select(g => new { g.GroupName, g.ParentGroupName })
                    .ToListAsync();

                var partyControlGroups = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
                {
                    "Sundry Debtors",
                    "Sundry Creditors"
                };
                bool addedGroup;
                do
                {
                    addedGroup = false;
                    foreach (var g in companyGroups)
                    {
                        if (!string.IsNullOrWhiteSpace(g.ParentGroupName) &&
                            partyControlGroups.Contains(g.ParentGroupName) &&
                            partyControlGroups.Add(g.GroupName))
                        {
                            addedGroup = true;
                        }
                    }
                } while (addedGroup);

                var controlGroupList = partyControlGroups.ToList();
                var partyQuery = _context.Parties
                    .AsNoTracking()
                    .Where(p => p.CompanyId == companyId &&
                                p.IsActive &&
                                p.AccountId > 0 &&
                                p.Account != null &&
                                p.Account.IsActive &&
                                p.Account.AccountGroup != null &&
                                controlGroupList.Contains(p.Account.AccountGroup));

                if (partyId.HasValue)
                {
                    partyQuery = partyQuery.Where(p => p.Id == partyId.Value);
                }

                var activeParties = await partyQuery
                    .Select(p => new { p.Id, p.AccountId })
                    .ToListAsync();

                if (activeParties.Count > 0)
                {
                    var refDate = (asOfEndUtc ?? DateTime.UtcNow).Date;
                    var fyList = await _context.FinancialYears
                        .AsNoTracking()
                        .Where(f => f.CompanyId == companyId)
                        .Select(f => new { f.Id, f.StartDate, f.EndDate, f.IsCurrent, f.IsClosed })
                        .ToListAsync();

                    var targetFy = fyList
                        .Where(f => f.StartDate.Date <= refDate && f.EndDate.Date >= refDate)
                        .OrderByDescending(f => f.IsCurrent)
                        .ThenByDescending(f => f.StartDate)
                        .FirstOrDefault()
                        ?? fyList
                            .Where(f => !f.IsClosed)
                            .OrderByDescending(f => f.IsCurrent)
                            .ThenByDescending(f => f.StartDate)
                            .FirstOrDefault()
                        ?? fyList
                            .OrderByDescending(f => f.StartDate)
                            .FirstOrDefault();

                    var partyAccountIds = activeParties.Select(p => p.AccountId).Distinct().ToList();
                    var unallocQuery = _context.JournalLines
                        .AsNoTracking()
                        .Where(jl => jl.Journal != null &&
                                     jl.Journal.CompanyId == companyId &&
                                     (jl.Journal.Status == CheckBook.Domain.Accounting.JournalStatus.Posted ||
                                      jl.Journal.Status == CheckBook.Domain.Accounting.JournalStatus.Reversed) &&
                                     jl.InvoiceId == null &&
                                     partyAccountIds.Contains(jl.AccountId));

                    if (targetFy != null)
                    {
                        var targetFyId = targetFy.Id;
                        unallocQuery = unallocQuery.Where(jl => jl.Journal!.FinancialYearId == targetFyId);
                    }
                    if (asOfEndUtc.HasValue)
                    {
                        unallocQuery = unallocQuery.Where(jl => jl.Journal!.VoucherDate <= asOfEndUtc.Value);
                    }

                    var unallocLines = await unallocQuery
                        .Select(jl => new
                        {
                            jl.AccountId,
                            jl.Debit,
                            jl.Credit,
                            IsOpeningLine = jl.Journal!.IsOpening || jl.Journal!.VoucherType == "Opening",
                            VoucherDate = jl.Journal!.VoucherDate
                        })
                        .ToListAsync();

                    var byAccount = unallocLines
                        .GroupBy(x => x.AccountId)
                        .ToDictionary(
                            g => g.Key,
                            g => new
                            {
                                OpeningDr = g.Where(x => x.IsOpeningLine).Sum(x => x.Debit),
                                OpeningCr = g.Where(x => x.IsOpeningLine).Sum(x => x.Credit),
                                TotalDr = g.Sum(x => x.Debit),
                                TotalCr = g.Sum(x => x.Credit),
                                OpeningDate = g.Where(x => x.IsOpeningLine).Select(x => (DateTime?)x.VoucherDate).Max() ?? g.Max(x => x.VoucherDate)
                            });

                    foreach (var p in activeParties)
                    {
                        if (!byAccount.TryGetValue(p.AccountId, out var acc))
                            continue;

                        decimal openingNetDr = acc.OpeningDr - acc.OpeningCr;
                        if (openingNetDr == 0m)
                            continue;

                        decimal netDr = acc.TotalDr - acc.TotalCr;
                        if (isCustomerSide && netDr > 0m)
                        {
                            decimal totalAmt = openingNetDr > 0m ? openingNetDr : netDr;
                            decimal allocatedAmt = totalAmt > netDr ? (totalAmt - netDr) : 0m;
                            result.Add(new OutstandingDto
                            {
                                InvoiceId = 0,
                                InvoiceNo = "Opening Balance",
                                InvoiceDate = acc.OpeningDate,
                                InvoiceType = "OpeningBalance",
                                PartyId = p.Id,
                                AccountId = p.AccountId,
                                TotalAmount = totalAmt,
                                AllocatedAmount = allocatedAmt,
                                OutstandingAmount = netDr
                            });
                        }
                        else if (!isCustomerSide && netDr < 0m)
                        {
                            decimal payableAmt = Math.Abs(netDr);
                            decimal totalAmt = openingNetDr < 0m ? Math.Abs(openingNetDr) : payableAmt;
                            decimal allocatedAmt = totalAmt > payableAmt ? (totalAmt - payableAmt) : 0m;
                            result.Add(new OutstandingDto
                            {
                                InvoiceId = 0,
                                InvoiceNo = "Opening Balance",
                                InvoiceDate = acc.OpeningDate,
                                InvoiceType = "OpeningBalance",
                                PartyId = p.Id,
                                AccountId = p.AccountId,
                                TotalAmount = totalAmt,
                                AllocatedAmount = allocatedAmt,
                                OutstandingAmount = payableAmt
                            });
                        }
                    }
                }
            }

            return result;
        }

        public async Task<List<OutstandingDto>> GetCustomerOutstandingAsync(int companyId, int? partyId = null, DateTime? asOfDate = null, int? invoiceId = null, bool outstandingOnly = true)
        {
            return await GetOutstandingInternalAsync(companyId, partyId, asOfDate, invoiceId, outstandingOnly, new[] { "Sales", "SalesReturn" });
        }

        public async Task<List<OutstandingDto>> GetSupplierOutstandingAsync(int companyId, int? partyId = null, DateTime? asOfDate = null, int? invoiceId = null, bool outstandingOnly = true)
        {
            return await GetOutstandingInternalAsync(companyId, partyId, asOfDate, invoiceId, outstandingOnly, new[] { "Purchase", "PurchaseReturn" });
        }

        public async Task<OutstandingAgeingReportDto> GetOutstandingAgeingAsync(int companyId, string type = "Customer", DateTime? asOfDate = null, string? area = null)
        {
            bool isSupplier = string.Equals(type?.Trim(), "Supplier", StringComparison.OrdinalIgnoreCase);
            string normalizedType = isSupplier ? "Supplier" : "Customer";
            DateTime effectiveAsOf = UtcDateRange.DayStartUtc(
                asOfDate.HasValue ? UtcDateRange.ToUtcStart(asOfDate.Value) : DateTime.UtcNow);

            var bills = isSupplier
                ? await GetSupplierOutstandingAsync(companyId, null, effectiveAsOf, null, outstandingOnly: true)
                : await GetCustomerOutstandingAsync(companyId, null, effectiveAsOf, null, outstandingOnly: true);

            var parties = await _context.Parties
                .AsNoTracking()
                .Where(p => p.CompanyId == companyId)
                .ToListAsync();

            var partyMap = parties.ToDictionary(p => p.Id);

            var availableAreas = parties
                .Where(p => p.IsActive && (p.PartyType == normalizedType || p.PartyType == "Both"))
                .Select(p => p.Area?.Trim() ?? string.Empty)
                .Where(a => !string.IsNullOrEmpty(a))
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .OrderBy(a => a, StringComparer.OrdinalIgnoreCase)
                .ToList();

            var billIds = bills.Where(b => b.InvoiceId > 0).Select(b => b.InvoiceId).Distinct().ToList();
            var dueDates = billIds.Count == 0
                ? new Dictionary<int, DateTime?>()
                : await _context.Invoices
                    .AsNoTracking()
                    .Where(i => billIds.Contains(i.Id))
                    .ToDictionaryAsync(i => i.Id, i => i.DueDate);

            string? normalizedArea = string.IsNullOrWhiteSpace(area) ? null : area.Trim();

            var partyRows = new List<PartyAgeingRowDto>();
            foreach (var grp in bills.GroupBy(b => b.PartyId))
            {
                partyMap.TryGetValue(grp.Key, out var party);
                string partyArea = party?.Area?.Trim() ?? string.Empty;

                if (normalizedArea != null && !string.Equals(partyArea, normalizedArea, StringComparison.OrdinalIgnoreCase))
                    continue;

                var billDtos = new List<BillAgeingDto>();
                decimal b0 = 0m, b31 = 0m, b61 = 0m, b90 = 0m;
                int oldestDays = 0;

                foreach (var bill in grp.OrderBy(b => b.InvoiceDate).ThenBy(b => b.InvoiceNo))
                {
                    int ageDays = Math.Max(0, (effectiveAsOf - bill.InvoiceDate.Date).Days);
                    string bucket = ageDays <= 30
                        ? "0-30"
                        : ageDays <= 60
                            ? "31-60"
                            : ageDays <= 90
                                ? "61-90"
                                : "90+";

                    switch (bucket)
                    {
                        case "0-30": b0 += bill.OutstandingAmount; break;
                        case "31-60": b31 += bill.OutstandingAmount; break;
                        case "61-90": b61 += bill.OutstandingAmount; break;
                        default: b90 += bill.OutstandingAmount; break;
                    }

                    if (ageDays > oldestDays) oldestDays = ageDays;

                    dueDates.TryGetValue(bill.InvoiceId, out var dueDate);
                    billDtos.Add(new BillAgeingDto
                    {
                        InvoiceId = bill.InvoiceId,
                        InvoiceNo = bill.InvoiceNo,
                        InvoiceDate = bill.InvoiceDate,
                        DueDate = dueDate,
                        TotalAmount = bill.TotalAmount,
                        AllocatedAmount = bill.AllocatedAmount,
                        OutstandingAmount = bill.OutstandingAmount,
                        AgeDays = ageDays,
                        Bucket = bucket
                    });
                }

                decimal partyTotal = b0 + b31 + b61 + b90;
                partyRows.Add(new PartyAgeingRowDto
                {
                    PartyId = grp.Key,
                    PartyName = party?.PartyName ?? $"Party #{grp.Key}",
                    Area = partyArea,
                    MobileNo = party?.MobileNo ?? string.Empty,
                    Bucket0To30 = b0,
                    Bucket31To60 = b31,
                    Bucket61To90 = b61,
                    Bucket90Plus = b90,
                    TotalOutstanding = partyTotal,
                    OldestBillDays = oldestDays,
                    Bills = billDtos
                });
            }

            partyRows = partyRows
                .OrderByDescending(p => p.TotalOutstanding)
                .ThenByDescending(p => p.OldestBillDays)
                .ThenBy(p => p.PartyName, StringComparer.OrdinalIgnoreCase)
                .ToList();

            return new OutstandingAgeingReportDto
            {
                AsOfDate = effectiveAsOf,
                Type = normalizedType,
                TotalOutstanding = partyRows.Sum(p => p.TotalOutstanding),
                Total0To30 = partyRows.Sum(p => p.Bucket0To30),
                Total31To60 = partyRows.Sum(p => p.Bucket31To60),
                Total61To90 = partyRows.Sum(p => p.Bucket61To90),
                Total90Plus = partyRows.Sum(p => p.Bucket90Plus),
                AvailableAreas = availableAreas,
                Parties = partyRows
            };
        }
    }
}
