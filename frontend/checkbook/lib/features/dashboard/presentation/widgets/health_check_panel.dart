import 'package:flutter_riverpod/flutter_riverpod.dart';
import 'package:material_ui/material_ui.dart';
import '../../../../app/theme/theme.dart';
import '../../../../core/l10n/app_strings.dart';
import '../../domain/dashboard_models.dart';
import '../dashboard_controller.dart';

class MonthEndHealthCheckCard extends ConsumerStatefulWidget {
  const MonthEndHealthCheckCard({
    super.key,
    this.onNavigateRouteKey,
    this.autoLoad = false,
    this.scrollableChecklist = false,
  });

  final ValueChanged<String>? onNavigateRouteKey;
  final bool autoLoad;
  final bool scrollableChecklist;

  @override
  ConsumerState<MonthEndHealthCheckCard> createState() =>
      _MonthEndHealthCheckCardState();
}

class _MonthEndHealthCheckCardState
    extends ConsumerState<MonthEndHealthCheckCard> {
  late bool _scanRequested;
  final Set<String> _expandedKeys = <String>{};
  final ScrollController _checklistScrollCtrl = ScrollController();

  @override
  void initState() {
    super.initState();
    _scanRequested = widget.autoLoad;
  }

  @override
  void dispose() {
    _checklistScrollCtrl.dispose();
    super.dispose();
  }

  Color _scoreColor(int score) {
    if (score >= 85) return AppTheme.statusSuccess;
    if (score >= 60) return AppTheme.statusWarning;
    return AppTheme.statusError;
  }

  Color _severityColor(String severity) {
    switch (severity.toLowerCase()) {
      case 'critical':
        return AppTheme.statusError;
      case 'warning':
        return AppTheme.statusWarning;
      default:
        return AppTheme.statusSuccess;
    }
  }

  IconData _severityIcon(String severity) {
    switch (severity.toLowerCase()) {
      case 'critical':
        return Icons.error_outline;
      case 'warning':
        return Icons.warning_amber_rounded;
      default:
        return Icons.check_circle_outline;
    }
  }

  @override
  Widget build(BuildContext context) {
    final healthAsync =
        _scanRequested ? ref.watch(accountingHealthCheckProvider) : null;
    final s = ref.watch(appStringsProvider);
    final theme = Theme.of(context);
    final secondaryColor = theme.colorScheme.onSurfaceVariant;

    return SizedBox(
      width: double.infinity,
      child: Card(
        child: Padding(
          padding: const EdgeInsets.all(AppTheme.cardPadding),
          child: Column(
            mainAxisSize:
                widget.scrollableChecklist ? MainAxisSize.min : MainAxisSize.max,
            crossAxisAlignment: CrossAxisAlignment.start,
            children: [
              Wrap(
                spacing: 12,
                runSpacing: 8,
                alignment: WrapAlignment.spaceBetween,
                crossAxisAlignment: WrapCrossAlignment.center,
                children: [
                  Row(
                    mainAxisSize: MainAxisSize.min,
                    children: [
                      const Icon(Icons.fact_check_outlined,
                          size: 20, color: AppTheme.primaryBlue),
                      const SizedBox(width: 8),
                      Flexible(
                        child: Text(
                          s.monthEndHealthCheckTitle,
                          style: theme.textTheme.titleMedium,
                        ),
                      ),
                    ],
                  ),
                  Row(
                    mainAxisSize: MainAxisSize.min,
                    children: [
                      if (healthAsync?.asData?.value case final report?) ...[
                        Container(
                          padding: const EdgeInsets.symmetric(
                              horizontal: 10, vertical: 4),
                          decoration: BoxDecoration(
                            color: _scoreColor(report.healthScore).withAlpha(22),
                            borderRadius: BorderRadius.circular(16),
                            border: Border.all(
                              color:
                                  _scoreColor(report.healthScore).withAlpha(110),
                            ),
                          ),
                          child: Text(
                            'Score: ${report.healthScore}/100',
                            style: TextStyle(
                              fontSize: 12,
                              fontWeight: FontWeight.w700,
                              color: _scoreColor(report.healthScore),
                            ),
                          ),
                        ),
                        const SizedBox(width: 8),
                      ],
                      if (!_scanRequested)
                        OutlinedButton.icon(
                          onPressed: () => setState(() => _scanRequested = true),
                          icon: const Icon(Icons.checklist_rtl_outlined, size: 18),
                          label: Text(s.runScanViewChecklist),
                        )
                      else
                        IconButton(
                          tooltip: 'Re-run Month-End Health Check',
                          onPressed: () =>
                              ref.invalidate(accountingHealthCheckProvider),
                          icon: const Icon(Icons.refresh, size: 18),
                        ),
                    ],
                  ),
                ],
              ),
              const SizedBox(height: 10),
              if (!_scanRequested)
                Text(
                  s.monthEndHealthCheckSubtitle,
                  style: TextStyle(fontSize: 13, color: secondaryColor),
                )
              else
                _buildHealthBody(context, healthAsync!, secondaryColor),
            ],
          ),
        ),
      ),
    );
  }

  Widget _buildHealthBody(
    BuildContext context,
    AsyncValue<AccountingHealthReportDto> healthAsync,
    Color secondaryColor,
  ) {
    final body = healthAsync.when(
      data: (report) => _buildChecklist(context, report),
      loading: () => const LinearProgressIndicator(minHeight: 2),
      error: (err, _) => Row(
        children: [
          const Icon(
            Icons.error_outline,
            size: 16,
            color: AppTheme.statusError,
          ),
          const SizedBox(width: 8),
          Expanded(
            child: Text(
              'Health check unavailable: $err',
              style: TextStyle(fontSize: 12.5, color: secondaryColor),
            ),
          ),
          TextButton(
            onPressed: () => ref.invalidate(accountingHealthCheckProvider),
            child: const Text('Retry'),
          ),
        ],
      ),
    );

    if (!widget.scrollableChecklist) {
      return body;
    }

    return Flexible(
      child: Scrollbar(
        controller: _checklistScrollCtrl,
        thumbVisibility: true,
        child: SingleChildScrollView(
          controller: _checklistScrollCtrl,
          padding: const EdgeInsets.only(right: 10),
          child: body,
        ),
      ),
    );
  }

  Widget _buildChecklist(
      BuildContext context, AccountingHealthReportDto report) {
    final theme = Theme.of(context);
    final secondaryColor = theme.colorScheme.onSurfaceVariant;
    return Column(
      crossAxisAlignment: CrossAxisAlignment.start,
      children: [
        Text(
          report.totalIssues == 0
              ? 'All 5 month-end close checks passed with zero issues.'
              : '${report.totalIssues} issue(s) flagged across ${report.checks.where((c) => c.issueCount > 0).length} check(s). Click any flagged check to inspect & fix.',
          style: TextStyle(
            fontSize: 12.5,
            fontWeight: FontWeight.w600,
            color: report.totalIssues == 0
                ? AppTheme.statusSuccess
                : secondaryColor,
          ),
        ),
        const SizedBox(height: 10),
        ...report.checks.map((check) {
          final color = _severityColor(check.severity);
          final icon = _severityIcon(check.severity);
          final isExpanded = _expandedKeys.contains(check.key);
          final hasItems = check.items.isNotEmpty;

          return Container(
            margin: const EdgeInsets.only(bottom: 8),
            decoration: BoxDecoration(
              color: theme.scaffoldBackgroundColor,
              borderRadius: BorderRadius.circular(8),
              border: Border.all(
                color: check.issueCount > 0
                    ? color.withAlpha(90)
                    : theme.dividerColor,
              ),
            ),
            child: Column(
              children: [
                InkWell(
                  borderRadius: BorderRadius.circular(8),
                  onTap: hasItems
                      ? () {
                          setState(() {
                            if (isExpanded) {
                              _expandedKeys.remove(check.key);
                            } else {
                              _expandedKeys.add(check.key);
                            }
                          });
                        }
                      : null,
                  child: Padding(
                    padding: const EdgeInsets.symmetric(
                        horizontal: 12, vertical: 10),
                    child: Row(
                      children: [
                        Icon(icon, size: 18, color: color),
                        const SizedBox(width: 10),
                        Expanded(
                          child: Column(
                            crossAxisAlignment: CrossAxisAlignment.start,
                            children: [
                              Text(
                                check.title,
                                style: const TextStyle(
                                  fontSize: 13.5,
                                  fontWeight: FontWeight.w700,
                                ),
                              ),
                              const SizedBox(height: 2),
                              Text(
                                check.summary,
                                style: TextStyle(
                                  fontSize: 12,
                                  color: secondaryColor,
                                ),
                              ),
                            ],
                          ),
                        ),
                        Container(
                          padding: const EdgeInsets.symmetric(
                              horizontal: 8, vertical: 3),
                          decoration: BoxDecoration(
                            color: color.withAlpha(22),
                            borderRadius: BorderRadius.circular(12),
                          ),
                          child: Text(
                            check.issueCount == 0
                                ? 'OK'
                                : '${check.issueCount}',
                            style: TextStyle(
                              fontSize: 11.5,
                              fontWeight: FontWeight.w700,
                              color: color,
                            ),
                          ),
                        ),
                        if (hasItems) ...[
                          const SizedBox(width: 6),
                          Icon(
                            isExpanded
                                ? Icons.expand_less
                                : Icons.expand_more,
                            size: 18,
                            color: secondaryColor,
                          ),
                        ],
                      ],
                    ),
                  ),
                ),
                if (isExpanded && hasItems)
                  Container(
                    decoration: BoxDecoration(
                      color: theme.colorScheme.surface,
                      borderRadius: const BorderRadius.vertical(
                          bottom: Radius.circular(8)),
                      border: Border(
                        top: BorderSide(color: theme.dividerColor),
                      ),
                    ),
                    child: Column(
                      children: check.items.map((item) {
                        return ListTile(
                          dense: true,
                          title: Text(
                            item.label,
                            style: const TextStyle(
                                fontSize: 13, fontWeight: FontWeight.w600),
                          ),
                          subtitle: Text(
                            item.detail,
                            style: const TextStyle(fontSize: 12),
                          ),
                          trailing: TextButton.icon(
                            onPressed: widget.onNavigateRouteKey == null
                                ? null
                                : () =>
                                    widget.onNavigateRouteKey!(item.routeKey),
                            icon: const Icon(Icons.open_in_new, size: 15),
                            label: const Text('Fix'),
                          ),
                        );
                      }).toList(),
                    ),
                  ),
              ],
            ),
          );
        }),
      ],
    );
  }
}

Future<void> showMonthEndHealthCheckDialog(
  BuildContext context, {
  ValueChanged<String>? onNavigateRouteKey,
}) {
  return showDialog<void>(
    context: context,
    builder: (ctx) => Dialog(
      child: ConstrainedBox(
        constraints: BoxConstraints(
          maxWidth: 780,
          maxHeight: (MediaQuery.sizeOf(ctx).height * 0.85).clamp(420.0, 720.0),
        ),
        child: Padding(
          padding: const EdgeInsets.all(16),
          child: Column(
            mainAxisSize: MainAxisSize.min,
            crossAxisAlignment: CrossAxisAlignment.stretch,
            children: [
              Flexible(
                child: MonthEndHealthCheckCard(
                  autoLoad: true,
                  scrollableChecklist: true,
                  onNavigateRouteKey: (routeKey) {
                    Navigator.of(ctx).pop();
                    onNavigateRouteKey?.call(routeKey);
                  },
                ),
              ),
              const SizedBox(height: 8),
              Align(
                alignment: Alignment.centerRight,
                child: TextButton(
                  onPressed: () => Navigator.of(ctx).pop(),
                  child: const Text('Close'),
                ),
              ),
            ],
          ),
        ),
      ),
    ),
  );
}
