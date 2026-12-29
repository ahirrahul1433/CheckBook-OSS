import 'package:flutter/services.dart';
import 'package:flutter_riverpod/flutter_riverpod.dart';
import 'package:material_ui/material_ui.dart';

import '../../../app/theme/theme.dart';
import '../../../core/shortcuts/app_shortcuts.dart';
import '../../../core/widgets/smart_date_field.dart';
import '../../auth/presentation/auth_notifier.dart';
import '../../company/presentation/company_master_controller.dart';
import '../../dashboard/presentation/dashboard_controller.dart';
import '../../vouchers/domain/voucher_models.dart';
import '../../vouchers/presentation/voucher_providers.dart';
import '../data/compliance_repository.dart';
import '../domain/compliance_models.dart';
import 'compliance_providers.dart';
import 'report_providers.dart';

class AiCaHubTab extends ConsumerStatefulWidget {
  const AiCaHubTab({super.key});

  @override
  ConsumerState<AiCaHubTab> createState() => _AiCaHubTabState();
}

class _AiCaHubTabState extends ConsumerState<AiCaHubTab> {
  int _subView = 0; // 0: Calendar, 1: GST Wizard, 2: Notice Shield, 3: Fixed Assets, 4: Tax Optimizer
  late int _gstYear;
  late int _gstMonth;
  final _ded80CCtrl = TextEditingController(text: '0');
  final _ded80DCtrl = TextEditingController(text: '0');
  double _applied80C = 0;
  double _applied80D = 0;
  bool _postingDepreciation = false;

  @override
  void initState() {
    super.initState();
    final now = DateTime.now();
    _gstYear = now.year;
    _gstMonth = now.month;
  }

  @override
  void dispose() {
    _ded80CCtrl.dispose();
    _ded80DCtrl.dispose();
    super.dispose();
  }

  int get _companyId {
    final auth = ref.read(authNotifierProvider);
    return auth.activeContext?.company.id ?? auth.user?.companyId ?? 1;
  }

  int? get _fyId {
    final auth = ref.read(authNotifierProvider);
    return (auth.activeContext?.financialYear['id'] as num?)?.toInt();
  }

  GstPeriodFilter get _gstPeriod => (year: _gstYear, month: _gstMonth);
  IncomeTaxOptFilter get _optFilter =>
      (financialYearId: _fyId, ded80C: _applied80C, ded80D: _applied80D);

  void _refreshActive() {
    switch (_subView) {
      case 0:
        ref.invalidate(taxCalendarProvider);
      case 1:
        ref.invalidate(gstWizardProvider(_gstPeriod));
      case 2:
        ref.invalidate(noticeShieldProvider);
      case 3:
        ref.invalidate(fixedAssetsProvider);
      case 4:
        ref.invalidate(incomeTaxOptimizerProvider(_optFilter));
    }
  }

  String _fmt(double v) => '₹${v.toStringAsFixed(2)}';
  String _fmtDate(DateTime d) => d.toIso8601String().split('T').first;

  Future<void> _openAddFixedAssetDialog() async {
    final saved = await showDialog<bool>(
      context: context,
      builder: (ctx) => const _AddFixedAssetDialog(),
    );
    if (saved == true && mounted) {
      ref.invalidate(fixedAssetsProvider);
      ref.invalidate(vouchersListProvider);
      ref.invalidate(dashboardInitProvider);
    }
  }

  Future<void> _deleteAsset(FixedAssetDto asset) async {
    final confirm = await showDialog<bool>(
      context: context,
      builder: (ctx) => AlertDialog(
        title: const Text('Remove Fixed Asset'),
        content: Text(
          'Delete "${asset.assetName}" from Fixed Assets register?',
        ),
        actions: [
          TextButton(
            onPressed: () => Navigator.of(ctx).pop(false),
            child: const Text('Cancel'),
          ),
          ElevatedButton(
            style: ElevatedButton.styleFrom(
              backgroundColor: AppTheme.statusError,
              foregroundColor: Colors.white,
            ),
            onPressed: () => Navigator.of(ctx).pop(true),
            child: const Text('Delete'),
          ),
        ],
      ),
    );
    if (confirm != true) return;
    try {
      await ref
          .read(complianceRepositoryProvider)
          .deleteFixedAsset(_companyId, asset.id);
      if (!mounted) return;
      ref.invalidate(fixedAssetsProvider);
    } catch (e) {
      if (!mounted) return;
      ScaffoldMessenger.of(context).showSnackBar(
        SnackBar(
          backgroundColor: AppTheme.statusError,
          content: Text('Delete failed: $e'),
        ),
      );
    }
  }

  Future<void> _postDepreciation() async {
    if (_postingDepreciation) return;
    setState(() => _postingDepreciation = true);
    try {
      final res = await ref
          .read(complianceRepositoryProvider)
          .postDepreciation(_companyId, financialYearId: _fyId);
      if (!mounted) return;
      ref.invalidate(fixedAssetsProvider);
      ref.invalidate(vouchersListProvider);
      ref.invalidate(dashboardInitProvider);
      ScaffoldMessenger.of(context).showSnackBar(
        SnackBar(
          backgroundColor: res.assetsProcessed > 0
              ? AppTheme.statusSuccess
              : AppTheme.primaryNavy,
          content: Text(
            res.assetsProcessed > 0
                ? 'Posted ${_fmt(res.totalDepreciationPosted)} WDV depreciation (${res.voucherNo}) for ${res.assetsProcessed} asset(s).'
                : 'No depreciable asset balances to post for ${res.financialYearName}.',
          ),
        ),
      );
    } catch (e) {
      if (!mounted) return;
      ScaffoldMessenger.of(context).showSnackBar(
        SnackBar(
          backgroundColor: AppTheme.statusError,
          content: Text('Depreciation posting failed: $e'),
        ),
      );
    } finally {
      if (mounted) setState(() => _postingDepreciation = false);
    }
  }

