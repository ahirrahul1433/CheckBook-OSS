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
import '../data/import_repository.dart';
import '../domain/import_models.dart';

Future<bool?> showBulkImportDialog(
  BuildContext context, {
  required String entityType,
}) {
  return showDialog<bool>(
    context: context,
    useSafeArea: false,
    builder: (ctx) => BulkImportDialog(entityType: entityType),
  );
}

class BulkImportDialog extends ConsumerStatefulWidget {
  const BulkImportDialog({
    super.key,
    required this.entityType,
    this.initialParsed,
  });

  final String entityType;
  final BulkImportParseResponseDto? initialParsed;

  @override
  ConsumerState<BulkImportDialog> createState() => _BulkImportDialogState();
}

class _BulkImportDialogState extends ConsumerState<BulkImportDialog> {
  static const int _maxBytes = 15 * 1024 * 1024;
  static final RegExp _gstinRegex =
      RegExp(r'^[0-9]{2}[A-Z]{5}[0-9]{4}[A-Z][1-9A-Z]Z[0-9A-Z]$');

  bool _parsing = false;
  bool _committing = false;
  bool _importedAny = false;
  bool _migrationMode = false;
  int _committedProgress = 0;
  int _committedTotal = 0;
  DateTime? _openingAsOnDate;
  String? _fileName;
  String? _sourceFormat;
  String? _errorText;
  BulkImportCommitResponseDto? _commitResult;
  List<BulkImportRowDto> _rows = [];
  Set<String> _existingMasterNames = {};
  Set<String> _existingMasterSecondary = {};
  late String _activeEntityType;

  bool get _isProduct => _activeEntityType.toLowerCase() == 'product';
  bool get _isAccount => _activeEntityType.toLowerCase() == 'account';
  int get _selectedCount => _rows.where((r) => r.selected).length;
  int get _selectedInvalidCount =>
      _rows.where((r) => r.selected && r.isInvalid).length;
  int get _invalidCount => _rows.where((r) => r.isInvalid).length;
  int get _duplicateCount =>
      _rows.where((r) => r.isDuplicate && !r.isInvalid).length;
  int get _reviewCount =>
      _rows.where((r) => r.needsReview && !r.isDuplicate && !r.isInvalid).length;
  int get _readyCount =>
      _rows.where((r) => !r.isDuplicate && !r.isInvalid).length;

  @override
  void initState() {
    super.initState();
    _activeEntityType = widget.entityType;
    _seedExistingLookups();
    final seed = widget.initialParsed;
    if (seed != null) {
      _sourceFormat = seed.sourceFormat;
      _rows = seed.rows;
      _revalidateRows();
    }
  }

  void _seedExistingLookups() {
    if (_isProduct) {
      final prods = ref.read(productsListProvider).asData?.value;
      if (prods != null) {
        _existingMasterNames =
            prods.map((p) => p.productName.trim().toLowerCase()).toSet();
        _existingMasterSecondary =
            prods.map((p) => p.productCode.trim().toLowerCase()).toSet();
      }
    } else {
      final parties = ref.read(partiesListProvider).asData?.value;
      if (parties != null) {
        _existingMasterNames =
            parties.map((p) => p.partyName.trim().toLowerCase()).toSet();
        _existingMasterSecondary = parties
            .where((p) => p.mobileNo.trim().isNotEmpty)
            .map((p) => p.mobileNo.trim())
            .toSet();
      }
    }
  }

