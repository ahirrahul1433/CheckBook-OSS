import 'package:flutter/services.dart';
import 'package:flutter_riverpod/flutter_riverpod.dart';
import 'package:material_ui/material_ui.dart';
import '../../../app/theme/theme.dart';
import '../../../core/network/api_error.dart';
import '../../../core/network/tenant_request_guard.dart';
import '../../../core/shortcuts/app_shortcuts.dart';
import '../../../core/widgets/smart_date_field.dart';
import '../../auth/presentation/auth_notifier.dart';
import '../data/financial_year_repository.dart';
import '../domain/financial_year_models.dart';

String formatFyDate(DateTime d) =>
    '${d.day.toString().padLeft(2, '0')}/${d.month.toString().padLeft(2, '0')}/${d.year}';

String suggestFyName(DateTime start, DateTime end) {
  const months = [
    'Jan',
    'Feb',
    'Mar',
    'Apr',
    'May',
    'Jun',
    'Jul',
    'Aug',
    'Sep',
    'Oct',
    'Nov',
    'Dec',
  ];
  return '${months[start.month - 1]} ${start.year} - ${months[end.month - 1]} ${end.year}';
}

Future<void> showManageFinancialYearsDialog(BuildContext context) {
  return showDialog<void>(
    context: context,
    builder: (ctx) => Dialog(
      insetPadding: const EdgeInsets.all(24),
      child: ConstrainedBox(
        constraints: const BoxConstraints(maxWidth: 760, maxHeight: 580),
        child: Padding(
          padding: const EdgeInsets.all(AppTheme.cardPadding),
          child: Column(
            crossAxisAlignment: CrossAxisAlignment.stretch,
            children: [
              Row(
                mainAxisAlignment: MainAxisAlignment.spaceBetween,
                children: [
                  Text('Manage Financial Years',
                      style: Theme.of(context).textTheme.titleLarge),
                  IconButton(
                    icon: const Icon(Icons.close),
                    onPressed: () => Navigator.of(ctx).pop(),
                  ),
                ],
              ),
              const Divider(height: 20),
              const Expanded(
                child: SingleChildScrollView(
                  child: FinancialYearsSection(),
                ),
              ),
            ],
          ),
        ),
      ),
    ),
  );
}

class FinancialYearsSection extends ConsumerStatefulWidget {
  const FinancialYearsSection({super.key});

  @override
  ConsumerState<FinancialYearsSection> createState() =>
      _FinancialYearsSectionState();
}

class _FinancialYearsSectionState extends ConsumerState<FinancialYearsSection> {
  int? _activatingFyId;

