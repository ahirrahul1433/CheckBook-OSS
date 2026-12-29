import 'dart:convert';

import 'package:flutter_riverpod/flutter_riverpod.dart';

import '../../../core/auth/session_signal.dart';
import '../../../core/network/api_error.dart';
import '../../../core/network/dio_client.dart';
import '../../../core/network/tenant_request_guard.dart';
import '../../../core/storage/secure_storage.dart';
import '../../company/data/financial_year_repository.dart';
import '../../company/domain/financial_year_models.dart';
import '../../dashboard/presentation/workspace_tabs_controller.dart';
import '../data/auth_repository.dart';
import '../domain/auth_models.dart';
import 'tenant_provider_invalidation.dart';

enum AuthStatus {
  initial,
  unauthenticated,
  authenticatedNoContext,
  authenticated,
}

enum AuthErrorKind {
  none,
  invalidCredentials,
  network,
  timeout,
  server,
  sessionExpired,
  rateLimited,
  validation,
}

AuthErrorKind _mapApiErrorKind(ApiErrorKind kind) {
  return switch (kind) {
    ApiErrorKind.none || ApiErrorKind.cancelled => AuthErrorKind.none,
    ApiErrorKind.invalidCredentials => AuthErrorKind.invalidCredentials,
    ApiErrorKind.sessionExpired => AuthErrorKind.sessionExpired,
    ApiErrorKind.rateLimited => AuthErrorKind.rateLimited,
    ApiErrorKind.network => AuthErrorKind.network,
    ApiErrorKind.timeout => AuthErrorKind.timeout,
    ApiErrorKind.server => AuthErrorKind.server,
    ApiErrorKind.validation ||
    ApiErrorKind.forbidden ||
    ApiErrorKind.notFound ||
    ApiErrorKind.conflict => AuthErrorKind.validation,
    ApiErrorKind.unknown => AuthErrorKind.validation,
  };
}

class AuthState {
  final AuthStatus status;
  final LoginResponse? user;
  final String? loginError;
  final String? companySelectionError;
  final String? sessionError;
  final AuthErrorKind errorKind;
  final bool isSessionExpired;
  final List<AuthorizedCompany>? authorizedCompanies;
  final CompanyContextResponse? activeContext;
  final bool isSwitchingCompany;
  final String? switchingCompanyName;
  final bool isSwitchingFinancialYear;
  final String? switchingFinancialYearName;

  const AuthState({
    this.status = AuthStatus.initial,
    this.user,
    this.loginError,
    this.companySelectionError,
    this.sessionError,
    this.errorKind = AuthErrorKind.none,
    this.isSessionExpired = false,
    this.authorizedCompanies,
    this.activeContext,
    this.isSwitchingCompany = false,
    this.switchingCompanyName,
    this.isSwitchingFinancialYear = false,
    this.switchingFinancialYearName,
  });

  /// Scoped error accessor that never leaks login errors onto company selection
  /// or company selection errors onto login.
  String? get errorMessage => switch (status) {
    AuthStatus.unauthenticated => loginError ?? sessionError,
    AuthStatus.authenticatedNoContext => companySelectionError,
    AuthStatus.authenticated ||
    AuthStatus.initial => companySelectionError ?? sessionError,
  };

  AuthState copyWith({
    AuthStatus? status,
    LoginResponse? user,
    bool clearUser = false,
    String? loginError,
    bool clearLoginError = false,
    String? companySelectionError,
    bool clearCompanySelectionError = false,
    String? sessionError,
    bool clearSessionError = false,
    bool clearAllErrors = false,
    AuthErrorKind? errorKind,
    bool? isSessionExpired,
    List<AuthorizedCompany>? authorizedCompanies,
    bool clearAuthorizedCompanies = false,
    CompanyContextResponse? activeContext,
    bool clearActiveContext = false,
    bool? isSwitchingCompany,
    String? switchingCompanyName,
    bool clearSwitchingCompanyName = false,
    bool? isSwitchingFinancialYear,
    String? switchingFinancialYearName,
    bool clearSwitchingFinancialYearName = false,
  }) {
    final nextLoginError = (clearAllErrors || clearLoginError)
        ? null
        : (loginError ?? this.loginError);
    final nextCompanySelectionError =
        (clearAllErrors || clearCompanySelectionError)
        ? null
        : (companySelectionError ?? this.companySelectionError);
    final nextSessionError = (clearAllErrors || clearSessionError)
        ? null
        : (sessionError ?? this.sessionError);

    return AuthState(
      status: status ?? this.status,
      user: clearUser ? null : (user ?? this.user),
      loginError: nextLoginError,
      companySelectionError: nextCompanySelectionError,
      sessionError: nextSessionError,
      errorKind: clearAllErrors
          ? AuthErrorKind.none
          : (errorKind ?? this.errorKind),
      isSessionExpired: isSessionExpired ?? this.isSessionExpired,
      authorizedCompanies: clearAuthorizedCompanies
          ? null
          : (authorizedCompanies ?? this.authorizedCompanies),
      activeContext: clearActiveContext
          ? null
          : (activeContext ?? this.activeContext),
      isSwitchingCompany: isSwitchingCompany ?? this.isSwitchingCompany,
      switchingCompanyName: clearSwitchingCompanyName
          ? null
          : (switchingCompanyName ?? this.switchingCompanyName),
      isSwitchingFinancialYear:
          isSwitchingFinancialYear ?? this.isSwitchingFinancialYear,
      switchingFinancialYearName: clearSwitchingFinancialYearName
          ? null
          : (switchingFinancialYearName ?? this.switchingFinancialYearName),
    );
  }
}

