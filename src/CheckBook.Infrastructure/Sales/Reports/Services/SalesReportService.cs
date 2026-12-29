using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.EntityFrameworkCore;
using CheckBook.Application.Reports.Sales.DTOs;
using CheckBook.Application.Reports.Sales.Interfaces;
using CheckBook.Domain.Sales;
using CheckBook.Infrastructure.Common.Helpers;
using CheckBook.Infrastructure.Persistence;

namespace CheckBook.Infrastructure.Sales.Reports.Services
{
    public class SalesReportService(ApplicationDbContext context) : ISalesReportService
    {
        private readonly ApplicationDbContext _context = context;

        private static decimal SignFor(string invoiceType) =>
            invoiceType == "SalesReturn" ? -1m : 1m;

        public async Task<IEnumerable<CustomerWiseSalesDto>> GetCustomerWiseSalesAsync(int companyId, DateTime fromDate, DateTime toDate)
        {
            var fromUtc = UtcDateRange.ToUtcStart(fromDate);
            var toUtc = UtcDateRange.ToUtcEnd(toDate);

            var query = _context.Invoices
                .AsNoTracking()
                .Where(i => i.CompanyId == companyId &&
                            (i.InvoiceType == "Sales" || i.InvoiceType == "SalesReturn") &&
                            !i.IsCancelled &&
                            i.InvoiceDate >= fromUtc &&
                            i.InvoiceDate <= toUtc)
                .GroupBy(i => new { i.PartyId, i.Party!.PartyName })
                .Select(g => new CustomerWiseSalesDto
                {
                    PartyId = g.Key.PartyId,
                    PartyName = g.Key.PartyName,
                    InvoiceCount = g.Count(i => i.InvoiceType == "Sales"),
                    TotalGrossAmount = g.Sum(i => i.InvoiceType == "SalesReturn" ? -i.GrossAmount : i.GrossAmount),
                    TotalDiscount = g.Sum(i => i.InvoiceType == "SalesReturn" ? -i.DiscountAmount : i.DiscountAmount),
                    TotalTaxAmount = g.Sum(i => (i.InvoiceType == "SalesReturn" ? -1m : 1m) * (i.CGSTAmount + i.SGSTAmount + i.IGSTAmount + i.CessAmount)),
                    TotalNetAmount = g.Sum(i => i.InvoiceType == "SalesReturn" ? -i.NetAmount : i.NetAmount)
                });

            return await query.ToListAsync();
        }

        public async Task<IEnumerable<ProductWiseSalesDto>> GetProductWiseSalesAsync(int companyId, DateTime fromDate, DateTime toDate)
        {
            var fromUtc = UtcDateRange.ToUtcStart(fromDate);
            var toUtc = UtcDateRange.ToUtcEnd(toDate);

            var query = _context.InvoiceItems
                .AsNoTracking()
                .Where(i => i.Invoice!.CompanyId == companyId &&
                            (i.Invoice.InvoiceType == "Sales" || i.Invoice.InvoiceType == "SalesReturn") &&
                            !i.Invoice.IsCancelled &&
                            i.Invoice.InvoiceDate >= fromUtc &&
                            i.Invoice.InvoiceDate <= toUtc)
                .GroupBy(i => new { i.ProductId, i.Product!.ProductName })
                .Select(g => new ProductWiseSalesDto
                {
                    ProductId = g.Key.ProductId,
                    ProductName = g.Key.ProductName,
                    TotalQuantity = g.Sum(i => i.Invoice!.InvoiceType == "SalesReturn" ? -i.Quantity : i.Quantity),
                    TotalSalesValue = g.Sum(i => (i.Invoice!.InvoiceType == "SalesReturn" ? -1m : 1m) * ((i.Quantity * i.Rate) - i.Discount))
                });

            return await query.ToListAsync();
        }

