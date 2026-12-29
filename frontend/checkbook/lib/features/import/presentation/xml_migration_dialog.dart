import 'dart:math' as math;
import 'dart:typed_data';
import 'package:file_picker/file_picker.dart';
import 'package:flutter_riverpod/flutter_riverpod.dart';
import 'package:material_ui/material_ui.dart';
import 'package:phosphoricons_flutter/phosphoricons_flutter.dart';
import '../../../app/theme/theme.dart';
import '../../../core/network/api_error.dart';
import '../../inventory/presentation/inventory_providers.dart';
import '../../parties/presentation/party_providers.dart';
import '../../vouchers/presentation/voucher_providers.dart';
import '../data/import_repository.dart';
import '../domain/import_models.dart';

class XmlMigrationDialog extends ConsumerStatefulWidget {
  const XmlMigrationDialog({
    super.key,
    this.initialPreview,
  });

  final XmlMigrationPreviewDto? initialPreview;

  @override
  ConsumerState<XmlMigrationDialog> createState() =>
      _XmlMigrationDialogState();
}

class _XmlMigrationDialogState extends ConsumerState<XmlMigrationDialog> {
  static final RegExp _gstinRegex =
      RegExp(r'^[0-9]{2}[A-Z]{5}[0-9]{4}[A-Z][1-9A-Z]Z[0-9A-Z]$');

  String? _fileName;
  Uint8List? _fileBytes;
  XmlMigrationPreviewDto? _preview;
  bool _loading = false;
  bool _committing = false;
  String? _error;

  Set<String> _serverDupGroups = {};
  Set<String> _serverDupLedgers = {};
  Set<String> _serverDupProducts = {};

  @override
  void initState() {
    super.initState();
    final seed = widget.initialPreview;
    if (seed != null) {
      _fileName = seed.fileName;
      _preview = seed;
      _captureServerDuplicates(seed);
      _revalidatePreview();
    }
  }

  void _captureServerDuplicates(XmlMigrationPreviewDto p) {
    _serverDupGroups = p.groups
        .where((g) => g.isDuplicate && g.name.trim().isNotEmpty)
        .map((g) => g.name.trim().toLowerCase())
        .toSet();
    _serverDupLedgers = p.ledgers
        .where((l) => l.isDuplicate && l.name.trim().isNotEmpty)
        .map((l) => l.name.trim().toLowerCase())
        .toSet();
    _serverDupProducts = p.stockItems
        .where((s) => s.isDuplicate && s.name.trim().isNotEmpty)
        .map((s) => s.name.trim().toLowerCase())
        .toSet();
  }

  int get _validationErrorCount {
    final p = _preview;
    if (p == null) return 0;
    return p.groups.where((g) => g.validationError != null).length +
        p.ledgers.where((l) => l.validationError != null).length +
        p.stockItems.where((s) => s.validationError != null).length;
  }

