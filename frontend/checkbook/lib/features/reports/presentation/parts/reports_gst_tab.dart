part of '../reports_screen.dart';

extension _ReportsGstViews on _ReportsScreenState {
  Future<void> _exportGstFile({required bool isExcel}) async {
    if (_exportingGst) return;
    _updateState(() => _exportingGst = true);
    try {
      final auth = ref.read(authNotifierProvider);
      final companyId =
          auth.activeContext?.company.id ?? auth.user?.companyId ?? 1;
      final repo = ref.read(reportRepositoryProvider);
      final file = isExcel
          ? await repo.exportGstExcel(companyId, _gstYear, _gstMonth)
          : await repo.exportGstr1Json(companyId, _gstYear, _gstMonth);

      final savedUri = await saveExportedFile(
        bytes: file.bytes,
        fileName: file.fileName,
        mimeType: file.mimeType,
        dialogTitle:
            isExcel ? 'Save CA-Ready GST Excel' : 'Save GSTR-1 Portal JSON',
      );
      if (!mounted) return;
      ScaffoldMessenger.of(context).showSnackBar(
        SnackBar(
          content: Text(
            savedUri != null
                ? 'Exported ${file.fileName}'
                : 'Downloaded ${file.fileName}',
          ),
        ),
      );
    } catch (e) {
      if (!mounted) return;
      ScaffoldMessenger.of(context).showSnackBar(
        SnackBar(
          content: Text('GST export failed: $e'),
          backgroundColor: AppTheme.statusError,
        ),
      );
    } finally {
      if (mounted) _updateState(() => _exportingGst = false);
    }
  }

  Future<void> _exportAnnualComplianceFile({required bool isGstr9}) async {
    if (_exportingGst) return;
    _updateState(() => _exportingGst = true);
    try {
      final auth = ref.read(authNotifierProvider);
      final companyId =
          auth.activeContext?.company.id ?? auth.user?.companyId ?? 1;
      final repo = ref.read(reportRepositoryProvider);
      final file = isGstr9
          ? await repo.exportGstr9Excel(companyId)
          : await repo.exportTdsTcsExcel(companyId);

      final savedUri = await saveExportedFile(
        bytes: file.bytes,
        fileName: file.fileName,
        mimeType: file.mimeType,
        dialogTitle:
            isGstr9 ? 'Save Annual GSTR-9 Excel' : 'Save TDS/TCS Summary Excel',
      );
      if (!mounted) return;
      ScaffoldMessenger.of(context).showSnackBar(
        SnackBar(
          content: Text(
            savedUri != null
                ? 'Exported ${file.fileName}'
                : 'Downloaded ${file.fileName}',
          ),
        ),
      );
    } catch (e) {
      if (!mounted) return;
      ScaffoldMessenger.of(context).showSnackBar(
        SnackBar(
          content: Text('Export failed: $e'),
          backgroundColor: AppTheme.statusError,
        ),
      );
    } finally {
      if (mounted) _updateState(() => _exportingGst = false);
    }
  }

