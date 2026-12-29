using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.EntityFrameworkCore;
using CheckBook.Application.Reports.Purchase.DTOs;
using CheckBook.Application.Reports.Purchase.Interfaces;
using CheckBook.Domain.Sales;
using CheckBook.Infrastructure.Common.Helpers;
using CheckBook.Infrastructure.Persistence;

namespace CheckBook.Infrastructure.Purchase.Reports.Services
{
    public class PurchaseReportService(ApplicationDbContext context) : IPurchaseReportService
    {
        private readonly ApplicationDbContext _context = context;

        private static decimal SignFor(string invoiceType) =>
            invoiceType == "PurchaseReturn" ? -1m : 1m;

        public async Task<IEnumerable<SupplierWisePurchaseDto>> GetSupplierWisePurchaseAsync(int companyId, DateTime fromDate, DateTime toDate)
        {
            var fromUtc = UtcDateRange.ToUtcStart(fromDate);
            var toUtc = UtcDateRange.ToUtcEnd(toDate);

            var query = _context.Invoices
                .AsNoTracking()
                .Where(i => i.CompanyId == companyId &&
                            (i.InvoiceType == "Purchase" || i.InvoiceType == "PurchaseReturn") &&
                            !i.IsCancelled &&
                            i.InvoiceDate >= fromUtc &&
                            i.InvoiceDate <= toUtc)
                .GroupBy(i => new { i.PartyId, i.Party!.PartyName })
                .Select(g => new SupplierWisePurchaseDto
                {
                    PartyId = g.Key.PartyId,
                    PartyName = g.Key.PartyName,
                    InvoiceCount = g.Count(i => i.InvoiceType == "Purchase"),
                    TotalGrossAmount = g.Sum(i => i.InvoiceType == "PurchaseReturn" ? -i.GrossAmount : i.GrossAmount),
                    TotalDiscount = g.Sum(i => i.InvoiceType == "PurchaseReturn" ? -i.DiscountAmount : i.DiscountAmount),
                    TotalTaxAmount = g.Sum(i => (i.InvoiceType == "PurchaseReturn" ? -1m : 1m) * (i.CGSTAmount + i.SGSTAmount + i.IGSTAmount + i.CessAmount)),
                    TotalNetAmount = g.Sum(i => i.InvoiceType == "PurchaseReturn" ? -i.NetAmount : i.NetAmount)
                });

            return await query.ToListAsync();
        }

        public async Task<IEnumerable<ProductWisePurchaseDto>> GetProductWisePurchaseAsync(int companyId, DateTime fromDate, DateTime toDate)
        {
            var fromUtc = UtcDateRange.ToUtcStart(fromDate);
            var toUtc = UtcDateRange.ToUtcEnd(toDate);

            var query = _context.InvoiceItems
                .AsNoTracking()
                .Where(i => i.Invoice!.CompanyId == companyId &&
                            (i.Invoice.InvoiceType == "Purchase" || i.Invoice.InvoiceType == "PurchaseReturn") &&
                            !i.Invoice.IsCancelled &&
                            i.Invoice.InvoiceDate >= fromUtc &&
                            i.Invoice.InvoiceDate <= toUtc)
                .GroupBy(i => new { i.ProductId, i.Product!.ProductName })
                .Select(g => new ProductWisePurchaseDto
                {
                    ProductId = g.Key.ProductId,
                    ProductName = g.Key.ProductName,
                    TotalQuantity = g.Sum(i => i.Invoice!.InvoiceType == "PurchaseReturn" ? -i.Quantity : i.Quantity),
                    TotalPurchaseValue = g.Sum(i => (i.Invoice!.InvoiceType == "PurchaseReturn" ? -1m : 1m) * ((i.Quantity * i.Rate) - i.Discount))
                });

            return await query.ToListAsync();
        }

        public async Task<IEnumerable<PurchaseSummaryDto>> GetPurchaseSummaryAsync(int companyId, DateTime fromDate, DateTime toDate, string groupBy = "Day")
        {
            var fromUtc = UtcDateRange.ToUtcStart(fromDate);
            var toUtc = UtcDateRange.ToUtcEnd(toDate);

            var invoices = await _context.Invoices
                .AsNoTracking()
                .Where(i => i.CompanyId == companyId &&
                            (i.InvoiceType == "Purchase" || i.InvoiceType == "PurchaseReturn") &&
                            !i.IsCancelled &&
                            i.InvoiceDate >= fromUtc &&
                            i.InvoiceDate <= toUtc)
                .ToListAsync();

            IEnumerable<IGrouping<DateTime, Invoice>> grouped = groupBy == "Month"
                ? invoices.GroupBy(i => UtcDateRange.MonthStartUtc(i.InvoiceDate))
                : invoices.GroupBy(i => UtcDateRange.DayStartUtc(i.InvoiceDate));

            return grouped.Select(g => new PurchaseSummaryDto
            {
                Date = g.Key,
                InvoiceCount = g.Count(i => i.InvoiceType == "Purchase"),
                TotalGrossAmount = g.Sum(i => SignFor(i.InvoiceType) * i.GrossAmount),
                TotalDiscount = g.Sum(i => SignFor(i.InvoiceType) * i.DiscountAmount),
                TotalTaxAmount = g.Sum(i => SignFor(i.InvoiceType) * (i.CGSTAmount + i.SGSTAmount + i.IGSTAmount + i.CessAmount)),
                TotalNetAmount = g.Sum(i => SignFor(i.InvoiceType) * i.NetAmount)
            }).OrderBy(x => x.Date).ToList();
        }

        public async Task<IEnumerable<PurchaseTaxSummaryDto>> GetTaxSummaryAsync(int companyId, DateTime fromDate, DateTime toDate)
        {
            var fromUtc = UtcDateRange.ToUtcStart(fromDate);
            var toUtc = UtcDateRange.ToUtcEnd(toDate);

            var invoices = await _context.Invoices
                .AsNoTracking()
                .Where(i => i.CompanyId == companyId &&
                            (i.InvoiceType == "Purchase" || i.InvoiceType == "PurchaseReturn") &&
                            !i.IsCancelled &&
                            i.InvoiceDate >= fromUtc &&
                            i.InvoiceDate <= toUtc)
                .ToListAsync();

            var result = new List<PurchaseTaxSummaryDto>
            {
                new PurchaseTaxSummaryDto { TaxType = "CGST", TotalTaxAmount = invoices.Sum(i => SignFor(i.InvoiceType) * i.CGSTAmount) },
                new PurchaseTaxSummaryDto { TaxType = "SGST", TotalTaxAmount = invoices.Sum(i => SignFor(i.InvoiceType) * i.SGSTAmount) },
                new PurchaseTaxSummaryDto { TaxType = "IGST", TotalTaxAmount = invoices.Sum(i => SignFor(i.InvoiceType) * i.IGSTAmount) },
                new PurchaseTaxSummaryDto { TaxType = "Cess", TotalTaxAmount = invoices.Sum(i => SignFor(i.InvoiceType) * i.CessAmount) }
            };

            return result.Where(x => x.TotalTaxAmount != 0);
        }
    }
}