  void _revalidatePreview() {
    final p = _preview;
    if (p == null) return;

    final seenGroups = <String>{};
    for (final g in p.groups) {
      final key = g.name.trim().toLowerCase();
      g.validationError = key.isEmpty ? 'Group name required' : null;
      g.isDuplicate = key.isNotEmpty &&
          (_serverDupGroups.contains(key) || !seenGroups.add(key));
    }

    final seenLedgers = <String>{};
    for (final l in p.ledgers) {
      final key = l.name.trim().toLowerCase();
      final gstinNorm = l.gstin.trim().toUpperCase();
      String? err;
      if (key.isEmpty) {
        err = 'Name required';
      } else if (gstinNorm.isNotEmpty && !_gstinRegex.hasMatch(gstinNorm)) {
        err = 'Invalid GSTIN';
      } else if (l.openingBalance < 0) {
        err = 'Negative opening balance';
      }
      l.validationError = err;
      l.isDuplicate = key.isNotEmpty &&
          (_serverDupLedgers.contains(key) || !seenLedgers.add(key));
    }

    final seenStock = <String>{};
    for (final s in p.stockItems) {
      final key = s.name.trim().toLowerCase();
      String? err;
      if (key.isEmpty) {
        err = 'Stock item name required';
      } else if (s.gstPercent < 0 || s.gstPercent > 28) {
        err = 'GST % must be 0–28';
      } else if (s.openingQty < 0 || s.openingRate < 0) {
        err = 'Negative qty or rate';
      }
      s.validationError = err;
      s.isDuplicate = key.isNotEmpty &&
          (_serverDupProducts.contains(key) || !seenStock.add(key));
    }

    p.groupCount = p.groups.length;
    p.duplicateGroups = p.groups.where((g) => g.isDuplicate).length;
    p.partyCount = p.ledgers.where((l) => l.classification == 'Party').length;
    p.duplicateParties = p.ledgers
        .where((l) => l.classification == 'Party' && l.isDuplicate)
        .length;
    p.accountCount =
        p.ledgers.where((l) => l.classification != 'Party').length;
    p.duplicateAccounts = p.ledgers
        .where((l) => l.classification != 'Party' && l.isDuplicate)
        .length;
    p.productCount = p.stockItems.length;
    p.duplicateProducts = p.stockItems.where((s) => s.isDuplicate).length;
  }

  Future<void> _pickAndParseXml() async {
    setState(() => _error = null);

    final file = await FilePicker.pickFile(
      type: FileType.custom,
      allowedExtensions: const ['xml'],
    );
    if (!mounted) return;
    if (file == null) return;

    final bytes = await file.readAsBytes();
    if (!mounted) return;
    if (bytes.isEmpty) {
      setState(() => _error = 'Selected XML file could not be read.');
      return;
    }

    setState(() {
      _loading = true;
      _fileName = file.name;
      _fileBytes = bytes;
    });

    try {
      final preview = await ref
          .read(importRepositoryProvider)
          .parseXmlMigration(fileName: file.name, bytes: bytes);
      if (!mounted) return;
      setState(() {
        _preview = preview;
        _captureServerDuplicates(preview);
        _revalidatePreview();
        _loading = false;
      });
    } catch (e) {
      if (!mounted) return;
      setState(() {
        _loading = false;
        _error = toApiException(e).message;
      });
    }
  }

  Future<void> _commitMigration() async {
    final preview = _preview;
    if (preview == null || _committing || _validationErrorCount > 0) return;

    setState(() {
      _committing = true;
      _error = null;
    });

    try {
      final result = await ref.read(importRepositoryProvider).commitXmlMigration(
            fileName: _fileName ?? preview.fileName,
            bytes: _fileBytes,
            editedPreview: preview,
          );
      if (!mounted) return;
      ref.invalidate(accountsListProvider);
      ref.invalidate(partiesListProvider);
      ref.invalidate(productsListProvider);
      Navigator.of(context).pop(result);
    } catch (e) {
      if (!mounted) return;
      setState(() {
        _committing = false;
        _error = toApiException(e).message;
      });
    }
  }