  @override
  Widget build(BuildContext context) {
    final yearsAsync = ref.watch(financialYearsProvider);

    return CallbackShortcuts(
      bindings: {
        const SingleActivator(LogicalKeyboardKey.insert): () {
          final years = yearsAsync.asData?.value ?? const [];
          showDialog<void>(
            context: context,
            builder: (_) => _FinancialYearFormDialog(allYears: years),
          );
        },
      },
      child: Container(
        padding: const EdgeInsets.all(AppTheme.cardPadding),
        decoration: BoxDecoration(
          color: AppTheme.bgCard,
          borderRadius: BorderRadius.circular(AppTheme.radiusCard),
          border: Border.all(color: AppTheme.borderColor.withValues(alpha: 0.5)),
        ),
        child: Column(
          crossAxisAlignment: CrossAxisAlignment.stretch,
          children: [
          Wrap(
            spacing: 12,
            runSpacing: 8,
            alignment: WrapAlignment.spaceBetween,
            crossAxisAlignment: WrapCrossAlignment.center,
            children: [
              const Text(
                'Contiguous accounting periods for vouchers, invoices & GST.',
                style: TextStyle(fontSize: 13, color: AppTheme.textSecondary),
              ),
              ShortcutTooltip.fromId(
                shortcutId: 'fy.new',
                fallbackLabel: 'New Financial Year',
                child: ElevatedButton.icon(
                  style: ElevatedButton.styleFrom(
                      minimumSize: const Size(190, 40)),
                  onPressed: () async {
                    final years = yearsAsync.asData?.value ?? const [];
                    await showDialog<void>(
                      context: context,
                      builder: (_) => _FinancialYearFormDialog(allYears: years),
                    );
                  },
                  icon: const Icon(Icons.add, size: 18),
                  label: const Text('+ New Financial Year'),
                ),
              ),
            ],
          ),
          const Divider(height: 24),
          yearsAsync.when(
            data: (years) {
              if (years.isEmpty) {
                return const Padding(
                  padding: EdgeInsets.symmetric(vertical: 16),
                  child: Text(
                      'No Financial Years configured yet. Click "+ New Financial Year" to create your first custom period.'),
                );
              }
              return Column(
                children: years.map((fy) {
                  return Container(
                    margin: const EdgeInsets.only(bottom: 10),
                    padding: const EdgeInsets.symmetric(
                        horizontal: 14, vertical: 12),
                    decoration: BoxDecoration(
                      color: fy.isCurrent
                          ? AppTheme.primaryBlue.withAlpha(10)
                          : AppTheme.bgPage,
                      borderRadius: BorderRadius.circular(8),
                      border: Border.all(
                        color: fy.isCurrent
                            ? AppTheme.primaryBlue.withAlpha(80)
                            : AppTheme.borderColor,
                      ),
                    ),
                    child: Wrap(
                      spacing: 12,
                      runSpacing: 8,
                      alignment: WrapAlignment.spaceBetween,
                      crossAxisAlignment: WrapCrossAlignment.center,
                      children: [
                        Column(
                          crossAxisAlignment: CrossAxisAlignment.start,
                          children: [
                            Row(
                              mainAxisSize: MainAxisSize.min,
                              children: [
                                Text(
                                  fy.yearName,
                                  style: const TextStyle(
                                      fontSize: 14,
                                      fontWeight: FontWeight.w700),
                                ),
                                const SizedBox(width: 8),
                                if (fy.isCurrent) ...[
                                  const _FyBadge(
                                      label: 'Active',
                                      color: AppTheme.statusSuccess),
                                  const SizedBox(width: 6),
                                ],
                                _FyBadge(
                                  label: fy.isClosed ? 'Closed' : 'Open',
                                  color: fy.isClosed
                                      ? AppTheme.textMuted
                                      : AppTheme.primaryBlue,
                                ),
                                if (fy.lastLockedDate != null) ...[
                                  const SizedBox(width: 6),
                                  _FyBadge(
                                    label:
                                        'Locked until ${formatFyDate(fy.lastLockedDate!)}',
                                    color: AppTheme.statusWarning,
                                  ),
                                ],
                              ],
                            ),
                            const SizedBox(height: 4),
                            Text(
                              '${formatFyDate(fy.startDate)} – ${formatFyDate(fy.endDate)}',
                              style: const TextStyle(
                                  fontSize: 12, color: AppTheme.textSecondary),
                            ),
                          ],
                        ),
                        Wrap(
                          spacing: 8,
                          runSpacing: 6,
                          crossAxisAlignment: WrapCrossAlignment.center,
                          children: [
                            if (!fy.isCurrent)
                              OutlinedButton(
                                onPressed: _activatingFyId != null
                                    ? null
                                    : () async {
                                        setState(() => _activatingFyId = fy.id);
                                        final messenger =
                                            ScaffoldMessenger.maybeOf(context);
                                        try {
                                          final ok = await ref
                                              .read(
                                                  authNotifierProvider.notifier)
                                              .switchFinancialYear(
                                                fy.id,
                                                yearName: fy.yearName,
                                              );
                                          if (ok) {
                                            messenger?.showSnackBar(
                                              SnackBar(
                                                backgroundColor:
                                                    AppTheme.statusSuccess,
                                                content: Text(
                                                    'Switched active FY to ${fy.yearName}'),
                                              ),
                                            );
                                          }
                                        } catch (e) {
                                          if (!TenantRequestGuard
                                              .isTenantSwitchCancel(e)) {
                                            messenger?.showSnackBar(
                                              SnackBar(
                                                backgroundColor:
                                                    AppTheme.statusError,
                                                content: Text(
                                                    'Failed to switch FY: ${toApiException(e).message}'),
                                              ),
                                            );
                                          }
                                        } finally {
                                          if (mounted) {
                                            setState(
                                                () => _activatingFyId = null);
                                          }
                                        }
                                      },
                                child: Text(_activatingFyId == fy.id
                                    ? 'Switching...'
                                    : 'Set Active'),
                              ),
                            if (!fy.isClosed) ...[
                              ShortcutTooltip(
                                label:
                                    'Prevent backdated edits on or before selected date',
                                keysDisplay: '',
                                child: OutlinedButton.icon(
                                  onPressed: () async {
                                    await showDialog<void>(
                                      context: context,
                                      builder: (_) => _LockPeriodDialog(fy: fy),
                                    );
                                  },
                                  icon: const Icon(Icons.lock_clock_outlined,
                                      size: 16),
                                  label: const Text('Lock Period'),
                                ),
                              ),
                              ShortcutTooltip(
                                label:
                                    'Carry forward closing balances & stock and close FY',
                                keysDisplay: '',
                                child: OutlinedButton.icon(
                                  style: OutlinedButton.styleFrom(
                                    foregroundColor: AppTheme.statusWarning,
                                    side: const BorderSide(
                                        color: AppTheme.statusWarning),
                                  ),
                                  onPressed: () async {
                                    await showDialog<void>(
                                      context: context,
                                      builder: (_) =>
                                          _CloseFinancialYearDialog(
                                        fy: fy,
                                        allYears: years,
                                      ),
                                    );
                                  },
                                  icon: const Icon(
                                      Icons.event_available_outlined,
                                      size: 16),
                                  label:
                                      const Text('Close FY & Carry Forward'),
                                ),
                              ),
                              IconButton(
                                tooltip: 'Edit Financial Year',
                                icon: const Icon(Icons.edit_outlined, size: 18),
                                onPressed: () async {
                                  await showDialog<void>(
                                    context: context,
                                    builder: (_) => _FinancialYearFormDialog(
                                      allYears: years,
                                      existing: fy,
                                    ),
                                  );
                                },
                              ),
                            ],
                          ],
                        ),
                      ],
                    ),
                  );
                }).toList(),
              );
            },
            loading: () => const Center(
                child: Padding(
              padding: EdgeInsets.all(16),
              child: CircularProgressIndicator(),
            )),
            error: (err, _) => Text('Failed to load Financial Years: $err',
                style: const TextStyle(color: AppTheme.statusError)),
          ),
        ],
      ),
      ),
    );
  }
}