  Widget _buildGstSummary() {
    final gstr1Async = ref.watch(gstr1SummaryProvider(_gstPeriod));
    final gstr3bAsync = ref.watch(gstr3bSummaryProvider(_gstPeriod));
    final cdnrAsync = ref.watch(cdnrReportProvider(_gstPeriod));

    return Column(
      crossAxisAlignment: CrossAxisAlignment.start,
      children: [
        Wrap(
          spacing: 8,
          runSpacing: 8,
          children: [
            ChoiceChip(
              label: const Text('Monthly GSTR-1 / 3B & 2B'),
              selected: _gstSubView == 0,
              onSelected: (_) => _updateState(() => _gstSubView = 0),
            ),
            ChoiceChip(
              label: const Text('Annual GSTR-9'),
              selected: _gstSubView == 1,
              onSelected: (_) => _updateState(() => _gstSubView = 1),
            ),
            ChoiceChip(
              label: const Text('TDS / TCS (194C / 194J / 194Q / 206C)'),
              selected: _gstSubView == 2,
              onSelected: (_) => _updateState(() => _gstSubView = 2),
            ),
          ],
        ),
        const SizedBox(height: 14),
        if (_gstSubView == 1) ...[
          _buildAnnualGstr9Section(),
        ] else if (_gstSubView == 2) ...[
          _buildTdsTcsSection(),
        ] else ...[
          Wrap(
            spacing: 12,
            runSpacing: 8,
            crossAxisAlignment: WrapCrossAlignment.center,
            children: [
              SizedBox(
                width: 140,
                child: DropdownButtonFormField<int>(
                  initialValue: _gstMonth,
                  decoration: const InputDecoration(labelText: 'Month'),
                  items: List.generate(
                    12,
                    (i) => DropdownMenuItem(value: i + 1, child: Text('${i + 1}')),
                  ),
                  onChanged: (v) => _updateState(() => _gstMonth = v ?? _gstMonth),
                ),
              ),
              SizedBox(
                width: 140,
                child: DropdownButtonFormField<int>(
                  initialValue: _gstYear,
                  decoration: const InputDecoration(labelText: 'Year'),
                  items: [2024, 2025, 2026, 2027]
                      .map((y) => DropdownMenuItem(value: y, child: Text('$y')))
                      .toList(),
                  onChanged: (v) => _updateState(() => _gstYear = v ?? _gstYear),
                ),
              ),
              ShortcutTooltip(
                label: 'Download GSTN Portal GSTR-1 JSON',
                keysDisplay: '',
                child: OutlinedButton.icon(
                  onPressed: _exportingGst
                      ? null
                      : () => _exportGstFile(isExcel: false),
                  icon: const Icon(Icons.code_outlined, size: 18),
                  label: const Text('Export GSTR-1 JSON'),
                ),
              ),
              ShortcutTooltip(
                label: 'Download CA-Ready Multi-Sheet GST Workbook',
                keysDisplay: '',
                child: ElevatedButton.icon(
                  style: ElevatedButton.styleFrom(
                    minimumSize: const Size(0, 44),
                  ),
                  onPressed: _exportingGst
                      ? null
                      : () => _exportGstFile(isExcel: true),
                  icon: const Icon(Icons.table_view_outlined, size: 18),
                  label: const Text('Export GST Excel'),
                ),
              ),
            ],
          ),
          const SizedBox(height: 16),
          gstr1Async.when(
            data: (g1) => _GstCard(
              title: 'GSTR-1 Summary (Outward Supplies)',
              rows: [
                ('Invoice Count', '${g1.invoiceCount}'),
                ('Taxable Value', '₹${g1.totalTaxableValue.toStringAsFixed(2)}'),
                ('CGST', '₹${g1.totalCGST.toStringAsFixed(2)}'),
                ('SGST', '₹${g1.totalSGST.toStringAsFixed(2)}'),
                ('IGST', '₹${g1.totalIGST.toStringAsFixed(2)}'),
              ],
            ),
            loading: () => const _LoadingReportCard(),
            error: (err, _) =>
                _ErrorReportCard(message: 'GSTR-1: $err', onRetry: _refresh),
          ),
          const SizedBox(height: 16),
          gstr3bAsync.when(
            data: (g3) => _GstCard(
              title: 'GSTR-3B Summary (Outward & Eligible ITC)',
              rows: [
                (
                  'Outward Taxable Value',
                  '₹${g3.outwardTaxableValue.toStringAsFixed(2)}'
                ),
                ('Outward CGST', '₹${g3.outwardCGST.toStringAsFixed(2)}'),
                ('Outward SGST', '₹${g3.outwardSGST.toStringAsFixed(2)}'),
                ('Outward IGST', '₹${g3.outwardIGST.toStringAsFixed(2)}'),
                (
                  'Eligible ITC CGST',
                  '₹${g3.eligibleItcCGST.toStringAsFixed(2)}'
                ),
                (
                  'Eligible ITC SGST',
                  '₹${g3.eligibleItcSGST.toStringAsFixed(2)}'
                ),
                (
                  'Eligible ITC IGST',
                  '₹${g3.eligibleItcIGST.toStringAsFixed(2)}'
                ),
              ],
            ),
            loading: () => const _LoadingReportCard(),
            error: (err, _) =>
                _ErrorReportCard(message: 'GSTR-3B: $err', onRetry: _refresh),
          ),
          const SizedBox(height: 16),
          cdnrAsync.when(
            data: (notes) => Card(
              child: Padding(
                padding: const EdgeInsets.all(16),
                child: Column(
                  crossAxisAlignment: CrossAxisAlignment.start,
                  children: [
                    Text(
                      'CDNR Summary (Credit / Debit Notes)',
                      style: Theme.of(context)
                          .textTheme
                          .titleMedium
                          ?.copyWith(fontWeight: FontWeight.w700),
                    ),
                    const SizedBox(height: 10),
                    if (notes.isEmpty)
                      const Text(
                        'No Credit or Debit Notes recorded for this period.',
                        style: TextStyle(color: AppTheme.textSecondary),
                      )
                    else
                      SingleChildScrollView(
                        scrollDirection: Axis.horizontal,
                        child: DataTable(
                          headingRowColor: WidgetStateProperty.all(
                            Theme.of(context).brightness == Brightness.dark
                                ? const Color(0xFF1E293B)
                                : AppTheme.bgPage,
                          ),
                          columns: const [
                            DataColumn(label: Text('Note No')),
                            DataColumn(label: Text('Type')),
                            DataColumn(label: Text('Original Inv')),
                            DataColumn(label: Text('Reason')),
                            DataColumn(label: Text('Taxable'), numeric: true),
                            DataColumn(label: Text('Tax'), numeric: true),
                          ],
                          rows: notes.map((n) {
                            final tax =
                                n.cgstAmount + n.sgstAmount + n.igstAmount;
                            return DataRow(cells: [
                              DataCell(Text(n.noteNo,
                                  style: const TextStyle(
                                      fontWeight: FontWeight.w600))),
                              DataCell(Text(n.noteType)),
                              DataCell(Text(n.originalInvoiceNo.isEmpty
                                  ? '—'
                                  : n.originalInvoiceNo)),
                              DataCell(Text(
                                  n.noteReason.isEmpty ? '—' : n.noteReason)),
                              DataCell(
                                  Text('₹${n.taxableValue.toStringAsFixed(2)}')),
                              DataCell(Text('₹${tax.toStringAsFixed(2)}')),
                            ]);
                          }).toList(),
                        ),
                      ),
                  ],
                ),
              ),
            ),
            loading: () => const _LoadingReportCard(),
            error: (err, _) =>
                _ErrorReportCard(message: 'CDNR: $err', onRetry: _refresh),
          ),
          const SizedBox(height: 16),
          _buildGstr2bReconciliationSection(),
        ],
      ],
    );
  }

