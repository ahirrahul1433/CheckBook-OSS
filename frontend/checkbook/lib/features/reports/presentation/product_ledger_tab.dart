import 'package:flutter/services.dart';
import 'package:flutter_riverpod/flutter_riverpod.dart';
import 'package:material_ui/material_ui.dart';
import 'package:pdf/widgets.dart' as pw;
import 'package:printing/printing.dart';
import '../../../app/theme/theme.dart';
import '../../../core/network/api_error.dart';
import '../../../core/shortcuts/app_shortcuts.dart';
import '../../../core/shortcuts/keyboard_list_navigator.dart';
import '../../../core/shortcuts/type_to_find_controller.dart';
import '../../../core/utils/inr_format.dart';
import '../../../core/utils/table_sort_helper.dart';
import '../../../core/utils/tabular_export_helper.dart';
import '../../../core/widgets/list_action_toolbar.dart';
import '../../../core/widgets/smart_date_field.dart';
import '../../../core/widgets/virtualized_data_table.dart';
import '../../auth/presentation/auth_notifier.dart';
import '../../inventory/data/inventory_repository.dart';
import '../../inventory/domain/inventory_models.dart';
import '../../inventory/presentation/inventory_providers.dart';
import '../domain/report_models.dart';
import 'ledger_workspace_tabs.dart';
import 'report_providers.dart';

class _MergedProductStockSummary {
  const _MergedProductStockSummary({
    required this.productId,
    required this.code,
    required this.name,
    required this.unit,
    required this.openingQty,
    required this.inwardQty,
    required this.outwardQty,
    required this.closingQty,
  });

  final int productId;
  final String code;
  final String name;
  final String unit;
  final double openingQty;
  final double inwardQty;
  final double outwardQty;
  final double closingQty;
}

/// Two-step Product Ledgers report:
/// 1. Default view lists ALL products in A->Z order with Opening/Inward/Outward/Closing.
/// 2. Selecting a product (tap / Enter) drills into its item movement ledger
///    with a `<- All Products` button (or `Esc` key) to return to the master list.
class ProductLedgerTab extends ConsumerStatefulWidget {
  const ProductLedgerTab({
    super.key,
    required this.fromDate,
    required this.toDate,
    required this.onFromChanged,
    required this.onToChanged,
    this.isActiveTab = true,
    this.onOpenProductLedger,
  });

  final DateTime fromDate;
  final DateTime toDate;
  final ValueChanged<DateTime> onFromChanged;
  final ValueChanged<DateTime> onToChanged;
  final bool isActiveTab;
  final OpenProductLedgerCallback? onOpenProductLedger;

  @override
  ConsumerState<ProductLedgerTab> createState() => _ProductLedgerTabState();
}

class _ProductLedgerTabState extends ConsumerState<ProductLedgerTab> {
  final _listNav = KeyboardListNavigationController();
  final _typeToFind = TypeToFindController();

  int? _selectedProductId;
  int? _selectedWarehouseId;
  bool _loading = false;
  String? _error;
  List<ProductLedgerEntryDto> _entries = const [];
  List<_MergedProductStockSummary> _lastSummaryRows = const [];
  int _loadSeq = 0;
  int? _lastCompanyId;

  int _summarySortColumnIndex = 1;
  bool _summarySortAscending = true;
  int _detailSortColumnIndex = 0;
  bool _detailSortAscending = true;

  @override
  void initState() {
    super.initState();
    HardwareKeyboard.instance.addHandler(_onHardwareKeyEvent);
  }

  @override
  void didUpdateWidget(covariant ProductLedgerTab oldWidget) {
    super.didUpdateWidget(oldWidget);
    final datesChanged = oldWidget.fromDate != widget.fromDate ||
        oldWidget.toDate != widget.toDate;
    final becameActive = !oldWidget.isActiveTab && widget.isActiveTab;

    if (datesChanged || becameActive) {
      Future.microtask(() {
        if (!mounted) return;
        if (becameActive) {
          ref.invalidate(stockStatementProvider);
        }
        if (_selectedProductId != null) {
          _loadLedger();
        }
      });
    }
  }

  @override
  void dispose() {
    HardwareKeyboard.instance.removeHandler(_onHardwareKeyEvent);
    _typeToFind.dispose();
    _listNav.dispose();
    super.dispose();
  }

