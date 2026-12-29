using CheckBook.Application.Reports.Taxation.DTOs;
using CheckBook.Application.Reports.Taxation.Interfaces;
using CheckBook.Domain.Masters;
using CheckBook.Domain.Sales;
using CheckBook.Domain.Taxation;
using CheckBook.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;

namespace CheckBook.Infrastructure.Reports.Taxation
{
    public partial class GstReportService(ApplicationDbContext context) : IGstReportService
    {
        private readonly ApplicationDbContext _context = context;

        public async Task<Gstr1SummaryDto> GetGstr1SummaryAsync(int companyId, int year, int month)
        {
            ValidatePeriod(year, month);
            var (monthStart, nextMonthStart) = GetUtcMonthRange(year, month);

            var invoices = await _context.Invoices
                .AsNoTracking()
                .Include(i => i.Items)
                .Include(i => i.AdditionalCharges)
                .Where(i => i.CompanyId == companyId &&
                            !i.IsCancelled &&
                            i.InvoiceDate >= monthStart &&
                            i.InvoiceDate < nextMonthStart &&
                            (i.InvoiceType == "Sales" || i.InvoiceType == "SalesReturn"))
                .ToListAsync();

            decimal totalTaxable = 0m, totalCgst = 0m, totalSgst = 0m, totalIgst = 0m, totalCess = 0m;
            foreach (var inv in invoices)
            {
                decimal sign = inv.InvoiceType == "SalesReturn" ? -1m : 1m;
                totalTaxable += sign * ComputeInvoiceTaxable(inv);
                var (cgst, sgst, igst, cess) = GetInvoiceTaxes(inv);
                totalCgst += sign * cgst;
                totalSgst += sign * sgst;
                totalIgst += sign * igst;
                totalCess += sign * cess;
            }

            return new Gstr1SummaryDto
            {
                InvoiceCount = invoices.Count,
                TotalTaxableValue = Round2(totalTaxable),
                TotalCGST = Round2(totalCgst),
                TotalSGST = Round2(totalSgst),
                TotalIGST = Round2(totalIgst),
                TotalCess = Round2(totalCess)
            };
        }