  Widget _buildAnnualGstr9Section() {
    final gstr9Async = ref.watch(gstr9SummaryProvider);
    return gstr9Async.when(
      data: (g9) => Column(
        crossAxisAlignment: CrossAxisAlignment.start,
        children: [
          Wrap(
            spacing: 12,
            runSpacing: 8,
            alignment: WrapAlignment.spaceBetween,
            crossAxisAlignment: WrapCrossAlignment.center,
            children: [
              Text(
                'Annual GSTR-9 Consolidation (${g9.financialYearName.isEmpty ? 'FY' : g9.financialYearName})',
                style: Theme.of(context)
                    .textTheme
                    .titleMedium
                    ?.copyWith(fontWeight: FontWeight.w700),
              ),
              ElevatedButton.icon(
                style: ElevatedButton.styleFrom(
                  minimumSize: const Size(0, 42),
                ),
                onPressed: _exportingGst
                    ? null
                    : () => _exportAnnualComplianceFile(isGstr9: true),
                icon: const Icon(Icons.table_view_outlined, size: 18),
                label: const Text('Export GSTR-9 Excel'),
              ),
            ],
          ),
          const SizedBox(height: 14),
          Wrap(
            spacing: 12,
            runSpacing: 12,
            children: [
              SizedBox(
                width: 340,
                child: _GstCard(
                  title: 'Part II — Outward Supplies',
                  rows: [
                    ('B2B Taxable', '₹${g9.b2bTaxable.toStringAsFixed(2)}'),
                    ('B2C Taxable', '₹${g9.b2cTaxable.toStringAsFixed(2)}'),
                    (
                      'CD Notes Net',
                      '₹${g9.creditDebitNotesNet.toStringAsFixed(2)}'
                    ),
                    (
                      'Exempt / Non-GST',
                      '₹${g9.exemptNonGstSales.toStringAsFixed(2)}'
                    ),
                    (
                      'Total Outward Taxable',
                      '₹${g9.totalOutwardTaxable.toStringAsFixed(2)}'
                    ),
                    (
                      'Total Outward Tax',
                      '₹${g9.totalOutwardTax.toStringAsFixed(2)}'
                    ),
                  ],
                ),
              ),
              SizedBox(
                width: 320,
                child: _GstCard(
                  title: 'Part III — ITC Availed',
                  rows: [
                    ('Input CGST', '₹${g9.inputCgst.toStringAsFixed(2)}'),
                    ('Input SGST', '₹${g9.inputSgst.toStringAsFixed(2)}'),
                    ('Input IGST', '₹${g9.inputIgst.toStringAsFixed(2)}'),
                    (
                      'Total ITC Availed',
                      '₹${g9.totalItcAvailed.toStringAsFixed(2)}'
                    ),
                  ],
                ),
              ),
              SizedBox(
                width: 320,
                child: _GstCard(
                  title: 'Part IV — Net Cash Liability',
                  rows: [
                    ('Net CGST', '₹${g9.netCgstPayable.toStringAsFixed(2)}'),
                    ('Net SGST', '₹${g9.netSgstPayable.toStringAsFixed(2)}'),
                    ('Net IGST', '₹${g9.netIgstPayable.toStringAsFixed(2)}'),
                    (
                      'Total Net Payable',
                      '₹${g9.totalNetCashPayable.toStringAsFixed(2)}'
                    ),
                  ],
                ),
              ),
            ],
          ),
          const SizedBox(height: 16),
          Card(
            child: Padding(
              padding: const EdgeInsets.all(16),
              child: Column(
                crossAxisAlignment: CrossAxisAlignment.start,
                children: [
                  Text(
                    '12-Month GSTR-9 Breakdown',
                    style: Theme.of(context)
                        .textTheme
                        .titleMedium
                        ?.copyWith(fontWeight: FontWeight.w700),
                  ),
                  const SizedBox(height: 10),
                  SingleChildScrollView(
                    scrollDirection: Axis.horizontal,
                    child: DataTable(
                      headingRowColor:
                          WidgetStateProperty.all(AppTheme.bgPage),
                      columns: const [
                        DataColumn(label: Text('Month')),
                        DataColumn(label: Text('Outward Taxable'), numeric: true),
                        DataColumn(label: Text('Outward Tax'), numeric: true),
                        DataColumn(label: Text('Input ITC'), numeric: true),
                        DataColumn(label: Text('Net Payable'), numeric: true),
                      ],
                      rows: g9.monthlyBreakdown.map((m) {
                        return DataRow(cells: [
                          DataCell(Text(m.monthLabel,
                              style:
                                  const TextStyle(fontWeight: FontWeight.w600))),
                          DataCell(
                              Text('₹${m.outwardTaxable.toStringAsFixed(2)}')),
                          DataCell(Text('₹${m.outwardTax.toStringAsFixed(2)}')),
                          DataCell(Text('₹${m.inputItc.toStringAsFixed(2)}')),
                          DataCell(Text('₹${m.netPayable.toStringAsFixed(2)}',
                              style: const TextStyle(
                                  fontWeight: FontWeight.w700))),
                        ]);
                      }).toList(),
                    ),
                  ),
                ],
              ),
            ),
          ),
        ],
      ),
      loading: () => const _LoadingReportCard(),
      error: (err, _) =>
          _ErrorReportCard(message: 'GSTR-9: $err', onRetry: _refresh),
    );
  }