final NotifierProvider<AuthNotifier, AuthState> authNotifierProvider =
    NotifierProvider<AuthNotifier, AuthState>(() {
      return AuthNotifier();
    });

class AuthNotifier extends Notifier<AuthState> {
  bool _isLoggingOut = false;

  @override
  AuthState build() {
    ref.listen<int>(sessionExpiredSignalProvider, (prev, next) {
      if (next > (prev ?? 0) &&
          state.status != AuthStatus.unauthenticated &&
          !_isLoggingOut) {
        logout(expired: true);
      }
    });
    _initializeSession();
    return const AuthState();
  }

  Future<void> _initializeSession() async {
    final storage = ref.read(secureStorageProvider);
    final storedToken = await storage.getToken();
    if (storedToken != null && storedToken.isNotEmpty) {
      var activeToken = storedToken;
      await ref.read(serverConfigProvider.notifier).ensureLoaded();
      if (_isJwtExpired(activeToken)) {
        final refreshToken = await storage.getRefreshToken();
        if (refreshToken != null && refreshToken.isNotEmpty) {
          try {
            final refreshed = await ref
                .read(authRepositoryProvider)
                .refreshToken(refreshToken);
            if (refreshed != null && refreshed.token.isNotEmpty) {
              await storage.saveTokens(
                token: refreshed.token,
                refreshToken: refreshed.refreshToken,
              );
              activeToken = refreshed.token;
            } else {
              await storage.clearTokens();
              state = const AuthState(
                status: AuthStatus.unauthenticated,
                isSessionExpired: false,
              );
              return;
            }
          } catch (e) {
            final apiErr = toApiException(e);
            final isTransient = apiErr.kind == ApiErrorKind.network ||
                apiErr.kind == ApiErrorKind.timeout ||
                apiErr.kind == ApiErrorKind.server;
            if (!isTransient) {
              await storage.clearTokens();
              state = const AuthState(
                status: AuthStatus.unauthenticated,
                isSessionExpired: false,
              );
              return;
            }
            // Transient offline/restart: keep tokens and let interceptor retry/refresh.
          }
        } else {
          await storage.clearTokens();
          state = const AuthState(
            status: AuthStatus.unauthenticated,
            isSessionExpired: false,
          );
          return;
        }
      }

      // Hydrate user identity & role from stored JWT so UI permissions survive reload.
      final hydratedUser = _decodeUserFromJwt(activeToken);
      state = state.copyWith(
        status: AuthStatus.authenticatedNoContext,
        user: hydratedUser,
        clearAllErrors: true,
        isSessionExpired: false,
      );
      await fetchAuthorizedCompanies();
    } else {
      state = state.copyWith(
        status: AuthStatus.unauthenticated,
        clearAllErrors: true,
      );
    }
  }

  bool _isJwtExpired(String token) {
    try {
      final parts = token.split('.');
      if (parts.length != 3) return false;
      final normalized = base64Url.normalize(parts[1]);
      final decoded = utf8.decode(base64Url.decode(normalized));
      final payload = jsonDecode(decoded);
      if (payload is! Map<String, dynamic>) return false;
      final exp = payload['exp'];
      if (exp is num) {
        final expMs = exp.toInt() * 1000;
        return DateTime.now().millisecondsSinceEpoch >= expMs;
      }
      return false;
    } catch (_) {
      return false;
    }
  }