  @override
  Widget build(BuildContext context) {
    final isGstCompany = ref.watch(isGstCompanyProvider);
    final selectedSubView = !isGstCompany && _subView == 1 ? 0 : _subView;
    return Column(
      crossAxisAlignment: CrossAxisAlignment.start,
      children: [
        Card(
          child: Padding(
            padding: const EdgeInsets.all(16),
            child: Wrap(
              spacing: 12,
              runSpacing: 12,
              alignment: WrapAlignment.spaceBetween,
              crossAxisAlignment: WrapCrossAlignment.center,
              children: [
                const Column(
                  crossAxisAlignment: CrossAxisAlignment.start,
                  children: [
                    Text(
                      'AI-CA Hub — Zero-CA Tax & Compliance Engine',
                      style: TextStyle(
                        fontSize: 16,
                        fontWeight: FontWeight.w700,
                      ),
                    ),
                    SizedBox(height: 2),
                    Text(
                      'Automated Tax Calendar, Rule 88A GST Wizard, Income Tax Notice Shield, WDV Fixed Assets & 44AD Optimizer.',
                      style: TextStyle(
                        fontSize: 12.5,
                        color: AppTheme.textSecondary,
                      ),
                    ),
                  ],
                ),
                OutlinedButton.icon(
                  onPressed: _refreshActive,
                  icon: const Icon(Icons.refresh, size: 16),
                  label: const Text('Refresh Hub'),
                ),
              ],
            ),
          ),
        ),
        const SizedBox(height: 14),
        SingleChildScrollView(
          scrollDirection: Axis.horizontal,
          child: SegmentedButton<int>(
            segments: [
              if (isGstCompany)
                ButtonSegment(
                  value: 0,
                  icon: Icon(Icons.calendar_month_outlined, size: 16),
                  label: Text('Tax Calendar'),
                ),
              ButtonSegment(
                value: 1,
                icon: Icon(Icons.receipt_long_outlined, size: 16),
                label: Text('GST Filing Wizard'),
              ),
              ButtonSegment(
                value: 2,
                icon: Icon(Icons.shield_outlined, size: 16),
                label: Text('Notice Shield'),
              ),
              ButtonSegment(
                value: 3,
                icon: Icon(Icons.precision_manufacturing_outlined, size: 16),
                label: Text('Fixed Assets'),
              ),
              ButtonSegment(
                value: 4,
                icon: Icon(Icons.calculate_outlined, size: 16),
                label: Text('Tax & 44AD Optimizer'),
              ),
            ],
            selected: {selectedSubView},
            onSelectionChanged: (s) => setState(() => _subView = s.first),
          ),
        ),
        const SizedBox(height: 16),
        if (_subView == 0) _buildTaxCalendar(),
        if (isGstCompany && _subView == 1) _buildGstWizard(),
        if (_subView == 2) _buildNoticeShield(),
        if (_subView == 3) _buildFixedAssets(),
        if (_subView == 4) _buildTaxOptimizer(),
      ],
    );
  }

  Widget _buildTaxCalendar() {
    final async = ref.watch(taxCalendarProvider);
    return async.when(
      data: (cal) {
        return Column(
          crossAxisAlignment: CrossAxisAlignment.start,
          children: [
            Wrap(
              spacing: 10,
              runSpacing: 8,
              crossAxisAlignment: WrapCrossAlignment.center,
              children: [
                Chip(label: Text('Registration: ${cal.registrationType}')),
                Chip(label: Text('As of: ${_fmtDate(cal.asOfDate)}')),
              ],
            ),
            const SizedBox(height: 12),
            if (cal.items.isEmpty)
              const Card(
                child: Padding(
                  padding: EdgeInsets.all(24),
                  child: Text('No upcoming tax deadlines found.'),
                ),
              )
            else
              ...cal.items.map((item) {
                final color = switch (item.status) {
                  'Overdue' => AppTheme.statusError,
                  'DueSoon' => AppTheme.statusWarning,
                  _ => AppTheme.statusSuccess,
                };
                return Card(
                  margin: const EdgeInsets.only(bottom: 10),
                  child: ListTile(
                    leading: CircleAvatar(
                      backgroundColor: color.withAlpha(25),
                      child: Icon(
                        item.status == 'Overdue'
                            ? Icons.error_outline
                            : Icons.event_available_outlined,
                        color: color,
                      ),
                    ),
                    title: Wrap(
                      spacing: 8,
                      crossAxisAlignment: WrapCrossAlignment.center,
                      children: [
                        Text(
                          item.title,
                          style: const TextStyle(fontWeight: FontWeight.w700),
                        ),
                        _StatusBadge(label: item.status, color: color),
                        _StatusBadge(
                          label: item.daysRemaining < 0
                              ? '${item.daysRemaining.abs()}d overdue'
                              : 'In ${item.daysRemaining}d',
                          color: color,
                        ),
                      ],
                    ),
                    subtitle: Padding(
                      padding: const EdgeInsets.only(top: 4),
                      child: Column(
                        crossAxisAlignment: CrossAxisAlignment.start,
                        children: [
                          Text(item.description),
                          const SizedBox(height: 3),
                          Text(
                            'Due: ${_fmtDate(item.dueDate)}  •  Penalty Guard: ${item.penaltyNote}',
                            style: const TextStyle(
                              fontSize: 11.5,
                              color: AppTheme.textSecondary,
                            ),
                          ),
                        ],
                      ),
                    ),
                    trailing: item.estimatedAmount > 0
                        ? Column(
                            mainAxisAlignment: MainAxisAlignment.center,
                            crossAxisAlignment: CrossAxisAlignment.end,
                            children: [
                              const Text(
                                'Est. Payable',
                                style: TextStyle(
                                  fontSize: 11,
                                  color: AppTheme.textSecondary,
                                ),
                              ),
                              Text(
                                _fmt(item.estimatedAmount),
                                style: const TextStyle(
                                  fontWeight: FontWeight.w800,
                                  fontSize: 15,
                                ),
                              ),
                            ],
                          )
                        : null,
                  ),
                );
              }),
          ],
        );
      },
      loading: () => const Center(
        child: Padding(
          padding: EdgeInsets.all(32),
          child: CircularProgressIndicator(strokeWidth: 2),
        ),
      ),
      error: (err, _) => _ErrorBanner(
        message: 'Failed to load Tax Calendar: $err',
        onRetry: () => ref.invalidate(taxCalendarProvider),
      ),
    );
  }

