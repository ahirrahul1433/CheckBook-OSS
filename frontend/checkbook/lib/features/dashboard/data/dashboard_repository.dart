import 'package:dio/dio.dart';
import 'package:flutter_riverpod/flutter_riverpod.dart';
import '../../../core/network/api_error.dart';
import '../../../core/network/dio_client.dart';
import '../../../core/utils/api_date.dart';
import '../domain/dashboard_models.dart';

final dashboardRepositoryProvider = Provider<DashboardRepository>((ref) {
  return DashboardRepository(ref.watch(dioProvider));
});

class DashboardRepository {
  final Dio _dio;

  DashboardRepository(this._dio);

  Future<T> _guard<T>(Future<T> Function() action) async {
    try {
      return await action();
    } on DioException catch (e) {
      throw toApiException(e);
    }
  }

  Future<DashboardInitDto> getDashboardInit({String? businessDate}) async {
    return _guard(() async {
      final queryParameters = <String, dynamic>{};
      if (businessDate != null) {
        queryParameters['businessDate'] = businessDate;
      }

      final response = await _dio.get(
        'dashboard/init',
        queryParameters: queryParameters,
      );

      return DashboardInitDto.fromJson(response.data as Map<String, dynamic>);
    });
  }

  Future<List<DashboardTrendPointDto>> getDashboardTrend({
    String? businessDate,
    String? period,
  }) async {
    return _guard(() async {
      final queryParameters = <String, dynamic>{};
      if (businessDate != null) {
        queryParameters['businessDate'] = businessDate;
      }
      if (period != null) {
        queryParameters['period'] = period;
      }

      final response = await _dio.get(
        'dashboard/trend',
        queryParameters: queryParameters,
      );

      return (response.data as List<dynamic>)
          .map((e) => DashboardTrendPointDto.fromJson(e as Map<String, dynamic>))
          .toList();
    });
  }

  Future<DashboardWidgetsDto> getDashboardWidgets({String? businessDate}) async {
    return _guard(() async {
      final queryParameters = <String, dynamic>{};
      if (businessDate != null) {
        queryParameters['businessDate'] = businessDate;
      }

      final response = await _dio.get(
        'dashboard/widgets',
        queryParameters: queryParameters,
      );

      return DashboardWidgetsDto.fromJson(response.data as Map<String, dynamic>);
    });
  }

  Future<AccountingHealthReportDto> getHealthCheck(
    int companyId, {
    DateTime? asOfDate,
  }) async {
    return _guard(() async {
      final response = await _dio.get(
        'companies/$companyId/health-check',
        queryParameters: {
          if (asOfDate != null)
            'asOfDate': formatApiDateUtcMidnight(asOfDate),
        },
      );
      return AccountingHealthReportDto.fromJson(
          response.data as Map<String, dynamic>);
    });
  }
}
