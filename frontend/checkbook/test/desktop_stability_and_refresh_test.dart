import 'dart:async';
import 'dart:convert';
import 'dart:typed_data';

import 'package:checkbook/core/auth/session_signal.dart';
import 'package:checkbook/core/network/dio_client.dart';
import 'package:checkbook/core/services/local_engine_watchdog.dart';
import 'package:checkbook/core/storage/secure_storage.dart';
import 'package:checkbook/features/auth/data/auth_repository.dart';
import 'package:checkbook/features/auth/domain/auth_models.dart';
import 'package:checkbook/features/auth/presentation/auth_notifier.dart';
import 'package:checkbook/features/company/data/company_repository.dart';
import 'package:checkbook/features/company/domain/company_models.dart';
import 'package:checkbook/features/company/presentation/company_master_controller.dart';
import 'package:checkbook/features/parties/domain/party_models.dart';
import 'package:checkbook/features/parties/presentation/party_master_screen.dart';
import 'package:checkbook/features/parties/presentation/party_providers.dart';
import 'package:checkbook/features/sales/data/invoice_repository.dart';
import 'package:checkbook/features/sales/presentation/invoice_providers.dart';
import 'package:dio/dio.dart';
import 'package:flutter_riverpod/flutter_riverpod.dart';
import 'package:flutter_secure_storage/flutter_secure_storage.dart';
import 'package:flutter_test/flutter_test.dart';
import 'package:material_ui/material_ui.dart';

class _InMemorySecureStorage extends SecureStorage {
  String? token;
  String? refreshToken;

  @override
  Future<void> saveToken(String token) async => this.token = token;

  @override
  Future<String?> getToken() async => token;

  @override
  Future<void> deleteToken() async => token = null;

  @override
  Future<void> saveRefreshToken(String token) async => refreshToken = token;

  @override
  Future<String?> getRefreshToken() async => refreshToken;

  @override
  Future<void> deleteRefreshToken() async => refreshToken = null;

  @override
  Future<void> saveTokens({required String token, String? refreshToken}) async {
    this.token = token;
    if (refreshToken != null && refreshToken.isNotEmpty) {
      this.refreshToken = refreshToken;
    }
  }

  @override
  Future<void> clearTokens() async {
    token = null;
    refreshToken = null;
  }
}

class _FakeHttpAdapter implements HttpClientAdapter {
  _FakeHttpAdapter(this.handler);

  final Future<ResponseBody> Function(RequestOptions options) handler;

  @override
  Future<ResponseBody> fetch(
    RequestOptions options,
    Stream<Uint8List>? requestStream,
    Future<void>? cancelFuture,
  ) =>
      handler(options);

  @override
  void close({bool force = false}) {}
}

ResponseBody _jsonBody(Object data, int statusCode) {
  return ResponseBody.fromString(
    jsonEncode(data),
    statusCode,
    headers: {
      Headers.contentTypeHeader: ['application/json'],
    },
  );
}

class _MockInvoiceRepo extends InvoiceRepository {
  _MockInvoiceRepo(this.onFetch) : super(Dio());

  final Future<InvoicePageResult> Function(int page) onFetch;

  @override
  Future<InvoicePageResult> getInvoicesPage({
    int page = 1,
    int pageSize = 100,
    int? financialYearId,
    DateTime? fromDate,
    DateTime? toDate,
    bool? onlyCancelled,
    String? invoiceType,
    bool summaryOnly = false,
  }) =>
      onFetch(page);
}

class _MockCompanyRepo extends CompanyRepository {
  _MockCompanyRepo(this.onCreate) : super(Dio());

  final Future<int> Function(CompanyCreateDto dto) onCreate;

  @override
  Future<int> createCompany(CompanyCreateDto dto) => onCreate(dto);
}

class _MockAuthRepo extends AuthRepository {
  _MockAuthRepo() : super(Dio());

  @override
  Future<RefreshTokenResponse?> refreshToken(
    String refreshToken, {
    int? companyId,
  }) async =>
      null;

  @override
  Future<void> logout() async {}
}

