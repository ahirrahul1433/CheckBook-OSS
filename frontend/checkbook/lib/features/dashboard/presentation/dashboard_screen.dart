import 'package:material_ui/material_ui.dart';
import 'package:flutter_riverpod/flutter_riverpod.dart';
import '../../../app/theme/theme.dart';
import '../../../core/l10n/app_strings.dart';
import '../../../core/storage/ui_preferences_storage.dart';
import '../../../core/utils/inr_format.dart';
import '../../ai/presentation/ai_providers.dart';
import '../../auth/presentation/auth_notifier.dart';
import '../../settings/data/cloud_backup_repository.dart';
import '../../vouchers/presentation/smart_entry_dialog.dart';
import '../domain/dashboard_models.dart';
import 'dashboard_controller.dart';
import 'widgets/dashboard_error.dart';
import 'widgets/health_check_panel.dart';
import 'widgets/inventory_alerts.dart';
import 'widgets/kpi_card.dart';
import 'widgets/pending_actions.dart';
import 'widgets/quick_actions.dart';
import 'widgets/trend_chart.dart';

/// ─── Responsive breakpoints ─────────────────────────────────────────────────
const double _kDesktopBreakpoint = 1280;
const double _kTabletBreakpoint = 900;
const double _kMobileBreakpoint = 600;

/// ─── Main Dashboard content ─────────────────────────────────────────────────
class DashboardScreen extends ConsumerWidget {
  const DashboardScreen({
    super.key,
    this.onNavigate,
    this.onNavigateRouteKey,
  });

  final void Function(String label, {int inventoryTab, int subTab})? onNavigate;
  final ValueChanged<String>? onNavigateRouteKey;

  @override
  Widget build(BuildContext context, WidgetRef ref) {
    final dashboardInit = ref.watch(dashboardInitProvider);
    final widgetsAsync = ref.watch(dashboardWidgetsProvider);
    final authState = ref.watch(authNotifierProvider);
    final userName = authState.user?.userName ?? 'User';
    final isSuperAdmin =
        (authState.user?.role ?? '').toLowerCase() == 'superadmin';
    final cloudStatus =
        isSuperAdmin ? ref.watch(cloudBackupStatusProvider).asData?.value : null;
    final showCloudFailureBanner = cloudStatus != null &&
        cloudStatus.isConnected &&
        cloudStatus.lastRunStatus == 'Failed';

    return dashboardInit.when(
      data: (data) => _DashboardBody(
        data: data,
        widgetsAsync: widgetsAsync,
        userName: userName,
        showCloudFailureBanner: showCloudFailureBanner,
        onRetryWidgets: () => ref.invalidate(dashboardWidgetsProvider),
        onNavigate: onNavigate,
        onNavigateRouteKey: onNavigateRouteKey,
      ),
      loading: () => const _DashboardLoading(),
      error: (err, stack) => DashboardError(
        error: err,
        onRetry: () {
          ref.invalidate(dashboardInitProvider);
          ref.invalidate(dashboardWidgetsProvider);
          ref.invalidate(dashboardTrendProvider);
        },
      ),
    );
  }
}

// ─── Loading skeleton ─────────────────────────────────────────────────────────
class _DashboardLoading extends StatelessWidget {
  const _DashboardLoading();

  @override
  Widget build(BuildContext context) {
    return Center(
      child: Column(
        mainAxisSize: MainAxisSize.min,
        children: [
          const CircularProgressIndicator(strokeWidth: 2),
          const SizedBox(height: 16),
          Text('Loading dashboard…',
              style: TextStyle(color: Theme.of(context).colorScheme.onSurfaceVariant)),
        ],
      ),
    );
  }
}

// ─── Dashboard body ──────────────────────────────────────────────────────────
class _DashboardBody extends StatelessWidget {
  const _DashboardBody({
    required this.data,
    required this.widgetsAsync,
    required this.userName,
    this.showCloudFailureBanner = false,
    required this.onRetryWidgets,
    this.onNavigate,
    this.onNavigateRouteKey,
  });

  final DashboardInitDto data;
  final AsyncValue<DashboardWidgetsDto> widgetsAsync;
  final String userName;
  final bool showCloudFailureBanner;
  final VoidCallback onRetryWidgets;
  final void Function(String label, {int inventoryTab, int subTab})? onNavigate;
  final ValueChanged<String>? onNavigateRouteKey;

  void _fallbackNavigateRoute(String routeKey) {
    if (onNavigateRouteKey != null) {
      onNavigateRouteKey!(routeKey);
      return;
    }
    final nav = onNavigate;
    if (nav == null) return;
    switch (routeKey) {
      case 'purchases':
        nav('Purchases');
      case 'inventory':
        nav('Inventory');
      case 'inventory:expiring':
        nav('Product', inventoryTab: 3);
      case 'ai_inbox':
        nav('AI Inbox');
      case 'reports:outstanding':
        nav('Reports', subTab: 2);
      case 'reports:gst':
        nav('Reports', subTab: 3);
      case 'reports:forecast':
        nav('Reports', subTab: 10);
      case 'reports:ai_ca':
        nav('Reports', subTab: 11);
      default:
        nav('Reports');
    }
  }

