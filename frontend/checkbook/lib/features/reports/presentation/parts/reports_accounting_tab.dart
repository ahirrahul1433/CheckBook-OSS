part of '../reports_screen.dart';

extension _ReportsAccountingViews on _ReportsScreenState {
  Widget _buildTrialBalance() {
    final tbAsync = ref.watch(trialBalanceProvider(_tbAsOf));
    final tbRows = tbAsync.asData?.value ?? const <TrialBalanceRowDto>[];
    final sumPeriodDr = tbRows.fold<double>(0, (s, r) => s + r.periodDebit);
    final sumPeriodCr = tbRows.fold<double>(0, (s, r) => s + r.periodCredit);
    final sumClosingDr = tbRows.fold<double>(0, (s, r) => s + r.closingDebit);
    final sumClosingCr = tbRows.fold<double>(0, (s, r) => s + r.closingCredit);
    return Column(
      crossAxisAlignment: CrossAxisAlignment.start,
      children: [
        Wrap(
          spacing: 12,
          runSpacing: 8,
          alignment: WrapAlignment.spaceBetween,
          crossAxisAlignment: WrapCrossAlignment.center,
          children: [
            SizedBox(
              width: 170,
              child: SmartDateField(
                label: 'As Of Date',
                hintText: 'Current',
                allowEmpty: true,
                value: _tbAsOf,
                firstDate: DateTime(2020),
                lastDate: DateTime(2035),
                onChanged: (d) => _updateState(() => _tbAsOf = d),
              ),
            ),
            ReportExportMenu(
              enabled: tbRows.isNotEmpty,
              dataBuilder: () => TabularExportData(
                fileBaseName: 'Trial_Balance',
                title: 'Trial Balance',
                companyName: _activeCompanyName,
                subtitle: _tbAsOf == null
                    ? 'As Of: Current'
                    : 'As Of: ${SmartDateParser.formatDdMmYyyy(_tbAsOf!)}',
                headers: const [
                  'Code',
                  'Account',
                  'Group',
                  'Period Dr',
                  'Period Cr',
                  'Closing Dr',
                  'Closing Cr',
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
                  for (final r in tbRows)
                    [
                      r.accountCode,
                      r.accountName,
                      r.accountGroup,
                      formatInr(r.periodDebit),
                      formatInr(r.periodCredit),
                      formatInr(r.closingDebit),
                      formatInr(r.closingCredit),
                    ],
                ],
                footerRow: [
                  'Grand Total (${tbRows.length})',
                  '',
                  '',
                  formatInr(sumPeriodDr),
                  formatInr(sumPeriodCr),
                  formatInr(sumClosingDr),
                  formatInr(sumClosingCr),
                ],
              ),
            ),
          ],
        ),
        const SizedBox(height: 12),
        tbAsync.when(
          data: (rows) {
            if (rows.isEmpty) {
              return const _EmptyReportCard(
                  message: 'No trial balance rows available.');
            }
            return Card(
              clipBehavior: Clip.antiAlias,
              child: Column(
                crossAxisAlignment: CrossAxisAlignment.stretch,
                children: [
                  VirtualizedDataTable(
                    maxHeight: 520,
                    activeIndex: _tableNav.clampedIndex(rows.length),
                    isRowSelected: (i) => i == _tableNav.clampedIndex(rows.length),
                    onRowTap: (i) {
                      _tableNav.setSelectedIndex(
                        i,
                        itemCount: rows.length,
                        scroll: false,
                      );
                      _updateState(() {});
                    },
                    onRowDoubleTap: (i) {
                      final r = rows[i];
                      _openLedgerDrillDown(
                        r.accountId,
                        accountName: r.accountName,
                      );
                    },
                    columns: const [
                      VirtualizedColumn(label: Text('Code'), width: 100),
                      VirtualizedColumn(
                        label: Text('Account'),
                        minWidth: 200,
                        flex: 3,
                      ),
                      VirtualizedColumn(
                        label: Text('Group'),
                        minWidth: 150,
                        flex: 2,
                      ),
                      VirtualizedColumn(
                        label: Text('Period Dr'),
                        width: 120,
                        numeric: true,
                      ),
                      VirtualizedColumn(
                        label: Text('Period Cr'),
                        width: 120,
                        numeric: true,
                      ),
                      VirtualizedColumn(
                        label: Text('Closing Dr'),
                        width: 120,
                        numeric: true,
                      ),
                      VirtualizedColumn(
                        label: Text('Closing Cr'),
                        width: 120,
                        numeric: true,
                      ),
                    ],
                    itemCount: rows.length,
                    rowBuilder: (context, i) {
                      final r = rows[i];
                      return [
                        Text(r.accountCode),
                        InkWell(
                          onTap: () => _openLedgerDrillDown(
                            r.accountId,
                            accountName: r.accountName,
                          ),
                          child: Text(
                            r.accountName,
                            style: const TextStyle(
                              fontWeight: FontWeight.w600,
                              color: AppTheme.primaryBlue,
                              decoration: TextDecoration.underline,
                            ),
                          ),
                        ),
                        Text(r.accountGroup),
                        Text(formatInr(r.periodDebit)),
                        Text(formatInr(r.periodCredit)),
                        Text(formatInr(r.closingDebit)),
                        Text(formatInr(r.closingCredit)),
                      ];
                    },
                  ),
                  ReportGrandTotalBar(
                    title: 'Grand Total (${rows.length} Accounts)',
                    metrics: [
                      ReportTotalMetric(
                        label: 'Period Dr',
                        value: formatInr(sumPeriodDr),
                      ),
                      ReportTotalMetric(
                        label: 'Period Cr',
                        value: formatInr(sumPeriodCr),
                      ),
                      ReportTotalMetric(
                        label: 'Closing Dr',
                        value: formatInr(sumClosingDr),
                        emphasized: true,
                      ),
                      ReportTotalMetric(
                        label: 'Closing Cr',
                        value: formatInr(sumClosingCr),
                        emphasized: true,
                      ),
                    ],
                  ),
                ],
              ),
            );
          },
          loading: () => const _LoadingReportCard(),
          error: (err, _) =>
              _ErrorReportCard(message: '$err', onRetry: _refresh),
        ),
      ],
    );
  }

