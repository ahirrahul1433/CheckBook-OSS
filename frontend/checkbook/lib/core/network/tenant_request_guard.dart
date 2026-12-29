import 'package:dio/dio.dart';
import 'package:flutter_riverpod/flutter_riverpod.dart';
import 'api_error.dart';

/// Tracks a monotonic [tenantEpoch] and active [CancelToken] for all
/// company- and financial-year-scoped HTTP requests.
///
/// On every company or financial year switch, [rotate] cancels the previous
/// [CancelToken] and issues a fresh non-cancelled [CancelToken] alongside an
/// incremented [tenantEpoch] before any new tenant requests are dispatched.
class TenantRequestGuard {
  CancelToken _activeToken = CancelToken();
  int _tenantEpoch = 0;

  CancelToken get currentToken => _activeToken;
  int get tenantEpoch => _tenantEpoch;

  static const String companySwitchReason = 'Company switched';
  static const String financialYearSwitchReason = 'Financial year switched';

  /// Cancels all in-flight requests bound to the previous token and creates a
  /// fresh non-cancelled [CancelToken] with an incremented [tenantEpoch].
  int rotate({String reason = companySwitchReason}) {
    final previous = _activeToken;
    _tenantEpoch++;
    _activeToken = CancelToken();
    if (!previous.isCancelled) {
      previous.cancel(reason);
    }
    return _tenantEpoch;
  }

  /// Extracts the human-readable cancellation reason from a [CancelToken].
  static String? cancelReason(CancelToken token) {
    return token.cancelError?.error?.toString();
  }

  /// Returns true when [error] represents an intentional tenant or financial
  /// year switch cancellation that must not surface as a user-facing error.
  static bool isTenantSwitchCancel(Object error) {
    if (error is ApiException) {
      return error.kind == ApiErrorKind.cancelled;
    }
    if (error is DioException && error.type == DioExceptionType.cancel) {
      final inner = error.error;
      final unwrapped = inner is DioException ? inner.error : inner;
      final errStr = unwrapped?.toString() ?? '';
      final msgStr = error.message ?? '';
      return errStr == companySwitchReason ||
          errStr == financialYearSwitchReason ||
          msgStr.contains(companySwitchReason) ||
          msgStr.contains(financialYearSwitchReason) ||
          error.error == null;
    }
    return false;
  }
}

final tenantRequestGuardProvider = Provider<TenantRequestGuard>((ref) {
  return TenantRequestGuard();
});