class _FyBadge extends StatelessWidget {
  const _FyBadge({required this.label, required this.color});
  final String label;
  final Color color;

  @override
  Widget build(BuildContext context) {
    return Container(
      padding: const EdgeInsets.symmetric(horizontal: 8, vertical: 2),
      decoration: BoxDecoration(
        color: color.withAlpha(22),
        borderRadius: BorderRadius.circular(4),
      ),
      child: Text(
        label,
        style: TextStyle(
            fontSize: 11, fontWeight: FontWeight.w700, color: color),
      ),
    );
  }
}

class _FinancialYearFormDialog extends ConsumerStatefulWidget {
  const _FinancialYearFormDialog({
    required this.allYears,
    this.existing,
  });

  final List<FinancialYearDto> allYears;
  final FinancialYearDto? existing;

  @override
  ConsumerState<_FinancialYearFormDialog> createState() =>
      _FinancialYearFormDialogState();
}

class _FinancialYearFormDialogState
    extends ConsumerState<_FinancialYearFormDialog> {
  final _formKey = GlobalKey<FormState>();
  late final TextEditingController _nameCtrl;
  late DateTime _startDate;
  late DateTime _endDate;
  late bool _isCurrent;
  bool _isNextYear = true;
  bool _saving = false;
  String? _error;

  bool get _isEdit => widget.existing != null;
  bool get _isFreeDateMode =>
      widget.allYears.isEmpty || (_isEdit && widget.allYears.length == 1);

  @override
  void initState() {
    super.initState();
    if (_isEdit) {
      final e = widget.existing!;
      _startDate = e.startDate;
      _endDate = e.endDate;
      _isCurrent = e.isCurrent;
      _nameCtrl = TextEditingController(text: e.yearName);
    } else if (widget.allYears.isEmpty) {
      final now = DateTime.now();
      _startDate = DateTime.utc(now.year, 1, 1);
      _endDate = DateTime.utc(now.year, 12, 31);
      _isCurrent = true;
      _nameCtrl =
          TextEditingController(text: suggestFyName(_startDate, _endDate));
    } else {
      _isCurrent = false;
      _nameCtrl = TextEditingController();
      _applyContiguousDates(nextYear: true);
    }
  }

  void _applyContiguousDates({required bool nextYear}) {
    _isNextYear = nextYear;
    if (nextYear) {
      final latest = widget.allYears
          .reduce((a, b) => a.endDate.isAfter(b.endDate) ? a : b);
      _startDate = DateTime.utc(
          latest.endDate.year, latest.endDate.month, latest.endDate.day + 1);
      _endDate = DateTime.utc(
          _startDate.year + 1, _startDate.month, _startDate.day - 1);
    } else {
      final earliest = widget.allYears
          .reduce((a, b) => a.startDate.isBefore(b.startDate) ? a : b);
      _endDate = DateTime.utc(earliest.startDate.year, earliest.startDate.month,
          earliest.startDate.day - 1);
      _startDate = DateTime.utc(
          _endDate.year - 1, _endDate.month, _endDate.day + 1);
    }
    _nameCtrl.text = suggestFyName(_startDate, _endDate);
  }

  @override
  void dispose() {
    _nameCtrl.dispose();
    super.dispose();
  }

  Future<void> _submit() async {
    if (!_formKey.currentState!.validate()) return;
    setState(() {
      _saving = true;
      _error = null;
    });

    final dto = FinancialYearCreateUpdateDto(
      yearName: _nameCtrl.text.trim(),
      startDate: _startDate,
      endDate: _endDate,
      isCurrent: _isCurrent,
    );

    try {
      final repo = ref.read(financialYearRepositoryProvider);
      if (_isEdit) {
        await repo.updateFinancialYear(widget.existing!.id, dto);
      } else {
        await repo.createFinancialYear(dto);
      }
      if (!mounted) return;
      invalidateFyDependentProviders(ref);
      Navigator.of(context).pop();
    } catch (e) {
      if (!mounted) return;
      setState(() {
        _saving = false;
        _error = e.toString();
      });
    }
  }

  @override
  Widget build(BuildContext context) {
    return CallbackShortcuts(
      bindings: {
        const SingleActivator(LogicalKeyboardKey.enter, control: true):
            () { if (!_saving) _submit(); },
        const SingleActivator(LogicalKeyboardKey.enter, meta: true):
            () { if (!_saving) _submit(); },
        const SingleActivator(LogicalKeyboardKey.keyS, control: true):
            () { if (!_saving) _submit(); },
        const SingleActivator(LogicalKeyboardKey.keyS, meta: true):
            () { if (!_saving) _submit(); },
        const SingleActivator(LogicalKeyboardKey.escape):
            () { if (!_saving) Navigator.of(context).pop(); },
      },
      child: AlertDialog(
        title: Text(_isEdit ? 'Edit Financial Year' : 'New Financial Year'),
        content: SizedBox(
          width: 440,
          child: FocusTraversalGroup(
            policy: WidgetOrderTraversalPolicy(),
            child: Form(
              key: _formKey,
          child: SingleChildScrollView(
            child: Column(
              mainAxisSize: MainAxisSize.min,
              crossAxisAlignment: CrossAxisAlignment.start,
              children: [
                if (!_isEdit && widget.allYears.isNotEmpty) ...[
                  SegmentedButton<bool>(
                    segments: const [
                      ButtonSegment(value: true, label: Text('Next Year')),
                      ButtonSegment(
                          value: false,
                          label: Text('Previous Year (Historical)')),
                    ],
                    selected: {_isNextYear},
                    onSelectionChanged: (s) {
                      setState(() => _applyContiguousDates(nextYear: s.first));
                    },
                  ),
                  const SizedBox(height: 14),
                ],
                Row(
                  children: [
                    Expanded(
                      child: SmartDateField(
                        label: 'Start Date',
                        value: _startDate,
                        enabled: _isFreeDateMode && !_saving,
                        firstDate: DateTime(2000),
                        lastDate: DateTime(2100),
                        onChanged: (d) {
                          if (d == null) return;
                          setState(() {
                            _startDate = DateTime.utc(d.year, d.month, d.day);
                            _nameCtrl.text =
                                suggestFyName(_startDate, _endDate);
                          });
                        },
                      ),
                    ),
                    const SizedBox(width: 10),
                    Expanded(
                      child: SmartDateField(
                        label: 'End Date',
                        value: _endDate,
                        enabled: _isFreeDateMode && !_saving,
                        firstDate: DateTime(2000),
                        lastDate: DateTime(2100),
                        onChanged: (d) {
                          if (d == null) return;
                          setState(() {
                            _endDate = DateTime.utc(d.year, d.month, d.day);
                            _nameCtrl.text =
                                suggestFyName(_startDate, _endDate);
                          });
                        },
                      ),
                    ),
                  ],
                ),
                const SizedBox(height: 14),
                TextFormField(
                  controller: _nameCtrl,
                  autofocus: true,
                  decoration:
                      const InputDecoration(labelText: 'Financial Year Name *'),
                  validator: (v) =>
                      (v == null || v.trim().isEmpty) ? 'Required' : null,
                ),
                const SizedBox(height: 10),
                CheckboxListTile(
                  contentPadding: EdgeInsets.zero,
                  value: _isCurrent,
                  onChanged: (v) => setState(() => _isCurrent = v ?? false),
                  title: const Text('Set as Active FY',
                      style: TextStyle(fontSize: 14)),
                ),
                if (_error != null) ...[
                  const SizedBox(height: 8),
                  Text(_error!,
                      style: const TextStyle(
                          color: AppTheme.statusError, fontSize: 12)),
                ],
              ],
            ),
          ),
        ),
      ),
      ),
      actions: [
        ExcludeFocus(
          child: TextButton(
            onPressed: _saving ? null : () => Navigator.of(context).pop(),
            child: const Text('Cancel'),
          ),
        ),
        ShortcutTooltip.fromId(
          shortcutId: 'fy.save',
          fallbackLabel: 'Save Financial Year',
          child: ElevatedButton(
            onPressed: _saving ? null : _submit,
            child: _saving
                ? const SizedBox(
                    width: 16,
                    height: 16,
                    child: CircularProgressIndicator(
                        strokeWidth: 2, color: Colors.white),
                  )
                : Text(_isEdit ? 'Save Changes' : 'Create FY'),
          ),
        ),
      ],
      ),
    );
  }
}

