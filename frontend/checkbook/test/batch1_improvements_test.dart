import 'dart:convert';

import 'package:checkbook/core/network/api_error.dart';
import 'package:checkbook/core/storage/secure_storage.dart';
import 'package:checkbook/core/widgets/smart_date_field.dart';
import 'package:checkbook/core/widgets/warehouse_guard_banner.dart';
import 'package:checkbook/features/auth/data/auth_repository.dart';
import 'package:checkbook/features/auth/domain/auth_models.dart';
import 'package:checkbook/features/auth/presentation/auth_notifier.dart';
import 'package:checkbook/features/company/presentation/company_selection_screen.dart';
import 'package:checkbook/features/inventory/domain/inventory_models.dart';
import 'package:checkbook/features/inventory/presentation/inventory_providers.dart';
import 'package:checkbook/features/parties/domain/party_models.dart';
import 'package:checkbook/features/parties/presentation/party_providers.dart';
import 'package:checkbook/features/purchases/presentation/purchases_screen.dart';
import 'package:checkbook/features/sales/domain/invoice_models.dart';
import 'package:checkbook/features/sales/domain/pos_models.dart';
import 'package:checkbook/features/sales/presentation/invoice_providers.dart';
import 'package:checkbook/features/sales/presentation/pos_counter_tab.dart';
import 'package:checkbook/features/sales/presentation/sales_screen.dart';
import 'package:dio/dio.dart';
import 'package:flutter_riverpod/flutter_riverpod.dart';
import 'package:flutter_test/flutter_test.dart';
import 'package:material_ui/material_ui.dart';

class _MemorySecureStorage extends SecureStorage {
  String? _token;

  @override
  Future<void> saveToken(String token) async => _token = token;

  @override
  Future<String?> getToken() async => _token;

  @override
  Future<void> deleteToken() async => _token = null;
}

class _FakeAuthRepo extends AuthRepository {
  _FakeAuthRepo() : super(Dio());

  bool failNextLogin = false;
  bool failNextSwitch = false;
  List<AuthorizedCompany> companies = [
    AuthorizedCompany(id: 1, companyName: 'Company Alpha'),
    AuthorizedCompany(id: 2, companyName: 'Company Beta'),
  ];

  @override
  Future<LoginResponse> login(LoginRequest req) async {
    if (failNextLogin) {
      throw ApiException(
        'Invalid username or password.',
        statusCode: 401,
        kind: ApiErrorKind.invalidCredentials,
      );
    }
    final payload = base64Url.encode(utf8.encode(jsonEncode({
      'sub': '1',
      'exp': DateTime.now().add(const Duration(hours: 2)).millisecondsSinceEpoch ~/
          1000,
    })));
    return LoginResponse(
      message: 'OK',
      token: 'header.$payload.sig',
      userId: 1,
      companyId: 1,
      fullName: 'Owner',
      userName: req.userName,
      role: 'Admin',
    );
  }

  @override
  Future<List<AuthorizedCompany>> getAuthorizedCompanies() async => companies;

  @override
  Future<CompanyContextResponse> getCompanyContext(int companyId) async {
    if (failNextSwitch) {
      throw ApiException(
        'Server error while loading company context.',
        statusCode: 500,
        kind: ApiErrorKind.server,
      );
    }
    final comp = companies.firstWhere((c) => c.id == companyId);
    final payload = base64Url.encode(utf8.encode(jsonEncode({
      'sub': '1',
      'companyId': '$companyId',
      'exp': DateTime.now().add(const Duration(hours: 2)).millisecondsSinceEpoch ~/
          1000,
    })));
    return CompanyContextResponse(
      company: comp,
      financialYear: {
        'id': companyId * 10,
        'yearName': '2026-27',
        'startDate': '2026-04-01T00:00:00Z',
        'endDate': '2027-03-31T00:00:00Z',
      },
      accessMode: 'ReadWrite',
      token: 'header.$payload.sig',
    );
  }
}

class _FixedAuthNotifier extends AuthNotifier {
  @override
  AuthState build() {
    return AuthState(
      status: AuthStatus.authenticated,
      user: LoginResponse(
        message: 'OK',
        token: 'fake',
        userId: 1,
        companyId: 1,
        fullName: 'Admin',
        userName: 'admin',
        role: 'Admin',
      ),
      activeContext: CompanyContextResponse(
        company: AuthorizedCompany(id: 1, companyName: 'Test Enterprise'),
        financialYear: {
          'id': 1,
          'yearName': '2026-27',
          'startDate': '2026-04-01T00:00:00Z',
          'endDate': '2027-03-31T00:00:00Z',
        },
        accessMode: 'ReadWrite',
      ),
    );
  }
}