        public async Task<Gstr3bSummaryDto> GetGstr3bSummaryAsync(int companyId, int year, int month)
        {
            ValidatePeriod(year, month);
            var (monthStart, nextMonthStart) = GetUtcMonthRange(year, month);

            var invoices = await _context.Invoices
                .AsNoTracking()
                .Include(i => i.Items)
                .Include(i => i.AdditionalCharges)
                .Where(i => i.CompanyId == companyId &&
                            !i.IsCancelled &&
                            i.InvoiceDate >= monthStart &&
                            i.InvoiceDate < nextMonthStart)
                .ToListAsync();

            var dto = new Gstr3bSummaryDto();

            decimal outTaxable = 0m, outCgst = 0m, outSgst = 0m, outIgst = 0m, outCess = 0m;
            decimal rcmTaxable = 0m, rcmCgst = 0m, rcmSgst = 0m, rcmIgst = 0m, rcmCess = 0m;
            decimal elCgst = 0m, elSgst = 0m, elIgst = 0m, elCess = 0m;
            decimal elRcmCgst = 0m, elRcmSgst = 0m, elRcmIgst = 0m, elRcmCess = 0m;
            decimal inelCgst = 0m, inelSgst = 0m, inelIgst = 0m, inelCess = 0m;

            foreach (var inv in invoices)
            {
                var (invCgst, invSgst, invIgst, invCess) = GetInvoiceTaxes(inv);

                if (inv.InvoiceType == "Sales" || inv.InvoiceType == "SalesReturn")
                {
                    int sign = inv.InvoiceType == "Sales" ? 1 : -1;
                    outTaxable += sign * ComputeInvoiceTaxable(inv);
                    outCgst += sign * invCgst;
                    outSgst += sign * invSgst;
                    outIgst += sign * invIgst;
                    outCess += sign * invCess;
                }
                else if (inv.InvoiceType == "Purchase" || inv.InvoiceType == "PurchaseReturn")
                {
                    int sign = inv.InvoiceType == "Purchase" ? 1 : -1;
                    var items = inv.Items ?? Array.Empty<InvoiceItem>();

                    decimal itemsElCgst = 0m, itemsElSgst = 0m, itemsElIgst = 0m, itemsElCess = 0m;
                    decimal itemsInelCgst = 0m, itemsInelSgst = 0m, itemsInelIgst = 0m, itemsInelCess = 0m;

                    foreach (var it in items)
                    {
                        if (it.ItcEligibility == ItcEligibility.Ineligible)
                        {
                            itemsInelCgst += it.CGSTAmount;
                            itemsInelSgst += it.SGSTAmount;
                            itemsInelIgst += it.IGSTAmount;
                            itemsInelCess += it.CessAmount;
                        }
                        else
                        {
                            itemsElCgst += it.CGSTAmount;
                            itemsElSgst += it.SGSTAmount;
                            itemsElIgst += it.IGSTAmount;
                            itemsElCess += it.CessAmount;
                        }
                    }

                    decimal chargeCgst = Math.Max(0m, invCgst - (itemsElCgst + itemsInelCgst));
                    decimal chargeSgst = Math.Max(0m, invSgst - (itemsElSgst + itemsInelSgst));
                    decimal chargeIgst = Math.Max(0m, invIgst - (itemsElIgst + itemsInelIgst));
                    decimal chargeCess = Math.Max(0m, invCess - (itemsElCess + itemsInelCess));

                    if (inv.IsReverseCharge)
                    {
                        rcmTaxable += sign * ComputeInvoiceTaxable(inv);
                        rcmCgst += sign * invCgst;
                        rcmSgst += sign * invSgst;
                        rcmIgst += sign * invIgst;
                        rcmCess += sign * invCess;

                        elRcmCgst += sign * (itemsElCgst + chargeCgst);
                        elRcmSgst += sign * (itemsElSgst + chargeSgst);
                        elRcmIgst += sign * (itemsElIgst + chargeIgst);
                        elRcmCess += sign * (itemsElCess + chargeCess);
                    }
                    else
                    {
                        elCgst += sign * (itemsElCgst + chargeCgst);
                        elSgst += sign * (itemsElSgst + chargeSgst);
                        elIgst += sign * (itemsElIgst + chargeIgst);
                        elCess += sign * (itemsElCess + chargeCess);
                    }

                    inelCgst += sign * itemsInelCgst;
                    inelSgst += sign * itemsInelSgst;
                    inelIgst += sign * itemsInelIgst;
                    inelCess += sign * itemsInelCess;
                }
            }

            dto.OutwardTaxableValue = Round2(outTaxable);
            dto.OutwardCGST = Round2(outCgst);
            dto.OutwardSGST = Round2(outSgst);
            dto.OutwardIGST = Round2(outIgst);
            dto.OutwardCess = Round2(outCess);

            dto.InwardRcmTaxableValue = Round2(rcmTaxable);
            dto.InwardRcmCGST = Round2(rcmCgst);
            dto.InwardRcmSGST = Round2(rcmSgst);
            dto.InwardRcmIGST = Round2(rcmIgst);
            dto.InwardRcmCess = Round2(rcmCess);

            dto.EligibleItcCGST = Round2(elCgst);
            dto.EligibleItcSGST = Round2(elSgst);
            dto.EligibleItcIGST = Round2(elIgst);
            dto.EligibleItcCess = Round2(elCess);

            dto.EligibleRcmItcCGST = Round2(elRcmCgst);
            dto.EligibleRcmItcSGST = Round2(elRcmSgst);
            dto.EligibleRcmItcIGST = Round2(elRcmIgst);
            dto.EligibleRcmItcCess = Round2(elRcmCess);

            dto.IneligibleItcCGST = Round2(inelCgst);
            dto.IneligibleItcSGST = Round2(inelSgst);
            dto.IneligibleItcIGST = Round2(inelIgst);
            dto.IneligibleItcCess = Round2(inelCess);

            return dto;
        }

