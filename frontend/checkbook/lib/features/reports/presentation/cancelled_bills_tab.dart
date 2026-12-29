import 'package:flutter/services.dart';
import 'package:flutter_riverpod/flutter_riverpod.dart';
import 'package:material_ui/material_ui.dart';
import 'package:printing/printing.dart';
import '../../../app/theme/theme.dart';
import '../../../core/shortcuts/app_shortcuts.dart';
import '../../../core/shortcuts/keyboard_list_navigator.dart';
import '../../../core/shortcuts/type_to_find_controller.dart';
import '../../../core/utils/inr_format.dart';
import '../../../core/utils/table_sort_helper.dart';
import '../../../core/utils/tabular_export_helper.dart';
import '../../../core/widgets/audit_tick_widgets.dart';
import '../../../core/widgets/dual_axis_scroll_view.dart';
import '../../../core/widgets/list_action_toolbar.dart';
import '../../../core/widgets/smart_date_field.dart';
import '../../../core/widgets/table_date_range_bar.dart';
import '../../auth/presentation/auth_notifier.dart';
import '../../company/presentation/company_master_controller.dart';
import '../../inventory/domain/inventory_models.dart';
import '../../inventory/presentation/inventory_providers.dart';
import '../../parties/domain/party_models.dart';
import '../../parties/presentation/party_providers.dart';
import '../../printing/services/invoice_pdf_service.dart';
import '../../sales/data/invoice_repository.dart';
import '../../sales/domain/invoice_models.dart';
import '../../settings/data/settings_repository.dart';
import 'report_providers.dart';

/// Reports tab displaying all cancelled Sales/Purchase invoices & returns.
///
/// Primary Sales and Purchase screens never display cancelled invoices; they
/// live exclusively here with date range filtering, sorting, type-to-find, and
/// read-only View/Print actions.
class CancelledBillsTab extends ConsumerStatefulWidget {
  const CancelledBillsTab({
    super.key,
    this.isActiveTab = true,
  });

  final bool isActiveTab;

  @override
  ConsumerState<CancelledBillsTab> createState() => _CancelledBillsTabState();
}

class _CancelledBillsTabState extends ConsumerState<CancelledBillsTab> {
  final _nav = KeyboardListNavigationController();
  final _typeToFind = TypeToFindController();

  DateTime? _fromDate;
  DateTime? _toDate;
  int _sortColumnIndex = 0;
  bool _sortAscending = false;
  List<InvoiceDto> _lastFiltered = const [];
  final List<InvoiceDto> _extraItems = [];
  int _loadedPage = 1;
  bool _loadingMore = false;
  bool _extraHasMore = false;
  InvoicePageResult? _lastPage1Result;

  @override
  void initState() {
    super.initState();
    HardwareKeyboard.instance.addHandler(_onHardwareKeyEvent);
  }

  @override
  void dispose() {
    HardwareKeyboard.instance.removeHandler(_onHardwareKeyEvent);
    _typeToFind.dispose();
    _nav.dispose();
    super.dispose();
  }

  bool _onHardwareKeyEvent(KeyEvent event) {
    if (!mounted || !widget.isActiveTab || event is! KeyDownEvent) return false;
    final route = ModalRoute.of(context);
    if (route != null && !route.isCurrent) return false;

    if (_typeToFind.handleKeyEvent<InvoiceDto>(
      event,
      items: _lastFiltered,
      candidates: (inv) => [inv.invoiceNo, inv.partyName, inv.invoiceType],
      nav: _nav,
      onStateChanged: () {
        if (mounted) setState(() {});
      },
    )) {
      return true;
    }

    if (_nav.handleKeyEvent(
      event,
      itemCount: _lastFiltered.length,
      onStateChanged: () {
        if (mounted) setState(() {});
      },
      onOpenOrSelect: (idx) => _viewInvoice(_lastFiltered[idx]),
    )) {
      return true;
    }

    if (!isTextInputFocused() &&
        isAltPressed() &&
        isShiftPressed() &&
        !isPrimaryModifierPressed() &&
        event.logicalKey == LogicalKeyboardKey.keyP &&
        _lastFiltered.isNotEmpty) {
      final idx = _nav.clampedIndex(_lastFiltered.length);
      _printInvoice(_lastFiltered[idx]);
      return true;
    }

    return false;
  }

