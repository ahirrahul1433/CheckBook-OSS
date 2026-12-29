/// Document types supported by the Free-Canvas X/Y Print Designer.
enum CanvasDocType {
  salesInvoice('SalesInvoice', 'Sales Invoice', isVoucher: false, supportsMandatoryGst: true),
  purchaseInvoice('PurchaseInvoice', 'Purchase Invoice', isVoucher: false, supportsMandatoryGst: true),
  salesReturn('SalesReturn', 'Credit Note (Sales Return)', isVoucher: false, supportsMandatoryGst: true),
  purchaseReturn('PurchaseReturn', 'Debit Note (Purchase Return)', isVoucher: false, supportsMandatoryGst: true),
  posBill('PosBill', 'POS Bill', isVoucher: false, supportsMandatoryGst: true),
  receiptVoucher('ReceiptVoucher', 'Receipt Voucher', isVoucher: true, supportsMandatoryGst: false),
  paymentVoucher('PaymentVoucher', 'Payment Voucher', isVoucher: true, supportsMandatoryGst: false),
  contraVoucher('ContraVoucher', 'Contra Voucher', isVoucher: true, supportsMandatoryGst: false),
  journalVoucher('JournalVoucher', 'Journal Voucher', isVoucher: true, supportsMandatoryGst: false);

  const CanvasDocType(
    this.apiKey,
    this.label, {
    required this.isVoucher,
    required this.supportsMandatoryGst,
  });

  final String apiKey;
  final String label;
  final bool isVoucher;
  final bool supportsMandatoryGst;

  static CanvasDocType? tryParse(String? raw) {
    if (raw == null || raw.trim().isEmpty) return null;
    final norm = raw.trim().toLowerCase();
    for (final v in CanvasDocType.values) {
      if (v.apiKey.toLowerCase() == norm) return v;
    }
    return null;
  }

  static CanvasDocType fromInvoiceType(
    String invoiceType, {
    bool isThermal80mm = false,
  }) {
    if (isThermal80mm) return CanvasDocType.posBill;
    switch (invoiceType.trim().toLowerCase()) {
      case 'purchase':
        return CanvasDocType.purchaseInvoice;
      case 'salesreturn':
        return CanvasDocType.salesReturn;
      case 'purchasereturn':
        return CanvasDocType.purchaseReturn;
      default:
        return CanvasDocType.salesInvoice;
    }
  }

  static CanvasDocType fromVoucherType(String voucherType) {
    switch (voucherType.trim().toLowerCase()) {
      case 'payment':
        return CanvasDocType.paymentVoucher;
      case 'contra':
        return CanvasDocType.contraVoucher;
      case 'journal':
        return CanvasDocType.journalVoucher;
      default:
        return CanvasDocType.receiptVoucher;
    }
  }
}

/// Physical paper dimensions in millimeters (`1 mm = 2.83464567 pt`).
class CanvasPaperSpec {
  const CanvasPaperSpec({
    required this.apiValue,
    required this.label,
    required this.widthMm,
    required this.heightMm,
  });

  final String apiValue;
  final String label;
  final double widthMm;
  final double heightMm;

  static const CanvasPaperSpec a4 = CanvasPaperSpec(
    apiValue: 'A4',
    label: 'A4 (210 × 297 mm)',
    widthMm: 210,
    heightMm: 297,
  );

  static const CanvasPaperSpec a5 = CanvasPaperSpec(
    apiValue: 'A5',
    label: 'A5 (148 × 210 mm)',
    widthMm: 148,
    heightMm: 210,
  );

  static const CanvasPaperSpec thermal80mm = CanvasPaperSpec(
    apiValue: 'Thermal80mm',
    label: '80mm Roll (80 × 200 mm)',
    widthMm: 80,
    heightMm: 200,
  );

  static const List<CanvasPaperSpec> all = [a4, a5, thermal80mm];

  static CanvasPaperSpec fromPaperSize(String? raw) {
    switch ((raw ?? 'A4').trim().toLowerCase()) {
      case 'a5':
        return a5;
      case 'thermal80mm':
      case '80mm':
        return thermal80mm;
      default:
        return a4;
    }
  }
}

enum CanvasElementType {
  text('text', 'Text'),
  field('field', 'Dynamic Field'),
  table('table', 'Items / Lines Table'),
  logo('logo', 'Company Logo'),
  upiQr('upiQr', 'UPI QR Code'),
  line('line', 'Line'),
  box('box', 'Box / Frame');