  bool _onHardwareKeyEvent(KeyEvent event) {
    if (!mounted || !widget.isActiveTab || event is! KeyDownEvent) return false;
    final route = ModalRoute.of(context);
    if (route != null && !route.isCurrent) return false;

    if (_selectedProductId != null) {
      if (event.logicalKey == LogicalKeyboardKey.escape &&
          !isTextInputFocused()) {
        _backToAllProducts();
        return true;
      }
      return false;
    }

    if (_typeToFind.handleKeyEvent<_MergedProductStockSummary>(
      event,
      items: _lastSummaryRows,
      candidates: (r) => [r.name, r.code],
      nav: _listNav,
      onStateChanged: () {
        if (mounted) setState(() {});
      },
    )) {
      return true;
    }

    return _listNav.handleKeyEvent(
      event,
      itemCount: _lastSummaryRows.length,
      onStateChanged: () {
        if (mounted) setState(() {});
      },
      onOpenOrSelect: (idx) => _openProductTarget(
        _lastSummaryRows[idx].productId,
        _lastSummaryRows[idx].name,
      ),
    );
  }

  void _openProductTarget(int productId, String productName) {
    if (widget.onOpenProductLedger != null) {
      widget.onOpenProductLedger!(
        productId: productId,
        productName: productName,
        fromDate: widget.fromDate,
        toDate: widget.toDate,
        warehouseId: _selectedWarehouseId,
      );
      return;
    }
    _openProduct(productId);
  }

  void _openProduct(int productId) {
    setState(() {
      _selectedProductId = productId;
      _entries = const [];
      _error = null;
    });
    _loadLedger();
  }

  void _backToAllProducts() {
    setState(() {
      _selectedProductId = null;
      _entries = const [];
      _error = null;
    });
  }

  Future<void> _loadLedger() async {
    if (_selectedProductId == null) return;
    final seq = ++_loadSeq;
    setState(() {
      _loading = true;
      _error = null;
    });
    try {
      final rows =
          await ref.read(inventoryRepositoryProvider).getProductLedger(
                _selectedProductId!,
                warehouseId: _selectedWarehouseId,
                fromDate: widget.fromDate,
                toDate: widget.toDate,
              );
      if (!mounted || seq != _loadSeq) return;
      setState(() {
        _entries = rows;
        _loading = false;
      });
    } catch (e) {
      if (!mounted || seq != _loadSeq) return;
      setState(() {
        _error =
            toApiException(e, fallback: 'Failed to load product ledger.')
                .message;
        _loading = false;
      });
    }
  }

  Future<void> _printLedger(String productName) async {
    final doc = pw.Document();
    doc.addPage(
      pw.MultiPage(
        build: (ctx) => [
          pw.Text('Product Ledger: $productName',
              style:
                  pw.TextStyle(fontSize: 16, fontWeight: pw.FontWeight.bold)),
          pw.SizedBox(height: 6),
          pw.Text(
            'Period: ${SmartDateParser.formatDdMmYyyy(widget.fromDate)} to ${SmartDateParser.formatDdMmYyyy(widget.toDate)}',
            style: const pw.TextStyle(fontSize: 10),
          ),
          pw.SizedBox(height: 12),
          pw.TableHelper.fromTextArray(
            headers: ['Date', 'Type', 'Ref No', 'In Qty', 'Out Qty', 'Balance'],
            data: _entries
                .map((e) => [
                      SmartDateParser.formatDdMmYyyy(e.date),
                      e.documentType,
                      e.documentNo,
                      e.inward.toStringAsFixed(2),
                      e.outward.toStringAsFixed(2),
                      e.balance.toStringAsFixed(2),
                    ])
                .toList(),
          ),
        ],
      ),
    );
    await Printing.layoutPdf(onLayout: (_) async => doc.save());
  }

  @override
  Widget build(BuildContext context) {
    final activeCompanyId = ref.watch(
      authNotifierProvider
          .select((s) => s.activeContext?.company.id ?? s.user?.companyId),
    );
    if (_lastCompanyId != null && activeCompanyId != _lastCompanyId) {
      WidgetsBinding.instance.addPostFrameCallback((_) {
        if (!mounted) return;
        setState(() {
          ++_loadSeq;
          _entries = const [];
          _error = null;
          _selectedWarehouseId = null;
          _selectedProductId = null;
          _loading = false;
        });
      });
    }
    _lastCompanyId = activeCompanyId;

    final productsAsync = ref.watch(productsListProvider);
    final products = productsAsync.asData?.value ?? const <ProductDto>[];

    if (_selectedProductId != null) {
      return _buildDetailView(context, products);
    }
    return _buildSummaryListView(context, productsAsync, products);
  }