        public async Task<IEnumerable<CdnrReportDto>> GetCdnrReportAsync(int companyId, int year, int month)
        {
            ValidatePeriod(year, month);
            var (monthStart, nextMonthStart) = GetUtcMonthRange(year, month);

            var returns = await _context.Invoices
                .AsNoTracking()
                .Include(i => i.Items)
                .Include(i => i.AdditionalCharges)
                .Where(i => i.CompanyId == companyId &&
                            !i.IsCancelled &&
                            i.InvoiceDate >= monthStart &&
                            i.InvoiceDate < nextMonthStart &&
                            (i.InvoiceType == "SalesReturn" || i.InvoiceType == "PurchaseReturn"))
                .ToListAsync();

            var originalInvoiceIds = returns.Where(r => r.OriginalInvoiceId.HasValue).Select(r => r.OriginalInvoiceId!.Value).Distinct().ToList();
            var originalInvoices = originalInvoiceIds.Count == 0
                ? new Dictionary<int, string>()
                : await _context.Invoices
                    .AsNoTracking()
                    .Where(i => originalInvoiceIds.Contains(i.Id))
                    .ToDictionaryAsync(i => i.Id, i => i.InvoiceNo);

            var report = new List<CdnrReportDto>();
            foreach (var r in returns)
            {
                string origNo = r.OriginalInvoiceId.HasValue && originalInvoices.TryGetValue(r.OriginalInvoiceId.Value, out var oNo)
                    ? oNo
                    : "";

                var (cgst, sgst, igst, cess) = GetInvoiceTaxes(r);
                report.Add(new CdnrReportDto
                {
                    NoteNo = r.InvoiceNo,
                    OriginalInvoiceNo = origNo,
                    NoteType = r.InvoiceType == "SalesReturn" ? "Credit Note" : "Debit Note",
                    NoteReason = r.NoteReason ?? "",
                    TaxableValue = Round2(ComputeInvoiceTaxable(r)),
                    CGSTAmount = Round2(cgst),
                    SGSTAmount = Round2(sgst),
                    IGSTAmount = Round2(igst),
                    CessAmount = Round2(cess)
                });
            }

            return report;
        }

        private async Task<(Company? Company, List<Invoice> Invoices, Dictionary<int, string> OrigInvNoMap)> LoadPeriodGstDataAsync(int companyId, int year, int month)
        {
            var (monthStart, nextMonthStart) = GetUtcMonthRange(year, month);
            var company = await _context.Companies.AsNoTracking().FirstOrDefaultAsync(c => c.Id == companyId);
            var invoices = await _context.Invoices
                .AsNoTracking()
                .Include(i => i.Party)
                .Include(i => i.AdditionalCharges)
                .Include(i => i.Items!)
                    .ThenInclude(it => it.Product)
                .Where(i => i.CompanyId == companyId &&
                            !i.IsCancelled &&
                            i.InvoiceDate >= monthStart &&
                            i.InvoiceDate < nextMonthStart)
                .ToListAsync();

            var origIds = invoices.Where(r => r.OriginalInvoiceId.HasValue).Select(r => r.OriginalInvoiceId!.Value).Distinct().ToList();
            var origMap = origIds.Count == 0
                ? new Dictionary<int, string>()
                : await _context.Invoices.AsNoTracking().Where(i => origIds.Contains(i.Id)).ToDictionaryAsync(i => i.Id, i => i.InvoiceNo);

            return (company, invoices, origMap);
        }

        private static (DateTime MonthStart, DateTime NextMonthStart) GetUtcMonthRange(int year, int month)
        {
            var start = new DateTime(year, month, 1, 0, 0, 0, DateTimeKind.Utc);
            return (start, start.AddMonths(1));
        }