  const CanvasElementType(this.apiValue, this.label);

  final String apiValue;
  final String label;

  static CanvasElementType fromApi(String? raw) {
    final norm = (raw ?? 'text').trim().toLowerCase();
    for (final v in CanvasElementType.values) {
      if (v.apiValue.toLowerCase() == norm) return v;
    }
    return CanvasElementType.text;
  }
}

class CanvasTableColumn {
  const CanvasTableColumn({
    required this.key,
    required this.label,
    this.widthWeight = 1.0,
    this.visible = true,
    this.align = 'left',
  });

  final String key;
  final String label;
  final double widthWeight;
  final bool visible;
  final String align;

  CanvasTableColumn copyWith({
    String? key,
    String? label,
    double? widthWeight,
    bool? visible,
    String? align,
  }) {
    return CanvasTableColumn(
      key: key ?? this.key,
      label: label ?? this.label,
      widthWeight: widthWeight ?? this.widthWeight,
      visible: visible ?? this.visible,
      align: align ?? this.align,
    );
  }

  factory CanvasTableColumn.fromJson(Map<String, dynamic> json) {
    return CanvasTableColumn(
      key: json['key'] as String? ?? '',
      label: json['label'] as String? ?? '',
      widthWeight: (json['widthWeight'] as num?)?.toDouble() ?? 1.0,
      visible: json['visible'] as bool? ?? true,
      align: json['align'] as String? ?? 'left',
    );
  }

  Map<String, dynamic> toJson() => {
        'key': key,
        'label': label,
        'widthWeight': widthWeight,
        'visible': visible,
        'align': align,
      };
}

class CanvasElement {
  const CanvasElement({
    required this.id,
    required this.type,
    required this.label,
    this.fieldKey,
    this.staticText,
    required this.xMm,
    required this.yMm,
    required this.wMm,
    required this.hMm,
    this.fontSizePt = 10.0,
    this.isBold = false,
    this.isItalic = false,
    this.align = 'left',
    this.colorHex = '#111827',
    this.bgColorHex,
    this.borderWidthPt = 0.0,
    this.borderColorHex,
    this.visible = true,
    this.lockedMandatoryGst = false,
    this.tableColumns,
  });

  final String id;
  final CanvasElementType type;
  final String label;
  final String? fieldKey;
  final String? staticText;
  final double xMm;
  final double yMm;
  final double wMm;
  final double hMm;
  final double fontSizePt;
  final bool isBold;
  final bool isItalic;
  final String align;
  final String colorHex;
  final String? bgColorHex;
  final double borderWidthPt;
  final String? borderColorHex;
  final bool visible;
  final bool lockedMandatoryGst;
  final List<CanvasTableColumn>? tableColumns;

  CanvasElement copyWith({
    String? id,
    CanvasElementType? type,
    String? label,
    String? fieldKey,
    bool clearFieldKey = false,
    String? staticText,
    bool clearStaticText = false,
    double? xMm,
    double? yMm,
    double? wMm,
    double? hMm,
    double? fontSizePt,
    bool? isBold,
    bool? isItalic,
    String? align,
    String? colorHex,
    String? bgColorHex,
    bool clearBgColorHex = false,
    double? borderWidthPt,
    String? borderColorHex,
    bool clearBorderColorHex = false,
    bool? visible,
    bool? lockedMandatoryGst,
    List<CanvasTableColumn>? tableColumns,
  }) {
    return CanvasElement(
      id: id ?? this.id,
      type: type ?? this.type,
      label: label ?? this.label,
      fieldKey: clearFieldKey ? null : (fieldKey ?? this.fieldKey),
      staticText: clearStaticText ? null : (staticText ?? this.staticText),
      xMm: xMm ?? this.xMm,
      yMm: yMm ?? this.yMm,
      wMm: wMm ?? this.wMm,
      hMm: hMm ?? this.hMm,
      fontSizePt: fontSizePt ?? this.fontSizePt,
      isBold: isBold ?? this.isBold,
      isItalic: isItalic ?? this.isItalic,
      align: align ?? this.align,
      colorHex: colorHex ?? this.colorHex,
      bgColorHex: clearBgColorHex ? null : (bgColorHex ?? this.bgColorHex),
      borderWidthPt: borderWidthPt ?? this.borderWidthPt,
      borderColorHex:
          clearBorderColorHex ? null : (borderColorHex ?? this.borderColorHex),
      visible: lockedMandatoryGst == true ? true : (visible ?? this.visible),
      lockedMandatoryGst: lockedMandatoryGst ?? this.lockedMandatoryGst,
      tableColumns: tableColumns ?? this.tableColumns,
    );
  }

