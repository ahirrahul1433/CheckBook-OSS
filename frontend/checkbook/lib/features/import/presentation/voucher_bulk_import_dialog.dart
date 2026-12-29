import 'dart:convert';
import 'package:file_picker/file_picker.dart';
import 'package:flutter/services.dart';
import 'package:flutter_riverpod/flutter_riverpod.dart';
import 'package:material_ui/material_ui.dart';
import '../../../app/theme/theme.dart';
import '../../../core/network/api_error.dart';
import '../../../core/utils/file_save.dart';
import '../../../core/utils/inr_format.dart';
import '../../../core/widgets/checkbook_loading.dart';
import '../../../core/widgets/smart_date_field.dart';
import '../../../core/widgets/virtualized_data_table.dart';
import '../../auth/presentation/auth_notifier.dart';
import '../../dashboard/presentation/dashboard_controller.dart';
import '../../reports/presentation/report_providers.dart';
import '../../vouchers/domain/voucher_models.dart';
import '../../vouchers/presentation/voucher_providers.dart';
import '../data/import_repository.dart';
import '../domain/voucher_import_models.dart';

Future<bool?> showVoucherBulkImportDialog(BuildContext context) {
  return showDialog<bool>(
    context: context,
    useSafeArea: false,
    builder: (ctx) => const VoucherBulkImportDialog(),
  );
}

class VoucherBulkImportDialog extends ConsumerStatefulWidget {
  const VoucherBulkImportDialog({
    super.key,
    this.initialParsed,
  });

  final VoucherBulkParseResponseDto? initialParsed;

  @override
  ConsumerState<VoucherBulkImportDialog> createState() =>
      _VoucherBulkImportDialogState();
}

