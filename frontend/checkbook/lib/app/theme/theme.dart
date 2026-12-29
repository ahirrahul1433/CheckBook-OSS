import 'package:material_ui/material_ui.dart';

class AppTheme {
  // ─── Core Palette (Option C Hybrid v2.0) ────────────────────────────────────
  static const Color primaryNavy    = Color(0xFF1C1E25); // Sidebar / header bg
  static const Color sidebarBg      = Color(0xFF1C1E25); // Sidebar body
  static const Color sidebarHover   = Color(0xFF2D3240); // Sidebar hover
  static const Color primaryBlue    = Color(0xFF2857EC); // Cobalt CTA / links
  static const Color bgPage         = Color(0xFFF8FAFC); // Clean ERP tables bg
  static const Color bgCard         = Color(0xFFFFFFFF); // White card bg
  static const Color borderColor    = Color(0xFFDCE2EE); // Subtle cool borders
  static const Color textPrimary    = Color(0xFF1C1E25);
  static const Color textSecondary  = Color(0xFF525866);
  static const Color textMuted      = Color(0xFF64748B);

  // ─── Option C Brand Tokens ─────────────────────────────────────────────────
  static const Color cobaltDark      = Color(0xFF1B3EB3);
  static const Color cobaltDeep      = Color(0xFF12297A);
  static const Color cobaltSoft      = Color(0xFFE6EEFF);
  static const Color coralAccent     = Color(0xFFF06647); // Icons/bars/borders only
  static const Color coralDeep       = Color(0xFFD94B2B); // High-contrast white-text badges
  static const Color coralSoft       = Color(0xFFFDECE8);
  static const Color emeraldVerified = Color(0xFF10B981);
  static const Color emeraldSoft     = Color(0xFFD1FAE5);
  static const Color warmSurface     = Color(0xFFF3EFE6); // Login, Company Selection, Brand canvases only
  static const Color borderWarm      = Color(0xFFDDD5C5);
  static const Color darkCanvas      = Color(0xFF11131A);

  static const TextStyle tabularNumber = TextStyle(
    fontFeatures: [FontFeature.tabularFigures()],
  );

  // ─── KPI accent colours ────────────────────────────────────────────────────
  static const Color kpiSales       = Color(0xFF2857EC); // Cobalt
  static const Color kpiMonthlySales= Color(0xFF0EA5E9); // Sky 500
  static const Color kpiReceivable  = Color(0xFFF59E0B); // Amber 500
  static const Color kpiPayable     = Color(0xFFEF4444); // Red 500
  static const Color kpiCash        = Color(0xFF10B981); // Emerald
  static const Color kpiBank        = Color(0xFF0D9488); // Teal 600
  static const Color kpiStock       = Color(0xFF6366F1); // Indigo 500
  static const Color kpiProfit      = Color(0xFF059669); // Emerald 600

  // ─── Status colours ────────────────────────────────────────────────────────
  static const Color statusSuccess  = Color(0xFF059669);
  static const Color statusWarning  = Color(0xFFF59E0B);
  static const Color statusError    = Color(0xFFEF4444);
  static const Color statusInfo     = Color(0xFF2563EB);

  // ─── Shared geometry ───────────────────────────────────────────────────────
  static const double radiusCard    = 10;
  static const double radiusButton  = 8;
  static const double cardPadding   = 16;
  static const double pagePadding   = 24;

  // ─── True Dark Mode Palette ────────────────────────────────────────────────
  static const Color darkScaffoldBg   = Color(0xFF0F1117);
  static const Color darkCardBg       = Color(0xFF171B24);
  static const Color darkBorder       = Color(0xFF2B3245);
  static const Color darkTextPrimary  = Color(0xFFF1F5F9);
  static const Color darkTextSecondary = Color(0xFF94A3B8);
  static const Color darkPrimaryBlue  = Color(0xFF3B82F6);

  static ThemeData get lightTheme =>
      buildTheme(brightness: Brightness.light, compact: false);