  @override
  Widget build(BuildContext context) {
    return SingleChildScrollView(
      padding: const EdgeInsets.all(AppTheme.pagePadding),
        child: Column(
        crossAxisAlignment: CrossAxisAlignment.start,
        children: [
          if (showCloudFailureBanner) ...[
            _CloudBackupFailureBanner(
              onOpenSettings:
                  onNavigate != null ? () => onNavigate!('Settings') : null,
            ),
            const SizedBox(height: 16),
          ],

          // ── Greeting ─────────────────────────────────────────────────────
          _GreetingHeader(userName: userName),
          const SizedBox(height: 20),

          // ── Quick Actions ─────────────────────────────────────────────────
          QuickActions(onNavigate: onNavigate),
          const SizedBox(height: 28),

          // ── 8 KPI Cards ───────────────────────────────────────────────────
          _KpiGrid(kpis: data.kpis),
          const SizedBox(height: 28),

          // ── Trend + Pending Actions + Cash & Bank ─────────────────────────
          _AnalyticsRow(
            kpis: data.kpis,
            pendingActions: data.pendingActions,
            onNavigate: onNavigate,
          ),
          const SizedBox(height: 28),

          // ── AI Guardian Alerts (On-Demand) ────────────────────────────────
          _AiGuardianCard(
            onNavigate: onNavigate,
          ),
          const SizedBox(height: 16),

          // ── Month-End Health Check & Anomaly Guardian ─────────────────────
          MonthEndHealthCheckCard(
            onNavigateRouteKey: _fallbackNavigateRoute,
          ),
          const SizedBox(height: 16),

          // ── AI Forecast & Cash-Flow Quick Link ────────────────────────────
          withAppStrings(
            context,
            (s) => Card(
              child: Padding(
                padding: const EdgeInsets.all(16),
                child: Wrap(
                  spacing: 12,
                  runSpacing: 8,
                  alignment: WrapAlignment.spaceBetween,
                  crossAxisAlignment: WrapCrossAlignment.center,
                  children: [
                    Column(
                      crossAxisAlignment: CrossAxisAlignment.start,
                      children: [
                        Text(
                          s.aiCashFlowPredictor,
                          style: const TextStyle(
                              fontSize: 15, fontWeight: FontWeight.w700),
                        ),
                        const SizedBox(height: 2),
                        Text(
                          s.aiCashFlowSubtitle,
                          style: TextStyle(
                              fontSize: 12.5,
                              color: Theme.of(context).colorScheme.onSurfaceVariant),
                        ),
                      ],
                    ),
                    ElevatedButton.icon(
                      style: ElevatedButton.styleFrom(
                        minimumSize: const Size(0, 40),
                      ),
                      onPressed: () => _fallbackNavigateRoute('reports:forecast'),
                      icon: const Icon(Icons.auto_graph_outlined, size: 18),
                      label: Text(s.openAiForecast),
                    ),
                  ],
                ),
              ),
            ),
          ),
          const SizedBox(height: 16),

          // ── AI-CA-in-a-Box (Zero-CA Compliance Hub) Quick Link ────────────
          withAppStrings(
            context,
            (s) => Card(
              child: Padding(
                padding: const EdgeInsets.all(16),
                child: Wrap(
                  spacing: 12,
                  runSpacing: 8,
                  alignment: WrapAlignment.spaceBetween,
                  crossAxisAlignment: WrapCrossAlignment.center,
                  children: [
                    Column(
                      crossAxisAlignment: CrossAxisAlignment.start,
                      children: [
                        Text(
                          s.aiCaInABox,
                          style: const TextStyle(
                              fontSize: 15, fontWeight: FontWeight.w700),
                        ),
                        const SizedBox(height: 2),
                        Text(
                          s.aiCaInABoxSubtitle,
                          style: TextStyle(
                              fontSize: 12.5,
                              color: Theme.of(context).colorScheme.onSurfaceVariant),
                        ),
                      ],
                    ),
                    Wrap(
                      spacing: 10,
                      runSpacing: 8,
                      children: [
                        OutlinedButton.icon(
                          onPressed: () => showSmartEntryDialog(context),
                          icon: const Icon(Icons.auto_awesome, size: 17),
                          label: Text(s.smartEntry),
                        ),
                        ElevatedButton.icon(
                          style: ElevatedButton.styleFrom(
                            minimumSize: const Size(0, 40),
                          ),
                          onPressed: () =>
                              _fallbackNavigateRoute('reports:ai_ca'),
                          icon: const Icon(Icons.account_balance_outlined,
                              size: 18),
                          label: Text(s.openAiCaHub),
                        ),
                      ],
                    ),
                  ],
                ),
              ),
            ),
          ),
          const SizedBox(height: 24),

          // ── Inventory Alerts + Ageing + Top Customers ─────────────────────
          _AlertsAndWidgetsSection(
            inventoryAlerts: data.inventoryAlerts,
            widgetsAsync: widgetsAsync,
            onRetryWidgets: onRetryWidgets,
          ),
          const SizedBox(height: 8),
        ],
      ),
    );
  }
}

// ─── Cloud backup failure banner (SuperAdmin only) ──────────────────────────
class _CloudBackupFailureBanner extends StatelessWidget {
  const _CloudBackupFailureBanner({this.onOpenSettings});

