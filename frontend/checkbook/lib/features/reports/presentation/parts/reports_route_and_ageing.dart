part of '../reports_screen.dart';

class _RouteSheetPanel extends ConsumerStatefulWidget {
  const _RouteSheetPanel({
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
  ConsumerState<_RouteSheetPanel> createState() => _RouteSheetPanelState();
}

class _RouteSheetPanelState extends ConsumerState<_RouteSheetPanel> {
  String? _selectedArea;
  int _viewMode = 0; // 0 = Van Loading / Dispatch, 1 = Route Collection
  bool _loading = false;
  String? _error;
  RouteSheetDto? _sheet;

  @override
  void initState() {
    super.initState();
    WidgetsBinding.instance.addPostFrameCallback((_) => _load());
  }

  Future<void> _load() async {
    final companyId =
        ref.read(authNotifierProvider).activeContext?.company.id ?? 1;
    setState(() {
      _loading = true;
      _error = null;
    });
    try {
      final res = await ref.read(reportRepositoryProvider).getRouteSheet(
            companyId,
            area: _selectedArea,
            fromDate: widget.fromDate,
            toDate: widget.toDate,
          );
      if (!mounted) return;
      setState(() {
        _sheet = res;
        _loading = false;
      });
    } catch (e) {
      if (!mounted) return;
      setState(() {
        _error = toApiException(e, fallback: 'Failed to load route sheet.').message;
        _loading = false;
      });
    }
  }

  @override
  Widget build(BuildContext context) {
    final areas = _sheet?.availableAreas ?? const <String>[];
    final selectedArea =
        (_selectedArea != null && areas.contains(_selectedArea))
            ? _selectedArea
            : null;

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
                SizedBox(
                  width: 230,
                  child: DropdownButtonFormField<String?>(
                    isExpanded: true,
                    initialValue: selectedArea,
                    decoration: const InputDecoration(
                      labelText: 'Area / Route Filter',
                      isDense: true,
                    ),
                    items: [
                      const DropdownMenuItem<String?>(
                          value: null, child: Text('All Areas / Routes')),
                      ...areas.map((a) => DropdownMenuItem<String?>(
                            value: a,
                            child: Text(a, overflow: TextOverflow.ellipsis),
                          )),
                    ],
                    onChanged: (v) {
                      setState(() => _selectedArea = v);
                      _load();
                    },
                  ),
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
                ElevatedButton.icon(
                  onPressed: _loading ? null : _load,
                  icon: const Icon(Icons.refresh, size: 16),
                  label: const Text('Load Sheet'),
                ),
                OutlinedButton.icon(
                  onPressed: _sheet == null
                      ? null
                      : () async {
                          final companyName = ref
                                  .read(authNotifierProvider)
                                  .activeContext
                                  ?.company
                                  .companyName ??
                              'CheckBook ERP';
                          await Printing.layoutPdf(
                            onLayout: (_) => buildRouteSheetPdf(
                              companyName: companyName,
                              areaLabel: selectedArea ?? 'All Areas',
                              fromDate: widget.fromDate,
                              toDate: widget.toDate,
                              sheet: _sheet!,
                            ),
                          );
                        },
                  icon: const Icon(Icons.print_outlined, size: 16),
                  label: const Text('Print Route Sheet PDF'),
                ),
              ],
            ),
          ),
        ),
        const SizedBox(height: 14),
        SegmentedButton<int>(
          segments: const [
            ButtonSegment(
                value: 0, label: Text('Van Loading / Dispatch Sheet')),
            ButtonSegment(
                value: 1, label: Text('Route Collection / Recovery Sheet')),
          ],
          selected: {_viewMode},
          onSelectionChanged: (v) => setState(() => _viewMode = v.first),
        ),
        const SizedBox(height: 14),
        if (_loading)
          const _LoadingReportCard()
        else if (_error != null)
          _ErrorReportCard(message: _error!, onRetry: _load)
        else if (_sheet == null)
          const _EmptyReportCard(message: 'No route sheet data.')
        else if (_viewMode == 0)
          _buildLoadingTable(_sheet!.loadingItems)
        else
          _buildCollectionTable(_sheet!.collectionRows),
      ],
    );
  }

  Widget _buildLoadingTable(List<RouteLoadingItemDto> items) {
    if (items.isEmpty) {
      return const _EmptyReportCard(
          message: 'No sales dispatch items for this area & period.');
    }
    return Card(
      child: SingleChildScrollView(
        scrollDirection: Axis.horizontal,
        child: DataTable(
          headingRowColor: WidgetStateProperty.all(
            Theme.of(context).brightness == Brightness.dark
                ? const Color(0xFF1E293B)
                : AppTheme.bgPage,
          ),
          columns: const [
            DataColumn(label: Text('Product')),
            DataColumn(label: Text('Unit')),
            DataColumn(label: Text('Total Boxes'), numeric: true),
            DataColumn(label: Text('Loose PCS'), numeric: true),
            DataColumn(label: Text('Total Qty'), numeric: true),
            DataColumn(label: Text('Free Qty'), numeric: true),
          ],
          rows: items
              .map((i) => DataRow(cells: [
                    DataCell(Text(i.productName,
                        style: const TextStyle(fontWeight: FontWeight.w600))),
                    DataCell(Text(i.unit)),
                    DataCell(Text('${i.totalBoxes}',
                        style: const TextStyle(fontWeight: FontWeight.w700))),
                    DataCell(Text(i.remainingPcs.toStringAsFixed(0))),
                    DataCell(Text(i.totalQty.toStringAsFixed(2))),
                    DataCell(Text(i.totalFreeQty.toStringAsFixed(2))),
                  ]))
              .toList(),
        ),
      ),
    );
  }

  Widget _buildCollectionTable(List<RouteCollectionRowDto> rows) {
    if (rows.isEmpty) {
      return const _EmptyReportCard(
          message: 'No party balances or sales for this area.');
    }
    return Card(
      child: SingleChildScrollView(
        scrollDirection: Axis.horizontal,
        child: DataTable(
          headingRowColor: WidgetStateProperty.all(
            Theme.of(context).brightness == Brightness.dark
                ? const Color(0xFF1E293B)
                : AppTheme.bgPage,
          ),
          columns: const [
            DataColumn(label: Text('Party Name')),
            DataColumn(label: Text('Area / City')),
            DataColumn(label: Text('Mobile')),
            DataColumn(label: Text('Prev Bal'), numeric: true),
            DataColumn(label: Text('Period Bill'), numeric: true),
            DataColumn(label: Text('Total Receivable'), numeric: true),
            DataColumn(label: Text('Remind')),
          ],
          rows: rows.map((r) {
            final areaCity = [
              if (r.area.isNotEmpty) r.area,
              if (r.city != null && r.city!.isNotEmpty) r.city!,
            ].join(', ');
            return DataRow(cells: [
              DataCell(Text(r.partyName,
                  style: const TextStyle(fontWeight: FontWeight.w600))),
              DataCell(Text(areaCity.isEmpty ? '—' : areaCity)),
              DataCell(Text(r.mobileNo.isEmpty ? '—' : r.mobileNo)),
              DataCell(Text('₹${r.previousBalance.toStringAsFixed(2)}')),
              DataCell(Text('₹${r.periodSales.toStringAsFixed(2)}')),
              DataCell(Text(
                '₹${r.totalReceivable.toStringAsFixed(2)}',
                style: const TextStyle(
                    fontWeight: FontWeight.w700, color: AppTheme.statusError),
              )),
              DataCell(
                Tooltip(
                  message: 'Send WhatsApp Reminder',
                  child: IconButton(
                    icon: const Icon(Icons.share_outlined,
                        size: 18, color: AppTheme.statusSuccess),
                    onPressed: () {
                      final comp =
                          ref.read(companyMasterControllerProvider).company;
                      final companyName = comp?.companyName ??
                          ref
                              .read(authNotifierProvider)
                              .activeContext
                              ?.company
                              .companyName ??
                          'CheckBook ERP';
                      final msg = buildPaymentReminderWhatsAppMessage(
                        companyName: companyName,
                        partyName: r.partyName,
                        outstandingAmount: r.totalReceivable,
                        companyUpiId: comp?.upiId,
                      );
                      launchWhatsAppShare(
                        context,
                        phone: r.mobileNo,
                        message: msg,
                      );
                    },
                  ),
                ),
              ),
            ]);
          }).toList(),
        ),
      ),
    );
  }
}

