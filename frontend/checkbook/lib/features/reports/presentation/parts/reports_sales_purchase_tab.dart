part of '../reports_screen.dart';

extension _ReportsSalesPurchaseViews on _ReportsScreenState {
  Widget _buildPeriodSummary({required bool isPurchase}) {
    final isGstCompany = ref.watch(isGstCompanyProvider);
    final requestedSubView = isPurchase ? _purchaseSubView : _salesSubView;
    final subView = !isGstCompany && requestedSubView == 3
        ? 0
        : requestedSubView;
    const subViews = <({int index, String label})>[
      (index: 0, label: 'Period Summary'),
      (index: 1, label: 'Party-Wise'),
      (index: 2, label: 'Product-Wise'),
      (index: 3, label: 'Tax Summary'),
    ];

    return Column(
      crossAxisAlignment: CrossAxisAlignment.stretch,
      children: [
        Wrap(
          spacing: 8,
          runSpacing: 8,
          children: [
            for (final v in subViews.where(
              (item) => isGstCompany || item.index != 3,
            ))
              ChoiceChip(
                label: Text(v.label),
                selected: subView == v.index,
                showCheckmark: false,
                onSelected: (selected) {
                  if (selected || subView != v.index) {
                    _updateState(() {
                      if (isPurchase) {
                        _purchaseSubView = v.index;
                      } else {
                        _salesSubView = v.index;
                      }
                    });
                  }
                },
              ),
          ],
        ),
        const SizedBox(height: 10),
        Wrap(
          spacing: 12,
          runSpacing: 8,
          alignment: WrapAlignment.spaceBetween,
          crossAxisAlignment: WrapCrossAlignment.center,
          children: [
            _buildDateFilterBar(),
            _buildSalesPurchaseExportMenu(
              isPurchase: isPurchase,
              subView: subView,
            ),
          ],
        ),
        const SizedBox(height: 12),
        Expanded(
          child: switch (subView) {
            0 => _buildPeriodDateSummaryTable(isPurchase: isPurchase),
            1 => _buildPartyWiseSummaryTable(isPurchase: isPurchase),
            2 => _buildProductWiseSummaryTable(isPurchase: isPurchase),
            _ => _buildTaxWiseSummaryTable(isPurchase: isPurchase),
          },
        ),
      ],
    );
  }

  Widget _buildSalesPurchaseExportMenu({
    required bool isPurchase,
    required int subView,
  }) {
    final kind = isPurchase ? 'Purchase' : 'Sales';
    if (subView == 0) {
      final rows =
          (isPurchase
                  ? ref.watch(purchaseSummaryProvider(_range))
                  : ref.watch(salesSummaryProvider(_range)))
              .asData
              ?.value ??
          const <PeriodSummaryDto>[];
      final count = rows.fold<int>(0, (s, r) => s + r.invoiceCount);
      final gross = rows.fold<double>(0, (s, r) => s + r.totalGrossAmount);
      final disc = rows.fold<double>(0, (s, r) => s + r.totalDiscount);
      final tax = rows.fold<double>(0, (s, r) => s + r.totalTaxAmount);
      final net = rows.fold<double>(0, (s, r) => s + r.totalNetAmount);
      return ReportExportMenu(
        enabled: rows.isNotEmpty,
        dataBuilder: () => TabularExportData(
          fileBaseName: '${kind}_Period_Summary',
          title: '$kind Summary (Period)',
          companyName: _activeCompanyName,
          subtitle: _periodSubtitle,
          headers: [
            'Date',
            isPurchase ? 'Bills' : 'Invoices',
            'Gross',
            'Discount',
            'Tax',
            'Net Total',
          ],
          numericColumns: const [false, true, true, true, true, true],
          rows: [
            for (final r in rows)
              [
                SmartDateParser.formatDdMmYyyy(r.date),
                '${r.invoiceCount}',
                formatInr(r.totalGrossAmount),
                formatInr(r.totalDiscount),
                formatInr(r.totalTaxAmount),
                formatInr(r.totalNetAmount),
              ],
          ],
          footerRow: [
            'Grand Total (${rows.length})',
            '$count',
            formatInr(gross),
            formatInr(disc),
            formatInr(tax),
            formatInr(net),
          ],
        ),
      );
    }
    if (subView == 1) {
      final rows =
          (isPurchase
                  ? ref.watch(supplierWisePurchaseProvider(_range))
                  : ref.watch(customerWiseSalesProvider(_range)))
              .asData
              ?.value ??
          const <PartyWiseSummaryDto>[];
      final count = rows.fold<int>(0, (s, r) => s + r.invoiceCount);
      final gross = rows.fold<double>(0, (s, r) => s + r.totalGrossAmount);
      final disc = rows.fold<double>(0, (s, r) => s + r.totalDiscount);
      final tax = rows.fold<double>(0, (s, r) => s + r.totalTaxAmount);
      final net = rows.fold<double>(0, (s, r) => s + r.totalNetAmount);
      return ReportExportMenu(
        enabled: rows.isNotEmpty,
        dataBuilder: () => TabularExportData(
          fileBaseName: '${kind}_Party_Wise_Summary',
          title: '$kind Summary (Party-Wise)',
          companyName: _activeCompanyName,
          subtitle: _periodSubtitle,
          headers: [
            isPurchase ? 'Supplier' : 'Customer',
            isPurchase ? 'Bills' : 'Invoices',
            'Gross',
            'Discount',
            'Tax',
            'Net Total',
          ],
          numericColumns: const [false, true, true, true, true, true],
          rows: [
            for (final r in rows)
              [
                r.partyName,
                '${r.invoiceCount}',
                formatInr(r.totalGrossAmount),
                formatInr(r.totalDiscount),
                formatInr(r.totalTaxAmount),
                formatInr(r.totalNetAmount),
              ],
          ],
          footerRow: [
            'Grand Total (${rows.length})',
            '$count',
            formatInr(gross),
            formatInr(disc),
            formatInr(tax),
            formatInr(net),
          ],
        ),
      );
    }
    if (subView == 2) {
      final rows =
          (isPurchase
                  ? ref.watch(productWisePurchaseProvider(_range))
                  : ref.watch(productWiseSalesProvider(_range)))
              .asData
              ?.value ??
          const <ProductWiseSummaryDto>[];
      final totalQty = rows.fold<double>(0, (s, r) => s + r.totalQuantity);
      final totalAmt = rows.fold<double>(0, (s, r) => s + r.totalAmount);
      return ReportExportMenu(
        enabled: rows.isNotEmpty,
        dataBuilder: () => TabularExportData(
          fileBaseName: '${kind}_Product_Wise_Summary',
          title: '$kind Summary (Product-Wise)',
          companyName: _activeCompanyName,
          subtitle: _periodSubtitle,
          headers: [
            'Product',
            'Net Qty',
            isPurchase ? 'Net Purchase Value' : 'Net Sales Value',
          ],
          numericColumns: const [false, true, true],
          rows: [
            for (final r in rows)
              [
                r.productName,
                r.totalQuantity.toStringAsFixed(2),
                formatInr(r.totalAmount),
              ],
          ],
          footerRow: [
            'Grand Total (${rows.length})',
            totalQty.toStringAsFixed(2),
            formatInr(totalAmt),
          ],
        ),
      );
    }
    final rows =
        (isPurchase
                ? ref.watch(purchaseTaxSummaryProvider(_range))
                : ref.watch(salesTaxSummaryProvider(_range)))
            .asData
            ?.value ??
        const <ReportTaxSummaryDto>[];
    final totalTax = rows.fold<double>(0, (s, r) => s + r.totalTaxAmount);
    return ReportExportMenu(
      enabled: rows.isNotEmpty,
      dataBuilder: () => TabularExportData(
        fileBaseName: '${kind}_Tax_Summary',
        title: '$kind Tax Summary',
        companyName: _activeCompanyName,
        subtitle: _periodSubtitle,
        headers: const ['Tax Head', 'Net Tax Amount'],
        numericColumns: const [false, true],
        rows: [
          for (final r in rows) [r.taxType, formatInr(r.totalTaxAmount)],
        ],
        footerRow: ['Grand Total (${rows.length})', formatInr(totalTax)],
      ),
    );
  }

