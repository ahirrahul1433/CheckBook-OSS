import 'dart:async';

import 'package:flutter/services.dart';
import 'package:material_ui/material_ui.dart';
import 'package:pdf/pdf.dart';
import 'package:printing/printing.dart';
import 'package:url_launcher/url_launcher.dart';

import '../../../app/theme/theme.dart';
import '../../../core/shortcuts/app_shortcuts.dart';
import '../../../core/storage/print_preferences_storage.dart';
import '../../../core/utils/file_save.dart';
import '../../../core/utils/inr_format.dart';
import '../../../core/utils/tabular_export_helper.dart';
import '../../../core/utils/whatsapp_share.dart';
import '../../../core/widgets/smart_date_field.dart';
import '../../parties/domain/party_models.dart';
import '../../sales/domain/invoice_models.dart';
import '../../settings/data/settings_repository.dart';
import '../services/invoice_pdf_service.dart';

typedef InvoicePrintLayoutFn = Future<bool> Function({
  required String name,
  required PdfPageFormat format,
  required LayoutCallback onLayout,
});

typedef ListPrintersFn = Future<List<Printer>> Function();

typedef DirectPrintFn = Future<bool> Function({
  required Printer printer,
  required String name,
  required PdfPageFormat format,
  required LayoutCallback onLayout,
});

typedef LaunchExternalUriFn = Future<bool> Function(Uri uri);

typedef SavePrintFileFn = Future<Uri?> Function({
  required List<int> bytes,
  required String fileName,
  required String mimeType,
  String? dialogTitle,
});

enum PrintOutputMode {
  printer('Printer', Icons.print_outlined),
  screen('Screen', Icons.preview_outlined),
  file('File', Icons.save_alt_outlined),
  whatsapp('WhatsApp', Icons.chat_outlined),
  email('E-Mail', Icons.email_outlined);

  const PrintOutputMode(this.label, this.icon);
  final String label;
  final IconData icon;
}

enum PrintExportFileType {
  pdf('PDF (.pdf)', 'pdf', 'application/pdf'),
  excel('Excel (.xls)', 'xls', 'application/vnd.ms-excel'),
  word('Word (.doc)', 'doc', 'application/msword');

  const PrintExportFileType(this.label, this.extension, this.mimeType);
  final String label;
  final String extension;
  final String mimeType;
}

Future<bool?> showInvoicePrintPreviewDialog({
  required BuildContext context,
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
  InvoicePrintFormat? initialFormat,
  required BillPrintTemplateDto template,
  bool isGstCompany = true,
  InvoicePrintLayoutFn? onPrintLayout,
  ListPrintersFn? listPrintersFn,
  DirectPrintFn? directPrintFn,
  PrintPreferencesStorage? preferencesStorage,
  LaunchExternalUriFn? launchUriFn,
  SavePrintFileFn? saveFileFn,
}) {
  return showDialog<bool>(
    context: context,
    barrierDismissible: true,
    builder: (ctx) => InvoicePrintPreviewDialog(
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
      productUnitsPerBoxById: productUnitsPerBoxById,
      productMrpById: productMrpById,
      previousBalance: previousBalance,
      initialFormat: initialFormat,
      template: template,
      isGstCompany: isGstCompany,
      onPrintLayout: onPrintLayout,
      listPrintersFn: listPrintersFn,
      directPrintFn: directPrintFn,
      preferencesStorage: preferencesStorage,
      launchUriFn: launchUriFn,
      saveFileFn: saveFileFn,
    ),
  );
}

class InvoicePrintPreviewDialog extends StatefulWidget {
  final InvoiceDto invoice;
  final String companyName;
  final String? companyGstin;
  final String? companyAddress;
  final String? companyState;
  final String? companyPhone;
  final String? companyEmail;
  final String? companyUpiId;
  final PartyDto? party;
  final Map<int, String> productHsnById;
  final Map<int, double> productUnitsPerBoxById;
  final Map<int, double> productMrpById;
  final double? previousBalance;
  final InvoicePrintFormat? initialFormat;
  final BillPrintTemplateDto template;
  final bool isGstCompany;
  final InvoicePrintLayoutFn? onPrintLayout;
  final ListPrintersFn? listPrintersFn;
  final DirectPrintFn? directPrintFn;
  final PrintPreferencesStorage? preferencesStorage;
  final LaunchExternalUriFn? launchUriFn;
  final SavePrintFileFn? saveFileFn;

  const InvoicePrintPreviewDialog({
    super.key,
    required this.invoice,
    required this.companyName,
    this.companyGstin,
    this.companyAddress,
    this.companyState,
    this.companyPhone,
    this.companyEmail,
    this.companyUpiId,
    this.party,
    this.productHsnById = const {},
    this.productUnitsPerBoxById = const {},
    this.productMrpById = const {},
    this.previousBalance,
    this.initialFormat,
    required this.template,
    this.isGstCompany = true,
    this.onPrintLayout,
    this.listPrintersFn,
    this.directPrintFn,
    this.preferencesStorage,
    this.launchUriFn,
    this.saveFileFn,
  });

  @override
  State<InvoicePrintPreviewDialog> createState() =>
      _InvoicePrintPreviewDialogState();
}

class _InvoicePrintPreviewDialogState extends State<InvoicePrintPreviewDialog> {
  static const _formatOptions = <({
    InvoicePrintFormat format,
    String label,
    String subtitle,
    IconData icon,
  })>[
    (
      format: InvoicePrintFormat.a5,
      label: 'Half Page (A4 Top)',
      subtitle: 'A4 Top-Half Compact Bill',
      icon: Icons.vertical_align_top_outlined,
    ),
    (
      format: InvoicePrintFormat.a4,
      label: 'Full Page (A4)',
      subtitle: 'Standard A4 Tax Invoice',
      icon: Icons.description_outlined,
    ),
    (
      format: InvoicePrintFormat.thermal80mm,
      label: 'Thermal 80mm',
      subtitle: 'POS Roll Receipt (80mm)',
      icon: Icons.receipt_long_outlined,
    ),
  ];