  @override
  Widget build(BuildContext context) {
    final p = _preview;
    final screenWidth = MediaQuery.sizeOf(context).width;
    final screenHeight = MediaQuery.sizeOf(context).height;
    final dialogWidth = math.min(980.0, math.max(320.0, screenWidth - 32));
    final tableHeight = math.min(340.0, math.max(200.0, screenHeight * 0.42));

    return AlertDialog(
      titlePadding: const EdgeInsets.fromLTRB(20, 16, 12, 8),
      insetPadding: const EdgeInsets.symmetric(horizontal: 16, vertical: 16),
      title: Row(
        children: [
          const Icon(PhosphorIconsRegular.fileArrowUp,
              color: AppTheme.primaryBlue, size: 22),
          const SizedBox(width: 10),
          const Expanded(
            child: Text('XML Data Migration (Master.xml)'),
          ),
          IconButton(
            tooltip: 'Close',
            onPressed: _committing ? null : () => Navigator.of(context).pop(),
            icon: const Icon(Icons.close, size: 18),
          ),
        ],
      ),
      content: SizedBox(
        width: dialogWidth,
        child: SingleChildScrollView(
          child: Column(
            crossAxisAlignment: CrossAxisAlignment.start,
            mainAxisSize: MainAxisSize.min,
            children: [
              const Text(
                'Upload your accounting Master XML export to preview, inline edit, and migrate Account Groups, Parties, Ledger Accounts, and Stock Items with opening balances.',
                style: TextStyle(color: AppTheme.textSecondary, fontSize: 13),
              ),
              const SizedBox(height: 14),
              Wrap(
                spacing: 12,
                runSpacing: 8,
                crossAxisAlignment: WrapCrossAlignment.center,
                children: [
                  ElevatedButton.icon(
                    onPressed:
                        (_loading || _committing) ? null : _pickAndParseXml,
                    icon: const Icon(Icons.upload_file_outlined, size: 18),
                    label: const Text('Pick Accounting XML'),
                  ),
                  if (_fileName != null)
                    Chip(
                      avatar: const Icon(Icons.description_outlined, size: 16),
                      label: Text(_fileName!),
                    ),
                ],
              ),
              if (_loading) ...[
                const SizedBox(height: 14),
                const LinearProgressIndicator(minHeight: 2),
              ],
              if (_error != null) ...[
                const SizedBox(height: 12),
                Container(
                  width: double.infinity,
                  padding: const EdgeInsets.all(10),
                  decoration: BoxDecoration(
                    color: AppTheme.statusError.withAlpha(20),
                    borderRadius: BorderRadius.circular(8),
                    border:
                        Border.all(color: AppTheme.statusError.withAlpha(90)),
                  ),
                  child: Text(
                    _error!,
                    style: const TextStyle(
                        color: AppTheme.statusError, fontSize: 12.5),
                  ),
                ),
              ],
              if (p != null) ...[
                const SizedBox(height: 14),
                Wrap(
                  spacing: 10,
                  runSpacing: 10,
                  crossAxisAlignment: WrapCrossAlignment.center,
                  children: [
                    _PreviewMetricChip(
                      label: 'Groups',
                      total: p.groupCount,
                      duplicates: p.duplicateGroups,
                    ),
                    _PreviewMetricChip(
                      label: 'Parties',
                      total: p.partyCount,
                      duplicates: p.duplicateParties,
                    ),
                    _PreviewMetricChip(
                      label: 'Ledger Accounts',
                      total: p.accountCount,
                      duplicates: p.duplicateAccounts,
                    ),
                    _PreviewMetricChip(
                      label: 'Products / Stock',
                      total: p.productCount,
                      duplicates: p.duplicateProducts,
                    ),
                  ],
                ),
                if (_validationErrorCount > 0) ...[
                  const SizedBox(height: 8),
                  Text(
                    'Fix $_validationErrorCount highlighted invalid field(s) before committing migration.',
                    style: const TextStyle(
                      color: AppTheme.statusError,
                      fontSize: 12,
                      fontWeight: FontWeight.w600,
                    ),
                  ),
                ],
                if (p.warnings.isNotEmpty) ...[
                  const SizedBox(height: 8),
                  for (final w in p.warnings)
                    Text('• $w',
                        style: const TextStyle(
                            fontSize: 12, color: AppTheme.statusWarning)),
                ],
                const SizedBox(height: 12),
                DefaultTabController(
                  length: 3,
                  child: Column(
                    crossAxisAlignment: CrossAxisAlignment.start,
                    children: [
                      TabBar(
                        isScrollable: true,
                        tabs: [
                          Tab(text: 'Groups (${p.groups.length})'),
                          Tab(text: 'Parties & Accounts (${p.ledgers.length})'),
                          Tab(text: 'Stock Items (${p.stockItems.length})'),
                        ],
                      ),
                      const SizedBox(height: 8),
                      SizedBox(
                        height: tableHeight,
                        child: TabBarView(
                          children: [
                            _buildGroupsTab(p),
                            _buildLedgersTab(p),
                            _buildStockTab(p),
                          ],
                        ),
                      ),
                    ],
                  ),
                ),
              ],
            ],
          ),
        ),
      ),
      actions: [
        TextButton(
          onPressed: _committing ? null : () => Navigator.of(context).pop(),
          child: const Text('Cancel'),
        ),
        ElevatedButton.icon(
          onPressed: (p == null ||
                  _committing ||
                  _loading ||
                  _validationErrorCount > 0)
              ? null
              : _commitMigration,
          icon: _committing
              ? const SizedBox(
                  width: 16,
                  height: 16,
                  child: CircularProgressIndicator(
                      strokeWidth: 2, color: Colors.white),
                )
              : const Icon(Icons.check_circle_outline, size: 18),
          label: Text(_committing ? 'Migrating...' : 'Commit Migration'),
        ),
      ],
    );
  }