  Widget _buildPeriodDateSummaryTable({required bool isPurchase}) {
    final asyncData = isPurchase
        ? ref.watch(purchaseSummaryProvider(_range))
        : ref.watch(salesSummaryProvider(_range));

    return asyncData.when(
      data: (rows) {
        if (rows.isEmpty) {
          return _EmptyReportCard(
            message:
                'No ${isPurchase ? 'purchase' : 'sales'} data for this date range.',
          );
        }
        final sortedRows = TableSortHelper.sortedList(
          rows,
          ascending: _summarySortAsc,
          compare: (a, b) => switch (_summarySortCol) {
            0 => TableSortHelper.compareDates(a.date, b.date),
            1 => TableSortHelper.compareNums(a.invoiceCount, b.invoiceCount),
            2 => TableSortHelper.compareNums(
              a.totalGrossAmount,
              b.totalGrossAmount,
            ),
            3 => TableSortHelper.compareNums(a.totalDiscount, b.totalDiscount),
            4 => TableSortHelper.compareNums(
              a.totalTaxAmount,
              b.totalTaxAmount,
            ),
            5 => TableSortHelper.compareNums(
              a.totalNetAmount,
              b.totalNetAmount,
            ),
            _ => TableSortHelper.compareDates(a.date, b.date),
          },
        );
        void sortSummary(int col, bool asc) => _updateState(() {
          _summarySortCol = col;
          _summarySortAsc = asc;
        });
        final totalCount =
            sortedRows.fold<int>(0, (s, r) => s + r.invoiceCount);
        final totalGross =
            sortedRows.fold<double>(0, (s, r) => s + r.totalGrossAmount);
        final totalDiscount =
            sortedRows.fold<double>(0, (s, r) => s + r.totalDiscount);
        final totalTax =
            sortedRows.fold<double>(0, (s, r) => s + r.totalTaxAmount);
        final totalNet =
            sortedRows.fold<double>(0, (s, r) => s + r.totalNetAmount);
        return Card(
          clipBehavior: Clip.antiAlias,
          child: Column(
            crossAxisAlignment: CrossAxisAlignment.stretch,
            children: [
              Expanded(
                child: VirtualizedDataTable(
                  sortColumnIndex: _summarySortCol,
                  sortAscending: _summarySortAsc,
                  onSort: sortSummary,
                  columns: [
                    const VirtualizedColumn(
                      label: Text('Date'),
                      minWidth: 120,
                      flex: 2,
                      sortable: true,
                    ),
                    VirtualizedColumn(
                      label: Text(isPurchase ? 'Bills' : 'Invoices'),
                      width: 90,
                      numeric: true,
                      sortable: true,
                    ),
                    const VirtualizedColumn(
                      label: Text('Gross'),
                      width: 125,
                      numeric: true,
                      sortable: true,
                    ),
                    const VirtualizedColumn(
                      label: Text('Discount'),
                      width: 115,
                      numeric: true,
                      sortable: true,
                    ),
                    const VirtualizedColumn(
                      label: Text('Tax'),
                      width: 115,
                      numeric: true,
                      sortable: true,
                    ),
                    const VirtualizedColumn(
                      label: Text('Net Total'),
                      width: 135,
                      numeric: true,
                      sortable: true,
                    ),
                  ],
                  itemCount: sortedRows.length,
                  rowBuilder: (context, i) {
                    final r = sortedRows[i];
                    return [
                      Text(SmartDateParser.formatDdMmYyyy(r.date)),
                      Text('${r.invoiceCount}'),
                      Text(formatInr(r.totalGrossAmount)),
                      Text(formatInr(r.totalDiscount)),
                      Text(formatInr(r.totalTaxAmount)),
                      Text(
                        formatInr(r.totalNetAmount),
                        style: const TextStyle(fontWeight: FontWeight.w600),
                      ),
                    ];
                  },
                ),
              ),
              ReportGrandTotalBar(
                title: 'Grand Total (${sortedRows.length} Days)',
                metrics: [
                  ReportTotalMetric(
                    label: isPurchase ? 'Total Bills' : 'Total Invoices',
                    value: '$totalCount',
                  ),
                  ReportTotalMetric(
                    label: 'Gross',
                    value: formatInr(totalGross),
                  ),
                  ReportTotalMetric(
                    label: 'Discount',
                    value: formatInr(totalDiscount),
                  ),
                  ReportTotalMetric(
                    label: 'Tax',
                    value: formatInr(totalTax),
                  ),
                  ReportTotalMetric(
                    label: 'Grand Net Total',
                    value: formatInr(totalNet),
                    emphasized: true,
                  ),
                ],
              ),
            ],
          ),
        );
      },
      loading: () => const _LoadingReportCard(),
      error: (err, _) => _ErrorReportCard(message: '$err', onRetry: _refresh),
    );
  }