  Widget _buildTdsTcsSection() {
    final tdsAsync = ref.watch(tdsTcsSummaryProvider);
    return tdsAsync.when(
      data: (tds) {
        final filteredRows = _tdsSectionFilter == 'All'
            ? tds.rows
            : tds.rows.where((r) => r.section == _tdsSectionFilter).toList();

        return Column(
          crossAxisAlignment: CrossAxisAlignment.start,
          children: [
            Wrap(
              spacing: 12,
              runSpacing: 8,
              alignment: WrapAlignment.spaceBetween,
              crossAxisAlignment: WrapCrossAlignment.center,
              children: [
                Column(
                  crossAxisAlignment: CrossAxisAlignment.start,
                  children: [
                    Text(
                      'TDS / TCS Statutory Compliance (194C / 194J / 194Q / 206C)',
                      style: Theme.of(context)
                          .textTheme
                          .titleMedium
                          ?.copyWith(fontWeight: FontWeight.w700),
                    ),
                    Text(
                      'Action Required: ${tds.actionRequiredCount}  •  Missing PAN Risk: ${tds.missingPanRiskCount}  •  Estimated Liability: ₹${tds.totalEstimatedTax.toStringAsFixed(2)}',
                      style: const TextStyle(
                          fontSize: 12.5, color: AppTheme.textSecondary),
                    ),
                  ],
                ),
                ElevatedButton.icon(
                  style: ElevatedButton.styleFrom(
                    minimumSize: const Size(0, 42),
                  ),
                  onPressed: _exportingGst
                      ? null
                      : () => _exportAnnualComplianceFile(isGstr9: false),
                  icon: const Icon(Icons.table_view_outlined, size: 18),
                  label: const Text('Export TDS/TCS Excel'),
                ),
              ],
            ),
            const SizedBox(height: 14),
            Wrap(
              spacing: 12,
              runSpacing: 12,
              children: tds.sections.map((sec) {
                final color = sec.missingPanCount > 0
                    ? AppTheme.statusError
                    : (sec.actionRequiredCount > 0
                        ? AppTheme.statusWarning
                        : AppTheme.statusSuccess);
                return Container(
                  width: 245,
                  padding: const EdgeInsets.all(14),
                  decoration: BoxDecoration(
                    color: color.withAlpha(14),
                    borderRadius: BorderRadius.circular(10),
                    border: Border.all(color: color.withAlpha(70)),
                  ),
                  child: Column(
                    crossAxisAlignment: CrossAxisAlignment.start,
                    children: [
                      Text('Section ${sec.section}',
                          style: TextStyle(
                              color: color,
                              fontWeight: FontWeight.w800,
                              fontSize: 13.5)),
                      const SizedBox(height: 2),
                      Text(sec.description,
                          style: const TextStyle(
                              fontSize: 11.5, color: AppTheme.textSecondary)),
                      const SizedBox(height: 6),
                      Text(
                          'Tax: ₹${sec.totalEstimatedTax.toStringAsFixed(2)}',
                          style: const TextStyle(
                              fontSize: 15, fontWeight: FontWeight.w700)),
                      Text(
                        '${sec.actionRequiredCount} action • ${sec.missingPanCount} missing PAN',
                        style: const TextStyle(
                            fontSize: 11.5, color: AppTheme.textSecondary),
                      ),
                    ],
                  ),
                );
              }).toList(),
            ),
            const SizedBox(height: 12),
            Wrap(
              spacing: 8,
              runSpacing: 6,
              children: ['All', '194Q', '194C', '194J', '206C(1H)'].map((s) {
                return FilterChip(
                  label: Text(s == 'All' ? 'All (${tds.rows.length})' : s),
                  selected: _tdsSectionFilter == s,
                  onSelected: (_) => _updateState(() => _tdsSectionFilter = s),
                );
              }).toList(),
            ),
            const SizedBox(height: 12),
            Card(
              child: Padding(
                padding: const EdgeInsets.all(16),
                child: filteredRows.isEmpty
                    ? const Text(
                        'No party transactions matching this TDS/TCS section.',
                        style: TextStyle(color: AppTheme.textSecondary),
                      )
                    : SingleChildScrollView(
                        scrollDirection: Axis.horizontal,
                        child: DataTable(
                          headingRowColor: WidgetStateProperty.all(
                            Theme.of(context).brightness == Brightness.dark
                                ? const Color(0xFF1E293B)
                                : AppTheme.bgPage,
                          ),
                          columns: const [
                            DataColumn(label: Text('Party / Ledger')),
                            DataColumn(label: Text('Section')),
                            DataColumn(label: Text('PAN')),
                            DataColumn(
                                label: Text('Cumulative'), numeric: true),
                            DataColumn(label: Text('Threshold'), numeric: true),
                            DataColumn(label: Text('Excess / Base'), numeric: true),
                            DataColumn(label: Text('Rate %'), numeric: true),
                            DataColumn(label: Text('Est. Tax'), numeric: true),
                            DataColumn(label: Text('Status')),
                          ],
                          rows: filteredRows.map((r) {
                            final statusColor = switch (r.status) {
                              'MissingPanRisk' => AppTheme.statusError,
                              'ActionRequired' => AppTheme.statusWarning,
                              _ => AppTheme.statusSuccess,
                            };
                            final statusText = switch (r.status) {
                              'MissingPanRisk' => 'Missing PAN Risk',
                              'ActionRequired' => 'Action Required',
                              _ => 'Below Threshold',
                            };
                            return DataRow(cells: [
                              DataCell(Text(r.partyName,
                                  style: const TextStyle(
                                      fontWeight: FontWeight.w600))),
                              DataCell(Text(r.section)),
                              DataCell(Text(
                                r.pan.isEmpty ? 'MISSING' : r.pan,
                                style: TextStyle(
                                  color: r.pan.isEmpty
                                      ? AppTheme.statusError
                                      : Theme.of(context).colorScheme.onSurface,
                                  fontWeight: r.pan.isEmpty
                                      ? FontWeight.w700
                                      : FontWeight.normal,
                                ),
                              )),
                              DataCell(Text(
                                  '₹${r.cumulativeAmount.toStringAsFixed(2)}')),
                              DataCell(Text(
                                  '₹${r.thresholdAmount.toStringAsFixed(0)}')),
                              DataCell(Text(
                                  '₹${r.taxableExcess.toStringAsFixed(2)}')),
                              DataCell(
                                  Text('${r.applicableRate.toStringAsFixed(1)}%')),
                              DataCell(Text(
                                  '₹${r.estimatedTax.toStringAsFixed(2)}',
                                  style: const TextStyle(
                                      fontWeight: FontWeight.w700))),
                              DataCell(Container(
                                padding: const EdgeInsets.symmetric(
                                    horizontal: 8, vertical: 3),
                                decoration: BoxDecoration(
                                  color: statusColor.withAlpha(22),
                                  borderRadius: BorderRadius.circular(10),
                                ),
                                child: Text(statusText,
                                    style: TextStyle(
                                        color: statusColor,
                                        fontWeight: FontWeight.w700,
                                        fontSize: 11.5)),
                              )),
                            ]);
                          }).toList(),
                        ),
                      ),
              ),
            ),
          ],
        );
      },
      loading: () => const _LoadingReportCard(),
      error: (err, _) =>
          _ErrorReportCard(message: 'TDS/TCS: $err', onRetry: _refresh),
    );
  }