  Widget _buildSummaryListView(
    BuildContext context,
    AsyncValue<List<ProductDto>> productsAsync,
    List<ProductDto> products,
  ) {
    final stmtFilter = (
      from: widget.fromDate,
      to: widget.toDate,
      category: '',
    );
    final stmtAsync = ref.watch(stockStatementProvider(stmtFilter));
    final stmtRows =
        stmtAsync.asData?.value ?? const <StockStatementDto>[];
    final stmtById = {for (final r in stmtRows) r.productId: r};

    final merged = <_MergedProductStockSummary>[];
    final seenIds = <int>{};
    for (final p in products) {
      seenIds.add(p.id);
      final st = stmtById[p.id];
      merged.add(_MergedProductStockSummary(
        productId: p.id,
        code: p.productCode,
        name: p.productName,
        unit: p.unit,
        openingQty: st?.openingQty ?? 0,
        inwardQty: st?.inwardQty ?? 0,
        outwardQty: st?.outwardQty ?? 0,
        closingQty: st?.closingQty ?? p.currentStock,
      ));
    }
    for (final st in stmtRows) {
      if (!seenIds.contains(st.productId)) {
        merged.add(_MergedProductStockSummary(
          productId: st.productId,
          code: st.productCode,
          name: st.productName,
          unit: st.unit,
          openingQty: st.openingQty,
          inwardQty: st.inwardQty,
          outwardQty: st.outwardQty,
          closingQty: st.closingQty,
        ));
      }
    }

    final sorted = TableSortHelper.sortedList<_MergedProductStockSummary>(
      merged,
      ascending: _summarySortAscending,
      compare: (a, b) => switch (_summarySortColumnIndex) {
        0 => TableSortHelper.compareStrings(a.code, b.code),
        1 => TableSortHelper.compareStrings(a.name, b.name),
        2 => TableSortHelper.compareNums(a.openingQty, b.openingQty),
        3 => TableSortHelper.compareNums(a.inwardQty, b.inwardQty),
        4 => TableSortHelper.compareNums(a.outwardQty, b.outwardQty),
        5 => TableSortHelper.compareNums(a.closingQty, b.closingQty),
        _ => TableSortHelper.compareStrings(a.name, b.name),
      },
    );
    _lastSummaryRows = sorted;

    final selectedRow = sorted.isNotEmpty
        ? sorted[_listNav.clampedIndex(sorted.length)]
        : null;
    final sumOpening =
        sorted.fold<double>(0, (s, r) => s + r.openingQty);
    final sumInward =
        sorted.fold<double>(0, (s, r) => s + r.inwardQty);
    final sumOutward =
        sorted.fold<double>(0, (s, r) => s + r.outwardQty);
    final sumClosing =
        sorted.fold<double>(0, (s, r) => s + r.closingQty);

    void onSort(int col, bool asc) {
      setState(() {
        _summarySortColumnIndex = col;
        _summarySortAscending = asc;
        _listNav.reset();
      });
    }

    return Column(
      crossAxisAlignment: CrossAxisAlignment.start,
      children: [
        ListActionToolbar(
          selectedSummary: selectedRow?.name,
          actions: [
            ListToolbarAction(
              icon: Icons.open_in_new,
              label: 'Open Ledger',
              tooltip: 'Open item movement statement (Enter)',
              onPressed: selectedRow == null
                  ? null
                  : () => _openProductTarget(
                        selectedRow.productId,
                        selectedRow.name,
                      ),
            ),
          ],
          trailingWidgets: [
            ReportExportMenu(
              enabled: sorted.isNotEmpty,
              onBuildData: () {
                final companyName = ref
                        .read(authNotifierProvider)
                        .activeContext
                        ?.company
                        .companyName ??
                    'CheckBook ERP';
                return TabularExportData(
                  fileBaseName: 'Product_Stock_Summary',
                  title: 'Product Ledger Summary',
                  companyName: companyName,
                  subtitle:
                      'Period: ${SmartDateParser.formatDdMmYyyy(widget.fromDate)} to ${SmartDateParser.formatDdMmYyyy(widget.toDate)}',
                  headers: const [
                    'Code',
                    'Product Name',
                    'Unit',
                    'Opening',
                    'Inward',
                    'Outward',
                    'Closing',
                  ],
                  numericColumns: const [
                    false,
                    false,
                    false,
                    true,
                    true,
                    true,
                    true,
                  ],
                  rows: [
                    for (final r in sorted)
                      [
                        r.code,
                        r.name,
                        r.unit,
                        r.openingQty.toStringAsFixed(2),
                        r.inwardQty.toStringAsFixed(2),
                        r.outwardQty.toStringAsFixed(2),
                        r.closingQty.toStringAsFixed(2),
                      ],
                  ],
                  footerRow: [
                    'Grand Total (${sorted.length} Items)',
                    '',
                    '',
                    sumOpening.toStringAsFixed(2),
                    sumInward.toStringAsFixed(2),
                    sumOutward.toStringAsFixed(2),
                    sumClosing.toStringAsFixed(2),
                  ],
                );
              },
            ),
            TypeToFindChip(
              controller: _typeToFind,
              onClear: () => _typeToFind.clear(
                onStateChanged: () {
                  if (mounted) setState(() {});
                },
              ),
            ),
            SizedBox(
              width: 150,
              child: SmartDateField(
                label: 'From Date',
                value: widget.fromDate,
                firstDate: DateTime(2020),
                lastDate: DateTime(2035),
                onChanged: (d) {
                  if (d != null) widget.onFromChanged(d);
                },
              ),
            ),
            SizedBox(
              width: 150,
              child: SmartDateField(
                label: 'To Date',
                value: widget.toDate,
                firstDate: DateTime(2020),
                lastDate: DateTime(2035),
                onChanged: (d) {
                  if (d != null) widget.onToChanged(d);
                },
              ),
            ),
          ],
        ),
        const SizedBox(height: 12),
        if (productsAsync.isLoading && sorted.isEmpty)
          const Card(
            child: Padding(
              padding: EdgeInsets.all(32),
              child: Center(child: CircularProgressIndicator()),
            ),
          )
        else if (sorted.isEmpty)
          const Card(
            child: Padding(
              padding: EdgeInsets.all(32),
              child: Center(
                child: Text(
                  'No products available.',
                  style: TextStyle(color: AppTheme.textSecondary),
                ),
              ),
            ),
          )
        else
          Card(
            clipBehavior: Clip.antiAlias,
            child: Column(
              crossAxisAlignment: CrossAxisAlignment.stretch,
              children: [
                VirtualizedDataTable(
                  maxHeight: 520,
                  sortColumnIndex: _summarySortColumnIndex,
                  sortAscending: _summarySortAscending,
                  onSort: onSort,
                  activeIndex: _listNav.clampedIndex(sorted.length),
                  isRowSelected: (i) => i == _listNav.clampedIndex(sorted.length),
                  onRowTap: (i) {
                    _listNav.setSelectedIndex(
                      i,
                      itemCount: sorted.length,
                      scroll: false,
                    );
                    setState(() {});
                  },
                  onRowDoubleTap: (i) {
                    final r = sorted[i];
                    _openProductTarget(r.productId, r.name);
                  },
                  columns: const [
                    VirtualizedColumn(
                      label: Text('Code'),
                      width: 110,
                      sortable: true,
                    ),
                    VirtualizedColumn(
                      label: Text('Product Name'),
                      minWidth: 200,
                      flex: 3,
                      sortable: true,
                    ),
                    VirtualizedColumn(
                      label: Text('Opening'),
                      width: 110,
                      numeric: true,
                      sortable: true,
                    ),
                    VirtualizedColumn(
                      label: Text('Inward'),
                      width: 110,
                      numeric: true,
                      sortable: true,
                    ),
                    VirtualizedColumn(
                      label: Text('Outward'),
                      width: 110,
                      numeric: true,
                      sortable: true,
                    ),
                    VirtualizedColumn(
                      label: Text('Closing'),
                      width: 135,
                      numeric: true,
                      sortable: true,
                    ),
                  ],
                  itemCount: sorted.length,
                  rowBuilder: (context, i) {
                    final r = sorted[i];
                    return [
                      Text(r.code),
                      InkWell(
                        onTap: () => _openProductTarget(r.productId, r.name),
                        child: Text(
                          r.name,
                          style: const TextStyle(
                            fontWeight: FontWeight.w600,
                            color: AppTheme.primaryBlue,
                            decoration: TextDecoration.underline,
                          ),
                        ),
                      ),
                      Text(r.openingQty.toStringAsFixed(2)),
                      Text(
                        r.inwardQty.toStringAsFixed(2),
                        style: const TextStyle(color: AppTheme.kpiCash),
                      ),
                      Text(
                        r.outwardQty.toStringAsFixed(2),
                        style: const TextStyle(color: AppTheme.kpiPayable),
                      ),
                      Text(
                        '${r.closingQty.toStringAsFixed(2)} ${r.unit}',
                        style: const TextStyle(fontWeight: FontWeight.w700),
                      ),
                    ];
                  },
                ),
                ReportGrandTotalBar(
                  title: 'Grand Total (${sorted.length} Items)',
                  metrics: [
                    ReportTotalMetric(
                      label: 'Opening Qty',
                      value: sumOpening.toStringAsFixed(2),
                    ),
                    ReportTotalMetric(
                      label: 'Inward',
                      value: sumInward.toStringAsFixed(2),
                      color: AppTheme.kpiCash,
                    ),
                    ReportTotalMetric(
                      label: 'Outward',
                      value: sumOutward.toStringAsFixed(2),
                      color: AppTheme.kpiPayable,
                    ),
                    ReportTotalMetric(
                      label: 'Closing Qty',
                      value: sumClosing.toStringAsFixed(2),
                      emphasized: true,
                    ),
                  ],
                ),
              ],
            ),
          ),
      ],
    );
  }

