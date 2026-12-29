import 'package:material_ui/material_ui.dart';
import 'package:flutter_riverpod/flutter_riverpod.dart';
import '../../../../app/theme/theme.dart';
import '../../../../core/l10n/app_strings.dart';
import '../dashboard_controller.dart';

/// Trend period options surfaced to the user.
const _periods = ['Monthly', 'Weekly', 'Daily', 'Yearly'];

class TrendChart extends ConsumerStatefulWidget {
  const TrendChart({super.key});

  @override
  ConsumerState<TrendChart> createState() => _TrendChartState();
}

class _TrendChartState extends ConsumerState<TrendChart> {
  String _period = 'Monthly';

  @override
  Widget build(BuildContext context) {
    final trendAsync = ref.watch(dashboardTrendProvider(_period));
    final s = ref.watch(appStringsProvider);
    final theme = Theme.of(context);

    return Card(
      child: Padding(
        padding: const EdgeInsets.all(AppTheme.cardPadding),
        child: Column(
          crossAxisAlignment: CrossAxisAlignment.start,
          mainAxisSize: MainAxisSize.min,
          children: [
            // ── header row ─────────────────────────────────────────────────
            Wrap(
              crossAxisAlignment: WrapCrossAlignment.center,
              spacing: 8,
              runSpacing: 8,
              children: [
                Row(
                  mainAxisSize: MainAxisSize.min,
                  children: [
                    Icon(Icons.stacked_line_chart_outlined,
                        size: 16, color: theme.colorScheme.onSurfaceVariant),
                    const SizedBox(width: 8),
                    Flexible(
                      child: Text(s.salesPurchaseProfitTrend,
                          style: theme.textTheme.titleMedium),
                    ),
                  ],
                ),
                // Period selector
                _PeriodSelector(
                  selected: _period,
                  strings: s,
                  onChanged: (p) => setState(() => _period = p),
                ),
              ],
            ),
            // ── legend ─────────────────────────────────────────────────────
            const SizedBox(height: 12),
            const _Legend(),
            const SizedBox(height: 16),
            // ── chart area ─────────────────────────────────────────────────
            SizedBox(
              height: 220,
              child: trendAsync.when(
                data: (points) => points.isEmpty
                    ? const _EmptyTrend()
                    : _BarChart(points: points),
                loading: () => const Center(
                    child: CircularProgressIndicator(strokeWidth: 2)),
                error: (err, _) => _TrendError(
                  onRetry: () => ref.invalidate(dashboardTrendProvider(_period)),
                ),
              ),
            ),
          ],
        ),
      ),
    );
  }
}

// ─── Period selector ────────────────────────────────────────────────────────
class _PeriodSelector extends StatelessWidget {
  const _PeriodSelector({
    required this.selected,
    required this.strings,
    required this.onChanged,
  });
  final String selected;
  final AppStrings strings;
  final ValueChanged<String> onChanged;

  String _periodLabel(String p) => switch (p) {
        'Monthly' => strings.monthly,
        'Weekly' => strings.weekly,
        'Daily' => strings.daily,
        'Yearly' => strings.yearly,
        _ => p,
      };

  @override
  Widget build(BuildContext context) {
    final theme = Theme.of(context);
    return SingleChildScrollView(
      scrollDirection: Axis.horizontal,
      child: Row(
        mainAxisSize: MainAxisSize.min,
        children: _periods.map((p) {
          final isActive = p == selected;
          return GestureDetector(
            onTap: () => onChanged(p),
            child: Container(
              padding:
                  const EdgeInsets.symmetric(horizontal: 10, vertical: 4),
              margin: const EdgeInsets.only(left: 4),
              decoration: BoxDecoration(
                color: isActive ? AppTheme.primaryBlue : Colors.transparent,
                borderRadius: BorderRadius.circular(4),
                border: Border.all(
                  color: isActive
                      ? AppTheme.primaryBlue
                      : theme.dividerColor,
                ),
              ),
              child: Text(
                _periodLabel(p),
                style: TextStyle(
                  fontSize: 11,
                  fontWeight: FontWeight.w600,
                  color: isActive
                      ? Colors.white
                      : theme.colorScheme.onSurfaceVariant,
                ),
              ),
            ),
          );
        }).toList(),
      ),
    );
  }
}

// ─── Legend ─────────────────────────────────────────────────────────────────
class _Legend extends StatelessWidget {
  const _Legend();

  @override
  Widget build(BuildContext context) {
    return const Wrap(
      spacing: 16,
      runSpacing: 6,
      children: [
        _LegendDot(color: AppTheme.kpiSales, label: 'Sales'),
        _LegendDot(color: AppTheme.kpiPayable, label: 'Purchase'),
        _LegendDot(color: AppTheme.kpiProfit, label: 'Profit'),
      ],
    );
  }
}

class _LegendDot extends StatelessWidget {
  const _LegendDot({required this.color, required this.label});
  final Color color;
  final String label;