  Widget _buildGroupsTab(XmlMigrationPreviewDto p) {
    return Column(
      crossAxisAlignment: CrossAxisAlignment.start,
      children: [
        TextButton.icon(
          onPressed: _committing
              ? null
              : () => setState(() {
                    p.groups.add(XmlGroupPreviewDto(
                      name: '',
                      parentGroup: '',
                      nature: 'Asset',
                    ));
                    _revalidatePreview();
                  }),
          icon: const Icon(Icons.add, size: 16),
          label: const Text('Add Group'),
        ),
        Expanded(
          child: SingleChildScrollView(
            child: SingleChildScrollView(
              scrollDirection: Axis.horizontal,
              child: DataTable(
                headingRowColor: WidgetStateProperty.all(AppTheme.bgPage),
                columns: const [
                  DataColumn(label: Text('Status')),
                  DataColumn(label: Text('Group Name *')),
                  DataColumn(label: Text('Parent Group')),
                  DataColumn(label: Text('Nature')),
                  DataColumn(label: Text('Del')),
                ],
                rows: List<DataRow>.generate(p.groups.length, (i) {
                  final g = p.groups[i];
                  final gKey = identityHashCode(g);
                  return DataRow(cells: [
                    DataCell(_RowStatusBadge(
                      error: g.validationError,
                      isDuplicate: g.isDuplicate,
                    )),
                    DataCell(_XmlEditCell(
                      cellKey: ValueKey('xg_${gKey}_name'),
                      initialValue: g.name,
                      width: 190,
                      hasError: g.validationError != null,
                      enabled: !_committing,
                      onChanged: (v) => setState(() {
                        g.name = v;
                        _revalidatePreview();
                      }),
                    )),
                    DataCell(_XmlEditCell(
                      cellKey: ValueKey('xg_${gKey}_parent'),
                      initialValue: g.parentGroup,
                      width: 160,
                      enabled: !_committing,
                      onChanged: (v) => g.parentGroup = v,
                    )),
                    DataCell(DropdownButton<String>(
                      value: const ['Asset', 'Liability', 'Income', 'Expense']
                              .contains(g.nature)
                          ? g.nature
                          : 'Asset',
                      underline: const SizedBox.shrink(),
                      items: const ['Asset', 'Liability', 'Income', 'Expense']
                          .map((n) => DropdownMenuItem(value: n, child: Text(n)))
                          .toList(),
                      onChanged: _committing
                          ? null
                          : (v) {
                              if (v != null) setState(() => g.nature = v);
                            },
                    )),
                    DataCell(IconButton(
                      icon: const Icon(Icons.delete_outline,
                          size: 17, color: AppTheme.statusError),
                      onPressed: _committing
                          ? null
                          : () => setState(() {
                                p.groups.removeAt(i);
                                _revalidatePreview();
                              }),
                    )),
                  ]);
                }),
              ),
            ),
          ),
        ),
      ],
    );
  }

