using CheckBook.Application.Reports.Taxation.DTOs;
using CheckBook.Domain.Sales;
using ClosedXML.Excel;
using Microsoft.EntityFrameworkCore;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading.Tasks;

namespace CheckBook.Infrastructure.Reports.Taxation
{
    public partial class GstReportService
    {
        public async Task<GstExportFileDto> ExportGstr1JsonAsync(int companyId, int year, int month)
        {
            ValidatePeriod(year, month);
            var (company, invoices, origInvNoMap) = await LoadPeriodGstDataAsync(companyId, year, month);
            var sales = invoices.Where(i => i.InvoiceType == "Sales").OrderBy(i => i.InvoiceDate).ThenBy(i => i.InvoiceNo).ToList();
            var salesReturns = invoices.Where(i => i.InvoiceType == "SalesReturn").OrderBy(i => i.InvoiceDate).ThenBy(i => i.InvoiceNo).ToList();

            string companyGstin = NormalizeGstin(company?.GSTNo);
            string companyPos = ExtractStateCode(null, null, company?.StateCode);
            decimal grossTurnover = Round2(sales.Sum(i => i.NetAmount));

            var b2b = sales
                .Where(i => IsRegisteredParty(i.Party))
                .GroupBy(i => NormalizeGstin(i.Party!.GSTIN))
                .Select(g => new
                {
                    ctin = g.Key,
                    inv = g.Select(inv =>
                    {
                        var pos = ExtractStateCode(inv.PlaceOfSupply, inv.Party?.StateCode, company?.StateCode);
                        bool isInter = inv.IGSTAmount > 0m || pos != companyPos;
                        return new
                        {
                            inum = inv.InvoiceNo,
                            idt = inv.InvoiceDate.ToString("dd-MM-yyyy"),
                            val = Round2(inv.NetAmount),
                            pos,
                            rchrg = "N",
                            inv_typ = "R",
                            itms = BuildGstRateItems(inv, isInter)
                        };
                    }).ToList()
                })
                .ToList();

            var b2cs = sales
                .Where(i => !IsRegisteredParty(i.Party))
                .SelectMany(inv =>
                {
                    var pos = ExtractStateCode(inv.PlaceOfSupply, inv.Party?.StateCode, company?.StateCode);
                    bool isInter = inv.IGSTAmount > 0m || pos != companyPos;
                    return EnumerateInvoiceTaxLines(inv, isInter).Select(tl => new
                    {
                        Pos = pos,
                        tl.Rate,
                        tl.Taxable,
                        tl.Cgst,
                        tl.Sgst,
                        tl.Igst,
                        tl.Cess
                    });
                })
                .GroupBy(x => new { x.Pos, x.Rate })
                .OrderBy(g => g.Key.Pos).ThenBy(g => g.Key.Rate)
                .Select(g =>
                {
                    decimal igst = Round2(g.Sum(x => x.Igst));
                    string supplyType = igst > 0m || g.Key.Pos != companyPos ? "INTER" : "INTRA";
                    return new
                    {
                        sply_ty = supplyType,
                        typ = "OE",
                        pos = g.Key.Pos,
                        rt = g.Key.Rate,
                        txval = Round2(g.Sum(x => x.Taxable)),
                        camt = Round2(g.Sum(x => x.Cgst)),
                        samt = Round2(g.Sum(x => x.Sgst)),
                        iamt = igst,
                        csamt = Round2(g.Sum(x => x.Cess))
                    };
                })
                .ToList();

            var cdnr = salesReturns
                .Where(i => IsRegisteredParty(i.Party))
                .GroupBy(i => NormalizeGstin(i.Party!.GSTIN))
                .Select(g => new
                {
                    ctin = g.Key,
                    nt = g.Select(note =>
                    {
                        string origNo = note.OriginalInvoiceId.HasValue && origInvNoMap.TryGetValue(note.OriginalInvoiceId.Value, out var oNo) ? oNo : string.Empty;
                        var pos = ExtractStateCode(note.PlaceOfSupply, note.Party?.StateCode, company?.StateCode);
                        bool isInter = note.IGSTAmount > 0m || pos != companyPos;
                        return new
                        {
                            ntty = "C",
                            nt_num = note.InvoiceNo,
                            nt_dt = note.InvoiceDate.ToString("dd-MM-yyyy"),
                            p_gst = "N",
                            inum = origNo,
                            rsn = note.NoteReason ?? string.Empty,
                            val = Round2(note.NetAmount),
                            pos,
                            rchrg = "N",
                            inv_typ = "R",
                            itms = BuildGstRateItems(note, isInter)
                        };
                    }).ToList()
                })
                .ToList();

            var hsnData = sales
                .SelectMany(inv => (inv.Items ?? Array.Empty<InvoiceItem>()).Select(it => new { Inv = inv, Item = it }))
                .GroupBy(x => new
                {
                    Hsn = string.IsNullOrWhiteSpace(x.Item.Product?.HSNCode) ? "0000" : x.Item.Product!.HSNCode.Trim(),
                    Uqc = NormalizeUqc(x.Item.Product?.Unit)
                })
                .OrderBy(g => g.Key.Hsn).ThenBy(g => g.Key.Uqc)
                .Select((g, idx) =>
                {
                    decimal txval = Round2(g.Sum(x => ComputeItemTaxable(x.Inv, x.Item)));
                    decimal camt = Round2(g.Sum(x => x.Item.CGSTAmount));
                    decimal samt = Round2(g.Sum(x => x.Item.SGSTAmount));
                    decimal iamt = Round2(g.Sum(x => x.Item.IGSTAmount));
                    decimal csamt = Round2(g.Sum(x => x.Item.CessAmount));
                    string desc = g.Select(x => x.Item.Product?.ProductName).FirstOrDefault(n => !string.IsNullOrWhiteSpace(n)) ?? "Goods";
                    return new
                    {
                        num = idx + 1,
                        hsn_sc = g.Key.Hsn,
                        desc,
                        uqc = g.Key.Uqc,
                        qty = Round2(g.Sum(x => x.Item.Quantity)),
                        val = Round2(txval + camt + samt + iamt + csamt),
                        txval,
                        camt,
                        samt,
                        iamt,
                        csamt
                    };
                })
                .ToList();

            var payload = new
            {
                gstin = companyGstin,
                fp = $"{month:D2}{year}",
                gt = grossTurnover,
                cur_gt = grossTurnover,
                b2b,
                b2cs,
                cdnr,
                hsn = new { data = hsnData }
            };

            var json = JsonSerializer.Serialize(payload, new JsonSerializerOptions { WriteIndented = true });
            string fileGstin = string.IsNullOrWhiteSpace(companyGstin) ? "UNREGISTERED" : companyGstin;

            return new GstExportFileDto
            {
                Content = Encoding.UTF8.GetBytes(json),
                ContentType = "application/json",
                FileName = $"GSTR1_{fileGstin}_{month:D2}{year}.json"
            };
        }