  Widget _buildPartyWiseSummaryTable({required bool isPurchase}) {
    final asyncData = isPurchase
        ? ref.watch(supplierWisePurchaseProvider(_range))
        : ref.watch(customerWiseSalesProvider(_range));

    return asyncData.when(
      data: (rows) {
        if (rows.isEmpty) {
          return _EmptyReportCard(
            message:
                'No ${isPurchase ? 'supplier' : 'customer'} ${isPurchase ? 'purchase' : 'sales'} records for this date range.',
          );
        }
        final sortedRows = TableSortHelper.sortedList(
          rows,
          ascending: _partySummarySortAsc,
          compare: (a, b) => switch (_partySummarySortCol) {
            0 => TableSortHelper.compareStrings(a.partyName, b.partyName),
            1 => TableSortHelper.compareNums(a.invoiceCount, b.invoiceCount),
            2 => TableSortHelper.compareNums(
              a.totalGrossAmount,
              b.totalGrossAmount,
            ),
            3 => TableSortHelper.compareNums(a.totalDiscount, b.totalDiscount),
            4 => TableSortHelper.compareNums(
              a.totalTaxAmount,
              b.totalTaxAmount,
            ),
            5 => TableSortHelper.compareNums(
              a.totalNetAmount,
              b.totalNetAmount,
            ),
            _ => TableSortHelper.compareNums(
              a.totalNetAmount,
              b.totalNetAmount,
            ),
          },
        );
        void sortParty(int col, bool asc) => _updateState(() {
          _partySummarySortCol = col;
          _partySummarySortAsc = asc;
        });
        final parties =
            ref.watch(partiesListProvider).asData?.value ?? const <PartyDto>[];
        final partyAccountMap = <int, int>{
          for (final p in parties) p.id: p.accountId,
        };
        final totalCount =
            sortedRows.fold<int>(0, (s, r) => s + r.invoiceCount);
        final totalGross =
            sortedRows.fold<double>(0, (s, r) => s + r.totalGrossAmount);
        final totalDiscount =
            sortedRows.fold<double>(0, (s, r) => s + r.totalDiscount);
        final totalTax =
            sortedRows.fold<double>(0, (s, r) => s + r.totalTaxAmount);
        final totalNet =
            sortedRows.fold<double>(0, (s, r) => s + r.totalNetAmount);
        return Card(
          clipBehavior: Clip.antiAlias,
          child: Column(
            crossAxisAlignment: CrossAxisAlignment.stretch,
            children: [
              Expanded(
                child: VirtualizedDataTable(
                  sortColumnIndex: _partySummarySortCol,
                  sortAscending: _partySummarySortAsc,
                  onSort: sortParty,
                  activeIndex: _tableNav.clampedIndex(sortedRows.length),
                  isRowSelected: (i) =>
                      i == _tableNav.clampedIndex(sortedRows.length),
                  onRowTap: (i) {
                    final r = sortedRows[i];
                    final accountId = partyAccountMap[r.partyId];
                    final isDouble = _tableNav.registerTap(
                      i,
                      itemCount: sortedRows.length,
                      scroll: false,
                    );
                    _updateState(() {});
                    if (isDouble && accountId != null && accountId > 0) {
                      _openLedgerDrillDown(
                        accountId,
                        accountName: r.partyName,
                      );
                    }
                  },
                  columns: [
                    VirtualizedColumn(
                      label: Text(isPurchase ? 'Supplier' : 'Customer'),
                      minWidth: 200,
                      flex: 3,
                      sortable: true,
                    ),
                    VirtualizedColumn(
                      label: Text(isPurchase ? 'Bills' : 'Invoices'),
                      width: 90,
                      numeric: true,
                      sortable: true,
                    ),
                    const VirtualizedColumn(
                      label: Text('Gross'),
                      width: 125,
                      numeric: true,
                      sortable: true,
                    ),
                    const VirtualizedColumn(
                      label: Text('Discount'),
                      width: 115,
                      numeric: true,
                      sortable: true,
                    ),
                    const VirtualizedColumn(
                      label: Text('Tax'),
                      width: 115,
                      numeric: true,
                      sortable: true,
                    ),
                    const VirtualizedColumn(
                      label: Text('Net Total'),
                      width: 135,
                      numeric: true,
                      sortable: true,
                    ),
                  ],
                  itemCount: sortedRows.length,
                  rowBuilder: (context, i) {
                    final r = sortedRows[i];
                    return [
                      Text(
                        r.partyName,
                        maxLines: 1,
                        overflow: TextOverflow.ellipsis,
                      ),
                      Text('${r.invoiceCount}'),
                      Text(formatInr(r.totalGrossAmount)),
                      Text(formatInr(r.totalDiscount)),
                      Text(formatInr(r.totalTaxAmount)),
                      Text(
                        formatInr(r.totalNetAmount),
                        style: const TextStyle(fontWeight: FontWeight.w600),
                      ),
                    ];
                  },
                ),
              ),
              ReportGrandTotalBar(
                title: 'Grand Total (${sortedRows.length} Parties)',
                metrics: [
                  ReportTotalMetric(
                    label: isPurchase ? 'Total Bills' : 'Total Invoices',
                    value: '$totalCount',
                  ),
                  ReportTotalMetric(
                    label: 'Gross',
                    value: formatInr(totalGross),
                  ),
                  ReportTotalMetric(
                    label: 'Discount',
                    value: formatInr(totalDiscount),
                  ),
                  ReportTotalMetric(
                    label: 'Tax',
                    value: formatInr(totalTax),
                  ),
                  ReportTotalMetric(
                    label: 'Grand Net Total',
                    value: formatInr(totalNet),
                    emphasized: true,
                  ),
                ],
              ),
            ],
          ),
        );
      },
      loading: () => const _LoadingReportCard(),
      error: (err, _) => _ErrorReportCard(message: '$err', onRetry: _refresh),
    );
  }