  Future<void> _uploadAndReconcileGstr2b() async {
    final file = await FilePicker.pickFile(
      type: FileType.custom,
      allowedExtensions: const ['json'],
    );
    if (!mounted || file == null) return;
    final bytes = await file.readAsBytes();
    if (!mounted) return;
    if (bytes.isEmpty) {
      ScaffoldMessenger.of(context).showSnackBar(
        const SnackBar(
          backgroundColor: AppTheme.statusError,
          content: Text('Unable to read the selected GSTR-2B JSON file.'),
        ),
      );
      return;
    }

    late final String jsonStr;
    try {
      jsonStr = utf8.decode(bytes);
    } on FormatException {
      ScaffoldMessenger.of(context).showSnackBar(
        const SnackBar(
          backgroundColor: AppTheme.statusError,
          content: Text('Selected file is not valid UTF-8 JSON.'),
        ),
      );
      return;
    }

    final auth = ref.read(authNotifierProvider);
    final companyId = auth.activeContext?.company.id ?? auth.user?.companyId;
    if (companyId == null) {
      ScaffoldMessenger.of(context).showSnackBar(
        const SnackBar(
          backgroundColor: AppTheme.statusError,
          content: Text('No active company selected.'),
        ),
      );
      return;
    }
    _updateState(() => _lastGstr2bJson = jsonStr);
    await ref.read(gstr2bReconciliationProvider.notifier).reconcile(
          companyId: companyId,
          year: _gstYear,
          month: _gstMonth,
          gstr2bJson: jsonStr,
        );
  }

  Future<void> _exportGstr2bExcel() async {
    final jsonStr = _lastGstr2bJson;
    if (jsonStr == null || _exportingGstr2bExcel) return;
    final auth = ref.read(authNotifierProvider);
    final companyId = auth.activeContext?.company.id ?? auth.user?.companyId;
    if (companyId == null) return;

    _updateState(() => _exportingGstr2bExcel = true);
    try {
      final repo = ref.read(reportRepositoryProvider);
      final file = await repo.exportGstr2bReconciliationExcel(
        companyId,
        year: _gstYear,
        month: _gstMonth,
        gstr2bJson: jsonStr,
      );
      final savedUri = await saveExportedFile(
        bytes: file.bytes,
        fileName: file.fileName,
        mimeType: file.mimeType,
        dialogTitle: 'Save GSTR-2B Reconciliation Excel',
      );
      if (!mounted) return;
      ScaffoldMessenger.of(context).showSnackBar(
        SnackBar(
          content: Text(
            savedUri != null
                ? 'Exported ${file.fileName}'
                : 'Downloaded ${file.fileName}',
          ),
        ),
      );
    } catch (e) {
      if (!mounted) return;
      ScaffoldMessenger.of(context).showSnackBar(
        SnackBar(
          content: Text('GSTR-2B Excel export failed: $e'),
          backgroundColor: AppTheme.statusError,
        ),
      );
    } finally {
      if (mounted) _updateState(() => _exportingGstr2bExcel = false);
    }
  }