        public async Task<GstExportFileDto> ExportGstExcelAsync(int companyId, int year, int month)
        {
            ValidatePeriod(year, month);
            var (company, invoices, origInvNoMap) = await LoadPeriodGstDataAsync(companyId, year, month);
            var gstr1 = await GetGstr1SummaryAsync(companyId, year, month);
            var gstr3b = await GetGstr3bSummaryAsync(companyId, year, month);

            var sales = invoices.Where(i => i.InvoiceType == "Sales").OrderBy(i => i.InvoiceDate).ThenBy(i => i.InvoiceNo).ToList();
            var returns = invoices.Where(i => i.InvoiceType == "SalesReturn" || i.InvoiceType == "PurchaseReturn").OrderBy(i => i.InvoiceDate).ThenBy(i => i.InvoiceNo).ToList();

            using var workbook = new XLWorkbook();

            // 1. Summary Sheet
            var wsSummary = workbook.Worksheets.Add("Summary");
            wsSummary.Cell(1, 1).Value = "CheckBook ERP — GST Return Summary";
            wsSummary.Cell(1, 1).Style.Font.Bold = true;
            wsSummary.Cell(1, 1).Style.Font.FontSize = 13;

            wsSummary.Cell(3, 1).Value = "Company Name";
            wsSummary.Cell(3, 2).Value = company?.CompanyName ?? $"Company #{companyId}";
            wsSummary.Cell(4, 1).Value = "GSTIN";
            wsSummary.Cell(4, 2).Value = NormalizeGstin(company?.GSTNo);
            wsSummary.Cell(5, 1).Value = "Period";
            wsSummary.Cell(5, 2).Value = $"{month:D2}/{year}";

            WriteHeaderRow(wsSummary, 7, new[] { "Particulars", "Total Taxable", "CGST", "SGST", "IGST", "Grand Total" });
            decimal g1Grand = gstr1.TotalTaxableValue + gstr1.TotalCGST + gstr1.TotalSGST + gstr1.TotalIGST;
            wsSummary.Cell(8, 1).Value = $"GSTR-1 Outward Sales ({gstr1.InvoiceCount} invoices)";
            wsSummary.Cell(8, 2).Value = Round2(gstr1.TotalTaxableValue);
            wsSummary.Cell(8, 3).Value = Round2(gstr1.TotalCGST);
            wsSummary.Cell(8, 4).Value = Round2(gstr1.TotalSGST);
            wsSummary.Cell(8, 5).Value = Round2(gstr1.TotalIGST);
            wsSummary.Cell(8, 6).Value = Round2(g1Grand);

            decimal g3OutGrand = gstr3b.OutwardTaxableValue + gstr3b.OutwardCGST + gstr3b.OutwardSGST + gstr3b.OutwardIGST;
            wsSummary.Cell(9, 1).Value = "GSTR-3B Net Outward (After Sales Returns)";
            wsSummary.Cell(9, 2).Value = Round2(gstr3b.OutwardTaxableValue);
            wsSummary.Cell(9, 3).Value = Round2(gstr3b.OutwardCGST);
            wsSummary.Cell(9, 4).Value = Round2(gstr3b.OutwardSGST);
            wsSummary.Cell(9, 5).Value = Round2(gstr3b.OutwardIGST);
            wsSummary.Cell(9, 6).Value = Round2(g3OutGrand);

            wsSummary.Range(8, 2, 9, 6).Style.NumberFormat.Format = "#,##0.00";
            wsSummary.Columns().AdjustToContents();

            string companyPos = ExtractStateCode(null, null, company?.StateCode);

            // 2. B2B Sheet
            var wsB2b = workbook.Worksheets.Add("B2B");
            WriteHeaderRow(wsB2b, 1, new[] { "Customer Name", "GSTIN", "Invoice No", "Date", "Place of Supply", "Taxable Value", "GST %", "CGST", "SGST", "IGST", "Invoice Total" });
            int r = 2;
            foreach (var inv in sales.Where(i => IsRegisteredParty(i.Party)))
            {
                var pos = ExtractStateCode(inv.PlaceOfSupply, inv.Party?.StateCode, company?.StateCode);
                bool isInter = inv.IGSTAmount > 0m || pos != companyPos;
                var rateGroups = EnumerateInvoiceTaxLines(inv, isInter).GroupBy(tl => tl.Rate).OrderBy(g => g.Key);
                foreach (var rg in rateGroups)
                {
                    decimal taxable = Round2(rg.Sum(x => x.Taxable));
                    decimal cgst = Round2(rg.Sum(x => x.Cgst));
                    decimal sgst = Round2(rg.Sum(x => x.Sgst));
                    decimal igst = Round2(rg.Sum(x => x.Igst));
                    decimal cess = Round2(rg.Sum(x => x.Cess));
                    wsB2b.Cell(r, 1).Value = inv.Party?.PartyName ?? "";
                    wsB2b.Cell(r, 2).Value = NormalizeGstin(inv.Party?.GSTIN);
                    wsB2b.Cell(r, 3).Value = inv.InvoiceNo;
                    wsB2b.Cell(r, 4).Value = inv.InvoiceDate.ToString("dd-MM-yyyy");
                    wsB2b.Cell(r, 5).Value = pos;
                    wsB2b.Cell(r, 6).Value = taxable;
                    wsB2b.Cell(r, 7).Value = rg.Key;
                    wsB2b.Cell(r, 8).Value = cgst;
                    wsB2b.Cell(r, 9).Value = sgst;
                    wsB2b.Cell(r, 10).Value = igst;
                    wsB2b.Cell(r, 11).Value = Round2(taxable + cgst + sgst + igst + cess);
                    r++;
                }
            }
            if (r > 2) wsB2b.Range(2, 6, r - 1, 11).Style.NumberFormat.Format = "#,##0.00";
            wsB2b.Columns().AdjustToContents();

            // 3. B2C Sheet
            var wsB2c = workbook.Worksheets.Add("B2C");
            WriteHeaderRow(wsB2c, 1, new[] { "State/POS", "GST %", "Taxable Value", "CGST", "SGST", "IGST", "Total" });
            r = 2;
            var b2cRows = sales
                .Where(i => !IsRegisteredParty(i.Party))
                .SelectMany(inv =>
                {
                    var pos = ExtractStateCode(inv.PlaceOfSupply, inv.Party?.StateCode, company?.StateCode);
                    bool isInter = inv.IGSTAmount > 0m || pos != companyPos;
                    return EnumerateInvoiceTaxLines(inv, isInter).Select(tl => new
                    {
                        Pos = pos,
                        tl.Rate,
                        tl.Taxable,
                        tl.Cgst,
                        tl.Sgst,
                        tl.Igst,
                        tl.Cess
                    });
                })
                .GroupBy(x => new { x.Pos, x.Rate })
                .OrderBy(g => g.Key.Pos).ThenBy(g => g.Key.Rate);

            foreach (var g in b2cRows)
            {
                decimal taxable = Round2(g.Sum(x => x.Taxable));
                decimal cgst = Round2(g.Sum(x => x.Cgst));
                decimal sgst = Round2(g.Sum(x => x.Sgst));
                decimal igst = Round2(g.Sum(x => x.Igst));
                decimal cess = Round2(g.Sum(x => x.Cess));
                wsB2c.Cell(r, 1).Value = g.Key.Pos;
                wsB2c.Cell(r, 2).Value = g.Key.Rate;
                wsB2c.Cell(r, 3).Value = taxable;
                wsB2c.Cell(r, 4).Value = cgst;
                wsB2c.Cell(r, 5).Value = sgst;
                wsB2c.Cell(r, 6).Value = igst;
                wsB2c.Cell(r, 7).Value = Round2(taxable + cgst + sgst + igst + cess);
                r++;
            }
            if (r > 2) wsB2c.Range(2, 2, r - 1, 7).Style.NumberFormat.Format = "#,##0.00";
            wsB2c.Columns().AdjustToContents();

            // 4. CDNR Sheet
            var wsCdnr = workbook.Worksheets.Add("CDNR");
            WriteHeaderRow(wsCdnr, 1, new[] { "Party", "GSTIN", "Note No", "Date", "Type", "Original Invoice", "Taxable Value", "CGST", "SGST", "IGST", "Total" });
            r = 2;
            foreach (var note in returns)
            {
                decimal taxable = Round2(ComputeInvoiceTaxable(note));
                var (nCgst, nSgst, nIgst, nCess) = GetInvoiceTaxes(note);
                decimal cgst = Round2(nCgst);
                decimal sgst = Round2(nSgst);
                decimal igst = Round2(nIgst);
                decimal cess = Round2(nCess);
                string origNo = note.OriginalInvoiceId.HasValue && origInvNoMap.TryGetValue(note.OriginalInvoiceId.Value, out var oNo) ? oNo : "";

                wsCdnr.Cell(r, 1).Value = note.Party?.PartyName ?? "";
                wsCdnr.Cell(r, 2).Value = NormalizeGstin(note.Party?.GSTIN);
                wsCdnr.Cell(r, 3).Value = note.InvoiceNo;
                wsCdnr.Cell(r, 4).Value = note.InvoiceDate.ToString("dd-MM-yyyy");
                wsCdnr.Cell(r, 5).Value = note.InvoiceType == "SalesReturn" ? "Credit Note" : "Debit Note";
                wsCdnr.Cell(r, 6).Value = origNo;
                wsCdnr.Cell(r, 7).Value = taxable;
                wsCdnr.Cell(r, 8).Value = cgst;
                wsCdnr.Cell(r, 9).Value = sgst;
                wsCdnr.Cell(r, 10).Value = igst;
                wsCdnr.Cell(r, 11).Value = Round2(taxable + cgst + sgst + igst + cess);
                r++;
            }
            if (r > 2) wsCdnr.Range(2, 7, r - 1, 11).Style.NumberFormat.Format = "#,##0.00";
            wsCdnr.Columns().AdjustToContents();

            // 5. HSN Summary Sheet
            var wsHsn = workbook.Worksheets.Add("HSN Summary");
            WriteHeaderRow(wsHsn, 1, new[] { "HSN Code", "Description", "UQC", "Total Qty", "Total Value", "Taxable Value", "CGST", "SGST", "IGST" });
            r = 2;
            var hsnGroups = sales
                .SelectMany(inv => (inv.Items ?? Array.Empty<InvoiceItem>()).Select(it => new { Inv = inv, Item = it }))
                .GroupBy(x => new
                {
                    Hsn = string.IsNullOrWhiteSpace(x.Item.Product?.HSNCode) ? "0000" : x.Item.Product!.HSNCode.Trim(),
                    Uqc = NormalizeUqc(x.Item.Product?.Unit)
                })
                .OrderBy(g => g.Key.Hsn).ThenBy(g => g.Key.Uqc);

            foreach (var g in hsnGroups)
            {
                decimal txval = Round2(g.Sum(x => ComputeItemTaxable(x.Inv, x.Item)));
                decimal cgst = Round2(g.Sum(x => x.Item.CGSTAmount));
                decimal sgst = Round2(g.Sum(x => x.Item.SGSTAmount));
                decimal igst = Round2(g.Sum(x => x.Item.IGSTAmount));
                decimal cess = Round2(g.Sum(x => x.Item.CessAmount));
                string desc = g.Select(x => x.Item.Product?.ProductName).FirstOrDefault(n => !string.IsNullOrWhiteSpace(n)) ?? "Goods";

                wsHsn.Cell(r, 1).Value = g.Key.Hsn;
                wsHsn.Cell(r, 2).Value = desc;
                wsHsn.Cell(r, 3).Value = g.Key.Uqc;
                wsHsn.Cell(r, 4).Value = Round2(g.Sum(x => x.Item.Quantity));
                wsHsn.Cell(r, 5).Value = Round2(txval + cgst + sgst + igst + cess);
                wsHsn.Cell(r, 6).Value = txval;
                wsHsn.Cell(r, 7).Value = cgst;
                wsHsn.Cell(r, 8).Value = sgst;
                wsHsn.Cell(r, 9).Value = igst;
                r++;
            }
            if (r > 2) wsHsn.Range(2, 4, r - 1, 9).Style.NumberFormat.Format = "#,##0.00";
            wsHsn.Columns().AdjustToContents();

            // 6. GSTR-3B Sheet
            var ws3b = workbook.Worksheets.Add("GSTR-3B");
            WriteHeaderRow(ws3b, 1, new[] { "Section", "Description", "Taxable Value", "CGST", "SGST", "IGST" });
            var rows3b = new[]
            {
                ("3.1(a)", "Outward Taxable Supplies (Net of Sales Returns)", gstr3b.OutwardTaxableValue, gstr3b.OutwardCGST, gstr3b.OutwardSGST, gstr3b.OutwardIGST),
                ("3.1(d)", "Inward Supplies (Liable to Reverse Charge)", gstr3b.InwardRcmTaxableValue, gstr3b.InwardRcmCGST, gstr3b.InwardRcmSGST, gstr3b.InwardRcmIGST),
                ("4(A)(3)", "Eligible ITC from Reverse Charge (RCM)", 0m, gstr3b.EligibleRcmItcCGST, gstr3b.EligibleRcmItcSGST, gstr3b.EligibleRcmItcIGST),
                ("4(A)(5)", "All Other Eligible ITC Available", 0m, gstr3b.EligibleItcCGST, gstr3b.EligibleItcSGST, gstr3b.EligibleItcIGST),
                ("4(D)", "Ineligible ITC", 0m, gstr3b.IneligibleItcCGST, gstr3b.IneligibleItcSGST, gstr3b.IneligibleItcIGST),
                ("6.1", "Net Tax Liability (Outward - Eligible ITC)", 0m, gstr3b.OutwardCGST - gstr3b.EligibleItcCGST, gstr3b.OutwardSGST - gstr3b.EligibleItcSGST, gstr3b.OutwardIGST - gstr3b.EligibleItcIGST),
            };
            r = 2;
            foreach (var row in rows3b)
            {
                ws3b.Cell(r, 1).Value = row.Item1;
                ws3b.Cell(r, 2).Value = row.Item2;
                ws3b.Cell(r, 3).Value = Round2(row.Item3);
                ws3b.Cell(r, 4).Value = Round2(row.Item4);
                ws3b.Cell(r, 5).Value = Round2(row.Item5);
                ws3b.Cell(r, 6).Value = Round2(row.Item6);
                r++;
            }
            ws3b.Range(2, 3, r - 1, 6).Style.NumberFormat.Format = "#,##0.00";
            ws3b.Columns().AdjustToContents();

            using var stream = new MemoryStream();
            workbook.SaveAs(stream);

            return new GstExportFileDto
            {
                Content = stream.ToArray(),
                ContentType = "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet",
                FileName = $"GST_Return_{month:D2}_{year}.xlsx"
            };
        }

