import 'package:material_ui/material_ui.dart';
import '../../../../app/theme/theme.dart';
import '../../../../core/l10n/app_strings.dart';

/// Quick-action descriptor.
class _Action {
  const _Action(this.label, this.shortcut, this.icon, this.accent);
  final String   label;
  final String   shortcut;
  final IconData icon;
  final Color    accent;
}

const List<_Action> _actions = [
  _Action('New Sale',     'F2', Icons.point_of_sale_outlined,               AppTheme.kpiSales),
  _Action('New Purchase', 'F3', Icons.shopping_cart_outlined,               AppTheme.kpiStock),
  _Action('Receipt',      'F4', Icons.account_balance_wallet_outlined,      AppTheme.kpiCash),
  _Action('Payment',      'F5', Icons.payment_outlined,                     AppTheme.kpiPayable),
  _Action('Customer',     'F6', Icons.person_outline,                       AppTheme.kpiMonthlySales),
  _Action('Supplier',     'F7', Icons.business_outlined,                    AppTheme.kpiBank),
  _Action('Inventory',    'F8', Icons.inventory_2_outlined,                 AppTheme.kpiStock),
];

/// Quick Actions bar — keyboard shortcuts F2–F5 via Focus/Shortcuts.
class QuickActions extends StatelessWidget {
  const QuickActions({super.key, this.onNavigate});

  final void Function(String label, {int inventoryTab, int subTab})? onNavigate;

  String _localizedLabel(AppStrings s, String key) {
    return switch (key) {
      'New Sale' => s.newSale,
      'New Purchase' => s.newPurchase,
      'Receipt' => s.quickActionReceipt,
      'Payment' => s.payment,
      'Customer' => s.customer,
      'Supplier' => s.supplier,
      'Inventory' => s.inventory,
      _ => key,
    };
  }

  @override
  Widget build(BuildContext context) {
    return withAppStrings(context, (s) {
      return Column(
        crossAxisAlignment: CrossAxisAlignment.start,
        children: [
          Text(s.quickActions, style: Theme.of(context).textTheme.titleMedium),
          const SizedBox(height: 12),
          // Use Wrap so items reflow naturally — no overflow.
          Wrap(
            spacing: 12,
            runSpacing: 12,
            children: _actions
                .map((a) => _ActionChip(
                      action: a,
                      displayLabel: _localizedLabel(s, a.label),
                      onNavigate: onNavigate,
                    ))
                .toList(),
          ),
        ],
      );
    });
  }
}

class _ActionChip extends StatefulWidget {
  const _ActionChip({
    required this.action,
    required this.displayLabel,
    this.onNavigate,
  });
  final _Action action;
  final String displayLabel;
  final void Function(String label, {int inventoryTab, int subTab})? onNavigate;

  @override
  State<_ActionChip> createState() => _ActionChipState();
}

class _ActionChipState extends State<_ActionChip> {
  bool _hovered = false;

  @override
  Widget build(BuildContext context) {
    final a = widget.action;
    final theme = Theme.of(context);
    final chip = MouseRegion(
      onEnter: (_) => setState(() => _hovered = true),
      onExit:  (_) => setState(() => _hovered = false),
      cursor: SystemMouseCursors.click,
      child: GestureDetector(
        onTap: () => _navigate(context, a.label),
        child: AnimatedContainer(
          duration: const Duration(milliseconds: 120),
          padding: const EdgeInsets.symmetric(horizontal: 14, vertical: 10),
          decoration: BoxDecoration(
            color: _hovered ? a.accent.withAlpha(15) : theme.colorScheme.surface,
            borderRadius: BorderRadius.circular(AppTheme.radiusButton),
            border: Border.all(
              color: _hovered ? a.accent : theme.dividerColor,
              width: _hovered ? 1.5 : 1.0,
            ),
          ),
          child: Row(
            mainAxisSize: MainAxisSize.min,
            children: [
              Icon(a.icon, size: 18, color: a.accent),
              const SizedBox(width: 8),
              Text(
                widget.displayLabel,
                style: TextStyle(
                  fontSize: 13,
                  fontWeight: FontWeight.w500,
                  color: theme.colorScheme.onSurface,
                ),
              ),
              if (a.shortcut.isNotEmpty) ...[
                const SizedBox(width: 8),
                Container(
                  padding:
                      const EdgeInsets.symmetric(horizontal: 6, vertical: 2),
                  decoration: BoxDecoration(
                    color: theme.scaffoldBackgroundColor,
                    borderRadius: BorderRadius.circular(4),
                    border: Border.all(color: theme.dividerColor),
                  ),
                  child: Text(
                    a.shortcut,
                    style: TextStyle(
                      fontSize: 10,
                      fontWeight: FontWeight.w600,
                      color: theme.colorScheme.onSurfaceVariant,
                    ),
                  ),
                ),
              ],
            ],
          ),
        ),
      ),
    );
    if (a.shortcut.isEmpty) return chip;
    return Tooltip(
      message: '${widget.displayLabel} (${a.shortcut})',
      waitDuration: const Duration(milliseconds: 350),
      child: chip,
    );
  }

  void _navigate(BuildContext context, String label) {
    if (widget.onNavigate != null) {
      switch (label) {
        case 'New Sale':
          widget.onNavigate!('Sales');
          return;
        case 'New Purchase':
          widget.onNavigate!('Purchases');
          return;
        case 'Receipt':
          widget.onNavigate!('Receipts', subTab: 0);
          return;
        case 'Payment':
          widget.onNavigate!('Payments');
          return;
        case 'Customer':
          widget.onNavigate!('Customers');
          return;
        case 'Supplier':
          widget.onNavigate!('Suppliers');
          return;
        case 'Inventory':
          widget.onNavigate!('Inventory', inventoryTab: 0);
          return;
      }
    }
    ScaffoldMessenger.of(context).showSnackBar(
      SnackBar(
        content: Text('Select "$label" from the left navigation sidebar.'),
        duration: const Duration(seconds: 2),
        behavior: SnackBarBehavior.floating,
        width: 340,
      ),
    );
  }
}