  Widget _buildLedgersTab(XmlMigrationPreviewDto p) {
    return Column(
      crossAxisAlignment: CrossAxisAlignment.start,
      children: [
        TextButton.icon(
          onPressed: _committing
              ? null
              : () => setState(() {
                    p.ledgers.add(XmlLedgerPreviewDto(
                      name: '',
                      parentGroup: 'Sundry Debtors',
                      classification: 'Party',
                      partyType: 'Customer',
                    ));
                    _revalidatePreview();
                  }),
          icon: const Icon(Icons.add, size: 16),
          label: const Text('Add Ledger / Party'),
        ),
        Expanded(
          child: SingleChildScrollView(
            child: SingleChildScrollView(
              scrollDirection: Axis.horizontal,
              child: DataTable(
                headingRowColor: WidgetStateProperty.all(AppTheme.bgPage),
                columns: const [
                  DataColumn(label: Text('Status')),
                  DataColumn(label: Text('Name *')),
                  DataColumn(label: Text('Class')),
                  DataColumn(label: Text('Party Type')),
                  DataColumn(label: Text('Group')),
                  DataColumn(label: Text('GSTIN')),
                  DataColumn(label: Text('Op. Bal')),
                  DataColumn(label: Text('Dr/Cr')),
                  DataColumn(label: Text('Del')),
                ],
                rows: List<DataRow>.generate(p.ledgers.length, (i) {
                  final l = p.ledgers[i];
                  final lKey = identityHashCode(l);
                  final gstTrim = l.gstin.trim().toUpperCase();
                  final gstBad =
                      gstTrim.isNotEmpty && !_gstinRegex.hasMatch(gstTrim);
                  final balBad = l.openingBalance < 0;
                  final nameBad = l.name.trim().isEmpty;

                  return DataRow(cells: [
                    DataCell(_RowStatusBadge(
                      error: l.validationError,
                      isDuplicate: l.isDuplicate,
                    )),
                    DataCell(_XmlEditCell(
                      cellKey: ValueKey('xl_${lKey}_name'),
                      initialValue: l.name,
                      width: 170,
                      hasError: nameBad,
                      enabled: !_committing,
                      onChanged: (v) => setState(() {
                        l.name = v;
                        _revalidatePreview();
                      }),
                    )),
                    DataCell(DropdownButton<String>(
                      value: l.classification == 'Party' ? 'Party' : 'Account',
                      underline: const SizedBox.shrink(),
                      items: const [
                        DropdownMenuItem(value: 'Party', child: Text('Party')),
                        DropdownMenuItem(
                            value: 'Account', child: Text('Account')),
                      ],
                      onChanged: _committing
                          ? null
                          : (v) {
                              if (v != null) {
                                setState(() {
                                  l.classification = v;
                                  if (v == 'Party' && l.partyType == null) {
                                    l.partyType = 'Customer';
                                  }
                                  _revalidatePreview();
                                });
                              }
                            },
                    )),
                    DataCell(l.classification == 'Party'
                        ? DropdownButton<String>(
                            value: l.partyType == 'Supplier'
                                ? 'Supplier'
                                : 'Customer',
                            underline: const SizedBox.shrink(),
                            items: const [
                              DropdownMenuItem(
                                  value: 'Customer', child: Text('Customer')),
                              DropdownMenuItem(
                                  value: 'Supplier', child: Text('Supplier')),
                            ],
                            onChanged: _committing
                                ? null
                                : (v) => setState(() => l.partyType = v),
                          )
                        : const Text('—')),
                    DataCell(_XmlEditCell(
                      cellKey: ValueKey('xl_${lKey}_grp'),
                      initialValue: l.parentGroup,
                      width: 130,
                      enabled: !_committing,
                      onChanged: (v) => l.parentGroup = v,
                    )),
                    DataCell(_XmlEditCell(
                      cellKey: ValueKey('xl_${lKey}_gstin'),
                      initialValue: l.gstin,
                      width: 135,
                      hasError: gstBad,
                      enabled: !_committing,
                      onChanged: (v) => setState(() {
                        l.gstin = v;
                        _revalidatePreview();
                      }),
                    )),
                    DataCell(_XmlEditCell(
                      cellKey: ValueKey('xl_${lKey}_bal'),
                      initialValue: l.openingBalance.toStringAsFixed(2),
                      width: 85,
                      hasError: balBad,
                      enabled: !_committing,
                      onChanged: (v) => setState(() {
                        l.openingBalance = double.tryParse(v) ?? -1;
                        _revalidatePreview();
                      }),
                    )),
                    DataCell(TextButton(
                      onPressed: _committing
                          ? null
                          : () => setState(() => l.isDebit = !l.isDebit),
                      child: Text(l.isDebit ? 'Dr' : 'Cr'),
                    )),
                    DataCell(IconButton(
                      icon: const Icon(Icons.delete_outline,
                          size: 17, color: AppTheme.statusError),
                      onPressed: _committing
                          ? null
                          : () => setState(() {
                                p.ledgers.removeAt(i);
                                _revalidatePreview();
                              }),
                    )),
                  ]);
                }),
              ),
            ),
          ),
        ),
      ],
    );
  }

