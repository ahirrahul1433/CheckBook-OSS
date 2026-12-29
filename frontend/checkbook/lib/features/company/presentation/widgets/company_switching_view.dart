import 'package:material_ui/material_ui.dart';
import '../../../../app/theme/theme.dart';
import '../../../../core/l10n/app_strings.dart';

/// Full-workspace transition screen displayed synchronously during an atomic
/// company launch or switch so zero stale widgets or figures flash.
class CompanySwitchingView extends StatelessWidget {
  const CompanySwitchingView({
    super.key,
    required this.targetName,
    this.isFinancialYear = false,
    this.isInitialOpen = false,
  });

  final String targetName;
  final bool isFinancialYear;
  final bool isInitialOpen;

  String _initials(String name) {
    final trimmed = name.trim();
    if (trimmed.isEmpty) return 'CB';
    final parts =
        trimmed.split(RegExp(r'\s+')).where((p) => p.isNotEmpty).toList();
    if (parts.length >= 2) {
      return '${parts[0][0]}${parts[1][0]}'.toUpperCase();
    }
    return trimmed.substring(0, trimmed.length >= 2 ? 2 : 1).toUpperCase();
  }

  @override
  Widget build(BuildContext context) {
    final theme = Theme.of(context);
    final colorScheme = theme.colorScheme;
    final isDark = theme.brightness == Brightness.dark;
    final cardBg = colorScheme.surface;
    final borderColor = isDark
        ? AppTheme.darkBorder
        : colorScheme.outlineVariant.withValues(alpha: 0.7);
    final titleColor = colorScheme.onSurface;
    final subtitleColor = colorScheme.onSurfaceVariant;
    final primaryAccent = colorScheme.primary;

    return withAppStrings(context, (s) {
      final String title;
      final String subtitle;
      if (isInitialOpen) {
        title = s.pick(
          'Starting $targetName...',
          '$targetName શરૂ થઈ રહ્યું છે...',
        );
        subtitle = s.pick(
          'Preparing workspace, ledgers & financial year...',
          'વર્કસ્પેસ, ખાતાવહી અને નાણાકીય વર્ષ તૈયાર થઈ રહ્યું છે...',
        );
      } else if (isFinancialYear) {
        title = s.pick(
          'Switching to FY $targetName...',
          'નાણાકીય વર્ષ $targetName પર સ્વિચ થઈ રહ્યું છે...',
        );
        subtitle = s.pick(
          'Clearing previous workspace cache...',
          'અગાઉનું વર્કસ્પેસ કેશ સાફ થઈ રહ્યું છે...',
        );
      } else {
        title = s.pick(
          'Switching to $targetName...',
          '$targetName પર સ્વિચ થઈ રહ્યું છે...',
        );
        subtitle = s.pick(
          'Clearing previous workspace cache...',
          'અગાઉનું વર્કસ્પેસ કેશ સાફ થઈ રહ્યું છે...',
        );
      }

      return Container(
        key: const Key('company_switching_view'),
        color: theme.scaffoldBackgroundColor,
        alignment: Alignment.center,
        padding: const EdgeInsets.all(24),
        child: ConstrainedBox(
          constraints: const BoxConstraints(maxWidth: 460),
          child: DecoratedBox(
            decoration: BoxDecoration(
              color: cardBg,
              borderRadius: BorderRadius.circular(20),
              border: Border.all(color: borderColor),
              boxShadow: [
                BoxShadow(
                  color: Colors.black.withValues(alpha: isDark ? 0.42 : 0.08),
                  blurRadius: 28,
                  offset: const Offset(0, 12),
                ),
              ],
            ),
            child: Padding(
              padding: const EdgeInsets.symmetric(horizontal: 36, vertical: 36),
              child: Column(
                mainAxisSize: MainAxisSize.min,
                children: [
                  Container(
                    padding: const EdgeInsets.symmetric(
                      horizontal: 12,
                      vertical: 5,
                    ),
                    decoration: BoxDecoration(
                      color: primaryAccent.withValues(alpha: isDark ? 0.16 : 0.08),
                      borderRadius: BorderRadius.circular(999),
                      border: Border.all(
                        color: primaryAccent.withValues(alpha: 0.25),
                      ),
                    ),
                    child: Row(
                      mainAxisSize: MainAxisSize.min,
                      children: [
                        Icon(
                          Icons.account_balance_wallet_rounded,
                          size: 14,
                          color: primaryAccent,
                        ),
                        const SizedBox(width: 6),
                        Text(
                          'CHECKBOOK ERP',
                          style: TextStyle(
                            fontSize: 10.5,
                            fontWeight: FontWeight.w700,
                            letterSpacing: 1.1,
                            color: primaryAccent,
                          ),
                        ),
                      ],
                    ),
                  ),
                  const SizedBox(height: 22),
                  Container(
                    width: 60,
                    height: 60,
                    decoration: BoxDecoration(
                      gradient: LinearGradient(
                        begin: Alignment.topLeft,
                        end: Alignment.bottomRight,
                        colors: [
                          primaryAccent,
                          primaryAccent.withValues(alpha: 0.82),
                        ],
                      ),
                      borderRadius: BorderRadius.circular(16),
                      boxShadow: [
                        BoxShadow(
                          color: primaryAccent.withValues(alpha: 0.28),
                          blurRadius: 18,
                          offset: const Offset(0, 6),
                        ),
                      ],
                    ),
                    alignment: Alignment.center,
                    child: Text(
                      _initials(targetName),
                      style: TextStyle(
                        color: colorScheme.onPrimary,
                        fontWeight: FontWeight.w800,
                        fontSize: 20,
                        letterSpacing: 0.6,
                      ),
                    ),
                  ),
                  const SizedBox(height: 22),
                  Text(
                    title,
                    textAlign: TextAlign.center,
                    style: TextStyle(
                      fontSize: 18.5,
                      fontWeight: FontWeight.w700,
                      color: titleColor,
                      height: 1.3,
                      letterSpacing: -0.2,
                    ),
                  ),
                  const SizedBox(height: 8),
                  Text(
                    subtitle,
                    textAlign: TextAlign.center,
                    style: TextStyle(
                      fontSize: 13.5,
                      color: subtitleColor,
                      height: 1.45,
                    ),
                  ),
                  const SizedBox(height: 26),
                  Row(
                    mainAxisAlignment: MainAxisAlignment.center,
                    children: [
                      SizedBox(
                        width: 18,
                        height: 18,
                        child: CircularProgressIndicator(
                          strokeWidth: 2.4,
                          color: primaryAccent,
                        ),
                      ),
                      const SizedBox(width: 12),
                      Expanded(
                        child: ClipRRect(
                          borderRadius: BorderRadius.circular(999),
                          child: LinearProgressIndicator(
                            minHeight: 5,
                            backgroundColor: isDark
                                ? AppTheme.darkBorder
                                : colorScheme.surfaceContainerHighest,
                            valueColor:
                                AlwaysStoppedAnimation<Color>(primaryAccent),
                          ),
                        ),
                      ),
                    ],
                  ),
                ],
              ),
            ),
          ),
        ),
      );
    });
  }
}
