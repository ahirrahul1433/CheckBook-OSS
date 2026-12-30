import 'dart:async';
import 'package:checkbook/app/theme/theme.dart';
import 'package:checkbook/core/network/api_error.dart';
import 'package:checkbook/core/network/api_url_resolver.dart';
import 'package:checkbook/core/network/dio_client.dart';
import 'package:checkbook/core/network/tenant_request_guard.dart';
import 'package:checkbook/core/storage/secure_storage.dart';
import 'package:checkbook/core/storage/server_config_storage.dart';
import 'package:checkbook/features/ai/presentation/ai_providers.dart';
import 'package:checkbook/features/auth/data/auth_repository.dart';
import 'package:checkbook/features/auth/domain/auth_models.dart';
import 'package:checkbook/features/auth/presentation/auth_notifier.dart';
import 'package:checkbook/features/company/data/company_repository.dart';
import 'package:checkbook/features/company/data/financial_year_repository.dart';
import 'package:checkbook/features/company/domain/company_models.dart';
import 'package:checkbook/features/company/domain/financial_year_models.dart';
import 'package:checkbook/features/company/presentation/widgets/company_switching_view.dart';
import 'package:checkbook/features/dashboard/domain/dashboard_models.dart';
import 'package:checkbook/features/dashboard/presentation/dashboard_controller.dart';
import 'package:checkbook/features/dashboard/presentation/dashboard_shell.dart';
import 'package:checkbook/features/dashboard/presentation/widgets/workspace_tab_bar.dart';
import 'package:checkbook/features/dashboard/presentation/workspace_tabs_controller.dart';
import 'package:checkbook/features/parties/domain/party_models.dart';
import 'package:checkbook/features/parties/presentation/party_providers.dart';
import 'package:dio/dio.dart';
import 'package:flutter_riverpod/flutter_riverpod.dart';
import 'package:flutter_test/flutter_test.dart';
import 'package:material_ui/material_ui.dart';
import 'package:phosphoricons_flutter/phosphoricons_flutter.dart';

class _MemorySecureStorage implements SecureStorage {
  String? token = 'initial-jwt';
  String? refreshTokenValue;

  @override
  Future<void> saveToken(String token) async => this.token = token;

  @override
  Future<String?> getToken() async => token;

  @override
  Future<void> deleteToken() async => token = null;

  @override
  Future<void> saveRefreshToken(String token) async => refreshTokenValue = token;

  @override
  Future<String?> getRefreshToken() async => refreshTokenValue;

  @override
  Future<void> deleteRefreshToken() async => refreshTokenValue = null;

  @override
  Future<void> saveTokens({required String token, String? refreshToken}) async {
    this.token = token;
    if (refreshToken != null && refreshToken.isNotEmpty) {
      refreshTokenValue = refreshToken;
    }
  }

  @override
  Future<void> clearTokens() async {
    token = null;
    refreshTokenValue = null;
  }
}

class _ControllableAuthRepository implements AuthRepository {
  Completer<CompanyContextResponse>? pendingContextCompleter;
  bool failNextContext = false;
  int? lastRequestedCompanyId;

  final List<AuthorizedCompany> companies = [
    AuthorizedCompany(id: 1, companyName: 'Alpha Traders'),
    AuthorizedCompany(id: 2, companyName: 'Beta Industries'),
  ];

  @override
  Future<LoginResponse> login(LoginRequest request) async {
    return LoginResponse(
      message: 'ok',
      token: 'login-jwt',
      userId: 1,
      companyId: 1,
      fullName: 'Admin',
      userName: request.userName,
      role: 'SuperAdmin',
    );
  }

  @override
  Future<List<AuthorizedCompany>> getAuthorizedCompanies() async => companies;

  @override
  Future<CompanyContextResponse> getCompanyContext(int companyId) async {
    lastRequestedCompanyId = companyId;
    if (pendingContextCompleter != null) {
      return pendingContextCompleter!.future;
    }
    if (failNextContext) {
      throw DioException(
        requestOptions: RequestOptions(path: 'User/context'),
        type: DioExceptionType.badResponse,
        response: Response(
          requestOptions: RequestOptions(path: 'User/context'),
          statusCode: 403,
          data: {'message': 'Access to target company denied.'},
        ),
      );
    }
    final name = companyId == 2 ? 'Beta Industries' : 'Alpha Traders';
    final fyId = companyId == 2 ? 202 : 101;
    final fyName = companyId == 2 ? '2027-28' : '2026-27';
    return CompanyContextResponse(
      company: AuthorizedCompany(id: companyId, companyName: name),
      financialYear: {'id': fyId, 'yearName': fyName},
      accessMode: 'ReadWrite',
      token: 'jwt-company-$companyId',
    );
  }

