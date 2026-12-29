import 'package:flutter_riverpod/flutter_riverpod.dart';
import 'package:material_ui/material_ui.dart';
import '../../../app/theme/theme.dart';
import '../../../core/shortcuts/keyboard_list_navigator.dart';
import '../../../core/utils/document_drilldown.dart';
import '../../../core/utils/inr_format.dart';
import '../../../core/utils/table_sort_helper.dart';
import '../../../core/utils/tabular_export_helper.dart';
import '../../../core/widgets/smart_date_field.dart';
import '../../../core/widgets/virtualized_data_table.dart';
import '../../auth/presentation/auth_notifier.dart';
import '../../vouchers/domain/voucher_models.dart';
import '../../vouchers/presentation/voucher_providers.dart';
import '../domain/report_models.dart';
import 'report_providers.dart';

class CashBankBooksTab extends ConsumerStatefulWidget {
  const CashBankBooksTab({
    super.key,
    required this.fromDate,
    required this.toDate,
    required this.onFromChanged,
    required this.onToChanged,
  });

  final DateTime fromDate;
  final DateTime toDate;
  final ValueChanged<DateTime> onFromChanged;
  final ValueChanged<DateTime> onToChanged;

  @override
  ConsumerState<CashBankBooksTab> createState() => _CashBankBooksTabState();
}

class _CashBankBooksTabState extends ConsumerState<CashBankBooksTab> {
  bool _isBank = false;
  int? _selectedAccountId;

  List<AccountDto> _matchingAccounts(List<AccountDto> accounts) {
    final active = accounts.where((a) => a.isActive).toList();
    final filtered = active.where((a) {
      final grp = a.accountGroup.toLowerCase();
      final name = a.accountName.toLowerCase();
      final code = a.accountCode.toLowerCase();
      if (_isBank) {
        return grp.contains('bank') ||
            code.startsWith('bank') ||
            name.contains('bank');
      }
      return grp.contains('cash') ||
          code.startsWith('cash') ||
          name.contains('cash');
    }).toList();
    return filtered.isNotEmpty ? filtered : active;
  }

  @override
  Widget build(BuildContext context) {
    final accountsAsync = ref.watch(accountsListProvider);
    final fyId = (ref.watch(authNotifierProvider).activeContext?.financialYear['id'] as num?)?.toInt() ?? 1;

    return Column(
      crossAxisAlignment: CrossAxisAlignment.start,
      children: [
        Wrap(
          spacing: 12,
          runSpacing: 8,
          crossAxisAlignment: WrapCrossAlignment.center,
          children: [
            ChoiceChip(
              label: const Text('Cash Book'),
              selected: !_isBank,
              showCheckmark: false,
              onSelected: (selected) {
                if (selected) {
                  setState(() {
                    _isBank = false;
                    _selectedAccountId = null;
                  });
                }
              },
            ),
            ChoiceChip(
              label: const Text('Bank Book'),
              selected: _isBank,
              showCheckmark: false,
              onSelected: (selected) {
                if (selected) {
                  setState(() {
                    _isBank = true;
                    _selectedAccountId = null;
                  });
                }
              },
            ),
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
          ],
        ),
        const SizedBox(height: 12),
        accountsAsync.when(
          loading: () => const Card(
            child: Padding(
              padding: EdgeInsets.all(24),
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
                  Expanded(child: Text('Failed to load accounts: $err')),
                  OutlinedButton(
                    onPressed: () => ref.invalidate(accountsListProvider),
                    child: const Text('Retry'),
                  ),
                ],
              ),
            ),
          ),
          data: (allAccounts) {
            final matching = _matchingAccounts(allAccounts);
            if (matching.isEmpty) {
              return Card(
                child: Padding(
                  padding: const EdgeInsets.all(24),
                  child: Text(
                    'No active ${_isBank ? 'Bank' : 'Cash'} accounts found for this company.',
                    style: const TextStyle(color: AppTheme.textSecondary),
                  ),
                ),
              );
            }

            final activeId = matching.any((a) => a.id == _selectedAccountId)
                ? _selectedAccountId!
                : matching.first.id;

            final filter = (
              isBank: _isBank,
              from: widget.fromDate,
              to: widget.toDate,
              financialYearId: fyId,
              accountId: activeId,
            );
            final bookAsync = ref.watch(cashBankBookProvider(filter));

            return Column(
              crossAxisAlignment: CrossAxisAlignment.start,
              children: [
                SizedBox(
                  width: 340,
                  child: DropdownButtonFormField<int>(
                    key: ValueKey('${_isBank}_$activeId'),
                    initialValue: activeId,
                    isExpanded: true,
                    decoration: InputDecoration(
                      labelText: _isBank ? 'Bank Account' : 'Cash Account',
                      isDense: true,
                      border: const OutlineInputBorder(),
                    ),
                    items: matching
                        .map(
                          (a) => DropdownMenuItem<int>(
                            value: a.id,
                            child: Text(
                              a.accountCode.isNotEmpty
                                  ? '${a.accountName} (${a.accountCode})'
                                  : a.accountName,
                              overflow: TextOverflow.ellipsis,
                            ),
                          ),
                        )
                        .toList(),
                    onChanged: (val) {
                      if (val != null) {
                        setState(() => _selectedAccountId = val);
                      }
                    },
                  ),
                ),
                const SizedBox(height: 16),
                bookAsync.when(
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
                          Expanded(child: Text('$err')),
                          OutlinedButton(
                            onPressed: () =>
                                ref.invalidate(cashBankBookProvider(filter)),
                            child: const Text('Retry'),
                          ),
                        ],
                      ),
                    ),
                  ),
                    data: (book) => _BookReportView(
                      book: book,
                      isBank: _isBank,
                      fromDate: widget.fromDate,
                      toDate: widget.toDate,
                      onAfterEdit: () =>
                          ref.invalidate(cashBankBookProvider(filter)),
                    ),
                ),
              ],
            );
          },
        ),
      ],
    );
  }
}

