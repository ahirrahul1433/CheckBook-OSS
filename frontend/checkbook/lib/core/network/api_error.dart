import 'package:dio/dio.dart';

/// Semantic classification of API errors for accurate UI isolation and handling.
enum ApiErrorKind {
  none,
  invalidCredentials,
  sessionExpired,
  rateLimited,
  network,
  timeout,
  server,
  validation,
  forbidden,
  notFound,
  conflict,
  cancelled,
  unknown,
}

/// User-friendly exception wrapping API error responses.
class ApiException implements Exception {
  const ApiException(
    this.message, {
    this.kind = ApiErrorKind.unknown,
    this.statusCode,
  });

  final String message;
  final ApiErrorKind kind;
  final int? statusCode;

  @override
  String toString() => message;
}

String? _extractMessage(dynamic data) {
  if (data is Map) {
    for (final key in const ['message', 'error', 'detail']) {
      final val = data[key];
      if (val is String && val.trim().isNotEmpty) {
        return val.trim();
      }
    }
    // Handle ASP.NET ValidationProblemDetails { errors: { field: [msg] } }
    // before falling back to generic `title` (e.g. "One or more validation errors occurred.").
    final errors = data['errors'];
    if (errors is Map && errors.isNotEmpty) {
      final firstVal = errors.values.first;
      if (firstVal is List && firstVal.isNotEmpty) {
        final msg = firstVal.first.toString().trim();
        if (msg.isNotEmpty) return msg;
      } else if (firstVal is String && firstVal.trim().isNotEmpty) {
        return firstVal.trim();
      }
    }
    final title = data['title'];
    if (title is String && title.trim().isNotEmpty) {
      return title.trim();
    }
  } else if (data is String && data.trim().isNotEmpty) {
    return data.trim();
  }
  return null;
}

/// Extracts a clean, user-friendly error message and [ApiErrorKind] from a
/// [DioException] or generic error object.
ApiException toApiException(
  Object error, {
  String fallback = 'Request failed',
  bool isLoginRequest = false,
}) {
  if (error is ApiException) return error;
  if (error is DioException) {
    if (error.type == DioExceptionType.cancel) {
      final inner = error.error;
      final unwrapped = inner is DioException ? inner.error : inner;
      final reason = unwrapped?.toString().trim();
      return ApiException(
        (reason != null && reason.isNotEmpty) ? reason : 'Request cancelled.',
        kind: ApiErrorKind.cancelled,
      );
    }
    if (error.type == DioExceptionType.connectionTimeout ||
        error.type == DioExceptionType.receiveTimeout ||
        error.type == DioExceptionType.sendTimeout) {
      return ApiException(
        'Request timed out. Please try again.',
        kind: ApiErrorKind.timeout,
        statusCode: error.response?.statusCode,
      );
    }
    if (error.type == DioExceptionType.connectionError) {
      return const ApiException(
        'Unable to reach the server. Check your connection.',
        kind: ApiErrorKind.network,
      );
    }

    final status = error.response?.statusCode;
    final extracted = _extractMessage(error.response?.data);

    if (status == 401) {
      if (isLoginRequest) {
        return ApiException(
          extracted ?? 'Invalid username or password.',
          kind: ApiErrorKind.invalidCredentials,
          statusCode: status,
        );
      }
      return ApiException(
        'Session expired. Please login again.',
        kind: ApiErrorKind.sessionExpired,
        statusCode: status,
      );
    }

    if (status == 429) {
      return ApiException(
        extracted ?? 'Too many attempts. Please wait a moment and try again.',
        kind: ApiErrorKind.rateLimited,
        statusCode: status,
      );
    }

    if (status == 403) {
      return ApiException(
        extracted ?? 'You do not have permission to perform this action.',
        kind: ApiErrorKind.forbidden,
        statusCode: status,
      );
    }

    if (status == 404) {
      return ApiException(
        extracted ?? 'Requested resource was not found.',
        kind: ApiErrorKind.notFound,
        statusCode: status,
      );
    }

    if (status == 409) {
      return ApiException(
        extracted ??
            'Record was modified or conflicts with an active operation. Please reload and try again.',
        kind: ApiErrorKind.conflict,
        statusCode: status,
      );
    }

    if (status == 400 || status == 422) {
      return ApiException(
        extracted ?? (isLoginRequest ? 'Invalid username or password.' : fallback),
        kind: isLoginRequest ? ApiErrorKind.invalidCredentials : ApiErrorKind.validation,
        statusCode: status,
      );
    }

    if (status != null && status >= 500) {
      return ApiException(
        'Server error occurred. Please try again shortly.',
        kind: ApiErrorKind.server,
        statusCode: status,
      );
    }

    if (extracted != null) {
      return ApiException(extracted, kind: ApiErrorKind.unknown, statusCode: status);
    }

    if (error.type == DioExceptionType.unknown) {
      return const ApiException(
        'Unable to reach the server. Check your connection.',
        kind: ApiErrorKind.network,
      );
    }

    if (status != null) {
      return ApiException('$fallback (HTTP $status)', kind: ApiErrorKind.unknown, statusCode: status);
    }
    return ApiException(error.message ?? fallback, kind: ApiErrorKind.unknown);
  }
  final raw = error.toString().replaceFirst(RegExp(r'^Exception:\s*'), '').trim();
  return ApiException(raw.isEmpty ? fallback : raw, kind: ApiErrorKind.unknown);
}