  @override
  Future<RefreshTokenResponse?> refreshToken(
    String refreshToken, {
    int? companyId,
  }) async => null;

  @override
  Future<void> logout() async {}

  @override
  Future<DemoInfo?> getDemoInfo() async => null;
}

class _ControllableCompanyRepository extends CompanyRepository {
  _ControllableCompanyRepository() : super(Dio());

  @override
  Future<CompanyDto> getCompany(int id) async {
    return CompanyDto(
      id: id,
      companyName: id == 2 ? 'Beta Industries' : 'Alpha Traders',
      companyCode: id == 2 ? 'BETA' : 'ALPH',
      city: id == 2 ? 'Ahmedabad' : 'Rajkot',
      pinCode: '360001',
      pan: 'AABCM1234F',
      ownerName: 'Owner',
      mobileNo: '9876543210',
      email: 'info@example.com',
      address: 'Main Road',
      gstNo: '24AAAAA0000A1Z5',
      stateCode: '24',
      registrationType: RegistrationType.regular,
      businessType: 'Proprietorship',
      isActive: true,
    );
  }
}

class _ControllableFyRepository extends FinancialYearRepository {
  _ControllableFyRepository(this.authRepo) : super(Dio());

  final _ControllableAuthRepository authRepo;
  Completer<FinancialYearDto>? pendingActivateCompleter;

  @override
  Future<List<FinancialYearDto>> getFinancialYears() async {
    if (authRepo.lastRequestedCompanyId == 2) {
      return [
        FinancialYearDto(
          id: 202,
          companyId: 2,
          yearName: '2027-28',
          startDate: DateTime.utc(2027, 4, 1),
          endDate: DateTime.utc(2028, 3, 31),
          isCurrent: true,
          isClosed: false,
        ),
      ];
    }
    return [
      FinancialYearDto(
        id: 101,
        companyId: 1,
        yearName: '2026-27',
        startDate: DateTime.utc(2026, 4, 1),
        endDate: DateTime.utc(2027, 3, 31),
        isCurrent: true,
        isClosed: false,
      ),
      FinancialYearDto(
        id: 102,
        companyId: 1,
        yearName: '2025-26',
        startDate: DateTime.utc(2025, 4, 1),
        endDate: DateTime.utc(2026, 3, 31),
        isCurrent: false,
        isClosed: false,
      ),
    ];
  }

  @override
  Future<FinancialYearDto> activateFinancialYear(int id) async {
    if (pendingActivateCompleter != null) {
      return pendingActivateCompleter!.future;
    }
    return FinancialYearDto(
      id: id,
      companyId: 1,
      yearName: id == 102 ? '2025-26' : '2026-27',
      startDate: DateTime.utc(id == 102 ? 2025 : 2026, 4, 1),
      endDate: DateTime.utc(id == 102 ? 2026 : 2027, 3, 31),
      isCurrent: true,
      isClosed: false,
    );
  }
}

class _MemoryServerConfigStorage implements ServerConfigStorage {
  String? url;

  @override
  Future<String?> getServerUrl() async => url;

  @override
  Future<void> saveServerUrl(String url) async => this.url = url;

  @override
  Future<void> clearServerUrl() async => url = null;
}

class _FakeCancelAdapter implements HttpClientAdapter {
  int requestsStarted = 0;
  int requestsCancelled = 0;
  final Completer<void> firstRequestStarted = Completer<void>();
  final List<Completer<ResponseBody>> pendingResponses = [];
  final List<RequestOptions> capturedOptions = [];

  @override
  Future<ResponseBody> fetch(
    RequestOptions options,
    Stream<List<int>>? requestStream,
    Future<void>? cancelFuture,
  ) {
    requestsStarted++;
    capturedOptions.add(options);
    if (!firstRequestStarted.isCompleted) {
      firstRequestStarted.complete();
    }
    final completer = Completer<ResponseBody>();
    pendingResponses.add(completer);

    cancelFuture?.whenComplete(() {
      if (!completer.isCompleted) {
        requestsCancelled++;
        final reason = options.cancelToken?.cancelError?.error;
        completer.completeError(
          DioException(
            requestOptions: options,
            type: DioExceptionType.cancel,
            error: reason,
          ),
        );
      }
    });

    return completer.future;
  }

