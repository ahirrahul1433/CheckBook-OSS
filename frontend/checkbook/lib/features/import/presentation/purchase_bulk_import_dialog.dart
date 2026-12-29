import 'dart:math' as math;
import 'package:file_picker/file_picker.dart';
import 'package:flutter/services.dart';
import 'package:flutter_riverpod/flutter_riverpod.dart';
import 'package:material_ui/material_ui.dart';
import '../../../app/theme/theme.dart';
import '../../../core/network/api_error.dart';
import '../../../core/widgets/checkbook_loading.dart';
import '../../../core/widgets/dual_axis_scroll_view.dart';
import '../../../core/widgets/smart_date_field.dart';
import '../../dashboard/presentation/dashboard_controller.dart';
import '../../inventory/presentation/inventory_providers.dart';
import '../../parties/presentation/party_providers.dart';
import '../../sales/presentation/invoice_providers.dart';
import '../data/import_repository.dart';
import '../domain/purchase_import_models.dart';

Future<bool?> showPurchaseBulkImportDialog(
  BuildContext context, {
  bool isPurchase = true,
}) {
  return showDialog<bool>(
    context: context,
    useSafeArea: false,
    builder: (ctx) => PurchaseBulkImportDialog(isPurchase: isPurchase),
  );
}

class PurchaseBulkImportDialog extends ConsumerStatefulWidget {
  const PurchaseBulkImportDialog({
    super.key,
    this.isPurchase = true,
    this.initialParsed,
  });

  final bool isPurchase;
  final PurchaseBillBulkParseResponseDto? initialParsed;

  @override
  ConsumerState<PurchaseBulkImportDialog> createState() =>
      _PurchaseBulkImportDialogState();
}