void main() {
  group('Silent Token Refresh & Concurrency Safety', () {
    test(
      'Concurrent 401 responses share a single refresh Completer and retry without 401 cascade',
      () async {
        final storage = _InMemorySecureStorage()
          ..token = 'expired-access-jwt'
          ..refreshToken = 'valid-refresh-jwt';

        var refreshCallCount = 0;
        var apiCallCount = 0;
        var sessionExpiredCount = 0;

        late Dio dio;
        dio = Dio(BaseOptions(baseUrl: 'http://127.0.0.1:5062/api/'));
        dio.httpClientAdapter = _FakeHttpAdapter((options) async {
          if (options.path.contains('User/refresh')) {
            refreshCallCount++;
            await Future<void>.delayed(const Duration(milliseconds: 30));
            return _jsonBody({
              'token': 'fresh-access-jwt',
              'refreshToken': 'fresh-refresh-jwt',
              'userId': 1,
              'companyId': 1,
              'fullName': 'Admin',
              'userName': 'admin',
              'role': 'Admin',
            }, 200);
          }

          apiCallCount++;
          final auth = options.headers['Authorization']?.toString();
          if (auth == 'Bearer fresh-access-jwt') {
            return _jsonBody({'items': [], 'ok': true}, 200);
          }
          return _jsonBody({'message': 'Token expired'}, 401);
        });

        dio.interceptors.add(
          InterceptorsWrapper(
            onRequest: (options, handler) async {
              final token = await storage.getToken();
              if (token != null) {
                options.headers['Authorization'] = 'Bearer $token';
              }
              handler.next(options);
            },
          ),
        );

        final coordinator = AuthRefreshCoordinator(
          performRefresh: () async {
            final rt = await storage.getRefreshToken();
            if (rt == null || rt.isEmpty) {
              return const RefreshAttemptResult.unauthorized();
            }
            final refreshDio = Dio(
              BaseOptions(baseUrl: dio.options.baseUrl),
            )..httpClientAdapter = dio.httpClientAdapter;
            final res = await refreshDio.post<Map<String, dynamic>>(
              'User/refresh',
              data: {'refreshToken': rt},
            );
            final newAccess = res.data!['token'] as String;
            final newRefresh = res.data!['refreshToken'] as String;
            await storage.saveTokens(
              token: newAccess,
              refreshToken: newRefresh,
            );
            return RefreshAttemptResult.succeeded(newAccess);
          },
        );

        attachSilentAuthRefreshInterceptor(
          dio: dio,
          refreshCoordinator: coordinator,
          onPermanentUnauthorized: () => sessionExpiredCount++,
        );

        // Fire 5 concurrent requests that all hit 401 simultaneously
        final responses = await Future.wait(
          List.generate(5, (i) => dio.get('Account/list/$i')),
        );

        expect(responses.length, 5);
        for (final r in responses) {
          expect(r.statusCode, 200);
        }
        expect(refreshCallCount, 1);
        expect(apiCallCount, 10); // 5 initial 401s + 5 retried 200s
        expect(sessionExpiredCount, 0);
        expect(coordinator.hasInFlightRefresh, isFalse);
        expect(storage.token, 'fresh-access-jwt');
        expect(storage.refreshToken, 'fresh-refresh-jwt');
      },
    );

    test(
      'AuthRefreshCoordinator releases Completer in finally on transient error and never fires session expired',
      () async {
        var sessionExpiredCount = 0;
        final coordinator = AuthRefreshCoordinator(
          performRefresh: () async {
            throw StateError('Simulated connection drop');
          },
        );

        final dio = Dio(BaseOptions(baseUrl: 'http://127.0.0.1:5062/api/'));
        dio.httpClientAdapter = _FakeHttpAdapter(
          (_) async => _jsonBody({'message': 'Unauthorized'}, 401),
        );

        attachSilentAuthRefreshInterceptor(
          dio: dio,
          refreshCoordinator: coordinator,
          onPermanentUnauthorized: () => sessionExpiredCount++,
        );

        await expectLater(
          dio.get('Account/list'),
          throwsA(isA<DioException>()),
        );
        expect(coordinator.hasInFlightRefresh, isFalse);
        expect(sessionExpiredCount, 0);

        final container = ProviderContainer();
        addTearDown(container.dispose);
        expect(container.read(sessionExpiredSignalProvider), 0);
      },
    );
  });

  group('LocalEngineWatchdog & Auto-Recovery Retry', () {
    test(
      'Watchdog detects unexpected exit, coalesces concurrent recoveries, and applies bounded backoff',
      () async {
        var processAlive = true;
        var healthy = true;
        var restartCalls = 0;
        final recordedDelays = <Duration>[];

        final watchdog = LocalEngineWatchdog(
          healthCheck: () async => healthy,
          isProcessAlive: () => processAlive,
          restartEngine: () async {
            restartCalls++;
            await Future<void>.delayed(const Duration(milliseconds: 20));
            if (restartCalls >= 2) {
              processAlive = true;
              healthy = true;
              return true;
            }
            return false;
          },
          delay: (d) async => recordedDelays.add(d),
          initialBackoff: const Duration(seconds: 1),
          maxBackoff: const Duration(seconds: 30),
        );

        expect(watchdog.computeBackoff(1), const Duration(seconds: 1));
        expect(watchdog.computeBackoff(2), const Duration(seconds: 2));
        expect(watchdog.computeBackoff(3), const Duration(seconds: 4));
        expect(watchdog.computeBackoff(6), const Duration(seconds: 30));
        expect(watchdog.computeBackoff(10), const Duration(seconds: 30));

        watchdog.start();
        addTearDown(watchdog.stop);

        // Single health blip does not restart
        healthy = false;
        await watchdog.runProbeOnce();
        expect(restartCalls, 0);
        expect(watchdog.consecutiveHealthFailures, 1);

        // Recovering health resets consecutive failures
        healthy = true;
        await watchdog.runProbeOnce();
        expect(watchdog.consecutiveHealthFailures, 0);

        // Process crashes unexpectedly: concurrent recoverIfNeeded calls coalesce
        processAlive = false;
        healthy = false;
        final firstResults = await Future.wait([
          watchdog.recoverIfNeeded(),
          watchdog.recoverIfNeeded(),
          watchdog.recoverIfNeeded(),
        ]);
        expect(firstResults, [false, false, false]);
        expect(restartCalls, 1);
        expect(watchdog.consecutiveRestartFailures, 1);

        // Second recovery applies 1s backoff and succeeds
        final recovered = await watchdog.recoverIfNeeded();
        expect(recovered, isTrue);
        expect(restartCalls, 2);
        expect(recordedDelays, [const Duration(seconds: 1)]);
        expect(watchdog.consecutiveRestartFailures, 0);
      },
    );

    test(
      'LocalEngineRecoveryAndRetryInterceptor recovers crashed local engine and retries GET seamlessly',
      () async {
        var engineAlive = false;
        var recoverCalls = 0;

        final dio = Dio(BaseOptions(baseUrl: 'http://127.0.0.1:5062/api/'));
        dio.httpClientAdapter = _FakeHttpAdapter((options) async {
          if (!engineAlive) {
            throw DioException(
              requestOptions: options,
              type: DioExceptionType.connectionError,
              message: 'Connection refused',
            );
          }
          return _jsonBody({'status': 'ok'}, 200);
        });

        dio.interceptors.add(
          LocalEngineRecoveryAndRetryInterceptor(
            dio,
            isLocalEngineUri: (uri) =>
                uri.host == '127.0.0.1' && uri.port == 5062,
            recoverLocalEngine: () async {
              recoverCalls++;
              engineAlive = true;
              return true;
            },
          ),
        );

        final res = await dio.get('Party');
        expect(res.statusCode, 200);
        expect(res.data, {'status': 'ok'});
        expect(recoverCalls, 1);

        // ReceiveTimeout on POST must NOT auto-retry to avoid duplicate financial posting
        var postCalls = 0;
        final postDio = Dio(BaseOptions(baseUrl: 'http://127.0.0.1:5062/api/'));
        postDio.httpClientAdapter = _FakeHttpAdapter((options) async {
          postCalls++;
          throw DioException(
            requestOptions: options,
            type: DioExceptionType.receiveTimeout,
          );
        });
        postDio.interceptors.add(
          LocalEngineRecoveryAndRetryInterceptor(
            postDio,
            isLocalEngineUri: (uri) =>
                uri.host == '127.0.0.1' && uri.port == 5062,
            recoverLocalEngine: () async => true,
          ),
        );

        await expectLater(
          postDio.post('Voucher', data: {'amount': 100}),
          throwsA(isA<DioException>()),
        );
        expect(postCalls, 1);
      },
    );
  });

  group('Loading-state cleanup & Retry UX', () {
    test(
      'InvoicePaginationController always clears isLoadingMore in finally on timeout or tenant cancel',
      () async {
        final repo = _MockInvoiceRepo((page) async {
          if (page == 2) {
            throw DioException(
              requestOptions: RequestOptions(path: 'Invoice'),
              type: DioExceptionType.receiveTimeout,
            );
          }
          throw DioException(
            requestOptions: RequestOptions(path: 'Invoice'),
            type: DioExceptionType.cancel,
            error: 'Company switched',
          );
        });

        final container = ProviderContainer(
          overrides: [invoiceRepositoryProvider.overrideWithValue(repo)],
        );
        addTearDown(container.dispose);

        final ctrl = container.read(invoicePaginationProvider.notifier);
        ctrl.recordFirstPage(
          InvoicePageResult(
            items: const [],
            totalCount: 250,
            page: 1,
            pageSize: 100,
            hasMore: true,
          ),
        );

        // Page 2 times out -> isLoadingMore cleared & error recorded
        await ctrl.loadNextPage();
        var state = container.read(invoicePaginationProvider);
        expect(state.isLoadingMore, isFalse);
        expect(state.loadMoreError, isNotNull);

        // Simulate company-switch cancel while mounted -> isLoadingMore STILL cleared!
        ctrl.recordFirstPage(
          InvoicePageResult(
            items: const [],
            totalCount: 250,
            page: 2,
            pageSize: 100,
            hasMore: true,
          ),
        );
        await ctrl.loadNextPage();
        state = container.read(invoicePaginationProvider);
        expect(state.isLoadingMore, isFalse);
      },
    );

    test(
      'CompanyMasterController clears isLoading in finally on timeout',
      () async {
        final storage = _InMemorySecureStorage();
        final repo = _MockCompanyRepo((_) async {
          throw DioException(
            requestOptions: RequestOptions(path: 'Company/1'),
            type: DioExceptionType.connectionTimeout,
          );
        });

        final container = ProviderContainer(
          overrides: [
            secureStorageProvider.overrideWithValue(storage),
            authRepositoryProvider.overrideWithValue(_MockAuthRepo()),
            companyRepositoryProvider.overrideWithValue(repo),
          ],
        );
        addTearDown(container.dispose);

        // Let AuthNotifier._initializeSession() settle before reading/saving
        // CompanyMasterController so no async session initialization leaks past dispose.
        container.read(authNotifierProvider);
        await Future<void>.delayed(Duration.zero);

        final ctrl = container.read(companyMasterControllerProvider.notifier);
        final ok = await ctrl.saveCompany(
          CompanyCreateDto(
            companyName: 'Demo Traders',
            companyCode: 'ME01',
            city: 'Rajkot',
            pinCode: '360001',
            pan: 'ABCDE1234F',
            ownerName: 'Owner',
            mobileNo: '9999999999',
            email: 'a@b.com',
            address: 'Road',
            gstNo: '24ABCDE1234F1Z5',
            stateCode: '24',
            registrationType: 1,
          ),
        );
        expect(ok, isFalse);
        expect(container.read(companyMasterControllerProvider).isLoading, isFalse);
        await Future<void>.delayed(Duration.zero);
      },
    );

    testWidgets(
      'PartyMasterScreen displays Retry button on failure and reloads accounts on tap',
      (WidgetTester tester) async {
        FlutterSecureStorage.setMockInitialValues({});
        tester.view.physicalSize = const Size(1280, 800);
        tester.view.devicePixelRatio = 1.0;
        addTearDown(tester.view.resetPhysicalSize);
        addTearDown(tester.view.resetDevicePixelRatio);

        var shouldFail = true;
        await tester.pumpWidget(
          ProviderScope(
            overrides: [
              partiesListProvider.overrideWith((ref) async {
                if (shouldFail) {
                  throw Exception(
                    'Unable to reach the server. Check your connection.',
                  );
                }
                return const [
                  PartyDto(
                    id: 1,
                    partyName: 'Alpha Traders',
                    accountId: 10,
                    partyType: 'Customer',
                    mobileNo: '9876543210',
                    gstin: '',
                    registrationType: 1,
                    creditDays: 30,
                    openingBalance: 0,
                    accountGroup: 'Sundry Debtors',
                  ),
                ];
              }),
              accountGroupsListProvider.overrideWith((ref) async => const []),
            ],
            child: const MaterialApp(
              home: Scaffold(body: PartyMasterScreen()),
            ),
          ),
        );

        await tester.pumpAndSettle();
        expect(
          find.textContaining('Failed to load accounts:'),
          findsOneWidget,
        );
        expect(find.text('Retry'), findsOneWidget);

        shouldFail = false;
        await tester.tap(find.text('Retry'));
        await tester.pumpAndSettle();

        expect(find.text('Alpha Traders'), findsOneWidget);
        expect(find.text('Retry'), findsNothing);
      },
    );
  });
}
