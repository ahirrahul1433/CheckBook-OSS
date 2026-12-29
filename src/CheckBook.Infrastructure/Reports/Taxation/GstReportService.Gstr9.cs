using CheckBook.Application.Reports.Taxation.DTOs;
using CheckBook.Domain.Sales;
using CheckBook.Domain.Taxation;
using ClosedXML.Excel;
using Microsoft.EntityFrameworkCore;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading.Tasks;

namespace CheckBook.Infrastructure.Reports.Taxation
{
    public partial class GstReportService
    {
        public async Task<Gstr9SummaryDto> GetGstr9SummaryAsync(
            int companyId,
            DateTime? fromDate = null,
            DateTime? toDate = null)
        {
            var (fromUtc, toUtc, fyName) = await ResolveGstr9DateRangeAsync(companyId, fromDate, toDate);
            var toExclusiveUtc = toUtc.AddDays(1);

            var invoices = await _context.Invoices
                .AsNoTracking()
                .Include(i => i.Party)
                .Include(i => i.AdditionalCharges)
                .Include(i => i.Items!)
                    .ThenInclude(it => it.Product)
                .Where(i => i.CompanyId == companyId &&
                            !i.IsCancelled &&
                            i.InvoiceDate >= fromUtc &&
                            i.InvoiceDate < toExclusiveUtc)
                .ToListAsync();

            decimal b2bTaxable = 0m;
            decimal b2cTaxable = 0m;
            decimal exemptSales = 0m;
            decimal srTaxable = 0m;

            decimal salesCgst = 0m, salesSgst = 0m, salesIgst = 0m;
            decimal srCgst = 0m, srSgst = 0m, srIgst = 0m;
            decimal inCgst = 0m, inSgst = 0m, inIgst = 0m;

            foreach (var inv in invoices)
            {
                var items = inv.Items?.ToList() ?? [];
                var (invCgst, invSgst, invIgst, _) = GetInvoiceTaxes(inv);
                if (inv.InvoiceType == "Sales")
                {
                    if (items.Count > 0)
                    {
                        bool registered = IsRegisteredParty(inv.Party);
                        foreach (var it in items)
                        {
                            decimal tx = ComputeItemTaxable(inv, it);
                            if (it.GSTPercent <= 0m)
                                exemptSales += tx;
                            else if (registered)
                                b2bTaxable += tx;
                            else
                                b2cTaxable += tx;
                        }
                        decimal chargesTx = GetInvoiceAdditionalChargesTaxable(inv);
                        if (chargesTx != 0m)
                        {
                            if (registered) b2bTaxable += chargesTx;
                            else b2cTaxable += chargesTx;
                        }
                        salesCgst += invCgst;
                        salesSgst += invSgst;
                        salesIgst += invIgst;
                    }
                    else
                    {
                        decimal tx = ComputeInvoiceTaxable(inv);
                        decimal tax = invCgst + invSgst + invIgst;
                        if (tax <= 0m) exemptSales += tx;
                        else if (IsRegisteredParty(inv.Party)) b2bTaxable += tx;
                        else b2cTaxable += tx;
                        salesCgst += invCgst;
                        salesSgst += invSgst;
                        salesIgst += invIgst;
                    }
                }
                else if (inv.InvoiceType == "SalesReturn")
                {
                    srTaxable += ComputeInvoiceTaxable(inv);
                    srCgst += invCgst;
                    srSgst += invSgst;
                    srIgst += invIgst;
                }
                else if (inv.InvoiceType == "Purchase" || inv.InvoiceType == "PurchaseReturn")
                {
                    int sign = inv.InvoiceType == "Purchase" ? 1 : -1;
                    var eligible = items.Where(it => it.ItcEligibility == ItcEligibility.Eligible).ToList();
                    decimal chargeCgst = Math.Max(0m, invCgst - items.Sum(it => it.CGSTAmount));
                    decimal chargeSgst = Math.Max(0m, invSgst - items.Sum(it => it.SGSTAmount));
                    decimal chargeIgst = Math.Max(0m, invIgst - items.Sum(it => it.IGSTAmount));

                    inCgst += sign * (items.Count > 0 ? eligible.Sum(it => it.CGSTAmount) + chargeCgst : invCgst);
                    inSgst += sign * (items.Count > 0 ? eligible.Sum(it => it.SGSTAmount) + chargeSgst : invSgst);
                    inIgst += sign * (items.Count > 0 ? eligible.Sum(it => it.IGSTAmount) + chargeIgst : invIgst);
                }
            }

            b2bTaxable = Round2(b2bTaxable);
            b2cTaxable = Round2(b2cTaxable);
            exemptSales = Round2(exemptSales);
            decimal cdNotesNet = -Round2(srTaxable);
            decimal totalOutwardTaxable = Round2(b2bTaxable + b2cTaxable + cdNotesNet + exemptSales);

            decimal outCgst = Round2(salesCgst - srCgst);
            decimal outSgst = Round2(salesSgst - srSgst);
            decimal outIgst = Round2(salesIgst - srIgst);
            decimal totalOutwardTax = Round2(outCgst + outSgst + outIgst);

            inCgst = Round2(inCgst);
            inSgst = Round2(inSgst);
            inIgst = Round2(inIgst);
            decimal totalItc = Round2(inCgst + inSgst + inIgst);

            decimal netCgst = Round2(Math.Max(0m, outCgst - inCgst));
            decimal netSgst = Round2(Math.Max(0m, outSgst - inSgst));
            decimal netIgst = Round2(Math.Max(0m, outIgst - inIgst));
            decimal totalNetCash = Round2(netCgst + netSgst + netIgst);

            // Monthly breakdown across period months
            var monthly = new List<Gstr9MonthlyRowDto>();
            var cursor = new DateTime(fromUtc.Year, fromUtc.Month, 1, 0, 0, 0, DateTimeKind.Utc);
            var endMonth = new DateTime(toUtc.Year, toUtc.Month, 1, 0, 0, 0, DateTimeKind.Utc);
            int guard = 0;
            while (cursor <= endMonth && guard++ < 24)
            {
                int y = cursor.Year;
                int m = cursor.Month;
                var mInvoices = invoices.Where(i => i.InvoiceDate.Year == y && i.InvoiceDate.Month == m).ToList();

                decimal mOutTaxable = 0m, mOutTax = 0m, mItc = 0m;
                foreach (var inv in mInvoices)
                {
                    var items = inv.Items?.ToList() ?? [];
                    decimal tx = ComputeInvoiceTaxable(inv);
                    var (invCgst, invSgst, invIgst, _) = GetInvoiceTaxes(inv);
                    if (inv.InvoiceType == "Sales")
                    {
                        mOutTaxable += tx;
                        mOutTax += invCgst + invSgst + invIgst;
                    }
                    else if (inv.InvoiceType == "SalesReturn")
                    {
                        mOutTaxable -= tx;
                        mOutTax -= invCgst + invSgst + invIgst;
                    }
                    else if (inv.InvoiceType == "Purchase" || inv.InvoiceType == "PurchaseReturn")
                    {
                        int sign = inv.InvoiceType == "Purchase" ? 1 : -1;
                        var el = items.Where(it => it.ItcEligibility == ItcEligibility.Eligible).ToList();
                        decimal chargeTax = Math.Max(0m, (invCgst + invSgst + invIgst) - items.Sum(it => it.CGSTAmount + it.SGSTAmount + it.IGSTAmount));
                        mItc += sign * (items.Count > 0
                            ? el.Sum(it => it.CGSTAmount + it.SGSTAmount + it.IGSTAmount) + chargeTax
                            : (invCgst + invSgst + invIgst));
                    }
                }

                monthly.Add(new Gstr9MonthlyRowDto
                {
                    Year = y,
                    Month = m,
                    MonthLabel = cursor.ToString("MMM yyyy", CultureInfo.InvariantCulture),
                    OutwardTaxable = Round2(mOutTaxable),
                    OutwardTax = Round2(mOutTax),
                    InputItc = Round2(mItc),
                    NetPayable = Round2(Math.Max(0m, mOutTax - mItc))
                });

                cursor = cursor.AddMonths(1);
            }

            // Annual HSN outward summary (Sales)
            var hsnSummary = invoices
                .Where(i => i.InvoiceType == "Sales")
                .SelectMany(inv => (inv.Items ?? Array.Empty<InvoiceItem>()).Select(it => new { Inv = inv, Item = it }))
                .GroupBy(x => new
                {
                    Hsn = string.IsNullOrWhiteSpace(x.Item.Product?.HSNCode) ? "0000" : x.Item.Product!.HSNCode.Trim(),
                    Unit = NormalizeUqc(x.Item.Product?.Unit)
                })
                .OrderBy(g => g.Key.Hsn).ThenBy(g => g.Key.Unit)
                .Select(g =>
                {
                    decimal tx = Round2(g.Sum(x => ComputeItemTaxable(x.Inv, x.Item)));
                    decimal cgst = Round2(g.Sum(x => x.Item.CGSTAmount));
                    decimal sgst = Round2(g.Sum(x => x.Item.SGSTAmount));
                    decimal igst = Round2(g.Sum(x => x.Item.IGSTAmount));
                    string desc = g.Select(x => x.Item.Product?.ProductName).FirstOrDefault(n => !string.IsNullOrWhiteSpace(n)) ?? "Goods";
                    return new Gstr9HsnRowDto
                    {
                        HsnCode = g.Key.Hsn,
                        Description = desc,
                        Unit = g.Key.Unit,
                        TotalQuantity = Round2(g.Sum(x => x.Item.Quantity)),
                        TaxableValue = tx,
                        CgstAmount = cgst,
                        SgstAmount = sgst,
                        IgstAmount = igst,
                        TotalValue = Round2(tx + cgst + sgst + igst)
                    };
                })
                .ToList();

            return new Gstr9SummaryDto
            {
                CompanyId = companyId,
                FromDate = fromUtc,
                ToDate = toUtc,
                FinancialYearName = fyName,
                B2bTaxable = b2bTaxable,
                B2cTaxable = b2cTaxable,
                CreditDebitNotesNet = cdNotesNet,
                ExemptNonGstSales = exemptSales,
                TotalOutwardTaxable = totalOutwardTaxable,
                OutwardCgst = outCgst,
                OutwardSgst = outSgst,
                OutwardIgst = outIgst,
                TotalOutwardTax = totalOutwardTax,
                InputCgst = inCgst,
                InputSgst = inSgst,
                InputIgst = inIgst,
                TotalItcAvailed = totalItc,
                NetCgstPayable = netCgst,
                NetSgstPayable = netSgst,
                NetIgstPayable = netIgst,
                TotalNetCashPayable = totalNetCash,
                MonthlyBreakdown = monthly,
                HsnSummary = hsnSummary
            };
        }