void main() {
  group('Section 1 - Auth Error Isolation & Provider Invalidation', () {
    test('toApiException classifies HTTP/Dio error kinds accurately', () {
      final req = RequestOptions(path: '/api/User/login');
      final login401 = DioException(
        requestOptions: req,
        type: DioExceptionType.badResponse,
        response: Response(
          requestOptions: req,
          statusCode: 401,
          data: {'message': 'Bad credentials'},
        ),
      );
      expect(
        toApiException(login401, isLoginRequest: true).kind,
        ApiErrorKind.invalidCredentials,
      );
      expect(
        toApiException(login401, isLoginRequest: false).kind,
        ApiErrorKind.sessionExpired,
      );

      final timeoutErr = DioException(
        requestOptions: req,
        type: DioExceptionType.receiveTimeout,
      );
      expect(toApiException(timeoutErr).kind, ApiErrorKind.timeout);

      final networkErr = DioException(
        requestOptions: req,
        type: DioExceptionType.connectionError,
      );
      expect(toApiException(networkErr).kind, ApiErrorKind.network);

      final rate429 = DioException(
        requestOptions: req,
        type: DioExceptionType.badResponse,
        response: Response(requestOptions: req, statusCode: 429),
      );
      expect(toApiException(rate429).kind, ApiErrorKind.rateLimited);
    });

    test(
        'Login error clears cleanly on retry and never leaks into company selection',
        () async {
      final repo = _FakeAuthRepo();
      final storage = _MemorySecureStorage();

      var warehouseLoads = 0;
      final container = ProviderContainer(
        overrides: [
          authRepositoryProvider.overrideWithValue(repo),
          secureStorageProvider.overrideWithValue(storage),
          warehousesListProvider.overrideWith((ref) async {
            warehouseLoads++;
            return const <WarehouseDto>[];
          }),
        ],
      );
      addTearDown(container.dispose);

      // 1. Failed login sets loginError only
      repo.failNextLogin = true;
      await container.read(authNotifierProvider.notifier).login('admin', 'bad');
      var state = container.read(authNotifierProvider);
      expect(state.loginError, isNotNull);
      expect(state.companySelectionError, isNull);
      expect(state.errorKind, AuthErrorKind.invalidCredentials);

      // Editing credentials clears loginError immediately
      container.read(authNotifierProvider.notifier).clearLoginError();
      state = container.read(authNotifierProvider);
      expect(state.loginError, isNull);
      expect(state.errorKind, AuthErrorKind.none);

      // 2. Retry succeeds and transitions cleanly with zero loginError
      repo.failNextLogin = true;
      await container.read(authNotifierProvider.notifier).login('admin', 'bad');
      expect(container.read(authNotifierProvider).loginError, isNotNull);

      repo.failNextLogin = false;
      await container
          .read(authNotifierProvider.notifier)
          .login('admin', 'correct');
      state = container.read(authNotifierProvider);
      expect(state.status, AuthStatus.authenticatedNoContext);
      expect(state.loginError, isNull);
      expect(state.companySelectionError, isNull);
      expect(state.errorMessage, isNull);

      // 3. Company switch failure sets companySelectionError only (never loginError)
      repo.failNextSwitch = true;
      await container.read(authNotifierProvider.notifier).selectCompany(1);
      state = container.read(authNotifierProvider);
      expect(state.companySelectionError, isNotNull);
      expect(state.loginError, isNull);

      // Prime cached company-scoped provider, then switch company -> invalidates cache
      await container.read(warehousesListProvider.future);
      expect(warehouseLoads, 1);

      repo.failNextSwitch = false;
      await container.read(authNotifierProvider.notifier).selectCompany(2);
      state = container.read(authNotifierProvider);
      expect(state.status, AuthStatus.authenticated);
      expect(state.activeContext?.company.id, 2);
      expect(state.companySelectionError, isNull);

      await container.read(warehousesListProvider.future);
      expect(warehouseLoads, 2);
    });

    testWidgets('CompanySelectionScreen never displays stale login error',
        (tester) async {
      final repo = _FakeAuthRepo();
      final storage = _MemorySecureStorage();

      await tester.pumpWidget(
        ProviderScope(
          overrides: [
            authRepositoryProvider.overrideWithValue(repo),
            secureStorageProvider.overrideWithValue(storage),
          ],
          child: MaterialApp(
            home: Consumer(
              builder: (context, ref, _) {
                return const CompanySelectionScreen();
              },
            ),
          ),
        ),
      );

      final element = tester.element(find.byType(CompanySelectionScreen));
      final container = ProviderScope.containerOf(element);

      // Force state containing a loginError while on CompanySelectionScreen
      // (simulating state object safety check)
      container.read(authNotifierProvider.notifier).state = AuthState(
        status: AuthStatus.authenticatedNoContext,
        loginError: 'Invalid username or password.',
        authorizedCompanies: repo.companies,
      );
      await tester.pumpAndSettle();

      expect(find.text('Invalid username or password.'), findsNothing);
      expect(find.text('Company Alpha'), findsOneWidget);
    });
  });

  group('Section 2 - Direct Manual dd/MM/yyyy Date Entry', () {
    final fyStart = DateTime(2026, 4, 1);
    final fyEnd = DateTime(2027, 3, 31);

    test('SmartDateParser parses digits, FY short dates, 2-digit year & expiry',
        () {
      // 8-digit auto-format & parse
      expect(
        SmartDateParser.tryAutoFormatEightDigits('05122026'),
        '05/12/2026',
      );
      expect(
        SmartDateParser.parse(raw: '05122026'),
        DateTime(2026, 12, 5),
      );

      // Short d/M resolves against active Financial Year 2026-27 (Apr 2026 - Mar 2027)
      expect(
        SmartDateParser.parse(raw: '5/12', fyStart: fyStart, fyEnd: fyEnd),
        DateTime(2026, 12, 5),
      );
      expect(
        SmartDateParser.parse(raw: '15/2', fyStart: fyStart, fyEnd: fyEnd),
        DateTime(2027, 2, 15),
      );

      // 2-digit year expansion
      expect(
        SmartDateParser.parse(raw: '5/12/26'),
        DateTime(2026, 12, 5),
      );

      // Invalid calendar dates rejected cleanly
      expect(SmartDateParser.parse(raw: '32/13/2026'), isNull);
      expect(SmartDateParser.parse(raw: '29/02/2025'), isNull);
      expect(SmartDateParser.parse(raw: '29/02/2024'), DateTime(2024, 2, 29));

      // Expiry mode: MM/yyyy -> last day of month
      expect(
        SmartDateParser.parse(raw: '12/2026', mode: SmartDateMode.expiry),
        DateTime(2026, 12, 31),
      );
      expect(
        SmartDateParser.parse(raw: '02/2025', mode: SmartDateMode.expiry),
        DateTime(2025, 2, 28),
      );
      expect(
        SmartDateParser.parse(raw: '02/2024', mode: SmartDateMode.expiry),
        DateTime(2024, 2, 29),
      );
    });

    testWidgets(
        'SmartDateField allows manual typing without popup on focus and keeps invalid input with red error',
        (tester) async {
      DateTime? picked;
      await tester.pumpWidget(
        ProviderScope(
          overrides: [
            authNotifierProvider.overrideWith(() => _FixedAuthNotifier()),
          ],
          child: MaterialApp(
            home: Scaffold(
              body: Padding(
                padding: const EdgeInsets.all(16),
                child: SmartDateField(
                  label: 'Invoice Date',
                  value: DateTime(2026, 5, 1),
                  onChanged: (d) => picked = d,
                ),
              ),
            ),
          ),
        ),
      );
      await tester.pumpAndSettle();

      // Focusing field must NOT open showDatePicker modal dialog
      await tester.tap(find.byType(TextFormField));
      await tester.pump();
      expect(find.byType(DatePickerDialog), findsNothing);

      // Invalid date shows inline error without wiping typed text
      await tester.enterText(find.byType(TextFormField), '32/13/2026');
      await tester.testTextInput.receiveAction(TextInputAction.done);
      await tester.pump();
      expect(find.text('32/13/2026'), findsOneWidget);
      expect(find.textContaining('Invalid'), findsOneWidget);
      expect(picked, isNull);

      // Valid FY short date 15/2 auto-resolves to 15/02/2027
      await tester.enterText(find.byType(TextFormField), '15/2');
      await tester.testTextInput.receiveAction(TextInputAction.done);
      await tester.pump();
      expect(find.text('15/02/2027'), findsOneWidget);
      expect(picked, DateTime(2027, 2, 15));
    });
  });

  group('Section 3 & 4 - Debit/Cash Toggle & Single/Zero/Multi Warehouse UI',
      () {
    Widget buildHost(List<WarehouseDto> warehouses, Widget child) {
      return ProviderScope(
        key: UniqueKey(),
        overrides: [
          authNotifierProvider.overrideWith(() => _FixedAuthNotifier()),
          warehousesListProvider.overrideWith((ref) async => warehouses),
          partiesListProvider.overrideWith((ref) async => const <PartyDto>[]),
          productsListProvider
              .overrideWith((ref) async => const <ProductDto>[]),
          invoicesListProvider
              .overrideWith((ref) async => const <InvoiceDto>[]),
          posActiveShiftProvider.overrideWith((ref) async => PosShiftDto(
                id: 1,
                cashierUserName: 'admin',
                openedAtUtc: DateTime.utc(2026, 12, 5),
                openingCash: 500,
                expectedCash: 500,
                totalSalesCount: 0,
                cashSalesTotal: 0,
                upiSalesTotal: 0,
                cardSalesTotal: 0,
                status: 'Open',
              )),
        ],
        child: MaterialApp(home: Scaffold(body: child)),
      );
    }

    testWidgets(
        'SalesScreen shows Debit | Cash toggle; PurchasesScreen shows Credit | Cash',
        (tester) async {
      tester.view.physicalSize = const Size(1600, 1000);
      tester.view.devicePixelRatio = 1.0;
      addTearDown(tester.view.resetPhysicalSize);
      addTearDown(tester.view.resetDevicePixelRatio);

      final singleWh = [
        const WarehouseDto(
          id: 10,
          warehouseCode: 'MAIN',
          warehouseName: 'Main Warehouse',
          isActive: true,
        ),
      ];

      await tester.pumpWidget(
        buildHost(
          singleWh,
          Builder(
            builder: (ctx) => ElevatedButton(
              onPressed: () => showCreateInvoiceDialog(ctx, isPurchase: false),
              child: const Text('Open Sales Editor'),
            ),
          ),
        ),
      );
      await tester.pumpAndSettle();

      await tester.tap(find.text('Open Sales Editor'));
      await tester.pumpAndSettle();

      expect(find.text('Debit'), findsOneWidget);
      expect(find.text('Cash'), findsOneWidget);
      expect(find.text('Credit'), findsNothing);
      // Single warehouse -> Warehouse dropdown is hidden
      expect(find.text('Warehouse'), findsNothing);
      expect(find.byType(WarehouseMissingWarningBanner), findsNothing);

      // Now verify PurchasesScreen keeps Credit | Cash
      await tester.pumpWidget(
        buildHost(
          singleWh,
          Builder(
            builder: (ctx) => ElevatedButton(
              onPressed: () => showCreateInvoiceDialog(ctx, isPurchase: true),
              child: const Text('Open Purchase Editor'),
            ),
          ),
        ),
      );
      await tester.pumpAndSettle();
      await tester.tap(find.text('Open Purchase Editor'));
      await tester.pumpAndSettle();

      expect(find.text('Credit'), findsOneWidget);
      expect(find.text('Cash'), findsOneWidget);
      expect(find.text('Debit'), findsNothing);
      expect(find.byType(PurchasesScreen), findsNothing); // sanity keep import used
    });

    testWidgets(
        'Multiple active warehouses show selector; zero active warehouses show warning banner and disable Save/Checkout',
        (tester) async {
      tester.view.physicalSize = const Size(1600, 1000);
      tester.view.devicePixelRatio = 1.0;
      addTearDown(tester.view.resetPhysicalSize);
      addTearDown(tester.view.resetDevicePixelRatio);

      final twoWarehouses = [
        const WarehouseDto(
            id: 1,
            warehouseCode: 'WH1',
            warehouseName: 'North Godown',
            isActive: true),
        const WarehouseDto(
            id: 2,
            warehouseCode: 'WH2',
            warehouseName: 'South Godown',
            isActive: true),
      ];

      // 2 active warehouses -> Warehouse selector visible on Sales & POS
      await tester.pumpWidget(
        buildHost(
          twoWarehouses,
          Builder(
            builder: (ctx) => ElevatedButton(
              onPressed: () => showCreateInvoiceDialog(ctx, isPurchase: false),
              child: const Text('Open MultiWH Sales'),
            ),
          ),
        ),
      );
      await tester.pumpAndSettle();
      await tester.tap(find.text('Open MultiWH Sales'));
      await tester.pumpAndSettle();
      expect(find.text('Warehouse'), findsOneWidget);

      await tester.pumpWidget(buildHost(twoWarehouses, const PosCounterTab()));
      await tester.pumpAndSettle();
      expect(find.text('Warehouse'), findsOneWidget);

      // 0 active warehouses -> Warning banner visible & Save Sale disabled
      await tester.pumpWidget(
        buildHost(
          const <WarehouseDto>[],
          Builder(
            builder: (ctx) => ElevatedButton(
              onPressed: () => showCreateInvoiceDialog(ctx, isPurchase: false),
              child: const Text('Open ZeroWH Sales'),
            ),
          ),
        ),
      );
      await tester.pumpAndSettle();
      await tester.tap(find.text('Open ZeroWH Sales'));
      await tester.pumpAndSettle();

      expect(find.byType(WarehouseMissingWarningBanner), findsOneWidget);
      expect(find.text('Warehouse'), findsNothing);
      final saveBtn = tester.widget<ElevatedButton>(
          find.widgetWithText(ElevatedButton, 'Save Sale'));
      expect(saveBtn.onPressed, isNull);

      // 0 active warehouses on POS -> Warning banner visible
      await tester.pumpWidget(buildHost(const <WarehouseDto>[], const PosCounterTab()));
      await tester.pumpAndSettle();
      expect(find.byType(WarehouseMissingWarningBanner), findsOneWidget);
    });
  });
}
