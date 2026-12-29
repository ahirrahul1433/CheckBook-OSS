import 'package:checkbook/core/l10n/app_strings.dart';
import 'package:checkbook/core/storage/ui_preferences_storage.dart';
import 'package:checkbook/core/widgets/draft_recovery_banner.dart';
import 'package:checkbook/features/auth/domain/auth_models.dart';
import 'package:checkbook/features/auth/presentation/auth_notifier.dart';
import 'package:checkbook/features/settings/presentation/settings_screen.dart';
import 'package:flutter_riverpod/flutter_riverpod.dart';
import 'package:flutter_secure_storage/flutter_secure_storage.dart';
import 'package:flutter_test/flutter_test.dart';
import 'package:material_ui/material_ui.dart';

class _FakeAuthNotifier extends AuthNotifier {
  @override
  AuthState build() {
    return AuthState(
      status: AuthStatus.authenticated,
      user: LoginResponse(
        message: 'ok',
        token: 'tok',
        userId: 1,
        companyId: 1,
        userName: 'Admin',
        fullName: 'Admin',
        role: 'Admin',
      ),
    );
  }
}

class _InMemoryUiPrefsStorage extends UiPreferencesStorage {
  UiPreferences _prefs = const UiPreferences();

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

void main() {
  TestWidgetsFlutterBinding.ensureInitialized();

  group('v1.6-L1 Gujarati & English Bilingual UI', () {
    test('UiPreferencesStorage persists language under checkbook_app_language',
        () async {
      FlutterSecureStorage.setMockInitialValues({});
      const storage = UiPreferencesStorage();

      final initial = await storage.load();
      expect(initial.language, AppLanguage.en);

      await storage.saveLanguage(AppLanguage.gu);
      final guLoaded = await storage.load();
      expect(guLoaded.language, AppLanguage.gu);

      await storage.saveLanguage(AppLanguage.en);
      final enLoaded = await storage.load();
      expect(enLoaded.language, AppLanguage.en);
    });

    test('UiPreferencesNotifier defaults to en and toggles en <-> gu',
        () async {
      final fakeStorage = _InMemoryUiPrefsStorage();
      final container = ProviderContainer(
        overrides: [
          uiPreferencesStorageProvider.overrideWithValue(fakeStorage),
        ],
      );
      addTearDown(container.dispose);

      expect(container.read(uiPreferencesProvider).language, AppLanguage.en);

      await container.read(uiPreferencesProvider.notifier).toggleLanguage();
      expect(container.read(uiPreferencesProvider).language, AppLanguage.gu);
      expect((await fakeStorage.load()).language, AppLanguage.gu);

      await container.read(uiPreferencesProvider.notifier).toggleLanguage();
      expect(container.read(uiPreferencesProvider).language, AppLanguage.en);
      expect((await fakeStorage.load()).language, AppLanguage.en);
    });

    test(
        'AppStrings returns distinct non-empty Gujarati strings for nav, KPIs, and core labels',
        () {
      const en = AppStrings(AppLanguage.en);
      const gu = AppStrings(AppLanguage.gu);

      const navKeys = [
        'Dashboard',
        'AI Inbox',
        'Sales',
        'Purchase',
        'General Entry',
        'Account',
        'Product',
        'Reports',
        'Company',
        'Settings',
      ];
      for (final key in navKeys) {
        expect(en.navLabel(key), key);
        expect(gu.navLabel(key), isNotEmpty);
        expect(gu.navLabel(key), isNot(equals(key)),
            reason: 'Expected Gujarati translation for nav key $key');
      }

      final kpiPairs = <(String, String)>[
        (en.todaysSales, gu.todaysSales),
        (en.monthlySales, gu.monthlySales),
        (en.receivable, gu.receivable),
        (en.payable, gu.payable),
        (en.cashBalance, gu.cashBalance),
        (en.bankBalance, gu.bankBalance),
        (en.stockValue, gu.stockValue),
        (en.netProfit, gu.netProfit),
      ];
      expect(kpiPairs.length, 8);
      for (final pair in kpiPairs) {
        expect(pair.$1, isNotEmpty);
        expect(pair.$2, isNotEmpty);
        expect(pair.$2, isNot(equals(pair.$1)));
      }

      final corePairs = <(String, String)>[
        (en.newSale, gu.newSale),
        (en.newPurchase, gu.newPurchase),
        (en.salesReturn, gu.salesReturn),
        (en.purchaseReturn, gu.purchaseReturn),
        (en.saveInvoice, gu.saveInvoice),
        (en.payment, gu.payment),
        (en.receipt, gu.receipt),
        (en.contra, gu.contra),
        (en.journal, gu.journal),
        (en.newVoucher, gu.newVoucher),
        (en.trialBalance, gu.trialBalance),
        (en.profitAndLoss, gu.profitAndLoss),
        (en.balanceSheet, gu.balanceSheet),
        (en.ledger, gu.ledger),
        (en.outstanding, gu.outstanding),
        (en.gst, gu.gst),
        (en.gstr2bAutoRecon, gu.gstr2bAutoRecon),
        (en.uploadGstr2bJson, gu.uploadGstr2bJson),
        (en.exportReconExcel, gu.exportReconExcel),
        (en.appearanceAndLanguage, gu.appearanceAndLanguage),
        (en.themeMode, gu.themeMode),
        (en.pcCompactDensityMode, gu.pcCompactDensityMode),
        (en.languageLabel, gu.languageLabel),
        (en.light, gu.light),
        (en.dark, gu.dark),
        (en.system, gu.system),
        (en.save, gu.save),
        (en.cancel, gu.cancel),
        (en.search, gu.search),
        (en.refresh, gu.refresh),
        (en.unsavedDraftSavedAt, gu.unsavedDraftSavedAt),
        (en.restoreDraft, gu.restoreDraft),
        (en.discard, gu.discard),
        (en.draftSaved, gu.draftSaved),
      ];
      for (final pair in corePairs) {
        expect(pair.$1, isNotEmpty);
        expect(pair.$2, isNotEmpty);
        expect(pair.$2, isNot(equals(pair.$1)));
      }
    });

    testWidgets(
        'DraftRecoveryBanner and DraftSavedPill switch visible text to Gujarati',
        (tester) async {
      final storage = _InMemoryUiPrefsStorage();
      final container = ProviderContainer(
        overrides: [
          uiPreferencesStorageProvider.overrideWithValue(storage),
        ],
      );
      addTearDown(container.dispose);

      await tester.pumpWidget(
        UncontrolledProviderScope(
          container: container,
          child: MaterialApp(
            home: Scaffold(
              body: Column(
                children: [
                  DraftRecoveryBanner(
                    savedAt: DateTime(2026, 7, 10, 14, 30),
                    onRestore: () {},
                    onDiscard: () {},
                  ),
                  const DraftSavedPill(),
                ],
              ),
            ),
          ),
        ),
      );
      await tester.pump();

      expect(find.textContaining('Unsaved draft saved at'), findsOneWidget);
      expect(find.text('Restore Draft'), findsOneWidget);
      expect(find.text('Discard'), findsOneWidget);
      expect(find.text('Draft saved'), findsOneWidget);

      await container
          .read(uiPreferencesProvider.notifier)
          .setLanguage(AppLanguage.gu);
      await tester.pump();

      expect(find.textContaining('અનસેવ્ડ ડ્રાફ્ટ સેવ સમય'), findsOneWidget);
      expect(find.text('ડ્રાફ્ટ પાછો લાવો'), findsOneWidget);
      expect(find.text('કાઢી નાખો'), findsOneWidget);
      expect(find.text('ડ્રાફ્ટ સેવ થયો'), findsOneWidget);
    });

    testWidgets(
        'SettingsScreen language selector switches UI to Gujarati cleanly at 390px width without overflow',
        (tester) async {
      FlutterSecureStorage.setMockInitialValues({});
      tester.view.physicalSize = const Size(390, 844);
      tester.view.devicePixelRatio = 1.0;
      addTearDown(() {
        tester.view.resetPhysicalSize();
        tester.view.resetDevicePixelRatio();
      });

      final storage = _InMemoryUiPrefsStorage();
      await tester.pumpWidget(
        ProviderScope(
          overrides: [
            authNotifierProvider.overrideWith(_FakeAuthNotifier.new),
            uiPreferencesStorageProvider.overrideWithValue(storage),
          ],
          child: const MaterialApp(
            home: Scaffold(body: SettingsScreen()),
          ),
        ),
      );
      await tester.pumpAndSettle();

      expect(find.text('Appearance & Language'), findsOneWidget);
      expect(find.byKey(const ValueKey('settings_language_selector')),
          findsOneWidget);

      await tester.tap(find.text('ગુજરાતી'));
      await tester.pumpAndSettle();

      expect(find.text('દેખાવ અને ભાષા'), findsOneWidget);
      expect(find.text('ભાષા'), findsOneWidget);
      expect(find.text('થીમ મોડ'), findsOneWidget);
      expect(find.text('PC કોમ્પેક્ટ મોડ'), findsOneWidget);
      expect(tester.takeException(), isNull);
    });
  });
}
