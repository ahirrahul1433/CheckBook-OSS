import 'dart:convert';
import 'dart:typed_data';

import 'package:pdf/pdf.dart';
import 'package:pdf/widgets.dart' as pw;

import '../../parties/domain/party_models.dart';
import '../../sales/domain/invoice_models.dart';
import '../../settings/data/settings_repository.dart';
import '../canvas_designer/canvas_layout_models.dart';
import '../canvas_designer/canvas_pdf_renderer.dart';
import 'indian_number_words.dart';

enum InvoicePrintFormat { a4, a5, thermal80mm }

String _fmtDdMmYyyy(DateTime dt) {
  final l = dt.toLocal();
  final d = l.day.toString().padLeft(2, '0');
  final m = l.month.toString().padLeft(2, '0');
  return '$d/$m/${l.year}';
}

String _fmtQty(double v) =>
    v == v.roundToDouble() ? v.toStringAsFixed(0) : v.toStringAsFixed(2);

String formatQtyWithBoxes(double qty, double? unitsPerBox) {
  if (unitsPerBox != null && unitsPerBox > 1) {
    final boxes = (qty / unitsPerBox).floor();
    final rem = qty % unitsPerBox;
    if (boxes > 0 && rem == 0) {
      return '${_fmtQty(qty)} PCS ($boxes Box)';
    }
    if (boxes > 0) {
      return '${_fmtQty(qty)} PCS ($boxes B+${_fmtQty(rem)})';
    }
  }
  return qty.toStringAsFixed(2);
}

bool _isSandboxQrToken(String? signedQrCode) {
  if (signedQrCode == null || signedQrCode.trim().isEmpty) return false;
  final raw = signedQrCode.trim();
  if (raw.toUpperCase().contains('CHECKBOOK-SANDBOX-IRP') ||
      raw.toUpperCase().contains('NIC-SANDBOX')) {
    return true;
  }
  try {
    final parts = raw.split('.');
    for (var i = 0; i < parts.length && i < 2; i++) {
      final decoded = utf8.decode(
        base64Url.decode(base64Url.normalize(parts[i])),
      );
      if (decoded.contains('CHECKBOOK-SANDBOX-IRP') ||
          decoded.contains('NIC-SANDBOX')) {
        return true;
      }
    }
  } catch (_) {}
  return false;
}

String buildInvoiceTitle(InvoiceDto invoice, {BillPrintTemplateDto? template}) {
  final isGst = (template?.showGstColumns ?? true) && invoice.taxAmount > 0;
  if (template != null && template.useCustomTitle) {
    final raw = isGst
        ? template.customTaxInvoiceTitle.trim()
        : template.customBillOfSupplyTitle.trim();
    if (raw.isNotEmpty) return raw;
  }
  return isGst ? 'TAX INVOICE' : 'BILL OF SUPPLY';
}

InvoicePrintFormat _paperFormatFromString(String raw) {
  switch (raw.trim().toLowerCase()) {
    case 'a5':
      return InvoicePrintFormat.a5;
    case 'thermal80mm':
      return InvoicePrintFormat.thermal80mm;
    default:
      return InvoicePrintFormat.a4;
  }
}

PdfColor _parseAccentColor(String? hex) {
  if (hex != null) {
    final clean = hex.trim().replaceFirst('#', '');
    if (RegExp(r'^[0-9A-Fa-f]{6}$').hasMatch(clean)) {
      return PdfColor.fromInt(0xFF000000 | int.parse(clean, radix: 16));
    }
  }
  return PdfColors.blue900;
}

pw.MemoryImage? _tryDecodeLogo(BillPrintTemplateDto tpl) {
  if (!tpl.showLogo ||
      tpl.logoBase64 == null ||
      tpl.logoBase64!.trim().isEmpty) {
    return null;
  }
  try {
    var b64 = tpl.logoBase64!.trim();
    final commaIdx = b64.indexOf(',');
    if (b64.startsWith('data:') && commaIdx > 0) {
      b64 = b64.substring(commaIdx + 1);
    }
    final bytes = base64Decode(b64);
    if (bytes.isEmpty) return null;
    return pw.MemoryImage(bytes);
  } catch (_) {
    return null;
  }
}

