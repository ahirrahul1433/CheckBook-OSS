import 'package:dio/dio.dart';
import 'package:flutter_riverpod/flutter_riverpod.dart';
import '../../../core/network/api_error.dart';
import '../../../core/network/dio_client.dart';
import '../../../core/utils/api_date.dart';
import '../domain/compliance_models.dart';

final complianceRepositoryProvider = Provider<ComplianceRepository>((ref) {
  return ComplianceRepository(ref.watch(dioProvider));
});

class ComplianceRepository {
  ComplianceRepository(this._dio);

  final Dio _dio;

  Future<T> _guard<T>(Future<T> Function() action) async {
    try {
      return await action();
    } on DioException catch (e) {
      throw toApiException(e);
    }
  }

  Future<TaxCalendarResponseDto> getTaxCalendar(
    int companyId, {
    DateTime? asOfDate,
  }) {
    return _guard(() async {
      final response = await _dio.get(
        'companies/$companyId/compliance/calendar',
        queryParameters: {
          if (asOfDate != null) 'asOfDate': formatApiDate(asOfDate),
        },
      );
      return TaxCalendarResponseDto.fromJson(
          response.data as Map<String, dynamic>);
    });
  }

  Future<GstWizardResponseDto> getGstWizard(
    int companyId, {
    required int year,
    required int month,
  }) {
    return _guard(() async {
      final response = await _dio.get(
        'companies/$companyId/compliance/gst-wizard',
        queryParameters: {'year': year, 'month': month},
      );
      return GstWizardResponseDto.fromJson(
          response.data as Map<String, dynamic>);
    });
  }

  Future<NoticeShieldResponseDto> getNoticeShield(
    int companyId, {
    DateTime? fromDate,
    DateTime? toDate,
  }) {
    return _guard(() async {
      final response = await _dio.get(
        'companies/$companyId/compliance/notice-shield',
        queryParameters: {
          if (fromDate != null) 'fromDate': formatApiDate(fromDate),
          if (toDate != null) 'toDate': formatApiDate(toDate),
        },
      );
      return NoticeShieldResponseDto.fromJson(
          response.data as Map<String, dynamic>);
    });
  }

  Future<List<FixedAssetDto>> getFixedAssets(int companyId) {
    return _guard(() async {
      final response =
          await _dio.get('companies/$companyId/compliance/fixed-assets');
      return (response.data as List<dynamic>)
          .map((e) => FixedAssetDto.fromJson(e as Map<String, dynamic>))
          .toList();
    });
  }

  Future<FixedAssetDto> createFixedAsset(
      int companyId, FixedAssetCreateDto dto) {
    return _guard(() async {
      final response = await _dio.post(
        'companies/$companyId/compliance/fixed-assets',
        data: dto.toJson(),
      );
      return FixedAssetDto.fromJson(response.data as Map<String, dynamic>);
    });
  }

  Future<void> deleteFixedAsset(int companyId, int assetId) {
    return _guard(() async {
      await _dio.delete('companies/$companyId/compliance/fixed-assets/$assetId');
    });
  }

  Future<DepreciationPostingResultDto> postDepreciation(
    int companyId, {
    int? financialYearId,
  }) {
    return _guard(() async {
      final response = await _dio.post(
        'companies/$companyId/compliance/fixed-assets/post-depreciation',
        queryParameters: {
          'financialYearId': ?financialYearId,
        },
      );
      return DepreciationPostingResultDto.fromJson(
          response.data as Map<String, dynamic>);
    });
  }

  Future<IncomeTaxOptimizerResponseDto> getIncomeTaxOptimizer(
    int companyId, {
    int? financialYearId,
    double deductions80C = 0,
    double deductions80D = 0,
  }) {
    return _guard(() async {
      final response = await _dio.get(
        'companies/$companyId/compliance/income-tax-optimizer',
        queryParameters: {
          'financialYearId': ?financialYearId,
          'deductions80C': deductions80C,
          'deductions80D': deductions80D,
        },
      );
      return IncomeTaxOptimizerResponseDto.fromJson(
          response.data as Map<String, dynamic>);
    });
  }
}
