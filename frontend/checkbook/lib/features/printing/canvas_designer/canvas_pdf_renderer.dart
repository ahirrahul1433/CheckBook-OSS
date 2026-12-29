import 'dart:convert';
import 'dart:typed_data';
import 'package:pdf/pdf.dart';
import 'package:pdf/widgets.dart' as pw;
import '../../parties/domain/party_models.dart';
import '../../sales/domain/invoice_models.dart';
import '../../settings/data/settings_repository.dart';
import '../../vouchers/domain/voucher_models.dart';
import '../services/indian_number_words.dart';
import '../services/invoice_pdf_service.dart';
import 'canvas_layout_models.dart';
import 'canvas_starter_templates.dart';

String _fmtDdMmYyyy(DateTime dt) {
  final l = dt.toLocal();
  final d = l.day.toString().padLeft(2, '0');
  final m = l.month.toString().padLeft(2, '0');
  return '$d/$m/${l.year}';
}

String _fmtQty(double v) =>
    v == v.roundToDouble() ? v.toStringAsFixed(0) : v.toStringAsFixed(2);

PdfColor _parsePdfColor(String? hex, [PdfColor fallback = PdfColors.black]) {
  if (hex == null || hex.trim().isEmpty) return fallback;
  final clean = hex.trim().replaceFirst('#', '');
  if (RegExp(r'^[0-9A-Fa-f]{6}$').hasMatch(clean)) {
    return PdfColor.fromInt(0xFF000000 | int.parse(clean, radix: 16));
  }
  return fallback;
}

pw.MemoryImage? _decodeLogo(BillPrintTemplateDto tpl) {
  if (tpl.logoBase64 == null || tpl.logoBase64!.trim().isEmpty) return null;
  try {
    var b64 = tpl.logoBase64!.trim();
    final idx = b64.indexOf(',');
    if (b64.startsWith('data:') && idx > 0) {
      b64 = b64.substring(idx + 1);
    }
    final bytes = base64Decode(b64);
    if (bytes.isEmpty) return null;
    return pw.MemoryImage(bytes);
  } catch (_) {
    return null;
  }
}

bool _isSandboxIrn(String? signedQrCode) {
  if (signedQrCode == null || signedQrCode.trim().isEmpty) return false;
  final raw = signedQrCode.trim();
  if (raw.toUpperCase().contains('CHECKBOOK-SANDBOX-IRP') ||
      raw.toUpperCase().contains('NIC-SANDBOX')) {
    return true;
  }
  try {
    final parts = raw.split('.');
    for (var i = 0; i < parts.length && i < 2; i++) {
      final decoded = utf8.decode(base64Url.decode(base64Url.normalize(parts[i])));
      if (decoded.contains('CHECKBOOK-SANDBOX-IRP') ||
          decoded.contains('NIC-SANDBOX')) {
        return true;
      }
    }
  } catch (_) {}
  return false;
}

PdfPageFormat _pageFormatFor(CanvasPaperSpec spec) {
  return PdfPageFormat(
    spec.widthMm * PdfPageFormat.mm,
    spec.heightMm * PdfPageFormat.mm,
    marginAll: 0,
  );
}

pw.TextAlign _pwAlign(String align) {
  switch (align.trim().toLowerCase()) {
    case 'center':
      return pw.TextAlign.center;
    case 'right':
      return pw.TextAlign.right;
    default:
      return pw.TextAlign.left;
  }
}

pw.Alignment _pwBoxAlign(String align) {
  switch (align.trim().toLowerCase()) {
    case 'center':
      return pw.Alignment.topCenter;
    case 'right':
      return pw.Alignment.topRight;
    default:
      return pw.Alignment.topLeft;
  }
}