Future<Uint8List> buildInvoicePdf({
  required InvoiceDto invoice,
  required String companyName,
  String? companyGstin,
  String? companyAddress,
  String? companyState,
  String? companyPhone,
  String? companyEmail,
  String? companyUpiId,
  PartyDto? party,
  Map<int, String> productHsnById = const {},
  Map<int, double> productUnitsPerBoxById = const {},
  Map<int, double> productMrpById = const {},
  double? previousBalance,
  InvoicePrintFormat? format,
  BillPrintTemplateDto? template,
}) async {
  final tpl = template ?? BillPrintTemplateDto.createDefault();
  final canvasDocType = CanvasDocType.fromInvoiceType(
    invoice.invoiceType,
    isThermal80mm: format == InvoicePrintFormat.thermal80mm,
  );
  final customLayout = tpl.canvasLayouts?[canvasDocType.apiKey];
  if (customLayout != null && customLayout.useCustomCanvas) {
    return buildCustomCanvasInvoicePdf(
      layout: customLayout,
      invoice: invoice,
      companyName: companyName,
      companyGstin: companyGstin,
      companyAddress: companyAddress,
      companyState: companyState,
      companyPhone: companyPhone,
      companyEmail: companyEmail,
      companyUpiId: companyUpiId,
      party: party,
      productHsnById: productHsnById,
      productMrpById: productMrpById,
      previousBalance: previousBalance,
      template: tpl,
    );
  }

  final effectiveFormat =
      format ?? _paperFormatFromString(tpl.defaultPaperSize);

  final doc = pw.Document();
  final dateStr = _fmtDdMmYyyy(invoice.invoiceDate);
  final dueStr = _fmtDdMmYyyy(invoice.dueDate ?? invoice.invoiceDate);
  final docTitle = buildInvoiceTitle(invoice, template: tpl);
  final accentColor = _parseAccentColor(tpl.accentColorHex);
  final logoImage = _tryDecodeLogo(tpl);

  // Full print format control: when showGstColumns is OFF (or Non-GST bill),
  // hide GST%, HSN, GSTIN, CGST/SGST/IGST, Cess, and use Sub Total instead of Taxable Value.
  final showGst = tpl.showGstColumns;
  final isGstInvoice = showGst && invoice.taxAmount > 0;
  final effectiveShowGstin = showGst && tpl.showGstin;
  final effectiveShowHsn = showGst && tpl.showHsn;
  final effectiveShowGstCol =
      showGst && (isGstInvoice || invoice.items.any((it) => it.gstPercent > 0));
  final subtotalLabel = (effectiveShowGstCol || isGstInvoice)
      ? 'Taxable Value'
      : 'Sub Total';

  final taxableValue = (invoice.grossAmount - invoice.discountAmount).clamp(
    0.0,
    double.infinity,
  );
  final gstOnlyTax = (invoice.taxAmount - invoice.cessAmount).clamp(
    0.0,
    double.infinity,
  );
  final isInterState =
      companyState != null &&
      companyState.trim().isNotEmpty &&
      party != null &&
      party.stateCode.trim().isNotEmpty &&
      companyState.trim() != party.stateCode.trim();
  final cgst = isInterState ? 0.0 : gstOnlyTax / 2;
  final sgst = isInterState ? 0.0 : gstOnlyTax / 2;
  final igst = isInterState ? gstOnlyTax : 0.0;

  final hasIrn =
      showGst && invoice.irn != null && invoice.irn!.trim().isNotEmpty;
  final hasSignedQr =
      showGst &&
      invoice.signedQrCode != null &&
      invoice.signedQrCode!.trim().isNotEmpty;
  final isSandboxIrn = _isSandboxQrToken(invoice.signedQrCode);
  final payableAmount = previousBalance != null
      ? (previousBalance + invoice.netAmount)
      : invoice.netAmount;
  final qrAmount = payableAmount > 0 ? payableAmount : invoice.netAmount;

  if (effectiveFormat == InvoicePrintFormat.thermal80mm) {
    doc.addPage(
      pw.Page(
        pageFormat: PdfPageFormat.roll80,
        margin: const pw.EdgeInsets.symmetric(horizontal: 8, vertical: 10),
        build: (ctx) => pw.Column(
          crossAxisAlignment: pw.CrossAxisAlignment.stretch,
          children: [
            if (logoImage != null) ...[
              pw.Center(child: pw.Image(logoImage, height: 28)),
              pw.SizedBox(height: 3),
            ],
            pw.Center(
              child: pw.Text(
                companyName,
                textAlign: pw.TextAlign.center,
                style: pw.TextStyle(
                  fontSize: 11,
                  fontWeight: pw.FontWeight.bold,
                ),
              ),
            ),
            if (companyAddress != null && companyAddress.isNotEmpty)
              pw.Center(
                child: pw.Text(
                  companyAddress,
                  textAlign: pw.TextAlign.center,
                  style: const pw.TextStyle(fontSize: 7.5),
                ),
              ),
            if (tpl.showPhone &&
                companyPhone != null &&
                companyPhone.trim().isNotEmpty)
              pw.Center(
                child: pw.Text(
                  'Ph: ${companyPhone.trim()}',
                  style: const pw.TextStyle(fontSize: 7),
                ),
              ),
            if (tpl.showEmail &&
                companyEmail != null &&
                companyEmail.trim().isNotEmpty)
              pw.Center(
                child: pw.Text(
                  companyEmail.trim(),
                  style: const pw.TextStyle(fontSize: 7),
                ),
              ),
            if (effectiveShowGstin &&
                companyGstin != null &&
                companyGstin.isNotEmpty)
              pw.Center(
                child: pw.Text(
                  'GSTIN: $companyGstin',
                  style: pw.TextStyle(
                    fontSize: 7.5,
                    fontWeight: pw.FontWeight.bold,
                  ),
                ),
              ),
            if (tpl.headerNote != null && tpl.headerNote!.trim().isNotEmpty)
              pw.Padding(
                padding: const pw.EdgeInsets.only(top: 2),
                child: pw.Center(
                  child: pw.Text(
                    tpl.headerNote!.trim(),
                    textAlign: pw.TextAlign.center,
                    style: const pw.TextStyle(fontSize: 7),
                  ),
                ),
              ),
            pw.Divider(height: 8, borderStyle: pw.BorderStyle.dashed),
            pw.Center(
              child: pw.Text(
                docTitle,
                style: pw.TextStyle(
                  fontSize: 9.5,
                  fontWeight: pw.FontWeight.bold,
                  color: accentColor,
                ),
              ),
            ),
            pw.SizedBox(height: 3),
            pw.Row(
              mainAxisAlignment: pw.MainAxisAlignment.spaceBetween,
              children: [
                pw.Text(
                  'Bill: ${invoice.invoiceNo}',
                  style: pw.TextStyle(
                    fontSize: 8,
                    fontWeight: pw.FontWeight.bold,
                  ),
                ),
                pw.Text('Dt: $dateStr', style: const pw.TextStyle(fontSize: 8)),
              ],
            ),
            pw.Text(
              'Party: ${invoice.partyName}',
              style: pw.TextStyle(fontSize: 8, fontWeight: pw.FontWeight.bold),
            ),
            if (invoice.isReverseCharge)
              pw.Text(
                'Reverse Charge: Yes',
                style: pw.TextStyle(
                  fontSize: 7.5,
                  fontWeight: pw.FontWeight.bold,
                ),
              ),
            if (invoice.isExportLut)
              pw.Text(
                'Export Under LUT${invoice.lutNumber != null && invoice.lutNumber!.isNotEmpty ? ' (${invoice.lutNumber})' : ''}',
                style: pw.TextStyle(
                  fontSize: 7.5,
                  fontWeight: pw.FontWeight.bold,
                ),
              ),
            if (hasIrn) ...[
              pw.Text(
                'IRN: ${invoice.irn}',
                style: const pw.TextStyle(fontSize: 6.5),
              ),
              if (isSandboxIrn)
                pw.Text(
                  'SANDBOX - Simulation only, NOT a valid NIC IRN',
                  style: pw.TextStyle(
                    fontSize: 6.5,
                    fontWeight: pw.FontWeight.bold,
                    color: PdfColors.red800,
                  ),
                ),
            ],
            if (party != null && party.mobileNo.isNotEmpty)
              pw.Text(
                'Mob: ${party.mobileNo}',
                style: const pw.TextStyle(fontSize: 7.5),
              ),
            pw.Divider(height: 8, borderStyle: pw.BorderStyle.dashed),
            pw.Row(
              children: [
                pw.Expanded(
                  flex: 4,
                  child: pw.Text(
                    'Item',
                    style: pw.TextStyle(
                      fontSize: 7.5,
                      fontWeight: pw.FontWeight.bold,
                    ),
                  ),
                ),
                pw.Expanded(
                  flex: 2,
                  child: pw.Text(
                    'Qty',
                    textAlign: pw.TextAlign.right,
                    style: pw.TextStyle(
                      fontSize: 7.5,
                      fontWeight: pw.FontWeight.bold,
                    ),
                  ),
                ),
                pw.Expanded(
                  flex: 2,
                  child: pw.Text(
                    'Rate',
                    textAlign: pw.TextAlign.right,
                    style: pw.TextStyle(
                      fontSize: 7.5,
                      fontWeight: pw.FontWeight.bold,
                    ),
                  ),
                ),
                pw.Expanded(
                  flex: 2,
                  child: pw.Text(
                    'Amt',
                    textAlign: pw.TextAlign.right,
                    style: pw.TextStyle(
                      fontSize: 7.5,
                      fontWeight: pw.FontWeight.bold,
                    ),
                  ),
                ),
              ],
            ),
            pw.Divider(height: 4),
            for (final item in invoice.items) ...[
              pw.Padding(
                padding: const pw.EdgeInsets.symmetric(vertical: 1.5),
                child: pw.Row(
                  crossAxisAlignment: pw.CrossAxisAlignment.start,
                  children: [
                    pw.Expanded(
                      flex: 4,
                      child: pw.Text(
                        effectiveShowHsn &&
                                (productHsnById[item.productId]?.isNotEmpty ??
                                    false)
                            ? '${item.productName} (${productHsnById[item.productId]})'
                            : item.productName,
                        style: const pw.TextStyle(fontSize: 7.5),
                      ),
                    ),
                    pw.Expanded(
                      flex: 2,
                      child: pw.Text(
                        formatQtyWithBoxes(
                          item.quantity,
                          productUnitsPerBoxById[item.productId],
                        ),
                        textAlign: pw.TextAlign.right,
                        style: const pw.TextStyle(fontSize: 7),
                      ),
                    ),
                    pw.Expanded(
                      flex: 2,
                      child: pw.Text(
                        item.rate.toStringAsFixed(2),
                        textAlign: pw.TextAlign.right,
                        style: const pw.TextStyle(fontSize: 7.5),
                      ),
                    ),
                    pw.Expanded(
                      flex: 2,
                      child: pw.Text(
                        item.amount.toStringAsFixed(2),
                        textAlign: pw.TextAlign.right,
                        style: const pw.TextStyle(fontSize: 7.5),
                      ),
                    ),
                  ],
                ),
              ),
            ],
            pw.Divider(height: 8, borderStyle: pw.BorderStyle.dashed),
            if (invoice.discountAmount > 0 && tpl.showDiscount) ...[
              _pdfTotalRow('Gross Amount', invoice.grossAmount, 8),
              _pdfTotalRow('Discount', -invoice.discountAmount, 8),
              _pdfTotalRow(subtotalLabel, taxableValue, 8),
            ] else
              _pdfTotalRow(subtotalLabel, taxableValue, 8),
            for (final ch in invoice.additionalCharges)
              _pdfTotalRow(
                ch.chargeName.isNotEmpty ? ch.chargeName : ch.chargeType,
                ch.amount,
                8,
              ),
            if (invoice.additionalCharges.isEmpty &&
                invoice.additionalChargesTotal != 0)
              _pdfTotalRow(
                'Additional Charges',
                invoice.additionalChargesTotal,
                8,
              ),
            if (showGst && gstOnlyTax > 0) ...[
              if (isInterState)
                _pdfTotalRow('IGST', igst, 8)
              else ...[
                _pdfTotalRow('CGST', cgst, 8),
                _pdfTotalRow('SGST', sgst, 8),
              ],
            ],
            if (showGst && invoice.cessAmount > 0)
              _pdfTotalRow('GST Cess', invoice.cessAmount, 8),
            ...() {
              final chargesTotal = invoice.additionalCharges.isNotEmpty
                  ? invoice.additionalCharges.fold<double>(
                      0.0,
                      (s, c) => s + c.amount,
                    )
                  : invoice.additionalChargesTotal;
              final preRoundTotal =
                  taxableValue + chargesTotal + gstOnlyTax + invoice.cessAmount;
              final roundOff = double.parse(
                (invoice.netAmount - preRoundTotal).toStringAsFixed(2),
              );
              return roundOff.abs() >= 0.01
                  ? [_pdfTotalRow('Round Off', roundOff, 8)]
                  : <pw.Widget>[];
            }(),
            pw.Divider(height: 4),
            _pdfTotalRow('Grand Total', invoice.netAmount, 9.5, bold: true),
            if (tpl.showPreviousBalance && previousBalance != null) ...[
              pw.Divider(height: 6, borderStyle: pw.BorderStyle.dashed),
              _pdfTotalRow(
                previousBalance >= 0
                    ? 'Previous Balance (Dr)'
                    : 'Previous Advance (Cr)',
                previousBalance.abs(),
                8,
              ),
              _pdfTotalRow('Current Bill', invoice.netAmount, 8),
              _pdfTotalRow('Net Payable', payableAmount, 9, bold: true),
            ],
            if (tpl.showUpiQr &&
                companyUpiId != null &&
                companyUpiId.trim().isNotEmpty &&
                qrAmount > 0) ...[
              pw.SizedBox(height: 8),
              pw.Center(
                child: pw.BarcodeWidget(
                  barcode: pw.Barcode.qrCode(),
                  data:
                      'upi://pay?pa=${companyUpiId.trim()}&pn=${Uri.encodeComponent(companyName)}&am=${qrAmount.toStringAsFixed(2)}&cu=INR&tn=${Uri.encodeComponent(invoice.invoiceNo)}',
                  width: 70,
                  height: 70,
                ),
              ),
              pw.SizedBox(height: 3),
              pw.Center(
                child: pw.Text(
                  'Scan & Pay INR ${qrAmount.toStringAsFixed(2)}',
                  style: pw.TextStyle(
                    fontSize: 7.5,
                    fontWeight: pw.FontWeight.bold,
                  ),
                ),
              ),
            ],
            pw.SizedBox(height: 8),
            pw.Center(
              child: pw.Text(
                (tpl.footerNote != null && tpl.footerNote!.trim().isNotEmpty)
                    ? tpl.footerNote!.trim()
                    : 'Thank you for your business!',
                textAlign: pw.TextAlign.center,
                style: const pw.TextStyle(fontSize: 7.5),
              ),
            ),
          ],
        ),
      ),
    );
    return doc.save();
  }

  final isA5 = effectiveFormat == InvoicePrintFormat.a5;
  final pageFormat = PdfPageFormat.a4;
  final margin = isA5
      ? const pw.EdgeInsets.fromLTRB(18, 12, 18, 10)
      : const pw.EdgeInsets.all(28.0);
  final baseFontSize = isA5 ? 8.5 : 9.5;
  final showBatchExpCol = tpl.showBatchNo || tpl.showExpiry;
  final showCessCol =
      showGst &&
      (tpl.showCess || invoice.items.any((it) => it.cessPercent > 0));

  final headers = <String>[
    '#',
    'Product',
    if (effectiveShowHsn) 'HSN',
    if (showBatchExpCol) 'Batch / Exp',
    if (tpl.showMrp) 'MRP',
    'Qty',
    if (tpl.showFreeQty) 'Free',
    'Rate',
    if (tpl.showDiscount) 'Disc',
    if (effectiveShowGstCol) 'GST %',
    if (showCessCol) 'Cess',
    'Amount',
  ];

  final tableRows = List<List<String>>.generate(invoice.items.length, (i) {
    final item = invoice.items[i];
    final hsn = productHsnById[item.productId] ?? '-';
    final mrp = productMrpById[item.productId] ?? 0;
    final batchExp = [
      if (tpl.showBatchNo && item.batchNo != null && item.batchNo!.isNotEmpty)
        item.batchNo!,
      if (tpl.showExpiry && item.expiryDate != null)
        _fmtDdMmYyyy(item.expiryDate!),
    ].join(' / ');
    return [
      '${i + 1}',
      item.productName,
      if (effectiveShowHsn) (hsn.isEmpty ? '-' : hsn),
      if (showBatchExpCol) (batchExp.isEmpty ? '-' : batchExp),
      if (tpl.showMrp) (mrp > 0 ? mrp.toStringAsFixed(2) : '-'),
      formatQtyWithBoxes(item.quantity, productUnitsPerBoxById[item.productId]),
      if (tpl.showFreeQty)
        (item.freeQuantity > 0 ? item.freeQuantity.toStringAsFixed(2) : '0'),
      item.rate.toStringAsFixed(2),
      if (tpl.showDiscount)
        (item.discount > 0 ? item.discount.toStringAsFixed(2) : '0'),
      if (effectiveShowGstCol) '${item.gstPercent.toStringAsFixed(0)}%',
      if (showCessCol)
        (item.cessAmount > 0 ? item.cessAmount.toStringAsFixed(2) : '0'),
      item.amount.toStringAsFixed(2),
    ];
  });
  final isDenseTable = headers.length >= 10;
  final tableFontSize = isA5
      ? (isDenseTable ? 7.5 : 8.2)
      : (isDenseTable ? 8.5 : baseFontSize);
  final tableCellPadding = isA5
      ? const pw.EdgeInsets.symmetric(horizontal: 3, vertical: 2.5)
      : pw.EdgeInsets.symmetric(
          horizontal: isDenseTable ? 3.5 : 4,
          vertical: 4.5,
        );
  final tableColumnWidths = <int, pw.TableColumnWidth>{
    for (var i = 0; i < headers.length; i++)
      i: headers[i] == 'Product'
          ? const pw.FlexColumnWidth(1)
          : pw.FixedColumnWidth(switch (headers[i]) {
              '#' => 22,
              'HSN' => isDenseTable ? 52 : 56,
              'Batch / Exp' => isDenseTable ? 52 : 58,
              'MRP' => isDenseTable ? 48 : 54,
              'Qty' => isDenseTable ? 60 : 72,
              'Free' => isDenseTable ? 34 : 38,
              'Rate' => isDenseTable ? 52 : 58,
              'Disc' => isDenseTable ? 42 : 46,
              'GST %' => isDenseTable ? 36 : 42,
              'Cess' => isDenseTable ? 36 : 42,
              'Amount' => isDenseTable ? 58 : 66,
              _ => 48,
            }),
  };
  final tableAlignments = <int, pw.Alignment>{
    for (var i = 0; i < headers.length; i++)
      i: switch (headers[i]) {
        '#' || 'GST %' => pw.Alignment.center,
        'MRP' ||
        'Free' ||
        'Rate' ||
        'Disc' ||
        'Cess' ||
        'Amount' => pw.Alignment.centerRight,
        _ => pw.Alignment.centerLeft,
      },
  };

  final hasBankInfo =
      tpl.showBankDetails &&
      ((tpl.bankName?.trim().isNotEmpty ?? false) ||
          (tpl.bankAccountNo?.trim().isNotEmpty ?? false) ||
          (tpl.bankIfsc?.trim().isNotEmpty ?? false));

  doc.addPage(
    pw.MultiPage(
      pageFormat: pageFormat,
      margin: margin,
      build: (ctx) => [
        // ── Header ───────────────────────────────────────────────────────────
        pw.Container(
          padding: pw.EdgeInsets.all(isA5 ? 6 : 10),
          decoration: pw.BoxDecoration(
            border: pw.Border.all(color: accentColor, width: 1),
          ),
          child: pw.Column(
            crossAxisAlignment: pw.CrossAxisAlignment.stretch,
            children: [
              pw.Row(
                crossAxisAlignment: pw.CrossAxisAlignment.start,
                mainAxisAlignment: pw.MainAxisAlignment.spaceBetween,
                children: [
                  if (logoImage != null) ...[
                    pw.Container(
                      margin: const pw.EdgeInsets.only(right: 10),
                      child: pw.Image(
                        logoImage,
                        height: isA5 ? 34 : 44,
                        width: isA5 ? 48 : 64,
                        fit: pw.BoxFit.contain,
                      ),
                    ),
                  ],
                  pw.Expanded(
                    flex: 3,
                    child: pw.Column(
                      crossAxisAlignment: pw.CrossAxisAlignment.start,
                      children: [
                        pw.Text(
                          companyName,
                          style: pw.TextStyle(
                            fontSize: isA5 ? 12 : 15,
                            fontWeight: pw.FontWeight.bold,
                            color: accentColor,
                          ),
                        ),
                        if (companyAddress != null && companyAddress.isNotEmpty)
                          pw.Text(
                            companyAddress,
                            style: pw.TextStyle(fontSize: baseFontSize),
                          ),
                        if (companyState != null && companyState.isNotEmpty)
                          pw.Text(
                            'State: $companyState',
                            style: pw.TextStyle(fontSize: baseFontSize),
                          ),
                        if (tpl.showPhone &&
                            companyPhone != null &&
                            companyPhone.trim().isNotEmpty)
                          pw.Text(
                            'Phone: ${companyPhone.trim()}',
                            style: pw.TextStyle(fontSize: baseFontSize),
                          ),
                        if (tpl.showEmail &&
                            companyEmail != null &&
                            companyEmail.trim().isNotEmpty)
                          pw.Text(
                            'Email: ${companyEmail.trim()}',
                            style: pw.TextStyle(fontSize: baseFontSize),
                          ),
                        if (effectiveShowGstin &&
                            companyGstin != null &&
                            companyGstin.isNotEmpty)
                          pw.Text(
                            'GSTIN: $companyGstin',
                            style: pw.TextStyle(
                              fontSize: baseFontSize,
                              fontWeight: pw.FontWeight.bold,
                            ),
                          ),
                      ],
                    ),
                  ),
                  pw.Expanded(
                    flex: 2,
                    child: pw.Column(
                      crossAxisAlignment: pw.CrossAxisAlignment.end,
                      children: [
                        pw.Text(
                          docTitle,
                          style: pw.TextStyle(
                            fontSize: isA5 ? 11 : 13,
                            fontWeight: pw.FontWeight.bold,
                            color: accentColor,
                          ),
                        ),
                        pw.SizedBox(height: 4),
                        pw.Text(
                          'Invoice No: ${invoice.invoiceNo}',
                          style: pw.TextStyle(
                            fontSize: baseFontSize,
                            fontWeight: pw.FontWeight.bold,
                          ),
                        ),
                        pw.Text(
                          'Date: $dateStr',
                          style: pw.TextStyle(fontSize: baseFontSize),
                        ),
                        pw.Text(
                          'Due Date: $dueStr',
                          style: pw.TextStyle(fontSize: baseFontSize),
                        ),
                        if (invoice.isReverseCharge)
                          pw.Text(
                            'Reverse Charge: Yes',
                            style: pw.TextStyle(
                              fontSize: baseFontSize,
                              fontWeight: pw.FontWeight.bold,
                            ),
                          ),
                        if (invoice.isExportLut)
                          pw.Text(
                            'Export Under LUT${invoice.lutNumber != null && invoice.lutNumber!.isNotEmpty ? ' (LUT: ${invoice.lutNumber})' : ''}',
                            style: pw.TextStyle(
                              fontSize: baseFontSize,
                              fontWeight: pw.FontWeight.bold,
                            ),
                          ),
                      ],
                    ),
                  ),
                ],
              ),
              if (tpl.headerNote != null &&
                  tpl.headerNote!.trim().isNotEmpty) ...[
                pw.SizedBox(height: 4),
                pw.Divider(height: 4, color: PdfColors.grey300),
                pw.Text(
                  tpl.headerNote!.trim(),
                  style: pw.TextStyle(
                    fontSize: baseFontSize - 0.5,
                    color: PdfColors.grey800,
                  ),
                ),
              ],
            ],
          ),
        ),
        if (hasIrn) ...[
          pw.SizedBox(height: 6),
          pw.Container(
            padding: const pw.EdgeInsets.all(6),
            decoration: pw.BoxDecoration(
              border: pw.Border.all(color: PdfColors.grey500),
              color: PdfColors.grey50,
            ),
            child: pw.Row(
              crossAxisAlignment: pw.CrossAxisAlignment.center,
              children: [
                pw.Expanded(
                  child: pw.Column(
                    crossAxisAlignment: pw.CrossAxisAlignment.start,
                    children: [
                      pw.Text(
                        'e-Invoice Details (${invoice.eInvoiceStatus ?? 'Generated'})',
                        style: pw.TextStyle(
                          fontSize: baseFontSize,
                          fontWeight: pw.FontWeight.bold,
                        ),
                      ),
                      if (isSandboxIrn) ...[
                        pw.SizedBox(height: 2),
                        pw.Container(
                          padding: const pw.EdgeInsets.symmetric(
                            horizontal: 4,
                            vertical: 1.5,
                          ),
                          color: PdfColors.amber100,
                          child: pw.Text(
                            'SANDBOX - Simulation only, NOT a valid NIC IRN',
                            style: pw.TextStyle(
                              fontSize: baseFontSize - 1,
                              fontWeight: pw.FontWeight.bold,
                              color: PdfColors.red900,
                            ),
                          ),
                        ),
                      ],
                      pw.SizedBox(height: 2),
                      pw.Text(
                        'IRN: ${invoice.irn}',
                        style: pw.TextStyle(fontSize: baseFontSize - 1),
                      ),
                      if (invoice.ackNo != null && invoice.ackNo!.isNotEmpty)
                        pw.Text(
                          'Ack No: ${invoice.ackNo}${invoice.ackDate != null ? '  |  Ack Dt: ${_fmtDdMmYyyy(invoice.ackDate!)}' : ''}',
                          style: pw.TextStyle(fontSize: baseFontSize - 1),
                        ),
                    ],
                  ),
                ),
                pw.SizedBox(width: 8),
                pw.BarcodeWidget(
                  barcode: pw.Barcode.qrCode(),
                  data: hasSignedQr ? invoice.signedQrCode! : invoice.irn!,
                  width: isA5 ? 48 : 62,
                  height: isA5 ? 48 : 62,
                ),
              ],
            ),
          ),
        ],
        pw.SizedBox(height: 8),

        // ── Party Block ──────────────────────────────────────────────────────
        pw.Container(
          width: double.infinity,
          padding: const pw.EdgeInsets.all(8),
          decoration: pw.BoxDecoration(
            border: pw.Border.all(color: PdfColors.grey400),
            color: PdfColors.grey100,
          ),
          child: pw.Column(
            crossAxisAlignment: pw.CrossAxisAlignment.start,
            children: [
              pw.Text(
                'Billed To: ${invoice.partyName}',
                style: pw.TextStyle(
                  fontSize: baseFontSize + 0.5,
                  fontWeight: pw.FontWeight.bold,
                ),
              ),
              pw.Wrap(
                spacing: 14,
                children: [
                  if (party?.city != null && party!.city!.isNotEmpty)
                    pw.Text(
                      'City: ${party.city}',
                      style: pw.TextStyle(fontSize: baseFontSize),
                    ),
                  if (effectiveShowGstin &&
                      party != null &&
                      party.gstin.isNotEmpty)
                    pw.Text(
                      'GSTIN: ${party.gstin}',
                      style: pw.TextStyle(fontSize: baseFontSize),
                    ),
                  if (party != null && party.mobileNo.isNotEmpty)
                    pw.Text(
                      'Mobile: ${party.mobileNo}',
                      style: pw.TextStyle(fontSize: baseFontSize),
                    ),
                ],
              ),
            ],
          ),
        ),
        pw.SizedBox(height: isA5 ? 4 : 8),

        // ── Items Table ──────────────────────────────────────────────────────
        pw.TableHelper.fromTextArray(
          headerStyle: pw.TextStyle(
            fontSize: tableFontSize,
            fontWeight: pw.FontWeight.bold,
            color: accentColor,
          ),
          cellStyle: pw.TextStyle(fontSize: tableFontSize),
          cellPadding: tableCellPadding,
          headerDecoration: const pw.BoxDecoration(color: PdfColors.grey200),
          border: pw.TableBorder.all(color: PdfColors.grey400, width: 0.6),
          cellAlignment: pw.Alignment.centerLeft,
          headerAlignments: tableAlignments,
          cellAlignments: tableAlignments,
          headers: headers,
          data: tableRows,
          columnWidths: tableColumnWidths,
        ),
        pw.SizedBox(height: isA5 ? 5 : 10),

        // ── Footer Totals, Balance Summary & Words ───────────────────────────
        pw.Row(
          crossAxisAlignment: pw.CrossAxisAlignment.start,
          children: [
            pw.Expanded(
              flex: 3,
              child: pw.Column(
                crossAxisAlignment: pw.CrossAxisAlignment.start,
                children: [
                  if (tpl.showAmountInWords) ...[
                    pw.Text(
                      'Amount in Words:',
                      style: pw.TextStyle(
                        fontSize: baseFontSize,
                        fontWeight: pw.FontWeight.bold,
                      ),
                    ),
                    pw.Text(
                      amountToIndianWords(invoice.netAmount),
                      style: pw.TextStyle(fontSize: baseFontSize),
                    ),
                  ],
                  if (invoice.remarks.isNotEmpty) ...[
                    pw.SizedBox(height: 6),
                    pw.Text(
                      'Narration: ${invoice.remarks}',
                      style: pw.TextStyle(fontSize: baseFontSize),
                    ),
                  ],
                  if (hasBankInfo) ...[
                    pw.SizedBox(height: 6),
                    pw.Container(
                      padding: const pw.EdgeInsets.all(6),
                      decoration: pw.BoxDecoration(
                        border: pw.Border.all(color: PdfColors.grey400),
                      ),
                      child: pw.Column(
                        crossAxisAlignment: pw.CrossAxisAlignment.start,
                        children: [
                          pw.Text(
                            'Bank Details',
                            style: pw.TextStyle(
                              fontSize: baseFontSize,
                              fontWeight: pw.FontWeight.bold,
                              color: accentColor,
                            ),
                          ),
                          if (tpl.bankName?.trim().isNotEmpty ?? false)
                            pw.Text(
                              'Bank: ${tpl.bankName!.trim()}',
                              style: pw.TextStyle(fontSize: baseFontSize - 0.5),
                            ),
                          if (tpl.bankAccountNo?.trim().isNotEmpty ?? false)
                            pw.Text(
                              'A/C No: ${tpl.bankAccountNo!.trim()}',
                              style: pw.TextStyle(fontSize: baseFontSize - 0.5),
                            ),
                          if (tpl.bankIfsc?.trim().isNotEmpty ?? false)
                            pw.Text(
                              'IFSC: ${tpl.bankIfsc!.trim()}',
                              style: pw.TextStyle(fontSize: baseFontSize - 0.5),
                            ),
                          if (tpl.bankBranch?.trim().isNotEmpty ?? false)
                            pw.Text(
                              'Branch: ${tpl.bankBranch!.trim()}',
                              style: pw.TextStyle(fontSize: baseFontSize - 0.5),
                            ),
                        ],
                      ),
                    ),
                  ],
                  if (tpl.showPreviousBalance && previousBalance != null) ...[
                    pw.SizedBox(height: 8),
                    pw.Container(
                      padding: const pw.EdgeInsets.all(6),
                      decoration: pw.BoxDecoration(
                        border: pw.Border.all(color: PdfColors.grey500),
                        color: PdfColors.grey100,
                      ),
                      child: pw.Column(
                        crossAxisAlignment: pw.CrossAxisAlignment.start,
                        children: [
                          pw.Text(
                            'Account Balance Summary',
                            style: pw.TextStyle(
                              fontSize: baseFontSize,
                              fontWeight: pw.FontWeight.bold,
                            ),
                          ),
                          pw.SizedBox(height: 3),
                          _pdfTotalRow(
                            previousBalance >= 0
                                ? 'Previous Balance (Dr)'
                                : 'Previous Advance (Cr)',
                            previousBalance.abs(),
                            baseFontSize,
                          ),
                          _pdfTotalRow(
                            'Current Bill',
                            invoice.netAmount,
                            baseFontSize,
                          ),
                          pw.Divider(height: 6),
                          _pdfTotalRow(
                            'Net Payable / Closing Balance',
                            payableAmount,
                            baseFontSize,
                            bold: true,
                          ),
                        ],
                      ),
                    ),
                  ],
                ],
              ),
            ),
            pw.SizedBox(width: 14),
            pw.Expanded(
              flex: 2,
              child: pw.Container(
                padding: const pw.EdgeInsets.all(8),
                decoration: pw.BoxDecoration(
                  border: pw.Border.all(color: accentColor, width: 0.8),
                ),
                child: pw.Column(
                  children: [
                    if (invoice.discountAmount > 0 && tpl.showDiscount) ...[
                      _pdfTotalRow(
                        'Gross Amount',
                        invoice.grossAmount,
                        baseFontSize,
                      ),
                      _pdfTotalRow(
                        'Discount',
                        -invoice.discountAmount,
                        baseFontSize,
                      ),
                      _pdfTotalRow(subtotalLabel, taxableValue, baseFontSize),
                    ] else
                      _pdfTotalRow(subtotalLabel, taxableValue, baseFontSize),
                    for (final ch in invoice.additionalCharges)
                      _pdfTotalRow(
                        ch.chargeName.isNotEmpty
                            ? ch.chargeName
                            : ch.chargeType,
                        ch.amount,
                        baseFontSize,
                      ),
                    if (invoice.additionalCharges.isEmpty &&
                        invoice.additionalChargesTotal != 0)
                      _pdfTotalRow(
                        'Additional Charges',
                        invoice.additionalChargesTotal,
                        baseFontSize,
                      ),
                    if (showGst && gstOnlyTax > 0) ...[
                      if (isInterState)
                        _pdfTotalRow('IGST', igst, baseFontSize)
                      else ...[
                        _pdfTotalRow('CGST', cgst, baseFontSize),
                        _pdfTotalRow('SGST', sgst, baseFontSize),
                      ],
                    ],
                    if (showGst && invoice.cessAmount > 0)
                      _pdfTotalRow(
                        'GST Cess',
                        invoice.cessAmount,
                        baseFontSize,
                      ),
                    ...() {
                      final chargesTotal = invoice.additionalCharges.isNotEmpty
                          ? invoice.additionalCharges.fold<double>(
                              0.0,
                              (s, c) => s + c.amount,
                            )
                          : invoice.additionalChargesTotal;
                      final preRoundTotal =
                          taxableValue +
                          chargesTotal +
                          gstOnlyTax +
                          invoice.cessAmount;
                      final roundOff = double.parse(
                        (invoice.netAmount - preRoundTotal).toStringAsFixed(2),
                      );
                      return roundOff.abs() >= 0.01
                          ? [_pdfTotalRow('Round Off', roundOff, baseFontSize)]
                          : <pw.Widget>[];
                    }(),
                    pw.Divider(height: 8),
                    _pdfTotalRow(
                      'Grand Total',
                      invoice.netAmount,
                      baseFontSize + 1,
                      bold: true,
                    ),
                  ],
                ),
              ),
            ),
          ],
        ),
        if (tpl.termsAndConditions != null &&
            tpl.termsAndConditions!.trim().isNotEmpty) ...[
          pw.SizedBox(height: 8),
          pw.Text(
            'Terms & Conditions:',
            style: pw.TextStyle(
              fontSize: baseFontSize - 0.5,
              fontWeight: pw.FontWeight.bold,
            ),
          ),
          pw.Text(
            tpl.termsAndConditions!.trim(),
            style: pw.TextStyle(
              fontSize: baseFontSize - 1,
              color: PdfColors.grey800,
            ),
          ),
        ],
        pw.SizedBox(height: isA5 ? 12 : 18),
        pw.Row(
          mainAxisAlignment: pw.MainAxisAlignment.spaceBetween,
          crossAxisAlignment: pw.CrossAxisAlignment.end,
          children: [
            if (tpl.showUpiQr &&
                companyUpiId != null &&
                companyUpiId.trim().isNotEmpty &&
                qrAmount > 0)
              pw.Column(
                crossAxisAlignment: pw.CrossAxisAlignment.center,
                children: [
                  pw.BarcodeWidget(
                    barcode: pw.Barcode.qrCode(),
                    data:
                        'upi://pay?pa=${companyUpiId.trim()}&pn=${Uri.encodeComponent(companyName)}&am=${qrAmount.toStringAsFixed(2)}&cu=INR&tn=${Uri.encodeComponent(invoice.invoiceNo)}',
                    width: isA5 ? 56 : 72,
                    height: isA5 ? 56 : 72,
                  ),
                  pw.SizedBox(height: 4),
                  pw.Text(
                    'Scan & Pay via UPI',
                    style: pw.TextStyle(
                      fontSize: baseFontSize - 1,
                      fontWeight: pw.FontWeight.bold,
                    ),
                  ),
                ],
              )
            else
              pw.SizedBox.shrink(),
            if (tpl.showAuthorizedSignatory)
              pw.Column(
                crossAxisAlignment: pw.CrossAxisAlignment.end,
                children: [
                  pw.Text(
                    'For $companyName',
                    style: pw.TextStyle(
                      fontSize: baseFontSize,
                      fontWeight: pw.FontWeight.bold,
                    ),
                  ),
                  pw.SizedBox(height: isA5 ? 10 : 18),
                  pw.Text(
                    tpl.signatoryLabel.trim().isEmpty
                        ? 'Authorised Signatory'
                        : tpl.signatoryLabel.trim(),
                    style: pw.TextStyle(fontSize: baseFontSize),
                  ),
                ],
              ),
          ],
        ),
        if (tpl.footerNote != null && tpl.footerNote!.trim().isNotEmpty) ...[
          pw.SizedBox(height: isA5 ? 4 : 8),
          pw.Center(
            child: pw.Text(
              tpl.footerNote!.trim(),
              textAlign: pw.TextAlign.center,
              style: pw.TextStyle(
                fontSize: baseFontSize - 1,
                color: PdfColors.grey700,
              ),
            ),
          ),
        ],
      ],
    ),
  );

  return doc.save();
}

pw.Widget _pdfTotalRow(
  String label,
  double value,
  double fontSize, {
  bool bold = false,
}) {
  final style = pw.TextStyle(
    fontSize: fontSize,
    fontWeight: bold ? pw.FontWeight.bold : pw.FontWeight.normal,
  );
  return pw.Padding(
    padding: const pw.EdgeInsets.symmetric(vertical: 1.5),
    child: pw.Row(
      mainAxisAlignment: pw.MainAxisAlignment.spaceBetween,
      children: [
        pw.Text(label, style: style),
        pw.Text('INR ${value.toStringAsFixed(2)}', style: style),
      ],
    ),
  );
}
