import 'package:material_ui/material_ui.dart';

/// Renders an option label for searchable dropdowns:
/// - Matched characters (prefix or substring, case-insensitive) render BOLD ([FontWeight.w700])
///   in full sharp contrast.
/// - Unmatched characters (and non-matching rows while searching) render normal ([FontWeight.w400])
///   in dimmed/faded color so the searched match stands out immediately.
class PrefixMatchText extends StatelessWidget {
  const PrefixMatchText({
    super.key,
    required this.text,
    required this.prefix,
    this.style,
    this.unmatchedWeight = FontWeight.w400,
    this.matchedColor,
    this.maxLines,
    this.overflow,
  });

  final String text;
  final String prefix;
  final TextStyle? style;
  final FontWeight unmatchedWeight;
  final Color? matchedColor;
  final int? maxLines;
  final TextOverflow? overflow;

  @override
  Widget build(BuildContext context) {
    final baseStyle = style ?? DefaultTextStyle.of(context).style;
    final baseColor =
        baseStyle.color ?? Theme.of(context).colorScheme.onSurface;
    final trimmed = prefix.trim();

    if (trimmed.isEmpty) {
      return Text(
        text,
        style: baseStyle,
        maxLines: maxLines,
        overflow: overflow,
      );
    }

    final lowerText = text.toLowerCase();
    final lowerQuery = trimmed.toLowerCase();
    final matchIdx = lowerText.indexOf(lowerQuery);
    final dimmedColor = baseColor.withValues(alpha: 0.45);

    if (matchIdx >= 0) {
      final before = text.substring(0, matchIdx);
      final matched = text.substring(matchIdx, matchIdx + trimmed.length);
      final after = text.substring(matchIdx + trimmed.length);
      return Text.rich(
        TextSpan(
          style: baseStyle,
          children: [
            if (before.isNotEmpty)
              TextSpan(
                text: before,
                style: baseStyle.copyWith(
                  fontWeight: unmatchedWeight,
                  color: dimmedColor,
                ),
              ),
            TextSpan(
              text: matched,
              style: baseStyle.copyWith(
                fontWeight: FontWeight.w700,
                color: matchedColor ?? baseColor,
              ),
            ),
            if (after.isNotEmpty)
              TextSpan(
                text: after,
                style: baseStyle.copyWith(
                  fontWeight: unmatchedWeight,
                  color: dimmedColor,
                ),
              ),
          ],
        ),
        maxLines: maxLines,
        overflow: overflow ?? TextOverflow.ellipsis,
      );
    }

    return Text(
      text,
      style: baseStyle.copyWith(
        fontWeight: unmatchedWeight,
        color: baseColor.withValues(alpha: 0.38),
      ),
      maxLines: maxLines,
      overflow: overflow ?? TextOverflow.ellipsis,
    );
  }
}