  static ThemeData get darkTheme =>
      buildTheme(brightness: Brightness.dark, compact: false);

  static ThemeData buildTheme({
    required Brightness brightness,
    required bool compact,
  }) {
    final isDark = brightness == Brightness.dark;
    final scaffoldBg = isDark ? darkScaffoldBg : bgPage;
    final cardBg = isDark ? darkCardBg : bgCard;
    final border = isDark ? darkBorder : borderColor;
    final primaryTxt = isDark ? darkTextPrimary : textPrimary;
    final secondaryTxt = isDark ? darkTextSecondary : textSecondary;
    final mutedTxt = isDark ? darkTextSecondary : textMuted;
    final primary = isDark ? darkPrimaryBlue : primaryBlue;
    final hoverPrimary = isDark ? const Color(0xFF2563EB) : cobaltDark;

    final dataTableTheme = isDark
        ? DataTableThemeData(
            dataRowMinHeight: compact ? 34 : 44,
            dataRowMaxHeight: compact ? 40 : 52,
            headingRowHeight: compact ? 38 : 46,
            horizontalMargin: compact ? 12 : 16,
            columnSpacing: compact ? 16 : 24,
            headingRowColor: WidgetStateProperty.all(const Color(0xFF1E293B)),
            dataRowColor: WidgetStateProperty.all(const Color(0xFF0F172A)),
            headingTextStyle: TextStyle(
              color: const Color(0xFFF1F5F9),
              fontWeight: FontWeight.w700,
              fontSize: compact ? 12 : 13,
            ),
            dataTextStyle: TextStyle(
              color: const Color(0xFFE2E8F0),
              fontSize: compact ? 13 : 14,
            ),
          )
        : (compact
            ? DataTableThemeData(
                dataRowMinHeight: 34,
                dataRowMaxHeight: 40,
                headingRowHeight: 38,
                horizontalMargin: 12,
                columnSpacing: 16,
                headingTextStyle: TextStyle(
                  color: primaryTxt,
                  fontWeight: FontWeight.w600,
                  fontSize: 12,
                ),
                dataTextStyle: TextStyle(
                  color: primaryTxt,
                  fontSize: 13,
                ),
              )
            : DataTableThemeData(
                headingTextStyle: TextStyle(
                  color: primaryTxt,
                  fontWeight: FontWeight.w600,
                  fontSize: 13,
                ),
                dataTextStyle: TextStyle(
                  color: primaryTxt,
                  fontSize: 14,
                ),
              ));

    return ThemeData(
      useMaterial3: true,
      brightness: brightness,
      visualDensity: compact ? VisualDensity.compact : VisualDensity.standard,
      colorScheme: ColorScheme.fromSeed(
        brightness: brightness,
        seedColor: primary,
        primary: primary,
        secondary: coralAccent,
        tertiary: emeraldVerified,
        surface: cardBg,
        onSurface: primaryTxt,
      ),
      scaffoldBackgroundColor: scaffoldBg,
      appBarTheme: AppBarTheme(
        backgroundColor: isDark ? darkCardBg : primaryNavy,
        foregroundColor: Colors.white,
        elevation: 0,
        surfaceTintColor: Colors.transparent,
      ),
      cardTheme: CardThemeData(
        color: cardBg,
        elevation: 0,
        margin: EdgeInsets.zero,
        shape: RoundedRectangleBorder(
          borderRadius: BorderRadius.circular(radiusCard),
          side: BorderSide(color: border),
        ),
      ),
      dialogTheme: DialogThemeData(
        backgroundColor: cardBg,
        surfaceTintColor: Colors.transparent,
        shape: RoundedRectangleBorder(
          borderRadius: BorderRadius.circular(radiusCard),
          side: BorderSide(color: border),
        ),
      ),
      popupMenuTheme: PopupMenuThemeData(
        color: cardBg,
        surfaceTintColor: Colors.transparent,
        shape: RoundedRectangleBorder(
          borderRadius: BorderRadius.circular(radiusButton),
          side: BorderSide(color: border),
        ),
      ),
      dataTableTheme: dataTableTheme,
      segmentedButtonTheme: isDark
          ? SegmentedButtonThemeData(
              style: ButtonStyle(
                backgroundColor: WidgetStateProperty.resolveWith<Color?>((states) {
                  if (states.contains(WidgetState.selected)) {
                    return primaryBlue;
                  }
                  return const Color(0xFF1E293B);
                }),
                foregroundColor: WidgetStateProperty.resolveWith<Color?>((states) {
                  if (states.contains(WidgetState.selected)) {
                    return Colors.white;
                  }
                  return const Color(0xFFE2E8F0);
                }),
                side: WidgetStateProperty.all(
                  const BorderSide(color: Color(0xFF334155)),
                ),
              ),
            )
          : null,
      elevatedButtonTheme: ElevatedButtonThemeData(
        style: ElevatedButton.styleFrom(
          backgroundColor: primary,
          foregroundColor: Colors.white,
          minimumSize: compact ? const Size(0, 36) : const Size(0, 44),
          shape: RoundedRectangleBorder(
            borderRadius: BorderRadius.circular(radiusButton),
          ),
        ).copyWith(
          backgroundColor: WidgetStateProperty.resolveWith<Color?>((states) {
            if (states.contains(WidgetState.disabled)) return null;
            if (states.contains(WidgetState.hovered) ||
                states.contains(WidgetState.pressed)) {
              return hoverPrimary;
            }
            return primary;
          }),
        ),
      ),
      inputDecorationTheme: InputDecorationTheme(
        filled: true,
        fillColor: isDark ? const Color(0xFF0F172A) : Colors.white,
        isDense: compact,
        labelStyle: TextStyle(
          color: isDark ? const Color(0xFF94A3B8) : secondaryTxt,
        ),
        floatingLabelStyle: TextStyle(
          color: isDark ? const Color(0xFF93C5FD) : primary,
          fontWeight: FontWeight.w600,
        ),
        hintStyle: TextStyle(
          color: isDark ? const Color(0xFF64748B) : mutedTxt,
        ),
        border: OutlineInputBorder(
          borderRadius: BorderRadius.circular(isDark ? 10 : radiusButton),
          borderSide: BorderSide(
            color: isDark ? const Color(0xFF334155) : border,
          ),
        ),
        enabledBorder: OutlineInputBorder(
          borderRadius: BorderRadius.circular(isDark ? 10 : radiusButton),
          borderSide: BorderSide(
            color: isDark ? const Color(0xFF334155) : border,
          ),
        ),
        focusedBorder: OutlineInputBorder(
          borderRadius: BorderRadius.circular(isDark ? 10 : radiusButton),
          borderSide: BorderSide(
            color: isDark ? primaryBlue : primary,
            width: isDark ? 1.8 : 2,
          ),
        ),
        contentPadding: compact
            ? const EdgeInsets.symmetric(horizontal: 12, vertical: 10)
            : const EdgeInsets.symmetric(horizontal: 16, vertical: 16),
      ),
      textTheme: TextTheme(
        headlineMedium: TextStyle(
            color: primaryTxt, fontWeight: FontWeight.bold, fontSize: 24),
        titleLarge: TextStyle(
            color: primaryTxt, fontWeight: FontWeight.w600, fontSize: 18),
        titleMedium: TextStyle(
            color: primaryTxt, fontWeight: FontWeight.w600, fontSize: 16),
        bodyLarge: TextStyle(color: primaryTxt, fontSize: 15),
        bodyMedium: TextStyle(color: secondaryTxt, fontSize: 14),
        bodySmall: TextStyle(color: mutedTxt, fontSize: 12),
      ),
      dividerTheme: DividerThemeData(
        color: border,
        thickness: 1,
        space: compact ? 16 : 24,
      ),
    );
  }
}
