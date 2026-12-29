import 'package:flutter_riverpod/flutter_riverpod.dart';
import 'package:material_ui/material_ui.dart';
import '../../../app/theme/theme.dart';
import '../../../core/shortcuts/keyboard_list_navigator.dart';
import '../../../core/utils/inr_format.dart';
import '../../../core/utils/table_sort_helper.dart';
import '../../../core/utils/tabular_export_helper.dart';
import '../../../core/widgets/smart_date_field.dart';
import '../../../core/widgets/virtualized_data_table.dart';
import '../../auth/presentation/auth_notifier.dart';
import '../../inventory/domain/inventory_models.dart';
import '../../inventory/presentation/inventory_providers.dart';
import '../domain/report_models.dart';
import 'ledger_workspace_tabs.dart';
import 'report_providers.dart';

class InventoryReportsTab extends ConsumerStatefulWidget {
  const InventoryReportsTab({
    super.key,
    required this.fromDate,
    required this.toDate,
    required this.onFromChanged,
    required this.onToChanged,
    this.onOpenProductLedger,
  });

  final DateTime fromDate;
  final DateTime toDate;
  final ValueChanged<DateTime> onFromChanged;
  final ValueChanged<DateTime> onToChanged;
  final OpenProductLedgerCallback? onOpenProductLedger;

  @override
  ConsumerState<InventoryReportsTab> createState() =>
      _InventoryReportsTabState();
}

class _InventoryReportsTabState extends ConsumerState<InventoryReportsTab> {
  int _subView = 0; // 0=Statement, 1=Valuation, 2=GrossProfit, 3=Reorder, 4=NonMoving, 5=Expiring
  final _categoryCtrl = TextEditingController();
  String _category = '';
  int _minDaysInactive = 90;
  int _expiryWithinDays = 30;
  int _sortCol = 1;
  bool _sortAsc = true;
  int _expSortCol = 4;
  bool _expSortAsc = true;
  final KeyboardListNavigationController _nav =
      KeyboardListNavigationController();

  @override
  void dispose() {
    _categoryCtrl.dispose();
    _nav.dispose();
    super.dispose();
  }

  String get _companyName =>
      ref.read(authNotifierProvider).activeContext?.company.companyName ??
      'CheckBook ERP';

  String get _periodSubtitle =>
      'Period: ${SmartDateParser.formatDdMmYyyy(widget.fromDate)} to ${SmartDateParser.formatDdMmYyyy(widget.toDate)}';

  void _openProductTarget(int productId, String productName) {
    widget.onOpenProductLedger?.call(
      productId: productId,
      productName: productName,
      fromDate: widget.fromDate,
      toDate: widget.toDate,
    );
  }

