import 'package:material_ui/material_ui.dart';
import '../../../../app/theme/theme.dart';
import '../../../../core/l10n/app_strings.dart';
import '../../domain/dashboard_models.dart';

class InventoryAlerts extends StatelessWidget {
  const InventoryAlerts({super.key, required this.data});
  final List<DashboardInventoryAlertDto> data;

  @override
  Widget build(BuildContext context) {
    return withAppStrings(context, (s) => Card(
      child: Padding(
        padding: const EdgeInsets.all(AppTheme.cardPadding),
        child: Column(
          crossAxisAlignment: CrossAxisAlignment.start,
          mainAxisSize: MainAxisSize.min,
          children: [
            // ── header ───────────────────────────────────────────────────
            Row(
              children: [
                const Icon(Icons.warning_amber_outlined,
                    size: 16, color: AppTheme.statusWarning),
                const SizedBox(width: 8),
                Expanded(
                  child: Text(s.lowStockAlerts,
                      style: Theme.of(context).textTheme.titleMedium),
                ),
                if (data.isNotEmpty)
                  Container(
                    padding: const EdgeInsets.symmetric(
                        horizontal: 8, vertical: 3),
                    decoration: BoxDecoration(
                      color: AppTheme.statusError.withAlpha(20),
                      borderRadius: BorderRadius.circular(12),
                    ),
                    child: Text(
                      '${data.length} item${data.length == 1 ? '' : 's'}',
                      style: const TextStyle(
                          fontSize: 12,
                          fontWeight: FontWeight.w700,
                          color: AppTheme.statusError),
                    ),
                  ),
              ],
            ),
            const SizedBox(height: 16),

            // ── list ─────────────────────────────────────────────────────
            if (data.isEmpty)
              Padding(
                padding: const EdgeInsets.symmetric(vertical: 24),
                child: Center(
                  child: Column(
                    mainAxisSize: MainAxisSize.min,
                    children: [
                      const Icon(Icons.check_circle_outline,
                          size: 32, color: AppTheme.statusSuccess),
                      const SizedBox(height: 8),
                      Text(s.allStockHealthy,
                          style: Theme.of(context).textTheme.bodySmall),
                    ],
                  ),
                ),
              )
            else
              ListView.separated(
                shrinkWrap: true,
                physics: const NeverScrollableScrollPhysics(),
                // Cap at 10 in the dashboard widget; full list in dedicated page
                itemCount: data.length > 10 ? 10 : data.length,
                separatorBuilder: (ctx, idx) => const Divider(height: 16),
                itemBuilder: (ctx, i) => _AlertRow(alert: data[i]),
              ),
          ],
        ),
      ),
    ));
  }
}

class _AlertRow extends StatelessWidget {
  const _AlertRow({required this.alert});
  final DashboardInventoryAlertDto alert;

  @override
  Widget build(BuildContext context) {
    final deficit = alert.reorderLevel - alert.currentStock;
    return Row(
      children: [
        // Stock level indicator dot
        Container(
          width: 8,
          height: 8,
          decoration: const BoxDecoration(
            color: AppTheme.statusError,
            shape: BoxShape.circle,
          ),
        ),
        const SizedBox(width: 10),
        Expanded(
          child: Column(
            crossAxisAlignment: CrossAxisAlignment.start,
            children: [
              Text(
                alert.productName,
                style: Theme.of(context)
                    .textTheme
                    .bodyLarge
                    ?.copyWith(fontWeight: FontWeight.w600, fontSize: 13),
                overflow: TextOverflow.ellipsis,
              ),
              Text(
                alert.productCode,
                style: Theme.of(context).textTheme.bodySmall,
              ),
            ],
          ),
        ),
        const SizedBox(width: 8),
        Column(
          crossAxisAlignment: CrossAxisAlignment.end,
          children: [
            Text(
              '${alert.currentStock}',
              style: const TextStyle(
                  fontSize: 14,
                  fontWeight: FontWeight.w700,
                  color: AppTheme.statusError),
            ),
            Text(
              'Reorder: ${alert.reorderLevel}  (↓$deficit)',
              style: Theme.of(context)
                  .textTheme
                  .bodySmall
                  ?.copyWith(fontSize: 11),
            ),
          ],
        ),
      ],
    );
  }
}