class _OutstandingAgeingPanel extends ConsumerStatefulWidget {
  const _OutstandingAgeingPanel();

  @override
  ConsumerState<_OutstandingAgeingPanel> createState() =>
      _OutstandingAgeingPanelState();
}

class _OutstandingAgeingPanelState
    extends ConsumerState<_OutstandingAgeingPanel> {
  String _partyType = 'Customer';
  String? _selectedArea;
  DateTime _asOfDate = DateTime.now();
  final KeyboardListNavigationController _ageingNav =
      KeyboardListNavigationController();

  @override
  void dispose() {
    _ageingNav.dispose();
    super.dispose();
  }

  OutstandingAgeingFilter get _filter => (
        type: _partyType,
        asOfDate: _asOfDate,
        area: _selectedArea,
      );

  Color _bucketColor(String bucket) {
    switch (bucket) {
      case '0-30':
        return AppTheme.statusSuccess;
      case '31-60':
        return AppTheme.statusWarning;
      case '61-90':
        return Colors.deepOrange;
      default:
        return AppTheme.statusError;
    }
  }

  @override
  Widget build(BuildContext context) {
    final asyncReport = ref.watch(outstandingAgeingProvider(_filter));

    return asyncReport.when(
      loading: () => const _LoadingReportCard(),
      error: (err, _) => _ErrorReportCard(
        message: 'Ageing load failed: $err',
        onRetry: () => ref.invalidate(outstandingAgeingProvider(_filter)),
      ),
      data: (report) {
        final areas = report.availableAreas;
        final validArea =
            (_selectedArea != null && areas.contains(_selectedArea))
                ? _selectedArea
                : null;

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
                    SegmentedButton<String>(
                      segments: const [
                        ButtonSegment(
                          value: 'Customer',
                          label: Text('Customers'),
                        ),
                        ButtonSegment(
                          value: 'Supplier',
                          label: Text('Suppliers'),
                        ),
                      ],
                      selected: {_partyType},
                      onSelectionChanged: (v) =>
                          setState(() => _partyType = v.first),
                    ),
                    SizedBox(
                      width: 220,
                      child: DropdownButtonFormField<String?>(
                        isExpanded: true,
                        initialValue: validArea,
                        decoration: const InputDecoration(
                          labelText: 'Area / Route',
                          isDense: true,
                        ),
                        items: [
                          const DropdownMenuItem<String?>(
                            value: null,
                            child: Text('All Areas'),
                          ),
                          ...areas.map(
                            (a) => DropdownMenuItem<String?>(
                              value: a,
                              child: Text(a, overflow: TextOverflow.ellipsis),
                            ),
                          ),
                        ],
                        onChanged: (v) => setState(() => _selectedArea = v),
                      ),
                    ),
                    SizedBox(
                      width: 155,
                      child: SmartDateField(
                        label: 'As Of Date',
                        value: _asOfDate,
                        firstDate: DateTime(2020),
                        lastDate: DateTime(2035),
                        onChanged: (d) {
                          if (d != null) setState(() => _asOfDate = d);
                        },
                      ),
                    ),
                    ShortcutTooltip(
                      label: 'Refresh Ageing Report',
                      keysDisplay: '',
                      child: IconButton(
                        onPressed: () =>
                            ref.invalidate(outstandingAgeingProvider(_filter)),
                        icon: const Icon(Icons.refresh),
                      ),
                    ),
                    ShortcutTooltip(
                      label: 'Print Bill-by-Bill Ageing PDF',
                      keysDisplay: '',
                      child: ElevatedButton.icon(
                        onPressed: () async {
                          final companyName = ref
                                  .read(authNotifierProvider)
                                  .activeContext
                                  ?.company
                                  .companyName ??
                              'CheckBook ERP';
                          await Printing.layoutPdf(
                            onLayout: (_) => buildAgeingPdf(
                              companyName: companyName,
                              report: report,
                              areaLabel: validArea,
                            ),
                          );
                        },
                        icon: const Icon(Icons.print_outlined, size: 16),
                        label: const Text('Print Ageing PDF'),
                      ),
                    ),
                  ],
                ),
              ),
            ),
            const SizedBox(height: 14),
            LayoutBuilder(
              builder: (context, constraints) {
                final cards = [
                  _AgeingKpiCard(
                    title: '0–30 Days',
                    amount: report.total0To30,
                    color: AppTheme.statusSuccess,
                  ),
                  _AgeingKpiCard(
                    title: '31–60 Days',
                    amount: report.total31To60,
                    color: AppTheme.statusWarning,
                  ),
                  _AgeingKpiCard(
                    title: '61–90 Days',
                    amount: report.total61To90,
                    color: Colors.deepOrange,
                  ),
                  _AgeingKpiCard(
                    title: '90+ Days Overdue',
                    amount: report.total90Plus,
                    color: AppTheme.statusError,
                  ),
                ];
                if (constraints.maxWidth >= 820) {
                  return Row(
                    children: [
                      for (var i = 0; i < cards.length; i++) ...[
                        Expanded(child: cards[i]),
                        if (i < cards.length - 1) const SizedBox(width: 12),
                      ],
                    ],
                  );
                }
                return Wrap(
                  spacing: 12,
                  runSpacing: 12,
                  children: cards
                      .map((c) => SizedBox(width: 220, child: c))
                      .toList(),
                );
              },
            ),
            const SizedBox(height: 14),
            if (report.parties.isEmpty)
              const _EmptyReportCard(
                message: 'No outstanding bills found for this filter.',
              )
            else
              Column(
                children: report.parties.map((party) {
                  final subtitleParts = [
                    if (party.area.isNotEmpty) party.area,
                    if (party.mobileNo.isNotEmpty) party.mobileNo,
                    '${party.bills.length} bill(s)',
                    'Max age: ${party.oldestBillDays}d',
                  ];
                  return Card(
                    margin: const EdgeInsets.only(bottom: 10),
                    child: ExpansionTile(
                      tilePadding: const EdgeInsets.symmetric(
                          horizontal: 16, vertical: 4),
                      title: Row(
                        children: [
                          Expanded(
                            child: Column(
                              crossAxisAlignment: CrossAxisAlignment.start,
                              children: [
                                Text(
                                  party.partyName,
                                  style: const TextStyle(
                                      fontWeight: FontWeight.w700),
                                ),
                                const SizedBox(height: 2),
                                Text(
                                  subtitleParts.join(' • '),
                                  style: const TextStyle(
                                    fontSize: 12,
                                    color: AppTheme.textSecondary,
                                  ),
                                ),
                              ],
                            ),
                          ),
                          Wrap(
                            spacing: 14,
                            crossAxisAlignment: WrapCrossAlignment.center,
                            children: [
                              _BucketChip('0-30', party.bucket0To30,
                                  AppTheme.statusSuccess),
                              _BucketChip('31-60', party.bucket31To60,
                                  AppTheme.statusWarning),
                              _BucketChip('61-90', party.bucket61To90,
                                  Colors.deepOrange),
                              _BucketChip('90+', party.bucket90Plus,
                                  AppTheme.statusError),
                              Text(
                                '₹${party.totalOutstanding.toStringAsFixed(2)}',
                                style: TextStyle(
                                  fontWeight: FontWeight.w800,
                                  fontSize: 14,
                                  color: Theme.of(context).colorScheme.onSurface,
                                ),
                              ),
                            ],
                          ),
                          const SizedBox(width: 8),
                          ShortcutTooltip(
                            label: 'Send WhatsApp Reminder',
                            keysDisplay: '',
                            child: IconButton(
                              icon: const Icon(
                                Icons.share_outlined,
                                size: 18,
                                color: AppTheme.statusSuccess,
                              ),
                              onPressed: () {
                                final comp = ref
                                    .read(companyMasterControllerProvider)
                                    .company;
                                final companyName = comp?.companyName ??
                                    ref
                                        .read(authNotifierProvider)
                                        .activeContext
                                        ?.company
                                        .companyName ??
                                    'CheckBook ERP';
                                final msg =
                                    buildPaymentReminderWhatsAppMessage(
                                  companyName: companyName,
                                  partyName: party.partyName,
                                  outstandingAmount: party.totalOutstanding,
                                  companyUpiId: comp?.upiId,
                                );
                                launchWhatsAppShare(
                                  context,
                                  phone: party.mobileNo,
                                  message: msg,
                                );
                              },
                            ),
                          ),
                        ],
                      ),
                      children: [
                        const Divider(height: 1),
                        SingleChildScrollView(
                          scrollDirection: Axis.horizontal,
                          child: DataTable(
                            showCheckboxColumn: false,
                            headingRowColor:
                                WidgetStateProperty.all(AppTheme.bgPage),
                            dataRowColor: keyboardDataRowColor(),
                            columns: const [
                              DataColumn(label: Text('Invoice No')),
                              DataColumn(label: Text('Date')),
                              DataColumn(label: Text('Age (Days)'), numeric: true),
                              DataColumn(label: Text('Bucket')),
                              DataColumn(label: Text('Bill Total'), numeric: true),
                              DataColumn(label: Text('Allocated'), numeric: true),
                              DataColumn(label: Text('Balance'), numeric: true),
                            ],
                            rows: List.generate(party.bills.length, (i) {
                              final bill = party.bills[i];
                              final color = _bucketColor(bill.bucket);
                              return DataRow(
                                selected: i ==
                                    _ageingNav.clampedIndex(party.bills.length),
                                onSelectChanged: (_) {
                                  final isDouble = _ageingNav.registerTap(
                                    i,
                                    itemCount: party.bills.length,
                                    scroll: false,
                                  );
                                  setState(() {});
                                  if (isDouble && bill.invoiceId > 0) {
                                    openDocumentDrillDown(
                                      context,
                                      ref,
                                      journalId: 0,
                                      sourceInvoiceId: bill.invoiceId,
                                      onAfterEdit: () => ref.invalidate(
                                        outstandingAgeingProvider(_filter),
                                      ),
                                    );
                                  }
                                },
                                cells: [
                                DataCell(Text(bill.invoiceNo,
                                    style: const TextStyle(
                                        fontWeight: FontWeight.w600))),
                                DataCell(Text(SmartDateParser.formatDdMmYyyy(
                                    bill.invoiceDate))),
                                DataCell(Text('${bill.ageDays}d')),
                                DataCell(Container(
                                  padding: const EdgeInsets.symmetric(
                                      horizontal: 8, vertical: 3),
                                  decoration: BoxDecoration(
                                    color: color.withValues(alpha: 0.12),
                                    borderRadius: BorderRadius.circular(12),
                                  ),
                                  child: Text(
                                    '${bill.bucket} Days',
                                    style: TextStyle(
                                      fontSize: 11,
                                      fontWeight: FontWeight.w700,
                                      color: color,
                                    ),
                                  ),
                                )),
                                DataCell(Text(
                                    '₹${bill.totalAmount.toStringAsFixed(2)}')),
                                DataCell(Text(
                                    '₹${bill.allocatedAmount.toStringAsFixed(2)}')),
                                DataCell(Text(
                                  '₹${bill.outstandingAmount.toStringAsFixed(2)}',
                                  style: TextStyle(
                                    fontWeight: FontWeight.w700,
                                    color: color,
                                  ),
                                )),
                              ]);
                            }),
                          ),
                        ),
                      ],
                    ),
                  );
                }).toList(),
              ),
          ],
        );
      },
    );
  }
}