  // ── Phase B: Account Ledger List + Drill-Down ─────────────────────────────
  Widget _buildAccountLedgerList() {
    final ledgerAsync = ref.watch(ledgerListProvider(_ledgerFilter));
    final ledgerRows =
        ledgerAsync.asData?.value ?? const <AccountLedgerListItemDto>[];
    final openDr = ledgerRows
        .where((r) => r.openingType.toUpperCase() == 'DB')
        .fold<double>(0, (s, r) => s + r.openingBalance);
    final openCr = ledgerRows
        .where((r) => r.openingType.toUpperCase() != 'DB')
        .fold<double>(0, (s, r) => s + r.openingBalance);
    final periodDr = ledgerRows.fold<double>(0, (s, r) => s + r.periodDebit);
    final periodCr = ledgerRows.fold<double>(0, (s, r) => s + r.periodCredit);
    final closeDr = ledgerRows
        .where((r) => r.closingType.toUpperCase() == 'DB')
        .fold<double>(0, (s, r) => s + r.closingBalance);
    final closeCr = ledgerRows
        .where((r) => r.closingType.toUpperCase() != 'DB')
        .fold<double>(0, (s, r) => s + r.closingBalance);

    return Column(
      crossAxisAlignment: CrossAxisAlignment.start,
      children: [
        Wrap(
          spacing: 12,
          runSpacing: 10,
          crossAxisAlignment: WrapCrossAlignment.center,
          children: [
            SizedBox(
              width: 240,
              child: TextField(
                controller: _ledgerSearchCtrl,
                decoration: const InputDecoration(
                  isDense: true,
                  hintText: 'Search account or group...',
                  prefixIcon: Icon(Icons.search, size: 18),
                ),
                onChanged: (v) => _updateState(() => _ledgerSearch = v.trim()),
              ),
            ),
            SizedBox(
              width: 170,
              child: TextField(
                controller: _ledgerCityCtrl,
                focusNode: _ledgerCityFocusNode,
                decoration: const InputDecoration(
                  isDense: true,
                  hintText: 'Filter by City / Route',
                  prefixIcon: Icon(Icons.location_on_outlined, size: 18),
                ),
                onChanged: (v) => _updateState(() => _ledgerCity = v.trim()),
              ),
            ),
            _buildDateFilterBar(),
            ReportExportMenu(
              enabled: ledgerRows.isNotEmpty,
              dataBuilder: () => TabularExportData(
                fileBaseName: 'Account_Ledger_Summary',
                title: 'Account Ledger Summary',
                companyName: _activeCompanyName,
                subtitle: _periodSubtitle,
                headers: const [
                  'Account Name',
                  'Group',
                  'City',
                  'Opening',
                  'Debit',
                  'Credit',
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
                  for (final r in ledgerRows)
                    [
                      r.accountName,
                      r.accountGroup,
                      (r.city == null || r.city!.isEmpty) ? '-' : r.city!,
                      '${formatInr(r.openingBalance)} ${r.openingType}',
                      formatInr(r.periodDebit),
                      formatInr(r.periodCredit),
                      '${formatInr(r.closingBalance)} ${r.closingType}',
                    ],
                ],
                footerRow: [
                  'Total (${ledgerRows.length} Accounts)',
                  '',
                  '',
                  'Dr ${formatInr(openDr)} / Cr ${formatInr(openCr)}',
                  formatInr(periodDr),
                  formatInr(periodCr),
                  'Dr ${formatInr(closeDr)} / Cr ${formatInr(closeCr)}',
                ],
              ),
            ),
          ],
        ),
        const SizedBox(height: 12),
        ledgerAsync.when(
          data: (rows) {
            if (rows.isEmpty) {
              return const _EmptyReportCard(
                  message: 'No accounts match the selected filters.');
            }
            final sortedRows = TableSortHelper.sortedList(
              rows,
              ascending: _ledgerListSortAsc,
              compare: (a, b) => switch (_ledgerListSortCol) {
                0 => TableSortHelper.compareStrings(
                    a.accountName, b.accountName),
                1 => TableSortHelper.compareStrings(
                    a.accountGroup, b.accountGroup),
                2 => TableSortHelper.compareStrings(a.city ?? '', b.city ?? ''),
                3 => TableSortHelper.compareNums(
                    a.openingBalance, b.openingBalance),
                4 => TableSortHelper.compareNums(
                    a.closingBalance, b.closingBalance),
                _ => TableSortHelper.compareStrings(
                    a.accountName, b.accountName),
              },
            );
            void sortLedger(int col, bool asc) => _updateState(() {
                  _ledgerListSortCol = col;
                  _ledgerListSortAsc = asc;
                });
            return Card(
              clipBehavior: Clip.antiAlias,
              child: Column(
                crossAxisAlignment: CrossAxisAlignment.stretch,
                children: [
                  VirtualizedDataTable(
                    maxHeight: 520,
                    sortColumnIndex: _ledgerListSortCol,
                    sortAscending: _ledgerListSortAsc,
                    onSort: sortLedger,
                    activeIndex: _tableNav.clampedIndex(sortedRows.length),
                    isRowSelected: (i) =>
                        i == _tableNav.clampedIndex(sortedRows.length),
                    onRowTap: (i) {
                      _tableNav.setSelectedIndex(
                        i,
                        itemCount: sortedRows.length,
                        scroll: false,
                      );
                      _updateState(() {});
                    },
                    onRowDoubleTap: (i) {
                      final r = sortedRows[i];
                      _openLedgerDrillDown(
                        r.accountId,
                        accountName: r.accountName,
                      );
                    },
                    columns: const [
                      VirtualizedColumn(
                        label: Text('Account Name'),
                        minWidth: 200,
                        flex: 3,
                        sortable: true,
                      ),
                      VirtualizedColumn(
                        label: Text('Group'),
                        minWidth: 150,
                        flex: 2,
                        sortable: true,
                      ),
                      VirtualizedColumn(
                        label: Text('City'),
                        width: 120,
                        sortable: true,
                      ),
                      VirtualizedColumn(
                        label: Text('Opening'),
                        width: 155,
                        numeric: true,
                        sortable: true,
                      ),
                      VirtualizedColumn(
                        label: Text('Closing'),
                        width: 155,
                        numeric: true,
                        sortable: true,
                      ),
                    ],
                    itemCount: sortedRows.length,
                    rowBuilder: (context, i) {
                      final r = sortedRows[i];
                      return [
                        InkWell(
                          onTap: () => _openLedgerDrillDown(
                            r.accountId,
                            accountName: r.accountName,
                          ),
                          child: Text(
                            r.accountName,
                            style: const TextStyle(
                              fontWeight: FontWeight.w600,
                              color: AppTheme.primaryBlue,
                              decoration: TextDecoration.underline,
                            ),
                          ),
                        ),
                        Text(r.accountGroup),
                        Text(
                          (r.city == null || r.city!.isEmpty) ? '—' : r.city!,
                        ),
                        _BalanceBadge(
                          amount: r.openingBalance,
                          type: r.openingType,
                        ),
                        _BalanceBadge(
                          amount: r.closingBalance,
                          type: r.closingType,
                          bold: true,
                        ),
                      ];
                    },
                  ),
                  ReportGrandTotalBar(
                    title: 'Grand Total (${sortedRows.length} Accounts)',
                    metrics: [
                      ReportTotalMetric(
                        label: 'Opening Dr/Cr',
                        value: '${formatInr(openDr)} / ${formatInr(openCr)}',
                      ),
                      ReportTotalMetric(
                        label: 'Debit',
                        value: formatInr(periodDr),
                      ),
                      ReportTotalMetric(
                        label: 'Credit',
                        value: formatInr(periodCr),
                      ),
                      ReportTotalMetric(
                        label: 'Closing Dr/Cr',
                        value: '${formatInr(closeDr)} / ${formatInr(closeCr)}',
                        emphasized: true,
                      ),
                    ],
                  ),
                ],
              ),
            );
          },
          loading: () => const _LoadingReportCard(),
          error: (err, _) =>
              _ErrorReportCard(message: '$err', onRetry: _refresh),
        ),
      ],
    );
  }