  Future<void> _viewInvoice(InvoiceDto inv) async {
    await showInvoiceReadOnlyDialog(
      context,
      invoice: inv,
      onPrint: () => _printInvoice(inv),
    );
  }

  Future<void> _printInvoice(InvoiceDto inv) async {
    final comp = ref.read(companyMasterControllerProvider).company;
    final companyName = comp?.companyName ??
        ref.read(authNotifierProvider).activeContext?.company.companyName ??
        'CheckBook ERP';
    final parties = ref.read(partiesListProvider).asData?.value ?? <PartyDto>[];
    final party = parties.where((p) => p.id == inv.partyId).firstOrNull;
    final products =
        ref.read(productsListProvider).asData?.value ?? <ProductDto>[];
    final hsnMap = {for (final p in products) p.id: p.hsnCode};
    final unitsPerBoxMap = {for (final p in products) p.id: p.unitsPerBox};
    final mrpMap = {for (final p in products) p.id: p.mrp};
    final tpl = await readCompanyPrintTemplateSafe(ref);

    await Printing.layoutPdf(
      name: '${inv.invoiceNo}.pdf',
      onLayout: (_) => buildInvoicePdf(
        invoice: inv,
        companyName: companyName,
        companyGstin: comp?.gstNo,
        companyAddress: comp?.address,
        companyState: comp?.stateCode,
        companyPhone: comp?.mobileNo,
        companyEmail: comp?.email,
        companyUpiId: comp?.upiId,
        party: party,
        productHsnById: hsnMap,
        productUnitsPerBoxById: unitsPerBoxMap,
        productMrpById: mrpMap,
        template: tpl,
      ),
    );
  }

  void _onSort(int colIndex, bool asc) {
    setState(() {
      _sortColumnIndex = colIndex;
      _sortAscending = asc;
      _nav.reset();
    });
  }

  Future<void> _loadMore(int nextPage) async {
    if (_loadingMore) return;
    setState(() => _loadingMore = true);
    try {
      final fyId = (ref.read(authNotifierProvider).activeContext?.financialYear['id']
              as num?)
          ?.toInt();
      final res = await ref.read(invoiceRepositoryProvider).getInvoicesPage(
            page: nextPage,
            pageSize: 500,
            financialYearId: fyId,
            onlyCancelled: true,
          );
      if (!mounted) return;
      setState(() {
        _extraItems.addAll(res.items);
        _loadedPage = res.page;
        _extraHasMore = res.hasMore;
        _loadingMore = false;
      });
    } catch (_) {
      if (mounted) setState(() => _loadingMore = false);
    }
  }

