import 'package:material_ui/material_ui.dart';
import '../../../../app/theme/theme.dart';
import '../../../../core/l10n/app_strings.dart';
import '../../domain/dashboard_models.dart';

class PendingActions extends StatelessWidget {
  const PendingActions({super.key, required this.data, this.onNavigate});
  final DashboardPendingActionDto data;
  final void Function(String label, {int inventoryTab, int subTab})? onNavigate;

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
                  Icon(Icons.pending_actions_outlined,
                      size: 16, color: theme.colorScheme.onSurfaceVariant),
                  const SizedBox(width: 8),
                  Expanded(
                    child: Text(
                      s.pendingActions,
                      style: theme.textTheme.titleMedium,
                      overflow: TextOverflow.ellipsis,
                    ),
                  ),
                ],
              ),
              const SizedBox(height: 16),
              _PendingRow(
                label: s.overdueReceivables,
                count: data.overdueReceivables,
                accent: AppTheme.statusError,
                icon: Icons.call_received_outlined,
                onTap: onNavigate == null
                    ? null
                    : () => onNavigate!('Reports', subTab: 2),
              ),
              const Divider(height: 16),
              _PendingRow(
                label: s.unpostedVouchers,
                count: data.unpostedVouchers,
                accent: AppTheme.statusWarning,
                icon: Icons.receipt_long_outlined,
                onTap: onNavigate == null
                    ? null
                    : () => onNavigate!('Receipts', subTab: 0),
              ),
              const Divider(height: 16),
              _PendingRow(
                label: s.lowStockItems,
                count: data.lowStock,
                accent: AppTheme.statusWarning,
                icon: Icons.inventory_2_outlined,
                onTap: onNavigate == null
                    ? null
                    : () => onNavigate!('Inventory', inventoryTab: 0),
              ),
              const Divider(height: 16),
              _PendingRow(
                label: s.expiringStock30d,
                count: data.expiringStockCount,
                accent: AppTheme.statusError,
                icon: Icons.event_busy_outlined,
                onTap: onNavigate == null
                    ? null
                    : () => onNavigate!('Inventory', inventoryTab: 1),
              ),
              const Divider(height: 16),
              _PendingRow(
                label: s.pendingCheques,
                count: data.pendingChequesCount,
                accent: AppTheme.statusInfo,
                icon: Icons.account_balance_wallet_outlined,
                onTap: onNavigate == null
                    ? null
                    : () => onNavigate!('Receipts', subTab: 2),
              ),
            ],
          ),
        ),
      );
    });
  }
}

class _PendingRow extends StatelessWidget {
  const _PendingRow({
    required this.label,
    required this.count,
    required this.accent,
    required this.icon,
    this.onTap,
  });

  final String label;
  final int count;
  final Color accent;
  final IconData icon;
  final VoidCallback? onTap;

  @override
  Widget build(BuildContext context) {
    final row = Row(
      children: [
        Icon(icon, size: 16, color: accent),
        const SizedBox(width: 10),
        Expanded(
          child: Text(label, style: Theme.of(context).textTheme.bodyMedium),
        ),
        Container(
          constraints: const BoxConstraints(minWidth: 28),
          padding: const EdgeInsets.symmetric(horizontal: 8, vertical: 3),
          decoration: BoxDecoration(
            color: count > 0
                ? accent.withAlpha(20)
                : Theme.of(context).scaffoldBackgroundColor,
            borderRadius: BorderRadius.circular(12),
            border: Border.all(
              color: count > 0
                  ? accent.withAlpha(60)
                  : Theme.of(context).dividerColor,
            ),
          ),
          alignment: Alignment.center,
          child: Text(
            count.toString(),
            style: TextStyle(
              fontWeight: FontWeight.w700,
              fontSize: 12,
              color: count > 0
                  ? accent
                  : Theme.of(context).colorScheme.onSurfaceVariant,
            ),
          ),
        ),
      ],
    );
    if (onTap == null) return row;
    return InkWell(
      onTap: onTap,
      borderRadius: BorderRadius.circular(6),
      child: Padding(
        padding: const EdgeInsets.symmetric(vertical: 2),
        child: row,
      ),
    );
  }
}