  late InvoicePrintFormat _format;
  late BillPrintTemplateDto _tpl;
  PrintOutputMode _outputMode = PrintOutputMode.printer;
  PrintExportFileType _fileType = PrintExportFileType.pdf;
  bool _isLandscape = false;
  int _copies = 1;

  List<Printer> _printers = const [];
  String? _selectedPrinterKey;
  String? _savedDefaultPrinterKey;
  bool _loadingPrinters = true;

  bool _busy = false;
  bool _closedAfterPrint = false;

  final FocusNode _kbFocus = FocusNode();
  late final TextEditingController _copiesCtrl;
  late final TextEditingController _fileNameCtrl;
  late final TextEditingController _whatsappCtrl;
  late final TextEditingController _emailCtrl;

  PrintPreferencesStorage get _storage =>
      widget.preferencesStorage ?? const PrintPreferencesStorage();

  @override
  void initState() {
    super.initState();
    _tpl = widget.isGstCompany
        ? widget.template
        : widget.template.copyWith(
            showGstColumns: false,
            showGstin: false,
            showHsn: false,
            showCess: false,
            showBatchNo: false,
            showExpiry: false,
            showMrp: false,
            clearCanvasLayouts: true,
          );
    _format =
        widget.initialFormat ?? _parseDefaultFormat(_tpl.defaultPaperSize);

    _copiesCtrl = TextEditingController(text: '1');
    final safeNo = widget.invoice.invoiceNo
        .replaceAll(RegExp(r'[^A-Za-z0-9_-]+'), '_')
        .replaceAll(RegExp(r'_+'), '_')
        .replaceAll(RegExp(r'^_|_$'), '');
    final typePrefix = widget.invoice.invoiceType.isEmpty
        ? 'Bill'
        : '${widget.invoice.invoiceType}Bill';
    _fileNameCtrl = TextEditingController(
      text: safeNo.isEmpty ? typePrefix : '${typePrefix}_$safeNo',
    );
    _whatsappCtrl = TextEditingController(text: widget.party?.mobileNo ?? '');
    _emailCtrl = TextEditingController(text: widget.party?.email ?? '');

    _loadPreferencesAndPrinters();
    WidgetsBinding.instance.addPostFrameCallback((_) {
      if (mounted) _kbFocus.requestFocus();
    });
  }

  @override
  void dispose() {
    _kbFocus.dispose();
    _copiesCtrl.dispose();
    _fileNameCtrl.dispose();
    _whatsappCtrl.dispose();
    _emailCtrl.dispose();
    super.dispose();
  }

  Future<void> _loadPreferencesAndPrinters() async {
    final prefsFuture = _storage.load();
    final printersFuture = _fetchPrintersSafe();

    final prefs = await prefsFuture;
    if (!mounted) return;
    setState(() {
      if (widget.initialFormat == null && prefs.lastFormat != null) {
        _format = _parseDefaultFormat(prefs.lastFormat!);
      }
      if (prefs.lastOutputMode != null) {
        _outputMode = PrintOutputMode.values.firstWhere(
          (m) => m.name == prefs.lastOutputMode,
          orElse: () => PrintOutputMode.printer,
        );
      }
      _copies = prefs.lastCopies.clamp(1, 99);
      _copiesCtrl.text = '$_copies';
      _isLandscape = prefs.lastOrientation == 'landscape';
      _savedDefaultPrinterKey = prefs.defaultPrinter;
    });

    final printers = await printersFuture;
    if (!mounted) return;
    setState(() {
      _printers = printers;
      _loadingPrinters = false;
      _selectedPrinterKey = _resolveDefaultPrinterKey(
        printers,
        _savedDefaultPrinterKey,
      );
    });
  }

  Future<List<Printer>> _fetchPrintersSafe() async {
    if (widget.listPrintersFn == null && widget.onPrintLayout != null) {
      return const <Printer>[];
    }
    try {
      final fn = widget.listPrintersFn ?? Printing.listPrinters;
      return await fn();
    } catch (_) {
      return const <Printer>[];
    }
  }

  static String? _resolveDefaultPrinterKey(
    List<Printer> printers,
    String? savedKey,
  ) {
    if (printers.isEmpty) return null;
    if (savedKey != null && savedKey.isNotEmpty) {
      for (final p in printers) {
        if (p.url == savedKey || p.name == savedKey) {
          return p.url;
        }
      }
    }
    for (final p in printers) {
      if (p.isDefault) return p.url;
    }
    return printers.first.url;
  }

  Printer? get _selectedPrinter {
    if (_printers.isEmpty || _selectedPrinterKey == null) return null;
    for (final p in _printers) {
      if (p.url == _selectedPrinterKey || p.name == _selectedPrinterKey) {
        return p;
      }
    }
    return _printers.first;
  }

  InvoicePrintFormat _parseDefaultFormat(String raw) {
    switch (raw.trim().toLowerCase()) {
      case 'a5':
        return InvoicePrintFormat.a5;
      case 'thermal80mm':
        return InvoicePrintFormat.thermal80mm;
      default:
        return InvoicePrintFormat.a4;
    }
  }

  PdfPageFormat get _pdfPageFormat {
    switch (_format) {
      case InvoicePrintFormat.a5:
        return _isLandscape ? PdfPageFormat.a4.landscape : PdfPageFormat.a4;
      case InvoicePrintFormat.thermal80mm:
        return PdfPageFormat.roll80;
      case InvoicePrintFormat.a4:
        return _isLandscape ? PdfPageFormat.a4.landscape : PdfPageFormat.a4;
    }
  }

  Future<Uint8List> _buildPdf() {
    return buildInvoicePdf(
      invoice: widget.invoice,
      companyName: widget.companyName,
      companyGstin: widget.companyGstin,
      companyAddress: widget.companyAddress,
      companyState: widget.companyState,
      companyPhone: widget.companyPhone,
      companyEmail: widget.companyEmail,
      companyUpiId: widget.companyUpiId,
      party: widget.party,
      productHsnById: widget.productHsnById,
      productUnitsPerBoxById: widget.productUnitsPerBoxById,
      productMrpById: widget.productMrpById,
      previousBalance: widget.previousBalance,
      format: _format,
      template: _tpl,
    );
  }