  Widget _buildGstWizard() {
    final async = ref.watch(gstWizardProvider(_gstPeriod));
    return Column(
      crossAxisAlignment: CrossAxisAlignment.start,
      children: [
        Wrap(
          spacing: 12,
          runSpacing: 8,
          crossAxisAlignment: WrapCrossAlignment.center,
          children: [
            DropdownButton<int>(
              value: _gstMonth,
              items: List.generate(
                12,
                (i) => DropdownMenuItem(
                  value: i + 1,
                  child: Text('Month ${i + 1}'),
                ),
              ),
              onChanged: (v) {
                if (v != null) setState(() => _gstMonth = v);
              },
            ),
            DropdownButton<int>(
              value: _gstYear,
              items: [2024, 2025, 2026, 2027, 2028]
                  .map((y) => DropdownMenuItem(value: y, child: Text('$y')))
                  .toList(),
              onChanged: (v) {
                if (v != null) setState(() => _gstYear = v);
              },
            ),
          ],
        ),
        const SizedBox(height: 12),
        async.when(
          data: (wiz) {
            final setOff = wiz.rule88aSetOff;
            return Column(
              crossAxisAlignment: CrossAxisAlignment.start,
              children: [
                // 1. PMT-06 Cash Challan Highlight Card
                Card(
                  color: AppTheme.primaryNavy,
                  child: Padding(
                    padding: const EdgeInsets.all(18),
                    child: Wrap(
                      spacing: 24,
                      runSpacing: 12,
                      alignment: WrapAlignment.spaceBetween,
                      crossAxisAlignment: WrapCrossAlignment.center,
                      children: [
                        Column(
                          crossAxisAlignment: CrossAxisAlignment.start,
                          children: [
                            const Text(
                              'PMT-06 Cash Challan Payable (Rule 88A Optimal)',
                              style: TextStyle(
                                color: Colors.white70,
                                fontSize: 12.5,
                                fontWeight: FontWeight.w600,
                              ),
                            ),
                            const SizedBox(height: 4),
                            Text(
                              _fmt(setOff.totalPmt06CashPayable),
                              style: const TextStyle(
                                color: Colors.white,
                                fontSize: 26,
                                fontWeight: FontWeight.w800,
                              ),
                            ),
                            Text(
                              'IGST: ${_fmt(setOff.pmt06CashIgst)}  •  CGST: ${_fmt(setOff.pmt06CashCgst)}  •  SGST: ${_fmt(setOff.pmt06CashSgst)}',
                              style: const TextStyle(
                                color: Colors.white70,
                                fontSize: 12,
                              ),
                            ),
                          ],
                        ),
                        Column(
                          crossAxisAlignment: CrossAxisAlignment.end,
                          children: [
                            Text(
                              'ITC Carry-Forward: ${_fmt(setOff.closingItcCarryForward)}',
                              style: const TextStyle(
                                color: Colors.greenAccent,
                                fontWeight: FontWeight.w700,
                              ),
                            ),
                            if (setOff.blockedItc175Total > 0)
                              Text(
                                'Sec 17(5) Blocked Excluded: ${_fmt(setOff.blockedItc175Total)}',
                                style: const TextStyle(
                                  color: Colors.amberAccent,
                                  fontSize: 12,
                                ),
                              ),
                          ],
                        ),
                      ],
                    ),
                  ),
                ),
                const SizedBox(height: 16),

                // 2. Rule 88A Cross-Utilization Table
                Card(
                  child: Padding(
                    padding: const EdgeInsets.all(16),
                    child: Column(
                      crossAxisAlignment: CrossAxisAlignment.start,
                      children: [
                        Text(
                          'Rule 88A Optimal ITC Set-Off Breakdown',
                          style: Theme.of(context).textTheme.titleMedium,
                        ),
                        const SizedBox(height: 10),
                        SingleChildScrollView(
                          scrollDirection: Axis.horizontal,
                          child: DataTable(
                            headingRowColor: WidgetStateProperty.all(
                              AppTheme.bgPage,
                            ),
                            columns: const [
                              DataColumn(label: Text('Tax Head')),
                              DataColumn(
                                label: Text('Output Liability'),
                                numeric: true,
                              ),
                              DataColumn(
                                label: Text('Paid by IGST'),
                                numeric: true,
                              ),
                              DataColumn(
                                label: Text('Paid by CGST'),
                                numeric: true,
                              ),
                              DataColumn(
                                label: Text('Paid by SGST'),
                                numeric: true,
                              ),
                              DataColumn(
                                label: Text('Cash (PMT-06)'),
                                numeric: true,
                              ),
                              DataColumn(
                                label: Text('Closing ITC'),
                                numeric: true,
                              ),
                            ],
                            rows: setOff.rows
                                .map(
                                  (r) => DataRow(
                                    cells: [
                                      DataCell(
                                        Text(
                                          r.taxHead,
                                          style: const TextStyle(
                                            fontWeight: FontWeight.w700,
                                          ),
                                        ),
                                      ),
                                      DataCell(Text(_fmt(r.outwardLiability))),
                                      DataCell(Text(_fmt(r.paidByIgst))),
                                      DataCell(Text(_fmt(r.paidByCgst))),
                                      DataCell(Text(_fmt(r.paidBySgst))),
                                      DataCell(
                                        Text(
                                          _fmt(r.cashPayablePmt06),
                                          style: const TextStyle(
                                            fontWeight: FontWeight.w700,
                                          ),
                                        ),
                                      ),
                                      DataCell(
                                        Text(_fmt(r.closingItcCarryForward)),
                                      ),
                                    ],
                                  ),
                                )
                                .toList(),
                          ),
                        ),
                      ],
                    ),
                  ),
                ),
                const SizedBox(height: 16),

                // 3. Pre-Filing Checks
                Card(
                  child: Padding(
                    padding: const EdgeInsets.all(16),
                    child: Column(
                      crossAxisAlignment: CrossAxisAlignment.start,
                      children: [
                        Text(
                          'Pre-Filing Error Checks',
                          style: Theme.of(context).textTheme.titleMedium,
                        ),
                        const SizedBox(height: 10),
                        ...wiz.preFilingChecks.map((c) {
                          final color = c.severity == 'Error'
                              ? AppTheme.statusError
                              : (c.severity == 'Warning'
                                    ? AppTheme.statusWarning
                                    : AppTheme.statusSuccess);
                          return ListTile(
                            contentPadding: EdgeInsets.zero,
                            leading: Icon(
                              c.severity == 'Pass'
                                  ? Icons.check_circle_outline
                                  : Icons.warning_amber_rounded,
                              color: color,
                            ),
                            title: Text(
                              c.title,
                              style: const TextStyle(
                                fontWeight: FontWeight.w600,
                              ),
                            ),
                            subtitle: Text(
                              c.references.isEmpty
                                  ? c.message
                                  : '${c.message}\n${c.references.take(5).join(' • ')}',
                            ),
                            trailing: _StatusBadge(
                              label: c.severity,
                              color: color,
                            ),
                          );
                        }),
                      ],
                    ),
                  ),
                ),
                const SizedBox(height: 16),

                // 4. Section 17(5) Blocked ITC Flags
                Card(
                  child: Padding(
                    padding: const EdgeInsets.all(16),
                    child: Column(
                      crossAxisAlignment: CrossAxisAlignment.start,
                      children: [
                        Text(
                          'Section 17(5) Blocked ITC Scan',
                          style: Theme.of(context).textTheme.titleMedium,
                        ),
                        const SizedBox(height: 8),
                        if (wiz.blockedItcFlags.isEmpty)
                          const Text(
                            'No blocked Sec 17(5) expenses (food, hotel, personal, car repair, gift, club) detected this month.',
                            style: TextStyle(color: AppTheme.statusSuccess),
                          )
                        else
                          ...wiz.blockedItcFlags.map(
                            (f) => ListTile(
                              contentPadding: EdgeInsets.zero,
                              leading: const Icon(
                                Icons.block,
                                color: AppTheme.statusWarning,
                              ),
                              title: Text(
                                '${f.documentNo}: ${f.description} (matched "${f.matchedKeyword}")',
                              ),
                              subtitle: Text(
                                '${f.sourceType}  •  ${_fmtDate(f.documentDate)}',
                              ),
                              trailing: f.flaggedTaxAmount > 0
                                  ? Text(
                                      _fmt(f.flaggedTaxAmount),
                                      style: const TextStyle(
                                        fontWeight: FontWeight.w700,
                                        color: AppTheme.statusWarning,
                                      ),
                                    )
                                  : null,
                            ),
                          ),
                      ],
                    ),
                  ),
                ),
              ],
            );
          },
          loading: () => const Center(
            child: Padding(
              padding: EdgeInsets.all(32),
              child: CircularProgressIndicator(strokeWidth: 2),
            ),
          ),
          error: (err, _) => _ErrorBanner(
            message: 'Failed to load GST Wizard: $err',
            onRetry: () => ref.invalidate(gstWizardProvider(_gstPeriod)),
          ),
        ),
      ],
    );
  }

