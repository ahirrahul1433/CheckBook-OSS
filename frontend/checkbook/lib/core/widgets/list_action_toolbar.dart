import 'package:material_ui/material_ui.dart';
import '../../app/theme/theme.dart';

/// Descriptor for a single action button inside [ListActionToolbar].
class ListToolbarAction {
  const ListToolbarAction({
    required this.icon,
    required this.label,
    required this.onPressed,
    this.tooltip,
    this.isDestructive = false,
    this.color,
    this.actionKey,
  });

  final IconData icon;
  final String label;
  final VoidCallback? onPressed;
  final String? tooltip;
  final bool isDestructive;
  final Color? color;
  final Key? actionKey;
}

/// Unified compact top action toolbar rendered directly above list tables.
///
/// Replaces cluttered per-row right-side `Actions` columns so every table
/// keeps clean data columns and executes actions on the highlighted/selected rows.
class ListActionToolbar extends StatelessWidget {
  const ListActionToolbar({
    super.key,
    required this.actions,
    this.selectedSummary,
    this.selectedCount,
    this.trailingWidgets = const [],
  });

  final List<ListToolbarAction> actions;
  final String? selectedSummary;
  final int? selectedCount;
  final List<Widget> trailingWidgets;

  @override
  Widget build(BuildContext context) {
    final theme = Theme.of(context);
    final colorScheme = theme.colorScheme;
    final isDark = theme.brightness == Brightness.dark;
    final borderColor = isDark
        ? AppTheme.darkBorder
        : colorScheme.outlineVariant.withValues(alpha: 0.8);

    final count = selectedCount ?? 0;
    final hasSummary =
        selectedSummary != null && selectedSummary!.trim().isNotEmpty;
    final hasSelection = count > 0 || hasSummary;

    final String badgeText;
    if (count > 1) {
      badgeText = '$count selected';
    } else if (hasSummary) {
      badgeText = 'Selected: $selectedSummary';
    } else if (count == 1) {
      badgeText = '1 selected';
    } else {
      badgeText = 'No row selected';
    }

    return Container(
      key: const Key('list_action_toolbar'),
      width: double.infinity,
      padding: const EdgeInsets.symmetric(horizontal: 12, vertical: 8),
      decoration: BoxDecoration(
        color: isDark ? colorScheme.surfaceContainerHigh : colorScheme.surface,
        borderRadius: BorderRadius.circular(10),
        border: Border.all(color: borderColor),
      ),
      child: Wrap(
        spacing: 6,
        runSpacing: 6,
        crossAxisAlignment: WrapCrossAlignment.center,
        alignment: WrapAlignment.spaceBetween,
        children: [
          Wrap(
            spacing: 6,
            runSpacing: 6,
            crossAxisAlignment: WrapCrossAlignment.center,
            children: [
              Container(
                padding:
                    const EdgeInsets.symmetric(horizontal: 8, vertical: 4),
                decoration: BoxDecoration(
                  color: hasSelection
                      ? colorScheme.primary.withValues(alpha: isDark ? 0.22 : 0.10)
                      : (isDark
                          ? colorScheme.surface
                          : colorScheme.surfaceContainerHighest),
                  borderRadius: BorderRadius.circular(6),
                ),
                child: Text(
                  badgeText,
                  style: TextStyle(
                    fontSize: 12,
                    fontWeight: FontWeight.w600,
                    color: hasSelection
                        ? colorScheme.primary
                        : colorScheme.onSurfaceVariant,
                  ),
                ),
              ),
              for (final a in actions)
                _buildButton(context, a, borderColor),
            ],
          ),
          if (trailingWidgets.isNotEmpty)
            Wrap(
              spacing: 8,
              runSpacing: 6,
              crossAxisAlignment: WrapCrossAlignment.center,
              children: trailingWidgets,
            ),
        ],
      ),
    );
  }

  Widget _buildButton(
    BuildContext context,
    ListToolbarAction action,
    Color borderColor,
  ) {
    final colorScheme = Theme.of(context).colorScheme;
    final enabled = action.onPressed != null;
    final fg = !enabled
        ? colorScheme.onSurfaceVariant.withValues(alpha: 0.45)
        : (action.color ??
            (action.isDestructive
                ? colorScheme.error
                : colorScheme.onSurface));

    final button = OutlinedButton.icon(
      key: action.actionKey,
      style: OutlinedButton.styleFrom(
        foregroundColor: fg,
        padding: const EdgeInsets.symmetric(horizontal: 10, vertical: 6),
        minimumSize: const Size(0, 34),
        visualDensity: VisualDensity.compact,
        side: BorderSide(
          color: !enabled
              ? borderColor.withValues(alpha: 0.5)
              : (action.isDestructive
                  ? colorScheme.error.withValues(alpha: 0.45)
                  : borderColor),
        ),
      ),
      onPressed: action.onPressed,
      icon: Icon(action.icon, size: 16, color: fg),
      label: Text(
        action.label,
        style: TextStyle(
          fontSize: 12.5,
          fontWeight: FontWeight.w500,
          color: fg,
        ),
      ),
    );

    if (action.tooltip != null && action.tooltip!.isNotEmpty) {
      return Tooltip(message: action.tooltip!, child: button);
    }
    return button;
  }
}