class _VoucherBulkImportDialogState
    extends ConsumerState<VoucherBulkImportDialog> {
  static const int _maxBytes = 15 * 1024 * 1024;
  static const String _templateCsv =
      'Date,VoucherType,From Account (Credit),To Account (Debit),Amount,UTR / Ref No,InstrumentType,Narration\n'
      '10/04/2026,Contra,HDFC Bank,Cash-in-Hand,25000,UTR20260410001,NEFT,Cash withdrawal for branch expenses\n'
      '11/04/2026,Receipt,ABC Traders,HDFC Bank,15000,UPI409812345,UPI,Received against invoice\n'
      '12/04/2026,Payment,Cash-in-Hand,Office Rent Expense,12000,,Cash,April office rent paid\n'
      '13/04/2026,Journal,Prepaid Insurance,Insurance Expense,3500,JV-APR-01,,Monthly insurance amortization\n';

  bool _parsing = false;
  bool _committing = false;
  bool _importedAny = false;
  bool _autoPost = true;
  bool _skipDuplicates = true;
  String? _fileName;
  String? _fileHash;
  String? _detectedFormat;
  String? _errorText;
  VoucherBulkCommitResponseDto? _commitResult;
  List<VoucherBulkImportRowDto> _rows = [];
  List<String> _warnings = [];
  final Set<int> _manuallyMappedCredits = {};
  final Set<int> _manuallyMappedDebits = {};

  @override
  void initState() {
    super.initState();
    final seed = widget.initialParsed;
    if (seed != null) {
      _detectedFormat = seed.detectedFormat;
      _fileHash = seed.fileHash;
      _rows = seed.rows;
      _warnings = seed.warnings;
      _revalidateRows();
    }
  }

  int? get _activeFyId =>
      (ref.read(authNotifierProvider).activeContext?.financialYear['id'] as num?)
          ?.toInt();

  int get _selectedCount => _rows.where((r) => r.selected).length;
  int get _selectedInvalidCount =>
      _rows.where((r) => r.selected && r.hasError).length;
  int get _validCount =>
      _rows.where((r) => !r.hasError && !r.isDuplicate).length;
  int get _errorCount => _rows.where((r) => r.hasError).length;
  int get _duplicateCount => _rows.where((r) => r.isDuplicate).length;
  double get _totalAmount =>
      _rows.fold(0.0, (s, r) => s + (r.amount > 0 ? r.amount : 0.0));

  void _revalidateRows() {
    for (final row in _rows) {
      final errs = <String>[];
      if (row.serverDateOrTypeError != null &&
          row.serverDateOrTypeError!.isNotEmpty) {
        errs.add(row.serverDateOrTypeError!);
      } else {
        if (row.voucherDate == null) {
          errs.add(row.rawDate.trim().isEmpty
              ? 'Voucher date is required.'
              : "Invalid voucher date '${row.rawDate}'.");
        }
        if (row.amount <= 0) {
          errs.add('Amount must be greater than 0.');
        }
      }

      if (row.creditAccountId == null) {
        errs.add(row.fromAccountName.trim().isEmpty
            ? 'From Account (Credit) is required.'
            : "From Account '${row.fromAccountName}' could not be resolved.");
      }
      if (row.debitAccountId == null) {
        errs.add(row.toAccountName.trim().isEmpty
            ? 'To Account (Debit) is required.'
            : "To Account '${row.toAccountName}' could not be resolved.");
      }
      if (row.creditAccountId != null &&
          row.debitAccountId != null &&
          row.creditAccountId == row.debitAccountId) {
        errs.add('Debit and Credit accounts cannot be the same.');
      }

      row.validationError = errs.isEmpty ? null : errs.join('; ');
      if (row.hasError) {
        row.selected = false;
      }
    }
  }

  void _onSkipDuplicatesChanged(bool value) {
    setState(() {
      _skipDuplicates = value;
      for (final row in _rows) {
        if (row.isDuplicate && !row.hasError) {
          row.selected = !value;
        }
      }
    });
  }

  Future<void> _downloadTemplate() async {
    try {
      final body = utf8.encode(_templateCsv);
      final bytes = Uint8List.fromList(<int>[0xEF, 0xBB, 0xBF, ...body]);
      final saved = await saveExportedFile(
        bytes: bytes,
        fileName: 'Voucher_Bulk_Import_Template.csv',
        mimeType: 'text/csv',
        dialogTitle: 'Save Voucher Import Template',
      );
      if (!mounted || saved == null) return;
      ScaffoldMessenger.of(context).showSnackBar(
        const SnackBar(
          backgroundColor: AppTheme.statusSuccess,
          content: Text('Saved Voucher_Bulk_Import_Template.csv'),
        ),
      );
    } catch (e) {
      if (!mounted) return;
      ScaffoldMessenger.of(context).showSnackBar(
        SnackBar(
          backgroundColor: AppTheme.statusError,
          content: Text('Failed to save template: $e'),
        ),
      );
    }
  }

  Future<void> _pickAndParse() async {
    final file = await FilePicker.pickFile(
      type: FileType.custom,
      allowedExtensions: const ['xlsx', 'xls', 'csv'],
    );
    if (file == null) return;
    final bytes = await file.readAsBytes();
    if (!mounted || bytes.isEmpty) return;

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
      final res = await ref.read(importRepositoryProvider).parseVouchers(
            bytes: bytes,
            fileName: file.name,
            financialYearId: _activeFyId,
          );
      if (!mounted) return;
      setState(() {
        _detectedFormat = res.detectedFormat;
        _fileHash = res.fileHash;
        _rows = res.rows;
        _warnings = res.warnings;
        _manuallyMappedCredits.clear();
        _manuallyMappedDebits.clear();
        _parsing = false;
        _revalidateRows();
        if (!_skipDuplicates) {
          for (final r in _rows) {
            if (r.isDuplicate && !r.hasError) {
              r.selected = true;
            }
          }
        }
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

    setState(() {
      _committing = true;
      _errorText = null;
      _commitResult = null;
    });

    try {
      final res = await ref.read(importRepositoryProvider).commitVouchers(
            rows: toImport,
            autoPost: _autoPost,
            skipDuplicates: _skipDuplicates,
            financialYearId: _activeFyId,
            fileName: _fileName,
            fileHash: _fileHash,
          );
      if (!mounted) return;

      if (res.importedCount > 0) {
        _importedAny = true;
        ref.invalidate(vouchersListProvider);
        ref.invalidate(pendingChequesProvider);
        invalidateAllReportProviders(ref);
        ref.invalidate(dashboardInitProvider);
        ref.invalidate(dashboardWidgetsProvider);
        ref.invalidate(dashboardTrendProvider);
      }

      if (res.skippedCount == 0 && res.errors.isEmpty) {
        ScaffoldMessenger.of(context).showSnackBar(
          SnackBar(
            backgroundColor: AppTheme.statusSuccess,
            content: Text(
              _autoPost
                  ? 'Imported & posted ${res.postedCount} voucher(s).'
                  : 'Imported ${res.importedCount} draft voucher(s).',
            ),
          ),
        );
        Navigator.of(context).pop(true);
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
    final theme = Theme.of(context);
    final colorScheme = theme.colorScheme;
    final isDark = theme.brightness == Brightness.dark;
    final bodyBg =
        isDark ? colorScheme.surfaceContainerLowest : colorScheme.surface;
    final headerBg = colorScheme.surface;
    final borderColor = isDark
        ? AppTheme.darkBorder
        : colorScheme.outlineVariant.withValues(alpha: 0.7);

    final accountsAsync = ref.watch(accountsListProvider);
    final activeAccounts = (accountsAsync.asData?.value ?? const <AccountDto>[])
        .where((a) => a.isActive)
        .toList()
      ..sort((a, b) =>
          a.accountName.toLowerCase().compareTo(b.accountName.toLowerCase()));

    final selectableRows = _rows.where((r) => !r.hasError).toList();
    final allSelectableChecked = selectableRows.isNotEmpty &&
        selectableRows.every((r) => r.selected);

    return Dialog(
      shape: RoundedRectangleBorder(borderRadius: BorderRadius.circular(16)),
      insetPadding: const EdgeInsets.symmetric(horizontal: 28, vertical: 24),
      child: ConstrainedBox(
        constraints: const BoxConstraints(maxWidth: 1220, maxHeight: 840),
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
                        Text('Voucher Bulk Import (Excel / CSV)',
                            style: theme.textTheme.titleLarge),
                        Wrap(
                          spacing: 8,
                          runSpacing: 8,
                          crossAxisAlignment: WrapCrossAlignment.center,
                          children: [
                            OutlinedButton.icon(
                              onPressed: _committing ? null : _downloadTemplate,
                              icon: const Icon(Icons.download_outlined,
                                  size: 18),
                              label: const Text('Download Template'),
                            ),
                            ElevatedButton.icon(
                              style: ElevatedButton.styleFrom(
                                  minimumSize: const Size(220, 40)),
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
                                  : (_autoPost
                                      ? 'Import & Post $_selectedCount Vouchers'
                                      : 'Import $_selectedCount Drafts')),
                            ),
                            IconButton(
                              icon: const Icon(Icons.close),
                              tooltip: 'Close (Esc)',
                              onPressed: _committing
                                  ? null
                                  : () =>
                                      Navigator.of(context).pop(_importedAny),
                            ),
                          ],
                        ),
                      ],
                    ),
                  ),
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
                                    onPressed: (_parsing || _committing)
                                        ? null
                                        : _pickAndParse,
                                    icon: _parsing
                                        ? const SizedBox(
                                            width: 16,
                                            height: 16,
                                            child: CircularProgressIndicator(
                                                strokeWidth: 2,
                                                color: Colors.white),
                                          )
                                        : const Icon(
                                            Icons.upload_file_outlined,
                                            size: 18),
                                    label: Text(_parsing
                                        ? 'Parsing...'
                                        : 'Choose File (.xlsx, .csv)'),
                                  ),
                                  Column(
                                    crossAxisAlignment:
                                        CrossAxisAlignment.start,
                                    children: [
                                      Text(
                                        'Supports Contra, Receipt, Payment, and Journal sheets. Columns: Date, VoucherType, From Account (Credit), To Account (Debit), Amount, UTR / Ref No, InstrumentType, Narration.',
                                        style: TextStyle(
                                            fontSize: 12,
                                            color:
                                                colorScheme.onSurfaceVariant),
                                      ),
                                      if (_fileName != null)
                                        Padding(
                                          padding:
                                              const EdgeInsets.only(top: 4),
                                          child: Text(
                                            'Loaded: $_fileName (${_detectedFormat ?? ''})',
                                            style: const TextStyle(
                                                fontSize: 12,
                                                fontWeight: FontWeight.w600),
                                          ),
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
                                            'Imported ${_commitResult!.importedCount} · Posted: ${_commitResult!.postedCount} · Skipped: ${_commitResult!.skippedCount}',
                                            style: const TextStyle(
                                                fontWeight: FontWeight.w700,
                                                fontSize: 13),
                                          ),
                                        ),
                                        TextButton(
                                          onPressed: () =>
                                              Navigator.of(context)
                                                  .pop(_importedAny),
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
                                    ? 'Parsing vouchers...'
                                    : 'Committing vouchers...',
                              ),
                            ),
                          ],
                          if (_rows.isNotEmpty) ...[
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
                                        _VoucherStatChip(
                                            label: 'Total Rows',
                                            value: '${_rows.length}'),
                                        _VoucherStatChip(
                                            label: 'Valid',
                                            value: '$_validCount',
                                            valueColor: AppTheme.statusSuccess),
                                        _VoucherStatChip(
                                            label: 'Duplicates',
                                            value: '$_duplicateCount',
                                            valueColor: _duplicateCount > 0
                                                ? AppTheme.statusWarning
                                                : null),
                                        if (_errorCount > 0)
                                          _VoucherStatChip(
                                              label: 'Errors',
                                              value: '$_errorCount',
                                              valueColor: AppTheme.statusError),
                                        _VoucherStatChip(
                                            label: 'Total Amount',
                                            value: formatInr(_totalAmount)),
                                      ],
                                    ),
                                    Wrap(
                                      spacing: 16,
                                      runSpacing: 8,
                                      crossAxisAlignment:
                                          WrapCrossAlignment.center,
                                      children: [
                                        Row(
                                          mainAxisSize: MainAxisSize.min,
                                          children: [
                                            Switch(
                                              value: _autoPost,
                                              onChanged: _committing
                                                  ? null
                                                  : (v) => setState(
                                                      () => _autoPost = v),
                                            ),
                                            const SizedBox(width: 6),
                                            const Text(
                                              'Auto-Post Vouchers',
                                              style: TextStyle(
                                                  fontSize: 13,
                                                  fontWeight: FontWeight.w500),
                                            ),
                                          ],
                                        ),
                                        Row(
                                          mainAxisSize: MainAxisSize.min,
                                          children: [
                                            Switch(
                                              value: _skipDuplicates,
                                              onChanged: _committing
                                                  ? null
                                                  : _onSkipDuplicatesChanged,
                                            ),
                                            const SizedBox(width: 6),
                                            const Text(
                                              'Skip Duplicates',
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
                            if (_warnings.isNotEmpty) ...[
                              const SizedBox(height: 8),
                              Card(
                                color: AppTheme.statusWarning.withAlpha(14),
                                child: Padding(
                                  padding: const EdgeInsets.all(10),
                                  child: Column(
                                    crossAxisAlignment:
                                        CrossAxisAlignment.start,
                                    children: [
                                      for (final w in _warnings.take(4))
                                        Text('• $w',
                                            style: const TextStyle(
                                                fontSize: 12,
                                                color: AppTheme.statusWarning,
                                                fontWeight: FontWeight.w500)),
                                      if (_warnings.length > 4)
                                        Text(
                                            '...and ${_warnings.length - 4} more warning(s)',
                                            style: TextStyle(
                                                fontSize: 11,
                                                color: colorScheme
                                                    .onSurfaceVariant)),
                                    ],
                                  ),
                                ),
                              ),
                            ],
                            const SizedBox(height: 12),
                            Card(
                              clipBehavior: Clip.antiAlias,
                              child: VirtualizedDataTable(
                                maxHeight: 450,
                                rowHeight: 52.0,
                                showCheckboxColumn: true,
                                onSelectAll: (_committing ||
                                        selectableRows.isEmpty)
                                    ? null
                                    : (_) {
                                        setState(() {
                                          final check = !allSelectableChecked;
                                          for (final r in selectableRows) {
                                            if (!check) {
                                              r.selected = false;
                                            } else if (!r.isDuplicate ||
                                                !_skipDuplicates) {
                                              r.selected = true;
                                            }
                                          }
                                        });
                                      },
                                isRowChecked: (idx) => _rows[idx].selected,
                                onRowCheckChanged: (idx, v) {
                                  final row = _rows[idx];
                                  if (_committing || row.hasError) return;
                                  setState(() {
                                    row.selected = v ?? false;
                                  });
                                },
                                isRowSelected: (idx) => _rows[idx].selected,
                                columns: const [
                                  VirtualizedColumn(
                                    label: Text('Date'),
                                    width: 95,
                                  ),
                                  VirtualizedColumn(
                                    label: Text('Type'),
                                    width: 85,
                                  ),
                                  VirtualizedColumn(
                                    label: Text('From Account (Cr)'),
                                    width: 220,
                                  ),
                                  VirtualizedColumn(
                                    label: Text('To Account (Dr)'),
                                    width: 220,
                                  ),
                                  VirtualizedColumn(
                                    label: Text('Amount'),
                                    width: 115,
                                    numeric: true,
                                  ),
                                  VirtualizedColumn(
                                    label: Text('Ref / UTR'),
                                    width: 145,
                                  ),
                                  VirtualizedColumn(
                                    label: Text('Status'),
                                    minWidth: 180,
                                    flex: 2,
                                  ),
                                ],
                                itemCount: _rows.length,
                                rowBuilder: (context, idx) {
                                  final row = _rows[idx];
                                  return [
                                    Text(
                                      row.voucherDate != null
                                          ? SmartDateParser.formatDdMmYyyy(
                                              row.voucherDate!)
                                          : (row.rawDate.isNotEmpty
                                              ? row.rawDate
                                              : '-'),
                                      style: TextStyle(
                                        fontSize: 12.5,
                                        color: row.voucherDate == null
                                            ? AppTheme.statusError
                                            : null,
                                      ),
                                    ),
                                    Text(
                                      row.voucherType,
                                      style: const TextStyle(
                                        fontSize: 12.5,
                                        fontWeight: FontWeight.w600,
                                      ),
                                    ),
                                    _AccountMappingCell(
                                      rawName: row.fromAccountName,
                                      accountId: row.creditAccountId,
                                      accountName: row.creditAccountName,
                                      accounts: activeAccounts,
                                      disabled: _committing,
                                      forceDropdown: _manuallyMappedCredits
                                              .contains(
                                                  identityHashCode(row)) ||
                                          (row.creditAccountId != null &&
                                              row.creditAccountId ==
                                                  row.debitAccountId),
                                      hasConflict:
                                          row.creditAccountId != null &&
                                              row.creditAccountId ==
                                                  row.debitAccountId,
                                      onSelected: (acc) {
                                        setState(() {
                                          _manuallyMappedCredits
                                              .add(identityHashCode(row));
                                          row.creditAccountId = acc?.id;
                                          row.creditAccountName =
                                              acc?.accountName;
                                          _revalidateRows();
                                          if (!row.hasError &&
                                              (!row.isDuplicate ||
                                                  !_skipDuplicates)) {
                                            row.selected = true;
                                          }
                                        });
                                      },
                                    ),
                                    _AccountMappingCell(
                                      rawName: row.toAccountName,
                                      accountId: row.debitAccountId,
                                      accountName: row.debitAccountName,
                                      accounts: activeAccounts,
                                      disabled: _committing,
                                      forceDropdown: _manuallyMappedDebits
                                              .contains(
                                                  identityHashCode(row)) ||
                                          (row.debitAccountId != null &&
                                              row.debitAccountId ==
                                                  row.creditAccountId),
                                      hasConflict: row.debitAccountId != null &&
                                          row.debitAccountId ==
                                              row.creditAccountId,
                                      onSelected: (acc) {
                                        setState(() {
                                          _manuallyMappedDebits
                                              .add(identityHashCode(row));
                                          row.debitAccountId = acc?.id;
                                          row.debitAccountName =
                                              acc?.accountName;
                                          _revalidateRows();
                                          if (!row.hasError &&
                                              (!row.isDuplicate ||
                                                  !_skipDuplicates)) {
                                            row.selected = true;
                                          }
                                        });
                                      },
                                    ),
                                    Text(
                                      formatInr(row.amount),
                                      style: TextStyle(
                                        fontSize: 12.5,
                                        fontWeight: FontWeight.w600,
                                        color: row.amount <= 0
                                            ? AppTheme.statusError
                                            : null,
                                      ),
                                    ),
                                    Column(
                                      mainAxisAlignment:
                                          MainAxisAlignment.center,
                                      crossAxisAlignment:
                                          CrossAxisAlignment.start,
                                      children: [
                                        Text(
                                          (row.instrumentNo != null &&
                                                  row.instrumentNo!.isNotEmpty)
                                              ? row.instrumentNo!
                                              : '-',
                                          overflow: TextOverflow.ellipsis,
                                          style:
                                              const TextStyle(fontSize: 12),
                                        ),
                                        if (row.instrumentType != null &&
                                            row.instrumentType!.isNotEmpty)
                                          Text(
                                            row.instrumentType!,
                                            overflow: TextOverflow.ellipsis,
                                            style: TextStyle(
                                              fontSize: 10.5,
                                              color:
                                                  colorScheme.onSurfaceVariant,
                                            ),
                                          ),
                                      ],
                                    ),
                                    _StatusCell(row: row),
                                  ];
                                },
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

class _AccountMappingCell extends StatelessWidget {
  const _AccountMappingCell({
    required this.rawName,
    required this.accountId,
    required this.accountName,
    required this.accounts,
    required this.disabled,
    required this.onSelected,
    this.forceDropdown = false,
    this.hasConflict = false,
  });

  final String rawName;
  final int? accountId;
  final String? accountName;
  final List<AccountDto> accounts;
  final bool disabled;
  final ValueChanged<AccountDto?> onSelected;
  final bool forceDropdown;
  final bool hasConflict;

  @override
  Widget build(BuildContext context) {
    final isResolved = accountId != null && accountId! > 0;

    if (isResolved && !forceDropdown) {
      final display = accountName?.isNotEmpty == true ? accountName! : rawName;
      return ConstrainedBox(
        constraints: const BoxConstraints(maxWidth: 210),
        child: Tooltip(
          message: rawName.isNotEmpty && rawName != display
              ? 'Matched from: $rawName'
              : display,
          child: Text(
            display,
            overflow: TextOverflow.ellipsis,
            style: const TextStyle(fontSize: 12.5, fontWeight: FontWeight.w500),
          ),
        ),
      );
    }

    final showErrorBorder = !isResolved || hasConflict;
    final validValue = accounts.any((a) => a.id == accountId) ? accountId : null;
    final theme = Theme.of(context);
    return Container(
      width: 215,
      padding: const EdgeInsets.symmetric(horizontal: 8, vertical: 2),
      decoration: BoxDecoration(
        color: showErrorBorder
            ? AppTheme.statusError.withAlpha(14)
            : theme.colorScheme.surfaceContainerLow,
        borderRadius: BorderRadius.circular(6),
        border: Border.all(
          color: showErrorBorder
              ? AppTheme.statusError
              : theme.colorScheme.outlineVariant,
          width: 1.1,
        ),
      ),
      child: DropdownButtonHideUnderline(
        child: DropdownButton<int>(
          value: validValue,
          isExpanded: true,
          isDense: true,
          hint: Text(
            rawName.isNotEmpty ? 'Map: $rawName' : 'Select Account *',
            overflow: TextOverflow.ellipsis,
            style: TextStyle(
              fontSize: 12,
              color: showErrorBorder
                  ? AppTheme.statusError
                  : theme.colorScheme.onSurfaceVariant,
              fontWeight: FontWeight.w600,
            ),
          ),
          items: [
            for (final acc in accounts)
              DropdownMenuItem<int>(
                value: acc.id,
                child: Text(
                  acc.accountName,
                  overflow: TextOverflow.ellipsis,
                  style: const TextStyle(fontSize: 12),
                ),
              ),
          ],
          onChanged: disabled
              ? null
              : (id) {
                  final found = accounts.where((a) => a.id == id).firstOrNull;
                  onSelected(found);
                },
        ),
      ),
    );
  }
}

class _StatusCell extends StatelessWidget {
  const _StatusCell({required this.row});

  final VoucherBulkImportRowDto row;

  @override
  Widget build(BuildContext context) {
    final Color color;
    final String label = row.statusLabel;
    final String? detail;

    if (row.hasError) {
      color = AppTheme.statusError;
      detail = row.validationError;
    } else if (row.isDuplicate) {
      color = AppTheme.statusWarning;
      detail = row.duplicateReason ?? 'Duplicate reference';
    } else {
      color = AppTheme.statusSuccess;
      detail = null;
    }

    final badge = Container(
      padding: const EdgeInsets.symmetric(horizontal: 8, vertical: 3),
      decoration: BoxDecoration(
        color: color.withAlpha(24),
        borderRadius: BorderRadius.circular(4),
      ),
      child: Text(
        label,
        style: TextStyle(
          fontSize: 11,
          fontWeight: FontWeight.w700,
          color: color,
        ),
      ),
    );

    if (detail == null || detail.isEmpty) return badge;

    return Tooltip(
      message: detail,
      child: Row(
        mainAxisSize: MainAxisSize.min,
        children: [
          badge,
          const SizedBox(width: 6),
          ConstrainedBox(
            constraints: const BoxConstraints(maxWidth: 160),
            child: Text(
              detail,
              overflow: TextOverflow.ellipsis,
              style: TextStyle(fontSize: 11, color: color),
            ),
          ),
        ],
      ),
    );
  }
}

class _VoucherStatChip extends StatelessWidget {
  const _VoucherStatChip({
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
