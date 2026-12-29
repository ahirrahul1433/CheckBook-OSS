import 'dart:async';

import 'package:dio/dio.dart';
import 'package:flutter/foundation.dart';
import 'package:flutter_riverpod/flutter_riverpod.dart';
import '../storage/secure_storage.dart';
import '../storage/server_config_storage.dart';
import '../auth/session_signal.dart';
import 'api_url_resolver.dart';
import 'device_probe_stub.dart' if (dart.library.io) 'device_probe_io.dart';
import '../services/local_engine_supervisor.dart';
import 'tenant_request_guard.dart';
import '../../features/auth/domain/auth_models.dart';

const String _compileTimeApiBaseUrl = String.fromEnvironment('API_BASE_URL', defaultValue: '');

class ServerConfigState {
  final String? storedUrl;
  final bool isLoaded;

  const ServerConfigState({
    this.storedUrl,
    this.isLoaded = false,
  });

  ServerConfigState copyWith({
    String? storedUrl,
    bool clearStoredUrl = false,
    bool? isLoaded,
  }) {
    return ServerConfigState(
      storedUrl: clearStoredUrl ? null : (storedUrl ?? this.storedUrl),
      isLoaded: isLoaded ?? this.isLoaded,
    );
  }
}

final serverConfigProvider = NotifierProvider<ServerConfigNotifier, ServerConfigState>(() {
  return ServerConfigNotifier();
});

class ServerConfigNotifier extends Notifier<ServerConfigState> {
  Future<ServerConfigState>? _loadFuture;

  @override
  ServerConfigState build() {
    _loadFuture = _loadPersistedUrl();
    return const ServerConfigState();
  }

  Future<ServerConfigState> ensureLoaded() async {
    if (state.isLoaded) return state;
    final future = _loadFuture ??= _loadPersistedUrl();
    return await future;
  }

  Future<ServerConfigState> _loadPersistedUrl() async {
    final storage = ref.read(serverConfigStorageProvider);
    final raw = await storage.getServerUrl();
    if (!ref.mounted) return state;
    if (state.isLoaded) return state;
    final normalized = ApiUrlResolver.tryNormalize(raw);
    final loaded = ServerConfigState(storedUrl: normalized, isLoaded: true);
    state = loaded;
    return loaded;
  }

  Future<String> setServerUrl(String rawUrl) async {
    final normalized = ApiUrlResolver.normalizeAndValidate(rawUrl);
    await ref.read(serverConfigStorageProvider).saveServerUrl(normalized);
    state = ServerConfigState(storedUrl: normalized, isLoaded: true);
    return normalized;
  }

  Future<void> resetToDefault() async {
    await ref.read(serverConfigStorageProvider).clearServerUrl();
    state = const ServerConfigState(storedUrl: null, isLoaded: true);
  }

  Future<String> testConnection(String rawUrl) async {
    final normalized = ApiUrlResolver.normalizeAndValidate(rawUrl);
    final healthUrl = Uri.parse(normalized).resolve('/health/ready').toString();
    final probeDio = Dio(BaseOptions(
      connectTimeout: const Duration(seconds: 10),
      receiveTimeout: const Duration(seconds: 20),
      sendTimeout: const Duration(seconds: 20),
      validateStatus: (status) => status != null && status < 500,
    ));

    try {
      final response = await probeDio.get(healthUrl);
      if (response.statusCode == 200) {
        return 'Connected! Server and database are ready.';
      }
      throw Exception('Server responded with HTTP ${response.statusCode}.');
    } finally {
      probeDio.close();
    }
  }
}

final apiUrlResolutionProvider = Provider<ApiUrlResolution>((ref) {
  final serverConfig = ref.watch(serverConfigProvider);
  return ApiUrlResolver.resolve(
    isWeb: kIsWeb,
    isRelease: kReleaseMode,
    platform: kIsWeb ? AppTargetPlatform.web : resolveNativeOrDefaultPlatform(),
    browserUri: kIsWeb ? Uri.base : null,
    compileTimeApiBaseUrl: _compileTimeApiBaseUrl,
    storedServerUrl: serverConfig.storedUrl,
    isAndroidEmulator: !kIsWeb && isAndroidEmulatorDevice(),
    hasBundledLocalEngine:
        !kIsWeb && LocalEngineSupervisor.instance.hasBundledEngine,
  );
});