/// 1:1 millimeter vector PDF renderer for bills & invoices using [layout].
///
/// Enforces statutory GST compliance: when `invoice.taxAmount > 0`, mandatory
/// fields (`company.gstin`, `doc.number`, `doc.date`, `table` with HSN,
/// `totals.taxable`, GST tax breakup, `totals.grandTotal`) are ALWAYS rendered
/// visibly even if tampered JSON attempted to hide or delete them.
Future<Uint8List> buildCustomCanvasInvoicePdf({
  required CanvasPrintLayout layout,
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
  Map<int, double> productMrpById = const {},
  double? previousBalance,
  BillPrintTemplateDto? template,
}) async {
  final tpl = template ?? BillPrintTemplateDto.createDefault();
  final spec = layout.paperSpec;
  final doc = pw.Document();
  final logoImage = _decodeLogo(tpl);

  final dateStr = _fmtDdMmYyyy(invoice.invoiceDate);
  final dueStr = _fmtDdMmYyyy(invoice.dueDate ?? invoice.invoiceDate);
  final isGstInvoice = invoice.taxAmount > 0;
  final title = buildInvoiceTitle(invoice, template: tpl);

  final taxableValue = (invoice.grossAmount - invoice.discountAmount)
      .clamp(0.0, double.infinity);
  final gstOnlyTax =
      (invoice.taxAmount - invoice.cessAmount).clamp(0.0, double.infinity);
  final isInterState = companyState != null &&
      companyState.trim().isNotEmpty &&
      party != null &&
      party.stateCode.trim().isNotEmpty &&
      companyState.trim() != party.stateCode.trim();
  final cgst = isInterState ? 0.0 : gstOnlyTax / 2;
  final sgst = isInterState ? 0.0 : gstOnlyTax / 2;
  final igst = isInterState ? gstOnlyTax : 0.0;

  final hasIrn = invoice.irn != null && invoice.irn!.trim().isNotEmpty;
  final isSandbox = _isSandboxIrn(invoice.signedQrCode);
  final payable = previousBalance != null
      ? previousBalance + invoice.netAmount
      : invoice.netAmount;
  final qrAmount = payable > 0 ? payable : invoice.netAmount;

  final bankParts = <String>[
    if (tpl.bankName?.trim().isNotEmpty ?? false) 'Bank: ${tpl.bankName!.trim()}',
    if (tpl.bankAccountNo?.trim().isNotEmpty ?? false)
      'A/C: ${tpl.bankAccountNo!.trim()}',
    if (tpl.bankIfsc?.trim().isNotEmpty ?? false) 'IFSC: ${tpl.bankIfsc!.trim()}',
    if (tpl.bankBranch?.trim().isNotEmpty ?? false)
      'Branch: ${tpl.bankBranch!.trim()}',
  ];

  final roundOffRaw = invoice.netAmount -
      (taxableValue + invoice.taxAmount + invoice.additionalChargesTotal);
  final roundOff = roundOffRaw.abs() < 1.0 ? roundOffRaw : 0.0;

  final irnText = !hasIrn
      ? ''
      : isSandbox
          ? 'IRN: ${invoice.irn}\nSANDBOX - Simulation only, NOT a valid NIC IRN'
          : 'IRN: ${invoice.irn}';

  final fieldValues = <String, String>{
    'company.name': companyName,
    'company.gstin':
        companyGstin?.trim().isNotEmpty == true ? 'GSTIN: ${companyGstin!.trim()}' : 'GSTIN: -',
    'company.address': companyAddress?.trim() ?? '',
    'company.phone':
        companyPhone?.trim().isNotEmpty == true ? 'Ph: ${companyPhone!.trim()}' : '',
    'company.email': companyEmail?.trim() ?? '',
    'doc.title': title,
    'doc.number': 'Bill No: ${invoice.invoiceNo}',
    'doc.date': 'Date: $dateStr',
    'doc.dueDate': 'Due Date: $dueStr',
    'doc.mode':
        '${invoice.invoiceType} | ${invoice.taxAmount > 0 ? 'GST' : 'Non-GST'}${invoice.isReverseCharge ? ' | RCM' : ''}',
    'doc.irn': irnText,
    'party.name': 'Bill To: ${invoice.partyName}',
    'party.gstin': party != null && party.gstin.trim().isNotEmpty
        ? 'GSTIN: ${party.gstin.trim()}'
        : '',
    'party.address': [
      if (party?.address.trim().isNotEmpty ?? false) party!.address.trim(),
      if (party?.city?.trim().isNotEmpty ?? false) party!.city!.trim(),
    ].join(', '),
    'party.phone': party != null && party.mobileNo.trim().isNotEmpty
        ? 'Ph: ${party.mobileNo.trim()}'
        : '',
    'totals.taxable': 'Taxable Value: INR ${taxableValue.toStringAsFixed(2)}',
    'totals.discount': 'Discount: INR ${invoice.discountAmount.toStringAsFixed(2)}',
    'totals.cgst': isInterState
        ? 'CGST: INR 0.00'
        : 'CGST: INR ${cgst.toStringAsFixed(2)}',
    'totals.sgst': isInterState
        ? 'SGST: INR 0.00'
        : 'SGST: INR ${sgst.toStringAsFixed(2)}',
    'totals.igst': isInterState
        ? 'IGST: INR ${igst.toStringAsFixed(2)}'
        : 'IGST: INR 0.00',
    'totals.cess': 'Cess: INR ${invoice.cessAmount.toStringAsFixed(2)}',
    'totals.roundOff': 'Round Off: INR ${roundOff.toStringAsFixed(2)}',
    'totals.grandTotal': 'Grand Total: INR ${invoice.netAmount.toStringAsFixed(2)}',
    'totals.previousBalance': previousBalance != null
        ? 'Prev Bal: INR ${previousBalance.toStringAsFixed(2)} | Net Payable: INR ${payable.toStringAsFixed(2)}'
        : 'Net Payable: INR ${invoice.netAmount.toStringAsFixed(2)}',
    'totals.amountInWords': 'In Words: ${amountToIndianWords(invoice.netAmount)}',
    'bank.details': bankParts.isNotEmpty ? bankParts.join('\n') : '',
    'notes.header': tpl.headerNote?.trim() ?? '',
    'notes.footer': tpl.footerNote?.trim() ?? '',
    'notes.terms': tpl.termsAndConditions?.trim() ?? '',
    'sign.label':
        'For $companyName\n${tpl.signatoryLabel.trim().isEmpty ? 'Authorised Signatory' : tpl.signatoryLabel.trim()}',
  };

  const mandatoryGstKeys = {
    'company.gstin',
    'doc.number',
    'doc.date',
    'totals.taxable',
    'totals.grandTotal',
  };

  final renderedKeys = <String>{};
  var renderedItemsTable = false;
  var renderedSandboxNotice = !isSandbox;

  final widgets = <pw.Widget>[];

  for (final el in layout.elements) {
    final fk = el.fieldKey?.trim() ?? '';
    final isMandatoryElement = isGstInvoice &&
        (el.lockedMandatoryGst ||
            el.type == CanvasElementType.table ||
            mandatoryGstKeys.contains(fk) ||
            fk == 'totals.cgst' ||
            fk == 'totals.sgst' ||
            fk == 'totals.igst');
    if (!el.visible && !isMandatoryElement) continue;

    if (fk.isNotEmpty) renderedKeys.add(fk);
    if (fk == 'doc.irn' && isSandbox) {
      renderedSandboxNotice = true;
    }

    final left = el.xMm * PdfPageFormat.mm;
    final top = el.yMm * PdfPageFormat.mm;
    final width = el.wMm * PdfPageFormat.mm;
    final height = el.hMm * PdfPageFormat.mm;

    late final pw.Widget child;
    switch (el.type) {
      case CanvasElementType.box:
        child = pw.Container(
          width: width,
          height: height,
          decoration: pw.BoxDecoration(
            color: el.bgColorHex != null ? _parsePdfColor(el.bgColorHex) : null,
            border: el.borderWidthPt > 0
                ? pw.Border.all(
                    color: _parsePdfColor(el.borderColorHex, PdfColors.grey400),
                    width: el.borderWidthPt,
                  )
                : null,
          ),
        );
        break;
      case CanvasElementType.line:
        child = pw.Container(
          width: width,
          height: height,
          color: _parsePdfColor(el.colorHex, PdfColors.grey500),
        );
        break;
      case CanvasElementType.logo:
        child = pw.SizedBox(
          width: width,
          height: height,
          child: logoImage != null
              ? pw.Image(logoImage, fit: pw.BoxFit.contain)
              : pw.SizedBox.shrink(),
        );
        break;
      case CanvasElementType.upiQr:
        final upi = companyUpiId?.trim() ?? '';
        child = pw.SizedBox(
          width: width,
          height: height,
          child: upi.isNotEmpty
              ? pw.BarcodeWidget(
                  barcode: pw.Barcode.qrCode(),
                  data:
                      'upi://pay?pa=$upi&pn=${Uri.encodeComponent(companyName)}&am=${qrAmount.toStringAsFixed(2)}&cu=INR&tn=${Uri.encodeComponent(invoice.invoiceNo)}',
                )
              : pw.SizedBox.shrink(),
        );
        break;
      case CanvasElementType.table:
        renderedItemsTable = true;
        child = _buildCanvasInvoiceTable(
          el,
          width: width,
          height: height,
          invoice: invoice,
          isGstInvoice: isGstInvoice,
          productHsnById: productHsnById,
          productMrpById: productMrpById,
        );
        break;
      case CanvasElementType.field:
      case CanvasElementType.text:
        var text = el.type == CanvasElementType.field
            ? (fieldValues[fk] ?? el.staticText ?? '')
            : (el.staticText ?? '');
        if (el.type == CanvasElementType.field &&
            fk == 'doc.title' &&
            tpl.useCustomTitle) {
          text = title;
        }
        final isSandboxBanner =
            fk == 'doc.irn' && isSandbox && text.contains('SANDBOX');
        child = pw.Container(
          width: width,
          height: height,
          alignment: _pwBoxAlign(el.align),
          padding: (el.borderWidthPt > 0 || el.bgColorHex != null)
              ? const pw.EdgeInsets.symmetric(horizontal: 3, vertical: 2)
              : pw.EdgeInsets.zero,
          decoration: (el.bgColorHex != null || el.borderWidthPt > 0)
              ? pw.BoxDecoration(
                  color: el.bgColorHex != null
                      ? _parsePdfColor(el.bgColorHex)
                      : null,
                  border: el.borderWidthPt > 0
                      ? pw.Border.all(
                          color: _parsePdfColor(
                              el.borderColorHex, PdfColors.grey400),
                          width: el.borderWidthPt,
                        )
                      : null,
                )
              : null,
          child: pw.Text(
            text,
            textAlign: _pwAlign(el.align),
            style: pw.TextStyle(
              fontSize: el.fontSizePt,
              fontWeight:
                  (el.isBold || isSandboxBanner) ? pw.FontWeight.bold : pw.FontWeight.normal,
              fontStyle: el.isItalic ? pw.FontStyle.italic : pw.FontStyle.normal,
              color: isSandboxBanner
                  ? PdfColors.red800
                  : _parsePdfColor(el.colorHex, PdfColors.black),
            ),
          ),
        );
        break;
    }

    widgets.add(pw.Positioned(left: left, top: top, child: child));
  }

  // Statutory GST fallback strip if tampered canvas JSON deleted required elements
  if (isGstInvoice) {
    final hasRequiredTaxBreakup = isInterState
        ? renderedKeys.contains('totals.igst')
        : (renderedKeys.contains('totals.cgst') &&
            renderedKeys.contains('totals.sgst'));
    final missingGst = !renderedItemsTable ||
        !hasRequiredTaxBreakup ||
        mandatoryGstKeys.any((k) => !renderedKeys.contains(k));
    if (missingGst) {
      final taxLine = isInterState
          ? 'IGST: INR ${igst.toStringAsFixed(2)}'
          : 'CGST: INR ${cgst.toStringAsFixed(2)} | SGST: INR ${sgst.toStringAsFixed(2)}';
      final hsnSummary = invoice.items
          .map((i) => productHsnById[i.productId]?.trim() ?? '')
          .where((h) => h.isNotEmpty)
          .toSet()
          .join(', ');
      final lines = <String>[
        'STATUTORY GST DETAILS - ${fieldValues['company.gstin']} | Bill: ${invoice.invoiceNo} | Date: $dateStr',
        if (hsnSummary.isNotEmpty) 'HSN: $hsnSummary',
        'Taxable: INR ${taxableValue.toStringAsFixed(2)} | $taxLine | Grand Total: INR ${invoice.netAmount.toStringAsFixed(2)}',
      ];
      widgets.add(
        pw.Positioned(
          left: 4 * PdfPageFormat.mm,
          top: (spec.heightMm - 16) * PdfPageFormat.mm,
          child: pw.Container(
            width: (spec.widthMm - 8) * PdfPageFormat.mm,
            padding: const pw.EdgeInsets.all(4),
            decoration: pw.BoxDecoration(
              color: PdfColors.grey100,
              border: pw.Border.all(color: PdfColors.grey600, width: 0.6),
            ),
            child: pw.Text(
              lines.join('\n'),
              style: pw.TextStyle(fontSize: 7, fontWeight: pw.FontWeight.bold),
            ),
          ),
        ),
      );
    }
  }

  if (isSandbox && !renderedSandboxNotice) {
    widgets.add(
      pw.Positioned(
        left: 4 * PdfPageFormat.mm,
        top: (spec.heightMm - 6) * PdfPageFormat.mm,
        child: pw.Text(
          'SANDBOX - Simulation only, NOT a valid NIC IRN',
          style: pw.TextStyle(
            fontSize: 7,
            fontWeight: pw.FontWeight.bold,
            color: PdfColors.red800,
          ),
        ),
      ),
    );
  }

  doc.addPage(
    pw.Page(
      pageFormat: _pageFormatFor(spec),
      build: (_) => pw.SizedBox(
        width: spec.widthMm * PdfPageFormat.mm,
        height: spec.heightMm * PdfPageFormat.mm,
        child: pw.Stack(children: widgets),
      ),
    ),
  );

  return doc.save();
}