  Future<void> _persistPreferences() {
    return _storage.save(
      lastFormat: _format.name,
      defaultPrinter: _selectedPrinter?.url ?? _selectedPrinterKey,
      lastOutputMode: _outputMode.name,
      lastCopies: _copies,
      lastOrientation: _isLandscape ? 'landscape' : 'portrait',
    );
  }

  void _closeAfterPrint() {
    if (!mounted || _closedAfterPrint) return;
    _closedAfterPrint = true;
    Navigator.of(context).pop(true);
  }

  Future<bool> _runSystemPrintDialog() async {
    final layout = widget.onPrintLayout ??
        ({
          required String name,
          required PdfPageFormat format,
          required LayoutCallback onLayout,
        }) => Printing.layoutPdf(
          name: name,
          format: format,
          onLayout: onLayout,
        );
    return layout(
      name: '${widget.invoice.invoiceNo}.pdf',
      format: _pdfPageFormat,
      onLayout: (_) => _buildPdf(),
    );
  }

  Future<void> _triggerDirectOrSystemPrint({bool forceSystemDialog = false}) async {
    if (_busy) return;
    setState(() => _busy = true);
    var printed = false;
    try {
      final printer = _selectedPrinter;
      if (!forceSystemDialog && printer != null) {
        final directPrint = widget.directPrintFn ??
            ({
              required Printer printer,
              required String name,
              required PdfPageFormat format,
              required LayoutCallback onLayout,
            }) async {
              return await Printing.directPrintPdf(
                printer: printer,
                name: name,
                format: format,
                onLayout: onLayout,
              );
            };
        final pdfBytes = await _buildPdf();
        final copyCount = _copies.clamp(1, 99);
        var anyPrinted = false;
        for (var i = 0; i < copyCount; i++) {
          final ok = await directPrint(
            printer: printer,
            name: '${widget.invoice.invoiceNo}.pdf',
            format: _pdfPageFormat,
            onLayout: (_) async => pdfBytes,
          );
          if (ok) anyPrinted = true;
        }
        printed = anyPrinted;
      } else {
        printed = await _runSystemPrintDialog();
      }
      unawaited(_persistPreferences());
    } catch (e) {
      if (mounted) {
        ScaffoldMessenger.of(context).showSnackBar(
          SnackBar(
            backgroundColor: AppTheme.statusError,
            content: Text('Print failed: $e'),
          ),
        );
      }
    } finally {
      if (mounted) {
        setState(() => _busy = false);
        if (printed) {
          _closeAfterPrint();
        }
      }
    }
  }

  Future<void> _openScreenPreview() async {
    await _persistPreferences();
    if (!mounted) return;
    final printed = await showDialog<bool>(
      context: context,
      builder: (_) => _OnDemandPdfPreviewDialog(
        title: '${widget.invoice.invoiceNo} — ${widget.invoice.partyName}',
        pageFormat: _pdfPageFormat,
        buildPdf: _buildPdf,
        onSystemPrint: _runSystemPrintDialog,
      ),
    );
    if (printed == true && mounted) {
      _closeAfterPrint();
    }
  }

  TabularExportData _buildTabularExportData() {
    final inv = widget.invoice;
    final showGst = widget.isGstCompany && _tpl.showGstColumns;
    final headers = <String>[
      '#',
      'Item',
      'Qty',
      'Rate',
      if (_tpl.showDiscount) 'Disc',
      if (showGst) 'GST %',
      'Amount',
    ];
    final numericColumns = <bool>[
      false,
      false,
      true,
      true,
      if (_tpl.showDiscount) true,
      if (showGst) true,
      true,
    ];
    final rows = <List<String>>[
      for (var i = 0; i < inv.items.length; i++)
        [
          '${i + 1}',
          inv.items[i].productName,
          inv.items[i].quantity.toStringAsFixed(2),
          formatInr(inv.items[i].rate),
          if (_tpl.showDiscount) formatInr(inv.items[i].discount),
          if (showGst) '${inv.items[i].gstPercent.toStringAsFixed(0)}%',
          formatInr(inv.items[i].amount),
        ],
    ];
    final footerRow = <String>[
      'Grand Total',
      '${inv.items.length} items',
      '',
      '',
      if (_tpl.showDiscount) formatInr(inv.discountAmount),
      if (showGst) formatInr(inv.taxAmount),
      formatInr(inv.netAmount),
    ];

    return TabularExportData(
      fileBaseName: _fileNameCtrl.text.trim().isEmpty
          ? inv.invoiceNo
          : _fileNameCtrl.text.trim(),
      title: '${inv.invoiceType} ${inv.invoiceNo}',
      companyName: widget.companyName,
      subtitle:
          'Party: ${inv.partyName}  ·  Date: ${SmartDateParser.formatDdMmYyyy(inv.invoiceDate)}',
      headers: headers,
      numericColumns: numericColumns,
      rows: rows,
      footerRow: footerRow,
    );
  }