class _PurchaseBulkImportDialogState
    extends ConsumerState<PurchaseBulkImportDialog> {
  static const int _maxBytes = 15 * 1024 * 1024;
  bool _parsing = false;
  bool _committing = false;
  bool _importedAny = false;
  bool _autoCreateMissingMasters = true;
  bool _allowNegativeStock = false;
  String? _fileName;
  String? _errorText;
  String? _detectedFormat;
  PurchaseBillBulkCommitResponseDto? _commitResult;
  List<PurchaseBillImportDto> _bills = [];
  Set<String> _existingServerBillNos = {};

  @override
  void initState() {
    super.initState();
    final seed = widget.initialParsed;
    if (seed != null) {
      _detectedFormat = seed.detectedFormat;
      _bills = seed.bills;
      _existingServerBillNos = seed.bills
          .where((b) => b.isDuplicate && b.billNo.trim().isNotEmpty)
          .map((b) => b.billNo.trim().toLowerCase())
          .toSet();
      _revalidateBills();
    }
  }

  int get _selectedCount => _bills.where((b) => b.selected).length;
  int get _selectedInvalidCount => _bills
      .where((b) => b.selected && (b.validationError?.isNotEmpty ?? false))
      .length;
  int get _invalidCount =>
      _bills.where((b) => b.validationError?.isNotEmpty ?? false).length;
  int get _duplicateCount => _bills.where((b) => b.isDuplicate).length;
  int get _totalItems => _bills.fold(0, (s, b) => s + b.items.length);
  double get _totalAmount => _bills.fold(0.0, (s, b) => s + b.grandTotal);

  static double _round2(double v) => (v * 100.0).roundToDouble() / 100.0;

  void _recomputeItemAndBillTotals(PurchaseBillImportDto bill) {
    double sum = 0;
    for (final item in bill.items) {
      final gross = _round2(item.quantity * item.rate);
      final disc = _round2(item.discount < 0 ? 0 : item.discount);
      final taxable = math.max(0.0, gross - disc);
      final gst = item.gstPercent > 0 ? item.gstPercent : 0.0;
      final tax = gst > 0 ? _round2(taxable * (gst / 200.0)) * 2.0 : 0.0;
      item.netAmount = _round2(taxable + tax);
      sum += item.netAmount;
    }
    bill.grandTotal = _round2(sum);
  }

  void _revalidateBills() {
    final seenBillNos = <String>{};
    for (final bill in _bills) {
      _recomputeItemAndBillTotals(bill);

      final billKey = bill.billNo.trim().toLowerCase();
      final dup = billKey.isNotEmpty &&
          (_existingServerBillNos.contains(billKey) ||
              !seenBillNos.add(billKey));
      bill.isDuplicate = dup;
      bill.duplicateReason = dup ? 'Duplicate Bill No' : null;

      final errs = <String>[];
      if (bill.billNo.trim().isEmpty) errs.add('Bill No required');
      if (bill.supplierName.trim().isEmpty) {
        errs.add(
            widget.isPurchase ? 'Supplier Name required' : 'Customer Name required');
      }
      if (bill.billDate.year < 2000 || bill.billDate.year > 2100) {
        errs.add('Invalid bill date');
      }
      if (bill.items.isEmpty) {
        errs.add('At least one line item required');
      }
      for (final item in bill.items) {
        if (item.productName.trim().isEmpty) {
          errs.add('Item product name required');
          break;
        }
        if (item.quantity <= 0) {
          errs.add('Item "${item.productName}" qty must be > 0');
          break;
        }
        if (item.freeQuantity < 0 || item.rate < 0 || item.discount < 0) {
          errs.add('Negative rate/free/discount on "${item.productName}"');
          break;
        }
        if (item.gstPercent < 0 || item.gstPercent > 28) {
          errs.add('GST % must be 0–28 on "${item.productName}"');
          break;
        }
      }

      bill.validationError = errs.isEmpty ? null : errs.first;
      if (bill.validationError != null) {
        bill.selected = false;
      }
    }
  }

  void _addBlankBill() {
    setState(() {
      _commitResult = null;
      _errorText = null;
      _bills = [
        ..._bills,
        PurchaseBillImportDto(
          billNo: 'BILL-${_bills.length + 1}',
          billDate: DateTime.now().toUtc(),
          supplierName: '',
          isNewSupplier: true,
          selected: true,
          items: [
            PurchaseBillImportItemDto(
              productName: '',
              quantity: 1,
              rate: 0,
              gstPercent: 5,
            ),
          ],
        ),
      ];
      _revalidateBills();
    });
  }

  void _deleteBill(int index) {
    setState(() {
      _bills = List<PurchaseBillImportDto>.from(_bills)..removeAt(index);
      _revalidateBills();
    });
  }

  Future<void> _pickAndParse() async {
    final file = await FilePicker.pickFile(
      type: FileType.custom,
      allowedExtensions: const ['pdf', 'xlsx', 'xls', 'csv'],
    );
    if (file == null) return;
    final bytes = await file.readAsBytes();
    if (!mounted) return;
    if (bytes.isEmpty) return;

    if (bytes.length > _maxBytes) {
      setState(() => _errorText = 'File exceeds maximum size of 15 MB.');
      return;
    }

    setState(() {
      _parsing = true;
      _errorText = null;
      _commitResult = null;
      _fileName = file.name;
    });

    try {
      final res = await ref.read(importRepositoryProvider).parsePurchaseBills(
            bytes: bytes,
            fileName: file.name,
            isPurchase: widget.isPurchase,
          );
      if (!mounted) return;
      setState(() {
        _detectedFormat = res.detectedFormat;
        _bills = res.bills;
        _existingServerBillNos = res.bills
            .where((b) => b.isDuplicate && b.billNo.trim().isNotEmpty)
            .map((b) => b.billNo.trim().toLowerCase())
            .toSet();
        _parsing = false;
        _revalidateBills();
      });
    } catch (e) {
      if (!mounted) return;
      setState(() {
        _parsing = false;
        _errorText = toApiException(e).message;
      });
    }
  }

  Future<void> _commitSelected() async {
    _revalidateBills();
    final toImport = _bills.where((b) => b.selected).toList();
    if (toImport.isEmpty || _selectedInvalidCount > 0 || _committing) return;

    setState(() {
      _committing = true;
      _errorText = null;
      _commitResult = null;
    });

    try {
      final res = await ref.read(importRepositoryProvider).commitPurchaseBills(
            autoCreateMissingMasters: _autoCreateMissingMasters,
            bills: toImport,
            isPurchase: widget.isPurchase,
            allowNegativeStock: !widget.isPurchase && _allowNegativeStock,
          );
      if (!mounted) return;

      if (res.importedCount > 0) {
        _importedAny = true;
        invalidateAllInvoiceProviders(ref);
        ref.invalidate(productsListProvider);
        ref.invalidate(partiesListProvider);
        ref.invalidate(dashboardInitProvider);
        ref.invalidate(dashboardWidgetsProvider);
        ref.invalidate(dashboardTrendProvider);
      }

      if (res.skippedCount == 0 && res.errors.isEmpty) {
        final billLabel = widget.isPurchase ? 'Purchase' : 'Sales';
        final partyLabel = widget.isPurchase ? 'Suppliers' : 'Customers';
        ScaffoldMessenger.of(context).showSnackBar(
          SnackBar(
            backgroundColor: AppTheme.statusSuccess,
            content: Text(
                'Imported ${res.importedCount} $billLabel Bill(s). New $partyLabel: ${res.createdSuppliersCount}, New Products: ${res.createdProductsCount}.'),
          ),
        );
        Navigator.of(context).pop(res.importedCount > 0);
        return;
      }

      setState(() {
        _committing = false;
        _commitResult = res;
      });
    } catch (e) {
      if (!mounted) return;
      setState(() {
        _committing = false;
        _errorText = toApiException(e).message;
      });
    }
  }

  @override
  Widget build(BuildContext context) {
    final billLabel = widget.isPurchase ? 'Purchase' : 'Sales';
    final partyLabel = widget.isPurchase ? 'Suppliers' : 'Customers';
    final theme = Theme.of(context);
    final colorScheme = theme.colorScheme;
    final isDark = theme.brightness == Brightness.dark;
    final bodyBg =
        isDark ? colorScheme.surfaceContainerLowest : colorScheme.surface;
    final headerBg = colorScheme.surface;
    final borderColor = isDark
        ? AppTheme.darkBorder
        : colorScheme.outlineVariant.withValues(alpha: 0.7);

    return Dialog(
      shape: RoundedRectangleBorder(borderRadius: BorderRadius.circular(16)),
      insetPadding: const EdgeInsets.symmetric(horizontal: 28, vertical: 24),
      child: ConstrainedBox(
        constraints: const BoxConstraints(maxWidth: 1180, maxHeight: 820),
        child: ClipRRect(
          borderRadius: BorderRadius.circular(16),
          child: CallbackShortcuts(
            bindings: <ShortcutActivator, VoidCallback>{
              const SingleActivator(LogicalKeyboardKey.escape): () {
                if (!_committing) Navigator.of(context).pop(_importedAny);
              },
            },
            child: Scaffold(
              backgroundColor: bodyBg,
              body: Column(
                children: [
                  // Header
                  Container(
                    width: double.infinity,
                    padding: const EdgeInsets.symmetric(
                        horizontal: 20, vertical: 12),
                    decoration: BoxDecoration(
                      color: headerBg,
                      border: Border(bottom: BorderSide(color: borderColor)),
                    ),
                child: Wrap(
                  spacing: 12,
                  runSpacing: 8,
                  alignment: WrapAlignment.spaceBetween,
                  crossAxisAlignment: WrapCrossAlignment.center,
                  children: [
                    Text(
                        widget.isPurchase
                            ? 'Offline Purchase Bill Bulk Import'
                            : 'Offline Sales Bill Bulk Import',
                        style: Theme.of(context).textTheme.titleLarge),
                    Wrap(
                      spacing: 8,
                      runSpacing: 8,
                      crossAxisAlignment: WrapCrossAlignment.center,
                      children: [
                        OutlinedButton.icon(
                          onPressed: _committing ? null : _addBlankBill,
                          icon: const Icon(Icons.add, size: 18),
                          label: const Text('Add Bill'),
                        ),
                        ElevatedButton.icon(
                          style: ElevatedButton.styleFrom(
                              minimumSize: const Size(210, 40)),
                          onPressed: (_committing ||
                                  _selectedCount == 0 ||
                                  _selectedInvalidCount > 0)
                              ? null
                              : _commitSelected,
                          icon: _committing
                              ? const SizedBox(
                                  width: 16,
                                  height: 16,
                                  child: CircularProgressIndicator(
                                      strokeWidth: 2, color: Colors.white),
                                )
                              : const Icon(Icons.check, size: 18),
                          label: Text(_committing
                              ? 'Importing...'
                              : 'Import $_selectedCount $billLabel Bills'),
                        ),
                        IconButton(
                          icon: const Icon(Icons.close),
                          tooltip: 'Close (Esc)',
                          onPressed: _committing
                              ? null
                              : () => Navigator.of(context).pop(_importedAny),
                        ),
                      ],
                    ),
                  ],
                ),
              ),

              // Body
              Expanded(
                child: SingleChildScrollView(
                  padding: const EdgeInsets.all(20),
                  child: Column(
                    crossAxisAlignment: CrossAxisAlignment.start,
                    children: [
                      Card(
                        child: Padding(
                          padding: const EdgeInsets.all(16),
                          child: Wrap(
                            spacing: 16,
                            runSpacing: 10,
                            crossAxisAlignment: WrapCrossAlignment.center,
                            children: [
                              ElevatedButton.icon(
                                style: ElevatedButton.styleFrom(
                                    minimumSize: const Size(220, 42)),
                                onPressed:
                                    (_parsing || _committing) ? null : _pickAndParse,
                                icon: _parsing
                                    ? const SizedBox(
                                        width: 16,
                                        height: 16,
                                        child: CircularProgressIndicator(
                                            strokeWidth: 2,
                                            color: Colors.white),
                                      )
                                    : const Icon(Icons.upload_file_outlined,
                                        size: 18),
                                label: Text(_parsing
                                    ? 'Parsing...'
                                    : 'Choose File (.pdf, .xlsx, .xls, .csv)'),
                              ),
                              Column(
                                crossAxisAlignment: CrossAxisAlignment.start,
                                children: [
                                  Text(
                                    widget.isPurchase
                                        ? '100% Offline Import — Structured Purchase PDF / Excel / CSV. Edit bill headers or line items below before importing.'
                                        : '100% Offline Import — Structured Sales PDF / Excel / CSV. Edit bill headers or line items below before importing.',
                                    style: TextStyle(
                                        fontSize: 12,
                                        color: colorScheme.onSurfaceVariant),
                                  ),
                                  if (_fileName != null)
                                    Text(
                                      'Loaded: $_fileName (${_detectedFormat ?? ''})',
                                      style: const TextStyle(
                                          fontSize: 12,
                                          fontWeight: FontWeight.w600),
                                    ),
                                ],
                              ),
                            ],
                          ),
                        ),
                      ),
                      if (_errorText != null) ...[
                        const SizedBox(height: 12),
                        Card(
                          color: AppTheme.statusError.withAlpha(20),
                          child: Padding(
                            padding: const EdgeInsets.all(12),
                            child: Text(
                              _errorText!,
                              style: const TextStyle(
                                  color: AppTheme.statusError,
                                  fontWeight: FontWeight.w600),
                            ),
                          ),
                        ),
                      ],
                      if (_commitResult != null) ...[
                        const SizedBox(height: 12),
                        Card(
                          color: AppTheme.statusWarning.withAlpha(18),
                          child: Padding(
                            padding: const EdgeInsets.all(14),
                            child: Column(
                              crossAxisAlignment: CrossAxisAlignment.start,
                              children: [
                                Row(
                                  children: [
                                    const Icon(Icons.info_outline,
                                        size: 18,
                                        color: AppTheme.statusWarning),
                                    const SizedBox(width: 8),
                                    Expanded(
                                      child: Text(
                                        'Imported ${_commitResult!.importedCount} $billLabel Bill(s) · Skipped: ${_commitResult!.skippedCount} · New $partyLabel: ${_commitResult!.createdSuppliersCount} · New Products: ${_commitResult!.createdProductsCount}',
                                        style: const TextStyle(
                                            fontWeight: FontWeight.w700,
                                            fontSize: 13),
                                      ),
                                    ),
                                    TextButton(
                                      onPressed: () =>
                                          Navigator.of(context).pop(true),
                                      child: const Text('Done & Close'),
                                    ),
                                  ],
                                ),
                                for (final err
                                    in _commitResult!.errors.take(8))
                                  Text('• $err',
                                      style: const TextStyle(
                                          fontSize: 12,
                                          color: AppTheme.statusError)),
                              ],
                            ),
                          ),
                        ),
                      ],
                      if (_parsing || _committing) ...[
                        const SizedBox(height: 12),
                        Card(
                          child: CheckBookLoadingView(
                            message: _parsing
                                ? 'Parsing bills...'
                                : 'Importing $billLabel bills...',
                          ),
                        ),
                      ],
                      if (_bills.isNotEmpty) ...[
                        const SizedBox(height: 12),
                        Card(
                          child: Padding(
                            padding: const EdgeInsets.symmetric(
                                horizontal: 16, vertical: 12),
                            child: Wrap(
                              spacing: 24,
                              runSpacing: 10,
                              alignment: WrapAlignment.spaceBetween,
                              crossAxisAlignment: WrapCrossAlignment.center,
                              children: [
                                Wrap(
                                  spacing: 20,
                                  runSpacing: 8,
                                  children: [
                                    _StatChip(
                                        label: 'Bills',
                                        value: '${_bills.length}'),
                                    _StatChip(
                                        label: 'Items', value: '$_totalItems'),
                                    _StatChip(
                                        label: 'Grand Total',
                                        value:
                                            '₹${_totalAmount.toStringAsFixed(2)}'),
                                    _StatChip(
                                        label: 'Duplicates',
                                        value: '$_duplicateCount'),
                                    if (_invalidCount > 0)
                                      _StatChip(
                                          label: 'Invalid',
                                          value: '$_invalidCount',
                                          valueColor: AppTheme.statusError),
                                  ],
                                ),
                                Wrap(
                                  spacing: 16,
                                  runSpacing: 8,
                                  crossAxisAlignment: WrapCrossAlignment.center,
                                  children: [
                                    Row(
                                      mainAxisSize: MainAxisSize.min,
                                      children: [
                                        Switch(
                                          value: _autoCreateMissingMasters,
                                          onChanged: _committing
                                              ? null
                                              : (v) => setState(() =>
                                                  _autoCreateMissingMasters = v),
                                        ),
                                        const SizedBox(width: 6),
                                        Text(
                                          widget.isPurchase
                                              ? 'Auto-create missing Suppliers & Products'
                                              : 'Auto-create missing Customers & Products',
                                          style: const TextStyle(
                                              fontSize: 13,
                                              fontWeight: FontWeight.w500),
                                        ),
                                      ],
                                    ),
                                    if (!widget.isPurchase)
                                      Row(
                                        mainAxisSize: MainAxisSize.min,
                                        children: [
                                          Switch(
                                            value: _allowNegativeStock,
                                            onChanged: _committing
                                                ? null
                                                : (v) => setState(() =>
                                                    _allowNegativeStock = v),
                                          ),
                                          const SizedBox(width: 6),
                                          const Text(
                                            'Allow negative stock',
                                            style: TextStyle(
                                                fontSize: 13,
                                                fontWeight: FontWeight.w500),
                                          ),
                                        ],
                                      ),
                                  ],
                                ),
                              ],
                            ),
                          ),
                        ),
                        const SizedBox(height: 12),
                        for (var bIdx = 0; bIdx < _bills.length; bIdx++) ...[
                          _BillPreviewCard(
                            key: ObjectKey(_bills[bIdx]),
                            bill: _bills[bIdx],
                            isPurchase: widget.isPurchase,
                            disabled: _committing,
                            onChanged: () => setState(() => _revalidateBills()),
                            onDeleteBill: () => _deleteBill(bIdx),
                          ),
                          const SizedBox(height: 10),
                        ],
                      ],
                    ],
                  ),
                ),
              ),
            ],
          ),
        ),
      ),
        ),
      ),
    );
  }
}

