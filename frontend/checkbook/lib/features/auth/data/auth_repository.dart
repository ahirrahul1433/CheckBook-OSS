import 'package:dio/dio.dart';
import 'package:flutter_riverpod/flutter_riverpod.dart';
import '../../../core/network/api_error.dart';
import '../../../core/network/dio_client.dart';
import '../domain/auth_models.dart';

final Provider<AuthRepository> authRepositoryProvider = Provider<AuthRepository>((ref) {
  final dio = ref.watch(dioProvider);
  return AuthRepository(dio);
});

class AuthRepository {
  final Dio _dio;

  AuthRepository(this._dio);

  Future<LoginResponse> login(LoginRequest request) async {
    try {
      final response = await _dio.post('User/login', data: request.toJson());
      return LoginResponse.fromJson(response.data);
    } on DioException catch (e) {
      // Classify accurately without ever logging passwords, tokens, or auth response bodies.
      throw toApiException(
        e,
        isLoginRequest: true,
        fallback: 'Invalid username or password.',
      );
    } catch (_) {
      throw const ApiException(
        'An unexpected error occurred during login.',
        kind: ApiErrorKind.unknown,
      );
    }
  }

  Future<List<AuthorizedCompany>> getAuthorizedCompanies() async {
    try {
      final response = await _dio.get('User/authorized-companies');
      return (response.data as List).map((e) => AuthorizedCompany.fromJson(e)).toList();
    } on DioException catch (e) {
      throw toApiException(e, fallback: 'Failed to load authorized companies.');
    }
  }

  Future<CompanyContextResponse> getCompanyContext(int companyId) async {
    try {
      final response = await _dio.post('User/context', data: CompanyContextRequest(companyId: companyId).toJson());
      return CompanyContextResponse.fromJson(response.data);
    } on DioException catch (e) {
      throw toApiException(e, fallback: 'Failed to load company context.');
    }
  }

  Future<RefreshTokenResponse?> refreshToken(
    String refreshToken, {
    int? companyId,
  }) async {
    try {
      final response = await _dio.post(
        'User/refresh',
        data: RefreshTokenRequest(
          refreshToken: refreshToken,
          companyId: companyId,
        ).toJson(),
        options: Options(
          extra: const {
            'skipAuthHeader': true,
            'skipAuthRefresh': true,
            'noRetry': true,
          },
        ),
      );
      if (response.data is Map<String, dynamic>) {
        return RefreshTokenResponse.fromJson(
          response.data as Map<String, dynamic>,
        );
      }
      if (response.data is Map) {
        return RefreshTokenResponse.fromJson(
          Map<String, dynamic>.from(response.data as Map),
        );
      }
      return null;
    } on DioException catch (e) {
      throw toApiException(e, fallback: 'Failed to refresh session.');
    }
  }

  Future<void> logout() async {
    try {
      await _dio.post(
        'User/logout',
        options: Options(
          sendTimeout: const Duration(seconds: 5),
          receiveTimeout: const Duration(seconds: 5),
          extra: const {'noRetry': true},
        ),
      );
    } catch (_) {
      // Best-effort server logout; local token cleanup always proceeds.
    }
  }
}