  Widget _buildNoticeShield() {
    final async = ref.watch(noticeShieldProvider);
    return async.when(
      data: (shield) {
        final three = shield.threeWayGstCheck;
        final threeColor = three.status == 'Safe'
            ? AppTheme.statusSuccess
            : AppTheme.statusWarning;
        return Column(
          crossAxisAlignment: CrossAxisAlignment.start,
          children: [
            Wrap(
              spacing: 12,
              runSpacing: 8,
              children: [
                _StatusBadge(
                  label: 'Critical: ${shield.criticalCount}',
                  color: shield.criticalCount > 0
                      ? AppTheme.statusError
                      : AppTheme.statusSuccess,
                ),
                _StatusBadge(
                  label: 'Warnings: ${shield.warningCount}',
                  color: shield.warningCount > 0
                      ? AppTheme.statusWarning
                      : AppTheme.statusSuccess,
                ),
              ],
            ),
            const SizedBox(height: 12),
            Card(
              child: Padding(
                padding: const EdgeInsets.all(16),
                child: Column(
                  crossAxisAlignment: CrossAxisAlignment.start,
                  children: [
                    Row(
                      children: [
                        Icon(
                          three.status == 'Safe'
                              ? Icons.verified_user_outlined
                              : Icons.warning_amber_rounded,
                          color: threeColor,
                        ),
                        const SizedBox(width: 8),
                        Expanded(
                          child: Text(
                            '3-Way Outward GST Consistency (${three.month.toString().padLeft(2, '0')}/${three.year})',
                            style: Theme.of(context).textTheme.titleMedium,
                          ),
                        ),
                        _StatusBadge(label: three.status, color: threeColor),
                      ],
                    ),
                    const SizedBox(height: 8),
                    Text(three.message),
                    const SizedBox(height: 10),
                    Wrap(
                      spacing: 20,
                      runSpacing: 8,
                      children: [
                        Text('Sales Books GST: ${_fmt(three.salesBooksGst)}'),
                        Text('GSTR-1 Tax: ${_fmt(three.gstr1OutwardTax)}'),
                        Text('GSTR-3B Tax: ${_fmt(three.gstr3bOutwardTax)}'),
                        Text(
                          'Variance: ${_fmt(three.variance)}',
                          style: TextStyle(
                            fontWeight: FontWeight.w700,
                            color: threeColor,
                          ),
                        ),
                      ],
                    ),
                  ],
                ),
              ),
            ),
            const SizedBox(height: 14),
            if (shield.alerts.isEmpty)
              const Card(
                child: Padding(
                  padding: EdgeInsets.all(24),
                  child: Row(
                    children: [
                      Icon(
                        Icons.check_circle_outline,
                        color: AppTheme.statusSuccess,
                      ),
                      SizedBox(width: 10),
                      Expanded(
                        child: Text(
                          'Zero Sec 40A(3), Sec 269ST, or 3-Way GST notice triggers detected in this window.',
                        ),
                      ),
                    ],
                  ),
                ),
              )
            else
              ...shield.alerts.map((a) {
                final color = a.severity == 'Critical'
                    ? AppTheme.statusError
                    : AppTheme.statusWarning;
                return Card(
                  margin: const EdgeInsets.only(bottom: 10),
                  child: ListTile(
                    leading: Icon(Icons.gpp_maybe_outlined, color: color),
                    title: Wrap(
                      spacing: 8,
                      crossAxisAlignment: WrapCrossAlignment.center,
                      children: [
                        _StatusBadge(label: a.section, color: color),
                        Text(
                          a.title,
                          style: const TextStyle(fontWeight: FontWeight.w700),
                        ),
                      ],
                    ),
                    subtitle: Padding(
                      padding: const EdgeInsets.only(top: 4),
                      child: Text(
                        '${a.message}\nDoc: ${a.documentNo}  •  Date: ${_fmtDate(a.date)}',
                      ),
                    ),
                    trailing: Text(
                      _fmt(a.amount),
                      style: TextStyle(
                        fontWeight: FontWeight.w800,
                        fontSize: 15,
                        color: color,
                      ),
                    ),
                  ),
                );
              }),
          ],
        );
      },
      loading: () => const Center(
        child: Padding(
          padding: EdgeInsets.all(32),
          child: CircularProgressIndicator(strokeWidth: 2),
        ),
      ),
      error: (err, _) => _ErrorBanner(
        message: 'Failed to load Notice Shield: $err',
        onRetry: () => ref.invalidate(noticeShieldProvider),
      ),
    );
  }