  Widget _buildDetailView(BuildContext context, List<ProductDto> products) {
    final warehouses = ref.watch(activeWarehousesProvider);
    final showWarehouseSelector =
        ref.watch(shouldShowWarehouseSelectorProvider);
    final selectedProduct =
        products.where((p) => p.id == _selectedProductId).firstOrNull;
    final totalIn = _entries.fold<double>(0, (s, e) => s + e.inward);
    final totalOut = _entries.fold<double>(0, (s, e) => s + e.outward);
    final closingBal = _entries.isNotEmpty
        ? _entries.last.balance
        : (selectedProduct?.currentStock ?? 0);

    final sortedEntries = TableSortHelper.sortedList<ProductLedgerEntryDto>(
      _entries,
      ascending: _detailSortAscending,
      compare: (a, b) => switch (_detailSortColumnIndex) {
        0 => TableSortHelper.compareDates(a.date, b.date),
        1 => TableSortHelper.compareStrings(a.documentType, b.documentType),
        2 => TableSortHelper.compareStrings(a.documentNo, b.documentNo),
        3 => TableSortHelper.compareStrings(a.description, b.description),
        4 => TableSortHelper.compareNums(a.inward, b.inward),
        5 => TableSortHelper.compareNums(a.outward, b.outward),
        6 => TableSortHelper.compareNums(a.balance, b.balance),
        7 => TableSortHelper.compareNums(a.costPrice, b.costPrice),
        _ => TableSortHelper.compareDates(a.date, b.date),
      },
    );

    void onDetailSort(int col, bool asc) {
      setState(() {
        _detailSortColumnIndex = col;
        _detailSortAscending = asc;
      });
    }

    return Column(
      crossAxisAlignment: CrossAxisAlignment.start,
      children: [
        Card(
          child: Padding(
            padding: const EdgeInsets.all(14),
            child: Wrap(
              spacing: 12,
              runSpacing: 10,
              crossAxisAlignment: WrapCrossAlignment.center,
              children: [
                OutlinedButton.icon(
                  key: const Key('product_ledger_back_btn'),
                  onPressed: _backToAllProducts,
                  icon: const Icon(Icons.arrow_back, size: 16),
                  label: const Text('← All Products'),
                ),
                if (selectedProduct != null)
                  Text(
                    '${selectedProduct.productName} (${selectedProduct.productCode})',
                    style: Theme.of(context).textTheme.titleMedium,
                  ),
                if (showWarehouseSelector)
                  SizedBox(
                    width: 200,
                    child: DropdownButtonFormField<int?>(
                      initialValue: _selectedWarehouseId,
                      decoration: const InputDecoration(
                        labelText: 'Warehouse',
                        isDense: true,
                      ),
                      items: [
                        const DropdownMenuItem<int?>(
                            value: null, child: Text('All Warehouses')),
                        ...warehouses.map((w) => DropdownMenuItem<int?>(
                              value: w.id,
                              child: Text(w.warehouseName),
                            )),
                      ],
                      onChanged: (v) {
                        setState(() => _selectedWarehouseId = v);
                        _loadLedger();
                      },
                    ),
                  ),
                SizedBox(
                  width: 150,
                  child: SmartDateField(
                    label: 'From Date',
                    value: widget.fromDate,
                    firstDate: DateTime(2020),
                    lastDate: DateTime(2035),
                    onChanged: (d) {
                      if (d != null) widget.onFromChanged(d);
                    },
                  ),
                ),
                SizedBox(
                  width: 150,
                  child: SmartDateField(
                    label: 'To Date',
                    value: widget.toDate,
                    firstDate: DateTime(2020),
                    lastDate: DateTime(2035),
                    onChanged: (d) {
                      if (d != null) widget.onToChanged(d);
                    },
                  ),
                ),
                ElevatedButton.icon(
                  onPressed: _selectedProductId == null || _loading
                      ? null
                      : _loadLedger,
                  icon: const Icon(Icons.refresh, size: 16),
                  label: const Text('Load Ledger'),
                ),
                if (_entries.isNotEmpty && selectedProduct != null)
                  ReportExportMenu(
                    onBuildData: () {
                      final companyName = ref
                              .read(authNotifierProvider)
                              .activeContext
                              ?.company
                              .companyName ??
                          'CheckBook ERP';
                      return TabularExportData(
                        fileBaseName:
                            '${selectedProduct.productName}_Product_Ledger',
                        title:
                            'Product Ledger: ${selectedProduct.productName}',
                        companyName: companyName,
                        subtitle:
                            'Period: ${SmartDateParser.formatDdMmYyyy(widget.fromDate)} to ${SmartDateParser.formatDdMmYyyy(widget.toDate)}',
                        headers: const [
                          'Date',
                          'Type',
                          'Voucher / Invoice',
                          'Description',
                          'In Qty',
                          'Out Qty',
                          'Balance',
                          'Cost Price',
                        ],
                        numericColumns: const [
                          false,
                          false,
                          false,
                          false,
                          true,
                          true,
                          true,
                          true,
                        ],
                        rows: [
                          for (final e in sortedEntries)
                            [
                              SmartDateParser.formatDdMmYyyy(e.date),
                              e.documentType,
                              e.documentNo,
                              e.description,
                              e.inward.toStringAsFixed(2),
                              e.outward.toStringAsFixed(2),
                              e.balance.toStringAsFixed(2),
                              formatInr(e.costPrice),
                            ],
                        ],
                        footerRow: [
                          'Grand Total (${sortedEntries.length})',
                          '',
                          '',
                          '',
                          totalIn.toStringAsFixed(2),
                          totalOut.toStringAsFixed(2),
                          closingBal.toStringAsFixed(2),
                          '',
                        ],
                      );
                    },
                    onCustomPrintPdf: () =>
                        _printLedger(selectedProduct.productName),
                  ),
              ],
            ),
          ),
        ),
        const SizedBox(height: 14),
        if (selectedProduct != null)
          Wrap(
            spacing: 12,
            runSpacing: 8,
            children: [
              _LedgerBadge(
                label: 'Total Inward',
                value: '${totalIn.toStringAsFixed(2)} ${selectedProduct.unit}',
                color: AppTheme.statusSuccess,
              ),
              _LedgerBadge(
                label: 'Total Outward',
                value:
                    '${totalOut.toStringAsFixed(2)} ${selectedProduct.unit}',
                color: AppTheme.statusError,
              ),
              _LedgerBadge(
                label: 'Closing Balance',
                value:
                    '${closingBal.toStringAsFixed(2)} ${selectedProduct.unit}',
                color: AppTheme.primaryBlue,
              ),
            ],
          ),
        const SizedBox(height: 14),
        if (_loading)
          const Center(
            child: Padding(
              padding: EdgeInsets.all(40),
              child: CircularProgressIndicator(),
            ),
          )
        else if (_error != null)
          Card(
            child: Padding(
              padding: const EdgeInsets.all(20),
              child: Row(
                children: [
                  const Icon(Icons.error_outline, color: AppTheme.statusError),
                  const SizedBox(width: 12),
                  Expanded(child: Text(_error!)),
                  OutlinedButton(
                    onPressed: _loadLedger,
                    child: const Text('Retry'),
                  ),
                ],
              ),
            ),
          )
        else if (sortedEntries.isEmpty)
          const Card(
            child: Padding(
              padding: EdgeInsets.all(32),
              child: Center(
                child: Text(
                  'No stock movements found for this product & period.',
                  style: TextStyle(color: AppTheme.textSecondary),
                ),
              ),
            ),
          )
        else
          Card(
            clipBehavior: Clip.antiAlias,
            child: Column(
              crossAxisAlignment: CrossAxisAlignment.stretch,
              children: [
                VirtualizedDataTable(
                  maxHeight: 520,
                  sortColumnIndex: _detailSortColumnIndex,
                  sortAscending: _detailSortAscending,
                  onSort: onDetailSort,
                  columns: const [
                    VirtualizedColumn(
                      label: Text('Date'),
                      width: 105,
                      sortable: true,
                    ),
                    VirtualizedColumn(
                      label: Text('Type'),
                      width: 110,
                      sortable: true,
                    ),
                    VirtualizedColumn(
                      label: Text('Voucher / Invoice'),
                      width: 145,
                      sortable: true,
                    ),
                    VirtualizedColumn(
                      label: Text('Description'),
                      minWidth: 180,
                      flex: 2,
                      sortable: true,
                    ),
                    VirtualizedColumn(
                      label: Text('In Qty'),
                      width: 100,
                      numeric: true,
                      sortable: true,
                    ),
                    VirtualizedColumn(
                      label: Text('Out Qty'),
                      width: 100,
                      numeric: true,
                      sortable: true,
                    ),
                    VirtualizedColumn(
                      label: Text('Balance'),
                      width: 110,
                      numeric: true,
                      sortable: true,
                    ),
                    VirtualizedColumn(
                      label: Text('Cost Price'),
                      width: 120,
                      numeric: true,
                      sortable: true,
                    ),
                  ],
                  itemCount: sortedEntries.length,
                  rowBuilder: (context, i) {
                    final e = sortedEntries[i];
                    return [
                      Text(SmartDateParser.formatDdMmYyyy(e.date)),
                      Text(e.documentType),
                      Text(e.documentNo,
                          style: const TextStyle(fontWeight: FontWeight.w600)),
                      Text(e.description),
                      Text(e.inward > 0 ? e.inward.toStringAsFixed(2) : '—'),
                      Text(e.outward > 0 ? e.outward.toStringAsFixed(2) : '—'),
                      Text(e.balance.toStringAsFixed(2),
                          style: const TextStyle(fontWeight: FontWeight.w700)),
                      Text(formatInr(e.costPrice)),
                    ];
                  },
                ),
                ReportGrandTotalBar(
                  title: 'Grand Total (${sortedEntries.length} Entries)',
                  metrics: [
                    ReportTotalMetric(
                      label: 'Inward',
                      value: totalIn.toStringAsFixed(2),
                    ),
                    ReportTotalMetric(
                      label: 'Outward',
                      value: totalOut.toStringAsFixed(2),
                    ),
                    ReportTotalMetric(
                      label: 'Closing Balance',
                      value: closingBal.toStringAsFixed(2),
                      emphasized: true,
                    ),
                  ],
                ),
              ],
            ),
          ),
      ],
    );
  }
}

class _LedgerBadge extends StatelessWidget {
  const _LedgerBadge({
    required this.label,
    required this.value,
    required this.color,
  });

  final String label;
  final String value;
  final Color color;

  @override
  Widget build(BuildContext context) {
    return Container(
      padding: const EdgeInsets.symmetric(horizontal: 14, vertical: 8),
      decoration: BoxDecoration(
        color: color.withValues(alpha: 0.08),
        borderRadius: BorderRadius.circular(8),
        border: Border.all(color: color.withValues(alpha: 0.25)),
      ),
      child: Column(
        crossAxisAlignment: CrossAxisAlignment.start,
        mainAxisSize: MainAxisSize.min,
        children: [
          Text(
            label,
            style: TextStyle(
              fontSize: 11,
              fontWeight: FontWeight.w600,
              color: color,
            ),
          ),
          const SizedBox(height: 2),
          Text(
            value,
            style: TextStyle(
              fontSize: 14,
              fontWeight: FontWeight.w700,
              color: color,
            ),
          ),
        ],
      ),
    );
  }
}