  factory CanvasElement.fromJson(Map<String, dynamic> json) {
    final locked = json['lockedMandatoryGst'] as bool? ?? false;
    final rawCols = json['tableColumns'] as List<dynamic>?;
    return CanvasElement(
      id: json['id'] as String? ?? '',
      type: CanvasElementType.fromApi(json['type'] as String?),
      label: json['label'] as String? ?? '',
      fieldKey: json['fieldKey'] as String?,
      staticText: json['staticText'] as String?,
      xMm: (json['xMm'] as num?)?.toDouble() ?? 0,
      yMm: (json['yMm'] as num?)?.toDouble() ?? 0,
      wMm: (json['wMm'] as num?)?.toDouble() ?? 40,
      hMm: (json['hMm'] as num?)?.toDouble() ?? 6,
      fontSizePt: (json['fontSizePt'] as num?)?.toDouble() ?? 10,
      isBold: json['isBold'] as bool? ?? false,
      isItalic: json['isItalic'] as bool? ?? false,
      align: json['align'] as String? ?? 'left',
      colorHex: json['colorHex'] as String? ?? '#111827',
      bgColorHex: json['bgColorHex'] as String?,
      borderWidthPt: (json['borderWidthPt'] as num?)?.toDouble() ?? 0,
      borderColorHex: json['borderColorHex'] as String?,
      visible: locked ? true : (json['visible'] as bool? ?? true),
      lockedMandatoryGst: locked,
      tableColumns: rawCols
          ?.map((e) => CanvasTableColumn.fromJson(e as Map<String, dynamic>))
          .toList(),
    );
  }

  Map<String, dynamic> toJson() => {
        'id': id,
        'type': type.apiValue,
        'label': label,
        if (fieldKey != null) 'fieldKey': fieldKey,
        if (staticText != null) 'staticText': staticText,
        'xMm': double.parse(xMm.toStringAsFixed(2)),
        'yMm': double.parse(yMm.toStringAsFixed(2)),
        'wMm': double.parse(wMm.toStringAsFixed(2)),
        'hMm': double.parse(hMm.toStringAsFixed(2)),
        'fontSizePt': double.parse(fontSizePt.toStringAsFixed(2)),
        'isBold': isBold,
        'isItalic': isItalic,
        'align': align,
        'colorHex': colorHex,
        if (bgColorHex != null) 'bgColorHex': bgColorHex,
        'borderWidthPt': double.parse(borderWidthPt.toStringAsFixed(2)),
        if (borderColorHex != null) 'borderColorHex': borderColorHex,
        'visible': lockedMandatoryGst ? true : visible,
        'lockedMandatoryGst': lockedMandatoryGst,
        if (tableColumns != null)
          'tableColumns': tableColumns!.map((c) => c.toJson()).toList(),
      };
}

class CanvasPrintLayout {
  const CanvasPrintLayout({
    required this.docType,
    this.useCustomCanvas = false,
    this.paperSize = 'A4',
    this.marginMm = 8.0,
    this.gridSizeMm = 2.0,
    this.snapToGrid = true,
    required this.elements,
  });

  final String docType;
  final bool useCustomCanvas;
  final String paperSize;
  final double marginMm;
  final double gridSizeMm;
  final bool snapToGrid;
  final List<CanvasElement> elements;

  CanvasPaperSpec get paperSpec => CanvasPaperSpec.fromPaperSize(paperSize);

  CanvasPrintLayout copyWith({
    String? docType,
    bool? useCustomCanvas,
    String? paperSize,
    double? marginMm,
    double? gridSizeMm,
    bool? snapToGrid,
    List<CanvasElement>? elements,
  }) {
    return CanvasPrintLayout(
      docType: docType ?? this.docType,
      useCustomCanvas: useCustomCanvas ?? this.useCustomCanvas,
      paperSize: paperSize ?? this.paperSize,
      marginMm: marginMm ?? this.marginMm,
      gridSizeMm: gridSizeMm ?? this.gridSizeMm,
      snapToGrid: snapToGrid ?? this.snapToGrid,
      elements: elements ?? this.elements,
    );
  }

