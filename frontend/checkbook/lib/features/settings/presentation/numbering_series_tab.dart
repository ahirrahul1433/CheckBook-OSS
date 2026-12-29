import 'package:flutter_riverpod/flutter_riverpod.dart';
import 'package:material_ui/material_ui.dart';
import '../../../app/theme/theme.dart';
import '../../../core/l10n/app_strings.dart';
import '../../../core/widgets/audit_tick_widgets.dart';
import '../../auth/presentation/auth_notifier.dart';
import '../data/settings_repository.dart';

class NumberingSeriesTab extends ConsumerWidget {
  const NumberingSeriesTab({super.key});

  @override
  Widget build(BuildContext context, WidgetRef ref) {
    final seriesAsync = ref.watch(numberingSeriesProvider);
    final historyAsync = ref.watch(numberingHistoryProvider);
    final userRole = ref.watch(authNotifierProvider).user?.role;
    final isAdmin = AuditPermissionHelper.isAdminOrSuperAdmin(userRole);

    return Column(
      crossAxisAlignment: CrossAxisAlignment.start,
      children: [
        if (!isAdmin)
          Container(
            width: double.infinity,
            margin: const EdgeInsets.only(bottom: 16),
            padding: const EdgeInsets.all(12),
            decoration: BoxDecoration(
              color: AppTheme.statusWarning.withValues(alpha: 0.1),
              borderRadius: BorderRadius.circular(8),
              border: Border.all(
                  color: AppTheme.statusWarning.withValues(alpha: 0.4)),
            ),
            child: const Row(
              children: [
                Icon(Icons.lock_outline,
                    size: 18, color: AppTheme.statusWarning),
                SizedBox(width: 8),
                Expanded(
                  child: Text(
                    'Only Admin or SuperAdmin can modify numbering series configuration. Current view is read-only.',
                  ),
                ),
              ],
            ),
          ),
        seriesAsync.when(
          loading: () => const Card(
            child: Padding(
              padding: EdgeInsets.all(32),
              child: Center(child: CircularProgressIndicator(strokeWidth: 2)),
            ),
          ),
          error: (err, _) => Card(
            child: Padding(
              padding: const EdgeInsets.all(20),
              child: Row(
                children: [
                  const Icon(Icons.error_outline, color: AppTheme.statusError),
                  const SizedBox(width: 12),
                  Expanded(child: Text('Failed to load numbering series: $err')),
                  OutlinedButton(
                    onPressed: () => ref.invalidate(numberingSeriesProvider),
                    child: const Text('Retry'),
                  ),
                ],
              ),
            ),
          ),
          data: (list) {
            final txSeries = list.where((s) => !s.isMasterCode).toList();
            final masterSeries = list.where((s) => s.isMasterCode).toList();
            return Column(
              crossAxisAlignment: CrossAxisAlignment.start,
              children: [
                _SeriesSectionCard(
                  title: '${ref.watch(appStringsProvider).numberingSeriesTitle} (8)',
                  subtitle:
                      'Configure prefix, separator (/ or -), financial year code (e.g. 26-27), digit padding (2–8), and starting number.',
                  series: txSeries,
                  isAdmin: isAdmin,
                ),
                const SizedBox(height: 16),
                _SeriesSectionCard(
                  title: 'Master Code Numbering Series (2)',
                  subtitle:
                      'Auto-generated Product Codes and Account Codes (optional override per record; duplicates blocked).',
                  series: masterSeries,
                  isAdmin: isAdmin,
                ),
              ],
            );
          },
        ),
        const SizedBox(height: 16),
        Card(
          child: Padding(
            padding: const EdgeInsets.all(AppTheme.cardPadding),
            child: Column(
              crossAxisAlignment: CrossAxisAlignment.start,
              children: [
                Row(
                  children: [
                    const Icon(Icons.history,
                        size: 20, color: AppTheme.primaryBlue),
                    const SizedBox(width: 8),
                    Text('Numbering & Renumbering History',
                        style: Theme.of(context).textTheme.titleMedium),
                    const Spacer(),
                    IconButton(
                      tooltip: 'Refresh History',
                      icon: const Icon(Icons.refresh, size: 18),
                      onPressed: () => ref.invalidate(numberingHistoryProvider),
                    ),
                  ],
                ),
                const Divider(height: 20),
                historyAsync.when(
                  loading: () => const Padding(
                    padding: EdgeInsets.all(16),
                    child: Center(
                        child: CircularProgressIndicator(strokeWidth: 2)),
                  ),
                  error: (err, _) => Text('Failed to load history: $err'),
                  data: (rows) {
                    if (rows.isEmpty) {
                      return Padding(
                        padding: const EdgeInsets.symmetric(vertical: 12),
                        child: Text(
                          'No numbering or renumbering changes recorded yet.',
                          style: TextStyle(
                            color: Theme.of(context).textTheme.bodyMedium?.color ?? AppTheme.textSecondary,
                          ),
                        ),
                      );
                    }
                    return SingleChildScrollView(
                      scrollDirection: Axis.horizontal,
                      child: DataTable(
                        headingRowColor: WidgetStateProperty.all(
                          Theme.of(context).brightness == Brightness.dark
                              ? const Color(0xFF1E293B)
                              : Theme.of(context).scaffoldBackgroundColor,
                        ),
                        columns: const [
                          DataColumn(label: Text('Timestamp (IST)')),
                          DataColumn(label: Text('User')),
                          DataColumn(label: Text('Action')),
                          DataColumn(label: Text('Old')),
                          DataColumn(label: Text('New')),
                          DataColumn(label: Text('Reason')),
                        ],
                        rows: rows.map((h) {
                          return DataRow(cells: [
                            DataCell(Text(AuditPermissionHelper.formatIstDateTime(
                                h.timestamp))),
                            DataCell(Text(h.username)),
                            DataCell(Text(h.action,
                                style: const TextStyle(
                                    fontWeight: FontWeight.w600))),
                            DataCell(Text(h.oldValue ?? '—')),
                            DataCell(Text(h.newValue ?? '—')),
                            DataCell(Text(h.reason ?? '—')),
                          ]);
                        }).toList(),
                      ),
                    );
                  },
                ),
              ],
            ),
          ),
        ),
      ],
    );
  }
}

