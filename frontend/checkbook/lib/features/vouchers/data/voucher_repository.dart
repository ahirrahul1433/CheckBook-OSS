import 'package:dio/dio.dart';
import 'package:flutter_riverpod/flutter_riverpod.dart';
import '../../../core/network/api_error.dart';
import '../../../core/network/dio_client.dart';
import '../../../core/utils/api_date.dart';
import '../domain/voucher_models.dart';

final voucherRepositoryProvider = Provider<VoucherRepository>((ref) {
  return VoucherRepository(ref.watch(dioProvider));
});

class VoucherRepository {
  VoucherRepository(this._dio);

  final Dio _dio;

  Future<T> _guard<T>(Future<T> Function() action) async {
    try {
      return await action();
    } on DioException catch (e) {
      throw toApiException(e);
    }
  }

  Future<List<VoucherResponseDto>> getVouchers({
    String? voucherType,
    bool summaryOnly = true,
    bool excludeInvoiceJournals = true,
  }) {
    return _guard(() async {
      final response = await _dio.get(
        'Voucher',
        queryParameters: {
          'voucherType': ?voucherType,
          'summaryOnly': summaryOnly,
          'excludeInvoiceJournals': excludeInvoiceJournals,
        },
      );
      return (response.data as List<dynamic>)
          .map((e) => VoucherResponseDto.fromJson(e as Map<String, dynamic>))
          .toList();
    });
  }

  Future<VoucherResponseDto> createVoucher(VoucherCreateUpdateDto dto) {
    return _guard(() async {
      final response = await _dio.post('Voucher', data: dto.toJson());
      return VoucherResponseDto.fromJson(
          response.data as Map<String, dynamic>);
    });
  }

  Future<VoucherResponseDto> postVoucher(int id) {
    return _guard(() async {
      final response = await _dio.post('Voucher/$id/post');
      return VoucherResponseDto.fromJson(
          response.data as Map<String, dynamic>);
    });
  }

  Future<VoucherResponseDto> updateVoucher(int id, VoucherCreateUpdateDto dto) {
    return _guard(() async {
      final response = await _dio.put('Voucher/$id', data: dto.toJson());
      return VoucherResponseDto.fromJson(
          response.data as Map<String, dynamic>);
    });
  }

  Future<VoucherResponseDto> amendVoucher(int id, VoucherCreateUpdateDto dto) {
    return _guard(() async {
      final response = await _dio.post('Voucher/$id/amend', data: dto.toJson());
      return VoucherResponseDto.fromJson(
          response.data as Map<String, dynamic>);
    });
  }

  Future<void> deleteVoucher(int id) {
    return _guard(() async {
      await _dio.delete('Voucher/$id');
    });
  }

  Future<VoucherResponseDto> getVoucher(int id) {
    return _guard(() async {
      final response = await _dio.get('Voucher/$id');
      return VoucherResponseDto.fromJson(
          response.data as Map<String, dynamic>);
    });
  }

  Future<void> auditVoucher(int id) {
    return _guard(() async {
      await _dio.post('Voucher/$id/audit');
    });
  }

  Future<void> unlockVoucherAudit(int id, String reason) {
    return _guard(() async {
      await _dio.post('Voucher/$id/unlock-audit', data: {'reason': reason});
    });
  }

  Future<String> renumberVoucher(int id, String newNumber, {String? reason}) {
    return _guard(() async {
      final response = await _dio.post(
        'Voucher/$id/renumber',
        data: {
          'newNumber': newNumber,
          if (reason != null && reason.isNotEmpty) 'reason': reason,
        },
      );
      final map = response.data as Map<String, dynamic>?;
      return (map?['newNumber'] as String?) ?? newNumber;
    });
  }

  Future<VoucherResponseDto> reverseVoucher(
    int id,
    String reason, {
    DateTime? reversalDate,
  }) {
    return _guard(() async {
      final response = await _dio.post(
        'Voucher/$id/reverse',
        data: {
          'reason': reason,
          if (reversalDate != null)
            'reversalDate': formatApiDateUtcMidnight(reversalDate),
        },
      );
      return VoucherResponseDto.fromJson(
          response.data as Map<String, dynamic>);
    });
  }

  Future<List<AccountDto>> getAccounts(int companyId) {
    return _guard(() async {
      final response = await _dio.get(
        'Account',
        queryParameters: {'companyId': companyId},
      );
      return (response.data as List<dynamic>)
          .map((e) => AccountDto.fromJson(e as Map<String, dynamic>))
          .toList();
    });
  }

  Future<List<PendingChequeDto>> getPendingCheques() {
    return _guard(() async {
      final response =
          await _dio.get('accounting/bank-reconciliation/pending-cheques');
      return (response.data as List<dynamic>)
          .map((e) => PendingChequeDto.fromJson(e as Map<String, dynamic>))
          .toList();
    });
  }

  Future<void> reconcileCheque(int journalId, DateTime clearingDate) {
    return _guard(() async {
      await _dio.post(
        'accounting/bank-reconciliation/$journalId/reconcile',
        data: {'clearingDate': formatApiDateUtcMidnight(clearingDate)},
      );
    });
  }

  Future<BankStatementReconPreviewDto> importBankStatement({
    required int bankAccountId,
    required String fileName,
    required String contentBase64,
  }) {
    return _guard(() async {
      final response = await _dio.post(
        'bank-reconciliation/import-statement',
        data: {
          'bankAccountId': bankAccountId,
          'fileName': fileName,
          'contentBase64': contentBase64,
        },
      );
      return BankStatementReconPreviewDto.fromJson(
          response.data as Map<String, dynamic>);
    });
  }

  Future<BankStatementCommitResponseDto> commitBankStatementMatches({
    required int bankAccountId,
    required List<BankStatementCommitItemDto> items,
  }) {
    return _guard(() async {
      final response = await _dio.post(
        'bank-reconciliation/commit-matches',
        data: {
          'bankAccountId': bankAccountId,
          'items': items.map((e) => e.toJson()).toList(),
        },
      );
      return BankStatementCommitResponseDto.fromJson(
          response.data as Map<String, dynamic>);
    });
  }
}