pw.Widget _buildCanvasInvoiceTable(
  CanvasElement el, {
  required double width,
  required double height,
  required InvoiceDto invoice,
  required bool isGstInvoice,
  required Map<int, String> productHsnById,
  required Map<int, double> productMrpById,
}) {
  final rawCols = (el.tableColumns == null || el.tableColumns!.isEmpty)
      ? CanvasStarterTemplates.defaultBillColumns()
      : el.tableColumns!;

  // Ensure HSN column stays visible on GST Tax Invoices
  var visibleCols = rawCols
      .map((c) => (isGstInvoice && c.key == 'hsn') ? c.copyWith(visible: true) : c)
      .where((c) => c.visible)
      .toList();
  if (isGstInvoice && !visibleCols.any((c) => c.key == 'hsn')) {
    visibleCols = [
      ...visibleCols,
      const CanvasTableColumn(key: 'hsn', label: 'HSN', widthWeight: 1.0),
    ];
  }
  if (visibleCols.isEmpty) {
    visibleCols = CanvasStarterTemplates.defaultBillColumns();
  }

  final accent = _parsePdfColor(el.borderColorHex, PdfColors.blueGrey800);
  final columnWidths = <int, pw.TableColumnWidth>{
    for (var i = 0; i < visibleCols.length; i++)
      i: pw.FlexColumnWidth(visibleCols[i].widthWeight),
  };

  String cellValue(CanvasTableColumn col, int idx, InvoiceItemDto item) {
    switch (col.key) {
      case 'sr':
        return '${idx + 1}';
      case 'item':
        final meta = <String>[];
        if (item.batchNo?.trim().isNotEmpty ?? false) {
          meta.add('B:${item.batchNo!.trim()}');
        }
        if (item.expiryDate != null) {
          meta.add('Exp:${_fmtDdMmYyyy(item.expiryDate!)}');
        }
        return meta.isEmpty ? item.productName : '${item.productName}\n(${meta.join(', ')})';
      case 'hsn':
        final h = productHsnById[item.productId]?.trim() ?? '';
        return h.isEmpty ? '-' : h;
      case 'qty':
        return item.freeQuantity > 0
            ? '${_fmtQty(item.quantity)}+${_fmtQty(item.freeQuantity)}'
            : _fmtQty(item.quantity);
      case 'mrp':
        final mrp = productMrpById[item.productId];
        return mrp != null && mrp > 0 ? mrp.toStringAsFixed(2) : '-';
      case 'rate':
        return item.rate.toStringAsFixed(2);
      case 'discount':
        return item.discount.toStringAsFixed(2);
      case 'gst':
        return '${item.gstPercent.toStringAsFixed(0)}%';
      case 'cess':
        return item.cessAmount.toStringAsFixed(2);
      case 'amount':
      default:
        return item.amount.toStringAsFixed(2);
    }
  }

  return pw.Container(
    width: width,
    height: height,
    decoration: pw.BoxDecoration(
      border: pw.Border.all(
        color: accent,
        width: el.borderWidthPt > 0 ? el.borderWidthPt : 0.5,
      ),
    ),
    child: pw.Table(
      columnWidths: columnWidths,
      border: pw.TableBorder.symmetric(
        inside: const pw.BorderSide(color: PdfColors.grey300, width: 0.4),
      ),
      children: [
        pw.TableRow(
          decoration: pw.BoxDecoration(color: accent),
          children: visibleCols
              .map(
                (c) => pw.Padding(
                  padding: const pw.EdgeInsets.symmetric(horizontal: 4, vertical: 4),
                  child: pw.Text(
                    c.label,
                    textAlign: _pwAlign(c.align),
                    style: pw.TextStyle(
                      fontSize: el.fontSizePt,
                      fontWeight: pw.FontWeight.bold,
                      color: PdfColors.white,
                    ),
                  ),
                ),
              )
              .toList(),
        ),
        for (var i = 0; i < invoice.items.length; i++)
          pw.TableRow(
            children: visibleCols
                .map(
                  (c) => pw.Padding(
                    padding:
                        const pw.EdgeInsets.symmetric(horizontal: 4, vertical: 3.5),
                    child: pw.Text(
                      cellValue(c, i, invoice.items[i]),
                      textAlign: _pwAlign(c.align),
                      style: pw.TextStyle(fontSize: el.fontSizePt - 0.5),
                    ),
                  ),
                )
                .toList(),
          ),
      ],
    ),
  );
}