  Future<void> _saveToFile() async {
    if (_busy) return;
    setState(() => _busy = true);
    try {
      await _persistPreferences();
      final rawName = _fileNameCtrl.text.trim().isEmpty
          ? widget.invoice.invoiceNo
          : _fileNameCtrl.text.trim();
      final cleanBase = rawName.replaceAll(
        RegExp(r'\.(pdf|xls|doc)$', caseSensitive: false),
        '',
      );
      final fileName = '$cleanBase.${_fileType.extension}';

      final List<int> bytes;
      switch (_fileType) {
        case PrintExportFileType.pdf:
          bytes = await _buildPdf();
        case PrintExportFileType.excel:
          final data = _buildTabularExportData();
          bytes = TabularExportHelper.encodeUtf8WithBom(
            TabularExportHelper.buildExcelHtml(
              title: data.title,
              companyName: data.companyName,
              subtitle: data.subtitle,
              headers: data.headers,
              numericColumns: data.numericColumns,
              rows: data.rows,
              footerRow: data.footerRow,
            ),
          );
        case PrintExportFileType.word:
          final data = _buildTabularExportData();
          bytes = TabularExportHelper.encodeUtf8WithBom(
            TabularExportHelper.buildWordHtml(
              title: data.title,
              companyName: data.companyName,
              subtitle: data.subtitle,
              headers: data.headers,
              numericColumns: data.numericColumns,
              rows: data.rows,
              footerRow: data.footerRow,
            ),
          );
      }

      final saveFn = widget.saveFileFn ?? saveExportedFile;
      final saved = await saveFn(
        bytes: bytes,
        fileName: fileName,
        mimeType: _fileType.mimeType,
        dialogTitle: 'Save $fileName',
      );
      if (!mounted) return;
      ScaffoldMessenger.of(context).showSnackBar(
        SnackBar(
          backgroundColor: AppTheme.statusSuccess,
          content: Text(
            saved != null ? 'Saved $fileName' : 'Exported $fileName',
          ),
        ),
      );
    } catch (e) {
      if (!mounted) return;
      ScaffoldMessenger.of(context).showSnackBar(
        SnackBar(
          backgroundColor: AppTheme.statusError,
          content: Text('File save failed: $e'),
        ),
      );
    } finally {
      if (mounted) setState(() => _busy = false);
    }
  }

  Future<void> _sendWhatsApp() async {
    if (_busy) return;
    setState(() => _busy = true);
    try {
      await _persistPreferences();
      await _buildPdf();
      if (!mounted) return;

      final phone = _whatsappCtrl.text.trim();
      final msg = buildInvoiceWhatsAppMessage(
        companyName: widget.companyName,
        invoiceNo: widget.invoice.invoiceNo,
        invoiceDate: widget.invoice.invoiceDate,
        netAmount: widget.invoice.netAmount,
        previousBalance: widget.previousBalance,
        companyUpiId: widget.companyUpiId,
      );

      final uri = buildWhatsAppShareUri(phone: phone, message: msg);
      final formatted = formatIndianWhatsAppPhone(phone);
      bool launched = false;
      if (formatted.isNotEmpty) {
        try {
          final launcher =
              widget.launchUriFn ??
              ((u) => launchUrl(u, mode: LaunchMode.externalApplication));
          launched = await launcher(uri);
        } catch (_) {
          launched = false;
        }
      }

      if (!mounted) return;
      if (!launched) {
        await Clipboard.setData(ClipboardData(text: msg));
        if (!mounted) return;
      }
      ScaffoldMessenger.of(context).showSnackBar(
        SnackBar(
          backgroundColor: launched
              ? AppTheme.statusSuccess
              : AppTheme.statusWarning,
          content: Text(
            launched
                ? 'Opened WhatsApp for ${widget.invoice.invoiceNo}'
                : (formatted.isEmpty
                      ? 'No valid mobile number — WhatsApp summary copied to clipboard.'
                      : 'Could not launch WhatsApp — summary copied to clipboard.'),
          ),
        ),
      );
    } finally {
      if (mounted) setState(() => _busy = false);
    }
  }

  Future<void> _sendEmail() async {
    if (_busy) return;
    setState(() => _busy = true);
    try {
      await _persistPreferences();
      await _buildPdf();
      final recipient = _emailCtrl.text.trim();
      final inv = widget.invoice;
      final subject =
          '${inv.invoiceType} ${inv.invoiceNo} from ${widget.companyName}';
      final body = [
        'Dear ${inv.partyName},',
        '',
        'Please find details of ${inv.invoiceType} ${inv.invoiceNo} dated ${SmartDateParser.formatDdMmYyyy(inv.invoiceDate)} for ${formatInr(inv.netAmount)}.',
        '',
        'Regards,',
        widget.companyName,
      ].join('\n');

      final mailUri = Uri(
        scheme: 'mailto',
        path: recipient,
        queryParameters: {'subject': subject, 'body': body},
      );

      bool launched = false;
      try {
        final launcher =
            widget.launchUriFn ??
            ((u) => launchUrl(u, mode: LaunchMode.externalApplication));
        launched = await launcher(mailUri);
      } catch (_) {
        launched = false;
      }

      if (!mounted) return;
      if (!launched) {
        await Clipboard.setData(ClipboardData(text: '$subject\n\n$body'));
        if (!mounted) return;
      }
      ScaffoldMessenger.of(context).showSnackBar(
        SnackBar(
          backgroundColor: launched
              ? AppTheme.statusSuccess
              : AppTheme.statusWarning,
          content: Text(
            launched
                ? 'Opened E-Mail composer for ${inv.invoiceNo}'
                : 'E-Mail client unavailable — bill details copied to clipboard.',
          ),
        ),
      );
    } finally {
      if (mounted) setState(() => _busy = false);
    }
  }

  Future<void> _triggerPrimaryAction() async {
    switch (_outputMode) {
      case PrintOutputMode.printer:
        await _triggerDirectOrSystemPrint();
      case PrintOutputMode.screen:
        await _openScreenPreview();
      case PrintOutputMode.file:
        await _saveToFile();
      case PrintOutputMode.whatsapp:
        await _sendWhatsApp();
      case PrintOutputMode.email:
        await _sendEmail();
    }
  }

  void _stepCopies(int delta) {
    final next = (_copies + delta).clamp(1, 99);
    setState(() {
      _copies = next;
      _copiesCtrl.text = '$next';
    });
  }