  factory CanvasPrintLayout.fromJson(Map<String, dynamic> json) {
    final rawEls = json['elements'] as List<dynamic>? ?? const [];
    return CanvasPrintLayout(
      docType: json['docType'] as String? ?? CanvasDocType.salesInvoice.apiKey,
      useCustomCanvas: json['useCustomCanvas'] as bool? ?? false,
      paperSize: json['paperSize'] as String? ?? 'A4',
      marginMm: (json['marginMm'] as num?)?.toDouble() ?? 8.0,
      gridSizeMm: (json['gridSizeMm'] as num?)?.toDouble() ?? 2.0,
      snapToGrid: json['snapToGrid'] as bool? ?? true,
      elements: rawEls
          .map((e) => CanvasElement.fromJson(e as Map<String, dynamic>))
          .toList(),
    );
  }

  Map<String, dynamic> toJson() => {
        'docType': docType,
        'useCustomCanvas': useCustomCanvas,
        'paperSize': paperSize,
        'marginMm': marginMm,
        'gridSizeMm': gridSizeMm,
        'snapToGrid': snapToGrid,
        'elements': elements.map((e) => e.toJson()).toList(),
      };
}

class CanvasFieldDefinition {
  const CanvasFieldDefinition({
    required this.key,
    required this.label,
    required this.sampleValue,
  });

  final String key;
  final String label;
  final String sampleValue;
}

const List<CanvasFieldDefinition> billFieldCatalog = [
  CanvasFieldDefinition(key: 'company.name', label: 'Company Name', sampleValue: 'Demo Traders'),
  CanvasFieldDefinition(key: 'company.gstin', label: 'Company GSTIN', sampleValue: 'GSTIN: 24AAAAA0000A1Z5'),
  CanvasFieldDefinition(key: 'company.address', label: 'Company Address', sampleValue: '150ft Ring Road, Rajkot, Gujarat'),
  CanvasFieldDefinition(key: 'company.phone', label: 'Company Phone', sampleValue: 'Ph: 9825098250'),
  CanvasFieldDefinition(key: 'company.email', label: 'Company Email', sampleValue: 'accounts@demotraders.example'),
  CanvasFieldDefinition(key: 'doc.title', label: 'Document Title', sampleValue: 'TAX INVOICE'),
  CanvasFieldDefinition(key: 'doc.number', label: 'Bill / Invoice No', sampleValue: 'Bill No: SAL/26-27/0108'),
  CanvasFieldDefinition(key: 'doc.date', label: 'Invoice Date', sampleValue: 'Date: 15/06/2026'),
  CanvasFieldDefinition(key: 'doc.dueDate', label: 'Due Date', sampleValue: 'Due: 30/06/2026'),
  CanvasFieldDefinition(key: 'doc.mode', label: 'Payment / GST Mode', sampleValue: 'Credit | GST'),
  CanvasFieldDefinition(key: 'doc.irn', label: 'e-Invoice IRN / Notice', sampleValue: 'IRN: (When Generated)'),
  CanvasFieldDefinition(key: 'party.name', label: 'Party Name', sampleValue: 'Bill To: Shree Ganesh Traders'),
  CanvasFieldDefinition(key: 'party.gstin', label: 'Party GSTIN', sampleValue: 'GSTIN: 24AABCS1429B1Z1'),
  CanvasFieldDefinition(key: 'party.address', label: 'Party Address / City', sampleValue: 'Rajkot, Gujarat'),
  CanvasFieldDefinition(key: 'party.phone', label: 'Party Phone', sampleValue: 'Ph: 9876543210'),
  CanvasFieldDefinition(key: 'totals.taxable', label: 'Taxable Value', sampleValue: 'Taxable: INR 1,900.00'),
  CanvasFieldDefinition(key: 'totals.cgst', label: 'CGST Total', sampleValue: 'CGST: INR 171.00'),
  CanvasFieldDefinition(key: 'totals.sgst', label: 'SGST Total', sampleValue: 'SGST: INR 171.00'),
  CanvasFieldDefinition(key: 'totals.igst', label: 'IGST Total', sampleValue: 'IGST: INR 0.00'),
  CanvasFieldDefinition(key: 'totals.cess', label: 'Cess Total', sampleValue: 'Cess: INR 0.00'),
  CanvasFieldDefinition(key: 'totals.discount', label: 'Discount Total', sampleValue: 'Discount: INR 100.00'),
  CanvasFieldDefinition(key: 'totals.roundOff', label: 'Round Off', sampleValue: 'Round Off: INR 0.00'),
  CanvasFieldDefinition(key: 'totals.grandTotal', label: 'Grand Total', sampleValue: 'Grand Total: INR 2,242.00'),
  CanvasFieldDefinition(key: 'totals.previousBalance', label: 'Previous & Payable Balance', sampleValue: 'Net Payable: INR 3,742.00'),
  CanvasFieldDefinition(key: 'totals.amountInWords', label: 'Amount in Words', sampleValue: 'Rupees Two Thousand Two Hundred Forty Two Only'),
  CanvasFieldDefinition(key: 'bank.details', label: 'Bank Account Details', sampleValue: 'Bank: HDFC | A/C: 1234567890 | IFSC: HDFC0000123'),
  CanvasFieldDefinition(key: 'notes.header', label: 'Header Note', sampleValue: 'Subject to Rajkot Jurisdiction'),
  CanvasFieldDefinition(key: 'notes.footer', label: 'Footer Note', sampleValue: 'Thank you for your business!'),
  CanvasFieldDefinition(key: 'notes.terms', label: 'Terms & Conditions', sampleValue: 'Goods once sold will not be taken back.'),
  CanvasFieldDefinition(key: 'sign.label', label: 'Authorised Signatory', sampleValue: 'For Demo Traders — Authorised Signatory'),
];

