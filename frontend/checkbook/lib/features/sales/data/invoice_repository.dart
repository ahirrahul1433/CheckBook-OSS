import 'package:dio/dio.dart';
import 'package:flutter_riverpod/flutter_riverpod.dart';
import '../../../core/network/api_error.dart';
import '../../../core/network/dio_client.dart';
import '../../../core/utils/api_date.dart';
import '../domain/invoice_models.dart';

final invoiceRepositoryProvider = Provider<InvoiceRepository>((ref) {
  return InvoiceRepository(ref.watch(dioProvider));
});

class InvoicePageResult {
  const InvoicePageResult({
    required this.items,
    required this.totalCount,
    required this.page,
    required this.pageSize,
    required this.hasMore,
  });

  final List<InvoiceDto> items;
  final int totalCount;
  final int page;
  final int pageSize;
  final bool hasMore;
}

class InvoiceRepository {
  InvoiceRepository(this._dio);

  final Dio _dio;

  Future<T> _guard<T>(Future<T> Function() action) async {
    try {
      return await action();
    } on DioException catch (e) {
      throw toApiException(e);
    }
  }

  Future<InvoicePageResult> getInvoicesPage({
    int page = 1,
    int pageSize = 100,
    int? financialYearId,
    DateTime? fromDate,
    DateTime? toDate,
    bool? onlyCancelled,
    String? invoiceType,
    bool summaryOnly = false,
  }) {
    return _guard(() async {
      final queryParams = <String, dynamic>{
        'page': page,
        'pageSize': pageSize,
        if (financialYearId != null && financialYearId > 0)
          'financialYearId': financialYearId,
        if (fromDate != null) 'fromDate': formatApiDate(fromDate),
        if (toDate != null) 'toDate': formatApiDate(toDate),
        'onlyCancelled': ?onlyCancelled,
        if (invoiceType != null && invoiceType.isNotEmpty)
          'invoiceType': invoiceType,
        if (summaryOnly) 'summaryOnly': true,
      };
      final response = await _dio.get('Invoice', queryParameters: queryParams);
      final items = (response.data as List<dynamic>)
          .map((e) => InvoiceDto.fromJson(e as Map<String, dynamic>))
          .toList();

      final totalHeader = response.headers.value('X-Total-Count') ??
          response.headers.value('x-total-count');
      final totalCount = int.tryParse(totalHeader ?? '') ?? items.length;
      final hasMoreHeader = response.headers.value('X-Has-More') ??
          response.headers.value('x-has-more');
      final hasMore = hasMoreHeader != null
          ? hasMoreHeader.toLowerCase() == 'true'
          : (page * pageSize < totalCount);

      return InvoicePageResult(
        items: items,
        totalCount: totalCount,
        page: page,
        pageSize: pageSize,
        hasMore: hasMore,
      );
    });
  }

  Future<List<InvoiceDto>> getInvoices() async {
    final result = await getInvoicesPage(page: 1, pageSize: 100);
    return result.items;
  }

  Future<int> createInvoice(InvoiceCreateDto dto) {
    return _guard(() async {
      final response = await _dio.post('Invoice', data: dto.toJson());
      final data = response.data;
      if (data is Map) {
        return (data['invoiceId'] as num?)?.toInt() ??
            (data['InvoiceId'] as num?)?.toInt() ??
            0;
      }
      return 0;
    });
  }

  Future<void> updateInvoice(int id, InvoiceCreateDto dto) {
    return _guard(() async {
      await _dio.put('Invoice/$id', data: dto.toJson());
    });
  }

  Future<void> cancelInvoice(int id) {
    return _guard(() async {
      await _dio.post('Invoice/$id/cancel');
    });
  }

  Future<InvoiceDto> getInvoiceById(int id) {
    return _guard(() async {
      final response = await _dio.get('Invoice/$id');
      return InvoiceDto.fromJson(response.data as Map<String, dynamic>);
    });
  }

  Future<void> auditInvoice(int id) {
    return _guard(() async {
      await _dio.post('Invoice/$id/audit');
    });
  }

  Future<void> unlockInvoiceAudit(int id, String reason) {
    return _guard(() async {
      await _dio.post('Invoice/$id/unlock-audit', data: {'reason': reason});
    });
  }

  Future<String> renumberInvoice(int id, String newNumber, {String? reason}) {
    return _guard(() async {
      final response = await _dio.post(
        'Invoice/$id/renumber',
        data: {
          'newNumber': newNumber,
          if (reason != null && reason.isNotEmpty) 'reason': reason,
        },
      );
      final map = response.data as Map<String, dynamic>?;
      return (map?['newNumber'] as String?) ?? newNumber;
    });
  }

  Future<LastRateDto?> getLastRate({
    required int partyId,
    required int productId,
    required String invoiceType,
  }) {
    return _guard(() async {
      final response = await _dio.get(
        'Invoice/last-rate',
        queryParameters: {
          'partyId': partyId,
          'productId': productId,
          'invoiceType': invoiceType,
        },
      );
      if (response.data == null || response.data == '') return null;
      return LastRateDto.fromJson(response.data as Map<String, dynamic>);
    });
  }

  Future<List<PartyPriceListDto>> getPartyPrices({int? partyId}) {
    return _guard(() async {
      final response = await _dio.get(
        'party-prices',
        queryParameters: {
          'partyId': ?partyId,
        },
      );
      return (response.data as List<dynamic>)
          .map((e) => PartyPriceListDto.fromJson(e as Map<String, dynamic>))
          .toList();
    });
  }

  Future<PartyPriceListDto> upsertPartyPrice(PartyPriceUpsertDto dto) {
    return _guard(() async {
      final response = await _dio.post('party-prices', data: dto.toJson());
      return PartyPriceListDto.fromJson(response.data as Map<String, dynamic>);
    });
  }

  Future<void> deletePartyPrice(int id) {
    return _guard(() async {
      await _dio.delete('party-prices/$id');
    });
  }

  Future<PartyPriceResolveDto> resolvePartyPrice({
    required int partyId,
    required int productId,
  }) {
    return _guard(() async {
      final response = await _dio.get(
        'party-prices/resolve',
        queryParameters: {
          'partyId': partyId,
          'productId': productId,
        },
      );
      return PartyPriceResolveDto.fromJson(
          response.data as Map<String, dynamic>);
    });
  }

  Future<EInvoiceResponseDto> generateEInvoice(int companyId, int invoiceId) {
    return _guard(() async {
      final response = await _dio.post(
        'companies/$companyId/reports/taxation/einvoice/$invoiceId/generate',
      );
      return EInvoiceResponseDto.fromJson(
          response.data as Map<String, dynamic>);
    });
  }

  Future<EInvoiceResponseDto> cancelEInvoice(
    int companyId,
    int invoiceId, {
    String reason = 'Cancelled',
  }) {
    return _guard(() async {
      final response = await _dio.post(
        'companies/$companyId/reports/taxation/einvoice/$invoiceId/cancel',
        data: {'reason': reason},
      );
      return EInvoiceResponseDto.fromJson(
          response.data as Map<String, dynamic>);
    });
  }

  Future<ImsActionResponseDto> setImsAction(
    int companyId,
    int invoiceId, {
    required String action,
    String? remarks,
  }) {
    return _guard(() async {
      final response = await _dio.post(
        'companies/$companyId/reports/taxation/ims/$invoiceId/action',
        data: {
          'action': action,
          'remarks': ?remarks,
        },
      );
      return ImsActionResponseDto.fromJson(
          response.data as Map<String, dynamic>);
    });
  }
}