class _LockPeriodDialog extends ConsumerStatefulWidget {
  const _LockPeriodDialog({required this.fy});

  final FinancialYearDto fy;

  @override
  ConsumerState<_LockPeriodDialog> createState() => _LockPeriodDialogState();
}

class _LockPeriodDialogState extends ConsumerState<_LockPeriodDialog> {
  late DateTime _lockDate;
  bool _saving = false;
  String? _error;

  @override
  void initState() {
    super.initState();
    final initial = widget.fy.lastLockedDate ?? widget.fy.endDate;
    if (initial.isBefore(widget.fy.startDate)) {
      _lockDate = widget.fy.startDate;
    } else if (initial.isAfter(widget.fy.endDate)) {
      _lockDate = widget.fy.endDate;
    } else {
      _lockDate = initial;
    }
  }

  Future<void> _submit() async {
    setState(() {
      _saving = true;
      _error = null;
    });
    try {
      await ref
          .read(financialYearRepositoryProvider)
          .lockPeriod(widget.fy.id, _lockDate);
      if (!mounted) return;
      invalidateFyDependentProviders(ref);
      Navigator.of(context).pop();
      ScaffoldMessenger.of(context).showSnackBar(
        SnackBar(
          backgroundColor: AppTheme.statusSuccess,
          content: Text(
            'Locked ${widget.fy.yearName} through ${formatFyDate(_lockDate)}.',
          ),
        ),
      );
    } catch (e) {
      if (!mounted) return;
      setState(() {
        _error = e.toString();
        _saving = false;
      });
    }
  }