  Widget _buildBalanceSheet() {
    final fsAsync = ref.watch(financialStatementsProvider(_range));
    final schAsync = _balanceSheetScheduleIII
        ? ref.watch(scheduleIIIBalanceSheetProvider(_range.to))
        : null;
    final bsData = fsAsync.asData?.value.balanceSheet;
    final schData = schAsync?.asData?.value;
    return Column(
      crossAxisAlignment: CrossAxisAlignment.start,
      children: [
        Wrap(
          spacing: 12,
          runSpacing: 10,
          alignment: WrapAlignment.spaceBetween,
          crossAxisAlignment: WrapCrossAlignment.center,
          children: [
            _buildDateFilterBar(),
            Wrap(
              spacing: 10,
              runSpacing: 8,
              crossAxisAlignment: WrapCrossAlignment.center,
              children: [
                SegmentedButton<bool>(
                  segments: const [
                    ButtonSegment(
                        value: false, label: Text('Standard T-Format')),
                    ButtonSegment(value: true, label: Text('MCA Schedule III')),
                  ],
                  selected: {_balanceSheetScheduleIII},
                  onSelectionChanged: (v) =>
                      _updateState(() => _balanceSheetScheduleIII = v.first),
                ),
                ReportExportMenu(
                  enabled: _balanceSheetScheduleIII
                      ? schData != null
                      : bsData != null,
                  onBuildData: () {
                    if (_balanceSheetScheduleIII && schData != null) {
                      final rows = <List<String>>[];
                      for (final sec in schData.equityAndLiabilities) {
                        rows.add([
                          'EQUITY & LIABILITIES - ${sec.heading}',
                          '',
                          formatInr(sec.subTotal),
                        ]);
                        for (final item in sec.items) {
                          rows.add([
                            '  Note ${item.noteNo}: ${item.lineName}',
                            '',
                            formatInr(item.amount),
                          ]);
                          for (final acc in item.accounts) {
                            rows.add([
                              '    ${acc.accountName}',
                              formatInr(acc.amount),
                              '',
                            ]);
                          }
                        }
                      }
                      for (final sec in schData.assets) {
                        rows.add([
                          'ASSETS - ${sec.heading}',
                          '',
                          formatInr(sec.subTotal),
                        ]);
                        for (final item in sec.items) {
                          rows.add([
                            '  Note ${item.noteNo}: ${item.lineName}',
                            '',
                            formatInr(item.amount),
                          ]);
                          for (final acc in item.accounts) {
                            rows.add([
                              '    ${acc.accountName}',
                              formatInr(acc.amount),
                              '',
                            ]);
                          }
                        }
                      }
                      return TabularExportData(
                        fileBaseName: 'Balance_Sheet_Schedule_III',
                        title: 'Balance Sheet (MCA Schedule III)',
                        companyName: _activeCompanyName,
                        subtitle:
                            'As Of: ${SmartDateParser.formatDdMmYyyy(schData.asOfDate)}',
                        headers: const ['Particulars', 'Detail', 'Amount'],
                        numericColumns: const [false, true, true],
                        rows: rows,
                        footerRow: [
                          'Totals',
                          'Liab: ${formatInr(schData.totalEquityAndLiabilities)}',
                          'Assets: ${formatInr(schData.totalAssets)}',
                        ],
                      );
                    }
                    final bs = bsData!;
                    final rows = <List<String>>[
                      for (final g in bs.liabilities) ...[
                        ['Liabilities - ${g.groupName}', '', formatInr(g.total)],
                        for (final a in g.accounts)
                          ['  ${a.accountName}', formatInr(a.amount), ''],
                      ],
                      [
                        'Liabilities - Net Profit (Carry-Over)',
                        '',
                        formatInr(bs.netProfit),
                      ],
                      for (final g in bs.assets) ...[
                        ['Assets - ${g.groupName}', '', formatInr(g.total)],
                        for (final a in g.accounts)
                          ['  ${a.accountName}', formatInr(a.amount), ''],
                      ],
                    ];
                    return TabularExportData(
                      fileBaseName: 'Balance_Sheet',
                      title: 'Balance Sheet',
                      companyName: _activeCompanyName,
                      subtitle: _periodSubtitle,
                      headers: const ['Group / Account', 'Detail', 'Total'],
                      numericColumns: const [false, true, true],
                      rows: rows,
                      footerRow: [
                        'Grand Totals',
                        'Liabilities: ${formatInr(bs.totalLiabilities)}',
                        'Assets: ${formatInr(bs.totalAssets)}',
                      ],
                    );
                  },
                ),
              ],
            ),
          ],
        ),
        const SizedBox(height: 12),
        if (_balanceSheetScheduleIII && schAsync != null)
          schAsync.when(
            data: (sch) => DualAxisScrollView(
              maxHeight: 560,
              enableHorizontal: false,
              child: ScheduleIIIBalanceSheetView(
                report: sch,
                onTapAccount: _openLedgerDrillDown,
              ),
            ),
            loading: () => const _LoadingReportCard(),
            error: (err, _) =>
                _ErrorReportCard(message: '$err', onRetry: _refresh),
          )
        else
          fsAsync.when(
          data: (fs) {
            final bs = fs.balanceSheet;
            final pnl = fs.tradingAndPnl;
            return Column(
              crossAxisAlignment: CrossAxisAlignment.start,
              children: [
                Wrap(
                  spacing: 12,
                  runSpacing: 8,
                  children: [
                    _SummaryChip(
                      label: 'Stock-in-Hand',
                      value: formatInr(bs.stockInHand),
                      color: AppTheme.primaryBlue,
                    ),
                    _SummaryChip(
                      label: 'Net Profit (${pnl.netProfitPercent.toStringAsFixed(1)}%)',
                      value: formatInr(bs.netProfit),
                      color: bs.netProfit >= 0
                          ? AppTheme.statusSuccess
                          : AppTheme.statusError,
                    ),
                    _SummaryChip(
                      label: 'Status',
                      value: bs.isBalanced ? 'Balanced' : 'Unbalanced',
                      color: bs.isBalanced
                          ? AppTheme.statusSuccess
                          : AppTheme.statusWarning,
                    ),
                  ],
                ),
                const SizedBox(height: 12),
                DualAxisScrollView(
                  maxHeight: 520,
                  enableHorizontal: false,
                  child: LayoutBuilder(builder: (ctx, c) {
                    final wide = c.maxWidth >= 820;
                    final liabPanel = _BalanceSheetSideCard(
                      title: 'Liabilities',
                      groups: bs.liabilities,
                      extraLabel: 'Net Profit (Carry-Over)',
                      extraAmount: bs.netProfit,
                      grandTotal: bs.totalLiabilities,
                      onTapAccount: _openLedgerDrillDown,
                    );
                    final assetPanel = _BalanceSheetSideCard(
                      title: 'Assets',
                      groups: bs.assets,
                      grandTotal: bs.totalAssets,
                      onTapAccount: _openLedgerDrillDown,
                    );
                    if (wide) {
                      return Row(
                        crossAxisAlignment: CrossAxisAlignment.start,
                        children: [
                          Expanded(child: liabPanel),
                          const SizedBox(width: 16),
                          Expanded(child: assetPanel),
                        ],
                      );
                    }
                    return Column(
                      children: [
                        liabPanel,
                        const SizedBox(height: 16),
                        assetPanel,
                      ],
                    );
                  }),
                ),
                const SizedBox(height: 8),
                Card(
                  child: ReportGrandTotalBar(
                    title: 'Balance Sheet Totals',
                    metrics: [
                      ReportTotalMetric(
                        label: 'Total Liabilities',
                        value: formatInr(bs.totalLiabilities),
                        emphasized: true,
                      ),
                      ReportTotalMetric(
                        label: 'Total Assets',
                        value: formatInr(bs.totalAssets),
                        emphasized: true,
                      ),
                    ],
                  ),
                ),
              ],
            );
          },
          loading: () => const _LoadingReportCard(),
          error: (err, _) =>
              _ErrorReportCard(message: '$err', onRetry: _refresh),
        ),
      ],
    );
  }