enum RefreshAttemptStatus {
  succeeded,
  unauthorized,
  transientFailure,
}

class RefreshAttemptResult {
  const RefreshAttemptResult._({
    required this.status,
    this.accessToken,
  });

  const RefreshAttemptResult.succeeded(String token)
      : this._(status: RefreshAttemptStatus.succeeded, accessToken: token);

  const RefreshAttemptResult.unauthorized()
      : this._(status: RefreshAttemptStatus.unauthorized);

  const RefreshAttemptResult.transientFailure()
      : this._(status: RefreshAttemptStatus.transientFailure);

  final RefreshAttemptStatus status;
  final String? accessToken;
}

/// Coalesces concurrent 401 refresh attempts into a single shared in-flight
/// [Completer], always released in `try / finally`.
class AuthRefreshCoordinator {
  AuthRefreshCoordinator({
    required this._performRefresh,
  });

  final Future<RefreshAttemptResult> Function() _performRefresh;
  Completer<RefreshAttemptResult>? _inFlight;

  @visibleForTesting
  bool get hasInFlightRefresh => _inFlight != null;

  Future<RefreshAttemptResult> refresh() {
    final existing = _inFlight;
    if (existing != null) {
      return existing.future;
    }

    final completer = Completer<RefreshAttemptResult>();
    _inFlight = completer;

    () async {
      try {
        final result = await _performRefresh();
        if (!completer.isCompleted) {
          completer.complete(result);
        }
      } catch (_) {
        if (!completer.isCompleted) {
          completer.complete(const RefreshAttemptResult.transientFailure());
        }
      } finally {
        if (identical(_inFlight, completer)) {
          _inFlight = null;
        }
      }
    }();

    return completer.future;
  }
}

/// Attaches [AuthRefreshCoordinator] to a [Dio] instance to silently refresh
/// expired access tokens on 401 responses without triggering session-expired
/// cascades when multiple requests fail simultaneously.
void attachSilentAuthRefreshInterceptor({
  required Dio dio,
  required AuthRefreshCoordinator refreshCoordinator,
  void Function()? onPermanentUnauthorized,
}) {
  dio.interceptors.add(
    InterceptorsWrapper(
      onError: (DioException e, handler) async {
        if (e.type == DioExceptionType.cancel) {
          return handler.next(e);
        }

        final options = e.requestOptions;
        final path = options.path.toLowerCase();
        final isAuthEndpoint =
            path.contains('user/login') || path.contains('user/refresh');

        if (e.response?.statusCode != 401 || isAuthEndpoint) {
          return handler.next(e);
        }

        if (options.extra['skipAuthRefresh'] == true ||
            options.extra['_authRetried'] == true) {
          return handler.next(e);
        }

        final result = await refreshCoordinator.refresh();
        if (result.status == RefreshAttemptStatus.succeeded &&
            result.accessToken != null &&
            result.accessToken!.isNotEmpty) {
          if (options.cancelToken?.isCancelled == true) {
            return handler.next(e);
          }

          options.extra['_authRetried'] = true;
          options.headers['Authorization'] = 'Bearer ${result.accessToken}';

          try {
            final retryResponse = await dio.fetch<dynamic>(options);
            return handler.resolve(retryResponse);
          } on DioException catch (retryErr) {
            return handler.next(retryErr);
          }
        }

        if (result.status == RefreshAttemptStatus.unauthorized) {
          onPermanentUnauthorized?.call();
        }

        return handler.next(e);
      },
    ),
  );
}

