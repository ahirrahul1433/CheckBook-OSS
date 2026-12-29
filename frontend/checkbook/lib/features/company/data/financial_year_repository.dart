import 'dart:convert';
import 'package:dio/dio.dart';
import 'package:flutter_riverpod/flutter_riverpod.dart';
import '../../../core/network/api_error.dart';
import '../../../core/network/dio_client.dart';
import '../../auth/presentation/tenant_provider_invalidation.dart';
import '../domain/financial_year_models.dart';

final financialYearRepositoryProvider =
    Provider<FinancialYearRepository>((ref) {
  return FinancialYearRepository(ref.watch(dioProvider));
});

final financialYearsProvider =
    FutureProvider<List<FinancialYearDto>>((ref) async {
  return ref.watch(financialYearRepositoryProvider).getFinancialYears();
});

class FinancialYearRepository {
  FinancialYearRepository(this._dio);
  final Dio _dio;

  Future<T> _guard<T>(Future<T> Function() fn) async {
    try {
      return await fn();
    } on DioException catch (e) {
      throw toApiException(e);
    }
  }

  Future<List<FinancialYearDto>> getFinancialYears() {
    return _guard(() async {
      final response = await _dio.get('FinancialYear');
      final list = response.data as List<dynamic>;
      return list
          .map((e) => FinancialYearDto.fromJson(e as Map<String, dynamic>))
          .toList()
        ..sort((a, b) => b.startDate.compareTo(a.startDate));
    });
  }

  Future<FinancialYearDto> createFinancialYear(
      FinancialYearCreateUpdateDto dto) {
    return _guard(() async {
      final response = await _dio.post('FinancialYear', data: dto.toJson());
      return FinancialYearDto.fromJson(response.data as Map<String, dynamic>);
    });
  }

  Future<void> updateFinancialYear(int id, FinancialYearCreateUpdateDto dto) {
    return _guard(() async {
      await _dio.put('FinancialYear/$id', data: dto.toJson());
    });
  }

  Future<FinancialYearDto> activateFinancialYear(int id) {
    return _guard(() async {
      final response = await _dio.post('FinancialYear/$id/activate');
      return FinancialYearDto.fromJson(response.data as Map<String, dynamic>);
    });
  }

  Future<void> lockPeriod(int id, DateTime lockDate) {
    return _guard(() async {
      final iso = DateTime.utc(lockDate.year, lockDate.month, lockDate.day)
          .toIso8601String();
      await _dio.post(
        'FinancialYear/$id/lock-period',
        data: jsonEncode(iso),
        options: Options(contentType: Headers.jsonContentType),
      );
    });
  }

  Future<void> closeFinancialYear(int id, {int? targetNextFinancialYearId}) {
    return _guard(() async {
      await _dio.post(
        'FinancialYear/$id/close',
        queryParameters: {
          'targetNextFinancialYearId': ?targetNextFinancialYearId,
        },
      );
    });
  }
}

void invalidateFyDependentProviders(WidgetRef ref) {
  invalidateFyDependentProvidersWith(ref.invalidate);
}
