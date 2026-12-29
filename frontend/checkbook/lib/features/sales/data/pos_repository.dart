import 'package:dio/dio.dart';
import 'package:flutter_riverpod/flutter_riverpod.dart';
import '../../../core/network/api_error.dart';
import '../../../core/network/dio_client.dart';
import '../domain/pos_models.dart';

final posRepositoryProvider = Provider<PosRepository>((ref) {
  return PosRepository(ref.watch(dioProvider));
});

class PosRepository {
  PosRepository(this._dio);

  final Dio _dio;

  Future<T> _guard<T>(Future<T> Function() action) async {
    try {
      return await action();
    } on DioException catch (e) {
      throw toApiException(e);
    }
  }

  Future<PosShiftDto?> getActiveShift() {
    return _guard(() async {
      final response = await _dio.get('pos/shift/active');
      if (response.data == null || response.data == '') return null;
      return PosShiftDto.fromJson(response.data as Map<String, dynamic>);
    });
  }

  Future<PosShiftDto> openShift({
    required double openingCash,
    String notes = '',
  }) {
    return _guard(() async {
      final response = await _dio.post(
        'pos/shift/open',
        data: {
          'openingCash': openingCash,
          'notes': notes,
        },
      );
      return PosShiftDto.fromJson(response.data as Map<String, dynamic>);
    });
  }

  Future<PosCheckoutResponseDto> checkout(PosCheckoutRequestDto dto) {
    return _guard(() async {
      final response = await _dio.post('pos/checkout', data: dto.toJson());
      return PosCheckoutResponseDto.fromJson(
          response.data as Map<String, dynamic>);
    });
  }

  Future<PosShiftDto> closeShift({
    required double actualCash,
    String notes = '',
  }) {
    return _guard(() async {
      final response = await _dio.post(
        'pos/shift/close',
        data: {
          'actualCash': actualCash,
          'notes': notes,
        },
      );
      return PosShiftDto.fromJson(response.data as Map<String, dynamic>);
    });
  }
}
