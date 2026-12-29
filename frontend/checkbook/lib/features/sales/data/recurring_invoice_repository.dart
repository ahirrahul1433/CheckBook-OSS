import 'package:dio/dio.dart';
import 'package:flutter_riverpod/flutter_riverpod.dart';
import '../../../core/network/api_error.dart';
import '../../../core/network/dio_client.dart';
import '../domain/recurring_invoice_models.dart';

final recurringInvoiceRepositoryProvider =
    Provider<RecurringInvoiceRepository>((ref) {
  return RecurringInvoiceRepository(ref.watch(dioProvider));
});

class RecurringInvoiceRepository {
  RecurringInvoiceRepository(this._dio);

  final Dio _dio;

  Future<T> _guard<T>(Future<T> Function() action) async {
    try {
      return await action();
    } on DioException catch (e) {
      throw toApiException(e);
    }
  }

  Future<List<RecurringInvoiceDto>> getAll() {
    return _guard(() async {
      final response = await _dio.get('recurring-invoices');
      return (response.data as List<dynamic>)
          .map((e) => RecurringInvoiceDto.fromJson(e as Map<String, dynamic>))
          .toList();
    });
  }

  Future<RecurringInvoiceDto> create(RecurringInvoiceCreateDto dto) {
    return _guard(() async {
      final response =
          await _dio.post('recurring-invoices', data: dto.toJson());
      return RecurringInvoiceDto.fromJson(
          response.data as Map<String, dynamic>);
    });
  }

  Future<void> deleteTemplate(int id) {
    return _guard(() async {
      await _dio.delete('recurring-invoices/$id');
    });
  }

  Future<RecurringRunNowResponseDto> runNow(int id) {
    return _guard(() async {
      final response = await _dio.post('recurring-invoices/$id/run-now');
      return RecurringRunNowResponseDto.fromJson(
          response.data as Map<String, dynamic>);
    });
  }
}