  final VoidCallback? onOpenSettings;

  @override
  Widget build(BuildContext context) {
    return Container(
      key: const ValueKey('dashboard_cloud_backup_failure_banner'),
      width: double.infinity,
      padding: const EdgeInsets.symmetric(horizontal: 14, vertical: 10),
      decoration: BoxDecoration(
        color: AppTheme.statusError.withValues(alpha: 0.1),
        borderRadius: BorderRadius.circular(8),
        border: Border.all(color: AppTheme.statusError.withValues(alpha: 0.45)),
      ),
      child: Wrap(
        spacing: 12,
        runSpacing: 8,
        alignment: WrapAlignment.spaceBetween,
        crossAxisAlignment: WrapCrossAlignment.center,
        children: [
          const Row(
            mainAxisSize: MainAxisSize.min,
            children: [
              Icon(
                Icons.cloud_off_outlined,
                size: 18,
                color: AppTheme.statusError,
              ),
              SizedBox(width: 8),
              Flexible(
                child: Text(
                  'Google Drive automatic backup failed — open Settings to retry',
                  style: TextStyle(
                    fontSize: 13,
                    fontWeight: FontWeight.w600,
                    color: AppTheme.statusError,
                  ),
                ),
              ),
            ],
          ),
          if (onOpenSettings != null)
            TextButton(
              style: TextButton.styleFrom(
                foregroundColor: AppTheme.statusError,
                visualDensity: VisualDensity.compact,
              ),
              onPressed: onOpenSettings,
              child: const Text('Open Settings'),
            ),
        ],
      ),
    );
  }
}

// ─── Greeting header ─────────────────────────────────────────────────────────
class _GreetingHeader extends StatelessWidget {
  const _GreetingHeader({required this.userName});
  final String userName;

  String _greeting(AppStrings s) {
    final h = DateTime.now().hour;
    if (h < 12) return s.goodMorning;
    if (h < 17) return s.goodAfternoon;
    return s.goodEvening;
  }

  @override
  Widget build(BuildContext context) {
    return withAppStrings(context, (s) {
      return Column(
        crossAxisAlignment: CrossAxisAlignment.start,
        children: [
          Text(
            '${_greeting(s)}, $userName',
            style: Theme.of(context).textTheme.headlineMedium,
          ),
          const SizedBox(height: 4),
          Text(
            s.businessOverviewSubtitle,
            style: Theme.of(context).textTheme.bodyMedium,
          ),
        ],
      );
    });
  }
}

class _AiGuardianCard extends ConsumerStatefulWidget {
  const _AiGuardianCard({
    this.onNavigate,
  });

  final void Function(String label, {int inventoryTab, int subTab})? onNavigate;

  @override
  ConsumerState<_AiGuardianCard> createState() => _AiGuardianCardState();
}

class _AiGuardianCardState extends ConsumerState<_AiGuardianCard> {
  bool _scanRequested = false;

  void _handleTargetRoute(String targetRoute) {
    final onNavigate = widget.onNavigate;
    if (onNavigate == null) return;
    switch (targetRoute) {
      case 'purchases':
        onNavigate('Purchases');
      case 'inventory':
        onNavigate('Inventory');
      case 'vouchers':
        onNavigate('Receipts');
      case 'reports:daybook':
        onNavigate('Reports', subTab: 8);
      case 'reports:ledger':
        onNavigate('Reports', subTab: 5);
      default:
        onNavigate('Reports');
    }
  }