final Provider<Dio> dioProvider = Provider<Dio>((ref) {
  final container = ref.container;
  final secureStorage = ref.watch(secureStorageProvider);
  final resolution = ref.watch(apiUrlResolutionProvider);
  final tenantGuard = ref.watch(tenantRequestGuardProvider);

  final dio = Dio(BaseOptions(
    baseUrl: resolution.baseUrl ?? 'https://unconfigured.invalid/api/',
    connectTimeout: const Duration(seconds: 10),
    receiveTimeout: const Duration(seconds: 20),
    sendTimeout: const Duration(seconds: 20),
    responseType: ResponseType.json,
  ));

  if (!kReleaseMode) {
    dio.interceptors.add(LogInterceptor(
      request: true,
      requestHeader: false,
      requestBody: false,
      responseHeader: false,
      responseBody: false,
      error: true,
    ));
  }

  final refreshCoordinator = AuthRefreshCoordinator(
    performRefresh: () async {
      final refreshToken = await secureStorage.getRefreshToken();
      if (refreshToken == null || refreshToken.isEmpty) {
        return const RefreshAttemptResult.unauthorized();
      }

      final activeResolution = container.read(apiUrlResolutionProvider);
      final baseUrl = activeResolution.baseUrl ?? dio.options.baseUrl;
      if (activeResolution.requiresConfiguration ||
          baseUrl.contains('unconfigured.invalid')) {
        return const RefreshAttemptResult.transientFailure();
      }

      final refreshDio = Dio(
        BaseOptions(
          baseUrl: baseUrl,
          connectTimeout: const Duration(seconds: 10),
          receiveTimeout: const Duration(seconds: 20),
          sendTimeout: const Duration(seconds: 20),
          responseType: ResponseType.json,
        ),
      )..httpClientAdapter = dio.httpClientAdapter;

      try {
        final response = await refreshDio.post<dynamic>(
          'User/refresh',
          data: RefreshTokenRequest(refreshToken: refreshToken).toJson(),
        );
        final raw = response.data;
        final map = raw is Map<String, dynamic>
            ? raw
            : (raw is Map ? Map<String, dynamic>.from(raw) : null);
        if (map == null) {
          return const RefreshAttemptResult.transientFailure();
        }
        final parsed = RefreshTokenResponse.fromJson(map);
        if (parsed.token.isEmpty) {
          return const RefreshAttemptResult.transientFailure();
        }
        await secureStorage.saveTokens(
          token: parsed.token,
          refreshToken: parsed.refreshToken,
        );
        return RefreshAttemptResult.succeeded(parsed.token);
      } on DioException catch (err) {
        final status = err.response?.statusCode;
        if (status == 401 || status == 403) {
          return const RefreshAttemptResult.unauthorized();
        }
        return const RefreshAttemptResult.transientFailure();
      } catch (_) {
        return const RefreshAttemptResult.transientFailure();
      }
    },
  );

  dio.interceptors.add(InterceptorsWrapper(
    onRequest: (options, handler) async {
      options.cancelToken ??= tenantGuard.currentToken;
      options.extra['tenantEpoch'] ??= tenantGuard.tenantEpoch;
      if (options.cancelToken?.isCancelled == true) {
        final reason = options.cancelToken?.cancelError?.error ??
            TenantRequestGuard.companySwitchReason;
        return handler.reject(
          DioException(
            requestOptions: options,
            type: DioExceptionType.cancel,
            error: reason,
          ),
        );
      }

      if (!container.read(serverConfigProvider).isLoaded) {
        await container.read(serverConfigProvider.notifier).ensureLoaded();
      }
      if (options.cancelToken?.isCancelled == true) {
        final reason = options.cancelToken?.cancelError?.error ??
            TenantRequestGuard.companySwitchReason;
        return handler.reject(
          DioException(
            requestOptions: options,
            type: DioExceptionType.cancel,
            error: reason,
          ),
        );
      }

      final activeResolution = container.read(apiUrlResolutionProvider);
      if (activeResolution.requiresConfiguration) {
        return handler.reject(
          DioException(
            requestOptions: options,
            type: DioExceptionType.connectionError,
            message: 'Server URL is not configured. Open Server URL settings (gear icon) first.',
          ),
        );
      }
      if (activeResolution.baseUrl != null &&
          options.baseUrl != activeResolution.baseUrl!) {
        options.baseUrl = activeResolution.baseUrl!;
      }

      if (options.extra['skipAuthHeader'] != true) {
        final token = await secureStorage.getToken();
        if (options.cancelToken?.isCancelled == true) {
          final reason = options.cancelToken?.cancelError?.error ??
              TenantRequestGuard.companySwitchReason;
          return handler.reject(
            DioException(
              requestOptions: options,
              type: DioExceptionType.cancel,
              error: reason,
            ),
          );
        }
        if (token != null && token.isNotEmpty) {
          options.headers['Authorization'] = 'Bearer $token';
        }
      }
      return handler.next(options);
    },
    onResponse: (response, handler) {
      final reqEpoch = response.requestOptions.extra['tenantEpoch'];
      if (reqEpoch is int && reqEpoch != tenantGuard.tenantEpoch) {
        return handler.reject(
          DioException(
            requestOptions: response.requestOptions,
            type: DioExceptionType.cancel,
            error: TenantRequestGuard.companySwitchReason,
          ),
        );
      }
      return handler.next(response);
    },
  ));

  attachSilentAuthRefreshInterceptor(
    dio: dio,
    refreshCoordinator: refreshCoordinator,
    onPermanentUnauthorized: () {
      container.read(sessionExpiredSignalProvider.notifier).notifyExpired();
    },
  );

  dio.interceptors.add(
    LocalEngineRecoveryAndRetryInterceptor(
      dio,
      isLocalEngineUri: LocalEngineSupervisor.instance.isLocalEngineUri,
      recoverLocalEngine: LocalEngineSupervisor.instance.recoverIfNeeded,
    ),
  );

  return dio;
});