  Widget _buildProductWiseSummaryTable({required bool isPurchase}) {
    final asyncData = isPurchase
        ? ref.watch(productWisePurchaseProvider(_range))
        : ref.watch(productWiseSalesProvider(_range));

    return asyncData.when(
      data: (rows) {
        if (rows.isEmpty) {
          return _EmptyReportCard(
            message:
                'No product-wise ${isPurchase ? 'purchase' : 'sales'} records for this date range.',
          );
        }
        final sortedRows = TableSortHelper.sortedList(
          rows,
          ascending: _productSummarySortAsc,
          compare: (a, b) => switch (_productSummarySortCol) {
            0 => TableSortHelper.compareStrings(a.productName, b.productName),
            1 => TableSortHelper.compareNums(a.totalQuantity, b.totalQuantity),
            2 => TableSortHelper.compareNums(a.totalAmount, b.totalAmount),
            _ => TableSortHelper.compareNums(a.totalAmount, b.totalAmount),
          },
        );
        void sortProduct(int col, bool asc) => _updateState(() {
          _productSummarySortCol = col;
          _productSummarySortAsc = asc;
        });
        final totalQty =
            sortedRows.fold<double>(0, (s, r) => s + r.totalQuantity);
        final totalAmount =
            sortedRows.fold<double>(0, (s, r) => s + r.totalAmount);
        return Card(
          clipBehavior: Clip.antiAlias,
          child: Column(
            crossAxisAlignment: CrossAxisAlignment.stretch,
            children: [
              Expanded(
                child: VirtualizedDataTable(
                  sortColumnIndex: _productSummarySortCol,
                  sortAscending: _productSummarySortAsc,
                  onSort: sortProduct,
                  activeIndex: _tableNav.clampedIndex(sortedRows.length),
                  isRowSelected: (i) =>
                      i == _tableNav.clampedIndex(sortedRows.length),
                  onRowTap: (i) {
                    final r = sortedRows[i];
                    final isDouble = _tableNav.registerTap(
                      i,
                      itemCount: sortedRows.length,
                      scroll: false,
                    );
                    _updateState(() {});
                    if (isDouble && r.productId > 0) {
                      widget.onOpenProductLedger?.call(
                        productId: r.productId,
                        productName: r.productName,
                        fromDate: _fromDate,
                        toDate: _toDate,
                      );
                    }
                  },
                  columns: [
                    const VirtualizedColumn(
                      label: Text('Product'),
                      minWidth: 220,
                      flex: 3,
                      sortable: true,
                    ),
                    const VirtualizedColumn(
                      label: Text('Net Qty'),
                      width: 120,
                      numeric: true,
                      sortable: true,
                    ),
                    VirtualizedColumn(
                      label: Text(
                        isPurchase ? 'Net Purchase Value' : 'Net Sales Value',
                      ),
                      width: 165,
                      numeric: true,
                      sortable: true,
                    ),
                  ],
                  itemCount: sortedRows.length,
                  rowBuilder: (context, i) {
                    final r = sortedRows[i];
                    return [
                      Text(
                        r.productName,
                        maxLines: 1,
                        overflow: TextOverflow.ellipsis,
                      ),
                      Text(r.totalQuantity.toStringAsFixed(2)),
                      Text(
                        formatInr(r.totalAmount),
                        style: const TextStyle(fontWeight: FontWeight.w600),
                      ),
                    ];
                  },
                ),
              ),
              ReportGrandTotalBar(
                title: 'Grand Total (${sortedRows.length} Products)',
                metrics: [
                  ReportTotalMetric(
                    label: 'Total Qty',
                    value: totalQty.toStringAsFixed(2),
                  ),
                  ReportTotalMetric(
                    label: 'Grand Net Total',
                    value: formatInr(totalAmount),
                    emphasized: true,
                  ),
                ],
              ),
            ],
          ),
        );
      },
      loading: () => const _LoadingReportCard(),
      error: (err, _) => _ErrorReportCard(message: '$err', onRetry: _refresh),
    );
  }