  @override
  Widget build(BuildContext context) {
    final page1Async = ref.watch(cancelledInvoicesProvider(1));

    return page1Async.when(
      loading: () => const Card(
        child: Padding(
          padding: EdgeInsets.all(32),
          child: Center(child: CircularProgressIndicator()),
        ),
      ),
      error: (err, _) => Card(
        child: Padding(
          padding: const EdgeInsets.all(20),
          child: Row(
            children: [
              const Icon(Icons.error_outline, color: AppTheme.statusError),
              const SizedBox(width: 12),
              Expanded(child: Text('Failed to load cancelled bills: $err')),
              OutlinedButton(
                onPressed: () => ref.invalidate(cancelledInvoicesProvider),
                child: const Text('Retry'),
              ),
            ],
          ),
        ),
      ),
      data: (page1) {
        if (!identical(_lastPage1Result, page1)) {
          _lastPage1Result = page1;
          _extraItems.clear();
          _loadedPage = page1.page;
          _extraHasMore = page1.hasMore;
        }
        final allInvoices = <InvoiceDto>[...page1.items, ..._extraItems];
        final hasMore = _loadedPage > 1 ? _extraHasMore : page1.hasMore;
        final filtered = allInvoices.where((inv) {
          if (!inv.isCancelled) return false;
          return TableDateRangeBar.matchesRange(
              inv.invoiceDate, _fromDate, _toDate);
        }).toList();

        final sorted = TableSortHelper.sortedList<InvoiceDto>(
          filtered,
          ascending: _sortAscending,
          compare: (a, b) => switch (_sortColumnIndex) {
            0 => TableSortHelper.compareDates(a.invoiceDate, b.invoiceDate),
            1 => TableSortHelper.compareStrings(a.invoiceType, b.invoiceType),
            2 => TableSortHelper.compareStrings(a.invoiceNo, b.invoiceNo),
            3 => TableSortHelper.compareStrings(a.partyName, b.partyName),
            4 => TableSortHelper.compareNums(a.grossAmount, b.grossAmount),
            5 => TableSortHelper.compareNums(a.taxAmount, b.taxAmount),
            6 => TableSortHelper.compareNums(a.netAmount, b.netAmount),
            _ => TableSortHelper.compareDates(a.invoiceDate, b.invoiceDate),
          },
        );
        _lastFiltered = sorted;

        final selected = sorted.isNotEmpty
            ? sorted[_nav.clampedIndex(sorted.length)]
            : null;
        final totalTaxable =
            sorted.fold<double>(0, (s, inv) => s + inv.grossAmount);
        final totalGst = sorted.fold<double>(0, (s, inv) => s + inv.taxAmount);
        final totalNet = sorted.fold<double>(0, (s, inv) => s + inv.netAmount);

        return Column(
          crossAxisAlignment: CrossAxisAlignment.start,
          children: [
            ListActionToolbar(
              selectedSummary: selected?.invoiceNo,
              actions: [
                ListToolbarAction(
                  icon: Icons.visibility_outlined,
                  label: 'View Details',
                  tooltip: 'Open read-only cancelled bill (Enter)',
                  onPressed:
                      selected == null ? null : () => _viewInvoice(selected),
                ),
                ListToolbarAction(
                  icon: Icons.print_outlined,
                  label: 'Print PDF',
                  tooltip: 'Print cancelled invoice PDF',
                  onPressed:
                      selected == null ? null : () => _printInvoice(selected),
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
                      fileBaseName: 'Cancelled_Bills',
                      title: 'Cancelled Bills Register',
                      companyName: companyName,
                      subtitle: (_fromDate != null || _toDate != null)
                          ? 'Filtered: ${_fromDate != null ? SmartDateParser.formatDdMmYyyy(_fromDate!) : '...'} to ${_toDate != null ? SmartDateParser.formatDdMmYyyy(_toDate!) : '...'}'
                          : 'All Cancelled Bills',
                      headers: const [
                        'Date',
                        'Type',
                        'Invoice No',
                        'Party',
                        'Taxable',
                        'GST',
                        'Net Amount',
                      ],
                      numericColumns: const [
                        false,
                        false,
                        false,
                        false,
                        true,
                        true,
                        true,
                      ],
                      rows: [
                        for (final inv in sorted)
                          [
                            SmartDateParser.formatDdMmYyyy(inv.invoiceDate),
                            inv.invoiceType,
                            inv.invoiceNo,
                            inv.partyName,
                            formatInr(inv.grossAmount),
                            formatInr(inv.taxAmount),
                            formatInr(inv.netAmount),
                          ],
                      ],
                      footerRow: [
                        'Grand Total (${sorted.length} Bills)',
                        '',
                        '',
                        '',
                        formatInr(totalTaxable),
                        formatInr(totalGst),
                        formatInr(totalNet),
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
                TableDateRangeBar(
                  fromDate: _fromDate,
                  toDate: _toDate,
                  onFromChanged: (d) => setState(() {
                    _fromDate = d;
                    _nav.reset();
                  }),
                  onToChanged: (d) => setState(() {
                    _toDate = d;
                    _nav.reset();
                  }),
                  onClear: () => setState(() {
                    _fromDate = null;
                    _toDate = null;
                    _nav.reset();
                  }),
                ),
              ],
            ),
            const SizedBox(height: 12),
            if (sorted.isEmpty)
              const Card(
                child: Padding(
                  padding: EdgeInsets.all(36),
                  child: Center(
                    child: Text(
                      'No cancelled bills found for the selected filter.',
                      style: TextStyle(color: AppTheme.textSecondary),
                    ),
                  ),
                ),
              )
            else
              Card(
                child: Column(
                  crossAxisAlignment: CrossAxisAlignment.stretch,
                  children: [
                    DualAxisScrollView(
                      maxHeight: 520,
                      child: DataTable(
                        sortColumnIndex: _sortColumnIndex,
                        sortAscending: _sortAscending,
                        headingRowColor:
                            WidgetStateProperty.all(AppTheme.bgPage),
                        dataRowColor: keyboardDataRowColor(),
                        columns: [
                          DataColumn(label: const Text('Date'), onSort: _onSort),
                          DataColumn(label: const Text('Type'), onSort: _onSort),
                          DataColumn(
                              label: const Text('Invoice No'), onSort: _onSort),
                          DataColumn(
                              label: const Text('Party'), onSort: _onSort),
                          DataColumn(
                              label: const Text('Taxable'),
                              numeric: true,
                              onSort: _onSort),
                          DataColumn(
                              label: const Text('GST'),
                              numeric: true,
                              onSort: _onSort),
                          DataColumn(
                              label: const Text('Net Amount'),
                              numeric: true,
                              onSort: _onSort),
                        ],
                        rows: List.generate(sorted.length, (i) {
                          final inv = sorted[i];
                          final isSelected =
                              i == _nav.clampedIndex(sorted.length);
                          return DataRow(
                            selected: isSelected,
                            onSelectChanged: (_) {
                              final isDouble = _nav.registerTap(
                                i,
                                itemCount: sorted.length,
                                scroll: false,
                              );
                              setState(() {});
                              if (isDouble) {
                                _viewInvoice(inv);
                              }
                            },
                            cells: [
                              DataCell(
                                KeyboardRowLeadCell(
                                  rowKey: _nav.keyForRow(i),
                                  isSelected: isSelected,
                                  child: Text(SmartDateParser.formatDdMmYyyy(
                                      inv.invoiceDate)),
                                ),
                              ),
                              DataCell(Text(inv.invoiceType)),
                              DataCell(Text(inv.invoiceNo,
                                  style: const TextStyle(
                                    fontWeight: FontWeight.w600,
                                    color: AppTheme.statusError,
                                  ))),
                              DataCell(Text(inv.partyName)),
                              DataCell(Text(formatInr(inv.grossAmount))),
                              DataCell(Text(formatInr(inv.taxAmount))),
                              DataCell(Text(
                                formatInr(inv.netAmount),
                                style: const TextStyle(
                                    fontWeight: FontWeight.w600),
                              )),
                            ],
                          );
                        }),
                      ),
                    ),
                    ReportGrandTotalBar(
                      title: 'Grand Total (${sorted.length} Cancelled Bills)',
                      metrics: [
                        ReportTotalMetric(
                          label: 'Taxable',
                          value: formatInr(totalTaxable),
                        ),
                        ReportTotalMetric(
                          label: 'GST',
                          value: formatInr(totalGst),
                        ),
                        ReportTotalMetric(
                          label: 'Grand Net Amount',
                          value: formatInr(totalNet),
                          color: AppTheme.statusError,
                          emphasized: true,
                        ),
                      ],
                    ),
                  ],
                ),
              ),
            if (hasMore) ...[
              const SizedBox(height: 10),
              Center(
                child: OutlinedButton.icon(
                  onPressed: _loadingMore
                      ? null
                      : () => _loadMore(_loadedPage + 1),
                  icon: _loadingMore
                      ? const SizedBox(
                          width: 14,
                          height: 14,
                          child: CircularProgressIndicator(strokeWidth: 2),
                        )
                      : const Icon(Icons.expand_more, size: 18),
                  label: Text(_loadingMore
                      ? 'Loading more...'
                      : 'Load More (${allInvoices.length} / ${page1.totalCount})'),
                ),
              ),
            ],
          ],
        );
      },
    );
  }
}