class _SeriesSectionCard extends StatelessWidget {
  const _SeriesSectionCard({
    required this.title,
    required this.subtitle,
    required this.series,
    required this.isAdmin,
  });

  final String title;
  final String subtitle;
  final List<NumberingSeriesDto> series;
  final bool isAdmin;

  @override
  Widget build(BuildContext context) {
    return Card(
      child: Padding(
        padding: const EdgeInsets.all(AppTheme.cardPadding),
        child: Column(
          crossAxisAlignment: CrossAxisAlignment.start,
          children: [
            Text(title, style: Theme.of(context).textTheme.titleMedium),
            const SizedBox(height: 4),
            Text(subtitle, style: Theme.of(context).textTheme.bodySmall),
            const Divider(height: 20),
            ...series.map((s) => _SeriesRowEditor(series: s, isAdmin: isAdmin)),
          ],
        ),
      ),
    );
  }
}

class _SeriesRowEditor extends ConsumerStatefulWidget {
  const _SeriesRowEditor({required this.series, required this.isAdmin});

  final NumberingSeriesDto series;
  final bool isAdmin;

  @override
  ConsumerState<_SeriesRowEditor> createState() => _SeriesRowEditorState();
}

class _SeriesRowEditorState extends ConsumerState<_SeriesRowEditor> {
  late final TextEditingController _prefixCtrl;
  late final TextEditingController _startCtrl;
  late String _separator;
  late bool _includeFy;
  late int _paddingLength;
  bool _saving = false;