  @override
  Widget build(BuildContext context) {
    final anomaliesAsync =
        _scanRequested ? ref.watch(aiAnomaliesProvider) : null;
    final s = ref.watch(appStringsProvider);
    final theme = Theme.of(context);
    final secondaryColor = theme.colorScheme.onSurfaceVariant;

    return Card(
      child: Padding(
        padding: const EdgeInsets.all(AppTheme.cardPadding),
        child: Column(
          crossAxisAlignment: CrossAxisAlignment.start,
          children: [
            Row(
              mainAxisAlignment: MainAxisAlignment.spaceBetween,
              children: [
                Row(
                  children: [
                    const Icon(Icons.shield_outlined,
                        size: 18, color: AppTheme.primaryBlue),
                    const SizedBox(width: 8),
                    Text(s.aiGuardian, style: theme.textTheme.titleMedium),
                  ],
                ),
                if (_scanRequested)
                  IconButton(
                    tooltip: 'Re-run Anomaly Scan',
                    onPressed: () => ref.invalidate(aiAnomaliesProvider),
                    icon: const Icon(Icons.refresh, size: 18),
                  ),
              ],
            ),
            const SizedBox(height: 10),
            if (!_scanRequested)
              Wrap(
                spacing: 12,
                runSpacing: 8,
                crossAxisAlignment: WrapCrossAlignment.center,
                children: [
                  Text(
                    s.aiGuardianSubtitle,
                    style: TextStyle(
                      fontSize: 13,
                      color: secondaryColor,
                    ),
                  ),
                  OutlinedButton.icon(
                    onPressed: () => setState(() => _scanRequested = true),
                    icon: const Icon(Icons.play_arrow_outlined, size: 18),
                    label: Text(s.runHealthAndAnomalyScan),
                  ),
                ],
              )
            else
              anomaliesAsync!.when(
              data: (alerts) {
                if (alerts.isEmpty) {
                  return const Row(
                    children: [
                      Icon(Icons.check_circle_outline,
                          size: 16, color: AppTheme.statusSuccess),
                      SizedBox(width: 8),
                      Text(
                        'All clear — no anomalies detected',
                        style: TextStyle(
                          fontSize: 13,
                          color: AppTheme.statusSuccess,
                          fontWeight: FontWeight.w600,
                        ),
                      ),
                    ],
                  );
                }
                return Column(
                  children: alerts.map((a) {
                    final isHigh = a.severity.toLowerCase() == 'high';
                    final color =
                        isHigh ? AppTheme.statusError : AppTheme.statusWarning;
                    return InkWell(
                      onTap: () => _handleTargetRoute(a.targetRoute),
                      borderRadius: BorderRadius.circular(6),
                      child: Padding(
                        padding: const EdgeInsets.symmetric(
                            vertical: 6, horizontal: 4),
                        child: Row(
                          children: [
                            Container(
                              padding: const EdgeInsets.symmetric(
                                  horizontal: 8, vertical: 2),
                              decoration: BoxDecoration(
                                color: color.withAlpha(20),
                                borderRadius: BorderRadius.circular(4),
                                border: Border.all(color: color.withAlpha(90)),
                              ),
                              child: Text(
                                a.severity,
                                style: TextStyle(
                                  fontSize: 11,
                                  fontWeight: FontWeight.w700,
                                  color: color,
                                ),
                              ),
                            ),
                            const SizedBox(width: 10),
                            Expanded(
                              child: Column(
                                crossAxisAlignment: CrossAxisAlignment.start,
                                children: [
                                  Text(
                                    a.title,
                                    style: const TextStyle(
                                      fontSize: 13,
                                      fontWeight: FontWeight.w600,
                                    ),
                                  ),
                                  if (a.description.isNotEmpty)
                                    Text(
                                      a.description,
                                      style: TextStyle(
                                        fontSize: 12,
                                        color: secondaryColor,
                                      ),
                                    ),
                                ],
                              ),
                            ),
                            Icon(Icons.chevron_right,
                                size: 18, color: secondaryColor),
                          ],
                        ),
                      ),
                    );
                  }).toList(),
                );
              },
              loading: () => const LinearProgressIndicator(minHeight: 2),
              error: (_, _) => Text(
                'AI Guardian unavailable',
                style: TextStyle(fontSize: 12, color: secondaryColor),
              ),
            ),
          ],
        ),
      ),
    );
  }
}

// ─── KPI Grid ─────────────────────────────────────────────────────────────────
@visibleForTesting
Widget buildDashboardKpiGrid(DashboardKpiDto kpis) => _KpiGrid(kpis: kpis);

class _KpiGrid extends StatelessWidget {
  const _KpiGrid({required this.kpis});
  final DashboardKpiDto kpis;

  static bool _hasProviderScope(BuildContext context) {
    try {
      ProviderScope.containerOf(context, listen: false);
      return true;
    } on StateError {
      return false;
    }
  }

  @override
  Widget build(BuildContext context) {
    if (_hasProviderScope(context)) {
      return Consumer(
        builder: (ctx, ref, _) =>
            _buildGrid(ctx, ref.watch(appStringsProvider)),
      );
    }
    return _buildGrid(context, const AppStrings(AppLanguage.en));
  }

  Widget _buildGrid(BuildContext context, AppStrings s) {
    final cards = [
      KpiCard(
          title: s.todaysSales,
          value: kpis.todaysSales,
          accent: AppTheme.kpiSales,
          icon: Icons.point_of_sale_outlined),
      KpiCard(
          title: s.monthlySales,
          value: kpis.monthlySales,
          accent: AppTheme.kpiMonthlySales,
          icon: Icons.trending_up_outlined),
      KpiCard(
          title: s.receivable,
          value: kpis.receivable,
          accent: AppTheme.kpiReceivable,
          icon: Icons.call_received_outlined),
      KpiCard(
          title: s.payable,
          value: kpis.payable,
          accent: AppTheme.kpiPayable,
          icon: Icons.call_made_outlined),
      KpiCard(
          title: s.cashBalance,
          value: kpis.cashBalance,
          accent: AppTheme.kpiCash,
          icon: Icons.account_balance_wallet_outlined),
      KpiCard(
          title: s.bankBalance,
          value: kpis.bankBalance,
          accent: AppTheme.kpiBank,
          icon: Icons.account_balance_outlined),
      KpiCard(
          title: s.stockValue,
          value: kpis.stockValue,
          accent: AppTheme.kpiStock,
          icon: Icons.inventory_2_outlined),
      KpiCard(
          title: s.netProfit,
          value: kpis.netProfit,
          accent: AppTheme.kpiProfit,
          icon: Icons.bar_chart_outlined),
    ];

    return LayoutBuilder(builder: (ctx, c) {
      final cols = _columns(c.maxWidth);
      const spacing = 16.0;
      final rows = <Widget>[];
      for (int i = 0; i < cards.length; i += cols) {
        final rowCards = cards.sublist(i, (i + cols).clamp(0, cards.length));
        if (rows.isNotEmpty) rows.add(const SizedBox(height: spacing));
        rows.add(
          IntrinsicHeight(
            child: Row(
              crossAxisAlignment: CrossAxisAlignment.stretch,
              children: [
                for (int j = 0; j < cols; j++) ...[
                  if (j > 0) const SizedBox(width: spacing),
                  Expanded(
                    child: j < rowCards.length
                        ? rowCards[j]
                        : const SizedBox.shrink(),
                  ),
                ],
              ],
            ),
          ),
        );
      }
      return Column(
        mainAxisSize: MainAxisSize.min,
        children: rows,
      );
    });
  }