        public async Task<IEnumerable<SalesSummaryDto>> GetSalesSummaryAsync(int companyId, DateTime fromDate, DateTime toDate, string groupBy = "Day")
        {
            var fromUtc = UtcDateRange.ToUtcStart(fromDate);
            var toUtc = UtcDateRange.ToUtcEnd(toDate);

            var invoices = await _context.Invoices
                .AsNoTracking()
                .Where(i => i.CompanyId == companyId &&
                            (i.InvoiceType == "Sales" || i.InvoiceType == "SalesReturn") &&
                            !i.IsCancelled &&
                            i.InvoiceDate >= fromUtc &&
                            i.InvoiceDate <= toUtc)
                .ToListAsync();

            IEnumerable<IGrouping<DateTime, Invoice>> grouped = groupBy == "Month"
                ? invoices.GroupBy(i => UtcDateRange.MonthStartUtc(i.InvoiceDate))
                : invoices.GroupBy(i => UtcDateRange.DayStartUtc(i.InvoiceDate));

            return grouped.Select(g => new SalesSummaryDto
            {
                Date = g.Key,
                InvoiceCount = g.Count(i => i.InvoiceType == "Sales"),
                TotalGrossAmount = g.Sum(i => SignFor(i.InvoiceType) * i.GrossAmount),
                TotalDiscount = g.Sum(i => SignFor(i.InvoiceType) * i.DiscountAmount),
                TotalTaxAmount = g.Sum(i => SignFor(i.InvoiceType) * (i.CGSTAmount + i.SGSTAmount + i.IGSTAmount + i.CessAmount)),
                TotalNetAmount = g.Sum(i => SignFor(i.InvoiceType) * i.NetAmount)
            }).OrderBy(x => x.Date).ToList();
        }

        public async Task<IEnumerable<TaxSummaryDto>> GetTaxSummaryAsync(int companyId, DateTime fromDate, DateTime toDate)
        {
            var fromUtc = UtcDateRange.ToUtcStart(fromDate);
            var toUtc = UtcDateRange.ToUtcEnd(toDate);

            var invoices = await _context.Invoices
                .AsNoTracking()
                .Where(i => i.CompanyId == companyId &&
                            (i.InvoiceType == "Sales" || i.InvoiceType == "SalesReturn") &&
                            !i.IsCancelled &&
                            i.InvoiceDate >= fromUtc &&
                            i.InvoiceDate <= toUtc)
                .ToListAsync();

            var result = new List<TaxSummaryDto>
            {
                new TaxSummaryDto { TaxType = "CGST", TotalTaxAmount = invoices.Sum(i => SignFor(i.InvoiceType) * i.CGSTAmount) },
                new TaxSummaryDto { TaxType = "SGST", TotalTaxAmount = invoices.Sum(i => SignFor(i.InvoiceType) * i.SGSTAmount) },
                new TaxSummaryDto { TaxType = "IGST", TotalTaxAmount = invoices.Sum(i => SignFor(i.InvoiceType) * i.IGSTAmount) },
                new TaxSummaryDto { TaxType = "Cess", TotalTaxAmount = invoices.Sum(i => SignFor(i.InvoiceType) * i.CessAmount) }
            };

            return result.Where(x => x.TotalTaxAmount != 0);
        }