  @override
  Widget build(BuildContext context) {
    const views = <({int index, String label})>[
      (index: 0, label: 'Stock Statement'),
      (index: 1, label: 'Stock Valuation'),
      (index: 2, label: 'Item-Wise Gross Profit'),
      (index: 3, label: 'Reorder Level'),
      (index: 4, label: 'Non-Moving Stock'),
      (index: 5, label: 'Expiring Stock'),
    ];

    return Column(
      crossAxisAlignment: CrossAxisAlignment.start,
      children: [
        Wrap(
          spacing: 8,
          runSpacing: 8,
          children: [
            for (final v in views)
              ChoiceChip(
                label: Text(v.label),
                selected: _subView == v.index,
                showCheckmark: false,
                onSelected: (selected) {
                  if (selected || _subView != v.index) {
                    setState(() {
                      _subView = v.index;
                      _sortCol = 1;
                      _sortAsc = true;
                    });
                  }
                },
              ),
          ],
        ),
        const SizedBox(height: 12),
        if (_subView == 0 || _subView == 2)
          Wrap(
            spacing: 12,
            runSpacing: 8,
            crossAxisAlignment: WrapCrossAlignment.center,
            children: [
              SizedBox(
                width: 155,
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
                width: 155,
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
              SizedBox(
                width: 220,
                child: TextField(
                  controller: _categoryCtrl,
                  decoration: const InputDecoration(
                    labelText: 'Category (Optional)',
                    isDense: true,
                    border: OutlineInputBorder(),
                  ),
                  onSubmitted: (val) => setState(() => _category = val.trim()),
                ),
              ),
              OutlinedButton(
                onPressed: () =>
                    setState(() => _category = _categoryCtrl.text.trim()),
                child: const Text('Apply'),
              ),
            ],
          ),
        if (_subView == 1)
          Wrap(
            spacing: 12,
            runSpacing: 8,
            crossAxisAlignment: WrapCrossAlignment.center,
            children: [
              SizedBox(
                width: 155,
                child: SmartDateField(
                  label: 'As Of Date',
                  value: widget.toDate,
                  firstDate: DateTime(2020),
                  lastDate: DateTime(2035),
                  onChanged: (d) {
                    if (d != null) widget.onToChanged(d);
                  },
                ),
              ),
              SizedBox(
                width: 220,
                child: TextField(
                  controller: _categoryCtrl,
                  decoration: const InputDecoration(
                    labelText: 'Category (Optional)',
                    isDense: true,
                    border: OutlineInputBorder(),
                  ),
                  onSubmitted: (val) => setState(() => _category = val.trim()),
                ),
              ),
              OutlinedButton(
                onPressed: () =>
                    setState(() => _category = _categoryCtrl.text.trim()),
                child: const Text('Apply'),
              ),
            ],
          ),
        if (_subView == 4)
          Wrap(
            spacing: 8,
            runSpacing: 8,
            crossAxisAlignment: WrapCrossAlignment.center,
            children: [
              const Text(
                'Inactive threshold:',
                style: TextStyle(fontWeight: FontWeight.w500),
              ),
              for (final days in const [30, 60, 90, 180])
                ChoiceChip(
                  label: Text('$days+ days'),
                  selected: _minDaysInactive == days,
                  showCheckmark: false,
                  onSelected: (selected) {
                    if (selected) setState(() => _minDaysInactive = days);
                  },
                ),
            ],
          ),
        if (_subView == 5)
          Wrap(
            spacing: 8,
            runSpacing: 8,
            crossAxisAlignment: WrapCrossAlignment.center,
            children: [
              const Text(
                'Expiring within:',
                style: TextStyle(fontWeight: FontWeight.w500),
              ),
              for (final days in const [15, 30, 60, 90])
                ChoiceChip(
                  label: Text('${days}d'),
                  selected: _expiryWithinDays == days,
                  showCheckmark: false,
                  onSelected: (selected) {
                    if (selected) setState(() => _expiryWithinDays = days);
                  },
                ),
            ],
          ),
        const SizedBox(height: 16),
        if (_subView == 0) _buildStockStatement(),
        if (_subView == 1) _buildStockValuation(),
        if (_subView == 2) _buildItemWiseGrossProfit(),
        if (_subView == 3) _buildReorderLevel(),
        if (_subView == 4) _buildNonMovingStock(),
        if (_subView == 5) _buildExpiringStock(),
      ],
    );
  }

  Widget _buildStockStatement() {
    final filter = (
      from: widget.fromDate,
      to: widget.toDate,
      category: _category,
    );
    return ref.watch(stockStatementProvider(filter)).when(
          loading: _loadingCard,
          error: (err, _) => _errorCard(
            err,
            () => ref.invalidate(stockStatementProvider(filter)),
          ),
          data: (rows) {
            if (rows.isEmpty) {
              return _emptyCard('No stock movement found for this period.');
            }
            final sorted = TableSortHelper.sortedList<StockStatementDto>(
              rows,
              ascending: _sortAsc,
              compare: (a, b) => switch (_sortCol) {
                0 => TableSortHelper.compareStrings(
                    a.productCode, b.productCode),
                1 => TableSortHelper.compareStrings(
                    a.productName, b.productName),
                2 => TableSortHelper.compareStrings(a.category, b.category),
                3 => TableSortHelper.compareStrings(a.unit, b.unit),
                4 => TableSortHelper.compareNums(a.openingQty, b.openingQty),
                5 => TableSortHelper.compareNums(a.inwardQty, b.inwardQty),
                6 => TableSortHelper.compareNums(a.outwardQty, b.outwardQty),
                7 => TableSortHelper.compareNums(a.closingQty, b.closingQty),
                _ => TableSortHelper.compareStrings(
                    a.productName, b.productName),
              },
            );
            void onSort(int c, bool asc) => setState(() {
                  _sortCol = c;
                  _sortAsc = asc;
                });
            final sumOpening =
                sorted.fold<double>(0, (s, r) => s + r.openingQty);
            final sumInward =
                sorted.fold<double>(0, (s, r) => s + r.inwardQty);
            final sumOutward =
                sorted.fold<double>(0, (s, r) => s + r.outwardQty);
            final sumClosing =
                sorted.fold<double>(0, (s, r) => s + r.closingQty);
            final sumValue =
                sorted.fold<double>(0, (s, r) => s + r.closingValue);
            return Column(
              crossAxisAlignment: CrossAxisAlignment.start,
              children: [
                Align(
                  alignment: Alignment.centerRight,
                  child: ReportExportMenu(
                    dataBuilder: () => TabularExportData(
                      fileBaseName: 'Stock_Statement',
                      title: 'Stock Statement',
                      companyName: _companyName,
                      subtitle: _periodSubtitle,
                      headers: const [
                        'Code',
                        'Product',
                        'Category',
                        'Unit',
                        'Opening',
                        'Inward',
                        'Outward',
                        'Closing',
                        'Value',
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
                        true,
                      ],
                      rows: [
                        for (final r in sorted)
                          [
                            r.productCode,
                            r.productName,
                            r.category.isEmpty ? '-' : r.category,
                            r.unit,
                            r.openingQty.toStringAsFixed(2),
                            r.inwardQty.toStringAsFixed(2),
                            r.outwardQty.toStringAsFixed(2),
                            r.closingQty.toStringAsFixed(2),
                            formatInr(r.closingValue),
                          ],
                      ],
                      footerRow: [
                        'Grand Total (${sorted.length} Items)',
                        '',
                        '',
                        '',
                        sumOpening.toStringAsFixed(2),
                        sumInward.toStringAsFixed(2),
                        sumOutward.toStringAsFixed(2),
                        sumClosing.toStringAsFixed(2),
                        formatInr(sumValue),
                      ],
                    ),
                  ),
                ),
                const SizedBox(height: 8),
                Card(
                  clipBehavior: Clip.antiAlias,
                  child: Column(
                    crossAxisAlignment: CrossAxisAlignment.stretch,
                    children: [
                      VirtualizedDataTable(
                        maxHeight: 520,
                        sortColumnIndex: _sortCol,
                        sortAscending: _sortAsc,
                        onSort: onSort,
                        activeIndex: _nav.clampedIndex(sorted.length),
                        isRowSelected: (i) =>
                            i == _nav.clampedIndex(sorted.length),
                        onRowTap: (i) {
                          _nav.setSelectedIndex(
                            i,
                            itemCount: sorted.length,
                            scroll: false,
                          );
                          setState(() {});
                        },
                        onRowDoubleTap: (i) {
                          final r = sorted[i];
                          _openProductTarget(r.productId, r.productName);
                        },
                        columns: const [
                          VirtualizedColumn(
                            label: Text('Code'),
                            width: 105,
                            sortable: true,
                          ),
                          VirtualizedColumn(
                            label: Text('Product'),
                            minWidth: 190,
                            flex: 3,
                            sortable: true,
                          ),
                          VirtualizedColumn(
                            label: Text('Category'),
                            minWidth: 120,
                            flex: 2,
                            sortable: true,
                          ),
                          VirtualizedColumn(
                            label: Text('Unit'),
                            width: 80,
                            sortable: true,
                          ),
                          VirtualizedColumn(
                            label: Text('Opening'),
                            width: 105,
                            numeric: true,
                            sortable: true,
                          ),
                          VirtualizedColumn(
                            label: Text('Inward'),
                            width: 105,
                            numeric: true,
                            sortable: true,
                          ),
                          VirtualizedColumn(
                            label: Text('Outward'),
                            width: 105,
                            numeric: true,
                            sortable: true,
                          ),
                          VirtualizedColumn(
                            label: Text('Closing'),
                            width: 105,
                            numeric: true,
                            sortable: true,
                          ),
                        ],
                        itemCount: sorted.length,
                        rowBuilder: (context, i) {
                          final r = sorted[i];
                          return [
                            Text(r.productCode),
                            Text(r.productName),
                            Text(r.category.isEmpty ? '—' : r.category),
                            Text(r.unit),
                            Text(r.openingQty.toStringAsFixed(2)),
                            Text(
                              r.inwardQty.toStringAsFixed(2),
                              style: const TextStyle(color: AppTheme.kpiCash),
                            ),
                            Text(
                              r.outwardQty.toStringAsFixed(2),
                              style:
                                  const TextStyle(color: AppTheme.kpiPayable),
                            ),
                            Text(
                              r.closingQty.toStringAsFixed(2),
                              style:
                                  const TextStyle(fontWeight: FontWeight.w600),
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
                          ),
                          ReportTotalMetric(
                            label: 'Stock Value',
                            value: formatInr(sumValue),
                            emphasized: true,
                          ),
                        ],
                      ),
                    ],
                  ),
                ),
              ],
            );
          },
        );
  }

  Widget _buildStockValuation() {
    final filter = (asOfDate: widget.toDate, category: _category);
    return ref.watch(stockValuationProvider(filter)).when(
          loading: _loadingCard,
          error: (err, _) => _errorCard(
            err,
            () => ref.invalidate(stockValuationProvider(filter)),
          ),
          data: (rows) {
            if (rows.isEmpty) {
              return _emptyCard('No valued stock batches available.');
            }
            final totalStock =
                rows.fold<double>(0, (s, r) => s + r.currentStock);
            final totalValue = rows.fold<double>(0, (s, r) => s + r.totalValue);
            return Column(
              crossAxisAlignment: CrossAxisAlignment.start,
              children: [
                Wrap(
                  spacing: 12,
                  runSpacing: 8,
                  crossAxisAlignment: WrapCrossAlignment.center,
                  children: [
                    _SummaryBanner(
                      label: 'Total FIFO Stock Valuation (${rows.length} items)',
                      amount: totalValue,
                    ),
                    ReportExportMenu(
                      dataBuilder: () => TabularExportData(
                        fileBaseName: 'Stock_Valuation',
                        title: 'Stock Valuation (FIFO)',
                        companyName: _companyName,
                        subtitle:
                            'As Of: ${SmartDateParser.formatDdMmYyyy(widget.toDate)}',
                        headers: const [
                          'Code',
                          'Product',
                          'Category',
                          'Current Stock',
                          'Avg Cost',
                          'Total Value',
                        ],
                        numericColumns: const [
                          false,
                          false,
                          false,
                          true,
                          true,
                          true,
                        ],
                        rows: [
                          for (final r in rows)
                            [
                              r.productCode,
                              r.productName,
                              r.category.isEmpty ? '-' : r.category,
                              r.currentStock.toStringAsFixed(2),
                              formatInr(r.avgCostPrice),
                              formatInr(r.totalValue),
                            ],
                        ],
                        footerRow: [
                          'Grand Total (${rows.length} Items)',
                          '',
                          '',
                          totalStock.toStringAsFixed(2),
                          '',
                          formatInr(totalValue),
                        ],
                      ),
                    ),
                  ],
                ),
                const SizedBox(height: 12),
                Card(
                  clipBehavior: Clip.antiAlias,
                  child: Column(
                    crossAxisAlignment: CrossAxisAlignment.stretch,
                    children: [
                      VirtualizedDataTable(
                        maxHeight: 520,
                        activeIndex: _nav.clampedIndex(rows.length),
                        isRowSelected: (i) =>
                            i == _nav.clampedIndex(rows.length),
                        onRowTap: (i) {
                          _nav.setSelectedIndex(
                            i,
                            itemCount: rows.length,
                            scroll: false,
                          );
                          setState(() {});
                        },
                        onRowDoubleTap: (i) {
                          final r = rows[i];
                          _openProductTarget(r.productId, r.productName);
                        },
                        columns: const [
                          VirtualizedColumn(label: Text('Code'), width: 105),
                          VirtualizedColumn(
                            label: Text('Product'),
                            minWidth: 190,
                            flex: 3,
                          ),
                          VirtualizedColumn(
                            label: Text('Category'),
                            minWidth: 120,
                            flex: 2,
                          ),
                          VirtualizedColumn(
                            label: Text('Current Stock'),
                            width: 120,
                            numeric: true,
                          ),
                          VirtualizedColumn(
                            label: Text('Avg Cost'),
                            width: 115,
                            numeric: true,
                          ),
                          VirtualizedColumn(
                            label: Text('Total Value'),
                            width: 130,
                            numeric: true,
                          ),
                        ],
                        itemCount: rows.length,
                        rowBuilder: (context, i) {
                          final r = rows[i];
                          return [
                            Text(r.productCode),
                            Text(r.productName),
                            Text(r.category.isEmpty ? '—' : r.category),
                            Text(r.currentStock.toStringAsFixed(2)),
                            Text(formatInr(r.avgCostPrice)),
                            Text(
                              formatInr(r.totalValue),
                              style:
                                  const TextStyle(fontWeight: FontWeight.w600),
                            ),
                          ];
                        },
                      ),
                      ReportGrandTotalBar(
                        title: 'Grand Total (${rows.length} Items)',
                        metrics: [
                          ReportTotalMetric(
                            label: 'Closing Qty',
                            value: totalStock.toStringAsFixed(2),
                          ),
                          ReportTotalMetric(
                            label: 'Stock Value',
                            value: formatInr(totalValue),
                            emphasized: true,
                          ),
                        ],
                      ),
                    ],
                  ),
                ),
              ],
            );
          },
        );
  }

  Widget _buildItemWiseGrossProfit() {
    final filter = (
      from: widget.fromDate,
      to: widget.toDate,
      category: _category,
    );
    return ref.watch(itemWiseGrossProfitProvider(filter)).when(
          loading: _loadingCard,
          error: (err, _) => _errorCard(
            err,
            () => ref.invalidate(itemWiseGrossProfitProvider(filter)),
          ),
          data: (rows) {
            if (rows.isEmpty) {
              return _emptyCard('No sales profit records in this date range.');
            }
            final totalQty = rows.fold<double>(0, (s, r) => s + r.saleQty);
            final totalSales = rows.fold<double>(0, (s, r) => s + r.saleValue);
            final totalCogs = rows.fold<double>(0, (s, r) => s + r.cogs);
            final totalGp = rows.fold<double>(0, (s, r) => s + r.grossProfit);
            return Column(
              crossAxisAlignment: CrossAxisAlignment.start,
              children: [
                Wrap(
                  spacing: 12,
                  runSpacing: 8,
                  crossAxisAlignment: WrapCrossAlignment.center,
                  children: [
                    _SummaryBanner(
                      label: 'Total Gross Profit (${rows.length} items)',
                      amount: totalGp,
                    ),
                    ReportExportMenu(
                      dataBuilder: () => TabularExportData(
                        fileBaseName: 'Item_Wise_Gross_Profit',
                        title: 'Item-Wise Gross Profit',
                        companyName: _companyName,
                        subtitle: _periodSubtitle,
                        headers: const [
                          'Code',
                          'Product',
                          'Sale Qty',
                          'Sales Value',
                          'COGS',
                          'Gross Profit',
                          'Margin %',
                        ],
                        numericColumns: const [
                          false,
                          false,
                          true,
                          true,
                          true,
                          true,
                          true,
                        ],
                        rows: [
                          for (final r in rows)
                            [
                              r.productCode,
                              r.productName,
                              r.saleQty.toStringAsFixed(2),
                              formatInr(r.saleValue),
                              formatInr(r.cogs),
                              formatInr(r.grossProfit),
                              '${r.gpMarginPercent.toStringAsFixed(1)}%',
                            ],
                        ],
                        footerRow: [
                          'Grand Total (${rows.length} Items)',
                          '',
                          totalQty.toStringAsFixed(2),
                          formatInr(totalSales),
                          formatInr(totalCogs),
                          formatInr(totalGp),
                          totalSales > 0
                              ? '${((totalGp / totalSales) * 100).toStringAsFixed(1)}%'
                              : '0.0%',
                        ],
                      ),
                    ),
                  ],
                ),
                const SizedBox(height: 12),
                Card(
                  clipBehavior: Clip.antiAlias,
                  child: Column(
                    crossAxisAlignment: CrossAxisAlignment.stretch,
                    children: [
                      VirtualizedDataTable(
                        maxHeight: 520,
                        activeIndex: _nav.clampedIndex(rows.length),
                        isRowSelected: (i) =>
                            i == _nav.clampedIndex(rows.length),
                        onRowTap: (i) {
                          _nav.setSelectedIndex(
                            i,
                            itemCount: rows.length,
                            scroll: false,
                          );
                          setState(() {});
                        },
                        onRowDoubleTap: (i) {
                          final r = rows[i];
                          _openProductTarget(r.productId, r.productName);
                        },
                        columns: const [
                          VirtualizedColumn(label: Text('Code'), width: 105),
                          VirtualizedColumn(
                            label: Text('Product'),
                            minWidth: 190,
                            flex: 3,
                          ),
                          VirtualizedColumn(
                            label: Text('Sale Qty'),
                            width: 105,
                            numeric: true,
                          ),
                          VirtualizedColumn(
                            label: Text('Sales Value'),
                            width: 125,
                            numeric: true,
                          ),
                          VirtualizedColumn(
                            label: Text('COGS'),
                            width: 120,
                            numeric: true,
                          ),
                          VirtualizedColumn(
                            label: Text('Gross Profit'),
                            width: 125,
                            numeric: true,
                          ),
                          VirtualizedColumn(
                            label: Text('Margin %'),
                            width: 95,
                            numeric: true,
                          ),
                        ],
                        itemCount: rows.length,
                        rowBuilder: (context, i) {
                          final r = rows[i];
                          return [
                            Text(r.productCode),
                            Text(r.productName),
                            Text(r.saleQty.toStringAsFixed(2)),
                            Text(formatInr(r.saleValue)),
                            Text(formatInr(r.cogs)),
                            Text(
                              formatInr(r.grossProfit),
                              style: TextStyle(
                                fontWeight: FontWeight.w600,
                                color: r.grossProfit >= 0
                                    ? AppTheme.kpiCash
                                    : AppTheme.statusError,
                              ),
                            ),
                            Text('${r.gpMarginPercent.toStringAsFixed(1)}%'),
                          ];
                        },
                      ),
                      ReportGrandTotalBar(
                        title: 'Grand Total (${rows.length} Items)',
                        metrics: [
                          ReportTotalMetric(
                            label: 'Sale Qty',
                            value: totalQty.toStringAsFixed(2),
                          ),
                          ReportTotalMetric(
                            label: 'Sales Value',
                            value: formatInr(totalSales),
                          ),
                          ReportTotalMetric(
                            label: 'COGS',
                            value: formatInr(totalCogs),
                          ),
                          ReportTotalMetric(
                            label: 'Gross Profit',
                            value: formatInr(totalGp),
                            emphasized: true,
                          ),
                        ],
                      ),
                    ],
                  ),
                ),
              ],
            );
          },
        );
  }

  Widget _buildReorderLevel() {
    return ref.watch(reorderLevelReportProvider).when(
          loading: _loadingCard,
          error: (err, _) => _errorCard(
            err,
            () => ref.invalidate(reorderLevelReportProvider),
          ),
          data: (rows) {
            if (rows.isEmpty) {
              return _emptyCard('All active stock items are above reorder level.');
            }
            final sumStock =
                rows.fold<double>(0, (s, r) => s + r.currentStock);
            final sumShortfall =
                rows.fold<double>(0, (s, r) => s + r.shortfall);
            return Column(
              crossAxisAlignment: CrossAxisAlignment.start,
              children: [
                Align(
                  alignment: Alignment.centerRight,
                  child: ReportExportMenu(
                    dataBuilder: () => TabularExportData(
                      fileBaseName: 'Low_Negative_Reorder_Stock',
                      title: 'Low / Negative & Reorder Level Stock',
                      companyName: _companyName,
                      headers: const [
                        'Code',
                        'Product',
                        'Category',
                        'Current Stock',
                        'Reorder Level',
                        'Shortfall',
                      ],
                      numericColumns: const [
                        false,
                        false,
                        false,
                        true,
                        true,
                        true,
                      ],
                      rows: [
                        for (final r in rows)
                          [
                            r.productCode,
                            r.productName,
                            r.category.isEmpty ? '-' : r.category,
                            r.currentStock.toStringAsFixed(2),
                            r.reorderLevel.toStringAsFixed(2),
                            r.shortfall.toStringAsFixed(2),
                          ],
                      ],
                      footerRow: [
                        'Grand Total (${rows.length} Items)',
                        '',
                        '',
                        sumStock.toStringAsFixed(2),
                        '',
                        sumShortfall.toStringAsFixed(2),
                      ],
                    ),
                  ),
                ),
                const SizedBox(height: 8),
                Card(
                  clipBehavior: Clip.antiAlias,
                  child: Column(
                    crossAxisAlignment: CrossAxisAlignment.stretch,
                    children: [
                      VirtualizedDataTable(
                        maxHeight: 520,
                        activeIndex: _nav.clampedIndex(rows.length),
                        isRowSelected: (i) =>
                            i == _nav.clampedIndex(rows.length),
                        onRowTap: (i) {
                          _nav.setSelectedIndex(
                            i,
                            itemCount: rows.length,
                            scroll: false,
                          );
                          setState(() {});
                        },
                        onRowDoubleTap: (i) {
                          final r = rows[i];
                          _openProductTarget(r.productId, r.productName);
                        },
                        columns: const [
                          VirtualizedColumn(label: Text('Code'), width: 105),
                          VirtualizedColumn(
                            label: Text('Product'),
                            minWidth: 190,
                            flex: 3,
                          ),
                          VirtualizedColumn(
                            label: Text('Category'),
                            minWidth: 120,
                            flex: 2,
                          ),
                          VirtualizedColumn(
                            label: Text('Current Stock'),
                            width: 120,
                            numeric: true,
                          ),
                          VirtualizedColumn(
                            label: Text('Reorder Level'),
                            width: 120,
                            numeric: true,
                          ),
                          VirtualizedColumn(
                            label: Text('Shortfall'),
                            width: 110,
                            numeric: true,
                          ),
                        ],
                        itemCount: rows.length,
                        rowBuilder: (context, i) {
                          final r = rows[i];
                          return [
                            Text(r.productCode),
                            Text(r.productName),
                            Text(r.category.isEmpty ? '—' : r.category),
                            Text(r.currentStock.toStringAsFixed(2)),
                            Text(r.reorderLevel.toStringAsFixed(2)),
                            Text(
                              r.shortfall.toStringAsFixed(2),
                              style: const TextStyle(
                                color: AppTheme.statusError,
                                fontWeight: FontWeight.w600,
                              ),
                            ),
                          ];
                        },
                      ),
                      ReportGrandTotalBar(
                        title: 'Grand Total (${rows.length} Items)',
                        metrics: [
                          ReportTotalMetric(
                            label: 'Current Stock',
                            value: sumStock.toStringAsFixed(2),
                          ),
                          ReportTotalMetric(
                            label: 'Total Shortfall',
                            value: sumShortfall.toStringAsFixed(2),
                            color: AppTheme.statusError,
                            emphasized: true,
                          ),
                        ],
                      ),
                    ],
                  ),
                ),
              ],
            );
          },
        );
  }

  Widget _buildNonMovingStock() {
    return ref.watch(nonMovingStockProvider(_minDaysInactive)).when(
          loading: _loadingCard,
          error: (err, _) => _errorCard(
            err,
            () => ref.invalidate(nonMovingStockProvider(_minDaysInactive)),
          ),
          data: (rows) {
            if (rows.isEmpty) {
              return _emptyCard(
                'No non-moving items inactive for $_minDaysInactive+ days.',
              );
            }
            final sumStock =
                rows.fold<double>(0, (s, r) => s + r.currentStock);
            return Column(
              crossAxisAlignment: CrossAxisAlignment.start,
              children: [
                Align(
                  alignment: Alignment.centerRight,
                  child: ReportExportMenu(
                    dataBuilder: () => TabularExportData(
                      fileBaseName: 'Non_Moving_Stock',
                      title: 'Non-Moving Stock ($_minDaysInactive+ days)',
                      companyName: _companyName,
                      headers: const [
                        'Code',
                        'Product',
                        'Category',
                        'Current Stock',
                        'Last Sale',
                        'Inactive Days',
                      ],
                      numericColumns: const [
                        false,
                        false,
                        false,
                        true,
                        false,
                        true,
                      ],
                      rows: [
                        for (final r in rows)
                          [
                            r.productCode,
                            r.productName,
                            r.category.isEmpty ? '-' : r.category,
                            r.currentStock.toStringAsFixed(2),
                            r.lastTransactionDate == null
                                ? 'Never'
                                : r.lastTransactionDate!
                                    .toIso8601String()
                                    .split('T')
                                    .first,
                            '${r.daysSinceLastTransaction}d',
                          ],
                      ],
                      footerRow: [
                        'Grand Total (${rows.length} Items)',
                        '',
                        '',
                        sumStock.toStringAsFixed(2),
                        '',
                        '',
                      ],
                    ),
                  ),
                ),
                const SizedBox(height: 8),
                Card(
                  clipBehavior: Clip.antiAlias,
                  child: Column(
                    crossAxisAlignment: CrossAxisAlignment.stretch,
                    children: [
                      VirtualizedDataTable(
                        maxHeight: 520,
                        activeIndex: _nav.clampedIndex(rows.length),
                        isRowSelected: (i) =>
                            i == _nav.clampedIndex(rows.length),
                        onRowTap: (i) {
                          _nav.setSelectedIndex(
                            i,
                            itemCount: rows.length,
                            scroll: false,
                          );
                          setState(() {});
                        },
                        onRowDoubleTap: (i) {
                          final r = rows[i];
                          _openProductTarget(r.productId, r.productName);
                        },
                        columns: const [
                          VirtualizedColumn(label: Text('Code'), width: 105),
                          VirtualizedColumn(
                            label: Text('Product'),
                            minWidth: 190,
                            flex: 3,
                          ),
                          VirtualizedColumn(
                            label: Text('Category'),
                            minWidth: 120,
                            flex: 2,
                          ),
                          VirtualizedColumn(
                            label: Text('Current Stock'),
                            width: 120,
                            numeric: true,
                          ),
                          VirtualizedColumn(
                            label: Text('Last Sale'),
                            width: 115,
                          ),
                          VirtualizedColumn(
                            label: Text('Inactive Days'),
                            width: 115,
                            numeric: true,
                          ),
                        ],
                        itemCount: rows.length,
                        rowBuilder: (context, i) {
                          final r = rows[i];
                          return [
                            Text(r.productCode),
                            Text(r.productName),
                            Text(r.category.isEmpty ? '—' : r.category),
                            Text(r.currentStock.toStringAsFixed(2)),
                            Text(
                              r.lastTransactionDate == null
                                  ? 'Never'
                                  : r.lastTransactionDate!
                                      .toIso8601String()
                                      .split('T')
                                      .first,
                            ),
                            Text(
                              '${r.daysSinceLastTransaction}d',
                              style: const TextStyle(
                                fontWeight: FontWeight.w600,
                                color: AppTheme.kpiPayable,
                              ),
                            ),
                          ];
                        },
                      ),
                      ReportGrandTotalBar(
                        title: 'Grand Total (${rows.length} Items)',
                        metrics: [
                          ReportTotalMetric(
                            label: 'Current Stock',
                            value: sumStock.toStringAsFixed(2),
                            emphasized: true,
                          ),
                        ],
                      ),
                    ],
                  ),
                ),
              ],
            );
          },
        );
  }

  Widget _buildExpiringStock() {
    final asyncData = _expiryWithinDays == 30
        ? ref.watch(expiringStockProvider)
        : ref.watch(expiringStockByDaysProvider(_expiryWithinDays));
    return asyncData.when(
      loading: _loadingCard,
      error: (err, _) => _errorCard(
        err,
        () {
          if (_expiryWithinDays == 30) {
            ref.invalidate(expiringStockProvider);
          } else {
            ref.invalidate(expiringStockByDaysProvider(_expiryWithinDays));
          }
        },
      ),
      data: (items) {
        if (items.isEmpty) {
          return _emptyCard(
            'No stock expiring within the next $_expiryWithinDays days.',
          );
        }
        final sorted = TableSortHelper.sortedList<ExpiringStockDto>(
          items,
          ascending: _expSortAsc,
          compare: (a, b) => switch (_expSortCol) {
            0 => TableSortHelper.compareStrings(a.productName, b.productName),
            1 => TableSortHelper.compareStrings(
                a.batchNo ?? '', b.batchNo ?? ''),
            2 => TableSortHelper.compareDates(a.expiryDate, b.expiryDate),
            3 => TableSortHelper.compareNums(a.remainingQty, b.remainingQty),
            4 => TableSortHelper.compareNums(a.daysLeft, b.daysLeft),
            5 => TableSortHelper.compareStrings(a.status, b.status),
            _ => TableSortHelper.compareNums(a.daysLeft, b.daysLeft),
          },
        );
        void onSort(int c, bool asc) => setState(() {
              _expSortCol = c;
              _expSortAsc = asc;
            });
        final sumRemaining =
            sorted.fold<double>(0, (s, r) => s + r.remainingQty);
        return Column(
          crossAxisAlignment: CrossAxisAlignment.start,
          children: [
            Align(
              alignment: Alignment.centerRight,
              child: ReportExportMenu(
                dataBuilder: () => TabularExportData(
                  fileBaseName: 'Expiring_Stock',
                  title: 'Expiring Stock (Within $_expiryWithinDays Days)',
                  companyName: _companyName,
                  headers: const [
                    'Product',
                    'Batch No',
                    'Expiry Date',
                    'Remaining Qty',
                    'Days Left',
                    'Status',
                  ],
                  numericColumns: const [
                    false,
                    false,
                    false,
                    true,
                    true,
                    false,
                  ],
                  rows: [
                    for (final item in sorted)
                      [
                        item.productName,
                        item.batchNo ?? '-',
                        SmartDateParser.formatDdMmYyyy(item.expiryDate),
                        item.remainingQty.toStringAsFixed(2),
                        '${item.daysLeft} d',
                        item.status,
                      ],
                  ],
                  footerRow: [
                    'Grand Total (${sorted.length} Batches)',
                    '',
                    '',
                    sumRemaining.toStringAsFixed(2),
                    '',
                    '',
                  ],
                ),
              ),
            ),
            const SizedBox(height: 8),
            Card(
              clipBehavior: Clip.antiAlias,
              child: Column(
                crossAxisAlignment: CrossAxisAlignment.stretch,
                children: [
                  VirtualizedDataTable(
                    maxHeight: 520,
                    sortColumnIndex: _expSortCol,
                    sortAscending: _expSortAsc,
                    onSort: onSort,
                    activeIndex: _nav.clampedIndex(sorted.length),
                    isRowSelected: (i) => i == _nav.clampedIndex(sorted.length),
                    onRowTap: (i) {
                      _nav.setSelectedIndex(
                        i,
                        itemCount: sorted.length,
                        scroll: false,
                      );
                      setState(() {});
                    },
                    columns: const [
                      VirtualizedColumn(
                        label: Text('Product'),
                        minWidth: 190,
                        flex: 3,
                        sortable: true,
                      ),
                      VirtualizedColumn(
                        label: Text('Batch No'),
                        width: 120,
                        sortable: true,
                      ),
                      VirtualizedColumn(
                        label: Text('Expiry Date'),
                        width: 115,
                        sortable: true,
                      ),
                      VirtualizedColumn(
                        label: Text('Remaining Qty'),
                        width: 125,
                        numeric: true,
                        sortable: true,
                      ),
                      VirtualizedColumn(
                        label: Text('Days Left'),
                        width: 100,
                        numeric: true,
                        sortable: true,
                      ),
                      VirtualizedColumn(
                        label: Text('Status'),
                        width: 110,
                        sortable: true,
                      ),
                    ],
                    itemCount: sorted.length,
                    rowBuilder: (context, i) {
                      final item = sorted[i];
                      final urgent = item.daysLeft <= 7;
                      final dateStr =
                          SmartDateParser.formatDdMmYyyy(item.expiryDate);
                      return [
                        Text(
                          item.productName,
                          style: const TextStyle(fontWeight: FontWeight.w600),
                        ),
                        Text(item.batchNo ?? '—'),
                        Text(dateStr),
                        Text(item.remainingQty.toStringAsFixed(2)),
                        Text(
                          '${item.daysLeft} d',
                          style: TextStyle(
                            fontWeight: FontWeight.w700,
                            color: urgent
                                ? AppTheme.statusError
                                : AppTheme.statusWarning,
                          ),
                        ),
                        Text(item.status),
                      ];
                    },
                  ),
                  ReportGrandTotalBar(
                    title: 'Grand Total (${sorted.length} Batches)',
                    metrics: [
                      ReportTotalMetric(
                        label: 'Remaining Qty',
                        value: sumRemaining.toStringAsFixed(2),
                        emphasized: true,
                      ),
                    ],
                  ),
                ],
              ),
            ),
          ],
        );
      },
    );
  }

  Widget _loadingCard() => const Card(
        child: Padding(
          padding: EdgeInsets.all(32),
          child: Center(child: CircularProgressIndicator()),
        ),
      );

  Widget _emptyCard(String message) => Card(
        child: Padding(
          padding: const EdgeInsets.all(24),
          child: Text(
            message,
            style: const TextStyle(color: AppTheme.textSecondary),
          ),
        ),
      );

  Widget _errorCard(Object err, VoidCallback onRetry) => Card(
        child: Padding(
          padding: const EdgeInsets.all(20),
          child: Row(
            children: [
              const Icon(Icons.error_outline, color: AppTheme.statusError),
              const SizedBox(width: 12),
              Expanded(child: Text('$err')),
              OutlinedButton(onPressed: onRetry, child: const Text('Retry')),
            ],
          ),
        ),
      );
}

class _SummaryBanner extends StatelessWidget {
  const _SummaryBanner({required this.label, required this.amount});

  final String label;
  final double amount;

  @override
  Widget build(BuildContext context) {
    return Container(
      padding: const EdgeInsets.symmetric(horizontal: 16, vertical: 10),
      decoration: BoxDecoration(
        color: AppTheme.bgCard,
        borderRadius: BorderRadius.circular(10),
        border: Border.all(color: AppTheme.borderColor),
      ),
      child: Row(
        mainAxisSize: MainAxisSize.min,
        children: [
          Text(
            '$label: ',
            style: const TextStyle(
              color: AppTheme.textSecondary,
              fontWeight: FontWeight.w500,
            ),
          ),
          Text(
            '₹${amount.toStringAsFixed(2)}',
            style: const TextStyle(
              fontWeight: FontWeight.w700,
              fontSize: 16,
              color: AppTheme.primaryBlue,
            ),
          ),
        ],
      ),
    );
  }
}
