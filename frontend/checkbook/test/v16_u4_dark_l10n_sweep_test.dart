import 'package:checkbook/app/theme/theme.dart';
import 'package:checkbook/core/constants/app_version.dart';
import 'package:checkbook/core/l10n/app_strings.dart';
import 'package:checkbook/core/storage/ui_preferences_storage.dart';
import 'package:checkbook/features/auth/domain/auth_models.dart';
import 'package:checkbook/features/auth/presentation/auth_notifier.dart';
import 'package:checkbook/features/company/presentation/company_selection_screen.dart';
import 'package:checkbook/features/company/presentation/widgets/company_switching_view.dart';
import 'package:flutter/gestures.dart';
import 'package:flutter_riverpod/flutter_riverpod.dart';
import 'package:flutter_test/flutter_test.dart';
import 'package:material_ui/material_ui.dart';

class _InMemoryUiPrefsStorage extends UiPreferencesStorage {
  _InMemoryUiPrefsStorage(this._prefs);
  UiPreferences _prefs;

  @override
  Future<UiPreferences> load() async => _prefs;

  @override
  Future<void> saveThemeMode(ThemeMode mode) async {
    _prefs = _prefs.copyWith(themeMode: mode);
  }

  @override
  Future<void> saveCompactDensity(bool value) async {
    _prefs = _prefs.copyWith(isCompactDensity: value);
  }

  @override
  Future<void> saveLanguage(AppLanguage lang) async {
    _prefs = _prefs.copyWith(language: lang);
  }
}

class _SelectionTestAuthNotifier extends AuthNotifier {
  _SelectionTestAuthNotifier(this._companies);
  final List<AuthorizedCompany> _companies;
  int? openedCompanyId;

  @override
  AuthState build() {
    return AuthState(
      status: AuthStatus.authenticatedNoContext,
      user: LoginResponse(
        message: 'ok',
        token: 'tok',
        userId: 1,
        companyId: 1,
        userName: 'admin',
        fullName: 'Admin User',
        role: 'Admin',
      ),
      authorizedCompanies: _companies,
    );
  }

  @override
  Future<bool> selectCompany(int companyId, {String? companyName}) async {
    openedCompanyId = companyId;
    return true;
  }
}