  @override
  void close({bool force = false}) {}
}

DashboardInitDto _emptyDashboardInit() => DashboardInitDto(
      kpis: DashboardKpiDto(
        todaysSales: 0,
        monthlySales: 0,
        receivable: 0,
        payable: 0,
        cashBalance: 0,
        bankBalance: 0,
        stockValue: 0,
        netProfit: 0,
      ),
      pendingActions: DashboardPendingActionDto(
        overdueReceivables: 0,
        unpostedVouchers: 0,
        lowStock: 0,
        expiringStockCount: 0,
        pendingChequesCount: 0,
      ),
      inventoryAlerts: const [],
    );

void main() {
  group('CheckBook v1.6-B1 Zero-Glitch Hard Company Switch & Tenant Isolation',
      () {
    test(
        'TenantRequestGuard cancels previous CancelToken, increments tenantEpoch, and produces a fresh non-cancelled token',
        () {
      final guard = TenantRequestGuard();
      final tokenA = guard.currentToken;
      expect(guard.tenantEpoch, 0);
      expect(tokenA.isCancelled, isFalse);

      final epoch1 = guard.rotate(reason: TenantRequestGuard.companySwitchReason);
      expect(epoch1, 1);
      expect(guard.tenantEpoch, 1);
      expect(tokenA.isCancelled, isTrue);
      expect(TenantRequestGuard.cancelReason(tokenA), 'Company switched');

      final tokenB = guard.currentToken;
      expect(identical(tokenA, tokenB), isFalse);
      expect(tokenB.isCancelled, isFalse);

      final epoch2 = guard.rotate(reason: TenantRequestGuard.financialYearSwitchReason);
      expect(epoch2, 2);
      expect(tokenB.isCancelled, isTrue);
      expect(TenantRequestGuard.cancelReason(tokenB), 'Financial year switched');
      expect(guard.currentToken.isCancelled, isFalse);
    });

    test(
        'Dio interceptor attaches shared CancelToken, aborts in-flight Company A requests on switch, and toApiException classifies cancellations silently',
        () async {
      final storage = _MemorySecureStorage();
      final serverStorage = _MemoryServerConfigStorage();
      final container = ProviderContainer(
        overrides: [
          secureStorageProvider.overrideWithValue(storage),
          serverConfigStorageProvider.overrideWithValue(serverStorage),
          apiUrlResolutionProvider.overrideWithValue(
            const ApiUrlResolution(
              baseUrl: 'http://localhost:5062/api/',
              isSameOriginWeb: false,
              requiresConfiguration: false,
              source: 'test',
            ),
          ),
        ],
      );
      addTearDown(container.dispose);

      final dio = container.read(dioProvider);
      final adapter = _FakeCancelAdapter();
      dio.httpClientAdapter = adapter;

      final guard = container.read(tenantRequestGuardProvider);
      final initialToken = guard.currentToken;

      // Start an in-flight Company A request without specifying an explicit CancelToken.
      final inFlightFuture = dio.get<dynamic>('Dashboard/init');
      await adapter.firstRequestStarted.future;

      expect(adapter.requestsStarted, 1);
      expect(adapter.capturedOptions.single.cancelToken, same(initialToken));
      expect(adapter.capturedOptions.single.extra['tenantEpoch'], 0);

      // Rotate on company switch before firing Company B requests.
      guard.rotate(reason: TenantRequestGuard.companySwitchReason);

      late Object caughtError;
      try {
        await inFlightFuture;
        fail('Expected DioExceptionType.cancel');
      } catch (e) {
        caughtError = e;
      }

      expect(adapter.requestsCancelled, 1);
      expect(caughtError, isA<DioException>());
      final dioErr = caughtError as DioException;
      expect(dioErr.type, DioExceptionType.cancel);
      expect(TenantRequestGuard.isTenantSwitchCancel(dioErr), isTrue);

      final apiErr = toApiException(dioErr);
      expect(apiErr.kind, ApiErrorKind.cancelled);
      expect(apiErr.message, 'Company switched');
      expect(TenantRequestGuard.isTenantSwitchCancel(apiErr), isTrue);
    });

    testWidgets(
        'Switching companies immediately unmounts Company A widgets, shows Switching view, resets tabs to Dashboard, and disposes local StatefulWidget controllers',
        (tester) async {
      tester.view.physicalSize = const Size(1920, 1080);
      tester.view.devicePixelRatio = 1.0;
      addTearDown(tester.view.resetPhysicalSize);
      addTearDown(tester.view.resetDevicePixelRatio);

      final storage = _MemorySecureStorage();
      final authRepo = _ControllableAuthRepository();
      final companyRepo = _ControllableCompanyRepository();
      final fyRepo = _ControllableFyRepository(authRepo);

      final container = ProviderContainer(
        overrides: [
          secureStorageProvider.overrideWithValue(storage),
          authRepositoryProvider.overrideWithValue(authRepo),
          companyRepositoryProvider.overrideWithValue(companyRepo),
          financialYearRepositoryProvider.overrideWithValue(fyRepo),
          dashboardInitProvider.overrideWith((ref) async => _emptyDashboardInit()),
          dashboardWidgetsProvider.overrideWith(
              (ref) async => DashboardWidgetsDto.fromJson(const {})),
          dashboardTrendProvider.overrideWith((ref, period) async => const []),
          aiPendingCountProvider.overrideWith((ref) async => 0),
          partiesListProvider.overrideWith((ref) async => const <PartyDto>[]),
          accountGroupsListProvider
              .overrideWith((ref) async => const <AccountGroupDto>[]),
        ],
      );
      addTearDown(container.dispose);

      // Hydrate Company A session & select Company A
      await container.read(authNotifierProvider.notifier).fetchAuthorizedCompanies();
      await container
          .read(authNotifierProvider.notifier)
          .selectCompany(1, companyName: 'Alpha Traders');

      await tester.pumpWidget(
        UncontrolledProviderScope(
          container: container,
          child: MaterialApp(
            theme: AppTheme.lightTheme,
            home: const DashboardShell(),
          ),
        ),
      );
      await tester.pumpAndSettle();

      expect(find.text('Alpha Traders'), findsWidgets);
      expect(find.byKey(const Key('topbar_company_dropdown')), findsOneWidget);

      // Open Company Master tab & an extra tab, then type unsaved draft text into a TextEditingController.
      await tester.tap(find.text('Company').first);
      await tester.pumpAndSettle();
      container.read(workspaceTabsProvider.notifier).openOrActivateSingleton(
            id: 'mod:parties',
            kind: WorkspaceTabKind.parties,
            title: 'Account',
            icon: PhosphorIconsRegular.users,
          );
      await tester.pumpAndSettle();
      // Activate Company tab so its form TextFormField is active and editable
      container.read(workspaceTabsProvider.notifier).activate('mod:company');
      await tester.pumpAndSettle();

      expect(container.read(workspaceTabsProvider).tabs.length, 3);

      final companyNameField =
          find.widgetWithText(TextFormField, 'Alpha Traders');
      expect(companyNameField, findsOneWidget);
      await tester.enterText(companyNameField, 'SECRET_COMPANY_A_DRAFT');
      await tester.pump();
      expect(find.text('SECRET_COMPANY_A_DRAFT'), findsOneWidget);

      final tokenBeforeSwitch =
          container.read(tenantRequestGuardProvider).currentToken;
      final epochBeforeSwitch =
          container.read(tenantRequestGuardProvider).tenantEpoch;

      // Hold Company B context fetch pending to inspect the intermediate switching frame.
      final completer = Completer<CompanyContextResponse>();
      authRepo.pendingContextCompleter = completer;

      // Trigger company switch via Top Bar quick-switch dropdown!
      await tester.tap(find.byKey(const Key('topbar_company_dropdown')));
      await tester.pumpAndSettle();
      await tester.tap(find.text('Beta Industries').last);
      // Let PopupMenu overlay finish its exit animation while context fetch stays pending
      await tester.pump();
      await tester.pump(const Duration(milliseconds: 350));

      // 1. Company A widgets, text, drafts, tabs, and shell chrome are completely unmounted (0ms flash).
      expect(find.byType(CompanySwitchingView), findsOneWidget);
      expect(find.text('Switching to Beta Industries...'), findsOneWidget);
      expect(find.text('Clearing previous workspace cache...'), findsOneWidget);
      expect(find.byType(CircularProgressIndicator), findsOneWidget);
      expect(find.text('Alpha Traders'), findsNothing);
      expect(find.text('SECRET_COMPANY_A_DRAFT'), findsNothing);
      expect(find.byType(WorkspaceTabBar), findsNothing);

      // 2. Previous CancelToken was cancelled and fresh non-cancelled token issued.
      expect(tokenBeforeSwitch.isCancelled, isTrue);
      expect(TenantRequestGuard.cancelReason(tokenBeforeSwitch), 'Company switched');
      final guardAfterStart = container.read(tenantRequestGuardProvider);
      expect(guardAfterStart.tenantEpoch, greaterThan(epochBeforeSwitch));
      expect(guardAfterStart.currentToken.isCancelled, isFalse);

      // Complete Company B context load
      completer.complete(
        CompanyContextResponse(
          company: AuthorizedCompany(id: 2, companyName: 'Beta Industries'),
          financialYear: {'id': 202, 'yearName': '2027-28'},
          accessMode: 'ReadWrite',
          token: 'jwt-company-2',
        ),
      );
      await tester.pumpAndSettle();

      // 3. Switching view exited; Beta Industries mounted cleanly; tabs reset to Dashboard only.
      expect(find.byType(CompanySwitchingView), findsNothing);
      expect(find.byKey(const ValueKey('tenant_2_fy_202')), findsOneWidget);
      expect(find.text('Beta Industries'), findsOneWidget);
      expect(find.text('FY 2027-28'), findsOneWidget);
      expect(find.text('Alpha Traders'), findsNothing);
      expect(find.text('SECRET_COMPANY_A_DRAFT'), findsNothing);
      expect(storage.token, 'jwt-company-2');

      final tabsAfter = container.read(workspaceTabsProvider);
      expect(tabsAfter.tabs.length, 1);
      expect(tabsAfter.activeTab.id, 'mod:dashboard');
      expect(tabsAfter.activeTab.kind, WorkspaceTabKind.dashboard);

      // Re-opening Company tab proves StatefulWidget & TextEditingControllers were completely disposed & recreated.
      await tester.tap(find.text('Company').first);
      await tester.pumpAndSettle();
      expect(find.text('SECRET_COMPANY_A_DRAFT'), findsNothing);
      expect(find.widgetWithText(TextFormField, 'Beta Industries'), findsOneWidget);
    });

    testWidgets(
        'Company switch failure cleanly exits switching state, restores prior Company A state, and shows sanitized SnackBar',
        (tester) async {
      tester.view.physicalSize = const Size(1920, 1080);
      tester.view.devicePixelRatio = 1.0;
      addTearDown(tester.view.resetPhysicalSize);
      addTearDown(tester.view.resetDevicePixelRatio);

      final storage = _MemorySecureStorage();
      final authRepo = _ControllableAuthRepository();
      final companyRepo = _ControllableCompanyRepository();
      final fyRepo = _ControllableFyRepository(authRepo);

      final container = ProviderContainer(
        overrides: [
          secureStorageProvider.overrideWithValue(storage),
          authRepositoryProvider.overrideWithValue(authRepo),
          companyRepositoryProvider.overrideWithValue(companyRepo),
          financialYearRepositoryProvider.overrideWithValue(fyRepo),
          dashboardInitProvider.overrideWith((ref) async => _emptyDashboardInit()),
          dashboardWidgetsProvider.overrideWith(
              (ref) async => DashboardWidgetsDto.fromJson(const {})),
          dashboardTrendProvider.overrideWith((ref, period) async => const []),
          aiPendingCountProvider.overrideWith((ref) async => 0),
        ],
      );
      addTearDown(container.dispose);

      await container.read(authNotifierProvider.notifier).fetchAuthorizedCompanies();
      await container
          .read(authNotifierProvider.notifier)
          .selectCompany(1, companyName: 'Alpha Traders');

      await tester.pumpWidget(
        UncontrolledProviderScope(
          container: container,
          child: MaterialApp(
            theme: AppTheme.lightTheme,
            home: const DashboardShell(),
          ),
        ),
      );
      await tester.pumpAndSettle();

      // Open Company tab and trigger switch from Company screen switch button, with failure!
      await tester.tap(find.text('Company').first);
      await tester.pumpAndSettle();

      final failingCompleter = Completer<CompanyContextResponse>();
      authRepo.pendingContextCompleter = failingCompleter;

      await tester.tap(find.byKey(const Key('company_screen_switch_button')));
      await tester.pumpAndSettle();
      await tester.tap(find.text('Beta Industries').last);
      await tester.pump();

      expect(find.byType(CompanySwitchingView), findsOneWidget);
      expect(find.text('Switching to Beta Industries...'), findsOneWidget);

      failingCompleter.completeError(
        DioException(
          requestOptions: RequestOptions(path: 'User/context'),
          type: DioExceptionType.badResponse,
          response: Response(
            requestOptions: RequestOptions(path: 'User/context'),
            statusCode: 403,
            data: {'message': 'Access to target company denied.'},
          ),
        ),
      );
      await tester.pumpAndSettle();

      // Never gets stuck on loader; restores Company A cleanly and displays sanitized SnackBar.
      expect(find.byType(CompanySwitchingView), findsNothing);
      final authAfter = container.read(authNotifierProvider);
      expect(authAfter.isSwitchingCompany, isFalse);
      expect(authAfter.switchingCompanyName, isNull);
      expect(authAfter.activeContext?.company.id, 1);
      expect(find.text('Alpha Traders'), findsWidgets);
      expect(find.text('Access to target company denied.'), findsOneWidget);
    });

    testWidgets(
        'Financial year switch cancels in-flight token, shows FY switching view, invalidates FY providers, and remounts workspace cleanly via ValueKey',
        (tester) async {
      tester.view.physicalSize = const Size(1920, 1080);
      tester.view.devicePixelRatio = 1.0;
      addTearDown(tester.view.resetPhysicalSize);
      addTearDown(tester.view.resetDevicePixelRatio);

      final storage = _MemorySecureStorage();
      final authRepo = _ControllableAuthRepository();
      final companyRepo = _ControllableCompanyRepository();
      final fyRepo = _ControllableFyRepository(authRepo);
      var dashboardFetchCount = 0;

      final container = ProviderContainer(
        overrides: [
          secureStorageProvider.overrideWithValue(storage),
          authRepositoryProvider.overrideWithValue(authRepo),
          companyRepositoryProvider.overrideWithValue(companyRepo),
          financialYearRepositoryProvider.overrideWithValue(fyRepo),
          dashboardInitProvider.overrideWith((ref) async {
            dashboardFetchCount++;
            return _emptyDashboardInit();
          }),
          dashboardWidgetsProvider.overrideWith(
              (ref) async => DashboardWidgetsDto.fromJson(const {})),
          dashboardTrendProvider.overrideWith((ref, period) async => const []),
          aiPendingCountProvider.overrideWith((ref) async => 0),
        ],
      );
      addTearDown(container.dispose);

      await container.read(authNotifierProvider.notifier).fetchAuthorizedCompanies();
      await container
          .read(authNotifierProvider.notifier)
          .selectCompany(1, companyName: 'Alpha Traders');

      await tester.pumpWidget(
        UncontrolledProviderScope(
          container: container,
          child: MaterialApp(
            theme: AppTheme.lightTheme,
            home: const DashboardShell(),
          ),
        ),
      );
      await tester.pumpAndSettle();

      expect(dashboardFetchCount, 1);
      expect(find.text('FY 2026-27'), findsOneWidget);

      // Verify KeyedSubtree has tenant_1_fy_101
      expect(
        find.byKey(const ValueKey('tenant_1_fy_101')),
        findsOneWidget,
      );

      final tokenBeforeFySwitch =
          container.read(tenantRequestGuardProvider).currentToken;
      final fyCompleter = Completer<FinancialYearDto>();
      fyRepo.pendingActivateCompleter = fyCompleter;

      await tester.tap(find.text('FY 2026-27'));
      await tester.pumpAndSettle();
      await tester.tap(find.text('2025-26'));
      await tester.pump();
      await tester.pump(const Duration(milliseconds: 350));

      expect(find.byType(CompanySwitchingView), findsOneWidget);
      expect(find.text('Switching to FY 2025-26...'), findsOneWidget);
      expect(tokenBeforeFySwitch.isCancelled, isTrue);
      expect(
        TenantRequestGuard.cancelReason(tokenBeforeFySwitch),
        'Financial year switched',
      );

      fyCompleter.complete(
        FinancialYearDto(
          id: 102,
          companyId: 1,
          yearName: '2025-26',
          startDate: DateTime.utc(2025, 4, 1),
          endDate: DateTime.utc(2026, 3, 31),
          isCurrent: true,
          isClosed: false,
        ),
      );
      await tester.pumpAndSettle();

      expect(find.byType(CompanySwitchingView), findsNothing);
      expect(find.byKey(const ValueKey('tenant_1_fy_102')), findsOneWidget);
      expect(dashboardFetchCount, greaterThanOrEqualTo(2));
    });
  });
}