  void _revalidateRows() {
    _seedExistingLookups();
    final seenPrimary = <String>{};
    final seenSecondary = <String>{};

    for (var i = 0; i < _rows.length; i++) {
      final row = _rows[i];
      if (row.originalRowNumber <= 0) {
        row.originalRowNumber = row.rowNumber > 0 ? row.rowNumber : (i + 1);
      }
      final errors = <String>[];
      var isDup = false;
      String? dupReason;

      if (_isProduct) {
        final nameKey = row.productName.trim().toLowerCase();
        final codeKey = row.productCode.trim().toLowerCase();
        if (nameKey.isEmpty) {
          errors.add('Product Name is required.');
        }
        if (row.gstPercent < 0 || row.gstPercent > 28) {
          errors.add('GST % must be between 0 and 28.');
        }
        if (row.purchasePrice < 0 || row.salePrice < 0) {
          errors.add('Prices cannot be negative.');
        }
        if (row.openingStock < 0 || row.reorderLevel < 0) {
          errors.add('Stock cannot be negative.');
        }
        if (nameKey.isNotEmpty &&
            (_existingMasterNames.contains(nameKey) ||
                !seenPrimary.add(nameKey))) {
          isDup = true;
          dupReason = 'Duplicate Product Name';
        } else if (codeKey.isNotEmpty &&
            (_existingMasterSecondary.contains(codeKey) ||
                !seenSecondary.add(codeKey))) {
          isDup = true;
          dupReason = 'Duplicate Product Code';
        }
      } else if (_isAccount) {
        final effectiveName = (row.accountName.trim().isNotEmpty
                ? row.accountName
                : row.partyName)
            .trim();
        final nameKey = effectiveName.toLowerCase();
        if (nameKey.isEmpty) {
          errors.add('Account Name is required.');
        }
        if (row.accountGroup.trim().isEmpty) {
          errors.add('Account Group is required.');
        }
        if (nameKey.isNotEmpty && !seenPrimary.add(nameKey)) {
          isDup = true;
          dupReason = 'Duplicate Account Name';
        }
      } else {
        final nameKey = row.partyName.trim().toLowerCase();
        final mobileKey = row.mobileNo.trim();
        final gstinNorm = row.gstin.trim().toUpperCase();
        if (nameKey.isEmpty) {
          errors.add('Party Name is required.');
        }
        if (gstinNorm.isNotEmpty && !_gstinRegex.hasMatch(gstinNorm)) {
          errors.add('Invalid GSTIN format.');
        }
        if (row.creditDays < 0) {
          errors.add('Credit days cannot be negative.');
        }
        if (nameKey.isNotEmpty &&
            (_existingMasterNames.contains(nameKey) ||
                !seenPrimary.add(nameKey))) {
          isDup = true;
          dupReason = 'Duplicate $_activeEntityType Name';
        } else if (row.matchStatus == 'ExistingPartyMatch') {
          isDup = true;
          dupReason = row.duplicateReason ?? 'Matches existing party alias';
        } else if (mobileKey.isNotEmpty &&
            (_existingMasterSecondary.contains(mobileKey) ||
                !seenSecondary.add(mobileKey))) {
          isDup = true;
          dupReason = 'Duplicate Mobile No';
        }
      }

      row.validationErrors = errors;
      row.isDuplicate = isDup;
      row.duplicateReason = dupReason;
      if (errors.isNotEmpty) {
        row.selected = false;
      }
    }
  }

  void _addBlankRow() {
    setState(() {
      _commitResult = null;
      _errorText = null;
      _rows = [
        ..._rows,
        BulkImportRowDto(
          rowNumber: _rows.length + 1,
          selected: true,
        ),
      ];
      _revalidateRows();
    });
  }

  void _deleteRow(int index) {
    setState(() {
      final next = List<BulkImportRowDto>.from(_rows)..removeAt(index);
      _rows = next;
      _revalidateRows();
    });
  }