  @override
  Widget build(BuildContext context) {
    return Row(
      mainAxisSize: MainAxisSize.min,
      children: [
        Container(
            width: 10,
            height: 10,
            decoration:
                BoxDecoration(color: color, shape: BoxShape.circle)),
        const SizedBox(width: 5),
        Text(label, style: Theme.of(context).textTheme.bodySmall),
      ],
    );
  }
}

// ─── Bar chart (pure Flutter — no third-party chart pkg required) ────────────
class _BarChart extends StatelessWidget {
  const _BarChart({required this.points});
  final List<dynamic> points;

  @override
  Widget build(BuildContext context) {
    // Compute max for scaling
    double maxVal = 1;
    for (final p in points) {
      final m = [
        (p.salesAmount as num).toDouble(),
        (p.purchaseAmount as num).toDouble(),
        (p.profitAmount as num).toDouble(),
      ].reduce((a, b) => a > b ? a : b);
      if (m > maxVal) maxVal = m;
    }

    return LayoutBuilder(builder: (ctx, c) {
      const minGroupW = 28.0;
      final needsScroll =
          points.isNotEmpty && points.length * minGroupW > c.maxWidth;
      final barGroupW =
          needsScroll ? minGroupW : c.maxWidth / points.length;
      final barW = (barGroupW * 0.18).clamp(4.0, 18.0);

      final row = Row(
        crossAxisAlignment: CrossAxisAlignment.end,
        children: points.map((p) {
          return Expanded(
            child: Padding(
              padding: const EdgeInsets.symmetric(horizontal: 2),
              child: Column(
                mainAxisAlignment: MainAxisAlignment.end,
                children: [
                  Row(
                    mainAxisAlignment: MainAxisAlignment.center,
                    crossAxisAlignment: CrossAxisAlignment.end,
                    children: [
                      _Bar(
                          value: (p.salesAmount as num).toDouble(),
                          max: maxVal,
                          color: AppTheme.kpiSales,
                          width: barW),
                      const SizedBox(width: 2),
                      _Bar(
                          value: (p.purchaseAmount as num).toDouble(),
                          max: maxVal,
                          color: AppTheme.kpiPayable,
                          width: barW),
                      const SizedBox(width: 2),
                      _Bar(
                          value: (p.profitAmount as num).toDouble(),
                          max: maxVal,
                          color: AppTheme.kpiProfit,
                          width: barW),
                    ],
                  ),
                  const SizedBox(height: 6),
                  Text(
                    p.periodLabel.toString(),
                    style: TextStyle(
                        fontSize: 10,
                        color: Theme.of(context).colorScheme.onSurfaceVariant),
                    overflow: TextOverflow.ellipsis,
                  ),
                ],
              ),
            ),
          );
        }).toList(),
      );

      if (needsScroll) {
        return SingleChildScrollView(
          scrollDirection: Axis.horizontal,
          child: SizedBox(
            width: points.length * minGroupW,
            height: c.maxHeight,
            child: row,
          ),
        );
      }
      return row;
    });
  }
}

class _Bar extends StatelessWidget {
  const _Bar(
      {required this.value,
      required this.max,
      required this.color,
      required this.width});
  final double value;
  final double max;
  final Color  color;
  final double width;

  @override
  Widget build(BuildContext context) {
    final frac = max > 0 ? (value / max).clamp(0.02, 1.0) : 0.02;
    return Container(
      width: width,
      height: 180 * frac,
      decoration: BoxDecoration(
        color: color,
        borderRadius:
            const BorderRadius.vertical(top: Radius.circular(3)),
      ),
    );
  }
}

// ─── Empty/Error states ──────────────────────────────────────────────────────
class _EmptyTrend extends StatelessWidget {
  const _EmptyTrend();

  @override
  Widget build(BuildContext context) {
    return withAppStrings(context, (s) {
      return Center(
        child: Column(
          mainAxisSize: MainAxisSize.min,
          children: [
            Icon(Icons.bar_chart_outlined,
                size: 40, color: Theme.of(context).colorScheme.onSurfaceVariant),
            const SizedBox(height: 8),
            Text(s.noTransactionsInPeriod,
                style: Theme.of(context).textTheme.bodySmall),
          ],
        ),
      );
    });
  }
}

class _TrendError extends StatelessWidget {
  const _TrendError({required this.onRetry});
  final VoidCallback onRetry;

  @override
  Widget build(BuildContext context) {
    return Center(
      child: Column(
        mainAxisSize: MainAxisSize.min,
        children: [
          const Icon(Icons.wifi_off_outlined,
              size: 32, color: AppTheme.statusWarning),
          const SizedBox(height: 8),
          Text('Could not load trend data.',
              style: Theme.of(context).textTheme.bodySmall),
          const SizedBox(height: 8),
          TextButton.icon(
            onPressed: onRetry,
            icon: const Icon(Icons.refresh, size: 16),
            label: const Text('Retry'),
          ),
        ],
      ),
    );
  }
}