  // ── Phase B: Trading & P&L Statement ──────────────────────────────────────
  Widget _buildTradingAndPnl() {
    final fsAsync = ref.watch(financialStatementsProvider(_range));
    final pnlData = fsAsync.asData?.value.tradingAndPnl;
    double sumLines(List<StatementLineDto> lines) =>
        lines.fold<double>(0, (s, l) => s + l.amount);

    return Column(
      crossAxisAlignment: CrossAxisAlignment.start,
      children: [
        Wrap(
          spacing: 12,
          runSpacing: 8,
          alignment: WrapAlignment.spaceBetween,
          crossAxisAlignment: WrapCrossAlignment.center,
          children: [
            _buildDateFilterBar(),
            ReportExportMenu(
              enabled: pnlData != null,
              onBuildData: () {
                final pnl = pnlData!;
                final totalExp =
                    sumLines(pnl.directExpenses) + sumLines(pnl.indirectExpenses);
                final totalInc =
                    sumLines(pnl.directIncomes) + sumLines(pnl.indirectIncomes);
                final rows = <List<String>>[
                  for (final l in pnl.directExpenses)
                    ['Direct Expense', l.accountName, formatInr(l.amount)],
                  for (final l in pnl.indirectExpenses)
                    ['Indirect Expense', l.accountName, formatInr(l.amount)],
                  for (final l in pnl.directIncomes)
                    ['Direct Income', l.accountName, formatInr(l.amount)],
                  for (final l in pnl.indirectIncomes)
                    ['Indirect Income', l.accountName, formatInr(l.amount)],
                ];
                return TabularExportData(
                  fileBaseName: 'Trading_and_PnL',
                  title: 'Trading & Profit & Loss Statement',
                  companyName: _activeCompanyName,
                  subtitle: _periodSubtitle,
                  headers: const ['Section', 'Account', 'Amount'],
                  numericColumns: const [false, false, true],
                  rows: rows,
                  footerRow: [
                    'Gross Profit: ${formatInr(pnl.grossProfit)}',
                    'Exp: ${formatInr(totalExp)} | Inc: ${formatInr(totalInc)}',
                    'Net Profit: ${formatInr(pnl.netProfit)}',
                  ],
                );
              },
            ),
          ],
        ),
        const SizedBox(height: 12),
        fsAsync.when(
          data: (fs) {
            final pnl = fs.tradingAndPnl;
            final totalExp =
                sumLines(pnl.directExpenses) + sumLines(pnl.indirectExpenses);
            final totalInc =
                sumLines(pnl.directIncomes) + sumLines(pnl.indirectIncomes);
            return Column(
              crossAxisAlignment: CrossAxisAlignment.start,
              children: [
                Wrap(
                  spacing: 12,
                  runSpacing: 8,
                  children: [
                    _SummaryChip(
                      label: 'Gross Profit',
                      value: formatInr(pnl.grossProfit),
                      color: pnl.grossProfit >= 0
                          ? AppTheme.statusSuccess
                          : AppTheme.statusError,
                    ),
                    _SummaryChip(
                      label: 'Net Profit',
                      value: formatInr(pnl.netProfit),
                      color: pnl.netProfit >= 0
                          ? AppTheme.statusSuccess
                          : AppTheme.statusError,
                    ),
                    _SummaryChip(
                      label: 'NP %',
                      value: '${pnl.netProfitPercent.toStringAsFixed(2)}%',
                      color: AppTheme.primaryBlue,
                    ),
                  ],
                ),
                const SizedBox(height: 12),
                DualAxisScrollView(
                  maxHeight: 520,
                  enableHorizontal: false,
                  child: LayoutBuilder(builder: (ctx, c) {
                    final wide = c.maxWidth >= 820;
                    final expCard = _PnlSideCard(
                      title: 'Expenses',
                      sections: [
                        ('Direct Expenses', pnl.directExpenses),
                        ('Indirect Expenses', pnl.indirectExpenses),
                      ],
                      onTapAccount: _openLedgerDrillDown,
                    );
                    final incCard = _PnlSideCard(
                      title: 'Incomes',
                      sections: [
                        ('Direct Incomes', pnl.directIncomes),
                        ('Indirect Incomes', pnl.indirectIncomes),
                      ],
                      onTapAccount: _openLedgerDrillDown,
                    );
                    if (wide) {
                      return Row(
                        crossAxisAlignment: CrossAxisAlignment.start,
                        children: [
                          Expanded(child: expCard),
                          const SizedBox(width: 16),
                          Expanded(child: incCard),
                        ],
                      );
                    }
                    return Column(
                      children: [
                        expCard,
                        const SizedBox(height: 16),
                        incCard,
                      ],
                    );
                  }),
                ),
                const SizedBox(height: 8),
                Card(
                  child: ReportGrandTotalBar(
                    title: 'Trading & P&L Totals',
                    metrics: [
                      ReportTotalMetric(
                        label: 'Total Expenses',
                        value: formatInr(totalExp),
                      ),
                      ReportTotalMetric(
                        label: 'Total Incomes',
                        value: formatInr(totalInc),
                      ),
                      ReportTotalMetric(
                        label: 'Net Profit',
                        value: formatInr(pnl.netProfit),
                        color: pnl.netProfit >= 0
                            ? AppTheme.statusSuccess
                            : AppTheme.statusError,
                        emphasized: true,
                      ),
                    ],
                  ),
                ),
              ],
            );
          },
          loading: () => const _LoadingReportCard(),
          error: (err, _) =>
              _ErrorReportCard(message: '$err', onRetry: _refresh),
        ),
      ],
    );
  }