class _AgeingKpiCard extends StatelessWidget {
  const _AgeingKpiCard({
    required this.title,
    required this.amount,
    required this.color,
  });

  final String title;
  final double amount;
  final Color color;

  @override
  Widget build(BuildContext context) {
    return Container(
      padding: const EdgeInsets.all(14),
      decoration: BoxDecoration(
        color: Theme.of(context).colorScheme.surface,
        borderRadius: BorderRadius.circular(10),
        border: Border.all(color: color.withValues(alpha: 0.35)),
      ),
      child: Column(
        crossAxisAlignment: CrossAxisAlignment.start,
        children: [
          Text(
            title,
            style: TextStyle(
              fontSize: 12,
              fontWeight: FontWeight.w700,
              color: color,
            ),
          ),
          const SizedBox(height: 6),
          Text(
            '₹${amount.toStringAsFixed(2)}',
            style: TextStyle(
              fontSize: 18,
              fontWeight: FontWeight.w800,
              color: color,
            ),
          ),
        ],
      ),
    );
  }
}

class _BucketChip extends StatelessWidget {
  const _BucketChip(this.label, this.amount, this.color);

  final String label;
  final double amount;
  final Color color;

  @override
  Widget build(BuildContext context) {
    return Column(
      crossAxisAlignment: CrossAxisAlignment.end,
      children: [
        Text(
          label,
          style: TextStyle(
              fontSize: 10, fontWeight: FontWeight.w600, color: color),
        ),
        Text(
          '₹${amount.toStringAsFixed(0)}',
          style: TextStyle(
            fontSize: 12,
            fontWeight: amount > 0 ? FontWeight.w700 : FontWeight.w400,
            color: amount > 0 ? color : AppTheme.textSecondary,
          ),
        ),
      ],
    );
  }
}