  int _columns(double w) {
    if (w >= _kDesktopBreakpoint) return 4;
    if (w >= _kTabletBreakpoint) return 4;
    if (w >= _kMobileBreakpoint) return 2;
    return 1;
  }
}

// ─── Analytics row (Trend + Pending Actions + Cash/Bank) ────────────────────
class _AnalyticsRow extends StatelessWidget {
  const _AnalyticsRow({
    required this.kpis,
    required this.pendingActions,
    this.onNavigate,
  });
  final DashboardKpiDto kpis;
  final DashboardPendingActionDto pendingActions;
  final void Function(String label, {int inventoryTab, int subTab})? onNavigate;

  @override
  Widget build(BuildContext context) {
    return LayoutBuilder(builder: (ctx, c) {
      final isWide = c.maxWidth >= _kTabletBreakpoint;
      if (isWide) {
        return IntrinsicHeight(
          child: Row(
            crossAxisAlignment: CrossAxisAlignment.stretch,
            children: [
              const Expanded(flex: 5, child: TrendChart()),
              const SizedBox(width: 16),
              Expanded(
                flex: 2,
                child: PendingActions(
                  data: pendingActions,
                  onNavigate: onNavigate,
                ),
              ),
              const SizedBox(width: 16),
              Expanded(flex: 2, child: _CashBankCard(kpis: kpis)),
            ],
          ),
        );
      }
      return Column(
        crossAxisAlignment: CrossAxisAlignment.stretch,
        children: [
          const TrendChart(),
          const SizedBox(height: 16),
          PendingActions(data: pendingActions, onNavigate: onNavigate),
          const SizedBox(height: 16),
          _CashBankCard(kpis: kpis),
        ],
      );
    });
  }
}

// ─── Cash & Bank summary card ────────────────────────────────────────────────
class _CashBankCard extends StatelessWidget {
  const _CashBankCard({required this.kpis});
  final DashboardKpiDto kpis;

  @override
  Widget build(BuildContext context) {
    final theme = Theme.of(context);
    return withAppStrings(context, (s) {
      return Card(
        child: Padding(
          padding: const EdgeInsets.all(AppTheme.cardPadding),
          child: Column(
            crossAxisAlignment: CrossAxisAlignment.start,
            mainAxisSize: MainAxisSize.min,
            children: [
              Row(
                children: [
                  Icon(Icons.account_balance_outlined,
                      size: 16, color: theme.colorScheme.onSurfaceVariant),
                  const SizedBox(width: 8),
                  Expanded(
                    child: Text(
                      s.cashAndBank,
                      style: theme.textTheme.titleMedium,
                      overflow: TextOverflow.ellipsis,
                    ),
                  ),
                ],
              ),
              const SizedBox(height: 16),
              _ValueRow(
                label: s.cashBalance,
                value: kpis.cashBalance,
                accent: AppTheme.kpiCash,
              ),
              const Divider(height: 20),
              _ValueRow(
                label: s.bankBalance,
                value: kpis.bankBalance,
                accent: AppTheme.kpiBank,
              ),
              const Divider(height: 20),
              _ValueRow(
                label: s.totalLiquid,
                value: kpis.cashBalance + kpis.bankBalance,
                accent: theme.colorScheme.onSurface,
                isBold: true,
              ),
            ],
          ),
        ),
      );
    });
  }
}

class _ValueRow extends StatelessWidget {
  const _ValueRow({
    required this.label,
    required this.value,
    required this.accent,
    this.isBold = false,
  });
  final String label;
  final num value;
  final Color accent;
  final bool isBold;

  @override
  Widget build(BuildContext context) {
    return Row(
      mainAxisAlignment: MainAxisAlignment.spaceBetween,
      children: [
        Expanded(
          child: Text(
            label,
            style: Theme.of(context).textTheme.bodyMedium,
            overflow: TextOverflow.ellipsis,
          ),
        ),
        const SizedBox(width: 8),
        Text(
          formatInr(value),
          style: AppTheme.tabularNumber.copyWith(
            fontWeight: isBold ? FontWeight.w700 : FontWeight.w600,
            color: accent,
            fontSize: 14,
          ),
        ),
      ],
    );
  }
}

// ─── Alerts + V2 Live Widgets Section ────────────────────────────────────────
class _AlertsAndWidgetsSection extends StatelessWidget {
  const _AlertsAndWidgetsSection({
    required this.inventoryAlerts,
    required this.widgetsAsync,
    required this.onRetryWidgets,
  });