        public async Task<GstExportFileDto> ExportEWayBillJsonAsync(int companyId, int invoiceId)
        {
            var invoice = await _context.Invoices
                .AsNoTracking()
                .Include(i => i.Company)
                .Include(i => i.Party)
                .Include(i => i.AdditionalCharges)
                .Include(i => i.Items!)
                    .ThenInclude(it => it.Product)
                .FirstOrDefaultAsync(i => i.Id == invoiceId && i.CompanyId == companyId && !i.IsCancelled && i.InvoiceType == "Sales");

            if (invoice == null)
                throw new KeyNotFoundException($"Sales invoice #{invoiceId} not found for company #{companyId}.");

            var company = invoice.Company;
            var party = invoice.Party;

            var items = (invoice.Items ?? Array.Empty<InvoiceItem>()).ToList();
            decimal totalTaxable = Round2(ComputeInvoiceTaxable(invoice));
            var (rawCgst, rawSgst, rawIgst, rawCess) = GetInvoiceTaxes(invoice);
            decimal cgst = Round2(rawCgst);
            decimal sgst = Round2(rawSgst);
            decimal igst = Round2(rawIgst);
            decimal cess = Round2(rawCess);

            int fromStateCode = ParseStateCodeInt(company?.StateCode, company?.GSTNo);
            int toStateCode = ParseStateCodeInt(party?.StateCode, party?.GSTIN, invoice.PlaceOfSupply, company?.StateCode);

            var itemList = items.Select((it, idx) =>
            {
                bool isIgst = it.IGSTAmount > 0m || (igst > 0m && cgst == 0m && sgst == 0m);
                return new
                {
                    itemNo = idx + 1,
                    productName = it.Product?.ProductName ?? "Goods",
                    productDesc = it.Product?.ProductName ?? "Goods",
                    hsnCode = ParseDigitsInt(it.Product?.HSNCode),
                    quantity = Round2(it.Quantity),
                    qtyUnit = NormalizeUqc(it.Product?.Unit),
                    taxableAmount = Round2(ComputeItemTaxable(invoice, it)),
                    sgstRate = isIgst ? 0m : Round2(it.GSTPercent / 2m),
                    cgstRate = isIgst ? 0m : Round2(it.GSTPercent / 2m),
                    igstRate = isIgst ? Round2(it.GSTPercent) : 0m,
                    cessRate = Round2(it.CessPercent)
                };
            }).ToList();

            var bill = new
            {
                supplyType = "O",
                subSupplyType = 1,
                docType = "INV",
                docNo = invoice.InvoiceNo,
                docDate = invoice.InvoiceDate.ToString("dd/MM/yyyy", CultureInfo.InvariantCulture),
                fromGstin = NormalizeGstin(company?.GSTNo),
                fromTrdName = company?.CompanyName ?? string.Empty,
                fromAddr1 = company?.Address ?? string.Empty,
                fromPlace = company?.City ?? string.Empty,
                fromPincode = ParseDigitsInt(company?.PinCode),
                fromStateCode,
                actFromStateCode = fromStateCode,
                toGstin = IsRegisteredParty(party) ? NormalizeGstin(party!.GSTIN) : "URP",
                toTrdName = party?.PartyName ?? string.Empty,
                toAddr1 = party?.Address ?? string.Empty,
                toPlace = party?.City ?? string.Empty,
                toPincode = ParseDigitsInt(party?.Pincode),
                toStateCode,
                actToStateCode = toStateCode,
                transactionType = 1,
                totalValue = totalTaxable,
                cgstValue = cgst,
                sgstValue = sgst,
                igstValue = igst,
                cessValue = cess,
                totInvValue = Round2(invoice.NetAmount),
                transMode = 1,
                transDistance = 0,
                itemList
            };

            var payload = new
            {
                version = "1.0.0421",
                billLists = new[] { bill }
            };

            var json = JsonSerializer.Serialize(payload, new JsonSerializerOptions { WriteIndented = true });
            string safeInvoiceNo = Regex.Replace(invoice.InvoiceNo ?? $"INV_{invoiceId}", @"[^A-Za-z0-9\-_]", "_");

            return new GstExportFileDto
            {
                Content = Encoding.UTF8.GetBytes(json),
                ContentType = "application/json",
                FileName = $"EWayBill_{safeInvoiceNo}.json"
            };
        }

        private static void WriteHeaderRow(IXLWorksheet ws, int row, string[] headers)
        {
            for (int i = 0; i < headers.Length; i++)
            {
                var cell = ws.Cell(row, i + 1);
                cell.Value = headers[i];
                cell.Style.Font.Bold = true;
                cell.Style.Fill.BackgroundColor = XLColor.FromHtml("#E2E8F0");
                cell.Style.Border.BottomBorder = XLBorderStyleValues.Thin;
            }
        }
    }
}
