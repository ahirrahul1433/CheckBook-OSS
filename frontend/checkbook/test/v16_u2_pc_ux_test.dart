import 'package:checkbook/app/theme/theme.dart';
import 'package:checkbook/core/storage/draft_autosave_storage.dart';
import 'package:checkbook/core/storage/ui_preferences_storage.dart';
import 'package:checkbook/features/auth/domain/auth_models.dart';
import 'package:checkbook/features/auth/presentation/auth_notifier.dart';
import 'package:checkbook/features/parties/domain/party_models.dart';
import 'package:checkbook/features/parties/presentation/party_providers.dart';
import 'package:checkbook/features/vouchers/domain/voucher_models.dart';
import 'package:checkbook/features/vouchers/presentation/voucher_providers.dart';
import 'package:checkbook/features/vouchers/presentation/vouchers_screen.dart';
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
        fullName: 'Rahul Admin',
        userName: 'admin',
        role: 'Admin',
      ),
      activeContext: CompanyContextResponse(
        company: AuthorizedCompany(id: 1, companyName: 'Demo Traders'),
        financialYear: {'id': 1, 'yearName': '2026-2027'},
        accessMode: 'ReadWrite',
      ),
    );
  }
}

class _InMemoryUiPreferencesStorage extends UiPreferencesStorage {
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
}

class _InMemoryDraftAutosaveStorage extends DraftAutosaveStorage {
  final Map<String, DraftAutosaveEntry> store = {};

  @override
  Future<void> saveDraft({
    required int companyId,
    required int fyId,
    required String formKey,
    required Map<String, dynamic> payload,
  }) async {
    final key = DraftAutosaveStorage.buildKey(
      companyId: companyId,
      fyId: fyId,
      formKey: formKey,
    );
    store[key] = DraftAutosaveEntry(
      savedAt: DateTime.now(),
      payload: Map<String, dynamic>.from(payload),
    );
  }

  @override
  Future<DraftAutosaveEntry?> loadDraft({
    required int companyId,
    required int fyId,
    required String formKey,
  }) async {
    final key = DraftAutosaveStorage.buildKey(
      companyId: companyId,
      fyId: fyId,
      formKey: formKey,
    );
    return store[key];
  }

  @override
  Future<void> clearDraft({
    required int companyId,
    required int fyId,
    required String formKey,
  }) async {
    final key = DraftAutosaveStorage.buildKey(
      companyId: companyId,
      fyId: fyId,
      formKey: formKey,
    );
    store.remove(key);
  }
}