  Widget _buildFixedAssets() {
    final async = ref.watch(fixedAssetsProvider);
    return Column(
      crossAxisAlignment: CrossAxisAlignment.start,
      children: [
        Wrap(
          spacing: 12,
          runSpacing: 8,
          children: [
            ElevatedButton.icon(
              onPressed: _openAddFixedAssetDialog,
              icon: const Icon(Icons.add, size: 18),
              label: const Text('Add Asset'),
            ),
            OutlinedButton.icon(
              onPressed: _postingDepreciation ? null : _postDepreciation,
              icon: _postingDepreciation
                  ? const SizedBox(
                      width: 14,
                      height: 14,
                      child: CircularProgressIndicator(strokeWidth: 2),
                    )
                  : const Icon(Icons.auto_fix_high_outlined, size: 18),
              label: const Text('Post FY WDV Depreciation'),
            ),
          ],
        ),
        const SizedBox(height: 14),
        async.when(
          data: (assets) {
            if (assets.isEmpty) {
              return const Card(
                child: Padding(
                  padding: EdgeInsets.all(24),
                  child: Text(
                    'No fixed assets added yet. Click "Add Asset" or use Smart Entry → Bought Fixed Asset.',
                  ),
                ),
              );
            }
            return Card(
              child: SingleChildScrollView(
                scrollDirection: Axis.horizontal,
                child: DataTable(
                  headingRowColor: WidgetStateProperty.all(AppTheme.bgPage),
                  columns: const [
                    DataColumn(label: Text('Asset Name')),
                    DataColumn(label: Text('Block')),
                    DataColumn(label: Text('Rate %'), numeric: true),
                    DataColumn(label: Text('Purchase Date')),
                    DataColumn(label: Text('Cost'), numeric: true),
                    DataColumn(label: Text('Acc. Dep.'), numeric: true),
                    DataColumn(label: Text('Current WDV'), numeric: true),
                    DataColumn(label: Text('Action')),
                  ],
                  rows: assets
                      .map(
                        (a) => DataRow(
                          cells: [
                            DataCell(
                              Text(
                                a.assetName,
                                style: const TextStyle(
                                  fontWeight: FontWeight.w600,
                                ),
                              ),
                            ),
                            DataCell(Text(a.assetBlock)),
                            DataCell(
                              Text('${a.depreciationRate.toStringAsFixed(0)}%'),
                            ),
                            DataCell(Text(_fmtDate(a.purchaseDate))),
                            DataCell(Text(_fmt(a.purchaseCost))),
                            DataCell(Text(_fmt(a.accumulatedDepreciation))),
                            DataCell(
                              Text(
                                _fmt(a.writtenDownValue),
                                style: const TextStyle(
                                  fontWeight: FontWeight.w700,
                                  color: AppTheme.primaryBlue,
                                ),
                              ),
                            ),
                            DataCell(
                              IconButton(
                                tooltip: 'Delete Asset',
                                icon: const Icon(
                                  Icons.delete_outline,
                                  size: 18,
                                  color: AppTheme.statusError,
                                ),
                                onPressed: () => _deleteAsset(a),
                              ),
                            ),
                          ],
                        ),
                      )
                      .toList(),
                ),
              ),
            );
          },
          loading: () => const Center(
            child: Padding(
              padding: EdgeInsets.all(32),
              child: CircularProgressIndicator(strokeWidth: 2),
            ),
          ),
          error: (err, _) => _ErrorBanner(
            message: 'Failed to load Fixed Assets: $err',
            onRetry: () => ref.invalidate(fixedAssetsProvider),
          ),
        ),
      ],
    );
  }

