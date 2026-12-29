import 'package:material_ui/material_ui.dart';

import '../../app/theme/theme.dart';

/// Slim single-row top header used across primary workspace screens
/// (`Sales`, `Purchase`, `General Entry`, `Account`, `Product`, `Reports`)
/// to maximize vertical space for working grids and tables.
class CompactScreenHeader extends StatelessWidget {
  const CompactScreenHeader({
    super.key,
    required this.title,
    this.subtitle,
    this.isCompactDensity = false,
    required this.actions,
  });

  final String title;
  final String? subtitle;
  final bool isCompactDensity;
  final List<Widget> actions;

  @override
  Widget build(BuildContext context) {
    final theme = Theme.of(context);
    final width = MediaQuery.sizeOf(context).width;
    final collapseSubtitle = isCompactDensity || width >= 760;

    final titleWidget = Row(
      mainAxisSize: MainAxisSize.min,
      children: [
        Flexible(
          child: Text(
            title,
            overflow: TextOverflow.ellipsis,
            style: theme.textTheme.titleMedium?.copyWith(
              fontSize: 17,
              fontWeight: FontWeight.w700,
              height: 1.2,
            ),
          ),
        ),
        if (!collapseSubtitle && subtitle != null && subtitle!.isNotEmpty) ...[
          const SizedBox(width: 8),
          Flexible(
            child: Text(
              subtitle!,
              overflow: TextOverflow.ellipsis,
              style: theme.textTheme.bodySmall,
            ),
          ),
        ],
      ],
    );

    final slimOutlinedStyle = OutlinedButton.styleFrom(
      minimumSize: const Size(0, 33),
      maximumSize: const Size(double.infinity, 34),
      padding: const EdgeInsets.symmetric(horizontal: 10, vertical: 0),
      visualDensity: VisualDensity.compact,
      tapTargetSize: MaterialTapTargetSize.shrinkWrap,
      textStyle: const TextStyle(fontSize: 12.5, fontWeight: FontWeight.w600),
    );

    final slimElevatedStyle = ElevatedButton.styleFrom(
      minimumSize: const Size(0, 33),
      maximumSize: const Size(double.infinity, 34),
      padding: const EdgeInsets.symmetric(horizontal: 12, vertical: 0),
      visualDensity: VisualDensity.compact,
      tapTargetSize: MaterialTapTargetSize.shrinkWrap,
      textStyle: const TextStyle(fontSize: 12.5, fontWeight: FontWeight.w600),
      shape: RoundedRectangleBorder(
        borderRadius: BorderRadius.circular(AppTheme.radiusButton),
      ),
    );

    return Theme(
      data: theme.copyWith(
        outlinedButtonTheme: OutlinedButtonThemeData(style: slimOutlinedStyle),
        elevatedButtonTheme: ElevatedButtonThemeData(style: slimElevatedStyle),
      ),
      child: Padding(
        padding: const EdgeInsets.symmetric(vertical: 4),
        child: Wrap(
          spacing: 12,
          runSpacing: 6,
          alignment: WrapAlignment.spaceBetween,
          crossAxisAlignment: WrapCrossAlignment.center,
          children: [
            if (subtitle != null && subtitle!.isNotEmpty && collapseSubtitle)
              Tooltip(message: subtitle!, child: titleWidget)
            else
              titleWidget,
            if (actions.isNotEmpty)
              Wrap(
                spacing: 6,
                runSpacing: 6,
                crossAxisAlignment: WrapCrossAlignment.center,
                children: actions,
              ),
          ],
        ),
      ),
    );
  }
}