/// Generates a 1:1 vector PDF for any Accounting Voucher
/// (`Receipt`, `Payment`, `Contra`, `Journal`).
Future<Uint8List> buildVoucherPdf({
  required VoucherResponseDto voucher,
  required String companyName,
  String? companyGstin,
  String? companyAddress,
  Map<int, String> accountNamesById = const {},
  BillPrintTemplateDto? template,
}) async {
  final tpl = template ?? BillPrintTemplateDto.createDefault();
  final docType = CanvasDocType.fromVoucherType(voucher.voucherType);
  final configured = tpl.canvasLayouts?[docType.apiKey];
  final layout = (configured != null && configured.useCustomCanvas)
      ? configured
      : CanvasStarterTemplates.buildStarter(
          docType,
          paperSize: tpl.defaultPaperSize,
          accentColorHex: tpl.accentColorHex,
        );

  final spec = layout.paperSpec;
  final doc = pw.Document();
  final logoImage = _decodeLogo(tpl);

  final dateStr = _fmtDdMmYyyy(voucher.voucherDate);
  final totalDebit = voucher.lines.fold<double>(0, (s, l) => s + l.debit);
  final totalCredit = voucher.lines.fold<double>(0, (s, l) => s + l.credit);
  final effectiveAmount = totalDebit > 0 ? totalDebit : totalCredit;

  final instBits = <String>[
    if (voucher.instrumentType?.trim().isNotEmpty ?? false)
      'Mode: ${voucher.instrumentType!.trim()}',
    if (voucher.instrumentNo?.trim().isNotEmpty ?? false)
      'Ref: ${voucher.instrumentNo!.trim()}',
    if (voucher.instrumentDate != null)
      'Inst Date: ${_fmtDdMmYyyy(voucher.instrumentDate!)}',
    if (voucher.clearingDate != null)
      'Cleared: ${_fmtDdMmYyyy(voucher.clearingDate!)}',
  ];

  final fieldValues = <String, String>{
    'company.name': companyName,
    'company.gstin':
        companyGstin?.trim().isNotEmpty == true ? 'GSTIN: ${companyGstin!.trim()}' : '',
    'company.address': companyAddress?.trim() ?? '',
    'doc.title': '${voucher.voucherType.toUpperCase()} VOUCHER',
    'voucher.no': 'Voucher No: ${voucher.voucherNo}',
    'voucher.date': 'Date: $dateStr',
    'voucher.type': 'Type: ${voucher.voucherType}',
    'voucher.status': 'Status: ${voucher.status}',
    'voucher.narration': 'Narration: ${voucher.narration}',
    'voucher.instrument': instBits.join('  |  '),
    'voucher.totalDebit': 'Total Debit: INR ${totalDebit.toStringAsFixed(2)}',
    'voucher.totalCredit': 'Total Credit: INR ${totalCredit.toStringAsFixed(2)}',
    'voucher.amountInWords': 'In Words: ${amountToIndianWords(effectiveAmount)}',
    'sign.preparedBy': 'Prepared By',
    'sign.approvedBy': 'Approved By',
    'sign.receiver': 'Receiver Signature',
  };

  final widgets = <pw.Widget>[];

  for (final el in layout.elements) {
    if (!el.visible) continue;
    final left = el.xMm * PdfPageFormat.mm;
    final top = el.yMm * PdfPageFormat.mm;
    final width = el.wMm * PdfPageFormat.mm;
    final height = el.hMm * PdfPageFormat.mm;

    late final pw.Widget child;
    switch (el.type) {
      case CanvasElementType.box:
        child = pw.Container(
          width: width,
          height: height,
          decoration: pw.BoxDecoration(
            color: el.bgColorHex != null ? _parsePdfColor(el.bgColorHex) : null,
            border: el.borderWidthPt > 0
                ? pw.Border.all(
                    color: _parsePdfColor(el.borderColorHex, PdfColors.grey400),
                    width: el.borderWidthPt,
                  )
                : null,
          ),
        );
        break;
      case CanvasElementType.line:
        child = pw.Container(
          width: width,
          height: height,
          color: _parsePdfColor(el.colorHex, PdfColors.grey500),
        );
        break;
      case CanvasElementType.logo:
        child = pw.SizedBox(
          width: width,
          height: height,
          child: logoImage != null
              ? pw.Image(logoImage, fit: pw.BoxFit.contain)
              : pw.SizedBox.shrink(),
        );
        break;
      case CanvasElementType.upiQr:
        child = pw.SizedBox(width: width, height: height);
        break;
      case CanvasElementType.table:
        child = _buildVoucherTable(
          el,
          width: width,
          height: height,
          voucher: voucher,
          accountNamesById: accountNamesById,
        );
        break;
      case CanvasElementType.field:
      case CanvasElementType.text:
        final fk = el.fieldKey?.trim() ?? '';
        final text = el.type == CanvasElementType.field
            ? (fieldValues[fk] ?? el.staticText ?? '')
            : (el.staticText ?? '');
        child = pw.Container(
          width: width,
          height: height,
          alignment: _pwBoxAlign(el.align),
          padding: (el.borderWidthPt > 0 || el.bgColorHex != null)
              ? const pw.EdgeInsets.symmetric(horizontal: 4, vertical: 2)
              : pw.EdgeInsets.zero,
          decoration: (el.bgColorHex != null || el.borderWidthPt > 0)
              ? pw.BoxDecoration(
                  color: el.bgColorHex != null
                      ? _parsePdfColor(el.bgColorHex)
                      : null,
                  border: el.borderWidthPt > 0
                      ? pw.Border.all(
                          color: _parsePdfColor(
                              el.borderColorHex, PdfColors.grey400),
                          width: el.borderWidthPt,
                        )
                      : null,
                )
              : null,
          child: pw.Text(
            text,
            textAlign: _pwAlign(el.align),
            style: pw.TextStyle(
              fontSize: el.fontSizePt,
              fontWeight: el.isBold ? pw.FontWeight.bold : pw.FontWeight.normal,
              fontStyle: el.isItalic ? pw.FontStyle.italic : pw.FontStyle.normal,
              color: _parsePdfColor(el.colorHex, PdfColors.black),
            ),
          ),
        );
        break;
    }

    widgets.add(pw.Positioned(left: left, top: top, child: child));
  }

  doc.addPage(
    pw.Page(
      pageFormat: _pageFormatFor(spec),
      build: (_) => pw.SizedBox(
        width: spec.widthMm * PdfPageFormat.mm,
        height: spec.heightMm * PdfPageFormat.mm,
        child: pw.Stack(children: widgets),
      ),
    ),
  );

  return doc.save();
}