  Widget _buildTaxWiseSummaryTable({required bool isPurchase}) {
    final asyncData = isPurchase
        ? ref.watch(purchaseTaxSummaryProvider(_range))
        : ref.watch(salesTaxSummaryProvider(_range));

    return asyncData.when(
      data: (rows) {
        if (rows.isEmpty) {
          return _EmptyReportCard(
            message:
                'No ${isPurchase ? 'input' : 'output'} GST breakdown for this date range.',
          );
        }
        final totalTax = rows.fold<double>(0, (s, r) => s + r.totalTaxAmount);
        return Card(
          clipBehavior: Clip.antiAlias,
          child: Column(
            crossAxisAlignment: CrossAxisAlignment.stretch,
            children: [
              Expanded(
                child: VirtualizedDataTable(
                  columns: const [
                    VirtualizedColumn(
                      label: Text('Tax Head'),
                      minWidth: 200,
                      flex: 3,
                    ),
                    VirtualizedColumn(
                      label: Text('Net Tax Amount'),
                      width: 160,
                      numeric: true,
                    ),
                  ],
                  itemCount: rows.length,
                  rowBuilder: (context, i) {
                    final r = rows[i];
                    return [
                      Text(r.taxType),
                      Text(
                        formatInr(r.totalTaxAmount),
                        style: const TextStyle(fontWeight: FontWeight.w600),
                      ),
                    ];
                  },
                ),
              ),
              ReportGrandTotalBar(
                title: 'Grand Total (${rows.length} Tax Heads)',
                metrics: [
                  ReportTotalMetric(
                    label: 'Grand Net Tax',
                    value: formatInr(totalTax),
                    emphasized: true,
                  ),
                ],
              ),
            ],
          ),
        );
      },
      loading: () => const _LoadingReportCard(),
      error: (err, _) => _ErrorReportCard(message: '$err', onRetry: _refresh),
    );
  }

  List<Widget> _buildOutstandingModeChips() {
    return [
      ChoiceChip(
        label: const Text('Bill-by-Bill Ageing'),
        selected: _showBillAgeing,
        onSelected: (v) => _updateState(() {
          _showBillAgeing = v;
          if (v) _showRouteDispatchSheet = false;
        }),
      ),
      ChoiceChip(
        label: const Text('Area / Route Sheet'),
        selected: _showRouteDispatchSheet,
        onSelected: (v) => _updateState(() {
          _showRouteDispatchSheet = v;
          if (v) _showBillAgeing = false;
        }),
      ),
    ];
  }

