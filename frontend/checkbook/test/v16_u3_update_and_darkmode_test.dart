import 'package:checkbook/app/theme/theme.dart';
import 'package:checkbook/core/constants/app_version.dart';
import 'package:checkbook/core/services/app_update_service.dart';
import 'package:checkbook/core/storage/ui_preferences_storage.dart';
import 'package:checkbook/features/auth/domain/auth_models.dart';
import 'package:checkbook/features/auth/presentation/auth_notifier.dart';
import 'package:checkbook/features/auth/presentation/login_screen.dart';
import 'package:checkbook/features/dashboard/domain/dashboard_models.dart';
import 'package:checkbook/features/dashboard/presentation/dashboard_controller.dart';
import 'package:checkbook/features/dashboard/presentation/dashboard_screen.dart';
import 'package:checkbook/features/settings/presentation/settings_screen.dart';
import 'package:flutter_riverpod/flutter_riverpod.dart';
import 'package:flutter_secure_storage/flutter_secure_storage.dart';
import 'package:flutter_test/flutter_test.dart';
import 'package:material_ui/material_ui.dart';

class _FakeAuthNotifier extends AuthNotifier {
  _FakeAuthNotifier({required this.authenticated});
  final bool authenticated;

  @override
  AuthState build() {
    if (!authenticated) {
      return const AuthState(status: AuthStatus.unauthenticated);
    }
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

class _FakeAppUpdateNotifier extends AppUpdateNotifier {
  _FakeAppUpdateNotifier(this._info);
  final AppUpdateInfo? _info;

  @override
  Future<AppUpdateInfo?> build() async => _info;

  @override
  Future<AppUpdateInfo?> checkForUpdates() async {
    state = AsyncData(_info);
    return _info;
  }
}

DashboardInitDto _sampleDashboardInit() {
  return DashboardInitDto(
    kpis: DashboardKpiDto(
      todaysSales: 12500,
      monthlySales: 250000,
      receivable: 45000,
      payable: 18000,
      cashBalance: 15000,
      bankBalance: 85000,
      stockValue: 120000,
      netProfit: 32000,
    ),
    pendingActions: DashboardPendingActionDto(
      unpostedVouchers: 2,
      overdueReceivables: 1,
      lowStock: 3,
      expiringStockCount: 1,
      pendingChequesCount: 0,
    ),
    inventoryAlerts: const [],
  );
}

DashboardWidgetsDto _sampleDashboardWidgets() {
  return DashboardWidgetsDto(
    recentTransactions: const [],
    topCustomers: const [],
    fastMovingProducts: const [],
    receivableAgeing: DashboardAgeingBucketsDto(
      bucket0To30: 0,
      bucket31To60: 0,
      bucket61To90: 0,
      bucket90Plus: 0,
    ),
    payableAgeing: DashboardAgeingBucketsDto(
      bucket0To30: 0,
      bucket31To60: 0,
      bucket61To90: 0,
      bucket90Plus: 0,
    ),
  );
}

void main() {
  TestWidgetsFlutterBinding.ensureInitialized();

  group('v1.6-U3 Check for Updates, Dark Mode & Gujarati Dashboard', () {
    test(
      'AppUpdateInfo.hasUpdate compares buildNumber against kAppBuildNumber',
      () {
        const newer = AppUpdateInfo(
          latestVersion: '1.6.2',
          buildNumber: kAppBuildNumber + 1,
          minSupportedVersion: '1.6.0',
          releaseNotes: 'Bug fixes',
          windowsDownloadUrl: 'https://example.com/setup.exe',
        );
        const same = AppUpdateInfo(
          latestVersion: kAppVersion,
          buildNumber: kAppBuildNumber,
          minSupportedVersion: '1.6.0',
          releaseNotes: 'Current',
          windowsDownloadUrl: 'https://example.com/setup.exe',
        );
        const older = AppUpdateInfo(
          latestVersion: '1.6.0',
          buildNumber: kAppBuildNumber - 1,
          minSupportedVersion: '1.6.0',
          releaseNotes: 'Older',
          windowsDownloadUrl: 'https://example.com/setup.exe',
        );

        expect(newer.hasUpdate, isTrue);
        expect(same.hasUpdate, isFalse);
        expect(older.hasUpdate, isFalse);
      },
    );

    testWidgets('LoginScreen displays Cloud Verified · v1.6.1', (tester) async {
      FlutterSecureStorage.setMockInitialValues({});
      tester.view.physicalSize = const Size(1280, 800);
      tester.view.devicePixelRatio = 1.0;
      addTearDown(tester.view.resetPhysicalSize);

      await tester.pumpWidget(
        ProviderScope(
          overrides: [
            authNotifierProvider.overrideWith(
              () => _FakeAuthNotifier(authenticated: false),
            ),
          ],
          child: MaterialApp(
            theme: AppTheme.lightTheme,
            home: const LoginScreen(),
          ),
        ),
      );
      await tester.pumpAndSettle();

      expect(find.text('Cloud Verified · v$kAppVersion'), findsOneWidget);
      expect(find.text('Cloud Verified · v2.1.9'), findsOneWidget);
    });

    testWidgets(
      'DashboardScreen uses Dark Mode surfaces/contrast and Gujarati headings',
      (tester) async {
        FlutterSecureStorage.setMockInitialValues({});
        tester.view.physicalSize = const Size(1280, 900);
        tester.view.devicePixelRatio = 1.0;
        addTearDown(tester.view.resetPhysicalSize);

        final fakeStorage = _InMemoryUiPrefsStorage(
          const UiPreferences(
            themeMode: ThemeMode.dark,
            language: AppLanguage.gu,
          ),
        );

        await tester.pumpWidget(
          ProviderScope(
            overrides: [
              uiPreferencesStorageProvider.overrideWithValue(fakeStorage),
              authNotifierProvider.overrideWith(
                () => _FakeAuthNotifier(authenticated: true),
              ),
              dashboardInitProvider.overrideWith(
                (ref) async => _sampleDashboardInit(),
              ),
              dashboardWidgetsProvider.overrideWith(
                (ref) async => _sampleDashboardWidgets(),
              ),
              dashboardTrendProvider.overrideWith(
                (ref, period) async => const [],
              ),
            ],
            child: MaterialApp(
              theme: AppTheme.lightTheme,
              darkTheme: AppTheme.darkTheme,
              themeMode: ThemeMode.dark,
              home: const Scaffold(body: DashboardScreen()),
            ),
          ),
        );
        await tester.pumpAndSettle();

        // Verify Dark Mode theme surface & scaffold colors
        final ctx = tester.element(find.byType(DashboardScreen));
        expect(Theme.of(ctx).brightness, Brightness.dark);
        expect(Theme.of(ctx).scaffoldBackgroundColor, AppTheme.darkScaffoldBg);
        expect(Theme.of(ctx).colorScheme.surface, AppTheme.darkCardBg);
        expect(Theme.of(ctx).colorScheme.onSurface, AppTheme.darkTextPrimary);

        // Verify Gujarati headings are rendered on DashboardScreen
        expect(find.text('ઝડપી ક્રિયાઓ'), findsOneWidget);
        expect(find.text('બાકી કાર્યો'), findsOneWidget);
        expect(find.text('રોકડ અને બેંક'), findsOneWidget);
        expect(find.text('નવું વેચાણ'), findsOneWidget);
      },
    );

    testWidgets(
      'SettingsScreen renders App Version & Updates card without overflow at 390px',
      (tester) async {
        FlutterSecureStorage.setMockInitialValues({});
        tester.view.physicalSize = const Size(390, 844);
        tester.view.devicePixelRatio = 1.0;
        addTearDown(tester.view.resetPhysicalSize);

        final fakeStorage = _InMemoryUiPrefsStorage(const UiPreferences());
        const availableUpdate = AppUpdateInfo(
          latestVersion: '1.6.2',
          buildNumber: kAppBuildNumber + 1,
          minSupportedVersion: '1.6.0',
          releaseNotes: 'Performance & GST polish',
          windowsDownloadUrl: 'https://example.com/CheckBook-1.6.2.exe',
        );

        await tester.pumpWidget(
          ProviderScope(
            overrides: [
              uiPreferencesStorageProvider.overrideWithValue(fakeStorage),
              authNotifierProvider.overrideWith(
                () => _FakeAuthNotifier(authenticated: true),
              ),
              appUpdateProvider.overrideWith(
                () => _FakeAppUpdateNotifier(availableUpdate),
              ),
            ],
            child: MaterialApp(
              theme: AppTheme.lightTheme,
              home: const Scaffold(body: SettingsScreen()),
            ),
          ),
        );
        await tester.pumpAndSettle();

        expect(
          find.byKey(const ValueKey('settings_app_update_card')),
          findsOneWidget,
        );
        expect(find.text('App Version & Updates'), findsOneWidget);
        expect(
          find.text('Current Version: v$kAppVersion (Build $kAppBuildNumber)'),
          findsOneWidget,
        );
        expect(find.text('Check for Updates'), findsOneWidget);
        expect(find.text('Update available: v1.6.2'), findsOneWidget);
        expect(find.text('Download Update'), findsOneWidget);
        expect(tester.takeException(), isNull);
      },
    );
  });
}