        public async Task<GstExportFileDto> ExportGstr9ExcelAsync(
            int companyId,
            DateTime? fromDate = null,
            DateTime? toDate = null)
        {
            var gstr9 = await GetGstr9SummaryAsync(companyId, fromDate, toDate);
            var company = await _context.Companies.AsNoTracking().FirstOrDefaultAsync(c => c.Id == companyId);

            using var workbook = new XLWorkbook();

            // Sheet 1: GSTR-9 Summary
            var wsSum = workbook.Worksheets.Add("GSTR-9 Summary");
            wsSum.Cell(1, 1).Value = "CheckBook ERP — Annual GSTR-9 Summary";
            wsSum.Cell(1, 1).Style.Font.Bold = true;
            wsSum.Cell(1, 1).Style.Font.FontSize = 13;
            wsSum.Cell(3, 1).Value = "Company";
            wsSum.Cell(3, 2).Value = company?.CompanyName ?? $"Company #{companyId}";
            wsSum.Cell(4, 1).Value = "GSTIN";
            wsSum.Cell(4, 2).Value = NormalizeGstin(company?.GSTNo);
            wsSum.Cell(5, 1).Value = "Period";
            wsSum.Cell(5, 2).Value = $"{gstr9.FromDate:dd-MMM-yyyy} to {gstr9.ToDate:dd-MMM-yyyy}";

            WriteHeaderRow(wsSum, 7, ["GSTR-9 Section", "Particulars", "Amount (INR)"]);
            var rows = new (string Sec, string Label, decimal Amt)[]
            {
                ("Part II", "B2B Outward Taxable Supplies", gstr9.B2bTaxable),
                ("Part II", "B2C Outward Taxable Supplies", gstr9.B2cTaxable),
                ("Part II", "Credit / Debit Notes Net", gstr9.CreditDebitNotesNet),
                ("Part II", "Exempt / Nil / Non-GST Supplies", gstr9.ExemptNonGstSales),
                ("Part II", "Total Outward Taxable Turnover", gstr9.TotalOutwardTaxable),
                ("Part II", "Outward CGST", gstr9.OutwardCgst),
                ("Part II", "Outward SGST", gstr9.OutwardSgst),
                ("Part II", "Outward IGST", gstr9.OutwardIgst),
                ("Part II", "Total Outward Tax", gstr9.TotalOutwardTax),
                ("Part III", "Eligible Input CGST Availed", gstr9.InputCgst),
                ("Part III", "Eligible Input SGST Availed", gstr9.InputSgst),
                ("Part III", "Eligible Input IGST Availed", gstr9.InputIgst),
                ("Part III", "Total Eligible ITC Availed", gstr9.TotalItcAvailed),
                ("Part IV", "Net CGST Payable", gstr9.NetCgstPayable),
                ("Part IV", "Net SGST Payable", gstr9.NetSgstPayable),
                ("Part IV", "Net IGST Payable", gstr9.NetIgstPayable),
                ("Part IV", "Total Net Cash Payable", gstr9.TotalNetCashPayable)
            };
            int r = 8;
            foreach (var row in rows)
            {
                wsSum.Cell(r, 1).Value = row.Sec;
                wsSum.Cell(r, 2).Value = row.Label;
                wsSum.Cell(r, 3).Value = row.Amt;
                if (row.Label.StartsWith("Total", StringComparison.Ordinal))
                    wsSum.Row(r).Style.Font.Bold = true;
                r++;
            }
            wsSum.Range(8, 3, r - 1, 3).Style.NumberFormat.Format = "#,##0.00";
            wsSum.Columns().AdjustToContents();

            // Sheet 2: Monthly Breakdown
            var wsMonth = workbook.Worksheets.Add("Monthly Breakdown");
            WriteHeaderRow(wsMonth, 1, ["Month", "Outward Taxable", "Outward Tax", "Eligible Input ITC", "Net Cash Payable"]);
            int mr = 2;
            foreach (var m in gstr9.MonthlyBreakdown)
            {
                wsMonth.Cell(mr, 1).Value = m.MonthLabel;
                wsMonth.Cell(mr, 2).Value = m.OutwardTaxable;
                wsMonth.Cell(mr, 3).Value = m.OutwardTax;
                wsMonth.Cell(mr, 4).Value = m.InputItc;
                wsMonth.Cell(mr, 5).Value = m.NetPayable;
                mr++;
            }
            if (gstr9.MonthlyBreakdown.Count > 0)
                wsMonth.Range(2, 2, mr - 1, 5).Style.NumberFormat.Format = "#,##0.00";
            wsMonth.Columns().AdjustToContents();

            // Sheet 3: HSN Annual Summary
            var wsHsn = workbook.Worksheets.Add("HSN Annual Summary");
            WriteHeaderRow(wsHsn, 1, ["HSN Code", "Description", "UQC", "Total Qty", "Taxable Value", "CGST", "SGST", "IGST", "Total Value"]);
            int hr = 2;
            foreach (var h in gstr9.HsnSummary)
            {
                wsHsn.Cell(hr, 1).Value = h.HsnCode;
                wsHsn.Cell(hr, 2).Value = h.Description;
                wsHsn.Cell(hr, 3).Value = h.Unit;
                wsHsn.Cell(hr, 4).Value = h.TotalQuantity;
                wsHsn.Cell(hr, 5).Value = h.TaxableValue;
                wsHsn.Cell(hr, 6).Value = h.CgstAmount;
                wsHsn.Cell(hr, 7).Value = h.SgstAmount;
                wsHsn.Cell(hr, 8).Value = h.IgstAmount;
                wsHsn.Cell(hr, 9).Value = h.TotalValue;
                hr++;
            }
            if (gstr9.HsnSummary.Count > 0)
                wsHsn.Range(2, 4, hr - 1, 9).Style.NumberFormat.Format = "#,##0.00";
            wsHsn.Columns().AdjustToContents();

            using var ms = new MemoryStream();
            workbook.SaveAs(ms);
            return new GstExportFileDto
            {
                Content = ms.ToArray(),
                ContentType = "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet",
                FileName = "GSTR9_Annual.xlsx"
            };
        }

