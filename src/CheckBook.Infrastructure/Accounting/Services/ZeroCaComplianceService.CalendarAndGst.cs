using CheckBook.Application.Accounting.DTOs;
using CheckBook.Domain.Accounting;
using CheckBook.Domain.Taxation;
using Microsoft.EntityFrameworkCore;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace CheckBook.Infrastructure.Accounting.Services
{
    public partial class ZeroCaComplianceService
    {
        public async Task<TaxCalendarResponseDto> GetTaxCalendarAsync(
            int companyId,
            DateTime? asOfDate = null,
            CancellationToken ct = default)
        {
            var company = await _context.Companies.AsNoTracking()
                .FirstOrDefaultAsync(c => c.Id == companyId, ct)
                ?? throw new KeyNotFoundException($"Company {companyId} not found.");

            var effectiveAsOf = (asOfDate ?? DateTime.UtcNow).Date;
            var regType = company.RegistrationType;

            var prevMonthDate = effectiveAsOf.AddMonths(-1);
            var prevWizard = await GetGstWizardAsync(companyId, prevMonthDate.Year, prevMonthDate.Month, ct);
            var curWizard = await GetGstWizardAsync(companyId, effectiveAsOf.Year, effectiveAsOf.Month, ct);
            decimal estGstPrev = prevWizard.Rule88aSetOff.TotalPmt06CashPayable;
            decimal estGstCur = curWizard.Rule88aSetOff.TotalPmt06CashPayable;

            var fyStartYear = effectiveAsOf.Month >= 4 ? effectiveAsOf.Year : effectiveAsOf.Year - 1;
            var optimizer = await GetIncomeTaxOptimizerAsync(companyId, null, 0m, 0m, ct);
            decimal annualLowestTax = optimizer.LowestTaxPayable;

            var gstPeriods = await _context.GstPeriods.AsNoTracking()
                .Where(g => g.CompanyId == companyId)
                .ToListAsync(ct);

            var items = new List<TaxCalendarItemDto>();

            if (regType == RegistrationType.Regular)
            {
                var gstr1Due = new DateTime(effectiveAsOf.Year, effectiveAsOf.Month, 11, 0, 0, 0, DateTimeKind.Utc);
                bool prevPeriodClosed = gstPeriods.Any(g =>
                    g.Year == prevMonthDate.Year && g.Month == prevMonthDate.Month && g.IsClosed);

                AddCalendarItem(items, effectiveAsOf,
                    id: $"gstr1-{prevMonthDate:yyyy-MM}",
                    title: $"GSTR-1 ({prevMonthDate:MMM yyyy})",
                    category: "GST",
                    frequency: "Monthly",
                    dueDate: gstr1Due,
                    estimatedAmount: 0m,
                    penaltyNote: "₹50/day late fee + 18% p.a. interest",
                    description: "Upload all B2B & B2C sales invoices before the 11th to ensure buyer ITC reflects in GSTR-2B.",
                    alreadySettled: prevPeriodClosed);

                var gstr3bDue = new DateTime(effectiveAsOf.Year, effectiveAsOf.Month, 20, 0, 0, 0, DateTimeKind.Utc);
                AddCalendarItem(items, effectiveAsOf,
                    id: $"gstr3b-{prevMonthDate:yyyy-MM}",
                    title: $"GSTR-3B & PMT-06 ({prevMonthDate:MMM yyyy})",
                    category: "GST",
                    frequency: "Monthly",
                    dueDate: gstr3bDue,
                    estimatedAmount: estGstPrev > 0 ? estGstPrev : estGstCur,
                    penaltyNote: "₹50/day late fee + 18% p.a. interest",
                    description: "Monthly summary return and Rule 88A ITC set-off cash challan payment due by the 20th.",
                    alreadySettled: prevPeriodClosed);

                var nextMonth = effectiveAsOf.AddMonths(1);
                AddCalendarItem(items, effectiveAsOf,
                    id: $"gstr1-{effectiveAsOf:yyyy-MM}",
                    title: $"GSTR-1 ({effectiveAsOf:MMM yyyy})",
                    category: "GST",
                    frequency: "Monthly",
                    dueDate: new DateTime(nextMonth.Year, nextMonth.Month, 11, 0, 0, 0, DateTimeKind.Utc),
                    estimatedAmount: 0m,
                    penaltyNote: "₹50/day late fee + 18% p.a. interest",
                    description: "Next month outward sales statement due on the 11th.");

                AddCalendarItem(items, effectiveAsOf,
                    id: $"gstr3b-{effectiveAsOf:yyyy-MM}",
                    title: $"GSTR-3B ({effectiveAsOf:MMM yyyy})",
                    category: "GST",
                    frequency: "Monthly",
                    dueDate: new DateTime(nextMonth.Year, nextMonth.Month, 20, 0, 0, 0, DateTimeKind.Utc),
                    estimatedAmount: estGstCur,
                    penaltyNote: "₹50/day late fee + 18% p.a. interest",
                    description: "Next month GST return & cash payment due on the 20th.");
            }
            else if (regType == RegistrationType.Composition)
            {
                var nextQuarterDue = ResolveNextCmp08Date(effectiveAsOf);
                AddCalendarItem(items, effectiveAsOf,
                    id: $"cmp08-{nextQuarterDue:yyyy-MM}",
                    title: "CMP-08 Quarterly Return",
                    category: "GST (Composition)",
                    frequency: "Quarterly",
                    dueDate: nextQuarterDue,
                    estimatedAmount: Math.Round(optimizer.TotalTurnover * 0.0025m, 2),
                    penaltyNote: "₹50/day late fee + 18% p.a. interest",
                    description: "Quarterly composition tax statement & payment due by the 18th after quarter end.");
            }

            // TDS Payment (7th of current or next month)
            var tdsDue = new DateTime(effectiveAsOf.Year, effectiveAsOf.Month, 7, 0, 0, 0, DateTimeKind.Utc);
            var tdsNextMonth = effectiveAsOf.AddMonths(1);
            AddCalendarItem(items, effectiveAsOf,
                id: $"tds-{prevMonthDate:yyyy-MM}",
                title: $"TDS Challan Payment ({prevMonthDate:MMM yyyy})",
                category: "TDS",
                frequency: "Monthly",
                dueDate: tdsDue,
                estimatedAmount: 0m,
                penaltyNote: "1.5% per month interest + ₹200/day u/s 234E on late return",
                description: "Deposit deducted TDS u/s 194C/194H/194I/194J by the 7th of next month.");
            if (effectiveAsOf.Day > 7)
            {
                AddCalendarItem(items, effectiveAsOf,
                    id: $"tds-{effectiveAsOf:yyyy-MM}",
                    title: $"TDS Challan Payment ({effectiveAsOf:MMM yyyy})",
                    category: "TDS",
                    frequency: "Monthly",
                    dueDate: new DateTime(tdsNextMonth.Year, tdsNextMonth.Month, 7, 0, 0, 0, DateTimeKind.Utc),
                    estimatedAmount: 0m,
                    penaltyNote: "1.5% per month interest + ₹200/day u/s 234E on late return",
                    description: "Next month TDS deposit deadline on the 7th.");
            }

            // Advance Tax Installments (15 Jun 15%, 15 Sep 45%, 15 Dec 75%, 15 Mar 100%)
            var advInstallments = BuildAdvanceTaxSchedule(fyStartYear, annualLowestTax);
            foreach (var inst in advInstallments)
            {
                AddCalendarItem(items, effectiveAsOf,
                    id: $"advtax-{inst.DueDate:yyyy-MM-dd}",
                    title: $"Advance Tax {inst.Quarter} ({inst.CumulativePercent:0}%)",
                    category: "Income Tax",
                    frequency: "Quarterly",
                    dueDate: inst.DueDate,
                    estimatedAmount: inst.InstallmentAmount,
                    penaltyNote: "1% per month simple interest u/s 234B & 234C (plus ₹50/day late fee + 18% p.a. GST benchmark)",
                    description: $"Cumulative {inst.CumulativePercent:0}% of annual estimated tax due via Challan 280.");
            }

            // Annual ITR (31 Jul)
            var itrDue = new DateTime(fyStartYear + 1, 7, 31, 0, 0, 0, DateTimeKind.Utc);
            AddCalendarItem(items, effectiveAsOf,
                id: $"itr-{fyStartYear}",
                title: $"Annual ITR Filing (FY {fyStartYear}-{(fyStartYear + 1) % 100:00})",
                category: "Income Tax",
                frequency: "Annual",
                dueDate: itrDue,
                estimatedAmount: annualLowestTax,
                penaltyNote: "₹5,000 late fee u/s 234F (₹1,000 if income <= ₹5L) + 1% interest u/s 234A",
                description: "Non-audit Income Tax Return filing deadline (ITR-3 / ITR-4 Sugam) by 31 July.");

            return new TaxCalendarResponseDto
            {
                CompanyId = companyId,
                RegistrationType = regType.ToString(),
                AsOfDate = DateTime.SpecifyKind(effectiveAsOf, DateTimeKind.Utc),
                Items = items.OrderBy(i => i.DueDate).ToList(),
            };
        }

        public async Task<GstWizardResponseDto> GetGstWizardAsync(
            int companyId,
            int year,
            int month,
            CancellationToken ct = default)
        {
            var company = await _context.Companies.AsNoTracking()
                .FirstOrDefaultAsync(c => c.Id == companyId, ct)
                ?? throw new KeyNotFoundException($"Company {companyId} not found.");

            var periodStart = new DateTime(year, month, 1, 0, 0, 0, DateTimeKind.Utc);
            var periodEnd = periodStart.AddMonths(1);

            var invoices = await _context.Invoices
                .AsNoTracking()
                .Include(i => i.Party)
                .Include(i => i.Items!).ThenInclude(it => it.Product)
                .Where(i => i.CompanyId == companyId
                    && !i.IsCancelled
                    && i.InvoiceDate >= periodStart
                    && i.InvoiceDate < periodEnd)
                .ToListAsync(ct);

            var vouchers = await _context.Journals
                .AsNoTracking()
                .Include(j => j.Lines!).ThenInclude(l => l.Account)
                .Where(j => j.CompanyId == companyId
                    && j.Status != JournalStatus.Reversed
                    && j.VoucherDate >= periodStart
                    && j.VoucherDate < periodEnd)
                .ToListAsync(ct);

            var preChecks = RunPreFilingChecks(company.StateCode, invoices);
            var (blockedFlags, blockedPurchaseItemIds) = ScanBlockedItc(invoices, vouchers);

            var sales = invoices.Where(i => i.InvoiceType == "Sales").ToList();
            var salesReturns = invoices.Where(i => i.InvoiceType == "SalesReturn").ToList();
            var purchases = invoices.Where(i => i.InvoiceType == "Purchase").ToList();
            var purchaseReturns = invoices.Where(i => i.InvoiceType == "PurchaseReturn").ToList();

            decimal outIgst = Math.Max(0m, SumInvoiceIgst(sales) - SumInvoiceIgst(salesReturns));
            decimal outCgst = Math.Max(0m, SumInvoiceCgst(sales) - SumInvoiceCgst(salesReturns));
            decimal outSgst = Math.Max(0m, SumInvoiceSgst(sales) - SumInvoiceSgst(salesReturns));

            decimal inIgst = 0m, inCgst = 0m, inSgst = 0m;
            foreach (var p in purchases)
            {
                if (p.Items != null && p.Items.Count > 0)
                {
                    foreach (var it in p.Items)
                    {
                        if (it.ItcEligibility == ItcEligibility.Eligible && !blockedPurchaseItemIds.Contains(it.Id))
                        {
                            inIgst += it.IGSTAmount;
                            inCgst += it.CGSTAmount;
                            inSgst += it.SGSTAmount;
                        }
                    }
                }
                else
                {
                    inIgst += p.IGSTAmount;
                    inCgst += p.CGSTAmount;
                    inSgst += p.SGSTAmount;
                }
            }

            foreach (var pr in purchaseReturns)
            {
                if (pr.Items != null && pr.Items.Count > 0)
                {
                    foreach (var it in pr.Items.Where(x => x.ItcEligibility == ItcEligibility.Eligible))
                    {
                        inIgst -= it.IGSTAmount;
                        inCgst -= it.CGSTAmount;
                        inSgst -= it.SGSTAmount;
                    }
                }
                else
                {
                    inIgst -= pr.IGSTAmount;
                    inCgst -= pr.CGSTAmount;
                    inSgst -= pr.SGSTAmount;
                }
            }

            decimal blockedTotal = Math.Round(blockedFlags.Sum(f => f.FlaggedTaxAmount), 2, MidpointRounding.AwayFromZero);
            var rule88a = ComputeRule88aSetOff(
                Math.Round(outIgst, 2),
                Math.Round(outCgst, 2),
                Math.Round(outSgst, 2),
                Math.Max(0m, Math.Round(inIgst, 2)),
                Math.Max(0m, Math.Round(inCgst, 2)),
                Math.Max(0m, Math.Round(inSgst, 2)),
                blockedTotal);

            return new GstWizardResponseDto
            {
                CompanyId = companyId,
                Year = year,
                Month = month,
                RegistrationType = company.RegistrationType.ToString(),
                PreFilingChecks = preChecks,
                BlockedItcFlags = blockedFlags,
                Rule88aSetOff = rule88a,
            };
        }

        /// <summary>
        /// Pure Indian GST Rule 88A optimal cross-utilization solver:
        /// 1. Input IGST -> Output IGST -> Output CGST -> Output SGST.
        /// 2. Input CGST -> Output CGST -> Output IGST (never SGST).
        /// 3. Input SGST -> Output SGST -> Output IGST (never CGST).
        /// </summary>
        public static Rule88aSetOffSummaryDto ComputeRule88aSetOff(
            decimal outputIgst,
            decimal outputCgst,
            decimal outputSgst,
            decimal inputIgst,
            decimal inputCgst,
            decimal inputSgst,
            decimal blockedItc175Total = 0m)
        {
            decimal remOutIgst = Math.Max(0m, outputIgst);
            decimal remOutCgst = Math.Max(0m, outputCgst);
            decimal remOutSgst = Math.Max(0m, outputSgst);

            decimal remInIgst = Math.Max(0m, inputIgst);
            decimal remInCgst = Math.Max(0m, inputCgst);
            decimal remInSgst = Math.Max(0m, inputSgst);

            // Step 1: Exhaust Input IGST first (IGST -> CGST -> SGST)
            decimal igstOnIgst = Math.Min(remInIgst, remOutIgst);
            remInIgst -= igstOnIgst;
            remOutIgst -= igstOnIgst;

            decimal igstOnCgst = Math.Min(remInIgst, remOutCgst);
            remInIgst -= igstOnCgst;
            remOutCgst -= igstOnCgst;

            decimal igstOnSgst = Math.Min(remInIgst, remOutSgst);
            remInIgst -= igstOnSgst;
            remOutSgst -= igstOnSgst;

            // Step 2: Input CGST -> Output CGST, then remaining Output IGST (NEVER SGST)
            decimal cgstOnCgst = Math.Min(remInCgst, remOutCgst);
            remInCgst -= cgstOnCgst;
            remOutCgst -= cgstOnCgst;

            decimal cgstOnIgst = Math.Min(remInCgst, remOutIgst);
            remInCgst -= cgstOnIgst;
            remOutIgst -= cgstOnIgst;

            // Step 3: Input SGST -> Output SGST, then remaining Output IGST (NEVER CGST)
            decimal sgstOnSgst = Math.Min(remInSgst, remOutSgst);
            remInSgst -= sgstOnSgst;
            remOutSgst -= sgstOnSgst;

            decimal sgstOnIgst = Math.Min(remInSgst, remOutIgst);
            remInSgst -= sgstOnIgst;
            remOutIgst -= sgstOnIgst;

            decimal cashIgst = Math.Round(remOutIgst, 2, MidpointRounding.AwayFromZero);
            decimal cashCgst = Math.Round(remOutCgst, 2, MidpointRounding.AwayFromZero);
            decimal cashSgst = Math.Round(remOutSgst, 2, MidpointRounding.AwayFromZero);
            decimal carryTotal = Math.Round(remInIgst + remInCgst + remInSgst, 2, MidpointRounding.AwayFromZero);

            return new Rule88aSetOffSummaryDto
            {
                OutputIgst = outputIgst,
                OutputCgst = outputCgst,
                OutputSgst = outputSgst,
                InputIgst = inputIgst,
                InputCgst = inputCgst,
                InputSgst = inputSgst,
                BlockedItc17_5Total = blockedItc175Total,
                Pmt06CashIgst = cashIgst,
                Pmt06CashCgst = cashCgst,
                Pmt06CashSgst = cashSgst,
                TotalPmt06CashPayable = cashIgst + cashCgst + cashSgst,
                ClosingItcCarryForward = carryTotal,
                Rows =
                [
                    new Rule88aAllocationRowDto
                    {
                        TaxHead = "IGST",
                        OutwardLiability = outputIgst,
                        PaidByIgst = igstOnIgst,
                        PaidByCgst = cgstOnIgst,
                        PaidBySgst = sgstOnIgst,
                        CashPayablePmt06 = cashIgst,
                        ClosingItcCarryForward = Math.Round(remInIgst, 2),
                    },
                    new Rule88aAllocationRowDto
                    {
                        TaxHead = "CGST",
                        OutwardLiability = outputCgst,
                        PaidByIgst = igstOnCgst,
                        PaidByCgst = cgstOnCgst,
                        PaidBySgst = 0m,
                        CashPayablePmt06 = cashCgst,
                        ClosingItcCarryForward = Math.Round(remInCgst, 2),
                    },
                    new Rule88aAllocationRowDto
                    {
                        TaxHead = "SGST",
                        OutwardLiability = outputSgst,
                        PaidByIgst = igstOnSgst,
                        PaidByCgst = 0m,
                        PaidBySgst = sgstOnSgst,
                        CashPayablePmt06 = cashSgst,
                        ClosingItcCarryForward = Math.Round(remInSgst, 2),
                    },
                ],
            };
        }

        private static List<GstPreFilingCheckDto> RunPreFilingChecks(string companyStateCode, List<Domain.Sales.Invoice> invoices)
        {
            var checks = new List<GstPreFilingCheckDto>();
            var normCoState = (companyStateCode ?? string.Empty).Trim();

            var badGstin = invoices
                .Where(i => i.Party != null && !string.IsNullOrWhiteSpace(i.Party.GSTIN) && i.Party.GSTIN.Trim().Length != 15)
                .Select(i => $"{i.InvoiceNo} ({i.Party!.PartyName}: '{i.Party.GSTIN}')")
                .Distinct()
                .ToList();
            checks.Add(new GstPreFilingCheckDto
            {
                CheckType = "InvalidGSTIN",
                Severity = badGstin.Count > 0 ? "Error" : "Pass",
                Title = "Party GSTIN Format Check",
                Message = badGstin.Count > 0
                    ? $"{badGstin.Count} invoice(s) have party GSTINs not equal to 15 characters."
                    : "All registered party GSTINs match the 15-character format.",
                AffectedCount = badGstin.Count,
                References = badGstin,
            });

            var stateMismatches = new List<string>();
            foreach (var inv in invoices.Where(i => i.TaxAmount > 0 && i.Party != null))
            {
                var pState = (inv.Party!.StateCode ?? string.Empty).Trim();
                if (string.IsNullOrEmpty(normCoState) || string.IsNullOrEmpty(pState)) continue;
                bool sameState = string.Equals(normCoState, pState, StringComparison.OrdinalIgnoreCase);
                if ((sameState && inv.IGSTAmount > 0.01m) || (!sameState && (inv.CGSTAmount > 0.01m || inv.SGSTAmount > 0.01m)))
                {
                    stateMismatches.Add($"{inv.InvoiceNo} (Company {normCoState} vs Party {pState})");
                }
            }
            checks.Add(new GstPreFilingCheckDto
            {
                CheckType = "StateCodeMismatch",
                Severity = stateMismatches.Count > 0 ? "Error" : "Pass",
                Title = "Intra-State vs Inter-State Tax Split",
                Message = stateMismatches.Count > 0
                    ? $"{stateMismatches.Count} invoice(s) have CGST/SGST vs IGST mismatch against state codes."
                    : "CGST/SGST and IGST splits match place-of-supply state codes.",
                AffectedCount = stateMismatches.Count,
                References = stateMismatches,
            });

            var missingHsn = invoices
                .SelectMany(i => (i.Items ?? []).Where(it => it.Product != null && string.IsNullOrWhiteSpace(it.Product.HSNCode))
                    .Select(it => $"{i.InvoiceNo}: {it.Product!.ProductName}"))
                .Distinct()
                .ToList();
            checks.Add(new GstPreFilingCheckDto
            {
                CheckType = "MissingHSN",
                Severity = missingHsn.Count > 0 ? "Warning" : "Pass",
                Title = "HSN / SAC Code Completeness",
                Message = missingHsn.Count > 0
                    ? $"{missingHsn.Count} invoice line(s) are missing product HSN codes."
                    : "All billed products carry valid HSN codes.",
                AffectedCount = missingHsn.Count,
                References = missingHsn,
            });

            var dupNos = invoices
                .GroupBy(i => (i.InvoiceType, No: i.InvoiceNo.Trim().ToUpperInvariant()))
                .Where(g => g.Count() > 1)
                .Select(g => $"{g.Key.InvoiceType} {g.Key.No} (x{g.Count()})")
                .ToList();
            checks.Add(new GstPreFilingCheckDto
            {
                CheckType = "DuplicateInvoiceNo",
                Severity = dupNos.Count > 0 ? "Error" : "Pass",
                Title = "Duplicate Invoice Number Guard",
                Message = dupNos.Count > 0
                    ? $"{dupNos.Count} duplicate invoice number group(s) detected in this period."
                    : "No duplicate invoice numbers found in this period.",
                AffectedCount = dupNos.Count,
                References = dupNos,
            });

            return checks;
        }

        private static (List<GstBlockedItcFlagDto> Flags, HashSet<int> BlockedPurchaseItemIds) ScanBlockedItc(
            List<Domain.Sales.Invoice> invoices,
            List<Journal> journals)
        {
            var flags = new List<GstBlockedItcFlagDto>();
            var blockedItemIds = new HashSet<int>();

            foreach (var p in invoices.Where(i => i.InvoiceType == "Purchase"))
            {
                foreach (var it in p.Items ?? [])
                {
                    var text = $"{p.Remarks} {it.Product?.ProductName} {it.Product?.Category}".ToLowerInvariant();
                    var kw = BlockedItcKeywords.FirstOrDefault(k => text.Contains(k, StringComparison.OrdinalIgnoreCase));
                    if (kw != null)
                    {
                        decimal tax = Math.Round(it.CGSTAmount + it.SGSTAmount + it.IGSTAmount, 2);
                        blockedItemIds.Add(it.Id);
                        flags.Add(new GstBlockedItcFlagDto
                        {
                            SourceType = "PurchaseInvoice",
                            SourceId = p.Id,
                            DocumentNo = p.InvoiceNo,
                            DocumentDate = p.InvoiceDate,
                            Description = $"{it.Product?.ProductName ?? "Purchase Item"} ({p.Party?.PartyName ?? ""})".Trim(),
                            MatchedKeyword = kw,
                            FlaggedTaxAmount = tax,
                        });
                    }
                }
            }

            foreach (var j in journals.Where(v => v.VoucherType == "Payment" || v.VoucherType == "Journal"))
            {
                var expenseNames = string.Join(" ", (j.Lines ?? [])
                    .Where(l => l.Debit > 0)
                    .Select(l => l.Account?.AccountName ?? string.Empty));
                var text = $"{j.Narration} {expenseNames}".ToLowerInvariant();
                var kw = BlockedItcKeywords.FirstOrDefault(k => text.Contains(k, StringComparison.OrdinalIgnoreCase));
                if (kw != null)
                {
                    var amt = (j.Lines ?? []).Sum(l => l.Debit);
                    flags.Add(new GstBlockedItcFlagDto
                    {
                        SourceType = "ExpenseVoucher",
                        SourceId = j.Id,
                        DocumentNo = j.VoucherNo,
                        DocumentDate = j.VoucherDate,
                        Description = string.IsNullOrWhiteSpace(j.Narration) ? expenseNames.Trim() : j.Narration,
                        MatchedKeyword = kw,
                        FlaggedTaxAmount = 0m,
                    });
                }
            }

            return (flags, blockedItemIds);
        }

        private static decimal SumInvoiceIgst(IEnumerable<Domain.Sales.Invoice> list)
            => list.Sum(i => (i.Items != null && i.Items.Count > 0) ? i.Items.Sum(it => it.IGSTAmount) : i.IGSTAmount);

        private static decimal SumInvoiceCgst(IEnumerable<Domain.Sales.Invoice> list)
            => list.Sum(i => (i.Items != null && i.Items.Count > 0) ? i.Items.Sum(it => it.CGSTAmount) : i.CGSTAmount);

        private static decimal SumInvoiceSgst(IEnumerable<Domain.Sales.Invoice> list)
            => list.Sum(i => (i.Items != null && i.Items.Count > 0) ? i.Items.Sum(it => it.SGSTAmount) : i.SGSTAmount);

        private static void AddCalendarItem(
            List<TaxCalendarItemDto> items,
            DateTime asOfDate,
            string id,
            string title,
            string category,
            string frequency,
            DateTime dueDate,
            decimal estimatedAmount,
            string penaltyNote,
            string description,
            bool alreadySettled = false)
        {
            if (alreadySettled) return;
            int daysRemaining = (dueDate.Date - asOfDate.Date).Days;
            string status = daysRemaining < 0 ? "Overdue" : (daysRemaining <= 7 ? "DueSoon" : "Upcoming");

            items.Add(new TaxCalendarItemDto
            {
                Id = id,
                Title = title,
                Category = category,
                Frequency = frequency,
                DueDate = dueDate,
                DaysRemaining = daysRemaining,
                Status = status,
                EstimatedAmount = Math.Round(estimatedAmount, 2),
                PenaltyNote = penaltyNote,
                Description = description,
            });
        }

        private static DateTime ResolveNextCmp08Date(DateTime asOfDate)
        {
            var candidates = new[]
            {
                new DateTime(asOfDate.Year, 1, 18, 0, 0, 0, DateTimeKind.Utc),
                new DateTime(asOfDate.Year, 4, 18, 0, 0, 0, DateTimeKind.Utc),
                new DateTime(asOfDate.Year, 7, 18, 0, 0, 0, DateTimeKind.Utc),
                new DateTime(asOfDate.Year, 10, 18, 0, 0, 0, DateTimeKind.Utc),
                new DateTime(asOfDate.Year + 1, 1, 18, 0, 0, 0, DateTimeKind.Utc),
            };
            return candidates.First(d => d.Date >= asOfDate.Date.AddDays(-15));
        }
    }
}