class LocalEngineRecoveryAndRetryInterceptor extends Interceptor {
  LocalEngineRecoveryAndRetryInterceptor(
    this._dio, {
    required this._isLocalEngineUri,
    required this._recoverLocalEngine,
  });

  final Dio _dio;
  final bool Function(Uri uri) _isLocalEngineUri;
  final Future<bool> Function() _recoverLocalEngine;
  static const int _maxRetries = 2;

  static bool _isTransientFailure(DioException err) {
    if (err.type == DioExceptionType.connectionTimeout ||
        err.type == DioExceptionType.receiveTimeout ||
        err.type == DioExceptionType.sendTimeout ||
        err.type == DioExceptionType.connectionError) {
      return true;
    }
    final status = err.response?.statusCode;
    return status == 502 || status == 503 || status == 504;
  }

  @override
  Future<void> onError(
    DioException err,
    ErrorInterceptorHandler handler,
  ) async {
    final options = err.requestOptions;
    final attempt = (options.extra['_retryCount'] as int?) ?? 0;

    if (options.extra['noRetry'] == true ||
        options.cancelToken?.isCancelled == true ||
        !_isTransientFailure(err)) {
      return handler.next(err);
    }

    final isIdempotentRead = options.method.toUpperCase() == 'GET' ||
        options.method.toUpperCase() == 'HEAD';
    final isLocalTarget = _isLocalEngineUri(options.uri);
    final isPreConnectFailure =
        err.type == DioExceptionType.connectionError ||
        err.type == DioExceptionType.connectionTimeout;

    if (isLocalTarget) {
      final canRecoverRetry =
          (isIdempotentRead && attempt < _maxRetries) ||
          (isPreConnectFailure && attempt < 1);
      if (!canRecoverRetry) {
        return handler.next(err);
      }

      final recovered = await _recoverLocalEngine();
      if (!recovered && !isIdempotentRead) {
        return handler.next(err);
      }
      if (!recovered && attempt >= _maxRetries) {
        return handler.next(err);
      }
      if (!recovered) {
        await Future<void>.delayed(Duration(seconds: attempt + 1));
      }
    } else {
      if (!isIdempotentRead || attempt >= _maxRetries) {
        return handler.next(err);
      }
      await Future<void>.delayed(Duration(seconds: attempt + 1));
    }

    if (options.cancelToken?.isCancelled == true) {
      return handler.next(err);
    }

    options.extra['_retryCount'] = attempt + 1;
    try {
      final response = await _dio.fetch<dynamic>(options);
      return handler.resolve(response);
    } on DioException catch (retryErr) {
      return handler.next(retryErr);
    }
  }
}