        private static void ValidatePeriod(int year, int month)
        {
            if (month is < 1 or > 12)
                throw new ArgumentException("Month must be between 1 and 12.", nameof(month));
            if (year is < 1900 or > 2200)
                throw new ArgumentException("Year must be between 1900 and 2200.", nameof(year));
        }

        private static bool IsRegisteredParty(Party? party)
            => party != null && party.RegistrationType != RegistrationType.Unregistered && !string.IsNullOrWhiteSpace(party.GSTIN);

        private static string NormalizeGstin(string? gstin)
            => string.IsNullOrWhiteSpace(gstin) ? string.Empty : gstin.Trim().ToUpperInvariant();

        private static string NormalizeUqc(string? unit)
            => string.IsNullOrWhiteSpace(unit) ? "PCS" : unit.Trim().ToUpperInvariant();

        private static decimal ComputeItemTaxable(Invoice invoice, InvoiceItem item)
        {
            if (item.TaxableAmount > 0m)
                return item.TaxableAmount;

            decimal netLineBase = Round2(item.Quantity * item.Rate) - Round2(item.Discount);
            if (netLineBase <= 0m)
                return 0m;

            if (invoice.IsTaxInclusive)
            {
                decimal combinedRate = item.GSTPercent + item.CessPercent;
                if (combinedRate > 0m)
                    return Round2(netLineBase * 100m / (100m + combinedRate));
            }

            return netLineBase;
        }

        private static decimal GetInvoiceAdditionalChargesTaxable(Invoice invoice)
        {
            if (invoice.AdditionalCharges != null && invoice.AdditionalCharges.Count > 0)
            {
                return invoice.AdditionalCharges
                    .Where(c => !string.Equals(c.ChargeType, "TCS", StringComparison.OrdinalIgnoreCase) || c.GSTPercent > 0m)
                    .Sum(c => c.Amount);
            }
            return invoice.AdditionalChargesTotal;
        }

        private static decimal ComputeInvoiceTaxable(Invoice invoice)
        {
            decimal itemsTaxable = invoice.Items != null && invoice.Items.Count > 0
                ? invoice.Items.Sum(it => ComputeItemTaxable(invoice, it))
                : (invoice.GrossAmount - invoice.DiscountAmount);
            return itemsTaxable + GetInvoiceAdditionalChargesTaxable(invoice);
        }

        private static (decimal Cgst, decimal Sgst, decimal Igst, decimal Cess) GetInvoiceTaxes(Invoice invoice)
        {
            var items = invoice.Items ?? Array.Empty<InvoiceItem>();
            decimal itemsCgst = items.Sum(it => it.CGSTAmount);
            decimal itemsSgst = items.Sum(it => it.SGSTAmount);
            decimal itemsIgst = items.Sum(it => it.IGSTAmount);
            decimal itemsCess = items.Sum(it => it.CessAmount);

            decimal totalCgst = invoice.CGSTAmount > itemsCgst ? invoice.CGSTAmount : itemsCgst;
            decimal totalSgst = invoice.SGSTAmount > itemsSgst ? invoice.SGSTAmount : itemsSgst;
            decimal totalIgst = invoice.IGSTAmount > itemsIgst ? invoice.IGSTAmount : itemsIgst;
            decimal totalCess = invoice.CessAmount > itemsCess ? invoice.CessAmount : itemsCess;

            decimal chargesTaxFromRows = invoice.AdditionalCharges?.Sum(c => c.TaxAmount) ?? 0m;
            decimal headerExtraTax = (totalCgst - itemsCgst) + (totalSgst - itemsSgst) + (totalIgst - itemsIgst);
            if (chargesTaxFromRows > 0m && headerExtraTax == 0m)
            {
                if (itemsIgst > 0m)
                {
                    totalIgst += chargesTaxFromRows;
                }
                else
                {
                    decimal half = Round2(chargesTaxFromRows / 2m);
                    totalCgst += half;
                    totalSgst += chargesTaxFromRows - half;
                }
            }

            return (totalCgst, totalSgst, totalIgst, totalCess);
        }