  Future<void> _pickAndParse() async {
    final file = await FilePicker.pickFile(
      type: FileType.custom,
      allowedExtensions: const [
        'xlsx',
        'xls',
        'csv',
        'pdf',
        'png',
        'jpg',
        'jpeg',
        'webp',
      ],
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
      final parsed = await ref.read(importRepositoryProvider).parseFile(
            entityType: _activeEntityType,
            bytes: bytes,
            fileName: file.name,
          );
      if (!mounted) return;
      setState(() {
        _rows = parsed.rows;
        _sourceFormat = parsed.sourceFormat;
        _parsing = false;
        _revalidateRows();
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
    _revalidateRows();
    final toImport = _rows.where((r) => r.selected).toList();
    if (toImport.isEmpty || _selectedInvalidCount > 0 || _committing) return;

    if (_migrationMode && _openingAsOnDate == null) {
      setState(() {
        _errorText =
            'Opening Balance Date is required when Migration Mode (Atomic) is enabled.';
      });
      return;
    }

    const int chunkSize = 25;
    int totalImported = 0;
    int totalSkipped = 0;
    final allErrors = <String>[];
    BulkImportReconciliationSummaryDto? lastRecon;

    setState(() {
      _committing = true;
      _committedProgress = 0;
      _committedTotal = toImport.length;
      _errorText = null;
      _commitResult = null;
    });

    try {
      final repo = ref.read(importRepositoryProvider);
      if (_migrationMode) {
        final idempotencyKey =
            'imp-${DateTime.now().microsecondsSinceEpoch}-${toImport.length}';
        setState(() => _committedProgress = toImport.length);
        final res = await repo.commitRows(
          entityType: _activeEntityType,
          rows: toImport,
          openingAsOnDate: _openingAsOnDate,
          openingDate: _openingAsOnDate,
          atomicAllOrNothing: true,
          migrationMode: true,
          fileName: _fileName,
          idempotencyKey: idempotencyKey,
        );
        totalImported = res.importedCount;
        totalSkipped = res.skippedCount;
        allErrors.addAll(res.errors);
        lastRecon = res.reconciliationSummary;
        if (!mounted) return;
      } else {
        for (var start = 0; start < toImport.length; start += chunkSize) {
          final end = (start + chunkSize).clamp(0, toImport.length);
          if (mounted) {
            setState(() {
              _committedProgress = end;
            });
          }
          final chunk = toImport.sublist(start, end);
          final res = await repo.commitRows(
            entityType: _activeEntityType,
            rows: chunk,
            openingAsOnDate: _openingAsOnDate,
            openingDate: _openingAsOnDate,
            fileName: _fileName,
          );
          totalImported += res.importedCount;
          totalSkipped += res.skippedCount;
          allErrors.addAll(res.errors);
          lastRecon = res.reconciliationSummary ?? lastRecon;
          if (!mounted) return;
        }
      }

      if (totalImported > 0) {
        _importedAny = true;
        if (_isProduct) {
          ref.invalidate(productsListProvider);
          ref.invalidate(productCategoriesProvider);
          ref.invalidate(productGroupsProvider);
        } else {
          ref.invalidate(partiesListProvider);
        }
        ref.invalidate(dashboardInitProvider);
        ref.invalidate(dashboardWidgetsProvider);
        ref.invalidate(dashboardTrendProvider);
      }

      final aggregated = BulkImportCommitResponseDto(
        importedCount: totalImported,
        skippedCount: totalSkipped,
        errors: allErrors,
        reconciliationSummary: lastRecon,
      );

      if (aggregated.skippedCount == 0 &&
          aggregated.errors.isEmpty &&
          aggregated.reconciliationSummary == null) {
        ScaffoldMessenger.of(context).showSnackBar(
          SnackBar(
            backgroundColor: AppTheme.statusSuccess,
            content: Text(
                'Imported ${aggregated.importedCount} $_activeEntityType(s).'),
          ),
        );
        Navigator.of(context).pop(aggregated.importedCount > 0);
        return;
      }

      setState(() {
        _committing = false;
        _commitResult = aggregated;
      });
    } catch (e) {
      if (totalImported > 0) {
        _importedAny = true;
        if (_isProduct) {
          ref.invalidate(productsListProvider);
          ref.invalidate(productCategoriesProvider);
          ref.invalidate(productGroupsProvider);
        } else {
          ref.invalidate(partiesListProvider);
        }
        ref.invalidate(dashboardInitProvider);
        ref.invalidate(dashboardWidgetsProvider);
        ref.invalidate(dashboardTrendProvider);
      }
      if (!mounted) return;
      setState(() {
        _committing = false;
        _errorText = toApiException(e).message;
      });
    }
  }

  @override
  Widget build(BuildContext context) {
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
                    Wrap(
                      spacing: 12,
                      runSpacing: 8,
                      crossAxisAlignment: WrapCrossAlignment.center,
                      children: [
                        Text('Smart Bulk Import — ${_activeEntityType}s',
                            style: Theme.of(context).textTheme.titleLarge),
                        if (!_isProduct)
                          SegmentedButton<String>(
                            segments: const [
                              ButtonSegment(
                                value: 'Customer',
                                label: Text('Customer'),
                              ),
                              ButtonSegment(
                                value: 'Supplier',
                                label: Text('Supplier'),
                              ),
                              ButtonSegment(
                                value: 'Account',
                                label: Text('Account (GL)'),
                              ),
                            ],
                            selected: {_activeEntityType},
                            onSelectionChanged: _committing
                                ? null
                                : (v) => setState(() {
                                      _activeEntityType = v.first;
                                      _revalidateRows();
                                    }),
                          ),
                      ],
                    ),
                    Wrap(
                      spacing: 8,
                      runSpacing: 8,
                      crossAxisAlignment: WrapCrossAlignment.center,
                      children: [
                        FilterChip(
                          key: const Key('bulk_import_migration_mode'),
                          label: const Text('Migration Mode (Atomic)'),
                          selected: _migrationMode,
                          onSelected: _committing
                              ? null
                              : (v) => setState(() => _migrationMode = v),
                        ),
                        SizedBox(
                          width: 200,
                          child: SmartDateField(
                            key: const Key('bulk_import_as_on_date'),
                            value: _openingAsOnDate,
                            label: _migrationMode
                                ? 'Opening Date *'
                                : 'Opening As on Date',
                            hintText: _migrationMode
                                ? 'Required (FY)'
                                : 'FY Start Date',
                            allowEmpty: !_migrationMode,
                            enabled: !_committing,
                            onChanged: (d) =>
                                setState(() => _openingAsOnDate = d),
                          ),
                        ),
                        OutlinedButton.icon(
                          onPressed: _committing ? null : _addBlankRow,
                          icon: const Icon(Icons.add, size: 18),
                          label: const Text('Add Row'),
                        ),
                        ElevatedButton.icon(
                          style: ElevatedButton.styleFrom(
                              minimumSize: const Size(180, 40)),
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
                              ? 'Importing $_committedProgress / $_committedTotal...'
                              : 'Import Selected ($_selectedCount)'),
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
                                    minimumSize: const Size(200, 42)),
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
                                    : 'Choose File (.xlsx, .xls, .csv, .pdf, Photo)'),
                              ),
                              Column(
                                crossAxisAlignment: CrossAxisAlignment.start,
                                children: [
                                  Text(
                                    'Supports Excel (.xlsx, .xls), CSV (.csv), PDF or Photo (.pdf, .png, .jpg). Edit cells directly before committing.',
                                    style: TextStyle(
                                        fontSize: 12,
                                        color: colorScheme.onSurfaceVariant),
                                  ),
                                  if (_fileName != null)
                                    Text(
                                      'Loaded: $_fileName (${_sourceFormat ?? ''}) · ${_rows.length} rows',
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
                        _CommitResultBanner(
                          title: 'Import Commit Summary',
                          summary:
                              'Imported ${_commitResult!.importedCount} $_activeEntityType(s). Skipped: ${_commitResult!.skippedCount}.',
                          errors: _commitResult!.errors,
                          reconciliation: _commitResult!.reconciliationSummary,
                          onCloseDone: () => Navigator.of(context).pop(true),
                        ),
                      ],
                      if (_parsing || _committing) ...[
                        const SizedBox(height: 12),
                        Card(
                          child: CheckBookLoadingView(
                            message: _parsing
                                ? 'Parsing file and checking duplicates...'
                                : 'Importing $_committedProgress / $_committedTotal rows...',
                          ),
                        ),
                      ],
                      if (_rows.isNotEmpty) ...[
                        const SizedBox(height: 12),
                        Card(
                          child: Padding(
                            padding: const EdgeInsets.symmetric(
                                horizontal: 16, vertical: 10),
                            child: Wrap(
                              spacing: 12,
                              runSpacing: 8,
                              crossAxisAlignment: WrapCrossAlignment.center,
                              children: [
                                _CountChip(
                                    label: 'Ready: $_readyCount',
                                    color: AppTheme.statusSuccess),
                                _CountChip(
                                    label: 'Duplicates: $_duplicateCount',
                                    color: AppTheme.statusWarning),
                                if (_reviewCount > 0)
                                  _CountChip(
                                      label: 'Review: $_reviewCount',
                                      color: AppTheme.primaryBlue),
                                _CountChip(
                                    label: 'Invalid: $_invalidCount',
                                    color: AppTheme.statusError),
                                if (_selectedInvalidCount > 0)
                                  Text(
                                    'Fix or unselect $_selectedInvalidCount invalid row(s) before committing.',
                                    style: const TextStyle(
                                      color: AppTheme.statusError,
                                      fontSize: 12,
                                      fontWeight: FontWeight.w600,
                                    ),
                                  ),
                              ],
                            ),
                          ),
                        ),
                        const SizedBox(height: 12),
                        Card(
                          child: DualAxisScrollView(
                            maxHeight: 460,
                            child: DataTable(
                              headingRowColor: WidgetStateProperty.all(
                                isDark
                                    ? const Color(0xFF1E293B)
                                    : colorScheme.surfaceContainerLow,
                              ),
                              columns: _isProduct
                                  ? const [
                                      DataColumn(label: Text('Use')),
                                      DataColumn(label: Text('Row #')),
                                      DataColumn(label: Text('Status')),
                                      DataColumn(label: Text('Product Name *')),
                                      DataColumn(label: Text('Category')),
                                      DataColumn(label: Text('Group')),
                                      DataColumn(label: Text('Code')),
                                      DataColumn(label: Text('HSN')),
                                      DataColumn(label: Text('GST %')),
                                      DataColumn(label: Text('Purc. Rate')),
                                      DataColumn(label: Text('Sale Rate')),
                                      DataColumn(label: Text('MRP')),
                                      DataColumn(label: Text('Op. Stock')),
                                      DataColumn(label: Text('Delete')),
                                    ]
                                  : _isAccount
                                      ? const [
                                          DataColumn(label: Text('Use')),
                                          DataColumn(label: Text('Row #')),
                                          DataColumn(label: Text('Status')),
                                          DataColumn(label: Text('Account Name *')),
                                          DataColumn(label: Text('Code')),
                                          DataColumn(label: Text('Account Group *')),
                                          DataColumn(label: Text('Op. Bal')),
                                          DataColumn(label: Text('Delete')),
                                        ]
                                      : const [
                                          DataColumn(label: Text('Use')),
                                          DataColumn(label: Text('Row #')),
                                          DataColumn(label: Text('Status')),
                                          DataColumn(label: Text('Party Name *')),
                                          DataColumn(label: Text('Alias')),
                                          DataColumn(label: Text('Area')),
                                          DataColumn(label: Text('City')),
                                          DataColumn(label: Text('Pincode')),
                                          DataColumn(label: Text('Mobile')),
                                          DataColumn(label: Text('GSTIN')),
                                          DataColumn(label: Text('PAN')),
                                          DataColumn(label: Text('Cr. Days')),
                                          DataColumn(label: Text('Op. Bal')),
                                          DataColumn(label: Text('Delete')),
                                        ],
                              rows: List<DataRow>.generate(_rows.length, (idx) {
                                final row = _rows[idx];
                                final badgeColor = row.isInvalid
                                    ? AppTheme.statusError
                                    : (row.isDuplicate
                                        ? AppTheme.statusWarning
                                        : (row.needsReview
                                            ? AppTheme.primaryBlue
                                            : AppTheme.statusSuccess));
                                final statusBadge = Tooltip(
                                  message: row.isInvalid
                                      ? row.validationErrors.join('\n')
                                      : (row.duplicateReason ??
                                          row.reviewReason ??
                                          'Ready'),
                                  child: Container(
                                    padding: const EdgeInsets.symmetric(
                                        horizontal: 8, vertical: 3),
                                    decoration: BoxDecoration(
                                      color: badgeColor.withAlpha(20),
                                      borderRadius: BorderRadius.circular(4),
                                    ),
                                    child: Text(
                                      row.statusLabel,
                                      style: TextStyle(
                                        fontSize: 11,
                                        fontWeight: FontWeight.w700,
                                        color: badgeColor,
                                      ),
                                    ),
                                  ),
                                );
                                final rowNumCell = DataCell(
                                  Text(
                                    '${row.originalRowNumber > 0 ? row.originalRowNumber : row.rowNumber}',
                                    style: const TextStyle(
                                        fontSize: 12,
                                        fontWeight: FontWeight.w600),
                                  ),
                                );

                                final checkCell = DataCell(
                                  Checkbox(
                                    value: row.selected,
                                    onChanged: _committing
                                        ? null
                                        : (v) => setState(() {
                                              row.selected = v ?? false;
                                            }),
                                  ),
                                );

                                final deleteCell = DataCell(
                                  IconButton(
                                    tooltip: 'Delete row',
                                    icon: const Icon(Icons.delete_outline,
                                        size: 18, color: AppTheme.statusError),
                                    onPressed: _committing
                                        ? null
                                        : () => _deleteRow(idx),
                                  ),
                                );

                                final rowKey = identityHashCode(row);
                                if (_isProduct) {
                                  final nameBad = row.productName.trim().isEmpty ||
                                      row.duplicateReason == 'Duplicate Product Name';
                                  final codeBad =
                                      row.duplicateReason == 'Duplicate Product Code';
                                  final gstBad =
                                      row.gstPercent < 0 || row.gstPercent > 28;
                                  final purcBad = row.purchasePrice < 0;
                                  final saleBad = row.salePrice < 0;
                                  final stockBad = row.openingStock < 0;

                                  return DataRow(cells: [
                                    checkCell,
                                    rowNumCell,
                                    DataCell(statusBadge),
                                    DataCell(_InlineEditCell(
                                      cellKey: ValueKey('prod_${rowKey}_name'),
                                      initialValue: row.productName,
                                      width: 210,
                                      hasError: nameBad,
                                      onChanged: (v) => setState(() {
                                        row.productName = v;
                                        _revalidateRows();
                                      }),
                                    )),
                                    DataCell(_InlineEditCell(
                                      cellKey: ValueKey('prod_${rowKey}_cat'),
                                      initialValue: row.category,
                                      width: 110,
                                      onChanged: (v) => row.category = v,
                                    )),
                                    DataCell(_InlineEditCell(
                                      cellKey: ValueKey('prod_${rowKey}_grp'),
                                      initialValue: row.productGroup,
                                      width: 110,
                                      onChanged: (v) => row.productGroup = v,
                                    )),
                                    DataCell(_InlineEditCell(
                                      cellKey: ValueKey('prod_${rowKey}_code'),
                                      initialValue: row.productCode,
                                      width: 100,
                                      hasError: codeBad,
                                      onChanged: (v) => setState(() {
                                        row.productCode = v;
                                        _revalidateRows();
                                      }),
                                    )),
                                    DataCell(_InlineEditCell(
                                      cellKey: ValueKey('prod_${rowKey}_hsn'),
                                      initialValue: row.hsnCode,
                                      width: 90,
                                      onChanged: (v) => row.hsnCode = v,
                                    )),
                                    DataCell(_InlineEditCell(
                                      cellKey: ValueKey('prod_${rowKey}_gst'),
                                      initialValue:
                                          row.gstPercent.toStringAsFixed(0),
                                      width: 65,
                                      hasError: gstBad,
                                      onChanged: (v) => setState(() {
                                        row.gstPercent =
                                            double.tryParse(v) ?? -1;
                                        _revalidateRows();
                                      }),
                                    )),
                                    DataCell(_InlineEditCell(
                                      cellKey: ValueKey('prod_${rowKey}_purc'),
                                      initialValue:
                                          row.purchasePrice.toStringAsFixed(2),
                                      width: 90,
                                      hasError: purcBad,
                                      onChanged: (v) => setState(() {
                                        row.purchasePrice =
                                            double.tryParse(v) ?? -1;
                                        _revalidateRows();
                                      }),
                                    )),
                                    DataCell(_InlineEditCell(
                                      cellKey: ValueKey('prod_${rowKey}_sale'),
                                      initialValue:
                                          row.salePrice.toStringAsFixed(2),
                                      width: 90,
                                      hasError: saleBad,
                                      onChanged: (v) => setState(() {
                                        row.salePrice =
                                            double.tryParse(v) ?? -1;
                                        _revalidateRows();
                                      }),
                                    )),
                                    DataCell(_InlineEditCell(
                                      cellKey: ValueKey('prod_${rowKey}_mrp'),
                                      initialValue: row.mrp.toStringAsFixed(2),
                                      width: 85,
                                      onChanged: (v) =>
                                          row.mrp = double.tryParse(v) ?? 0,
                                    )),
                                    DataCell(_InlineEditCell(
                                      cellKey: ValueKey('prod_${rowKey}_stock'),
                                      initialValue:
                                          row.openingStock.toStringAsFixed(2),
                                      width: 85,
                                      hasError: stockBad,
                                      onChanged: (v) => setState(() {
                                        row.openingStock =
                                            double.tryParse(v) ?? -1;
                                        _revalidateRows();
                                      }),
                                    )),
                                    deleteCell,
                                  ]);
                                }

                                if (_isAccount) {
                                  final accName = row.accountName.trim().isNotEmpty
                                      ? row.accountName
                                      : row.partyName;
                                  final accNameBad = accName.trim().isEmpty ||
                                      (row.duplicateReason?.contains('Name') ??
                                          false);
                                  final grpBad =
                                      row.accountGroup.trim().isEmpty;
                                  final drCr = row.openingBalanceType.isNotEmpty
                                      ? row.openingBalanceType
                                      : (row.openingBalance < 0 ? 'Cr' : 'Dr');
                                  final drCrColor = drCr.toLowerCase() == 'cr'
                                      ? AppTheme.statusWarning
                                      : AppTheme.primaryBlue;

                                  return DataRow(cells: [
                                    checkCell,
                                    rowNumCell,
                                    DataCell(statusBadge),
                                    DataCell(_InlineEditCell(
                                      cellKey: ValueKey('acc_${rowKey}_name'),
                                      initialValue: accName,
                                      width: 210,
                                      hasError: accNameBad,
                                      onChanged: (v) => setState(() {
                                        row.accountName = v;
                                        row.partyName = v;
                                        _revalidateRows();
                                      }),
                                    )),
                                    DataCell(_InlineEditCell(
                                      cellKey: ValueKey('acc_${rowKey}_code'),
                                      initialValue: row.accountCode,
                                      width: 100,
                                      onChanged: (v) => row.accountCode = v,
                                    )),
                                    DataCell(_InlineEditCell(
                                      cellKey: ValueKey('acc_${rowKey}_grp'),
                                      initialValue: row.accountGroup,
                                      width: 160,
                                      hasError: grpBad,
                                      onChanged: (v) => setState(() {
                                        row.accountGroup = v;
                                        _revalidateRows();
                                      }),
                                    )),
                                    DataCell(Row(
                                      mainAxisSize: MainAxisSize.min,
                                      children: [
                                        _InlineEditCell(
                                          cellKey: ValueKey('acc_${rowKey}_ob'),
                                          initialValue: row.openingBalance
                                              .abs()
                                              .toStringAsFixed(2),
                                          width: 95,
                                          onChanged: (v) => setState(() {
                                            row.openingBalance =
                                                double.tryParse(v) ?? 0;
                                          }),
                                        ),
                                        const SizedBox(width: 6),
                                        InkWell(
                                          key: ValueKey('acc_${rowKey}_drcr'),
                                          borderRadius:
                                              BorderRadius.circular(4),
                                          onTap: _committing
                                              ? null
                                              : () => setState(() {
                                                    row.openingBalanceType =
                                                        drCr.toLowerCase() ==
                                                                'cr'
                                                            ? 'Dr'
                                                            : 'Cr';
                                                  }),
                                          child: Container(
                                            padding: const EdgeInsets.symmetric(
                                                horizontal: 6, vertical: 2),
                                            decoration: BoxDecoration(
                                              color: drCrColor.withAlpha(20),
                                              borderRadius:
                                                  BorderRadius.circular(4),
                                            ),
                                            child: Text(
                                              drCr.toUpperCase(),
                                              style: TextStyle(
                                                fontSize: 10,
                                                fontWeight: FontWeight.w700,
                                                color: drCrColor,
                                              ),
                                            ),
                                          ),
                                        ),
                                      ],
                                    )),
                                    deleteCell,
                                  ]);
                                }

                                final isSupplier =
                                    _activeEntityType.toLowerCase() ==
                                        'supplier';
                                final isDb = row.openingBalanceType.isNotEmpty
                                    ? row.openingBalanceType.toLowerCase() ==
                                        'dr'
                                    : (isSupplier
                                        ? row.openingBalance < 0
                                        : row.openingBalance >= 0);
                                final drCrLabel = isDb ? 'DR' : 'CR';
                                final drCrColor = isDb
                                    ? AppTheme.primaryBlue
                                    : AppTheme.statusWarning;

                                final partyNameBad = row.partyName.trim().isEmpty ||
                                    (row.duplicateReason?.contains('Name') ??
                                        false);
                                final mobileBad =
                                    row.duplicateReason == 'Duplicate Mobile No';
                                final gstinTrim = row.gstin.trim().toUpperCase();
                                final gstinBad = gstinTrim.isNotEmpty &&
                                    !_gstinRegex.hasMatch(gstinTrim);
                                final crBad = row.creditDays < 0;

                                return DataRow(cells: [
                                  checkCell,
                                  rowNumCell,
                                  DataCell(statusBadge),
                                  DataCell(_InlineEditCell(
                                    cellKey: ValueKey('pty_${rowKey}_name'),
                                    initialValue: row.partyName,
                                    width: 190,
                                    hasError: partyNameBad,
                                    onChanged: (v) => setState(() {
                                      row.partyName = v;
                                      _revalidateRows();
                                    }),
                                  )),
                                  DataCell(_InlineEditCell(
                                    cellKey: ValueKey('pty_${rowKey}_alias'),
                                    initialValue: row.aliasName,
                                    width: 120,
                                    onChanged: (v) => row.aliasName = v,
                                  )),
                                  DataCell(_InlineEditCell(
                                    cellKey: ValueKey('pty_${rowKey}_area'),
                                    initialValue: row.area,
                                    width: 110,
                                    onChanged: (v) => row.area = v,
                                  )),
                                  DataCell(_InlineEditCell(
                                    cellKey: ValueKey('pty_${rowKey}_city'),
                                    initialValue: row.city,
                                    width: 110,
                                    onChanged: (v) => row.city = v,
                                  )),
                                  DataCell(_InlineEditCell(
                                    cellKey: ValueKey('pty_${rowKey}_pin'),
                                    initialValue: row.pincode,
                                    width: 80,
                                    onChanged: (v) => row.pincode = v,
                                  )),
                                  DataCell(_InlineEditCell(
                                    cellKey: ValueKey('pty_${rowKey}_mob'),
                                    initialValue: row.mobileNo,
                                    width: 115,
                                    hasError: mobileBad,
                                    onChanged: (v) => setState(() {
                                      row.mobileNo = v;
                                      _revalidateRows();
                                    }),
                                  )),
                                  DataCell(_InlineEditCell(
                                    cellKey: ValueKey('pty_${rowKey}_gstin'),
                                    initialValue: row.gstin,
                                    width: 145,
                                    hasError: gstinBad,
                                    onChanged: (v) => setState(() {
                                      row.gstin = v;
                                      _revalidateRows();
                                    }),
                                  )),
                                  DataCell(_InlineEditCell(
                                    cellKey: ValueKey('pty_${rowKey}_pan'),
                                    initialValue: row.pan,
                                    width: 105,
                                    onChanged: (v) => row.pan = v,
                                  )),
                                  DataCell(_InlineEditCell(
                                    cellKey: ValueKey('pty_${rowKey}_cr'),
                                    initialValue: row.creditDays.toString(),
                                    width: 70,
                                    hasError: crBad,
                                    onChanged: (v) => setState(() {
                                      row.creditDays = int.tryParse(v) ?? -1;
                                      _revalidateRows();
                                    }),
                                  )),
                                  DataCell(Row(
                                    mainAxisSize: MainAxisSize.min,
                                    children: [
                                      _InlineEditCell(
                                        cellKey: ValueKey('pty_${rowKey}_ob'),
                                        initialValue: row.openingBalance
                                            .toStringAsFixed(2),
                                        width: 95,
                                        onChanged: (v) => setState(() {
                                          row.openingBalance =
                                              double.tryParse(v) ?? 0;
                                        }),
                                      ),
                                      const SizedBox(width: 6),
                                      Tooltip(
                                        message: 'Click to toggle DB / CR',
                                        child: InkWell(
                                          key: ValueKey('pty_${rowKey}_drcr'),
                                          borderRadius:
                                              BorderRadius.circular(4),
                                          onTap: _committing
                                              ? null
                                              : () => setState(() {
                                                    row.openingBalance =
                                                        -row.openingBalance;
                                                  }),
                                          child: Container(
                                            padding: const EdgeInsets.symmetric(
                                                horizontal: 6, vertical: 2),
                                            decoration: BoxDecoration(
                                              color: drCrColor.withAlpha(20),
                                              borderRadius:
                                                  BorderRadius.circular(4),
                                            ),
                                            child: Text(
                                              drCrLabel,
                                              style: TextStyle(
                                                fontSize: 10,
                                                fontWeight: FontWeight.w700,
                                                color: drCrColor,
                                              ),
                                            ),
                                          ),
                                        ),
                                      ),
                                    ],
                                  )),
                                  deleteCell,
                                ]);
                              }),
                            ),
                          ),
                        ),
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

class _CountChip extends StatelessWidget {
  const _CountChip({required this.label, required this.color});
  final String label;
  final Color color;

  @override
  Widget build(BuildContext context) {
    return Container(
      padding: const EdgeInsets.symmetric(horizontal: 10, vertical: 4),
      decoration: BoxDecoration(
        color: color.withAlpha(20),
        borderRadius: BorderRadius.circular(6),
      ),
      child: Text(
        label,
        style: TextStyle(
          fontSize: 12,
          fontWeight: FontWeight.w700,
          color: color,
        ),
      ),
    );
  }
}

class _CommitResultBanner extends StatelessWidget {
  const _CommitResultBanner({
    required this.title,
    required this.summary,
    required this.errors,
    required this.onCloseDone,
    this.reconciliation,
  });

  final String title;
  final String summary;
  final List<String> errors;
  final BulkImportReconciliationSummaryDto? reconciliation;
  final VoidCallback onCloseDone;

  @override
  Widget build(BuildContext context) {
    final hasErrors = errors.isNotEmpty;
    final bannerColor =
        hasErrors ? AppTheme.statusWarning : AppTheme.statusSuccess;
    return Card(
      color: bannerColor.withAlpha(18),
      child: Padding(
        padding: const EdgeInsets.all(14),
        child: Column(
          crossAxisAlignment: CrossAxisAlignment.start,
          children: [
            Row(
              children: [
                Icon(
                  hasErrors ? Icons.info_outline : Icons.check_circle_outline,
                  size: 18,
                  color: bannerColor,
                ),
                const SizedBox(width: 8),
                Expanded(
                  child: Text(
                    '$title — $summary',
                    style: const TextStyle(
                        fontWeight: FontWeight.w700, fontSize: 13),
                  ),
                ),
                TextButton(
                  onPressed: onCloseDone,
                  child: const Text('Done & Close'),
                ),
              ],
            ),
            if (reconciliation != null) ...[
              const SizedBox(height: 8),
              Wrap(
                spacing: 12,
                runSpacing: 6,
                children: [
                  _CountChip(
                    label: 'Batch #${reconciliation!.batchId}',
                    color: AppTheme.primaryBlue,
                  ),
                  _CountChip(
                    label: 'Imported: ${reconciliation!.importedCount}',
                    color: AppTheme.statusSuccess,
                  ),
                  _CountChip(
                    label: 'Skipped: ${reconciliation!.skippedCount}',
                    color: AppTheme.statusWarning,
                  ),
                  _CountChip(
                    label:
                        'Total Opening Dr: ${reconciliation!.totalOpeningDebit.toStringAsFixed(2)}',
                    color: AppTheme.primaryBlue,
                  ),
                  _CountChip(
                    label:
                        'Total Opening Cr: ${reconciliation!.totalOpeningCredit.toStringAsFixed(2)}',
                    color: AppTheme.statusWarning,
                  ),
                  _CountChip(
                    label:
                        'Difference: ${reconciliation!.balanceDifference.toStringAsFixed(2)}',
                    color: reconciliation!.balanceDifference == 0
                        ? AppTheme.statusSuccess
                        : AppTheme.statusError,
                  ),
                ],
              ),
            ],
            if (errors.isNotEmpty) ...[
              const SizedBox(height: 6),
              for (final err in errors.take(8))
                Text('• $err',
                    style: const TextStyle(
                        fontSize: 12, color: AppTheme.statusError)),
            ],
          ],
        ),
      ),
    );
  }
}

class _InlineEditCell extends StatelessWidget {
  const _InlineEditCell({
    required this.cellKey,
    required this.initialValue,
    required this.width,
    required this.onChanged,
    this.hasError = false,
  });

  final Key cellKey;
  final String initialValue;
  final double width;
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
        style: TextStyle(
          fontSize: 12.5,
          color: hasError
              ? AppTheme.statusError
              : Theme.of(context).colorScheme.onSurface,
        ),
        decoration: const InputDecoration(
          isDense: true,
          contentPadding: EdgeInsets.symmetric(vertical: 6),
          border: InputBorder.none,
        ),
        onChanged: onChanged,
      ),
    );
  }
}
