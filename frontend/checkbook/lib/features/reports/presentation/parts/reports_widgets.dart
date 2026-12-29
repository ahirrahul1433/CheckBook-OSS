part of '../reports_screen.dart';

class _LedgerDrillDownDialog extends ConsumerWidget {
  const _LedgerDrillDownDialog({
    required this.accountId,
    required this.fromDate,
    required this.toDate,
  });

  final int accountId;
  final DateTime fromDate;
  final DateTime toDate;

  @override
  Widget build(BuildContext context, WidgetRef ref) {
    final stmtAsync = ref.watch(accountLedgerProvider(
      (accountId: accountId, from: fromDate, to: toDate),
    ));

    return Dialog.fullscreen(
      child: CallbackShortcuts(
        bindings: <ShortcutActivator, VoidCallback>{
          const SingleActivator(LogicalKeyboardKey.escape): () =>
              Navigator.of(context).pop(),
        },
        child: Scaffold(
          backgroundColor: Theme.of(context).scaffoldBackgroundColor,
          body: Column(
            children: [
              Container(
                width: double.infinity,
                padding:
                    const EdgeInsets.symmetric(horizontal: 20, vertical: 12),
                decoration: BoxDecoration(
                  color: Theme.of(context).colorScheme.surface,
                  border: Border(
                    bottom: BorderSide(
                      color: Theme.of(context).brightness == Brightness.dark
                          ? AppTheme.darkBorder
                          : Theme.of(context).dividerColor,
                    ),
                  ),
                ),
                child: Wrap(
                  alignment: WrapAlignment.spaceBetween,
                  crossAxisAlignment: WrapCrossAlignment.center,
                  spacing: 8,
                  runSpacing: 8,
                  children: [
                    Text('Ledger Statement',
                        style: Theme.of(context).textTheme.titleLarge),
                    Wrap(
                      spacing: 8,
                      runSpacing: 6,
                      crossAxisAlignment: WrapCrossAlignment.center,
                      children: [
                        if (stmtAsync.asData?.value != null) ...[
                          ReportExportMenu(
                            onBuildData: () {
                              final stmt = stmtAsync.asData!.value;
                              final companyName = ref
                                      .read(authNotifierProvider)
                                      .activeContext
                                      ?.company
                                      .companyName ??
                                  'CheckBook ERP';
                              final totDr = stmt.transactions
                                  .fold<double>(0, (s, t) => s + t.debit);
                              final totCr = stmt.transactions
                                  .fold<double>(0, (s, t) => s + t.credit);
                              return TabularExportData(
                                fileBaseName: '${stmt.accountName}_Ledger',
                                title: 'Account Ledger: ${stmt.accountName}',
                                companyName: companyName,
                                subtitle:
                                    'Period: ${SmartDateParser.formatDdMmYyyy(fromDate)} to ${SmartDateParser.formatDdMmYyyy(toDate)} | Opening: ${formatInr(stmt.openingBalance)} ${stmt.openingType}',
                                headers: const [
                                  'Date',
                                  'Voucher No',
                                  'Type',
                                  'Particulars',
                                  'Narration',
                                  'Debit',
                                  'Credit',
                                  'Running Balance',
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
                                  for (final t in stmt.transactions)
                                    [
                                      SmartDateParser.formatDdMmYyyy(t.date),
                                      t.voucherNo,
                                      t.voucherType,
                                      t.particulars,
                                      t.narration.isEmpty ? '-' : t.narration,
                                      t.debit > 0 ? formatInr(t.debit) : '-',
                                      t.credit > 0 ? formatInr(t.credit) : '-',
                                      '${formatInr(t.runningBalance)} ${t.runningType}',
                                    ],
                                ],
                                footerRow: [
                                  'Grand Total (${stmt.transactions.length})',
                                  '',
                                  '',
                                  '',
                                  '',
                                  formatInr(totDr),
                                  formatInr(totCr),
                                  'Closing: ${formatInr(stmt.closingBalance)} ${stmt.closingType}',
                                ],
                              );
                            },
                            onCustomPrintPdf: () async {
                              final stmt = stmtAsync.asData!.value;
                              final companyName = ref
                                      .read(authNotifierProvider)
                                      .activeContext
                                      ?.company
                                      .companyName ??
                                  'CheckBook ERP';
                              await Printing.layoutPdf(
                                name: '${stmt.accountName}_Ledger.pdf',
                                onLayout: (_) => buildLedgerPdf(
                                  statement: stmt,
                                  companyName: companyName,
                                  fromDate: fromDate,
                                  toDate: toDate,
                                ),
                              );
                            },
                          ),
                          OutlinedButton.icon(
                            onPressed: () async {
                              final stmt = stmtAsync.asData!.value;
                              final parties =
                                  ref.read(partiesListProvider).asData?.value ??
                                      <PartyDto>[];
                              final party = parties
                                  .where((p) => p.accountId == stmt.accountId)
                                  .firstOrNull;
                              final companyName = ref
                                      .read(authNotifierProvider)
                                      .activeContext
                                      ?.company
                                      .companyName ??
                                  'CheckBook ERP';
                              final uri = buildWhatsAppLedgerUri(
                                mobileNo: party?.mobileNo,
                                companyName: companyName,
                                partyName: stmt.accountName,
                                closingBalance: stmt.closingBalance,
                                closingType: stmt.closingType,
                                fromDate: fromDate,
                                toDate: toDate,
                              );
                              if (uri == null) {
                                if (context.mounted) {
                                  ScaffoldMessenger.of(context).showSnackBar(
                                    const SnackBar(
                                      backgroundColor: AppTheme.statusWarning,
                                      content: Text(
                                          'No valid 10-digit mobile number found for this party.'),
                                    ),
                                  );
                                }
                                return;
                              }
                              await launchUrl(uri,
                                  mode: LaunchMode.externalApplication);
                            },
                            icon: const Icon(Icons.chat_outlined,
                                size: 18, color: AppTheme.statusSuccess),
                            label: const Text('WhatsApp'),
                          ),
                        ],
                        IconButton(
                          icon: const Icon(Icons.close),
                          tooltip: 'Close (Esc)',
                          onPressed: () => Navigator.of(context).pop(),
                        ),
                      ],
                    ),
                  ],
                ),
              ),
              Expanded(
                child: stmtAsync.when(
                  data: (stmt) {
                    return SingleChildScrollView(
                      padding: const EdgeInsets.all(20),
                      child: Column(
                        crossAxisAlignment: CrossAxisAlignment.start,
                        children: [
                          Card(
                            child: Padding(
                              padding: const EdgeInsets.all(16),
                              child: Wrap(
                                spacing: 24,
                                runSpacing: 8,
                                children: [
                                  Column(
                                    crossAxisAlignment:
                                        CrossAxisAlignment.start,
                                    children: [
                                      Text(stmt.accountName,
                                          style: Theme.of(context)
                                              .textTheme
                                              .titleMedium),
                                      Text(
                                        '${stmt.accountGroup}${stmt.city != null && stmt.city!.isNotEmpty ? ' · ${stmt.city}' : ''}',
                                        style: Theme.of(context)
                                            .textTheme
                                            .bodySmall,
                                      ),
                                    ],
                                  ),
                                  _BalanceBadge(
                                    prefix: 'Opening: ',
                                    amount: stmt.openingBalance,
                                    type: stmt.openingType,
                                  ),
                                  _BalanceBadge(
                                    prefix: 'Closing: ',
                                    amount: stmt.closingBalance,
                                    type: stmt.closingType,
                                    bold: true,
                                  ),
                                ],
                              ),
                            ),
                          ),
                          const SizedBox(height: 16),
                          if (stmt.transactions.isEmpty)
                            const _EmptyReportCard(
                                message:
                                    'No posted transactions in this date range.')
                          else
                            Card(
                              clipBehavior: Clip.antiAlias,
                              child: Column(
                                crossAxisAlignment: CrossAxisAlignment.stretch,
                                children: [
                                  VirtualizedDataTable(
                                    maxHeight: 520,
                                    onRowDoubleTap: (i) {
                                      final t = stmt.transactions[i];
                                      openDocumentDrillDown(
                                        context,
                                        ref,
                                        journalId: t.journalId,
                                        sourceInvoiceId: t.sourceInvoiceId,
                                        isAutoGenerated: t.isAutoGenerated,
                                        onAfterEdit: () => ref.invalidate(
                                          accountLedgerProvider((
                                            accountId: accountId,
                                            from: fromDate,
                                            to: toDate,
                                          )),
                                        ),
                                      );
                                    },
                                    columns: const [
                                      VirtualizedColumn(
                                          label: Text('Date'), width: 105),
                                      VirtualizedColumn(
                                          label: Text('Voucher No'),
                                          width: 135),
                                      VirtualizedColumn(
                                          label: Text('Type'), width: 95),
                                      VirtualizedColumn(
                                          label: Text('Particulars'),
                                          minWidth: 160,
                                          flex: 2),
                                      VirtualizedColumn(
                                          label: Text('Narration'),
                                          minWidth: 160,
                                          flex: 2),
                                      VirtualizedColumn(
                                          label: Text('Debit'),
                                          width: 120,
                                          numeric: true),
                                      VirtualizedColumn(
                                          label: Text('Credit'),
                                          width: 120,
                                          numeric: true),
                                      VirtualizedColumn(
                                          label: Text('Running Balance'),
                                          width: 155,
                                          numeric: true),
                                    ],
                                    itemCount: stmt.transactions.length,
                                    rowBuilder: (context, i) {
                                      final t = stmt.transactions[i];
                                      void openRow() => openDocumentDrillDown(
                                            context,
                                            ref,
                                            journalId: t.journalId,
                                            sourceInvoiceId: t.sourceInvoiceId,
                                            isAutoGenerated: t.isAutoGenerated,
                                            onAfterEdit: () => ref.invalidate(
                                              accountLedgerProvider((
                                                accountId: accountId,
                                                from: fromDate,
                                                to: toDate,
                                              )),
                                            ),
                                          );
                                      return [
                                        Text(SmartDateParser.formatDdMmYyyy(
                                            t.date)),
                                        InkWell(
                                          onTap: openRow,
                                          child: Row(
                                            mainAxisSize: MainAxisSize.min,
                                            children: [
                                              Flexible(
                                                child: Text(
                                                  t.voucherNo,
                                                  overflow:
                                                      TextOverflow.ellipsis,
                                                  style: const TextStyle(
                                                    fontWeight: FontWeight.w600,
                                                    color: AppTheme.primaryBlue,
                                                    decoration: TextDecoration
                                                        .underline,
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
                                        Text(t.voucherType),
                                        Text(t.particulars),
                                        Text(t.narration.isEmpty
                                            ? '—'
                                            : t.narration),
                                        Text(t.debit > 0
                                            ? formatInr(t.debit)
                                            : '—'),
                                        Text(t.credit > 0
                                            ? formatInr(t.credit)
                                            : '—'),
                                        _BalanceBadge(
                                          amount: t.runningBalance,
                                          type: t.runningType,
                                          bold: true,
                                        ),
                                      ];
                                    },
                                  ),
                                  ReportGrandTotalBar(
                                    title:
                                        'Grand Total (${stmt.transactions.length} Entries)',
                                    metrics: [
                                      ReportTotalMetric(
                                        label: 'Debit',
                                        value: formatInr(stmt.transactions
                                            .fold<double>(
                                                0, (s, t) => s + t.debit)),
                                      ),
                                      ReportTotalMetric(
                                        label: 'Credit',
                                        value: formatInr(stmt.transactions
                                            .fold<double>(
                                                0, (s, t) => s + t.credit)),
                                      ),
                                      ReportTotalMetric(
                                        label: 'Closing',
                                        value:
                                            '${formatInr(stmt.closingBalance)} ${stmt.closingType}',
                                        emphasized: true,
                                      ),
                                    ],
                                  ),
                                ],
                              ),
                            ),
                        ],
                      ),
                    );
                  },
                  loading: () =>
                      const Center(child: CircularProgressIndicator()),
                  error: (err, _) =>
                      Center(child: Text('Failed to load ledger: $err')),
                ),
              ),
            ],
          ),
        ),
      ),
    );
  }
}

class _BalanceBadge extends StatelessWidget {
  const _BalanceBadge({
    required this.amount,
    required this.type,
    this.prefix = '',
    this.bold = false,
  });

  final double amount;
  final String type;
  final String prefix;
  final bool bold;

  @override
  Widget build(BuildContext context) {
    final isDb = type.toUpperCase() == 'DB';
    final color = isDb ? AppTheme.primaryBlue : AppTheme.statusWarning;
    return Row(
      mainAxisSize: MainAxisSize.min,
      children: [
        Text(
          '$prefix₹${amount.toStringAsFixed(2)} ',
          style: TextStyle(
            fontWeight: bold ? FontWeight.w700 : FontWeight.w500,
          ),
        ),
        Container(
          padding: const EdgeInsets.symmetric(horizontal: 6, vertical: 2),
          decoration: BoxDecoration(
            color: color.withAlpha(20),
            borderRadius: BorderRadius.circular(4),
          ),
          child: Text(
            type.toUpperCase(),
            style: TextStyle(
              fontSize: 11,
              fontWeight: FontWeight.w700,
              color: color,
            ),
          ),
        ),
      ],
    );
  }
}

class _BalanceSheetSideCard extends StatelessWidget {
  const _BalanceSheetSideCard({
    required this.title,
    required this.groups,
    required this.grandTotal,
    required this.onTapAccount,
    this.extraLabel,
    this.extraAmount,
  });

  final String title;
  final List<BalanceSheetGroupStatementDto> groups;
  final double grandTotal;
  final ValueChanged<int> onTapAccount;
  final String? extraLabel;
  final double? extraAmount;

  @override
  Widget build(BuildContext context) {
    return Card(
      child: Padding(
        padding: const EdgeInsets.all(AppTheme.cardPadding),
        child: Column(
          crossAxisAlignment: CrossAxisAlignment.start,
          children: [
            Text(title, style: Theme.of(context).textTheme.titleMedium),
            const Divider(height: 20),
            ...groups.map((g) => Column(
                  crossAxisAlignment: CrossAxisAlignment.start,
                  children: [
                    Row(
                      mainAxisAlignment: MainAxisAlignment.spaceBetween,
                      children: [
                        Text(g.groupName,
                            style: const TextStyle(
                                fontWeight: FontWeight.w700,
                                color: AppTheme.textSecondary)),
                        Text('₹${g.total.toStringAsFixed(2)}',
                            style:
                                const TextStyle(fontWeight: FontWeight.w700)),
                      ],
                    ),
                    const SizedBox(height: 4),
                    ...g.accounts.map((a) => InkWell(
                          onTap: () => onTapAccount(a.accountId),
                          child: Padding(
                            padding: const EdgeInsets.symmetric(
                                horizontal: 10, vertical: 4),
                            child: Row(
                              mainAxisAlignment: MainAxisAlignment.spaceBetween,
                              children: [
                                Expanded(child: Text(a.accountName)),
                                Text('₹${a.amount.toStringAsFixed(2)}'),
                              ],
                            ),
                          ),
                        )),
                    const SizedBox(height: 10),
                  ],
                )),
            if (extraLabel != null && extraAmount != null) ...[
              Row(
                mainAxisAlignment: MainAxisAlignment.spaceBetween,
                children: [
                  Text(extraLabel!,
                      style: const TextStyle(fontWeight: FontWeight.w600)),
                  Text('₹${extraAmount!.toStringAsFixed(2)}',
                      style: const TextStyle(fontWeight: FontWeight.w600)),
                ],
              ),
              const SizedBox(height: 8),
            ],
            const Divider(height: 16),
            Container(
              padding: const EdgeInsets.symmetric(horizontal: 10, vertical: 8),
              decoration: BoxDecoration(
                color: Theme.of(context).brightness == Brightness.dark
                    ? const Color(0xFF1E293B)
                    : const Color(0xFFEFF4FF),
                borderRadius: BorderRadius.circular(6),
              ),
              child: Row(
                mainAxisAlignment: MainAxisAlignment.spaceBetween,
                children: [
                  Text(
                    'Total $title',
                    style: const TextStyle(
                      fontWeight: FontWeight.w800,
                      fontSize: 13.5,
                    ),
                  ),
                  Text(
                    formatInr(grandTotal),
                    style: const TextStyle(
                      fontWeight: FontWeight.w800,
                      fontSize: 14,
                      color: AppTheme.primaryBlue,
                    ),
                  ),
                ],
              ),
            ),
          ],
        ),
      ),
    );
  }
}

class ScheduleIIIBalanceSheetView extends StatelessWidget {
  const ScheduleIIIBalanceSheetView({
    super.key,
    required this.report,
    required this.onTapAccount,
  });

  final ScheduleIIIBalanceSheetDto report;
  final ValueChanged<int> onTapAccount;

  @override
  Widget build(BuildContext context) {
    final balanced =
        (report.totalEquityAndLiabilities - report.totalAssets).abs() <= 0.01;
    return Card(
      child: Padding(
        padding: const EdgeInsets.all(AppTheme.cardPadding),
        child: Column(
          crossAxisAlignment: CrossAxisAlignment.start,
          children: [
            Wrap(
              spacing: 12,
              runSpacing: 8,
              alignment: WrapAlignment.spaceBetween,
              crossAxisAlignment: WrapCrossAlignment.center,
              children: [
                Text(
                  'Balance Sheet (MCA Schedule III Vertical Format)',
                  style: Theme.of(context).textTheme.titleMedium?.copyWith(
                        fontWeight: FontWeight.w700,
                      ),
                ),
                _SummaryChip(
                  label: 'Reconciliation',
                  value: balanced ? 'Balanced' : 'Difference',
                  color:
                      balanced ? AppTheme.statusSuccess : AppTheme.statusError,
                ),
              ],
            ),
            const Divider(height: 24),
            _buildMajorPart(
              context,
              title: 'I. EQUITY AND LIABILITIES',
              sections: report.equityAndLiabilities,
              grandLabel: 'Total Equity & Liabilities',
              grandTotal: report.totalEquityAndLiabilities,
            ),
            const SizedBox(height: 20),
            _buildMajorPart(
              context,
              title: 'II. ASSETS',
              sections: report.assets,
              grandLabel: 'Total Assets',
              grandTotal: report.totalAssets,
            ),
          ],
        ),
      ),
    );
  }

  Widget _buildMajorPart(
    BuildContext context, {
    required String title,
    required List<ScheduleIIISectionGroupDto> sections,
    required String grandLabel,
    required double grandTotal,
  }) {
    return Column(
      crossAxisAlignment: CrossAxisAlignment.start,
      children: [
        Container(
          width: double.infinity,
          padding: const EdgeInsets.symmetric(horizontal: 12, vertical: 8),
          decoration: BoxDecoration(
            color: AppTheme.primaryBlue.withAlpha(18),
            borderRadius: BorderRadius.circular(6),
          ),
          child: Text(
            title,
            style: const TextStyle(
              fontWeight: FontWeight.w800,
              color: AppTheme.primaryBlue,
              fontSize: 13.5,
            ),
          ),
        ),
        const SizedBox(height: 10),
        for (final sec in sections) ...[
          Row(
            mainAxisAlignment: MainAxisAlignment.spaceBetween,
            children: [
              Text(
                sec.heading,
                style: const TextStyle(
                  fontWeight: FontWeight.w700,
                  color: AppTheme.textSecondary,
                ),
              ),
              Text(
                '₹${sec.subTotal.toStringAsFixed(2)}',
                style: const TextStyle(fontWeight: FontWeight.w700),
              ),
            ],
          ),
          const SizedBox(height: 4),
          for (final item in sec.items) ...[
            Padding(
              padding: const EdgeInsets.only(left: 14, top: 4, bottom: 2),
              child: Row(
                children: [
                  Expanded(
                    child: Text(
                      'Note ${item.noteNo}  •  ${item.lineName}',
                      style: const TextStyle(fontWeight: FontWeight.w600),
                    ),
                  ),
                  Text(
                    '₹${item.amount.toStringAsFixed(2)}',
                    style: const TextStyle(fontWeight: FontWeight.w600),
                  ),
                ],
              ),
            ),
            for (final acc in item.accounts)
              InkWell(
                onTap: () => onTapAccount(acc.accountId),
                child: Padding(
                  padding: const EdgeInsets.only(
                      left: 32, right: 4, top: 2, bottom: 2),
                  child: Row(
                    children: [
                      Expanded(
                        child: Text(
                          acc.accountName,
                          style: const TextStyle(
                            fontSize: 12.5,
                            color: AppTheme.textSecondary,
                          ),
                        ),
                      ),
                      Text(
                        '₹${acc.amount.toStringAsFixed(2)}',
                        style: const TextStyle(
                          fontSize: 12.5,
                          color: AppTheme.textSecondary,
                        ),
                      ),
                    ],
                  ),
                ),
              ),
          ],
          const SizedBox(height: 10),
        ],
        const Divider(height: 14),
        Container(
          padding: const EdgeInsets.symmetric(horizontal: 10, vertical: 8),
          decoration: BoxDecoration(
            color: Theme.of(context).brightness == Brightness.dark
                ? const Color(0xFF1E293B)
                : const Color(0xFFEFF4FF),
            borderRadius: BorderRadius.circular(6),
          ),
          child: Row(
            mainAxisAlignment: MainAxisAlignment.spaceBetween,
            children: [
              Text(
                grandLabel,
                style:
                    const TextStyle(fontWeight: FontWeight.w800, fontSize: 14),
              ),
              Text(
                formatInr(grandTotal),
                style: const TextStyle(
                  fontWeight: FontWeight.w800,
                  fontSize: 14,
                  color: AppTheme.primaryBlue,
                ),
              ),
            ],
          ),
        ),
      ],
    );
  }
}

class _PnlSideCard extends StatelessWidget {
  const _PnlSideCard({
    required this.title,
    required this.sections,
    required this.onTapAccount,
  });

  final String title;
  final List<(String, List<StatementLineDto>)> sections;
  final ValueChanged<int> onTapAccount;

  @override
  Widget build(BuildContext context) {
    final total = sections.fold<double>(
      0,
      (sum, s) => sum + s.$2.fold<double>(0, (s2, l) => s2 + l.amount),
    );

    return Card(
      child: Padding(
        padding: const EdgeInsets.all(AppTheme.cardPadding),
        child: Column(
          crossAxisAlignment: CrossAxisAlignment.start,
          children: [
            Text(title, style: Theme.of(context).textTheme.titleMedium),
            const Divider(height: 20),
            ...sections.map((sec) {
              final secTotal =
                  sec.$2.fold<double>(0, (sum, l) => sum + l.amount);
              return Column(
                crossAxisAlignment: CrossAxisAlignment.start,
                children: [
                  Row(
                    mainAxisAlignment: MainAxisAlignment.spaceBetween,
                    children: [
                      Text(sec.$1,
                          style: const TextStyle(
                              fontWeight: FontWeight.w700,
                              color: AppTheme.textSecondary)),
                      Text('₹${secTotal.toStringAsFixed(2)}',
                          style: const TextStyle(fontWeight: FontWeight.w700)),
                    ],
                  ),
                  const SizedBox(height: 4),
                  ...sec.$2.map((a) => InkWell(
                        onTap: () => onTapAccount(a.accountId),
                        child: Padding(
                          padding: const EdgeInsets.symmetric(
                              horizontal: 10, vertical: 4),
                          child: Row(
                            mainAxisAlignment: MainAxisAlignment.spaceBetween,
                            children: [
                              Expanded(child: Text(a.accountName)),
                              Text('₹${a.amount.toStringAsFixed(2)}'),
                            ],
                          ),
                        ),
                      )),
                  const SizedBox(height: 10),
                ],
              );
            }),
            const Divider(height: 16),
            Container(
              padding: const EdgeInsets.symmetric(horizontal: 10, vertical: 8),
              decoration: BoxDecoration(
                color: Theme.of(context).brightness == Brightness.dark
                    ? const Color(0xFF1E293B)
                    : const Color(0xFFEFF4FF),
                borderRadius: BorderRadius.circular(6),
              ),
              child: Row(
                mainAxisAlignment: MainAxisAlignment.spaceBetween,
                children: [
                  Text(
                    'Total $title',
                    style: const TextStyle(
                      fontWeight: FontWeight.w800,
                      fontSize: 13.5,
                    ),
                  ),
                  Text(
                    formatInr(total),
                    style: const TextStyle(
                      fontWeight: FontWeight.w800,
                      fontSize: 14,
                      color: AppTheme.primaryBlue,
                    ),
                  ),
                ],
              ),
            ),
          ],
        ),
      ),
    );
  }
}

class _SummaryChip extends StatelessWidget {
  const _SummaryChip({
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
      padding: const EdgeInsets.symmetric(horizontal: 12, vertical: 8),
      decoration: BoxDecoration(
        color: color.withAlpha(18),
        borderRadius: BorderRadius.circular(8),
        border: Border.all(color: color.withAlpha(70)),
      ),
      child: Row(
        mainAxisSize: MainAxisSize.min,
        children: [
          Text('$label: ',
              style: const TextStyle(
                  fontSize: 12, color: AppTheme.textSecondary)),
          Text(value,
              style: TextStyle(
                  fontSize: 13, fontWeight: FontWeight.w700, color: color)),
        ],
      ),
    );
  }
}

class _GstCard extends StatelessWidget {
  const _GstCard({required this.title, required this.rows});

  final String title;
  final List<(String, String)> rows;

  @override
  Widget build(BuildContext context) {
    return Card(
      child: Padding(
        padding: const EdgeInsets.all(AppTheme.cardPadding),
        child: Column(
          crossAxisAlignment: CrossAxisAlignment.start,
          children: [
            Text(title, style: Theme.of(context).textTheme.titleMedium),
            const Divider(height: 20),
            ...rows.map((r) => Padding(
                  padding: const EdgeInsets.symmetric(vertical: 4),
                  child: Row(
                    mainAxisAlignment: MainAxisAlignment.spaceBetween,
                    children: [
                      Expanded(
                        child: Text(r.$1,
                            style:
                                const TextStyle(color: AppTheme.textSecondary)),
                      ),
                      const SizedBox(width: 8),
                      Text(r.$2,
                          style: const TextStyle(fontWeight: FontWeight.w600)),
                    ],
                  ),
                )),
          ],
        ),
      ),
    );
  }
}

class _Gstr2bKpiCard extends StatelessWidget {
  const _Gstr2bKpiCard({
    required this.label,
    required this.count,
    required this.color,
  });

  final String label;
  final int count;
  final Color color;

  @override
  Widget build(BuildContext context) {
    return Container(
      constraints: const BoxConstraints(minWidth: 165),
      padding: const EdgeInsets.symmetric(horizontal: 14, vertical: 10),
      decoration: BoxDecoration(
        color: color.withAlpha(18),
        borderRadius: BorderRadius.circular(8),
        border: Border.all(color: color.withAlpha(90)),
      ),
      child: Column(
        crossAxisAlignment: CrossAxisAlignment.start,
        children: [
          Text(
            label,
            style: TextStyle(
              fontSize: 12,
              fontWeight: FontWeight.w600,
              color: color,
            ),
          ),
          const SizedBox(height: 4),
          Text(
            '$count',
            style: TextStyle(
              fontSize: 20,
              fontWeight: FontWeight.w800,
              color: color,
            ),
          ),
        ],
      ),
    );
  }
}

class _EmptyReportCard extends StatelessWidget {
  const _EmptyReportCard({required this.message});
  final String message;

  @override
  Widget build(BuildContext context) {
    return Card(
      child: Padding(
        padding: const EdgeInsets.all(40),
        child: Center(
          child: Text(message, style: Theme.of(context).textTheme.titleMedium),
        ),
      ),
    );
  }
}

class _LoadingReportCard extends StatelessWidget {
  const _LoadingReportCard();

  @override
  Widget build(BuildContext context) {
    return const Card(
      child: Padding(
        padding: EdgeInsets.all(32),
        child: Center(child: CircularProgressIndicator(strokeWidth: 2)),
      ),
    );
  }
}

class _ErrorReportCard extends StatelessWidget {
  const _ErrorReportCard({required this.message, required this.onRetry});
  final String message;
  final VoidCallback onRetry;

  @override
  Widget build(BuildContext context) {
    return Card(
      child: Padding(
        padding: const EdgeInsets.all(20),
        child: Row(
          children: [
            const Icon(Icons.error_outline, color: AppTheme.statusError),
            const SizedBox(width: 12),
            Expanded(child: Text(message)),
            TextButton(onPressed: onRetry, child: const Text('Retry')),
          ],
        ),
      ),
    );
  }
}