        public async Task<RouteSheetDto> GetRouteSheetAsync(int companyId, string? area, DateTime fromDate, DateTime toDate)
        {
            var fromUtc = UtcDateRange.ToUtcStart(fromDate);
            var toUtc = UtcDateRange.ToUtcEnd(toDate);
            var trimmedArea = area?.Trim();

            var activeParties = await _context.Parties
                .AsNoTracking()
                .Where(p => p.CompanyId == companyId && p.IsActive)
                .ToListAsync();

            var availableAreas = activeParties
                .Select(p => p.Area.Trim())
                .Where(a => !string.IsNullOrEmpty(a))
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .OrderBy(a => a)
                .ToList();

            var filteredParties = string.IsNullOrEmpty(trimmedArea)
                ? activeParties
                : activeParties.Where(p => string.Equals(p.Area.Trim(), trimmedArea, StringComparison.OrdinalIgnoreCase)).ToList();

            var partyIds = filteredParties.Select(p => p.Id).ToHashSet();

            var salesInvoices = await _context.Invoices
                .AsNoTracking()
                .Include(i => i.Items!)
                .ThenInclude(ii => ii.Product)
                .Where(i => i.CompanyId == companyId &&
                            !i.IsCancelled &&
                            i.InvoiceType == "Sales" &&
                            i.InvoiceDate >= fromUtc &&
                            i.InvoiceDate <= toUtc &&
                            partyIds.Contains(i.PartyId))
                .ToListAsync();

            var loadingItems = salesInvoices
                .SelectMany(i => i.Items ?? Enumerable.Empty<CheckBook.Domain.Sales.InvoiceItem>())
                .GroupBy(ii => ii.ProductId)
                .Select(g =>
                {
                    var firstProd = g.First().Product;
                    decimal upb = (firstProd != null && firstProd.UnitsPerBox > 1) ? firstProd.UnitsPerBox : 1m;
                    decimal totalQty = g.Sum(x => x.Quantity);
                    decimal totalFree = g.Sum(x => x.FreeQuantity);
                    decimal combined = totalQty + totalFree;
                    int boxes = upb > 1 ? (int)Math.Floor(combined / upb) : 0;
                    decimal remPcs = upb > 1 ? (combined % upb) : combined;

                    return new RouteLoadingItemDto
                    {
                        ProductId = g.Key,
                        ProductName = firstProd?.ProductName ?? $"Product #{g.Key}",
                        Unit = firstProd?.Unit ?? "PCS",
                        UnitsPerBox = upb,
                        TotalQty = totalQty,
                        TotalFreeQty = totalFree,
                        TotalBoxes = boxes,
                        RemainingPcs = remPcs
                    };
                })
                .OrderBy(x => x.ProductName)
                .ToList();

            var accountIds = filteredParties.Select(p => p.AccountId).Distinct().ToList();
            var accountTotals = await _context.JournalLines
                .AsNoTracking()
                .Where(jl => jl.Journal != null &&
                             jl.Journal.CompanyId == companyId &&
                             (jl.Journal.Status == CheckBook.Domain.Accounting.JournalStatus.Posted ||
                              jl.Journal.Status == CheckBook.Domain.Accounting.JournalStatus.Reversed) &&
                             accountIds.Contains(jl.AccountId))
                .GroupBy(jl => jl.AccountId)
                .Select(g => new
                {
                    AccountId = g.Key,
                    Net = (g.Sum(x => (decimal?)x.Debit) ?? 0m) - (g.Sum(x => (decimal?)x.Credit) ?? 0m)
                })
                .ToDictionaryAsync(x => x.AccountId, x => x.Net);

            var salesByParty = salesInvoices
                .GroupBy(i => i.PartyId)
                .ToDictionary(
                    g => g.Key,
                    g => (Total: g.Sum(x => x.NetAmount), Count: g.Count()));

            var collectionRows = new List<RouteCollectionRowDto>();
            foreach (var p in filteredParties)
            {
                accountTotals.TryGetValue(p.AccountId, out decimal totalReceivable);
                salesByParty.TryGetValue(p.Id, out var periodInfo);

                if (totalReceivable == 0m && periodInfo.Count == 0)
                    continue;

                collectionRows.Add(new RouteCollectionRowDto
                {
                    PartyId = p.Id,
                    PartyName = p.PartyName,
                    ContactPerson = p.ContactPerson,
                    Area = p.Area,
                    City = p.City,
                    MobileNo = p.MobileNo,
                    PreviousBalance = totalReceivable - periodInfo.Total,
                    PeriodSales = periodInfo.Total,
                    TotalReceivable = totalReceivable,
                    InvoiceCount = periodInfo.Count
                });
            }

            collectionRows = collectionRows
                .OrderByDescending(r => r.TotalReceivable)
                .ThenBy(r => r.PartyName)
                .ToList();

            return new RouteSheetDto
            {
                AvailableAreas = availableAreas,
                LoadingItems = loadingItems,
                CollectionRows = collectionRows
            };
        }
    }
}
