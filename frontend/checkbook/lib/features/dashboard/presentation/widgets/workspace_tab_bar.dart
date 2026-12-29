import 'package:material_ui/material_ui.dart';
import '../../../../app/theme/theme.dart';
import '../workspace_tabs_controller.dart';

/// Browser-style horizontally scrollable tab strip for open workspace views and
/// inline transaction forms.
class WorkspaceTabBar extends StatelessWidget {
  const WorkspaceTabBar({
    super.key,
    required this.tabs,
    required this.activeTabId,
    required this.onSelectTab,
    required this.onCloseTab,
    this.labelBuilder,
  });

  final List<WorkspaceTab> tabs;
  final String activeTabId;
  final ValueChanged<WorkspaceTab> onSelectTab;
  final ValueChanged<WorkspaceTab> onCloseTab;
  final String Function(String title)? labelBuilder;

  @override
  Widget build(BuildContext context) {
    final theme = Theme.of(context);
    return Container(
      height: 38,
      width: double.infinity,
      decoration: BoxDecoration(
        color: theme.colorScheme.surface,
        border: Border(
          bottom: BorderSide(color: theme.dividerColor),
        ),
      ),
      child: ListView.separated(
        scrollDirection: Axis.horizontal,
        padding: const EdgeInsets.symmetric(horizontal: 8, vertical: 4),
        itemCount: tabs.length,
        separatorBuilder: (_, _) => const SizedBox(width: 4),
        itemBuilder: (context, index) {
          final tab = tabs[index];
          final isActive = tab.id == activeTabId;
          return _WorkspaceTabChip(
            tab: tab,
            displayTitle: labelBuilder?.call(tab.title) ?? tab.title,
            isActive: isActive,
            onTap: () => onSelectTab(tab),
            onClose: tab.closable ? () => onCloseTab(tab) : null,
          );
        },
      ),
    );
  }
}

class _WorkspaceTabChip extends StatelessWidget {
  const _WorkspaceTabChip({
    required this.tab,
    required this.displayTitle,
    required this.isActive,
    required this.onTap,
    this.onClose,
  });

  final WorkspaceTab tab;
  final String displayTitle;
  final bool isActive;
  final VoidCallback onTap;
  final VoidCallback? onClose;

  @override
  Widget build(BuildContext context) {
    final theme = Theme.of(context);
    final bgColor = isActive
        ? theme.colorScheme.primary.withAlpha(20)
        : theme.scaffoldBackgroundColor;
    final borderColor =
        isActive ? theme.colorScheme.primary : theme.dividerColor;
    final fgColor = isActive
        ? theme.colorScheme.primary
        : theme.colorScheme.onSurfaceVariant;
    final textColor = isActive
        ? theme.colorScheme.onSurface
        : theme.colorScheme.onSurfaceVariant;

    return Material(
      color: bgColor,
      borderRadius: BorderRadius.circular(6),
      child: InkWell(
        key: Key('workspace_tab_${tab.id}'),
        borderRadius: BorderRadius.circular(6),
        onTap: onTap,
        child: Container(
          padding: EdgeInsets.only(
            left: 10,
            right: onClose != null ? 4 : 10,
          ),
          decoration: BoxDecoration(
            borderRadius: BorderRadius.circular(6),
            border: Border.all(
              color: borderColor,
              width: isActive ? 1.2 : 1,
            ),
          ),
          child: Row(
            mainAxisSize: MainAxisSize.min,
            children: [
              Icon(tab.icon, size: 14, color: fgColor),
              const SizedBox(width: 6),
              ConstrainedBox(
                constraints: const BoxConstraints(maxWidth: 180),
                child: Text(
                  displayTitle,
                  maxLines: 1,
                  overflow: TextOverflow.ellipsis,
                  style: TextStyle(
                    fontSize: 12.5,
                    fontWeight: isActive ? FontWeight.w600 : FontWeight.w500,
                    color: textColor,
                  ),
                ),
              ),
              if (tab.isDirty) ...[
                const SizedBox(width: 6),
                Tooltip(
                  message: 'Unsaved changes',
                  child: Container(
                    key: Key('workspace_tab_dirty_${tab.id}'),
                    width: 7,
                    height: 7,
                    decoration: const BoxDecoration(
                      color: AppTheme.statusWarning,
                      shape: BoxShape.circle,
                    ),
                  ),
                ),
              ],
              if (onClose != null) ...[
                const SizedBox(width: 4),
                Tooltip(
                  message: 'Close tab',
                  child: InkWell(
                    key: Key('workspace_tab_close_${tab.id}'),
                    borderRadius: BorderRadius.circular(4),
                    onTap: onClose,
                    child: Padding(
                      padding: const EdgeInsets.all(4),
                      child: Icon(
                        Icons.close,
                        size: 13,
                        color: textColor,
                      ),
                    ),
                  ),
                ),
              ],
            ],
          ),
        ),
      ),
    );
  }
}