  LoginResponse? _decodeUserFromJwt(String token) {
    try {
      final parts = token.split('.');
      if (parts.length != 3) return null;

      final normalized = base64Url.normalize(parts[1]);
      final decoded = utf8.decode(base64Url.decode(normalized));
      final payload = jsonDecode(decoded);
      if (payload is! Map<String, dynamic>) return null;

      String extractClaim(List<String> keys) {
        for (final key in keys) {
          final val = payload[key];
          if (val == null) continue;
          if (val is List && val.isNotEmpty) {
            final first = val.first?.toString().trim() ?? '';
            if (first.isNotEmpty) return first;
          } else {
            final str = val.toString().trim();
            if (str.isNotEmpty) return str;
          }
        }
        return '';
      }

      final role = extractClaim([
        'role',
        'http://schemas.microsoft.com/ws/2008/06/identity/claims/role',
      ]);
      final userName = extractClaim([
        'unique_name',
        'name',
        'http://schemas.xmlsoap.org/ws/2005/05/identity/claims/name',
        'sub',
      ]);
      final fullName = extractClaim([
        'fullName',
        'given_name',
        'name',
        'unique_name',
        'http://schemas.xmlsoap.org/ws/2005/05/identity/claims/name',
        'sub',
      ]);
      final userIdStr = extractClaim([
        'nameid',
        'http://schemas.xmlsoap.org/ws/2005/05/identity/claims/nameidentifier',
        'sub',
      ]);
      final companyIdStr = extractClaim(['CompanyId', 'companyId']);

      return LoginResponse(
        message: '',
        token: token,
        userId: int.tryParse(userIdStr) ?? 0,
        companyId: int.tryParse(companyIdStr) ?? 0,
        fullName: fullName.isNotEmpty ? fullName : userName,
        userName: userName,
        role: role,
      );
    } catch (_) {
      return null;
    }
  }

  void clearLoginError() {
    if (state.loginError != null || state.sessionError != null) {
      state = state.copyWith(
        clearLoginError: true,
        clearSessionError: true,
        errorKind: AuthErrorKind.none,
        isSessionExpired: false,
      );
    }
  }

  void clearCompanySelectionError() {
    if (state.companySelectionError != null) {
      state = state.copyWith(
        clearCompanySelectionError: true,
        errorKind: AuthErrorKind.none,
      );
    }
  }

  Future<bool> login(String userName, String password) async {
    final repository = ref.read(authRepositoryProvider);
    final storage = ref.read(secureStorageProvider);

    try {
      state = state.copyWith(clearAllErrors: true, isSessionExpired: false);
      final response = await repository.login(
        LoginRequest(userName: userName, password: password),
      );

      await storage.saveTokens(
        token: response.token,
        refreshToken: response.refreshToken,
      );
      state = state.copyWith(
        status: AuthStatus.authenticatedNoContext,
        user: response,
        clearAllErrors: true,
        clearActiveContext: true,
        clearAuthorizedCompanies: true,
        isSessionExpired: false,
      );
      await fetchAuthorizedCompanies();
      return true;
    } catch (e) {
      final apiErr = toApiException(
        e,
        isLoginRequest: true,
        fallback: 'Invalid username or password.',
      );
      final mappedKind = _mapApiErrorKind(apiErr.kind);
      state = state.copyWith(
        status: AuthStatus.unauthenticated,
        loginError: apiErr.message,
        clearCompanySelectionError: true,
        clearSessionError: true,
        errorKind: mappedKind == AuthErrorKind.none
            ? AuthErrorKind.invalidCredentials
            : mappedKind,
        clearUser: true,
        clearActiveContext: true,
        clearAuthorizedCompanies: true,
      );
      return false;
    }
  }

  Future<void> fetchAuthorizedCompanies() async {
    final repository = ref.read(authRepositoryProvider);
    try {
      state = state.copyWith(clearCompanySelectionError: true);
      final companies = await repository.getAuthorizedCompanies();
      state = state.copyWith(
        authorizedCompanies: companies,
        clearCompanySelectionError: companies.isNotEmpty,
        companySelectionError: companies.isEmpty
            ? 'No authorized companies found for this user.'
            : null,
        errorKind: companies.isEmpty
            ? AuthErrorKind.validation
            : AuthErrorKind.none,
      );
    } catch (e) {
      final apiErr = toApiException(e, fallback: 'Failed to load companies.');
      state = state.copyWith(
        companySelectionError: apiErr.message,
        clearLoginError: true,
        errorKind: _mapApiErrorKind(apiErr.kind),
      );
    }
  }