        private async Task<(DateTime FromUtc, DateTime ToUtc, string FyName)> ResolveGstr9DateRangeAsync(
            int companyId,
            DateTime? fromDate,
            DateTime? toDate)
        {
            if (fromDate.HasValue && toDate.HasValue)
            {
                var f = DateTime.SpecifyKind(fromDate.Value.Date, DateTimeKind.Utc);
                var t = DateTime.SpecifyKind(toDate.Value.Date, DateTimeKind.Utc);
                if (f > t) (f, t) = (t, f);
                return (f, t, $"{f:yyyy}-{t:yy}");
            }

            var fy = await _context.FinancialYears
                .AsNoTracking()
                .Where(f => f.CompanyId == companyId && f.IsCurrent)
                .FirstOrDefaultAsync()
                ?? await _context.FinancialYears
                    .AsNoTracking()
                    .Where(f => f.CompanyId == companyId && !f.IsClosed)
                    .OrderByDescending(f => f.StartDate)
                    .FirstOrDefaultAsync()
                ?? await _context.FinancialYears
                    .AsNoTracking()
                    .Where(f => f.CompanyId == companyId)
                    .OrderByDescending(f => f.StartDate)
                    .FirstOrDefaultAsync();

            if (fy != null)
            {
                return (
                    DateTime.SpecifyKind(fy.StartDate.Date, DateTimeKind.Utc),
                    DateTime.SpecifyKind(fy.EndDate.Date, DateTimeKind.Utc),
                    fy.YearName
                );
            }

            var now = DateTime.UtcNow.Date;
            int fyStartYear = now.Month >= 4 ? now.Year : now.Year - 1;
            return (
                DateTime.SpecifyKind(new DateTime(fyStartYear, 4, 1), DateTimeKind.Utc),
                DateTime.SpecifyKind(new DateTime(fyStartYear + 1, 3, 31), DateTimeKind.Utc),
                $"{fyStartYear}-{(fyStartYear + 1) % 100:D2}"
            );
        }
    }
}