void main() {
  TestWidgetsFlutterBinding.ensureInitialized();

  group('v1.6-U2 UiPreferencesStorage & Notifier', () {
    test('persists Light/Dark/System themeMode and compact density', () async {
      FlutterSecureStorage.setMockInitialValues({});
      const storage = UiPreferencesStorage();

      expect(await storage.load(), const UiPreferences());

      await storage.saveThemeMode(ThemeMode.dark);
      await storage.saveCompactDensity(true);
      var loaded = await storage.load();
      expect(loaded.themeMode, ThemeMode.dark);
      expect(loaded.isCompactDensity, isTrue);

      await storage.saveThemeMode(ThemeMode.system);
      await storage.saveCompactDensity(false);
      loaded = await storage.load();
      expect(loaded.themeMode, ThemeMode.system);
      expect(loaded.isCompactDensity, isFalse);
    });

    test('UiPreferencesNotifier updates and persists preferences', () async {
      final inMemory = _InMemoryUiPreferencesStorage();
      final container = ProviderContainer(
        overrides: [
          uiPreferencesStorageProvider.overrideWithValue(inMemory),
        ],
      );
      addTearDown(container.dispose);

      expect(container.read(uiPreferencesProvider), const UiPreferences());

      await container.read(uiPreferencesProvider.notifier).toggleDarkMode();
      expect(container.read(uiPreferencesProvider).themeMode, ThemeMode.dark);
      expect((await inMemory.load()).themeMode, ThemeMode.dark);

      await container
          .read(uiPreferencesProvider.notifier)
          .toggleCompactDensity();
      expect(container.read(uiPreferencesProvider).isCompactDensity, isTrue);
      expect((await inMemory.load()).isCompactDensity, isTrue);

      await container
          .read(uiPreferencesProvider.notifier)
          .setThemeMode(ThemeMode.system);
      expect(container.read(uiPreferencesProvider).themeMode, ThemeMode.system);
    });
  });

  group('v1.6-U2 AppTheme.buildTheme', () {
    test('dark & compact theme applies dark palette and compact metrics', () {
      final darkCompact = AppTheme.buildTheme(
        brightness: Brightness.dark,
        compact: true,
      );

      expect(darkCompact.brightness, Brightness.dark);
      expect(darkCompact.scaffoldBackgroundColor, AppTheme.darkScaffoldBg);
      expect(darkCompact.cardTheme.color, AppTheme.darkCardBg);
      expect(darkCompact.colorScheme.primary, AppTheme.darkPrimaryBlue);
      expect(darkCompact.visualDensity, VisualDensity.compact);
      expect(darkCompact.inputDecorationTheme.isDense, isTrue);
      expect(
        darkCompact.inputDecorationTheme.contentPadding,
        const EdgeInsets.symmetric(horizontal: 12, vertical: 10),
      );
      expect(darkCompact.dataTableTheme.dataRowMinHeight, 34);
      expect(darkCompact.dataTableTheme.dataRowMaxHeight, 40);
      expect(darkCompact.dataTableTheme.headingRowHeight, 38);
      expect(darkCompact.dataTableTheme.horizontalMargin, 12);
      expect(darkCompact.dataTableTheme.columnSpacing, 16);

      final lightStandard = AppTheme.lightTheme;
      expect(lightStandard.brightness, Brightness.light);
      expect(lightStandard.scaffoldBackgroundColor, AppTheme.bgPage);
      expect(lightStandard.visualDensity, VisualDensity.standard);
    });
  });

  group('v1.6-U2 DraftAutosaveStorage', () {
    test('save, load, clear, and strict cross-company/FY isolation', () async {
      FlutterSecureStorage.setMockInitialValues({});
      const storage = DraftAutosaveStorage();

      await storage.saveDraft(
        companyId: 1,
        fyId: 1,
        formKey: 'invoice_Sales',
        payload: {'remarks': 'Company 1 FY 1 draft', 'partyId': 42},
      );

      final c1Fy1 = await storage.loadDraft(
        companyId: 1,
        fyId: 1,
        formKey: 'invoice_Sales',
      );
      expect(c1Fy1, isNotNull);
      expect(c1Fy1!.payload['remarks'], 'Company 1 FY 1 draft');
      expect(c1Fy1.payload['partyId'], 42);

      // Company 2 must not see Company 1 draft
      final c2Fy1 = await storage.loadDraft(
        companyId: 2,
        fyId: 1,
        formKey: 'invoice_Sales',
      );
      expect(c2Fy1, isNull);

      // FY 2 must not see FY 1 draft
      final c1Fy2 = await storage.loadDraft(
        companyId: 1,
        fyId: 2,
        formKey: 'invoice_Sales',
      );
      expect(c1Fy2, isNull);

      await storage.clearDraft(
        companyId: 1,
        fyId: 1,
        formKey: 'invoice_Sales',
      );
      expect(
        await storage.loadDraft(
          companyId: 1,
          fyId: 1,
          formKey: 'invoice_Sales',
        ),
        isNull,
      );
    });
  });

  group('v1.6-U2 2s Debounced Draft Auto-Save Widget', () {
    testWidgets(
      'auto-saves after 2s, shows Restore/Discard banner on reopen, and disposes cleanly',
      (tester) async {
        tester.view.physicalSize = const Size(1400, 900);
        tester.view.devicePixelRatio = 1.0;
        addTearDown(() {
          tester.view.resetPhysicalSize();
          tester.view.resetDevicePixelRatio();
        });

        final draftStorage = _InMemoryDraftAutosaveStorage();
        final accounts = [
          AccountDto(
            id: 1,
            accountCode: 'CASH',
            accountName: 'Cash',
            accountGroup: 'Cash-in-hand',
            isActive: true,
          ),
          AccountDto(
            id: 2,
            accountCode: 'EXP1',
            accountName: 'Office Expense',
            accountGroup: 'Indirect Expenses',
            isActive: true,
          ),
        ];

        Widget buildSubject() {
          return ProviderScope(
            overrides: [
              authNotifierProvider.overrideWith(_FakeAuthNotifier.new),
              draftAutosaveStorageProvider.overrideWithValue(draftStorage),
              accountsListProvider.overrideWith((ref) async => accounts),
              partiesListProvider.overrideWith((ref) async => <PartyDto>[]),
            ],
            child: MaterialApp(
              theme: AppTheme.lightTheme,
              home: const VoucherFormWorkspace(
                voucherType: 'Payment',
                wrapInDialog: false,
              ),
            ),
          );
        }

        await tester.pumpWidget(buildSubject());
        await tester.pumpAndSettle();

        // Enter narration -> triggers 2-second debounce
        final narrationField = find.widgetWithText(TextFormField, 'Narration');
        expect(narrationField, findsOneWidget);
        await tester.enterText(narrationField, 'Auto-saved office rent');
        await tester.pump(const Duration(seconds: 1));
        expect(
          await draftStorage.loadDraft(
            companyId: 1,
            fyId: 1,
            formKey: 'voucher_Payment',
          ),
          isNull,
        );

        // Advance past 2s debounce
        await tester.pump(const Duration(seconds: 2));
        await tester.pumpAndSettle();

        final saved = await draftStorage.loadDraft(
          companyId: 1,
          fyId: 1,
          formKey: 'voucher_Payment',
        );
        expect(saved, isNotNull);
        expect(saved!.payload['narration'], 'Auto-saved office rent');
        expect(find.byKey(const Key('draft_saved_pill')), findsOneWidget);

        // Unmount before starting a new timer to verify clean disposal
        await tester.enterText(narrationField, 'Pending timer edit');
        await tester.pumpWidget(const SizedBox.shrink());
        await tester.pumpAndSettle();

        // Reopen form -> Recovery banner appears without overwriting form
        await tester.pumpWidget(buildSubject());
        await tester.pumpAndSettle();

        expect(find.byKey(const Key('draft_recovery_banner')), findsOneWidget);
        expect(find.textContaining('Unsaved draft saved at '), findsOneWidget);

        // Click Restore Draft -> restores narration and hides banner
        await tester.tap(find.byKey(const Key('draft_restore_button')));
        await tester.pumpAndSettle();

        expect(find.byKey(const Key('draft_recovery_banner')), findsNothing);
        expect(find.text('Auto-saved office rent'), findsOneWidget);

        // Clean unmount
        await tester.pumpWidget(const SizedBox.shrink());
        await tester.pumpAndSettle();
      },
    );
  });
}