  Future<void> switchCompany() async {
    ref
        .read(tenantRequestGuardProvider)
        .rotate(reason: TenantRequestGuard.companySwitchReason);
    _invalidateAllCompanyScopedProviders();
    state = state.copyWith(
      status: AuthStatus.authenticatedNoContext,
      clearActiveContext: true,
      clearAllErrors: true,
      isSwitchingCompany: false,
      clearSwitchingCompanyName: true,
      isSwitchingFinancialYear: false,
      clearSwitchingFinancialYearName: true,
    );
    await fetchAuthorizedCompanies();
  }

  Future<bool> switchToCompany(AuthorizedCompany target) {
    return selectCompany(target.id, companyName: target.companyName);
  }

  /// Refreshes authorized companies and performs a zero-glitch reload of the
  /// active company after an in-place OverwriteExisting restore.
  Future<void> reloadActiveCompanyAfterRestore({String? companyName}) async {
    final activeId = state.activeContext?.company.id;
    await fetchAuthorizedCompanies();
    if (activeId == null) return;
    await selectCompany(
      activeId,
      companyName: companyName ?? state.activeContext?.company.companyName,
    );
  }

  void _invalidateAllCompanyScopedProviders() {
    ref.read(workspaceTabsProvider.notifier).resetAll();
    invalidateCompanyScopedProvidersWith(ref.invalidate);
  }

  void _invalidateFinancialYearProviders() {
    invalidateFyDependentProvidersWith(ref.invalidate);
  }

  void updateActiveFinancialYear(FinancialYearDto fy) {
    final current = state.activeContext;
    if (current == null) return;
    final updatedFyMap = <String, dynamic>{
      ...current.financialYear,
      'id': fy.id,
      if (fy.companyId != null) 'companyId': fy.companyId,
      'yearName': fy.yearName,
      'startDate': fy.startDate.toIso8601String(),
      'endDate': fy.endDate.toIso8601String(),
      'isCurrent': fy.isCurrent,
      'isClosed': fy.isClosed,
      'lastLockedDate': fy.lastLockedDate?.toIso8601String(),
    };
    state = state.copyWith(
      activeContext: CompanyContextResponse(
        company: current.company,
        financialYear: updatedFyMap,
        accessMode: current.accessMode,
        token: current.token,
      ),
    );
  }

  void updateActiveCompanyRegistrationType(int registrationType) {
    final current = state.activeContext;
    if (current == null) return;
    state = state.copyWith(
      activeContext: CompanyContextResponse(
        company: AuthorizedCompany(
          id: current.company.id,
          companyName: current.company.companyName,
          registrationType: registrationType,
        ),
        financialYear: current.financialYear,
        accessMode: current.accessMode,
        token: current.token,
      ),
    );
  }

  Future<bool> switchFinancialYear(int fyId, {String? yearName}) async {
    if (state.isSwitchingCompany || state.isSwitchingFinancialYear) {
      return false;
    }
    final priorState = state;
    final currentFyId = (state.activeContext?.financialYear['id'] as num?)
        ?.toInt();
    if (currentFyId == fyId) {
      return true;
    }

    final targetLabel = (yearName != null && yearName.trim().isNotEmpty)
        ? yearName.trim()
        : 'Financial Year #$fyId';

    state = state.copyWith(
      isSwitchingFinancialYear: true,
      switchingFinancialYearName: targetLabel,
      clearCompanySelectionError: true,
    );

    ref
        .read(tenantRequestGuardProvider)
        .rotate(reason: TenantRequestGuard.financialYearSwitchReason);

    var switched = false;
    try {
      final activated = await ref
          .read(financialYearRepositoryProvider)
          .activateFinancialYear(fyId);
      updateActiveFinancialYear(activated);
      _invalidateFinancialYearProviders();
      state = state.copyWith(
        isSwitchingFinancialYear: false,
        clearSwitchingFinancialYearName: true,
        clearCompanySelectionError: true,
      );
      switched = true;
      return true;
    } catch (e) {
      if (TenantRequestGuard.isTenantSwitchCancel(e)) {
        state = priorState.copyWith(
          isSwitchingFinancialYear: false,
          clearSwitchingFinancialYearName: true,
        );
        return false;
      }
      final apiErr = toApiException(
        e,
        fallback: 'Failed to switch Financial Year.',
      );
      state = priorState.copyWith(
        isSwitchingFinancialYear: false,
        clearSwitchingFinancialYearName: true,
        companySelectionError: apiErr.message,
        clearLoginError: true,
        errorKind: _mapApiErrorKind(apiErr.kind),
      );
      return false;
    } finally {
      if (!switched && state.isSwitchingFinancialYear) {
        state = state.copyWith(
          isSwitchingFinancialYear: false,
          clearSwitchingFinancialYearName: true,
        );
      }
    }
  }