  Widget _buildTaxOptimizer() {
    final async = ref.watch(incomeTaxOptimizerProvider(_optFilter));
    return Column(
      crossAxisAlignment: CrossAxisAlignment.start,
      children: [
        Card(
          child: Padding(
            padding: const EdgeInsets.all(14),
            child: FocusTraversalGroup(
              policy: WidgetOrderTraversalPolicy(),
              child: Wrap(
                spacing: 12,
                runSpacing: 10,
                crossAxisAlignment: WrapCrossAlignment.center,
                children: [
                  SizedBox(
                    width: 190,
                    child: TextFormField(
                      controller: _ded80CCtrl,
                      decoration: const InputDecoration(
                        labelText: '80C Deductions (max 1.5L)',
                        isDense: true,
                      ),
                      keyboardType: const TextInputType.numberWithOptions(
                        decimal: true,
                      ),
                    ),
                  ),
                  SizedBox(
                    width: 180,
                    child: TextFormField(
                      controller: _ded80DCtrl,
                      decoration: const InputDecoration(
                        labelText: '80D Health Insurance',
                        isDense: true,
                      ),
                      keyboardType: const TextInputType.numberWithOptions(
                        decimal: true,
                      ),
                    ),
                  ),
                  ElevatedButton.icon(
                    onPressed: () {
                      setState(() {
                        _applied80C =
                            double.tryParse(_ded80CCtrl.text.trim()) ?? 0;
                        _applied80D =
                            double.tryParse(_ded80DCtrl.text.trim()) ?? 0;
                      });
                    },
                    icon: const Icon(Icons.calculate_outlined, size: 16),
                    label: const Text('Recalculate Tax'),
                  ),
                ],
              ),
            ),
          ),
        ),
        const SizedBox(height: 14),
        async.when(
          data: (opt) {
            return Column(
              crossAxisAlignment: CrossAxisAlignment.start,
              children: [
                Card(
                  color: AppTheme.primaryNavy,
                  child: Padding(
                    padding: const EdgeInsets.all(18),
                    child: Wrap(
                      spacing: 24,
                      runSpacing: 12,
                      alignment: WrapAlignment.spaceBetween,
                      crossAxisAlignment: WrapCrossAlignment.center,
                      children: [
                        Column(
                          crossAxisAlignment: CrossAxisAlignment.start,
                          children: [
                            const Text(
                              'Recommended Lowest Legal Tax Option',
                              style: TextStyle(
                                color: Colors.white70,
                                fontSize: 12.5,
                                fontWeight: FontWeight.w600,
                              ),
                            ),
                            const SizedBox(height: 4),
                            Text(
                              opt.recommendedStrategy,
                              style: const TextStyle(
                                color: Colors.white,
                                fontSize: 20,
                                fontWeight: FontWeight.w800,
                              ),
                            ),
                            Text(
                              'FY ${opt.financialYearName}  •  Turnover: ${_fmt(opt.totalTurnover)} (Digital: ${_fmt(opt.digitalBankTurnover)}, Cash: ${_fmt(opt.cashTurnover)})',
                              style: const TextStyle(
                                color: Colors.white70,
                                fontSize: 12,
                              ),
                            ),
                          ],
                        ),
                        Column(
                          crossAxisAlignment: CrossAxisAlignment.end,
                          children: [
                            Text(
                              'Est. Tax: ${_fmt(opt.lowestTaxPayable)}',
                              style: const TextStyle(
                                color: Colors.greenAccent,
                                fontSize: 18,
                                fontWeight: FontWeight.w800,
                              ),
                            ),
                            Text(
                              'Saves ${_fmt(opt.taxSavings)} vs highest slab option',
                              style: const TextStyle(
                                color: Colors.amberAccent,
                                fontSize: 12,
                              ),
                            ),
                          ],
                        ),
                      ],
                    ),
                  ),
                ),
                const SizedBox(height: 14),
                Wrap(
                  spacing: 12,
                  runSpacing: 12,
                  children: [
                    _TaxCompareCard(
                      title: 'Regular Books + New Regime',
                      profitLabel: 'Book Profit: ${_fmt(opt.bookNetProfit)}',
                      tax: opt.taxRegularNewRegime,
                      recommended:
                          opt.recommendedStrategy ==
                          'Regular Books + New Regime',
                    ),
                    _TaxCompareCard(
                      title: 'Regular Books + Old Regime',
                      profitLabel: 'Book Profit: ${_fmt(opt.bookNetProfit)}',
                      tax: opt.taxRegularOldRegime,
                      recommended:
                          opt.recommendedStrategy ==
                          'Regular Books + Old Regime',
                    ),
                    _TaxCompareCard(
                      title: 'Section 44AD + New Regime',
                      profitLabel: opt.is44AdEligible
                          ? '44AD Profit (6%/8%): ${_fmt(opt.presumptive44AdProfit)}'
                          : (opt.ineligibilityReason ?? 'Ineligible'),
                      tax: opt.tax44AdNewRegime,
                      recommended:
                          opt.recommendedStrategy ==
                          'Section 44AD + New Regime',
                    ),
                    _TaxCompareCard(
                      title: 'Section 44AD + Old Regime',
                      profitLabel: opt.is44AdEligible
                          ? '44AD Profit (6%/8%): ${_fmt(opt.presumptive44AdProfit)}'
                          : (opt.ineligibilityReason ?? 'Ineligible'),
                      tax: opt.tax44AdOldRegime,
                      recommended:
                          opt.recommendedStrategy ==
                          'Section 44AD + Old Regime',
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
                          'Advance Tax Challan 280 Quarterly Schedule',
                          style: Theme.of(context).textTheme.titleMedium,
                        ),
                        const SizedBox(height: 10),
                        SingleChildScrollView(
                          scrollDirection: Axis.horizontal,
                          child: DataTable(
                            headingRowColor: WidgetStateProperty.all(
                              AppTheme.bgPage,
                            ),
                            columns: const [
                              DataColumn(label: Text('Quarter')),
                              DataColumn(label: Text('Due Date')),
                              DataColumn(
                                label: Text('Cumulative %'),
                                numeric: true,
                              ),
                              DataColumn(
                                label: Text('Cumulative Tax'),
                                numeric: true,
                              ),
                              DataColumn(
                                label: Text('Installment'),
                                numeric: true,
                              ),
                            ],
                            rows: opt.advanceTaxSchedule
                                .map(
                                  (s) => DataRow(
                                    cells: [
                                      DataCell(
                                        Text(
                                          s.quarter,
                                          style: const TextStyle(
                                            fontWeight: FontWeight.w700,
                                          ),
                                        ),
                                      ),
                                      DataCell(Text(_fmtDate(s.dueDate))),
                                      DataCell(
                                        Text(
                                          '${s.cumulativePercent.toStringAsFixed(0)}%',
                                        ),
                                      ),
                                      DataCell(Text(_fmt(s.cumulativeTaxDue))),
                                      DataCell(
                                        Text(
                                          _fmt(s.installmentAmount),
                                          style: const TextStyle(
                                            fontWeight: FontWeight.w700,
                                          ),
                                        ),
                                      ),
                                    ],
                                  ),
                                )
                                .toList(),
                          ),
                        ),
                      ],
                    ),
                  ),
                ),
              ],
            );
          },
          loading: () => const Center(
            child: Padding(
              padding: EdgeInsets.all(32),
              child: CircularProgressIndicator(strokeWidth: 2),
            ),
          ),
          error: (err, _) => _ErrorBanner(
            message: 'Failed to load Income Tax Optimizer: $err',
            onRetry: () =>
                ref.invalidate(incomeTaxOptimizerProvider(_optFilter)),
          ),
        ),
      ],
    );
  }
}