void main() {
  test('v2.1.9 version constants are bumped to build 219', () {
    expect(kAppVersion, '2.1.9');
    expect(kAppBuildNumber, 219);
  });

  testWidgets(
    'CompanySwitchingView shows Starting... & monogram when isInitialOpen=true',
    (tester) async {
      await tester.pumpWidget(
        ProviderScope(
          overrides: [
            uiPreferencesStorageProvider.overrideWithValue(
              _InMemoryUiPrefsStorage(
                const UiPreferences(
                  themeMode: ThemeMode.dark,
                  isCompactDensity: false,
                  language: AppLanguage.en,
                ),
              ),
            ),
          ],
          child: MaterialApp(
            theme: AppTheme.lightTheme,
            darkTheme: AppTheme.darkTheme,
            themeMode: ThemeMode.dark,
            home: const Scaffold(
              body: CompanySwitchingView(
                targetName: 'Demo Traders',
                isInitialOpen: true,
              ),
            ),
          ),
        ),
      );
      await tester.pump();

      expect(find.text('DT'), findsOneWidget);
      expect(find.text('Starting Demo Traders...'), findsOneWidget);
      expect(
        find.text('Preparing workspace, ledgers & financial year...'),
        findsOneWidget,
      );
      expect(find.byType(LinearProgressIndicator), findsOneWidget);
    },
  );

  testWidgets(
    'CompanySwitchingView shows Gujarati Starting... when AppLanguage.gu',
    (tester) async {
      await tester.pumpWidget(
        ProviderScope(
          overrides: [
            uiPreferencesStorageProvider.overrideWithValue(
              _InMemoryUiPrefsStorage(
                const UiPreferences(
                  themeMode: ThemeMode.light,
                  isCompactDensity: false,
                  language: AppLanguage.gu,
                ),
              ),
            ),
          ],
          child: MaterialApp(
            theme: AppTheme.lightTheme,
            home: const Scaffold(
              body: CompanySwitchingView(
                targetName: 'Demo Traders',
                isInitialOpen: true,
              ),
            ),
          ),
        ),
      );
      await tester.pump(const Duration(milliseconds: 50));

      expect(
        find.text('Demo Traders શરૂ થઈ રહ્યું છે...'),
        findsOneWidget,
      );
    },
  );

  testWidgets('CompanySelectionScreen whole-card double-click opens company', (
    tester,
  ) async {
    tester.view.physicalSize = const Size(1440, 900);
    tester.view.devicePixelRatio = 1.0;
    addTearDown(tester.view.resetPhysicalSize);

    final notifier = _SelectionTestAuthNotifier([
      AuthorizedCompany(id: 1, companyName: 'Alpha Co'),
      AuthorizedCompany(id: 2, companyName: 'Beta Industries'),
    ]);

    await tester.pumpWidget(
      ProviderScope(
        overrides: [
          authNotifierProvider.overrideWith(() => notifier),
          uiPreferencesStorageProvider.overrideWithValue(
            _InMemoryUiPrefsStorage(
              const UiPreferences(
                themeMode: ThemeMode.dark,
                isCompactDensity: false,
                language: AppLanguage.en,
              ),
            ),
          ),
        ],
        child: MaterialApp(
          theme: AppTheme.lightTheme,
          darkTheme: AppTheme.darkTheme,
          themeMode: ThemeMode.dark,
          home: const CompanySelectionScreen(),
        ),
      ),
    );
    await tester.pumpAndSettle();

    // Double-tap on the bottom metadata chip of the second card (outside the name row).
    final footerChip = find.text('Workspace #2 · Ready');
    expect(footerChip, findsOneWidget);
    await tester.tap(footerChip);
    await tester.pump(kDoubleTapMinTime);
    await tester.tap(footerChip);
    await tester.pumpAndSettle();

    expect(notifier.openedCompanyId, 2);
  });

  test('Dark theme defines crisp input borders, SegmentedButton & DataTable contrast', () {
    final dark = AppTheme.buildTheme(
      brightness: Brightness.dark,
      compact: false,
    );

    expect(dark.inputDecorationTheme.fillColor, const Color(0xFF0F172A));
    expect(
      (dark.inputDecorationTheme.enabledBorder as OutlineInputBorder)
          .borderSide
          .color,
      const Color(0xFF334155),
    );
    expect(
      (dark.inputDecorationTheme.focusedBorder as OutlineInputBorder)
          .borderSide
          .color,
      AppTheme.primaryBlue,
    );

    final segBgUnselected = dark.segmentedButtonTheme.style?.backgroundColor
        ?.resolve(<WidgetState>{});
    final segBgSelected = dark.segmentedButtonTheme.style?.backgroundColor
        ?.resolve(<WidgetState>{WidgetState.selected});
    expect(segBgUnselected, const Color(0xFF1E293B));
    expect(segBgSelected, AppTheme.primaryBlue);

    expect(
      dark.dataTableTheme.headingRowColor?.resolve(<WidgetState>{}),
      const Color(0xFF1E293B),
    );
    expect(
      dark.dataTableTheme.dataRowColor?.resolve(<WidgetState>{}),
      const Color(0xFF0F172A),
    );
  });

  test(
    'AppStrings provides complete Gujarati translations for v1.6-U4 screens',
    () {
      const gu = AppStrings(AppLanguage.gu);

      expect(gu.aiCashFlowPredictor, 'AI કેશ-ફ્લો અને ડિમાન્ડ પૂર્વાનુમાન');
      expect(gu.aiCaInABox, 'AI-CA-ઇન-અ-બોક્સ (કમ્પ્લાયન્સ હબ)');
      expect(gu.lowStockAlerts, 'ઓછા સ્ટોકની ચેતવણી');
      expect(gu.receivablePayableAgeing, 'લેણું અને દેવું એજિંગ');
      expect(gu.topCustomers, 'ટોચના ગ્રાહકો');
      expect(gu.aiDraftInbox, 'AI ડ્રાફ્ટ ઇનબોક્સ');
      expect(gu.newSalesInvoice, 'નવું વેચાણ બિલ');
      expect(gu.newPayment, 'નવી ચુકવણી');
      expect(gu.saveVoucher, 'વાઉચર સેવ કરો');
      expect(gu.selectCompany, 'કંપની પસંદ કરો');
      expect(gu.companyMaster, 'કંપની માસ્ટર');
      expect(gu.numberingSeriesTitle, 'ટ્રાન્ઝેક્શન ડોક્યુમેન્ટ નંબરિંગ સિરીઝ');
      expect(gu.reportsTitle, 'રિપોર્ટ્સ');
      expect(gu.daybook, 'રોજમેળ');
    },
  );
}