  Future<bool> selectCompany(int companyId, {String? companyName}) async {
    if (state.isSwitchingCompany) {
      return false;
    }
    final priorState = state;
    final resolvedTargetName =
        (companyName != null && companyName.trim().isNotEmpty)
        ? companyName.trim()
        : (state.authorizedCompanies
                  ?.where((c) => c.id == companyId)
                  .firstOrNull
                  ?.companyName ??
              'Company #$companyId');

    // Synchronously enter switching state so active workspace widgets unmount
    // immediately before any company state changes or HTTP requests fire.
    state = state.copyWith(
      isSwitchingCompany: true,
      switchingCompanyName: resolvedTargetName,
      clearCompanySelectionError: true,
    );

    // Cancel any in-flight Company A requests and rotate to a fresh CancelToken
    // and tenantEpoch before firing Company B requests.
    ref
        .read(tenantRequestGuardProvider)
        .rotate(reason: TenantRequestGuard.companySwitchReason);

    final repository = ref.read(authRepositoryProvider);
    var switched = false;
    try {
      var context = await repository.getCompanyContext(companyId);
      if (context.token != null && context.token!.isNotEmpty) {
        await ref.read(secureStorageProvider).saveTokens(
              token: context.token!,
              refreshToken: context.refreshToken,
            );
      }

      if ((context.financialYear['id'] as num?) == null) {
        try {
          final years = await ref
              .read(financialYearRepositoryProvider)
              .getFinancialYears();
          final activeFy =
              years.where((f) => f.isCurrent).firstOrNull ??
              (years.isNotEmpty ? years.first : null);
          if (activeFy != null) {
            context = CompanyContextResponse(
              company: context.company,
              financialYear: {
                'id': activeFy.id,
                if (activeFy.companyId != null) 'companyId': activeFy.companyId,
                'yearName': activeFy.yearName,
                'startDate': activeFy.startDate.toIso8601String(),
                'endDate': activeFy.endDate.toIso8601String(),
                'isCurrent': activeFy.isCurrent,
                'isClosed': activeFy.isClosed,
                'lastLockedDate': activeFy.lastLockedDate?.toIso8601String(),
              },
              accessMode: context.accessMode,
              token: context.token,
            );
          }
        } catch (e) {
          if (TenantRequestGuard.isTenantSwitchCancel(e)) rethrow;
        }
      }

      _invalidateAllCompanyScopedProviders();
      state = state.copyWith(
        status: AuthStatus.authenticated,
        activeContext: context,
        clearAllErrors: true,
        isSwitchingCompany: false,
        clearSwitchingCompanyName: true,
        isSwitchingFinancialYear: false,
        clearSwitchingFinancialYearName: true,
      );
      switched = true;
      return true;
    } catch (e) {
      if (TenantRequestGuard.isTenantSwitchCancel(e)) {
        state = priorState.copyWith(
          isSwitchingCompany: false,
          clearSwitchingCompanyName: true,
        );
        return false;
      }
      final apiErr = toApiException(e, fallback: 'Failed to select company.');
      state = priorState.copyWith(
        companySelectionError: apiErr.message,
        clearLoginError: true,
        errorKind: _mapApiErrorKind(apiErr.kind),
        isSwitchingCompany: false,
        clearSwitchingCompanyName: true,
      );
      return false;
    } finally {
      if (!switched && state.isSwitchingCompany) {
        state = state.copyWith(
          isSwitchingCompany: false,
          clearSwitchingCompanyName: true,
        );
      }
    }
  }

  Future<void> logout({bool expired = false}) async {
    if (_isLoggingOut) return;
    _isLoggingOut = true;
    try {
      ref
          .read(tenantRequestGuardProvider)
          .rotate(reason: TenantRequestGuard.companySwitchReason);
      if (!expired) {
        await ref.read(authRepositoryProvider).logout();
      }
      final storage = ref.read(secureStorageProvider);
      await storage.clearTokens();
      _invalidateAllCompanyScopedProviders();
      state = const AuthState(
        status: AuthStatus.unauthenticated,
        isSessionExpired: false,
        sessionError: null,
        errorKind: AuthErrorKind.none,
      );
    } finally {
      _isLoggingOut = false;
    }
  }
}