  final List<DashboardInventoryAlertDto> inventoryAlerts;
  final AsyncValue<DashboardWidgetsDto> widgetsAsync;
  final VoidCallback onRetryWidgets;

  @override
  Widget build(BuildContext context) {
    return widgetsAsync.when(
      data: (widgets) => Column(
        crossAxisAlignment: CrossAxisAlignment.stretch,
        children: [
          LayoutBuilder(builder: (ctx, c) {
            final isWide = c.maxWidth >= _kTabletBreakpoint;
            if (isWide) {
              return Row(
                crossAxisAlignment: CrossAxisAlignment.start,
                children: [
                  Expanded(
                    flex: 3,
                    child: InventoryAlerts(data: inventoryAlerts),
                  ),
                  const SizedBox(width: 16),
                  Expanded(
                    flex: 3,
                    child: _AgeingCard(
                      receivable: widgets.receivableAgeing,
                      payable: widgets.payableAgeing,
                    ),
                  ),
                  const SizedBox(width: 16),
                  Expanded(
                    flex: 3,
                    child: _TopCustomersCard(customers: widgets.topCustomers),
                  ),
                ],
              );
            }
            return Column(
              crossAxisAlignment: CrossAxisAlignment.stretch,
              children: [
                InventoryAlerts(data: inventoryAlerts),
                const SizedBox(height: 16),
                _AgeingCard(
                  receivable: widgets.receivableAgeing,
                  payable: widgets.payableAgeing,
                ),
                const SizedBox(height: 16),
                _TopCustomersCard(customers: widgets.topCustomers),
              ],
            );
          }),
          const SizedBox(height: 24),
          LayoutBuilder(builder: (ctx, c) {
            final isWide = c.maxWidth >= _kTabletBreakpoint;
            if (isWide) {
              return Row(
                crossAxisAlignment: CrossAxisAlignment.start,
                children: [
                  Expanded(
                    flex: 3,
                    child: _FastMovingCard(
                        products: widgets.fastMovingProducts),
                  ),
                  const SizedBox(width: 16),
                  Expanded(
                    flex: 6,
                    child: _RecentTransactionsCard(
                        transactions: widgets.recentTransactions),
                  ),
                ],
              );
            }
            return Column(
              crossAxisAlignment: CrossAxisAlignment.stretch,
              children: [
                _FastMovingCard(products: widgets.fastMovingProducts),
                const SizedBox(height: 16),
                _RecentTransactionsCard(
                    transactions: widgets.recentTransactions),
              ],
            );
          }),
        ],
      ),
      loading: () => Column(
        crossAxisAlignment: CrossAxisAlignment.stretch,
        children: [
          InventoryAlerts(data: inventoryAlerts),
          const SizedBox(height: 16),
          Card(
            child: Padding(
              padding: const EdgeInsets.all(24),
              child: Center(
                child: Row(
                  mainAxisSize: MainAxisSize.min,
                  children: [
                    const SizedBox(
                      width: 16,
                      height: 16,
                      child: CircularProgressIndicator(strokeWidth: 2),
                    ),
                    const SizedBox(width: 12),
                    Text('Loading live business widgets…',
                        style: TextStyle(
                            color: Theme.of(context).colorScheme.onSurfaceVariant)),
                  ],
                ),
              ),
            ),
          ),
        ],
      ),
      error: (err, _) => Column(
        crossAxisAlignment: CrossAxisAlignment.stretch,
        children: [
          InventoryAlerts(data: inventoryAlerts),
          const SizedBox(height: 16),
          Card(
            child: Padding(
              padding: const EdgeInsets.all(AppTheme.cardPadding),
              child: Row(
                children: [
                  const Icon(Icons.error_outline,
                      color: AppTheme.statusError, size: 20),
                  const SizedBox(width: 12),
                  Expanded(
                    child: Text(
                      'Failed to load live widgets: $err',
                      style: Theme.of(context).textTheme.bodyMedium,
                    ),
                  ),
                  TextButton(
                    onPressed: onRetryWidgets,
                    child: const Text('Retry'),
                  ),
                ],
              ),
            ),
          ),
        ],
      ),
    );
  }
}

class _AgeingCard extends StatelessWidget {
  const _AgeingCard({required this.receivable, required this.payable});
  final DashboardAgeingBucketsDto receivable;
  final DashboardAgeingBucketsDto payable;

  @override
  Widget build(BuildContext context) {
    return Card(
      child: Padding(
        padding: const EdgeInsets.all(AppTheme.cardPadding),
        child: Column(
          crossAxisAlignment: CrossAxisAlignment.start,
          mainAxisSize: MainAxisSize.min,
          children: [
            Row(
              children: [
                Icon(Icons.schedule_outlined,
                    size: 16,
                    color: Theme.of(context).colorScheme.onSurfaceVariant),
                const SizedBox(width: 8),
                Expanded(
                  child: withAppStrings(
                    context,
                    (s) => Text(
                      s.receivablePayableAgeing,
                      style: Theme.of(context).textTheme.titleMedium,
                    ),
                  ),
                ),
              ],
            ),
            const SizedBox(height: 14),
            _AgeingHeaderRow(),
            const Divider(height: 14),
            _AgeingBucketRow(
              label: '0–30 days',
              recv: receivable.bucket0To30,
              pay: payable.bucket0To30,
            ),
            const Divider(height: 14),
            _AgeingBucketRow(
              label: '31–60 days',
              recv: receivable.bucket31To60,
              pay: payable.bucket31To60,
            ),
            const Divider(height: 14),
            _AgeingBucketRow(
              label: '61–90 days',
              recv: receivable.bucket61To90,
              pay: payable.bucket61To90,
            ),
            const Divider(height: 14),
            _AgeingBucketRow(
              label: '90+ days',
              recv: receivable.bucket90Plus,
              pay: payable.bucket90Plus,
              highlightOverdue: true,
            ),
          ],
        ),
      ),
    );
  }
}