class _StatChip extends StatelessWidget {
  const _StatChip({
    required this.label,
    required this.value,
    this.valueColor,
  });

  final String label;
  final String value;
  final Color? valueColor;

  @override
  Widget build(BuildContext context) {
    final colorScheme = Theme.of(context).colorScheme;
    return Column(
      crossAxisAlignment: CrossAxisAlignment.start,
      mainAxisSize: MainAxisSize.min,
      children: [
        Text(label,
            style: TextStyle(
                fontSize: 11, color: colorScheme.onSurfaceVariant)),
        Text(value,
            style: TextStyle(
                fontSize: 15,
                fontWeight: FontWeight.w700,
                color: valueColor ?? colorScheme.onSurface)),
      ],
    );
  }
}

class _BillPreviewCard extends StatelessWidget {
  const _BillPreviewCard({
    super.key,
    required this.bill,
    required this.isPurchase,
    required this.disabled,
    required this.onChanged,
    required this.onDeleteBill,
  });

  final PurchaseBillImportDto bill;
  final bool isPurchase;
  final bool disabled;
  final VoidCallback onChanged;
  final VoidCallback onDeleteBill;

  @override
  Widget build(BuildContext context) {
    final badgeColor = bill.isDuplicate
        ? AppTheme.textMuted
        : (bill.isNewSupplier
            ? AppTheme.statusWarning
            : AppTheme.statusSuccess);
    final badgeText = bill.isDuplicate
        ? 'Duplicate'
        : (bill.isNewSupplier
            ? (isPurchase ? 'New Supplier' : 'New Customer')
            : 'Matched');

    final bKey = identityHashCode(bill);

    return Card(
      child: ExpansionTile(
        initiallyExpanded: bill.validationError != null,
        leading: Checkbox(
          value: bill.selected,
          onChanged: disabled
              ? null
              : (v) {
                  bill.selected = v ?? false;
                  onChanged();
                },
        ),
        title: Wrap(
          spacing: 12,
          runSpacing: 6,
          crossAxisAlignment: WrapCrossAlignment.center,
          children: [
            SizedBox(
              width: 220,
              child: TextFormField(
                key: ValueKey('bill_${bKey}_party'),
                initialValue: bill.supplierName,
                enabled: !disabled,
                style:
                    const TextStyle(fontWeight: FontWeight.w700, fontSize: 13.5),
                decoration: InputDecoration(
                  labelText: isPurchase ? 'Supplier Name *' : 'Customer Name *',
                  isDense: true,
                  errorText: bill.supplierName.trim().isEmpty ? 'Required' : null,
                  contentPadding:
                      const EdgeInsets.symmetric(horizontal: 8, vertical: 6),
                ),
                onChanged: (v) {
                  bill.supplierName = v;
                  bill.matchedSupplierId = null;
                  onChanged();
                },
              ),
            ),
            Container(
              padding: const EdgeInsets.symmetric(horizontal: 8, vertical: 2),
              decoration: BoxDecoration(
                color: badgeColor.withAlpha(24),
                borderRadius: BorderRadius.circular(4),
              ),
              child: Text(
                badgeText,
                style: TextStyle(
                  fontSize: 11,
                  fontWeight: FontWeight.w700,
                  color: badgeColor,
                ),
              ),
            ),
            if (bill.validationError != null)
              Container(
                padding:
                    const EdgeInsets.symmetric(horizontal: 8, vertical: 2),
                decoration: BoxDecoration(
                  color: AppTheme.statusError.withAlpha(20),
                  borderRadius: BorderRadius.circular(4),
                ),
                child: Text(
                  bill.validationError!,
                  style: const TextStyle(
                    fontSize: 11,
                    fontWeight: FontWeight.w600,
                    color: AppTheme.statusError,
                  ),
                ),
              ),
            IconButton(
              tooltip: 'Delete bill',
              icon: const Icon(Icons.delete_outline,
                  size: 18, color: AppTheme.statusError),
              onPressed: disabled ? null : onDeleteBill,
            ),
          ],
        ),
        subtitle: Padding(
          padding: const EdgeInsets.only(top: 8),
          child: Wrap(
            spacing: 16,
            runSpacing: 6,
            crossAxisAlignment: WrapCrossAlignment.center,
            children: [
              SizedBox(
                width: 145,
                child: TextFormField(
                  key: ValueKey('bill_${bKey}_no'),
                  initialValue: bill.billNo,
                  enabled: !disabled,
                  decoration: InputDecoration(
                    labelText: 'Bill No *',
                    isDense: true,
                    errorText: (bill.billNo.trim().isEmpty || bill.isDuplicate)
                        ? (bill.isDuplicate ? 'Duplicate' : 'Required')
                        : null,
                    contentPadding:
                        const EdgeInsets.symmetric(horizontal: 8, vertical: 6),
                  ),
                  style: const TextStyle(fontSize: 12),
                  onChanged: (v) {
                    bill.billNo = v;
                    onChanged();
                  },
                ),
              ),
              SizedBox(
                width: 155,
                child: SmartDateField(
                  label: 'Bill Date',
                  value: bill.billDate,
                  firstDate: DateTime(2000),
                  lastDate: DateTime(2100),
                  onChanged: (d) {
                    if (d != null) {
                      bill.billDate = DateTime.utc(d.year, d.month, d.day);
                      onChanged();
                    }
                  },
                ),
              ),
              Text(
                '${bill.items.length} item(s) · ₹${bill.grandTotal.toStringAsFixed(2)}',
                style: const TextStyle(
                    fontSize: 12, fontWeight: FontWeight.w600),
              ),
            ],
          ),
        ),
        children: [
          Padding(
            padding: const EdgeInsets.fromLTRB(16, 4, 16, 12),
            child: Column(
              crossAxisAlignment: CrossAxisAlignment.start,
              children: [
                DualAxisScrollView(
                  maxHeight: 340,
                  child: DataTable(
                    headingRowColor: WidgetStateProperty.all(
                      Theme.of(context).brightness == Brightness.dark
                          ? const Color(0xFF1E293B)
                          : Theme.of(context).colorScheme.surfaceContainerLow,
                    ),
                    columns: const [
                      DataColumn(label: Text('Product *')),
                      DataColumn(label: Text('HSN')),
                      DataColumn(label: Text('Qty *'), numeric: true),
                      DataColumn(label: Text('Free'), numeric: true),
                      DataColumn(label: Text('Rate'), numeric: true),
                      DataColumn(label: Text('Disc'), numeric: true),
                      DataColumn(label: Text('GST %'), numeric: true),
                      DataColumn(label: Text('Amount'), numeric: true),
                      DataColumn(label: Text('Del')),
                    ],
                    rows: List<DataRow>.generate(bill.items.length, (iIdx) {
                      final item = bill.items[iIdx];
                      final iKey = identityHashCode(item);
                      final prodBad = item.productName.trim().isEmpty;
                      final qtyBad = item.quantity <= 0;
                      final freeBad = item.freeQuantity < 0;
                      final rateBad = item.rate < 0;
                      final discBad = item.discount < 0;
                      final gstBad = item.gstPercent < 0 || item.gstPercent > 28;

                      return DataRow(cells: [
                        DataCell(_BillCell(
                          cellKey: ValueKey('item_${iKey}_prod'),
                          initialValue: item.productName,
                          width: 190,
                          hasError: prodBad,
                          enabled: !disabled,
                          onChanged: (v) {
                            item.productName = v;
                            item.matchedProductId = null;
                            onChanged();
                          },
                        )),
                        DataCell(_BillCell(
                          cellKey: ValueKey('item_${iKey}_hsn'),
                          initialValue: item.hsnCode,
                          width: 85,
                          enabled: !disabled,
                          onChanged: (v) => item.hsnCode = v,
                        )),
                        DataCell(_BillCell(
                          cellKey: ValueKey('item_${iKey}_qty'),
                          initialValue: item.quantity.toStringAsFixed(2),
                          width: 72,
                          hasError: qtyBad,
                          enabled: !disabled,
                          onChanged: (v) {
                            item.quantity = double.tryParse(v) ?? 0;
                            onChanged();
                          },
                        )),
                        DataCell(_BillCell(
                          cellKey: ValueKey('item_${iKey}_free'),
                          initialValue: item.freeQuantity.toStringAsFixed(2),
                          width: 65,
                          hasError: freeBad,
                          enabled: !disabled,
                          onChanged: (v) {
                            item.freeQuantity = double.tryParse(v) ?? -1;
                            onChanged();
                          },
                        )),
                        DataCell(_BillCell(
                          cellKey: ValueKey('item_${iKey}_rate'),
                          initialValue: item.rate.toStringAsFixed(2),
                          width: 85,
                          hasError: rateBad,
                          enabled: !disabled,
                          onChanged: (v) {
                            item.rate = double.tryParse(v) ?? -1;
                            onChanged();
                          },
                        )),
                        DataCell(_BillCell(
                          cellKey: ValueKey('item_${iKey}_disc'),
                          initialValue: item.discount.toStringAsFixed(2),
                          width: 72,
                          hasError: discBad,
                          enabled: !disabled,
                          onChanged: (v) {
                            item.discount = double.tryParse(v) ?? -1;
                            onChanged();
                          },
                        )),
                        DataCell(_BillCell(
                          cellKey: ValueKey('item_${iKey}_gst'),
                          initialValue: item.gstPercent.toStringAsFixed(0),
                          width: 62,
                          hasError: gstBad,
                          enabled: !disabled,
                          onChanged: (v) {
                            item.gstPercent = double.tryParse(v) ?? -1;
                            onChanged();
                          },
                        )),
                        DataCell(
                          Text(
                            '₹${item.netAmount.toStringAsFixed(2)}',
                            style: const TextStyle(fontWeight: FontWeight.w600),
                          ),
                        ),
                        DataCell(
                          IconButton(
                            tooltip: 'Delete item',
                            icon: const Icon(Icons.delete_outline,
                                size: 17, color: AppTheme.statusError),
                            onPressed: disabled
                                ? null
                                : () {
                                    bill.items.removeAt(iIdx);
                                    onChanged();
                                  },
                          ),
                        ),
                      ]);
                    }),
                  ),
                ),
                const SizedBox(height: 8),
                TextButton.icon(
                  onPressed: disabled
                      ? null
                      : () {
                          bill.items.add(
                            PurchaseBillImportItemDto(
                              productName: '',
                              quantity: 1,
                              rate: 0,
                              gstPercent: 5,
                            ),
                          );
                          onChanged();
                        },
                  icon: const Icon(Icons.add, size: 16),
                  label: const Text('Add Item Line'),
                ),
              ],
            ),
          ),
        ],
      ),
    );
  }
}

class _BillCell extends StatelessWidget {
  const _BillCell({
    required this.cellKey,
    required this.initialValue,
    required this.width,
    required this.enabled,
    required this.onChanged,
    this.hasError = false,
  });

  final Key cellKey;
  final String initialValue;
  final double width;
  final bool enabled;
  final ValueChanged<String> onChanged;
  final bool hasError;

  @override
  Widget build(BuildContext context) {
    return Container(
      width: width,
      padding: const EdgeInsets.symmetric(horizontal: 6, vertical: 2),
      decoration: hasError
          ? BoxDecoration(
              color: AppTheme.statusError.withAlpha(18),
              borderRadius: BorderRadius.circular(4),
              border: Border.all(color: AppTheme.statusError, width: 1.2),
            )
          : null,
      child: TextFormField(
        key: cellKey,
        initialValue: initialValue,
        enabled: enabled,
        style: TextStyle(
          fontSize: 12,
          color: hasError
              ? AppTheme.statusError
              : Theme.of(context).colorScheme.onSurface,
        ),
        decoration: const InputDecoration(
          isDense: true,
          contentPadding: EdgeInsets.symmetric(vertical: 5),
          border: InputBorder.none,
        ),
        onChanged: onChanged,
      ),
    );
  }
}