  @override
  Widget build(BuildContext context) {
    return AlertDialog(
      title: Text('Lock Period — ${widget.fy.yearName}'),
      content: SizedBox(
        width: 420,
        child: Column(
          mainAxisSize: MainAxisSize.min,
          crossAxisAlignment: CrossAxisAlignment.start,
          children: [
            const Text(
              'Select a cut-off date. Invoices, vouchers, and adjustments dated on or before this date will be protected against accidental edits.',
              style: TextStyle(fontSize: 13, color: AppTheme.textSecondary),
            ),
            const SizedBox(height: 14),
            SmartDateField(
              label: 'Lock entries on or before date',
              value: _lockDate,
              enabled: !_saving,
              firstDate: widget.fy.startDate,
              lastDate: widget.fy.endDate,
              onChanged: (d) {
                if (d != null) setState(() => _lockDate = d);
              },
            ),
            if (_error != null) ...[
              const SizedBox(height: 10),
              Text(
                _error!,
                style:
                    const TextStyle(color: AppTheme.statusError, fontSize: 12),
              ),
            ],
          ],
        ),
      ),
      actions: [
        TextButton(
          onPressed: _saving ? null : () => Navigator.of(context).pop(),
          child: const Text('Cancel'),
        ),
        ElevatedButton.icon(
          onPressed: _saving ? null : _submit,
          icon: const Icon(Icons.lock_outline, size: 16),
          label: Text(_saving ? 'Locking...' : 'Lock Period'),
        ),
      ],
    );
  }
}