  KeyEventResult _handleKey(FocusNode node, KeyEvent event) {
    if (event is! KeyDownEvent) return KeyEventResult.ignored;
    final key = event.logicalKey;
    final ctrl =
        HardwareKeyboard.instance.isControlPressed ||
        HardwareKeyboard.instance.isMetaPressed;
    if (key == LogicalKeyboardKey.escape) {
      Navigator.of(context).pop();
      return KeyEventResult.handled;
    }
    if (ctrl && key == LogicalKeyboardKey.keyP) {
      _triggerDirectOrSystemPrint();
      return KeyEventResult.handled;
    }
    if (key == LogicalKeyboardKey.enter ||
        key == LogicalKeyboardKey.numpadEnter) {
      _triggerPrimaryAction();
      return KeyEventResult.handled;
    }
    if (!ctrl && !isTextInputFocused()) {
      if (key == LogicalKeyboardKey.digit1) {
        setState(() => _format = InvoicePrintFormat.a5);
        return KeyEventResult.handled;
      }
      if (key == LogicalKeyboardKey.digit2) {
        setState(() => _format = InvoicePrintFormat.a4);
        return KeyEventResult.handled;
      }
      if (key == LogicalKeyboardKey.digit3) {
        setState(() => _format = InvoicePrintFormat.thermal80mm);
        return KeyEventResult.handled;
      }
    }
    return KeyEventResult.ignored;
  }

  @override
  Widget build(BuildContext context) {
    final theme = Theme.of(context);
    final isDark = theme.brightness == Brightness.dark;
    final borderColor = isDark ? AppTheme.darkBorder : AppTheme.borderColor;
    final screen = MediaQuery.of(context).size;
    final dialogWidth = (screen.width - 32).clamp(320.0, 620.0);
    final dialogHeight = (screen.height - 32).clamp(360.0, 468.0);
    final isNarrow = dialogWidth < 520;

    return Focus(
      focusNode: _kbFocus,
      autofocus: true,
      onKeyEvent: _handleKey,
      child: Dialog(
        insetPadding: const EdgeInsets.all(16),
        shape: RoundedRectangleBorder(borderRadius: BorderRadius.circular(10)),
        child: SizedBox(
          key: const Key('print_hub_dialog_surface'),
          width: dialogWidth,
          height: dialogHeight,
          child: Column(
            crossAxisAlignment: CrossAxisAlignment.stretch,
            children: [
              // Compact Header Bar
              Container(
                padding: const EdgeInsets.symmetric(
                  horizontal: 16,
                  vertical: 10,
                ),
                decoration: BoxDecoration(
                  color: theme.colorScheme.surfaceContainerHighest,
                  borderRadius: const BorderRadius.vertical(
                    top: Radius.circular(10),
                  ),
                  border: Border(bottom: BorderSide(color: borderColor)),
                ),
                child: Row(
                  children: [
                    const Icon(
                      Icons.print_outlined,
                      size: 20,
                      color: AppTheme.primaryBlue,
                    ),
                    const SizedBox(width: 8),
                    Expanded(
                      child: Column(
                        crossAxisAlignment: CrossAxisAlignment.start,
                        mainAxisSize: MainAxisSize.min,
                        children: [
                          Text(
                            'Print Setup — ${widget.invoice.invoiceNo}',
                            style: theme.textTheme.titleMedium?.copyWith(
                              fontWeight: FontWeight.w700,
                              fontSize: 15,
                            ),
                            maxLines: 1,
                            overflow: TextOverflow.ellipsis,
                          ),
                          Text(
                            '${widget.invoice.partyName}  ·  ${formatInr(widget.invoice.netAmount)}',
                            style: theme.textTheme.bodySmall?.copyWith(
                              color: theme.colorScheme.onSurfaceVariant,
                            ),
                            maxLines: 1,
                            overflow: TextOverflow.ellipsis,
                          ),
                        ],
                      ),
                    ),
                    IconButton(
                      tooltip: 'Close (Esc)',
                      onPressed: () => Navigator.of(context).pop(),
                      icon: const Icon(Icons.close, size: 18),
                      visualDensity: VisualDensity.compact,
                    ),
                  ],
                ),
              ),

              // Main Two-Panel Hub Body
              Expanded(
                child: isNarrow
                    ? SingleChildScrollView(
                        padding: const EdgeInsets.all(14),
                        child: Column(
                          crossAxisAlignment: CrossAxisAlignment.stretch,
                          children: [
                            _buildFormatPanel(theme, borderColor),
                            const SizedBox(height: 12),
                            _buildOutputPanel(theme, borderColor),
                          ],
                        ),
                      )
                    : Row(
                        crossAxisAlignment: CrossAxisAlignment.stretch,
                        children: [
                          SizedBox(
                            width: 224,
                            child: Container(
                              padding: const EdgeInsets.all(12),
                              decoration: BoxDecoration(
                                border: Border(
                                  right: BorderSide(color: borderColor),
                                ),
                              ),
                              child: SingleChildScrollView(
                                child: _buildFormatPanel(theme, borderColor),
                              ),
                            ),
                          ),
                          Expanded(
                            child: Padding(
                              padding: const EdgeInsets.all(14),
                              child: _buildOutputPanel(theme, borderColor),
                            ),
                          ),
                        ],
                      ),
              ),

              // Compact Footer Bar
              Container(
                padding: const EdgeInsets.symmetric(
                  horizontal: 16,
                  vertical: 9,
                ),
                decoration: BoxDecoration(
                  border: Border(top: BorderSide(color: borderColor)),
                ),
                child: Row(
                  children: [
                    Expanded(
                      child: Text(
                        'Enter: Print / Run  ·  Esc: Close  ·  1/2/3: Format',
                        style: theme.textTheme.bodySmall?.copyWith(
                          color: theme.colorScheme.onSurfaceVariant,
                        ),
                        maxLines: 1,
                        overflow: TextOverflow.ellipsis,
                      ),
                    ),
                    const SizedBox(width: 8),
                    OutlinedButton(
                      onPressed: _busy
                          ? null
                          : () => Navigator.of(context).pop(),
                      child: const Text('Close (Esc)'),
                    ),
                    const SizedBox(width: 8),
                    _buildPrimaryActionButton(),
                  ],
                ),
              ),
            ],
          ),
        ),
      ),
    );
  }