pw.Widget _buildVoucherTable(
  CanvasElement el, {
  required double width,
  required double height,
  required VoucherResponseDto voucher,
  required Map<int, String> accountNamesById,
}) {
  final rawCols = (el.tableColumns == null || el.tableColumns!.isEmpty)
      ? CanvasStarterTemplates.defaultVoucherColumns()
      : el.tableColumns!;
  final cols = rawCols.where((c) => c.visible).toList();
  final activeCols =
      cols.isEmpty ? CanvasStarterTemplates.defaultVoucherColumns() : cols;

  final accent = _parsePdfColor(el.borderColorHex, PdfColors.blueGrey800);
  final columnWidths = <int, pw.TableColumnWidth>{
    for (var i = 0; i < activeCols.length; i++)
      i: pw.FlexColumnWidth(activeCols[i].widthWeight),
  };

  String cellVal(CanvasTableColumn col, VoucherLineDto line) {
    switch (col.key) {
      case 'account':
        return accountNamesById[line.accountId] ?? 'Account #${line.accountId}';
      case 'remarks':
        return line.remarks;
      case 'debit':
        return line.debit > 0 ? line.debit.toStringAsFixed(2) : '';
      case 'credit':
        return line.credit > 0 ? line.credit.toStringAsFixed(2) : '';
      default:
        return '';
    }
  }

  return pw.Container(
    width: width,
    height: height,
    decoration: pw.BoxDecoration(
      border: pw.Border.all(
        color: accent,
        width: el.borderWidthPt > 0 ? el.borderWidthPt : 0.5,
      ),
    ),
    child: pw.Table(
      columnWidths: columnWidths,
      border: pw.TableBorder.symmetric(
        inside: const pw.BorderSide(color: PdfColors.grey300, width: 0.4),
      ),
      children: [
        pw.TableRow(
          decoration: pw.BoxDecoration(color: accent),
          children: activeCols
              .map(
                (c) => pw.Padding(
                  padding: const pw.EdgeInsets.symmetric(horizontal: 4, vertical: 4),
                  child: pw.Text(
                    c.label,
                    textAlign: _pwAlign(c.align),
                    style: pw.TextStyle(
                      fontSize: el.fontSizePt,
                      fontWeight: pw.FontWeight.bold,
                      color: PdfColors.white,
                    ),
                  ),
                ),
              )
              .toList(),
        ),
        for (final line in voucher.lines)
          pw.TableRow(
            children: activeCols
                .map(
                  (c) => pw.Padding(
                    padding:
                        const pw.EdgeInsets.symmetric(horizontal: 4, vertical: 3.5),
                    child: pw.Text(
                      cellVal(c, line),
                      textAlign: _pwAlign(c.align),
                      style: pw.TextStyle(fontSize: el.fontSizePt - 0.5),
                    ),
                  ),
                )
                .toList(),
          ),
      ],
    ),
  );
}