  Widget _buildOutstanding() {
    if (_showBillAgeing) {
      return Column(
        crossAxisAlignment: CrossAxisAlignment.start,
        children: [
          Wrap(
            spacing: 12,
            runSpacing: 8,
            crossAxisAlignment: WrapCrossAlignment.center,
            children: _buildOutstandingModeChips(),
          ),
          const SizedBox(height: 14),
          const _OutstandingAgeingPanel(),
        ],
      );
    }

    if (_showRouteDispatchSheet) {
      return Column(
        crossAxisAlignment: CrossAxisAlignment.start,
        children: [
          Wrap(
            spacing: 12,
            runSpacing: 8,
            crossAxisAlignment: WrapCrossAlignment.center,
            children: _buildOutstandingModeChips(),
          ),
          const SizedBox(height: 14),
          _RouteSheetPanel(
            fromDate: _fromDate,
            toDate: _toDate,
            onFromChanged: (d) => _updateState(() => _fromDate = d),
            onToChanged: (d) => _updateState(() => _toDate = d),
          ),
        ],
      );
    }

    final asyncData = _showPayable
        ? ref.watch(supplierOutstandingProvider)
        : ref.watch(customerOutstandingProvider);
    final parties =
        ref.watch(partiesListProvider).asData?.value ?? <PartyDto>[];
    final partyMap = {for (final p in parties) p.id: p};

    return asyncData.when(
      data: (rows) {
        final cities =
            rows
                .map((r) => partyMap[r.partyId]?.city?.trim() ?? '')
                .where((c) => c.isNotEmpty)
                .toSet()
                .toList()
              ..sort();

        final selectedCity =
            (_outstandingRouteCity != null &&
                cities.contains(_outstandingRouteCity))
            ? _outstandingRouteCity
            : null;

        final filteredRows = selectedCity == null
            ? rows
            : rows
                  .where(
                    (r) =>
                        (partyMap[r.partyId]?.city?.trim() ?? '') ==
                        selectedCity,
                  )
                  .toList();

        return Column(
          crossAxisAlignment: CrossAxisAlignment.start,
          children: [
            Wrap(
              spacing: 12,
              runSpacing: 8,
              crossAxisAlignment: WrapCrossAlignment.center,
              children: [
                SegmentedButton<bool>(
                  segments: const [
                    ButtonSegment(
                      value: false,
                      label: Text('Receivable (Customers)'),
                    ),
                    ButtonSegment(
                      value: true,
                      label: Text('Payable (Suppliers)'),
                    ),
                  ],
                  selected: {_showPayable},
                  onSelectionChanged: (v) =>
                      _updateState(() => _showPayable = v.first),
                ),
                ..._buildOutstandingModeChips(),
                SegmentedButton<bool>(
                  segments: const [
                    ButtonSegment(value: true, label: Text('Party-wise')),
                    ButtonSegment(value: false, label: Text('Bill-wise')),
                  ],
                  selected: {_outstandingPartyWise},
                  onSelectionChanged: (v) =>
                      _updateState(() => _outstandingPartyWise = v.first),
                ),
                SizedBox(
                  width: 220,
                  child: DropdownButtonFormField<String?>(
                    isExpanded: true,
                    initialValue: selectedCity,
                    decoration: const InputDecoration(
                      labelText: 'City / Route Filter',
                      isDense: true,
                    ),
                    items: [
                      const DropdownMenuItem<String?>(
                        value: null,
                        child: Text('All Cities / Routes'),
                      ),
                      ...cities.map(
                        (c) => DropdownMenuItem<String?>(
                          value: c,
                          child: Text(c, overflow: TextOverflow.ellipsis),
                        ),
                      ),
                    ],
                    onChanged: (v) =>
                        _updateState(() => _outstandingRouteCity = v),
                  ),
                ),
                Builder(
                  builder: (ctx) {
                    Future<void> printSheet() async {
                      final companyName =
                          ref
                              .read(authNotifierProvider)
                              .activeContext
                              ?.company
                              .companyName ??
                          'CheckBook ERP';
                      // Aggregate outstanding per party for daily field collection sheet
                      final byParty = <int, double>{};
                      for (final r in filteredRows) {
                        byParty[r.partyId] =
                            (byParty[r.partyId] ?? 0) + r.outstandingAmount;
                      }
                      final sheetRows =
                          byParty.entries.map((e) {
                            final p = partyMap[e.key];
                            return RouteCollectionRow(
                              partyName: p?.partyName ?? 'Party #${e.key}',
                              city: p?.city ?? '',
                              mobileNo: p?.mobileNo ?? '',
                              outstandingAmount: e.value,
                            );
                          }).toList()..sort(
                            (a, b) => a.partyName.compareTo(b.partyName),
                          );
                      await Printing.layoutPdf(
                        onLayout: (_) => buildRouteCollectionSheetPdf(
                          companyName: companyName,
                          routeCity: selectedCity ?? 'All Routes',
                          rows: sheetRows,
                        ),
                      );
                    }

                    _printOutstandingCallback = filteredRows.isEmpty
                        ? null
                        : () => printSheet();

                    return Wrap(
                      spacing: 8,
                      runSpacing: 6,
                      crossAxisAlignment: WrapCrossAlignment.center,
                      children: [
                        ShortcutTooltip.fromId(
                          shortcutId: 'reports.print',
                          fallbackLabel: 'Print Route Collection Sheet',
                          child: OutlinedButton.icon(
                            onPressed: filteredRows.isEmpty ? null : printSheet,
                            icon: const Icon(Icons.print_outlined, size: 18),
                            label: const Text('Print Route Collection Sheet'),
                          ),
                        ),
                        ReportExportMenu(
                          enabled: filteredRows.isNotEmpty,
                          onBuildData: () {
                            final kind =
                                _showPayable ? 'Payable' : 'Receivable';
                            if (_outstandingPartyWise) {
                              final byParty = <int, double>{};
                              for (final r in filteredRows) {
                                byParty[r.partyId] =
                                    (byParty[r.partyId] ?? 0) +
                                        r.outstandingAmount;
                              }
                              final entries = byParty.entries
                                  .where((e) => e.value.abs() > 0.004)
                                  .toList();
                              final total = entries.fold<double>(
                                  0, (s, e) => s + e.value);
                              return TabularExportData(
                                fileBaseName: '${kind}_Outstanding_PartyWise',
                                title: '$kind Outstanding (Party-Wise)',
                                companyName: _activeCompanyName,
                                subtitle: selectedCity ?? 'All Cities / Routes',
                                headers: const [
                                  'Party Name',
                                  'City',
                                  'Pending Amount',
                                ],
                                numericColumns: const [false, false, true],
                                rows: [
                                  for (final e in entries)
                                    [
                                      partyMap[e.key]?.partyName ??
                                          '#${e.key}',
                                      partyMap[e.key]?.city ?? '-',
                                      formatInr(e.value),
                                    ],
                                ],
                                footerRow: [
                                  'Grand Total (${entries.length} Parties)',
                                  '',
                                  formatInr(total),
                                ],
                              );
                            }
                            final totAmt = filteredRows.fold<double>(
                                0, (s, r) => s + r.totalAmount);
                            final totAlloc = filteredRows.fold<double>(
                                0, (s, r) => s + r.allocatedAmount);
                            final totOut = filteredRows.fold<double>(
                                0, (s, r) => s + r.outstandingAmount);
                            return TabularExportData(
                              fileBaseName: '${kind}_Outstanding_BillWise',
                              title: '$kind Outstanding (Bill-Wise)',
                              companyName: _activeCompanyName,
                              subtitle: selectedCity ?? 'All Cities / Routes',
                              headers: const [
                                'Invoice No',
                                'Party',
                                'City',
                                'Date',
                                'Type',
                                'Total',
                                'Allocated',
                                'Outstanding',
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
                                for (final r in filteredRows)
                                  [
                                    r.invoiceNo,
                                    partyMap[r.partyId]?.partyName ??
                                        '#${r.partyId}',
                                    partyMap[r.partyId]?.city ?? '-',
                                    SmartDateParser.formatDdMmYyyy(
                                        r.invoiceDate),
                                    r.invoiceType,
                                    formatInr(r.totalAmount),
                                    formatInr(r.allocatedAmount),
                                    formatInr(r.outstandingAmount),
                                  ],
                              ],
                              footerRow: [
                                'Grand Total (${filteredRows.length} Bills)',
                                '',
                                '',
                                '',
                                '',
                                formatInr(totAmt),
                                formatInr(totAlloc),
                                formatInr(totOut),
                              ],
                            );
                          },
                        ),
                      ],
                    );
                  },
                ),
              ],
            ),
            const SizedBox(height: 16),
            if (filteredRows.isEmpty)
              _EmptyReportCard(
                message: _showPayable
                    ? 'No outstanding payables.'
                    : 'No outstanding receivables.',
              )
            else if (_outstandingPartyWise) ...[
              Builder(
                builder: (context) {
                  final byParty = <int, double>{};
                  for (final r in filteredRows) {
                    byParty[r.partyId] =
                        (byParty[r.partyId] ?? 0.0) + r.outstandingAmount;
                  }
                  final partyEntries = byParty.entries
                      .where((e) => e.value.abs() > 0.004)
                      .toList();
                  final sortedParties = TableSortHelper.sortedList(
                    partyEntries,
                    ascending: _outstandingPartySortAsc,
                    compare: (a, b) {
                      final pa = partyMap[a.key];
                      final pb = partyMap[b.key];
                      return switch (_outstandingPartySortCol) {
                        0 => TableSortHelper.compareStrings(
                          pa?.partyName ?? '#${a.key}',
                          pb?.partyName ?? '#${b.key}',
                        ),
                        1 => TableSortHelper.compareStrings(
                          pa?.city ?? '',
                          pb?.city ?? '',
                        ),
                        2 => TableSortHelper.compareNums(a.value, b.value),
                        _ => TableSortHelper.compareNums(a.value, b.value),
                      };
                    },
                  );
                  final grandTotal = sortedParties.fold<double>(
                    0.0,
                    (sum, e) => sum + e.value,
                  );
                  void sortParty(int col, bool asc) => _updateState(() {
                    _outstandingPartySortCol = col;
                    _outstandingPartySortAsc = asc;
                  });
                  return Card(
                    clipBehavior: Clip.antiAlias,
                    child: Column(
                      crossAxisAlignment: CrossAxisAlignment.stretch,
                      children: [
                        VirtualizedDataTable(
                          maxHeight: 520,
                          sortColumnIndex: _outstandingPartySortCol,
                          sortAscending: _outstandingPartySortAsc,
                          onSort: sortParty,
                          activeIndex: _tableNav.clampedIndex(
                            sortedParties.length,
                          ),
                          isRowSelected: (i) =>
                              i ==
                              _tableNav.clampedIndex(sortedParties.length),
                          onRowTap: (i) {
                            _tableNav.registerTap(
                              i,
                              itemCount: sortedParties.length,
                              scroll: false,
                            );
                            _updateState(() {});
                          },
                          columns: [
                            const VirtualizedColumn(
                              label: Text('Party Name'),
                              minWidth: 200,
                              flex: 3,
                              sortable: true,
                            ),
                            const VirtualizedColumn(
                              label: Text('City'),
                              minWidth: 120,
                              flex: 2,
                              sortable: true,
                            ),
                            const VirtualizedColumn(
                              label: Text('Pending Amount'),
                              width: 150,
                              numeric: true,
                              sortable: true,
                            ),
                            if (!_showPayable)
                              const VirtualizedColumn(
                                label: Text('Remind'),
                                width: 76,
                              ),
                          ],
                          itemCount: sortedParties.length,
                          rowBuilder: (context, i) {
                            final entry = sortedParties[i];
                            final party = partyMap[entry.key];
                            final pending = entry.value;
                            return [
                              Text(
                                party?.partyName ?? '#${entry.key}',
                                maxLines: 1,
                                overflow: TextOverflow.ellipsis,
                                style: const TextStyle(
                                  fontWeight: FontWeight.w600,
                                ),
                              ),
                              Text(
                                (party?.city == null || party!.city!.isEmpty)
                                    ? '\u2014'
                                    : party.city!,
                                maxLines: 1,
                                overflow: TextOverflow.ellipsis,
                              ),
                              Text(
                                formatInr(pending),
                                style: const TextStyle(
                                  fontWeight: FontWeight.w700,
                                  color: AppTheme.statusError,
                                ),
                              ),
                              if (!_showPayable)
                                Tooltip(
                                  message: 'Send WhatsApp Reminder',
                                  child: IconButton(
                                    icon: const Icon(
                                      Icons.share_outlined,
                                      size: 18,
                                      color: AppTheme.statusSuccess,
                                    ),
                                    onPressed: () {
                                      final comp = ref
                                          .read(
                                            companyMasterControllerProvider,
                                          )
                                          .company;
                                      final companyName =
                                          comp?.companyName ??
                                          ref
                                              .read(authNotifierProvider)
                                              .activeContext
                                              ?.company
                                              .companyName ??
                                          'CheckBook ERP';
                                      final msg =
                                          buildPaymentReminderWhatsAppMessage(
                                            companyName: companyName,
                                            partyName:
                                                party?.partyName ??
                                                '#${entry.key}',
                                            outstandingAmount: pending,
                                            companyUpiId: comp?.upiId,
                                          );
                                      launchWhatsAppShare(
                                        context,
                                        phone: party?.mobileNo ?? '',
                                        message: msg,
                                      );
                                    },
                                  ),
                                ),
                            ];
                          },
                        ),
                        ReportGrandTotalBar(
                          title: 'Grand Total (${sortedParties.length} Parties)',
                          metrics: [
                            ReportTotalMetric(
                              label: 'Pending Amount',
                              value: formatInr(grandTotal),
                              color: AppTheme.statusError,
                              emphasized: true,
                            ),
                          ],
                        ),
                      ],
                    ),
                  );
                },
              ),
            ] else ...[
              Builder(
                builder: (context) {
                  final sortedOutstanding = TableSortHelper.sortedList(
                    filteredRows,
                    ascending: _outstandingSortAsc,
                    compare: (a, b) {
                      final pa = partyMap[a.partyId];
                      final pb = partyMap[b.partyId];
                      return switch (_outstandingSortCol) {
                        0 => TableSortHelper.compareStrings(
                          a.invoiceNo,
                          b.invoiceNo,
                        ),
                        1 => TableSortHelper.compareStrings(
                          pa?.partyName ?? '',
                          pb?.partyName ?? '',
                        ),
                        2 => TableSortHelper.compareStrings(
                          pa?.city ?? '',
                          pb?.city ?? '',
                        ),
                        3 => TableSortHelper.compareDates(
                          a.invoiceDate,
                          b.invoiceDate,
                        ),
                        4 => TableSortHelper.compareStrings(
                          a.invoiceType,
                          b.invoiceType,
                        ),
                        5 => TableSortHelper.compareNums(
                          a.totalAmount,
                          b.totalAmount,
                        ),
                        6 => TableSortHelper.compareNums(
                          a.allocatedAmount,
                          b.allocatedAmount,
                        ),
                        7 => TableSortHelper.compareNums(
                          a.outstandingAmount,
                          b.outstandingAmount,
                        ),
                        _ => TableSortHelper.compareDates(
                          a.invoiceDate,
                          b.invoiceDate,
                        ),
                      };
                    },
                  );
                  void sortOut(int col, bool asc) => _updateState(() {
                    _outstandingSortCol = col;
                    _outstandingSortAsc = asc;
                  });
                  final sumTotal = sortedOutstanding.fold<double>(
                    0,
                    (s, r) => s + r.totalAmount,
                  );
                  final sumAllocated = sortedOutstanding.fold<double>(
                    0,
                    (s, r) => s + r.allocatedAmount,
                  );
                  final sumOutstanding = sortedOutstanding.fold<double>(
                    0,
                    (s, r) => s + r.outstandingAmount,
                  );
                  return Card(
                    clipBehavior: Clip.antiAlias,
                    child: Column(
                      crossAxisAlignment: CrossAxisAlignment.stretch,
                      children: [
                        VirtualizedDataTable(
                          maxHeight: 520,
                          sortColumnIndex: _outstandingSortCol,
                          sortAscending: _outstandingSortAsc,
                          onSort: sortOut,
                          activeIndex: _tableNav.clampedIndex(
                            sortedOutstanding.length,
                          ),
                          isRowSelected: (i) =>
                              i ==
                              _tableNav.clampedIndex(sortedOutstanding.length),
                          onRowTap: (i) {
                            final r = sortedOutstanding[i];
                            final isDouble = _tableNav.registerTap(
                              i,
                              itemCount: sortedOutstanding.length,
                              scroll: false,
                            );
                            _updateState(() {});
                            if (isDouble && r.invoiceId > 0) {
                              openDocumentDrillDown(
                                context,
                                ref,
                                journalId: 0,
                                sourceInvoiceId: r.invoiceId,
                                onAfterEdit: _refresh,
                              );
                            }
                          },
                          columns: [
                            const VirtualizedColumn(
                              label: Text('Invoice No'),
                              width: 130,
                              sortable: true,
                            ),
                            const VirtualizedColumn(
                              label: Text('Party'),
                              minWidth: 160,
                              flex: 2,
                              sortable: true,
                            ),
                            const VirtualizedColumn(
                              label: Text('City'),
                              width: 110,
                              sortable: true,
                            ),
                            const VirtualizedColumn(
                              label: Text('Date'),
                              width: 96,
                              sortable: true,
                            ),
                            const VirtualizedColumn(
                              label: Text('Type'),
                              width: 90,
                              sortable: true,
                            ),
                            const VirtualizedColumn(
                              label: Text('Total'),
                              width: 112,
                              numeric: true,
                              sortable: true,
                            ),
                            const VirtualizedColumn(
                              label: Text('Allocated'),
                              width: 112,
                              numeric: true,
                              sortable: true,
                            ),
                            const VirtualizedColumn(
                              label: Text('Outstanding'),
                              width: 120,
                              numeric: true,
                              sortable: true,
                            ),
                            if (!_showPayable)
                              const VirtualizedColumn(
                                label: Text('Remind'),
                                width: 76,
                              ),
                          ],
                          itemCount: sortedOutstanding.length,
                          rowBuilder: (context, i) {
                            final r = sortedOutstanding[i];
                            final party = partyMap[r.partyId];
                            return [
                              Text(
                                r.invoiceNo,
                                maxLines: 1,
                                overflow: TextOverflow.ellipsis,
                                style: const TextStyle(
                                  fontWeight: FontWeight.w600,
                                ),
                              ),
                              Text(
                                party?.partyName ?? '#${r.partyId}',
                                maxLines: 1,
                                overflow: TextOverflow.ellipsis,
                              ),
                              Text(
                                (party?.city == null || party!.city!.isEmpty)
                                    ? '—'
                                    : party.city!,
                                maxLines: 1,
                                overflow: TextOverflow.ellipsis,
                              ),
                              Text(
                                SmartDateParser.formatDdMmYyyy(r.invoiceDate),
                              ),
                              Text(r.invoiceType),
                              Text('₹${r.totalAmount.toStringAsFixed(2)}'),
                              Text('₹${r.allocatedAmount.toStringAsFixed(2)}'),
                              Text(
                                '₹${r.outstandingAmount.toStringAsFixed(2)}',
                                style: const TextStyle(
                                  fontWeight: FontWeight.w700,
                                  color: AppTheme.statusError,
                                ),
                              ),
                              if (!_showPayable)
                                Tooltip(
                                  message: 'Send WhatsApp Reminder',
                                  child: IconButton(
                                    icon: const Icon(
                                      Icons.share_outlined,
                                      size: 18,
                                      color: AppTheme.statusSuccess,
                                    ),
                                    onPressed: () {
                                      final comp = ref
                                          .read(
                                            companyMasterControllerProvider,
                                          )
                                          .company;
                                      final companyName =
                                          comp?.companyName ??
                                          ref
                                              .read(authNotifierProvider)
                                              .activeContext
                                              ?.company
                                              .companyName ??
                                          'CheckBook ERP';
                                      final msg =
                                          buildPaymentReminderWhatsAppMessage(
                                            companyName: companyName,
                                            partyName:
                                                party?.partyName ??
                                                '#${r.partyId}',
                                            outstandingAmount:
                                                r.outstandingAmount,
                                            companyUpiId: comp?.upiId,
                                          );
                                      launchWhatsAppShare(
                                        context,
                                        phone: party?.mobileNo ?? '',
                                        message: msg,
                                      );
                                    },
                                  ),
                                ),
                            ];
                          },
                        ),
                        ReportGrandTotalBar(
                          title:
                              'Grand Total (${sortedOutstanding.length} Bills)',
                          metrics: [
                            ReportTotalMetric(
                              label: 'Total',
                              value: formatInr(sumTotal),
                            ),
                            ReportTotalMetric(
                              label: 'Allocated',
                              value: formatInr(sumAllocated),
                            ),
                            ReportTotalMetric(
                              label: 'Outstanding',
                              value: formatInr(sumOutstanding),
                              color: AppTheme.statusError,
                              emphasized: true,
                            ),
                          ],
                        ),
                      ],
                    ),
                  );
                },
              ),
            ],
          ],
        );
      },
      loading: () => const _LoadingReportCard(),
      error: (err, _) => _ErrorReportCard(message: '$err', onRetry: _refresh),
    );
  }
}