  Widget _buildGstr2bReconciliationSection() {
    final reconAsync = ref.watch(gstr2bReconciliationProvider);
    final s = ref.watch(appStringsProvider);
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
                Column(
                  crossAxisAlignment: CrossAxisAlignment.start,
                  children: [
                    Text(
                      s.gstr2bAutoRecon,
                      style: Theme.of(context)
                          .textTheme
                          .titleMedium
                          ?.copyWith(fontWeight: FontWeight.w700),
                    ),
                    const SizedBox(height: 2),
                    Text(
                      'Match Purchase Books against GSTN GSTR-2B JSON for ${_gstMonth.toString().padLeft(2, '0')}/$_gstYear.',
                      style: const TextStyle(
                        fontSize: 12.5,
                        color: AppTheme.textSecondary,
                      ),
                    ),
                  ],
                ),
                Wrap(
                  spacing: 8,
                  runSpacing: 8,
                  children: [
                    ElevatedButton.icon(
                      onPressed: reconAsync.isLoading
                          ? null
                          : _uploadAndReconcileGstr2b,
                      icon: const Icon(Icons.upload_file_outlined, size: 18),
                      label: Text(s.uploadGstr2bJson),
                    ),
                    if (reconAsync.asData?.value != null &&
                        _lastGstr2bJson != null)
                      OutlinedButton.icon(
                        onPressed:
                            _exportingGstr2bExcel ? null : _exportGstr2bExcel,
                        icon: _exportingGstr2bExcel
                            ? const SizedBox(
                                width: 16,
                                height: 16,
                                child:
                                    CircularProgressIndicator(strokeWidth: 2),
                              )
                            : const Icon(Icons.table_view_outlined, size: 18),
                        label: Text(s.exportReconExcel),
                      ),
                  ],
                ),
              ],
            ),
            const SizedBox(height: 14),
            reconAsync.when(
              data: (recon) {
                if (recon == null) {
                  return const Text(
                    'Upload your GSTN GSTR-2B JSON file to automatically detect matched ITC, amount mismatches, missing in 2B (ITC at risk), and missing in books.',
                    style: TextStyle(color: AppTheme.textSecondary),
                  );
                }

                final query = _gstr2bSearch.trim().toLowerCase();
                final filteredRows = recon.rows.where((r) {
                  if (_gstr2bStatusFilter != 'All' &&
                      r.status != _gstr2bStatusFilter) {
                    return false;
                  }
                  if (query.isEmpty) return true;
                  return r.supplierName.toLowerCase().contains(query) ||
                      r.supplierGstin.toLowerCase().contains(query) ||
                      r.invoiceNo.toLowerCase().contains(query) ||
                      (r.gstr2bInvoiceNo?.toLowerCase().contains(query) ??
                          false);
                }).toList();

                return Column(
                  crossAxisAlignment: CrossAxisAlignment.start,
                  children: [
                    Wrap(
                      spacing: 12,
                      runSpacing: 12,
                      children: [
                        _Gstr2bKpiCard(
                          label: 'Matched',
                          count: recon.matchedCount,
                          color: AppTheme.statusSuccess,
                        ),
                        _Gstr2bKpiCard(
                          label: 'Mismatch',
                          count: recon.amountMismatchCount,
                          color: AppTheme.statusWarning,
                        ),
                        _Gstr2bKpiCard(
                          label: 'Missing in 2B (ITC Risk)',
                          count: recon.missingIn2BCount,
                          color: AppTheme.statusError,
                        ),
                        _Gstr2bKpiCard(
                          label: 'Missing in Books',
                          count: recon.missingInBooksCount,
                          color: AppTheme.primaryBlue,
                        ),
                      ],
                    ),
                    const SizedBox(height: 12),
                    Container(
                      padding: const EdgeInsets.symmetric(
                          horizontal: 12, vertical: 8),
                      decoration: BoxDecoration(
                        color: Theme.of(context).scaffoldBackgroundColor,
                        borderRadius: BorderRadius.circular(8),
                        border: Border.all(
                          color: Theme.of(context).brightness == Brightness.dark
                              ? AppTheme.darkBorder
                              : AppTheme.borderColor,
                        ),
                      ),
                      child: Wrap(
                        spacing: 20,
                        runSpacing: 6,
                        children: [
                          Text(
                            'Books ITC: ${formatInr(recon.totalBooksItc)}',
                            style: AppTheme.tabularNumber.copyWith(
                                fontSize: 12.5, fontWeight: FontWeight.w600),
                          ),
                          Text(
                            'GSTR-2B ITC: ${formatInr(recon.totalGstr2bItc)}',
                            style: AppTheme.tabularNumber.copyWith(
                                fontSize: 12.5, fontWeight: FontWeight.w600),
                          ),
                          Text(
                            'At-Risk ITC: ${formatInr(recon.atRiskItc)}',
                            style: AppTheme.tabularNumber.copyWith(
                              fontSize: 12.5,
                              fontWeight: FontWeight.w700,
                              color: recon.atRiskItc > 0
                                  ? AppTheme.statusError
                                  : AppTheme.statusSuccess,
                            ),
                          ),
                        ],
                      ),
                    ),
                    const SizedBox(height: 12),
                    Wrap(
                      spacing: 8,
                      runSpacing: 8,
                      crossAxisAlignment: WrapCrossAlignment.center,
                      children: [
                        ...[
                          ('All', 'All (${recon.rows.length})'),
                          ('Matched', 'Matched (${recon.matchedCount})'),
                          (
                            'AmountMismatch',
                            'Mismatch (${recon.amountMismatchCount})'
                          ),
                          (
                            'MissingIn2B',
                            'Missing in 2B (${recon.missingIn2BCount})'
                          ),
                          (
                            'MissingInBooks',
                            'Missing in Books (${recon.missingInBooksCount})'
                          ),
                        ].map((entry) {
                          final selected = _gstr2bStatusFilter == entry.$1;
                          return FilterChip(
                            label: Text(entry.$2),
                            selected: selected,
                            onSelected: (_) => _updateState(
                                () => _gstr2bStatusFilter = entry.$1),
                          );
                        }),
                        SizedBox(
                          width: 280,
                          child: TextField(
                            controller: _gstr2bSearchCtrl,
                            onChanged: (v) =>
                                _updateState(() => _gstr2bSearch = v),
                            decoration: InputDecoration(
                              isDense: true,
                              contentPadding: const EdgeInsets.symmetric(
                                  horizontal: 10, vertical: 8),
                              hintText: 'Search Supplier, GSTIN, or Invoice No...',
                              prefixIcon: const Icon(Icons.search, size: 18),
                              suffixIcon: _gstr2bSearch.isNotEmpty
                                  ? IconButton(
                                      icon: const Icon(Icons.clear, size: 16),
                                      onPressed: () {
                                        _gstr2bSearchCtrl.clear();
                                        _updateState(() => _gstr2bSearch = '');
                                      },
                                    )
                                  : null,
                            ),
                          ),
                        ),
                      ],
                    ),
                    const SizedBox(height: 12),
                    if (filteredRows.isEmpty)
                      const Padding(
                        padding: EdgeInsets.symmetric(vertical: 12),
                        child: Text(
                          'No invoices in this filter bucket.',
                          style: TextStyle(color: AppTheme.textSecondary),
                        ),
                      )
                    else
                      SingleChildScrollView(
                        scrollDirection: Axis.horizontal,
                        child: DataTable(
                          headingRowColor: WidgetStateProperty.all(
                            Theme.of(context).brightness == Brightness.dark
                                ? const Color(0xFF1E293B)
                                : AppTheme.bgPage,
                          ),
                          columns: const [
                            DataColumn(label: Text('Supplier GSTIN')),
                            DataColumn(label: Text('Doc')),
                            DataColumn(label: Text('Invoice No')),
                            DataColumn(
                                label: Text('Books Taxable'), numeric: true),
                            DataColumn(label: Text('Books Tax'), numeric: true),
                            DataColumn(
                                label: Text('2B Taxable'), numeric: true),
                            DataColumn(label: Text('2B Tax'), numeric: true),
                            DataColumn(
                                label: Text('Tax Diff'), numeric: true),
                            DataColumn(label: Text('Status')),
                            DataColumn(label: Text('IMS Action')),
                          ],
                          rows: filteredRows.map((row) {
                            final statusColor = switch (row.status) {
                              'Matched' => AppTheme.statusSuccess,
                              'AmountMismatch' => AppTheme.statusWarning,
                              'MissingIn2B' => AppTheme.statusError,
                              _ => AppTheme.primaryBlue,
                            };
                            final statusLabel = switch (row.status) {
                              'Matched' => 'Matched',
                              'AmountMismatch' => 'Mismatch',
                              'MissingIn2B' => 'Missing in 2B',
                              'MissingInBooks' => 'Missing in Books',
                              _ => row.status,
                            };
                            final imsColor = switch (row.imsAction) {
                              'Accepted' => AppTheme.statusSuccess,
                              'Rejected' => AppTheme.statusError,
                              _ => AppTheme.statusWarning,
                            };
                            final companyId = ref
                                    .read(authNotifierProvider)
                                    .activeContext
                                    ?.company
                                    .id ??
                                ref
                                    .read(authNotifierProvider)
                                    .user
                                    ?.companyId ??
                                1;
                            return DataRow(cells: [
                              DataCell(Column(
                                mainAxisAlignment: MainAxisAlignment.center,
                                crossAxisAlignment: CrossAxisAlignment.start,
                                children: [
                                  Text(row.supplierGstin,
                                      style: const TextStyle(
                                          fontWeight: FontWeight.w600,
                                          fontSize: 12.5)),
                                  if (row.supplierName.isNotEmpty)
                                    Text(row.supplierName,
                                        style: const TextStyle(
                                            fontSize: 11,
                                            color: AppTheme.textSecondary)),
                                ],
                              )),
                              DataCell(
                                Container(
                                  padding: const EdgeInsets.symmetric(
                                      horizontal: 7, vertical: 2),
                                  decoration: BoxDecoration(
                                    color: (row.documentType == 'CDNR'
                                            ? AppTheme.statusWarning
                                            : AppTheme.primaryBlue)
                                        .withAlpha(22),
                                    borderRadius: BorderRadius.circular(10),
                                    border: Border.all(
                                      color: (row.documentType == 'CDNR'
                                              ? AppTheme.statusWarning
                                              : AppTheme.primaryBlue)
                                          .withAlpha(90),
                                    ),
                                  ),
                                  child: Text(
                                    row.documentType,
                                    style: TextStyle(
                                      fontSize: 10.5,
                                      fontWeight: FontWeight.w700,
                                      color: row.documentType == 'CDNR'
                                          ? AppTheme.statusWarning
                                          : AppTheme.primaryBlue,
                                    ),
                                  ),
                                ),
                              ),
                              DataCell(Column(
                                mainAxisAlignment: MainAxisAlignment.center,
                                crossAxisAlignment: CrossAxisAlignment.start,
                                children: [
                                  Text(row.invoiceNo,
                                      style: const TextStyle(
                                          fontWeight: FontWeight.w600)),
                                  if (row.matchNote != null &&
                                      row.matchNote!.isNotEmpty)
                                    Text(
                                      row.matchNote!,
                                      style: const TextStyle(
                                        fontSize: 10.5,
                                        color: AppTheme.textSecondary,
                                      ),
                                    ),
                                ],
                              )),
                              DataCell(Text(
                                formatInr(row.booksTaxable),
                                style: AppTheme.tabularNumber,
                              )),
                              DataCell(Text(
                                formatInr(row.booksTotalTax),
                                style: AppTheme.tabularNumber,
                              )),
                              DataCell(Text(
                                formatInr(row.gstr2bTaxable),
                                style: AppTheme.tabularNumber,
                              )),
                              DataCell(Text(
                                formatInr(row.gstr2bTotalTax),
                                style: AppTheme.tabularNumber,
                              )),
                              DataCell(Text(
                                formatInr(row.taxDifference),
                                style: AppTheme.tabularNumber.copyWith(
                                  fontWeight: FontWeight.w700,
                                  color: row.taxDifference.abs() > 1
                                      ? AppTheme.statusError
                                      : Theme.of(context).colorScheme.onSurface,
                                ),
                              )),
                              DataCell(Container(
                                padding: const EdgeInsets.symmetric(
                                    horizontal: 8, vertical: 3),
                                decoration: BoxDecoration(
                                  color: statusColor.withAlpha(22),
                                  borderRadius: BorderRadius.circular(12),
                                  border: Border.all(
                                      color: statusColor.withAlpha(90)),
                                ),
                                child: Text(
                                  statusLabel,
                                  style: TextStyle(
                                    fontSize: 11.5,
                                    fontWeight: FontWeight.w700,
                                    color: statusColor,
                                  ),
                                ),
                              )),
                              DataCell(row.booksInvoiceId == null
                                  ? const Text('—',
                                      style: TextStyle(
                                          color: AppTheme.textSecondary))
                                  : Row(
                                      mainAxisSize: MainAxisSize.min,
                                      children: [
                                        Container(
                                          padding: const EdgeInsets.symmetric(
                                              horizontal: 8, vertical: 3),
                                          decoration: BoxDecoration(
                                            color: imsColor.withAlpha(22),
                                            borderRadius:
                                                BorderRadius.circular(12),
                                            border: Border.all(
                                                color: imsColor.withAlpha(90)),
                                          ),
                                          child: Text(
                                            row.imsAction,
                                            style: TextStyle(
                                              fontSize: 11,
                                              fontWeight: FontWeight.w700,
                                              color: imsColor,
                                            ),
                                          ),
                                        ),
                                        const SizedBox(width: 4),
                                        IconButton(
                                          tooltip: 'Accept in IMS',
                                          iconSize: 18,
                                          visualDensity: VisualDensity.compact,
                                          icon: const Icon(
                                              Icons.check_circle_outline,
                                              color: AppTheme.statusSuccess),
                                          onPressed: () =>
                                              _applyImsAction(
                                            companyId,
                                            row.booksInvoiceId!,
                                            'Accepted',
                                          ),
                                        ),
                                        IconButton(
                                          tooltip: 'Reject in IMS',
                                          iconSize: 18,
                                          visualDensity: VisualDensity.compact,
                                          icon: const Icon(
                                              Icons.cancel_outlined,
                                              color: AppTheme.statusError),
                                          onPressed: () =>
                                              _applyImsAction(
                                            companyId,
                                            row.booksInvoiceId!,
                                            'Rejected',
                                          ),
                                        ),
                                        IconButton(
                                          tooltip: 'Keep Pending in IMS',
                                          iconSize: 18,
                                          visualDensity: VisualDensity.compact,
                                          icon: const Icon(
                                              Icons.schedule_outlined,
                                              color: AppTheme.statusWarning),
                                          onPressed: () =>
                                              _applyImsAction(
                                            companyId,
                                            row.booksInvoiceId!,
                                            'Pending',
                                          ),
                                        ),
                                      ],
                                    )),
                            ]);
                          }).toList(),
                        ),
                      ),
                  ],
                );
              },
              loading: () => const LinearProgressIndicator(minHeight: 2),
              error: (err, _) => Text(
                'GSTR-2B reconciliation failed: $err',
                style: const TextStyle(color: AppTheme.statusError),
              ),
            ),
          ],
        ),
      ),
    );
  }

  Future<void> _applyImsAction(
    int companyId,
    int invoiceId,
    String action,
  ) async {
    try {
      await ref.read(gstr2bReconciliationProvider.notifier).setImsAction(
            companyId: companyId,
            invoiceId: invoiceId,
            action: action,
          );
      if (!mounted) return;
      ScaffoldMessenger.of(context).showSnackBar(
        SnackBar(content: Text('IMS status updated to $action.')),
      );
    } catch (e) {
      if (!mounted) return;
      ScaffoldMessenger.of(context).showSnackBar(
        SnackBar(
          backgroundColor: AppTheme.statusError,
          content: Text('IMS update failed: $e'),
        ),
      );
    }
  }
}