class _AddFixedAssetDialog extends ConsumerStatefulWidget {
  const _AddFixedAssetDialog();

  @override
  ConsumerState<_AddFixedAssetDialog> createState() =>
      _AddFixedAssetDialogState();
}

class _AddFixedAssetDialogState extends ConsumerState<_AddFixedAssetDialog> {
  final _formKey = GlobalKey<FormState>();
  final _nameCtrl = TextEditingController();
  final _costCtrl = TextEditingController();
  String _block = 'PlantMachinery15';
  DateTime _purchaseDate = DateTime.now();
  bool _postEntry = true;
  int? _paidFromAccountId;
  bool _saving = false;

  @override
  void dispose() {
    _nameCtrl.dispose();
    _costCtrl.dispose();
    super.dispose();
  }

  Future<void> _submit() async {
    if (_saving || !_formKey.currentState!.validate()) return;
    setState(() => _saving = true);

    final auth = ref.read(authNotifierProvider);
    final companyId =
        auth.activeContext?.company.id ?? auth.user?.companyId ?? 1;
    final fyId = (auth.activeContext?.financialYear['id'] as num?)?.toInt();

    try {
      await ref
          .read(complianceRepositoryProvider)
          .createFixedAsset(
            companyId,
            FixedAssetCreateDto(
              assetName: _nameCtrl.text.trim(),
              assetBlock: _block,
              purchaseDate: _purchaseDate,
              purchaseCost: double.parse(_costCtrl.text.trim()),
              postAccountingEntry: _postEntry,
              paidFromAccountId: _paidFromAccountId,
              financialYearId: fyId,
            ),
          );
      if (!mounted) return;
      Navigator.of(context).pop(true);
    } catch (e) {
      if (!mounted) return;
      setState(() => _saving = false);
      ScaffoldMessenger.of(context).showSnackBar(
        SnackBar(
          backgroundColor: AppTheme.statusError,
          content: Text('Save asset failed: $e'),
        ),
      );
    }
  }