const List<CanvasFieldDefinition> voucherFieldCatalog = [
  CanvasFieldDefinition(key: 'company.name', label: 'Company Name', sampleValue: 'Demo Traders'),
  CanvasFieldDefinition(key: 'company.gstin', label: 'Company GSTIN', sampleValue: 'GSTIN: 24AAAAA0000A1Z5'),
  CanvasFieldDefinition(key: 'company.address', label: 'Company Address', sampleValue: '150ft Ring Road, Rajkot, Gujarat'),
  CanvasFieldDefinition(key: 'doc.title', label: 'Voucher Title', sampleValue: 'RECEIPT VOUCHER'),
  CanvasFieldDefinition(key: 'voucher.no', label: 'Voucher Number', sampleValue: 'Voucher No: REC/26-27/0012'),
  CanvasFieldDefinition(key: 'voucher.date', label: 'Voucher Date', sampleValue: 'Date: 15/06/2026'),
  CanvasFieldDefinition(key: 'voucher.type', label: 'Voucher Type', sampleValue: 'Type: Receipt'),
  CanvasFieldDefinition(key: 'voucher.status', label: 'Voucher Status', sampleValue: 'Status: Posted'),
  CanvasFieldDefinition(key: 'voucher.narration', label: 'Narration', sampleValue: 'Narration: Received against Bill SAL/26-27/0108'),
  CanvasFieldDefinition(key: 'voucher.instrument', label: 'Instrument / Cheque Ref', sampleValue: 'Mode: Bank Transfer | Ref: UTR-88412 | Dt: 15/06/2026'),
  CanvasFieldDefinition(key: 'voucher.totalDebit', label: 'Total Debit', sampleValue: 'Total Debit: INR 2,242.00'),
  CanvasFieldDefinition(key: 'voucher.totalCredit', label: 'Total Credit', sampleValue: 'Total Credit: INR 2,242.00'),
  CanvasFieldDefinition(key: 'voucher.amountInWords', label: 'Amount in Words', sampleValue: 'Rupees Two Thousand Two Hundred Forty Two Only'),
  CanvasFieldDefinition(key: 'sign.preparedBy', label: 'Prepared By', sampleValue: 'Prepared By'),
  CanvasFieldDefinition(key: 'sign.approvedBy', label: 'Approved By', sampleValue: 'Approved By'),
  CanvasFieldDefinition(key: 'sign.receiver', label: 'Receiver Signature', sampleValue: 'Receiver Signature'),
];

List<CanvasFieldDefinition> fieldsForDocType(CanvasDocType docType) =>
    docType.isVoucher ? voucherFieldCatalog : billFieldCatalog;