  Widget _buildFormatPanel(ThemeData theme, Color borderColor) {
    return Column(
      crossAxisAlignment: CrossAxisAlignment.stretch,
      children: [
        Text(
          'Paper Format',
          style: theme.textTheme.labelLarge?.copyWith(
            fontWeight: FontWeight.w700,
          ),
        ),
        const SizedBox(height: 8),
        for (final opt in _formatOptions)
          Padding(
            padding: const EdgeInsets.only(bottom: 6),
            child: InkWell(
              borderRadius: BorderRadius.circular(8),
              onTap: () => setState(() => _format = opt.format),
              child: Container(
                padding: const EdgeInsets.symmetric(
                  horizontal: 10,
                  vertical: 8,
                ),
                decoration: BoxDecoration(
                  color: _format == opt.format
                      ? AppTheme.primaryBlue.withValues(alpha: 0.12)
                      : Colors.transparent,
                  borderRadius: BorderRadius.circular(8),
                  border: Border.all(
                    color: _format == opt.format
                        ? AppTheme.primaryBlue
                        : borderColor,
                    width: _format == opt.format ? 1.4 : 1.0,
                  ),
                ),
                child: Row(
                  children: [
                    Icon(
                      opt.icon,
                      size: 18,
                      color: _format == opt.format
                          ? AppTheme.primaryBlue
                          : theme.colorScheme.onSurfaceVariant,
                    ),
                    const SizedBox(width: 8),
                    Expanded(
                      child: Column(
                        crossAxisAlignment: CrossAxisAlignment.start,
                        children: [
                          Text(
                            opt.label,
                            style: TextStyle(
                              fontSize: 12.5,
                              fontWeight: _format == opt.format
                                  ? FontWeight.w700
                                  : FontWeight.w600,
                              color: _format == opt.format
                                  ? AppTheme.primaryBlue
                                  : null,
                            ),
                          ),
                          Text(
                            opt.subtitle,
                            style: theme.textTheme.bodySmall?.copyWith(
                              fontSize: 10.5,
                              color: theme.colorScheme.onSurfaceVariant,
                            ),
                          ),
                        ],
                      ),
                    ),
                    if (_format == opt.format)
                      const Icon(
                        Icons.check_circle,
                        size: 16,
                        color: AppTheme.primaryBlue,
                      ),
                  ],
                ),
              ),
            ),
          ),
        const SizedBox(height: 6),
        Text(
          'Bill Options',
          style: theme.textTheme.labelMedium?.copyWith(
            fontWeight: FontWeight.w700,
          ),
        ),
        const SizedBox(height: 6),
        Wrap(
          spacing: 6,
          runSpacing: 6,
          children: [
            if (widget.isGstCompany)
              FilterChip(
                label: Text(
                  _tpl.showGstColumns ? 'GST' : 'Non-GST',
                  style: const TextStyle(fontSize: 11),
                ),
                visualDensity: VisualDensity.compact,
                selected: _tpl.showGstColumns,
                onSelected: (v) => setState(() {
                  _tpl = _tpl.copyWith(
                    showGstColumns: v,
                    showGstin: v,
                    showHsn: v,
                    showCess: v ? _tpl.showCess : false,
                  );
                }),
              ),
            FilterChip(
              label: const Text('Discount', style: TextStyle(fontSize: 11)),
              visualDensity: VisualDensity.compact,
              selected: _tpl.showDiscount,
              onSelected: (v) => setState(
                () => _tpl = _tpl.copyWith(showDiscount: v),
              ),
            ),
            FilterChip(
              label: const Text('Prev Bal', style: TextStyle(fontSize: 11)),
              visualDensity: VisualDensity.compact,
              selected: _tpl.showPreviousBalance,
              onSelected: (v) => setState(
                () => _tpl = _tpl.copyWith(showPreviousBalance: v),
              ),
            ),
            FilterChip(
              label: const Text('Bank', style: TextStyle(fontSize: 11)),
              visualDensity: VisualDensity.compact,
              selected: _tpl.showBankDetails,
              onSelected: (v) => setState(
                () => _tpl = _tpl.copyWith(showBankDetails: v),
              ),
            ),
          ],
        ),
        if (_tpl.showUpiQr &&
            (widget.companyUpiId ?? '').trim().isEmpty) ...[
          const SizedBox(height: 8),
          Text(
            'Add UPI ID in Company Settings to print QR',
            style: theme.textTheme.bodySmall?.copyWith(
              fontSize: 11,
              color: theme.colorScheme.outline,
              fontStyle: FontStyle.italic,
            ),
          ),
        ],
      ],
    );
  }

  Widget _buildOutputPanel(ThemeData theme, Color borderColor) {
    return SingleChildScrollView(
      child: Column(
        crossAxisAlignment: CrossAxisAlignment.stretch,
        children: [
          DropdownButtonFormField<PrintOutputMode>(
            key: const Key('print_hub_output_mode_dropdown'),
            initialValue: _outputMode,
            isExpanded: true,
            decoration: const InputDecoration(
              labelText: 'Output To',
              isDense: true,
            ),
            items: [
              for (final mode in PrintOutputMode.values)
                DropdownMenuItem(
                  value: mode,
                  child: Row(
                    children: [
                      Icon(mode.icon, size: 17),
                      const SizedBox(width: 8),
                      Text(mode.label),
                    ],
                  ),
                ),
            ],
            onChanged: (mode) {
              if (mode != null) setState(() => _outputMode = mode);
            },
          ),
          const SizedBox(height: 14),
          switch (_outputMode) {
            PrintOutputMode.printer => _buildPrinterControls(theme, borderColor),
            PrintOutputMode.screen => _buildScreenControls(theme, borderColor),
            PrintOutputMode.file => _buildFileControls(theme),
            PrintOutputMode.whatsapp => _buildWhatsAppControls(theme),
            PrintOutputMode.email => _buildEmailControls(theme),
          },
        ],
      ),
    );
  }