class _BookReportView extends ConsumerStatefulWidget {
  const _BookReportView({
    required this.book,
    required this.isBank,
    required this.fromDate,
    required this.toDate,
    required this.onAfterEdit,
  });

  final CashBankBookDto book;
  final bool isBank;
  final DateTime fromDate;
  final DateTime toDate;
  final VoidCallback onAfterEdit;

  @override
  ConsumerState<_BookReportView> createState() => _BookReportViewState();
}

class _BookReportViewState extends ConsumerState<_BookReportView> {
  int _sortCol = 0;
  bool _sortAsc = true;
  final KeyboardListNavigationController _nav =
      KeyboardListNavigationController();

  @override
  void didUpdateWidget(covariant _BookReportView oldWidget) {
    super.didUpdateWidget(oldWidget);
    if (oldWidget.book.accountName != widget.book.accountName) {
      _nav.reset();
    }
  }

  @override
  void dispose() {
    _nav.dispose();
    super.dispose();
  }

  void _onSort(int col, bool asc) {
    setState(() {
      _sortCol = col;
      _sortAsc = asc;
    });
  }

  @override
  Widget build(BuildContext context) {
    final book = widget.book;
    final isBank = widget.isBank;
    final onAfterEdit = widget.onAfterEdit;
    final sortedEntries = TableSortHelper.sortedList<CashBankEntryDto>(
      book.entries,
      ascending: _sortAsc,
      compare: (a, b) => switch (_sortCol) {
        0 => TableSortHelper.compareDates(a.date, b.date),
        1 => TableSortHelper.compareStrings(a.voucherNo, b.voucherNo),
        2 => TableSortHelper.compareStrings(a.voucherType, b.voucherType),
        3 => TableSortHelper.compareStrings(a.particulars, b.particulars),
        4 => TableSortHelper.compareStrings(a.narration, b.narration),
        5 => TableSortHelper.compareNums(a.receiptAmount, b.receiptAmount),
        6 => TableSortHelper.compareNums(a.paymentAmount, b.paymentAmount),
        7 => TableSortHelper.compareNums(a.runningBalance, b.runningBalance),
        _ => TableSortHelper.compareDates(a.date, b.date),
      },
    );
    final totalReceipts =
        book.entries.fold<double>(0, (s, e) => s + e.receiptAmount);
    final totalPayments =
        book.entries.fold<double>(0, (s, e) => s + e.paymentAmount);

    return Column(
      crossAxisAlignment: CrossAxisAlignment.start,
      children: [
        Wrap(
          spacing: 12,
          runSpacing: 12,
          crossAxisAlignment: WrapCrossAlignment.center,
          children: [
            _BalanceSummaryCard(
              label: 'Opening Balance',
              value: book.openingBalance,
              color: AppTheme.textSecondary,
            ),
            _BalanceSummaryCard(
              label: 'Total Receipts (Dr)',
              value: totalReceipts,
              color: AppTheme.kpiCash,
            ),
            _BalanceSummaryCard(
              label: 'Total Payments (Cr)',
              value: totalPayments,
              color: AppTheme.kpiPayable,
            ),
            _BalanceSummaryCard(
              label: 'Closing Balance',
              value: book.closingBalance,
              color: AppTheme.primaryBlue,
              emphasized: true,
            ),
            ReportExportMenu(
              enabled: sortedEntries.isNotEmpty,
              onBuildData: () {
                final companyName = ref
                        .read(authNotifierProvider)
                        .activeContext
                        ?.company
                        .companyName ??
                    'CheckBook ERP';
                return TabularExportData(
                  fileBaseName:
                      '${isBank ? 'Bank' : 'Cash'}_Book_${book.accountName}',
                  title:
                      '${isBank ? 'Bank Book' : 'Cash Book'} - ${book.accountName}',
                  companyName: companyName,
                  subtitle:
                      'Period: ${SmartDateParser.formatDdMmYyyy(widget.fromDate)} to ${SmartDateParser.formatDdMmYyyy(widget.toDate)} | Opening: ${formatInr(book.openingBalance)}',
                  headers: const [
                    'Date',
                    'Voucher No',
                    'Type',
                    'Particulars',
                    'Narration',
                    'Receipt (Dr)',
                    'Payment (Cr)',
                    'Balance',
                  ],
                  numericColumns: const [
                    false,
                    false,
                    false,
                    false,
                    false,
                    true,
                    true,
                    true,
                  ],
                  rows: [
                    for (final e in sortedEntries)
                      [
                        SmartDateParser.formatDdMmYyyy(e.date),
                        e.voucherNo,
                        e.voucherType,
                        e.particulars,
                        e.narration.isEmpty ? '-' : e.narration,
                        e.receiptAmount == 0
                            ? '-'
                            : formatInr(e.receiptAmount),
                        e.paymentAmount == 0
                            ? '-'
                            : formatInr(e.paymentAmount),
                        formatInr(e.runningBalance),
                      ],
                  ],
                  footerRow: [
                    'Grand Total (${sortedEntries.length})',
                    '',
                    '',
                    '',
                    'Open: ${formatInr(book.openingBalance)}',
                    formatInr(totalReceipts),
                    formatInr(totalPayments),
                    'Close: ${formatInr(book.closingBalance)}',
                  ],
                );
              },
            ),
          ],
        ),
        const SizedBox(height: 16),
        if (book.entries.isEmpty)
          Card(
            child: Padding(
              padding: const EdgeInsets.all(24),
              child: Text(
                'No posted ${isBank ? 'bank' : 'cash'} entries in this period for ${book.accountName}.',
                style: const TextStyle(color: AppTheme.textSecondary),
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
                  sortColumnIndex: _sortCol,
                  sortAscending: _sortAsc,
                  onSort: _onSort,
                  activeIndex: _nav.clampedIndex(sortedEntries.length),
                  isRowSelected: (i) =>
                      i == _nav.clampedIndex(sortedEntries.length),
                  onRowTap: (i) {
                    _nav.setSelectedIndex(
                      i,
                      itemCount: sortedEntries.length,
                      scroll: false,
                    );
                    setState(() {});
                  },
                  onRowDoubleTap: (i) {
                    final e = sortedEntries[i];
                    openDocumentDrillDown(
                      context,
                      ref,
                      journalId: e.journalId,
                      sourceInvoiceId: e.sourceInvoiceId,
                      isAutoGenerated: e.isAutoGenerated,
                      onAfterEdit: onAfterEdit,
                    );
                  },
                  columns: const [
                    VirtualizedColumn(
                      label: Text('Date'),
                      width: 105,
                      sortable: true,
                    ),
                    VirtualizedColumn(
                      label: Text('Voucher No'),
                      width: 135,
                      sortable: true,
                    ),
                    VirtualizedColumn(
                      label: Text('Type'),
                      width: 95,
                      sortable: true,
                    ),
                    VirtualizedColumn(
                      label: Text('Particulars'),
                      minWidth: 160,
                      flex: 2,
                      sortable: true,
                    ),
                    VirtualizedColumn(
                      label: Text('Narration'),
                      minWidth: 160,
                      flex: 2,
                      sortable: true,
                    ),
                    VirtualizedColumn(
                      label: Text('Receipt (Dr)'),
                      width: 125,
                      numeric: true,
                      sortable: true,
                    ),
                    VirtualizedColumn(
                      label: Text('Payment (Cr)'),
                      width: 125,
                      numeric: true,
                      sortable: true,
                    ),
                    VirtualizedColumn(
                      label: Text('Balance'),
                      width: 135,
                      numeric: true,
                      sortable: true,
                    ),
                  ],
                  itemCount: sortedEntries.length,
                  rowBuilder: (context, i) {
                    final e = sortedEntries[i];
                    void openRow() => openDocumentDrillDown(
                          context,
                          ref,
                          journalId: e.journalId,
                          sourceInvoiceId: e.sourceInvoiceId,
                          isAutoGenerated: e.isAutoGenerated,
                          onAfterEdit: onAfterEdit,
                        );
                    return [
                      Text(SmartDateParser.formatDdMmYyyy(e.date)),
                      InkWell(
                        onTap: openRow,
                        child: Row(
                          mainAxisSize: MainAxisSize.min,
                          children: [
                            Flexible(
                              child: Text(
                                e.voucherNo,
                                overflow: TextOverflow.ellipsis,
                                style: const TextStyle(
                                  fontWeight: FontWeight.w600,
                                  color: AppTheme.primaryBlue,
                                  decoration: TextDecoration.underline,
                                ),
                              ),
                            ),
                            const SizedBox(width: 4),
                            const Icon(Icons.open_in_new,
                                size: 13, color: AppTheme.primaryBlue),
                          ],
                        ),
                      ),
                      Text(e.voucherType),
                      Text(e.particulars),
                      Text(e.narration),
                      Text(
                        e.receiptAmount == 0
                            ? '—'
                            : formatInr(e.receiptAmount),
                        style: const TextStyle(color: AppTheme.kpiCash),
                      ),
                      Text(
                        e.paymentAmount == 0
                            ? '—'
                            : formatInr(e.paymentAmount),
                        style: const TextStyle(color: AppTheme.kpiPayable),
                      ),
                      Text(
                        formatInr(e.runningBalance),
                        style: const TextStyle(fontWeight: FontWeight.w600),
                      ),
                    ];
                  },
                ),
                ReportGrandTotalBar(
                  title: 'Grand Total (${sortedEntries.length} Entries)',
                  metrics: [
                    ReportTotalMetric(
                      label: 'Opening',
                      value: formatInr(book.openingBalance),
                    ),
                    ReportTotalMetric(
                      label: 'Receipts (Dr)',
                      value: formatInr(totalReceipts),
                      color: AppTheme.kpiCash,
                    ),
                    ReportTotalMetric(
                      label: 'Payments (Cr)',
                      value: formatInr(totalPayments),
                      color: AppTheme.kpiPayable,
                    ),
                    ReportTotalMetric(
                      label: 'Closing',
                      value: formatInr(book.closingBalance),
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

class _BalanceSummaryCard extends StatelessWidget {
  const _BalanceSummaryCard({
    required this.label,
    required this.value,
    required this.color,
    this.emphasized = false,
  });

  final String label;
  final double value;
  final Color color;
  final bool emphasized;

  @override
  Widget build(BuildContext context) {
    return Container(
      constraints: const BoxConstraints(minWidth: 180),
      padding: const EdgeInsets.symmetric(horizontal: 16, vertical: 12),
      decoration: BoxDecoration(
        color: AppTheme.bgCard,
        borderRadius: BorderRadius.circular(10),
        border: Border.all(
          color: emphasized ? color.withValues(alpha: 0.5) : AppTheme.borderColor,
        ),
      ),
      child: Column(
        crossAxisAlignment: CrossAxisAlignment.start,
        mainAxisSize: MainAxisSize.min,
        children: [
          Text(
            label,
            style: const TextStyle(
              fontSize: 12,
              color: AppTheme.textSecondary,
              fontWeight: FontWeight.w500,
            ),
          ),
          const SizedBox(height: 4),
          Text(
            '₹${value.toStringAsFixed(2)}',
            style: TextStyle(
              fontSize: 18,
              fontWeight: FontWeight.w700,
              color: color,
            ),
          ),
        ],
      ),
    );
  }
}