  Widget _buildStockTab(XmlMigrationPreviewDto p) {
    return Column(
      crossAxisAlignment: CrossAxisAlignment.start,
      children: [
        TextButton.icon(
          onPressed: _committing
              ? null
              : () => setState(() {
                    p.stockItems.add(XmlStockItemPreviewDto(
                      name: '',
                      stockGroup: 'General',
                      baseUnit: 'PCS',
                    ));
                    _revalidatePreview();
                  }),
          icon: const Icon(Icons.add, size: 16),
          label: const Text('Add Stock Item'),
        ),
        Expanded(
          child: SingleChildScrollView(
            child: SingleChildScrollView(
              scrollDirection: Axis.horizontal,
              child: DataTable(
                headingRowColor: WidgetStateProperty.all(AppTheme.bgPage),
                columns: const [
                  DataColumn(label: Text('Status')),
                  DataColumn(label: Text('Item Name *')),
                  DataColumn(label: Text('Group')),
                  DataColumn(label: Text('Unit')),
                  DataColumn(label: Text('HSN')),
                  DataColumn(label: Text('GST %')),
                  DataColumn(label: Text('Op. Qty')),
                  DataColumn(label: Text('Op. Rate')),
                  DataColumn(label: Text('Del')),
                ],
                rows: List<DataRow>.generate(p.stockItems.length, (i) {
                  final s = p.stockItems[i];
                  final sKey = identityHashCode(s);
                  return DataRow(cells: [
                    DataCell(_RowStatusBadge(
                      error: s.validationError,
                      isDuplicate: s.isDuplicate,
                    )),
                    DataCell(_XmlEditCell(
                      cellKey: ValueKey('xs_${sKey}_name'),
                      initialValue: s.name,
                      width: 170,
                      hasError: s.name.trim().isEmpty,
                      enabled: !_committing,
                      onChanged: (v) => setState(() {
                        s.name = v;
                        _revalidatePreview();
                      }),
                    )),
                    DataCell(_XmlEditCell(
                      cellKey: ValueKey('xs_${sKey}_grp'),
                      initialValue: s.stockGroup,
                      width: 120,
                      enabled: !_committing,
                      onChanged: (v) => s.stockGroup = v,
                    )),
                    DataCell(_XmlEditCell(
                      cellKey: ValueKey('xs_${sKey}_unit'),
                      initialValue: s.baseUnit,
                      width: 65,
                      enabled: !_committing,
                      onChanged: (v) => s.baseUnit = v,
                    )),
                    DataCell(_XmlEditCell(
                      cellKey: ValueKey('xs_${sKey}_hsn'),
                      initialValue: s.hsnCode,
                      width: 85,
                      enabled: !_committing,
                      onChanged: (v) => s.hsnCode = v,
                    )),
                    DataCell(_XmlEditCell(
                      cellKey: ValueKey('xs_${sKey}_gst'),
                      initialValue: s.gstPercent.toStringAsFixed(0),
                      width: 60,
                      hasError: s.gstPercent < 0 || s.gstPercent > 28,
                      enabled: !_committing,
                      onChanged: (v) => setState(() {
                        s.gstPercent = double.tryParse(v) ?? -1;
                        _revalidatePreview();
                      }),
                    )),
                    DataCell(_XmlEditCell(
                      cellKey: ValueKey('xs_${sKey}_qty'),
                      initialValue: s.openingQty.toStringAsFixed(2),
                      width: 75,
                      hasError: s.openingQty < 0,
                      enabled: !_committing,
                      onChanged: (v) => setState(() {
                        s.openingQty = double.tryParse(v) ?? -1;
                        _revalidatePreview();
                      }),
                    )),
                    DataCell(_XmlEditCell(
                      cellKey: ValueKey('xs_${sKey}_rate'),
                      initialValue: s.openingRate.toStringAsFixed(2),
                      width: 80,
                      hasError: s.openingRate < 0,
                      enabled: !_committing,
                      onChanged: (v) => setState(() {
                        s.openingRate = double.tryParse(v) ?? -1;
                        _revalidatePreview();
                      }),
                    )),
                    DataCell(IconButton(
                      icon: const Icon(Icons.delete_outline,
                          size: 17, color: AppTheme.statusError),
                      onPressed: _committing
                          ? null
                          : () => setState(() {
                                p.stockItems.removeAt(i);
                                _revalidatePreview();
                              }),
                    )),
                  ]);
                }),
              ),
            ),
          ),
        ),
      ],
    );
  }
}