  Widget _buildPrinterControls(ThemeData theme, Color borderColor) {
    return Column(
      crossAxisAlignment: CrossAxisAlignment.stretch,
      children: [
        if (_loadingPrinters)
          const Padding(
            padding: EdgeInsets.symmetric(vertical: 10),
            child: Row(
              children: [
                SizedBox(
                  width: 16,
                  height: 16,
                  child: CircularProgressIndicator(strokeWidth: 2),
                ),
                SizedBox(width: 8),
                Expanded(child: Text('Detecting installed printers...')),
              ],
            ),
          )
        else if (_printers.isEmpty)
          Container(
            padding: const EdgeInsets.all(10),
            decoration: BoxDecoration(
              color: theme.colorScheme.surfaceContainerLowest,
              borderRadius: BorderRadius.circular(8),
              border: Border.all(color: borderColor),
            ),
            child: const Text(
              'No direct printer detected — clicking Print opens the System Print Dialog.',
              style: TextStyle(fontSize: 12),
            ),
          )
        else
          DropdownButtonFormField<String>(
            key: const Key('print_hub_printer_dropdown'),
            initialValue: _selectedPrinterKey,
            isExpanded: true,
            decoration: const InputDecoration(
              labelText: 'Printer',
              isDense: true,
            ),
            items: [
              for (final p in _printers)
                DropdownMenuItem<String>(
                  value: p.url,
                  child: Text(
                    p.isDefault ? '${p.name} (Default)' : p.name,
                    overflow: TextOverflow.ellipsis,
                  ),
                ),
            ],
            onChanged: (val) => setState(() => _selectedPrinterKey = val),
          ),
        const SizedBox(height: 12),
        Row(
          crossAxisAlignment: CrossAxisAlignment.center,
          children: [
            Expanded(
              child: Row(
                children: [
                  const Text(
                    'Copies:',
                    style: TextStyle(fontWeight: FontWeight.w600, fontSize: 13),
                  ),
                  const SizedBox(width: 8),
                  IconButton(
                    key: const Key('print_hub_copies_dec'),
                    tooltip: 'Decrease Copies',
                    onPressed: _copies > 1 ? () => _stepCopies(-1) : null,
                    icon: const Icon(Icons.remove_circle_outline, size: 20),
                    visualDensity: VisualDensity.compact,
                  ),
                  SizedBox(
                    width: 48,
                    child: TextField(
                      key: const Key('print_hub_copies_input'),
                      controller: _copiesCtrl,
                      textAlign: TextAlign.center,
                      keyboardType: TextInputType.number,
                      decoration: const InputDecoration(
                        isDense: true,
                        contentPadding: EdgeInsets.symmetric(
                          horizontal: 6,
                          vertical: 8,
                        ),
                      ),
                      onChanged: (val) {
                        final parsed = int.tryParse(val.trim());
                        if (parsed != null && parsed >= 1 && parsed <= 99) {
                          setState(() => _copies = parsed);
                        }
                      },
                    ),
                  ),
                  IconButton(
                    key: const Key('print_hub_copies_inc'),
                    tooltip: 'Increase Copies',
                    onPressed: _copies < 99 ? () => _stepCopies(1) : null,
                    icon: const Icon(Icons.add_circle_outline, size: 20),
                    visualDensity: VisualDensity.compact,
                  ),
                ],
              ),
            ),
          ],
        ),
        const SizedBox(height: 12),
        Wrap(
          spacing: 10,
          runSpacing: 8,
          crossAxisAlignment: WrapCrossAlignment.center,
          children: [
            const Text(
              'Orientation:',
              style: TextStyle(fontWeight: FontWeight.w600, fontSize: 13),
            ),
            SegmentedButton<bool>(
              segments: const [
                ButtonSegment(value: false, label: Text('Portrait')),
                ButtonSegment(value: true, label: Text('Landscape')),
              ],
              selected: {_isLandscape},
              onSelectionChanged: (v) =>
                  setState(() => _isLandscape = v.first),
            ),
          ],
        ),
        const SizedBox(height: 14),
        Align(
          alignment: Alignment.centerLeft,
          child: OutlinedButton.icon(
            onPressed: _busy
                ? null
                : () => _triggerDirectOrSystemPrint(forceSystemDialog: true),
            icon: const Icon(Icons.tune, size: 16),
            label: const Text('System Print Dialog'),
          ),
        ),
      ],
    );
  }

  Widget _buildScreenControls(ThemeData theme, Color borderColor) {
    final formatLabel = _formatOptions
        .firstWhere((e) => e.format == _format)
        .label;
    return Container(
      padding: const EdgeInsets.all(14),
      decoration: BoxDecoration(
        color: theme.colorScheme.surfaceContainerLowest,
        borderRadius: BorderRadius.circular(8),
        border: Border.all(color: borderColor),
      ),
      child: Column(
        crossAxisAlignment: CrossAxisAlignment.start,
        children: [
          const Row(
            children: [
              Icon(Icons.preview_outlined, color: AppTheme.primaryBlue, size: 20),
              SizedBox(width: 8),
              Text(
                'On-Demand PDF Preview',
                style: TextStyle(fontWeight: FontWeight.w700, fontSize: 14),
              ),
            ],
          ),
          const SizedBox(height: 8),
          Text(
            'Format: $formatLabel (${_isLandscape ? 'Landscape' : 'Portrait'})',
            style: theme.textTheme.bodyMedium,
          ),
          const SizedBox(height: 4),
          Text(
            'Opens a full-page interactive PDF preview window on demand so daily printing stays instant.',
            style: theme.textTheme.bodySmall?.copyWith(
              color: theme.colorScheme.onSurfaceVariant,
            ),
          ),
        ],
      ),
    );
  }