  // ── Phase B: Day Book ─────────────────────────────────────────────────────
  Widget _buildDayBook() {
    final dayBookAsync = ref.watch(dayBookProvider(_dayBookFilter));
    final dayRows = dayBookAsync.asData?.value ?? const <DayBookRowDto>[];
    _currentDayBookRows = dayRows;
    final totalCredit = dayRows.fold<double>(0, (s, r) => s + r.credit);
    final totalDebit = dayRows.fold<double>(0, (s, r) => s + r.debit);
    return Column(
      crossAxisAlignment: CrossAxisAlignment.start,
      children: [
        Wrap(
          spacing: 12,
          runSpacing: 10,
          crossAxisAlignment: WrapCrossAlignment.center,
          children: [
            _buildDateFilterBar(),
            SizedBox(
              width: 180,
              child: DropdownButtonFormField<String>(
                isExpanded: true,
                initialValue: _dayBookType,
                decoration:
                    const InputDecoration(isDense: true, labelText: 'Type'),
                items: const [
                  DropdownMenuItem(value: '', child: Text('All Types')),
                  DropdownMenuItem(value: 'Sales', child: Text('Sales')),
                  DropdownMenuItem(value: 'Purchase', child: Text('Purchase')),
                  DropdownMenuItem(value: 'Receipt', child: Text('Receipt')),
                  DropdownMenuItem(value: 'Payment', child: Text('Payment')),
                  DropdownMenuItem(value: 'Contra', child: Text('Contra')),
                  DropdownMenuItem(value: 'Journal', child: Text('Journal')),
                ],
                onChanged: (v) => _updateState(() {
                  _dayBookType = v ?? '';
                  _tableNav.reset();
                }),
              ),
            ),
            ReportExportMenu(
              enabled: dayRows.isNotEmpty,
              dataBuilder: () => TabularExportData(
                fileBaseName: 'Day_Book',
                title: 'Day Book',
                companyName: _activeCompanyName,
                subtitle: _dayBookType.isEmpty
                    ? _periodSubtitle
                    : '$_periodSubtitle | Type: $_dayBookType',
                headers: const [
                  'Date',
                  'Type',
                  'Vou No',
                  'Account Name',
                  'Credit',
                  'Debit',
                ],
                numericColumns: const [false, false, false, false, true, true],
                rows: [
                  for (final r in dayRows)
                    [
                      SmartDateParser.formatDdMmYyyy(r.date),
                      r.voucherType,
                      r.voucherNo,
                      r.accountName,
                      r.credit > 0 ? formatInr(r.credit) : '-',
                      r.debit > 0 ? formatInr(r.debit) : '-',
                    ],
                ],
                footerRow: [
                  'Total Entries: ${dayRows.length}',
                  '',
                  '',
                  '',
                  formatInr(totalCredit),
                  formatInr(totalDebit),
                ],
              ),
            ),
          ],
        ),
        const SizedBox(height: 12),
        dayBookAsync.when(
          data: (rows) {
            if (rows.isEmpty) {
              return const _EmptyReportCard(
                  message: 'No posted vouchers in this date range.');
            }
            void openRow(DayBookRowDto r) => openDocumentDrillDown(
                  context,
                  ref,
                  journalId: r.journalId,
                  sourceInvoiceId: r.sourceInvoiceId,
                  isAutoGenerated: r.isAutoGenerated,
                  onAfterEdit: _refresh,
                );
            return Card(
              clipBehavior: Clip.antiAlias,
              child: Column(
                crossAxisAlignment: CrossAxisAlignment.stretch,
                children: [
                  VirtualizedDataTable(
                    maxHeight: 520,
                    activeIndex: _tableNav.clampedIndex(rows.length),
                    isRowSelected: (i) =>
                        i == _tableNav.clampedIndex(rows.length),
                    onRowTap: (i) {
                      _tableNav.setSelectedIndex(
                        i,
                        itemCount: rows.length,
                        scroll: false,
                      );
                      _updateState(() {});
                    },
                    onRowDoubleTap: (i) => openRow(rows[i]),
                    columns: const [
                      VirtualizedColumn(label: Text('Date'), width: 105),
                      VirtualizedColumn(label: Text('Type'), width: 100),
                      VirtualizedColumn(label: Text('Vou No'), width: 145),
                      VirtualizedColumn(
                        label: Text('Account Name'),
                        minWidth: 210,
                        flex: 3,
                      ),
                      VirtualizedColumn(
                        label: Text('Credit'),
                        width: 135,
                        numeric: true,
                      ),
                      VirtualizedColumn(
                        label: Text('Debit'),
                        width: 135,
                        numeric: true,
                      ),
                    ],
                    itemCount: rows.length,
                    rowBuilder: (context, i) {
                      final r = rows[i];
                      return [
                        Text(SmartDateParser.formatDdMmYyyy(r.date)),
                        Text(r.voucherType),
                        InkWell(
                          onTap: () => openRow(r),
                          child: Row(
                            mainAxisSize: MainAxisSize.min,
                            children: [
                              Flexible(
                                child: Text(
                                  r.voucherNo,
                                  overflow: TextOverflow.ellipsis,
                                  style: const TextStyle(
                                    fontWeight: FontWeight.w600,
                                    color: AppTheme.primaryBlue,
                                    decoration: TextDecoration.underline,
                                  ),
                                ),
                              ),
                              const SizedBox(width: 4),
                              const Icon(
                                Icons.open_in_new,
                                size: 13,
                                color: AppTheme.primaryBlue,
                              ),
                            ],
                          ),
                        ),
                        Text(r.accountName),
                        Text(
                          r.credit > 0 ? formatInr(r.credit) : '—',
                          style: TextStyle(
                            fontWeight: r.credit > 0
                                ? FontWeight.w600
                                : FontWeight.normal,
                            color: r.credit > 0 ? AppTheme.kpiCash : null,
                          ),
                        ),
                        Text(
                          r.debit > 0 ? formatInr(r.debit) : '—',
                          style: TextStyle(
                            fontWeight: r.debit > 0
                                ? FontWeight.w600
                                : FontWeight.normal,
                            color: r.debit > 0 ? AppTheme.kpiPayable : null,
                          ),
                        ),
                      ];
                    },
                  ),
                  ReportGrandTotalBar(
                    title: 'Day Book Totals',
                    metrics: [
                      ReportTotalMetric(
                        label: 'Total Entries',
                        value: '${rows.length}',
                      ),
                      ReportTotalMetric(
                        label: 'Total Credit',
                        value: formatInr(totalCredit),
                        color: AppTheme.kpiCash,
                        emphasized: true,
                      ),
                      ReportTotalMetric(
                        label: 'Total Debit',
                        value: formatInr(totalDebit),
                        color: AppTheme.kpiPayable,
                        emphasized: true,
                      ),
                    ],
                  ),
                ],
              ),
            );
          },
          loading: () => const _LoadingReportCard(),
          error: (err, _) =>
              _ErrorReportCard(message: '$err', onRetry: _refresh),
        ),
      ],
    );
  }
}