  @override
  void initState() {
    super.initState();
    _prefixCtrl = TextEditingController(text: widget.series.prefix);
    _startCtrl =
        TextEditingController(text: widget.series.startingNumber.toString());
    _separator = widget.series.separator == '-' ? '-' : '/';
    _includeFy = widget.series.includeFinancialYear;
    _paddingLength = widget.series.paddingLength.clamp(2, 8);
  }

  @override
  void didUpdateWidget(covariant _SeriesRowEditor oldWidget) {
    super.didUpdateWidget(oldWidget);
    if (oldWidget.series.prefix != widget.series.prefix ||
        oldWidget.series.startingNumber != widget.series.startingNumber ||
        oldWidget.series.separator != widget.series.separator ||
        oldWidget.series.includeFinancialYear !=
            widget.series.includeFinancialYear ||
        oldWidget.series.paddingLength != widget.series.paddingLength) {
      _prefixCtrl.text = widget.series.prefix;
      _startCtrl.text = widget.series.startingNumber.toString();
      _separator = widget.series.separator == '-' ? '-' : '/';
      _includeFy = widget.series.includeFinancialYear;
      _paddingLength = widget.series.paddingLength.clamp(2, 8);
    }
  }

  @override
  void dispose() {
    _prefixCtrl.dispose();
    _startCtrl.dispose();
    super.dispose();
  }

  String _computePreview() {
    final prefix = _prefixCtrl.text.trim();
    final start = int.tryParse(_startCtrl.text.trim()) ?? 1;
    final nextSeq = (widget.series.lastNumber + 1) > start
        ? (widget.series.lastNumber + 1)
        : start;
    final seqStr = nextSeq.toString().padLeft(_paddingLength, '0');
    final parts = <String>[
      if (prefix.isNotEmpty) prefix,
      if (_includeFy) '26-27',
      seqStr,
    ];
    return parts.join(_separator);
  }

  Future<void> _save() async {
    final startNo = int.tryParse(_startCtrl.text.trim()) ?? 0;
    if (startNo < 1) {
      ScaffoldMessenger.of(context).showSnackBar(
        const SnackBar(
          backgroundColor: AppTheme.statusError,
          content: Text('Starting number must be at least 1.'),
        ),
      );
      return;
    }

    setState(() => _saving = true);
    try {
      await ref.read(settingsRepositoryProvider).updateNumberingSeries(
            documentType: widget.series.documentType,
            prefix: _prefixCtrl.text.trim(),
            separator: _separator,
            includeFinancialYear: _includeFy,
            paddingLength: _paddingLength,
            startingNumber: startNo,
          );
      if (!mounted) return;
      ref.invalidate(numberingSeriesProvider);
      ref.invalidate(numberingHistoryProvider);
      ScaffoldMessenger.of(context).showSnackBar(
        SnackBar(
          backgroundColor: AppTheme.statusSuccess,
          content: Text(
              '${widget.series.displayLabel} numbering updated (Next: ${_computePreview()}).'),
        ),
      );
    } catch (e) {
      if (!mounted) return;
      ScaffoldMessenger.of(context).showSnackBar(
        SnackBar(
          backgroundColor: AppTheme.statusError,
          content: Text('Failed to update numbering: $e'),
        ),
      );
    } finally {
      if (mounted) setState(() => _saving = false);
    }
  }