  @override
  Widget build(BuildContext context) {
    final accounts =
        ref.watch(accountsListProvider).asData?.value ?? const <AccountDto>[];
    final cashBankAccounts = accounts.where((a) {
      final g = a.accountGroup.toLowerCase();
      return g.contains('cash') || g.contains('bank');
    }).toList();

    return CallbackShortcuts(
      bindings: <ShortcutActivator, VoidCallback>{
        const SingleActivator(LogicalKeyboardKey.escape): () {
          if (!_saving) Navigator.of(context).pop(false);
        },
        const SingleActivator(LogicalKeyboardKey.enter, control: true): _submit,
        const SingleActivator(LogicalKeyboardKey.enter, meta: true): _submit,
        const SingleActivator(LogicalKeyboardKey.keyS, control: true): _submit,
        const SingleActivator(LogicalKeyboardKey.keyS, meta: true): _submit,
      },
      child: AlertDialog(
        titlePadding: const EdgeInsets.fromLTRB(24, 18, 16, 8),
        title: Row(
          children: [
            const Expanded(child: Text('Add Fixed Asset')),
            ExcludeFocus(
              child: IconButton(
                tooltip: 'Close',
                onPressed: _saving
                    ? null
                    : () => Navigator.of(context).pop(false),
                icon: const Icon(Icons.close, size: 20),
              ),
            ),
          ],
        ),
        content: SizedBox(
          width: 480,
          child: FocusTraversalGroup(
            policy: WidgetOrderTraversalPolicy(),
            child: Form(
              key: _formKey,
              child: Column(
                mainAxisSize: MainAxisSize.min,
                children: [
                  TextFormField(
                    controller: _nameCtrl,
                    autofocus: true,
                    decoration: const InputDecoration(
                      labelText: 'Asset Name *',
                    ),
                    validator: (v) =>
                        (v == null || v.trim().isEmpty) ? 'Required' : null,
                  ),
                  const SizedBox(height: 12),
                  DropdownButtonFormField<String>(
                    initialValue: _block,
                    decoration: const InputDecoration(
                      labelText: 'Asset Block (WDV %)',
                    ),
                    items: const [
                      DropdownMenuItem(
                        value: 'PlantMachinery15',
                        child: Text('Plant & Machinery (15%)'),
                      ),
                      DropdownMenuItem(
                        value: 'Computers40',
                        child: Text('Computers & Software (40%)'),
                      ),
                      DropdownMenuItem(
                        value: 'Furniture10',
                        child: Text('Furniture & Fixtures (10%)'),
                      ),
                      DropdownMenuItem(
                        value: 'Buildings10',
                        child: Text('Buildings (10%)'),
                      ),
                    ],
                    onChanged: (v) =>
                        setState(() => _block = v ?? 'PlantMachinery15'),
                  ),
                  const SizedBox(height: 12),
                  Row(
                    children: [
                      Expanded(
                        child: TextFormField(
                          controller: _costCtrl,
                          decoration: const InputDecoration(
                            labelText: 'Purchase Cost (₹) *',
                          ),
                          keyboardType: const TextInputType.numberWithOptions(
                            decimal: true,
                          ),
                          validator: (v) =>
                              ((double.tryParse((v ?? '').trim()) ?? 0) <= 0)
                              ? 'Enter cost > 0'
                              : null,
                        ),
                      ),
                      const SizedBox(width: 12),
                      Expanded(
                        child: SmartDateField(
                          label: 'Purchase Date',
                          value: _purchaseDate,
                          firstDate: DateTime(2015),
                          lastDate: DateTime(2035),
                          onChanged: (d) {
                            if (d != null) setState(() => _purchaseDate = d);
                          },
                        ),
                      ),
                    ],
                  ),
                  const SizedBox(height: 10),
                  CheckboxListTile(
                    contentPadding: EdgeInsets.zero,
                    value: _postEntry,
                    onChanged: (v) => setState(() => _postEntry = v ?? true),
                    title: const Text(
                      'Post Dr Fixed Assets / Cr Cash-Bank journal entry',
                      style: TextStyle(fontSize: 13),
                    ),
                  ),
                  if (_postEntry && cashBankAccounts.isNotEmpty)
                    DropdownButtonFormField<int>(
                      isExpanded: true,
                      initialValue: _paidFromAccountId,
                      decoration: const InputDecoration(
                        labelText: 'Paid From (Cash / Bank)',
                      ),
                      items: cashBankAccounts
                          .map(
                            (a) => DropdownMenuItem(
                              value: a.id,
                              child: Text(a.accountName),
                            ),
                          )
                          .toList(),
                      onChanged: (v) => setState(() => _paidFromAccountId = v),
                    ),
                ],
              ),
            ),
          ),
        ),
        actions: [
          TextButton(
            onPressed: _saving ? null : () => Navigator.of(context).pop(false),
            child: const Text('Cancel'),
          ),
          ShortcutTooltip.fromId(
            shortcutId: 'vouchers.save',
            fallbackLabel: 'Save Asset',
            child: ElevatedButton(
              onPressed: _saving ? null : _submit,
              child: _saving
                  ? const SizedBox(
                      width: 16,
                      height: 16,
                      child: CircularProgressIndicator(
                        strokeWidth: 2,
                        color: Colors.white,
                      ),
                    )
                  : const Text('Save Asset'),
            ),
          ),
        ],
      ),
    );
  }
}

class _StatusBadge extends StatelessWidget {
  const _StatusBadge({required this.label, required this.color});
  final String label;
  final Color color;

  @override
  Widget build(BuildContext context) {
    return Container(
      padding: const EdgeInsets.symmetric(horizontal: 8, vertical: 3),
      decoration: BoxDecoration(
        color: color.withAlpha(24),
        borderRadius: BorderRadius.circular(12),
        border: Border.all(color: color.withAlpha(90)),
      ),
      child: Text(
        label,
        style: TextStyle(
          fontSize: 11,
          fontWeight: FontWeight.w700,
          color: color,
        ),
      ),
    );
  }
}

class _TaxCompareCard extends StatelessWidget {
  const _TaxCompareCard({
    required this.title,
    required this.profitLabel,
    required this.tax,
    required this.recommended,
  });

  final String title;
  final String profitLabel;
  final double tax;
  final bool recommended;

  @override
  Widget build(BuildContext context) {
    return SizedBox(
      width: 280,
      child: Card(
        shape: RoundedRectangleBorder(
          borderRadius: BorderRadius.circular(12),
          side: BorderSide(
            color: recommended ? AppTheme.statusSuccess : AppTheme.borderColor,
            width: recommended ? 2 : 1,
          ),
        ),
        child: Padding(
          padding: const EdgeInsets.all(14),
          child: Column(
            crossAxisAlignment: CrossAxisAlignment.start,
            children: [
              Row(
                children: [
                  Expanded(
                    child: Text(
                      title,
                      style: const TextStyle(
                        fontWeight: FontWeight.w700,
                        fontSize: 13.5,
                      ),
                    ),
                  ),
                  if (recommended)
                    const _StatusBadge(
                      label: 'BEST',
                      color: AppTheme.statusSuccess,
                    ),
                ],
              ),
              const SizedBox(height: 6),
              Text(
                profitLabel,
                style: const TextStyle(
                  fontSize: 12,
                  color: AppTheme.textSecondary,
                ),
              ),
              const SizedBox(height: 8),
              Text(
                '₹${tax.toStringAsFixed(2)}',
                style: TextStyle(
                  fontSize: 19,
                  fontWeight: FontWeight.w800,
                  color: recommended
                      ? AppTheme.statusSuccess
                      : AppTheme.textPrimary,
                ),
              ),
            ],
          ),
        ),
      ),
    );
  }
}

class _ErrorBanner extends StatelessWidget {
  const _ErrorBanner({required this.message, required this.onRetry});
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