class _AgeingHeaderRow extends StatelessWidget {
  @override
  Widget build(BuildContext context) {
    final style = Theme.of(context)
        .textTheme
        .bodySmall
        ?.copyWith(fontWeight: FontWeight.w700);
    return Row(
      children: [
        Expanded(flex: 3, child: Text('Bucket', style: style)),
        Expanded(
          flex: 3,
          child: Text('Receivable', textAlign: TextAlign.right, style: style),
        ),
        Expanded(
          flex: 3,
          child: Text('Payable', textAlign: TextAlign.right, style: style),
        ),
      ],
    );
  }
}

class _AgeingBucketRow extends StatelessWidget {
  const _AgeingBucketRow({
    required this.label,
    required this.recv,
    required this.pay,
    this.highlightOverdue = false,
  });

  final String label;
  final num recv;
  final num pay;
  final bool highlightOverdue;

  @override
  Widget build(BuildContext context) {
    final recvColor = highlightOverdue && recv > 0
        ? AppTheme.statusError
        : AppTheme.kpiReceivable;
    final payColor = highlightOverdue && pay > 0
        ? AppTheme.statusError
        : AppTheme.kpiPayable;

    return Row(
      children: [
        Expanded(
          flex: 3,
          child: Text(label, style: Theme.of(context).textTheme.bodyMedium),
        ),
        Expanded(
          flex: 3,
          child: Text(
            formatInr(recv),
            textAlign: TextAlign.right,
            style: AppTheme.tabularNumber.copyWith(
                fontSize: 13, fontWeight: FontWeight.w600, color: recvColor),
          ),
        ),
        Expanded(
          flex: 3,
          child: Text(
            formatInr(pay),
            textAlign: TextAlign.right,
            style: AppTheme.tabularNumber.copyWith(
                fontSize: 13, fontWeight: FontWeight.w600, color: payColor),
          ),
        ),
      ],
    );
  }
}

class _TopCustomersCard extends StatelessWidget {
  const _TopCustomersCard({required this.customers});
  final List<DashboardTopCustomerDto> customers;

  @override
  Widget build(BuildContext context) {
    return Card(
      child: Padding(
        padding: const EdgeInsets.all(AppTheme.cardPadding),
        child: Column(
          crossAxisAlignment: CrossAxisAlignment.start,
          mainAxisSize: MainAxisSize.min,
          children: [
            Row(
              children: [
                Icon(Icons.people_outline,
                    size: 16,
                    color: Theme.of(context).colorScheme.onSurfaceVariant),
                const SizedBox(width: 8),
                withAppStrings(
                  context,
                  (s) => Text(
                    s.topCustomers,
                    style: Theme.of(context).textTheme.titleMedium,
                  ),
                ),
              ],
            ),
            const SizedBox(height: 16),
            if (customers.isEmpty)
              Padding(
                padding: const EdgeInsets.symmetric(vertical: 20),
                child: Center(
                  child: withAppStrings(
                    context,
                    (s) => Text(
                      s.noDataYet,
                      style: Theme.of(context).textTheme.bodySmall,
                    ),
                  ),
                ),
              )
            else
              ListView.separated(
                shrinkWrap: true,
                physics: const NeverScrollableScrollPhysics(),
                itemCount: customers.length > 5 ? 5 : customers.length,
                separatorBuilder: (ctx, idx) => const Divider(height: 14),
                itemBuilder: (ctx, i) {
                  final c = customers[i];
                  return Row(
                    children: [
                      Expanded(
                        child: Text(
                          c.partyName,
                          style: Theme.of(context)
                              .textTheme
                              .bodyLarge
                              ?.copyWith(fontSize: 13, fontWeight: FontWeight.w600),
                          overflow: TextOverflow.ellipsis,
                        ),
                      ),
                      const SizedBox(width: 8),
                      Text(
                        formatInr(c.totalSales),
                        style: AppTheme.tabularNumber.copyWith(
                          fontSize: 13,
                          fontWeight: FontWeight.w700,
                          color: AppTheme.kpiSales,
                        ),
                      ),
                    ],
                  );
                },
              ),
          ],
        ),
      ),
    );
  }
}

class _FastMovingCard extends StatelessWidget {
  const _FastMovingCard({required this.products});
  final List<DashboardFastMovingProductDto> products;