  Widget _buildFileControls(ThemeData theme) {
    return Column(
      crossAxisAlignment: CrossAxisAlignment.stretch,
      children: [
        DropdownButtonFormField<PrintExportFileType>(
          key: const Key('print_hub_file_type_dropdown'),
          initialValue: _fileType,
          isExpanded: true,
          decoration: const InputDecoration(
            labelText: 'File Type',
            isDense: true,
          ),
          items: [
            for (final ft in PrintExportFileType.values)
              DropdownMenuItem(value: ft, child: Text(ft.label)),
          ],
          onChanged: (v) {
            if (v != null) setState(() => _fileType = v);
          },
        ),
        const SizedBox(height: 12),
        TextField(
          key: const Key('print_hub_file_name_input'),
          controller: _fileNameCtrl,
          decoration: InputDecoration(
            labelText: 'File Name',
            suffixText: '.${_fileType.extension}',
            isDense: true,
          ),
        ),
      ],
    );
  }

  Widget _buildWhatsAppControls(ThemeData theme) {
    return Column(
      crossAxisAlignment: CrossAxisAlignment.stretch,
      children: [
        TextField(
          key: const Key('print_hub_whatsapp_input'),
          controller: _whatsappCtrl,
          keyboardType: TextInputType.phone,
          decoration: const InputDecoration(
            labelText: 'Mobile Number',
            hintText: 'e.g. 9876543210',
            prefixIcon: Icon(Icons.phone_outlined, size: 18),
            isDense: true,
          ),
        ),
        const SizedBox(height: 10),
        Text(
          'Generates the bill PDF and opens WhatsApp with party amount, previous balance & UPI details.',
          style: theme.textTheme.bodySmall?.copyWith(
            color: theme.colorScheme.onSurfaceVariant,
          ),
        ),
      ],
    );
  }

  Widget _buildEmailControls(ThemeData theme) {
    return Column(
      crossAxisAlignment: CrossAxisAlignment.stretch,
      children: [
        TextField(
          key: const Key('print_hub_email_input'),
          controller: _emailCtrl,
          keyboardType: TextInputType.emailAddress,
          decoration: const InputDecoration(
            labelText: 'Email Address',
            hintText: 'e.g. accounts@party.com',
            prefixIcon: Icon(Icons.email_outlined, size: 18),
            isDense: true,
          ),
        ),
        const SizedBox(height: 10),
        Text(
          'Generates the bill PDF and launches your default email client with pre-filled bill summary.',
          style: theme.textTheme.bodySmall?.copyWith(
            color: theme.colorScheme.onSurfaceVariant,
          ),
        ),
      ],
    );
  }

  Widget _buildPrimaryActionButton() {
    final (IconData icon, String label) = switch (_outputMode) {
      PrintOutputMode.printer => (Icons.print, 'Print (Enter)'),
      PrintOutputMode.screen => (Icons.visibility_outlined, 'Preview'),
      PrintOutputMode.file => (Icons.save_alt_outlined, 'Save File'),
      PrintOutputMode.whatsapp => (Icons.send_outlined, 'Send on WhatsApp'),
      PrintOutputMode.email => (Icons.mail_outline, 'Send E-Mail'),
    };
    return FilledButton.icon(
      key: const Key('print_hub_primary_action'),
      onPressed: _busy ? null : _triggerPrimaryAction,
      icon: _busy
          ? const SizedBox(
              width: 16,
              height: 16,
              child: CircularProgressIndicator(
                strokeWidth: 2,
                color: Colors.white,
              ),
            )
          : Icon(icon, size: 18),
      label: Text(label),
    );
  }
}

class _OnDemandPdfPreviewDialog extends StatefulWidget {
  const _OnDemandPdfPreviewDialog({
    required this.title,
    required this.pageFormat,
    required this.buildPdf,
    required this.onSystemPrint,
  });

  final String title;
  final PdfPageFormat pageFormat;
  final Future<Uint8List> Function() buildPdf;
  final Future<bool> Function() onSystemPrint;

  @override
  State<_OnDemandPdfPreviewDialog> createState() =>
      _OnDemandPdfPreviewDialogState();
}

class _OnDemandPdfPreviewDialogState extends State<_OnDemandPdfPreviewDialog> {
  bool _printing = false;

  Future<void> _print() async {
    if (_printing) return;
    setState(() => _printing = true);
    try {
      final printed = await widget.onSystemPrint();
      if (printed && mounted) {
        Navigator.of(context).pop(true);
      }
    } finally {
      if (mounted) setState(() => _printing = false);
    }
  }

  @override
  Widget build(BuildContext context) {
    final screen = MediaQuery.of(context).size;
    return Dialog(
      insetPadding: const EdgeInsets.all(20),
      child: SizedBox(
        width: (screen.width * 0.86).clamp(520.0, 1100.0),
        height: (screen.height * 0.88).clamp(460.0, 860.0),
        child: Column(
          children: [
            Container(
              padding: const EdgeInsets.symmetric(horizontal: 16, vertical: 10),
              decoration: BoxDecoration(
                color: Theme.of(context).colorScheme.surfaceContainerHighest,
                border: Border(
                  bottom: BorderSide(color: Theme.of(context).dividerColor),
                ),
              ),
              child: Row(
                children: [
                  const Icon(Icons.preview_outlined, size: 20),
                  const SizedBox(width: 8),
                  Expanded(
                    child: Text(
                      widget.title,
                      style: Theme.of(context).textTheme.titleMedium?.copyWith(
                        fontWeight: FontWeight.w700,
                      ),
                      overflow: TextOverflow.ellipsis,
                    ),
                  ),
                  FilledButton.icon(
                    onPressed: _printing ? null : _print,
                    icon: const Icon(Icons.print, size: 18),
                    label: const Text('Print'),
                  ),
                  const SizedBox(width: 8),
                  OutlinedButton(
                    onPressed: () => Navigator.of(context).pop(false),
                    child: const Text('Close'),
                  ),
                ],
              ),
            ),
            Expanded(
              child: PdfPreview(
                useActions: false,
                canChangeOrientation: false,
                canChangePageFormat: false,
                canDebug: false,
                allowPrinting: false,
                allowSharing: false,
                initialPageFormat: widget.pageFormat,
                onPrinted: (_) {
                  if (mounted) Navigator.of(context).pop(true);
                },
                build: (_) => widget.buildPdf(),
              ),
            ),
          ],
        ),
      ),
    );
  }
}
