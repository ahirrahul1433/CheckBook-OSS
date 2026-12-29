import 'package:checkbook/core/utils/api_date.dart';
import 'package:dio/dio.dart';
import 'package:flutter_riverpod/flutter_riverpod.dart';
import '../../../core/network/api_error.dart';
import '../../../core/network/dio_client.dart';
import '../domain/order_models.dart';

final orderRepositoryProvider = Provider<OrderRepository>((ref) {
  return OrderRepository(ref.watch(dioProvider));
});

class OrderRepository {
  OrderRepository(this._dio);

  final Dio _dio;

  Future<T> _guard<T>(Future<T> Function() action) async {
    try {
      return await action();
    } on DioException catch (e) {
      throw toApiException(e);
    }
  }

  Future<List<TradeOrderDto>> getOrders({
    String? orderType,
    String? status,
    bool includeCancelled = false,
  }) {
    return _guard(() async {
      final response = await _dio.get(
        'orders',
        queryParameters: {
          if (orderType != null && orderType.isNotEmpty) 'orderType': orderType,
          if (status != null && status.isNotEmpty) 'status': status,
          'includeCancelled': includeCancelled,
        },
      );
      return (response.data as List<dynamic>)
          .map((e) => TradeOrderDto.fromJson(e as Map<String, dynamic>))
          .toList();
    });
  }

  Future<TradeOrderDto> createOrder(TradeOrderCreateUpdateDto dto) {
    return _guard(() async {
      final response = await _dio.post('orders', data: dto.toJson());
      return TradeOrderDto.fromJson(response.data as Map<String, dynamic>);
    });
  }

  Future<TradeOrderDto> updateOrder(int id, TradeOrderCreateUpdateDto dto) {
    return _guard(() async {
      final response = await _dio.put('orders/$id', data: dto.toJson());
      return TradeOrderDto.fromJson(response.data as Map<String, dynamic>);
    });
  }

  Future<void> cancelOrder(int id) {
    return _guard(() async {
      await _dio.post('orders/$id/cancel');
    });
  }

  Future<ConvertOrderToInvoiceResponseDto> convertToInvoice(
    int id, {
    bool allowNegativeStock = false,
    DateTime? invoiceDate,
    String? paymentMode,
  }) {
    return _guard(() async {
      final response = await _dio.post(
        'orders/$id/convert-to-invoice',
        data: {
          'allowNegativeStock': allowNegativeStock,
          if (invoiceDate != null)
            'invoiceDate': formatApiDateUtcMidnight(invoiceDate),
          'paymentMode': ?paymentMode,
        },
      );
      return ConvertOrderToInvoiceResponseDto.fromJson(
          response.data as Map<String, dynamic>);
    });
  }
}