  @override
  Widget build(BuildContext context) {
    final preview = _computePreview();
    final theme = Theme.of(context);
    final isDark = theme.brightness == Brightness.dark;
    final borderCol = isDark ? AppTheme.darkBorder : theme.dividerColor;
    final secondaryTxt =
        theme.textTheme.bodyMedium?.color ?? AppTheme.textSecondary;
    return Container(
      margin: const EdgeInsets.only(bottom: 12),
      padding: const EdgeInsets.all(12),
      decoration: BoxDecoration(
        color: theme.scaffoldBackgroundColor,
        borderRadius: BorderRadius.circular(8),
        border: Border.all(color: borderCol),
      ),
      child: Wrap(
        spacing: 12,
        runSpacing: 10,
        crossAxisAlignment: WrapCrossAlignment.center,
        children: [
          SizedBox(
            width: 170,
            child: Column(
              crossAxisAlignment: CrossAxisAlignment.start,
              children: [
                Text(
                  widget.series.displayLabel,
                  style: TextStyle(
                    fontWeight: FontWeight.w600,
                    color: theme.colorScheme.onSurface,
                  ),
                ),
                Text(
                  'Last: ${widget.series.lastNumber}',
                  style: TextStyle(fontSize: 11, color: secondaryTxt),
                ),
              ],
            ),
          ),
          SizedBox(
            width: 115,
            child: TextField(
              controller: _prefixCtrl,
              enabled: widget.isAdmin && !_saving,
              decoration: const InputDecoration(
                labelText: 'Prefix',
                isDense: true,
                border: OutlineInputBorder(),
              ),
              onChanged: (_) => setState(() {}),
            ),
          ),
          SizedBox(
            width: 90,
            child: DropdownButtonFormField<String>(
              initialValue: _separator,
              decoration: const InputDecoration(
                labelText: 'Sep',
                isDense: true,
                border: OutlineInputBorder(),
              ),
              items: const [
                DropdownMenuItem(value: '/', child: Text('/')),
                DropdownMenuItem(value: '-', child: Text('-')),
              ],
              onChanged: widget.isAdmin && !_saving
                  ? (v) {
                      if (v != null) setState(() => _separator = v);
                    }
                  : null,
            ),
          ),
          SizedBox(
            width: 95,
            child: DropdownButtonFormField<int>(
              initialValue: _paddingLength,
              decoration: const InputDecoration(
                labelText: 'Digits',
                isDense: true,
                border: OutlineInputBorder(),
              ),
              items: List.generate(
                7,
                (i) => DropdownMenuItem(value: i + 2, child: Text('${i + 2}')),
              ),
              onChanged: widget.isAdmin && !_saving
                  ? (v) {
                      if (v != null) setState(() => _paddingLength = v);
                    }
                  : null,
            ),
          ),
          SizedBox(
            width: 110,
            child: TextField(
              controller: _startCtrl,
              enabled: widget.isAdmin && !_saving,
              keyboardType: TextInputType.number,
              decoration: const InputDecoration(
                labelText: 'Start No',
                isDense: true,
                border: OutlineInputBorder(),
              ),
              onChanged: (_) => setState(() {}),
            ),
          ),
          Row(
            mainAxisSize: MainAxisSize.min,
            children: [
              const Text('Include FY', style: TextStyle(fontSize: 12)),
              Switch(
                value: _includeFy,
                onChanged: widget.isAdmin && !_saving
                    ? (v) => setState(() => _includeFy = v)
                    : null,
              ),
            ],
          ),
          Container(
            padding: const EdgeInsets.symmetric(horizontal: 10, vertical: 6),
            decoration: BoxDecoration(
              color: AppTheme.primaryBlue.withValues(alpha: 0.08),
              borderRadius: BorderRadius.circular(6),
              border: Border.all(
                  color: AppTheme.primaryBlue.withValues(alpha: 0.3)),
            ),
            child: Text(
              'Next: $preview',
              style: const TextStyle(
                fontWeight: FontWeight.w700,
                fontSize: 12,
                color: AppTheme.primaryBlue,
              ),
            ),
          ),
          if (widget.isAdmin)
            ElevatedButton(
              onPressed: _saving ? null : _save,
              child: _saving
                  ? const SizedBox(
                      width: 14,
                      height: 14,
                      child: CircularProgressIndicator(
                          strokeWidth: 2, color: Colors.white),
                    )
                  : const Text('Save'),
            ),
        ],
      ),
    );
  }
}