  @override
  Widget build(BuildContext context) {
    return Card(
      child: Padding(
        padding: const EdgeInsets.all(AppTheme.cardPadding),
        child: Column(
          crossAxisAlignment: CrossAxisAlignment.start,
          mainAxisSize: MainAxisSize.min,
          children: [
            Row(
              children: [
                Icon(Icons.bolt_outlined,
                    size: 16,
                    color: Theme.of(context).colorScheme.onSurfaceVariant),
                const SizedBox(width: 8),
                Text('Fast-Moving Products',
                    style: Theme.of(context).textTheme.titleMedium),
              ],
            ),
            const SizedBox(height: 16),
            if (products.isEmpty)
              Padding(
                padding: const EdgeInsets.symmetric(vertical: 20),
                child: Center(
                  child: Text('No product movement recorded yet.',
                      style: Theme.of(context).textTheme.bodySmall),
                ),
              )
            else
              ListView.separated(
                shrinkWrap: true,
                physics: const NeverScrollableScrollPhysics(),
                itemCount: products.length > 5 ? 5 : products.length,
                separatorBuilder: (ctx, idx) => const Divider(height: 14),
                itemBuilder: (ctx, i) {
                  final p = products[i];
                  return Row(
                    children: [
                      Expanded(
                        child: Text(
                          p.productName,
                          style: Theme.of(context)
                              .textTheme
                              .bodyLarge
                              ?.copyWith(fontSize: 13, fontWeight: FontWeight.w600),
                          overflow: TextOverflow.ellipsis,
                        ),
                      ),
                      const SizedBox(width: 8),
                      Container(
                        padding: const EdgeInsets.symmetric(
                            horizontal: 8, vertical: 3),
                        decoration: BoxDecoration(
                          color: AppTheme.kpiStock.withAlpha(20),
                          borderRadius: BorderRadius.circular(10),
                        ),
                        child: Text(
                          '${p.quantitySold} units',
                          style: const TextStyle(
                            fontSize: 12,
                            fontWeight: FontWeight.w600,
                            color: AppTheme.kpiStock,
                          ),
                        ),
                      ),
                    ],
                  );
                },
              ),
          ],
        ),
      ),
    );
  }
}

class _RecentTransactionsCard extends StatelessWidget {
  const _RecentTransactionsCard({required this.transactions});
  final List<DashboardRecentTransactionDto> transactions;

  @override
  Widget build(BuildContext context) {
    return Card(
      child: Padding(
        padding: const EdgeInsets.all(AppTheme.cardPadding),
        child: Column(
          crossAxisAlignment: CrossAxisAlignment.start,
          mainAxisSize: MainAxisSize.min,
          children: [
            Row(
              children: [
                Icon(Icons.receipt_long_outlined,
                    size: 16,
                    color: Theme.of(context).colorScheme.onSurfaceVariant),
                const SizedBox(width: 8),
                Text('Recent Transactions',
                    style: Theme.of(context).textTheme.titleMedium),
              ],
            ),
            const SizedBox(height: 16),
            if (transactions.isEmpty)
              Padding(
                padding: const EdgeInsets.symmetric(vertical: 20),
                child: Center(
                  child: Text('No recent transactions found.',
                      style: Theme.of(context).textTheme.bodySmall),
                ),
              )
            else
              ListView.separated(
                shrinkWrap: true,
                physics: const NeverScrollableScrollPhysics(),
                itemCount: transactions.length > 8 ? 8 : transactions.length,
                separatorBuilder: (ctx, idx) => const Divider(height: 14),
                itemBuilder: (ctx, i) {
                  final t = transactions[i];
                  final d = t.date;
                  final dateStr =
                      '${d.year}-${d.month.toString().padLeft(2, '0')}-${d.day.toString().padLeft(2, '0')}';
                  return Row(
                    children: [
                      SizedBox(
                        width: 88,
                        child: Text(dateStr,
                            style: Theme.of(context).textTheme.bodySmall),
                      ),
                      Expanded(
                        child: Column(
                          crossAxisAlignment: CrossAxisAlignment.start,
                          children: [
                            Text(
                              '${t.voucherNo} · ${t.type}',
                              style: Theme.of(context)
                                  .textTheme
                                  .bodyLarge
                                  ?.copyWith(
                                      fontSize: 13, fontWeight: FontWeight.w600),
                              overflow: TextOverflow.ellipsis,
                            ),
                            if (t.narration.isNotEmpty)
                              Text(
                                t.narration,
                                style: Theme.of(context).textTheme.bodySmall,
                                overflow: TextOverflow.ellipsis,
                              ),
                          ],
                        ),
                      ),
                      const SizedBox(width: 12),
                      Column(
                        crossAxisAlignment: CrossAxisAlignment.end,
                        children: [
                          Text(
                            formatInr(t.amount),
                            style: AppTheme.tabularNumber.copyWith(
                              fontSize: 13,
                              fontWeight: FontWeight.w700,
                              color: Theme.of(context).colorScheme.onSurface,
                            ),
                          ),
                          Text(
                            t.status,
                            style: TextStyle(
                              fontSize: 11,
                              fontWeight: FontWeight.w600,
                              color: t.status == 'Posted'
                                  ? AppTheme.statusSuccess
                                  : AppTheme.statusWarning,
                            ),
                          ),
                        ],
                      ),
                    ],
                  );
                },
              ),
          ],
        ),
      ),
    );
  }
}