        private static IEnumerable<(decimal Rate, decimal Taxable, decimal Cgst, decimal Sgst, decimal Igst, decimal Cess)> EnumerateInvoiceTaxLines(Invoice invoice, bool isInterState)
        {
            foreach (var it in invoice.Items ?? Array.Empty<InvoiceItem>())
            {
                yield return (Round2(it.GSTPercent), ComputeItemTaxable(invoice, it), it.CGSTAmount, it.SGSTAmount, it.IGSTAmount, it.CessAmount);
            }

            if (invoice.AdditionalCharges != null)
            {
                foreach (var ch in invoice.AdditionalCharges)
                {
                    if (ch.Amount == 0m && ch.TaxAmount == 0m) continue;
                    if (string.Equals(ch.ChargeType, "TCS", StringComparison.OrdinalIgnoreCase) && ch.GSTPercent <= 0m) continue;

                    decimal cgst = 0m, sgst = 0m, igst = 0m;
                    if (ch.TaxAmount > 0m)
                    {
                        if (isInterState)
                        {
                            igst = ch.TaxAmount;
                        }
                        else
                        {
                            cgst = Round2(ch.TaxAmount / 2m);
                            sgst = ch.TaxAmount - cgst;
                        }
                    }

                    yield return (Round2(ch.GSTPercent), ch.Amount, cgst, sgst, igst, 0m);
                }
            }
        }

        private static decimal Round2(decimal value)
            => Math.Round(value, 2, MidpointRounding.AwayFromZero);

        private static object[] BuildGstRateItems(Invoice invoice, bool isInterState)
            => EnumerateInvoiceTaxLines(invoice, isInterState)
                .GroupBy(x => x.Rate)
                .OrderBy(rg => rg.Key)
                .Select((rg, idx) => (object)new
                {
                    num = (idx + 1) * 100 + (int)Math.Round(rg.Key),
                    itm_det = new
                    {
                        rt = rg.Key,
                        txval = Round2(rg.Sum(x => x.Taxable)),
                        camt = Round2(rg.Sum(x => x.Cgst)),
                        samt = Round2(rg.Sum(x => x.Sgst)),
                        iamt = Round2(rg.Sum(x => x.Igst)),
                        csamt = Round2(rg.Sum(x => x.Cess))
                    }
                })
                .ToArray();

        private static string ExtractStateCode(string? placeOfSupply, string? partyStateCode, string? companyStateCode)
        {
            foreach (var candidate in new[] { placeOfSupply, partyStateCode, companyStateCode })
            {
                if (string.IsNullOrWhiteSpace(candidate)) continue;
                var digits = new string(candidate.Trim().TakeWhile(char.IsDigit).ToArray());
                if (digits.Length >= 2) return digits[..2];
                if (digits.Length == 1) return "0" + digits;
            }
            return "00";
        }

        private static int ParseStateCodeInt(params string?[] candidates)
        {
            foreach (var c in candidates)
            {
                if (string.IsNullOrWhiteSpace(c)) continue;
                var digits = new string(c.Trim().TakeWhile(char.IsDigit).ToArray());
                if (digits.Length >= 2 && int.TryParse(digits[..2], out int sc) && sc > 0)
                    return sc;
                if (digits.Length == 1 && int.TryParse(digits, out int sc1) && sc1 > 0)
                    return sc1;
            }
            return 0;
        }

        private static int ParseDigitsInt(string? raw)
        {
            if (string.IsNullOrWhiteSpace(raw)) return 0;
            var digits = new string(raw.Where(char.IsDigit).ToArray());
            return int.TryParse(digits, out int val) ? val : 0;
        }
    }
}