class _CloseFinancialYearDialog extends ConsumerStatefulWidget {
  const _CloseFinancialYearDialog({
    required this.fy,
    required this.allYears,
  });

  final FinancialYearDto fy;
  final List<FinancialYearDto> allYears;

  @override
  ConsumerState<_CloseFinancialYearDialog> createState() =>
      _CloseFinancialYearDialogState();
}

class _CloseFinancialYearDialogState
    extends ConsumerState<_CloseFinancialYearDialog> {
  int? _targetFyId;
  bool _closing = false;
  String? _error;

  late final List<FinancialYearDto> _openFutureYears;

  @override
  void initState() {
    super.initState();
    _openFutureYears = widget.allYears
        .where((y) =>
            !y.isClosed &&
            y.id != widget.fy.id &&
            y.startDate.isAfter(widget.fy.startDate))
        .toList()
      ..sort((a, b) => a.startDate.compareTo(b.startDate));
    if (_openFutureYears.isNotEmpty) {
      _targetFyId = _openFutureYears.first.id;
    }
  }

  Future<void> _submit() async {
    setState(() {
      _closing = true;
      _error = null;
    });
    try {
      await ref.read(financialYearRepositoryProvider).closeFinancialYear(
            widget.fy.id,
            targetNextFinancialYearId: _targetFyId,
          );
      if (!mounted) return;
      invalidateFyDependentProviders(ref);
      Navigator.of(context).pop();
      ScaffoldMessenger.of(context).showSnackBar(
        SnackBar(
          backgroundColor: AppTheme.statusSuccess,
          content: Text('Closed ${widget.fy.yearName} successfully.'),
        ),
      );
    } catch (e) {
      if (!mounted) return;
      setState(() {
        _error = e.toString();
        _closing = false;
      });
    }
  }

  @override
  Widget build(BuildContext context) {
    return AlertDialog(
      title: Text('Close FY & Carry Forward — ${widget.fy.yearName}'),
      content: SizedBox(
        width: 470,
        child: Column(
          mainAxisSize: MainAxisSize.min,
          crossAxisAlignment: CrossAxisAlignment.start,
          children: [
            Container(
              padding: const EdgeInsets.all(12),
              decoration: BoxDecoration(
                color: AppTheme.statusWarning.withValues(alpha: 0.10),
                borderRadius: BorderRadius.circular(8),
                border: Border.all(
                    color: AppTheme.statusWarning.withValues(alpha: 0.4)),
              ),
              child: Column(
                crossAxisAlignment: CrossAxisAlignment.start,
                children: [
                  const Text(
                    'Year-End Closing Summary',
                    style: TextStyle(fontWeight: FontWeight.w700, fontSize: 13),
                  ),
                  const SizedBox(height: 6),
                  Text(
                    '• Closing Account Balances and Closing Stock will be carried forward to the selected Next Financial Year.\n'
                    '• ${widget.fy.yearName} will be marked Closed and locked permanently.',
                    style: const TextStyle(fontSize: 12.5),
                  ),
                ],
              ),
            ),
            const SizedBox(height: 14),
            DropdownButtonFormField<int?>(
              isExpanded: true,
              initialValue: _targetFyId,
              decoration: const InputDecoration(
                labelText: 'Target Next Financial Year',
                isDense: true,
              ),
              items: [
                const DropdownMenuItem<int?>(
                  value: null,
                  child: Text('None (Close only, no carry-forward)'),
                ),
                ..._openFutureYears.map(
                  (y) => DropdownMenuItem<int?>(
                    value: y.id,
                    child: Text(
                      '${y.yearName} (${formatFyDate(y.startDate)} – ${formatFyDate(y.endDate)})',
                      overflow: TextOverflow.ellipsis,
                    ),
                  ),
                ),
              ],
              onChanged:
                  _closing ? null : (v) => setState(() => _targetFyId = v),
            ),
            if (_openFutureYears.isEmpty) ...[
              const SizedBox(height: 8),
              const Text(
                'Tip: Create the next contiguous Financial Year first if you want automatic opening balance & stock carry-forward.',
                style: TextStyle(fontSize: 12, color: AppTheme.textSecondary),
              ),
            ],
            if (_error != null) ...[
              const SizedBox(height: 10),
              Text(
                _error!,
                style:
                    const TextStyle(color: AppTheme.statusError, fontSize: 12),
              ),
            ],
          ],
        ),
      ),
      actions: [
        TextButton(
          onPressed: _closing ? null : () => Navigator.of(context).pop(),
          child: const Text('Cancel'),
        ),
        ElevatedButton.icon(
          style: ElevatedButton.styleFrom(
            backgroundColor: AppTheme.statusWarning,
            foregroundColor: Colors.white,
          ),
          onPressed: _closing ? null : _submit,
          icon: const Icon(Icons.check_circle_outline, size: 16),
          label: Text(_closing ? 'Closing...' : 'Confirm Close FY'),
        ),
      ],
    );
  }
}