class _RowStatusBadge extends StatelessWidget {
  const _RowStatusBadge({this.error, required this.isDuplicate});
  final String? error;
  final bool isDuplicate;

  @override
  Widget build(BuildContext context) {
    final color = error != null
        ? AppTheme.statusError
        : (isDuplicate ? AppTheme.statusWarning : AppTheme.statusSuccess);
    final label =
        error != null ? 'Invalid' : (isDuplicate ? 'Duplicate' : 'New');
    return Tooltip(
      message: error ?? (isDuplicate ? 'Duplicate in DB/Batch' : 'Ready'),
      child: Container(
        padding: const EdgeInsets.symmetric(horizontal: 7, vertical: 2),
        decoration: BoxDecoration(
          color: color.withAlpha(20),
          borderRadius: BorderRadius.circular(4),
        ),
        child: Text(
          label,
          style: TextStyle(
              fontSize: 10.5, fontWeight: FontWeight.w700, color: color),
        ),
      ),
    );
  }
}

class _XmlEditCell extends StatelessWidget {
  const _XmlEditCell({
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
          color: hasError ? AppTheme.statusError : AppTheme.textPrimary,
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

class _PreviewMetricChip extends StatelessWidget {
  const _PreviewMetricChip({
    required this.label,
    required this.total,
    required this.duplicates,
  });

  final String label;
  final int total;
  final int duplicates;

  @override
  Widget build(BuildContext context) {
    final ready = (total - duplicates).clamp(0, total);
    return Container(
      padding: const EdgeInsets.symmetric(horizontal: 12, vertical: 8),
      decoration: BoxDecoration(
        color: AppTheme.bgPage,
        borderRadius: BorderRadius.circular(8),
        border: Border.all(color: AppTheme.borderColor),
      ),
      child: Column(
        crossAxisAlignment: CrossAxisAlignment.start,
        mainAxisSize: MainAxisSize.min,
        children: [
          Text(label,
              style: const TextStyle(
                  fontSize: 11.5, color: AppTheme.textSecondary)),
          const SizedBox(height: 2),
          Text(
            '$ready new / $total found',
            style: const TextStyle(fontWeight: FontWeight.w700, fontSize: 13),
          ),
          if (duplicates > 0)
            Text(
              '$duplicates existing skipped',
              style: const TextStyle(
                  fontSize: 11, color: AppTheme.statusWarning),
            ),
        ],
      ),
    );
  }
}
