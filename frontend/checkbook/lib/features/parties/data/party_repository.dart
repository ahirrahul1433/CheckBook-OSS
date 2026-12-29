import 'package:dio/dio.dart';
import 'package:flutter_riverpod/flutter_riverpod.dart';
import '../../../core/network/api_error.dart';
import '../../../core/network/dio_client.dart';
import '../domain/party_models.dart';

final partyRepositoryProvider = Provider<PartyRepository>((ref) {
  return PartyRepository(ref.watch(dioProvider));
});

class PartyRepository {
  PartyRepository(this._dio);

  final Dio _dio;

  Future<T> _guard<T>(Future<T> Function() action) async {
    try {
      return await action();
    } on DioException catch (e) {
      throw toApiException(e);
    }
  }

  Future<List<PartyDto>> getParties() {
    return _guard(() async {
      final response = await _dio.get('Party');
      return (response.data as List<dynamic>)
          .map((e) => PartyDto.fromJson(e as Map<String, dynamic>))
          .toList();
    });
  }

  Future<PartyBalanceDto> getPartyBalance(int id) {
    return _guard(() async {
      final response = await _dio.get('Party/$id/balance');
      return PartyBalanceDto.fromJson(response.data as Map<String, dynamic>);
    });
  }

  Future<PartyBalanceDto> getPartyBalanceBeforeInvoice(
    int partyId,
    int invoiceId,
  ) {
    return _guard(() async {
      final response = await _dio.get(
        'Party/$partyId/balance-before-invoice/$invoiceId',
      );
      return PartyBalanceDto.fromJson(response.data as Map<String, dynamic>);
    });
  }

  Future<PartyDto> createParty(PartyCreateDto dto) {
    return _guard(() async {
      final response = await _dio.post('Party', data: dto.toJson());
      return PartyDto.fromJson(response.data as Map<String, dynamic>);
    });
  }

  Future<void> updateParty(int id, PartyCreateDto dto) {
    return _guard(() async {
      await _dio.put('Party/$id', data: dto.toJson());
    });
  }

  Future<void> deleteParty(int id) {
    return _guard(() async {
      await _dio.delete('Party/$id');
    });
  }

  Future<({int deletedCount, int failedCount})> bulkDeleteParties(
    List<int> ids,
  ) {
    return _guard(() async {
      final response = await _dio.post(
        'Party/bulk-delete',
        data: {'ids': ids},
      );
      final data = response.data as Map<String, dynamic>;
      return (
        deletedCount: (data['deletedCount'] as num?)?.toInt() ?? 0,
        failedCount: (data['failedCount'] as num?)?.toInt() ?? 0,
      );
    });
  }

  Future<List<AccountGroupDto>> getAccountGroups({bool includeInactive = false}) {
    return _guard(() async {
      final response = await _dio.get(
        'Account/groups',
        queryParameters: includeInactive ? {'includeInactive': true} : null,
      );
      return (response.data as List<dynamic>)
          .map((e) => AccountGroupDto.fromJson(e as Map<String, dynamic>))
          .toList();
    });
  }

  Future<AccountGroupDto> createAccountGroup(AccountGroupCreateUpdateDto dto) {
    return _guard(() async {
      final response = await _dio.post('Account/groups', data: dto.toJson());
      return AccountGroupDto.fromJson(response.data as Map<String, dynamic>);
    });
  }

  Future<AccountGroupDto> updateAccountGroup(
      int id, AccountGroupCreateUpdateDto dto) {
    return _guard(() async {
      final response =
          await _dio.put('Account/groups/$id', data: dto.toJson());
      return AccountGroupDto.fromJson(response.data as Map<String, dynamic>);
    });
  }

  Future<void> deleteAccountGroup(int id) {
    return _guard(() async {
      await _dio.delete('Account/groups/$id');
    });
  }

  Future<AccountGroupDto> deactivateAccountGroup(int id) {
    return _guard(() async {
      final response = await _dio.post('Account/groups/$id/deactivate');
      return AccountGroupDto.fromJson(response.data as Map<String, dynamic>);
    });
  }

  Future<AccountGroupDto> reactivateAccountGroup(int id) {
    return _guard(() async {
      final response = await _dio.post('Account/groups/$id/reactivate');
      return AccountGroupDto.fromJson(response.data as Map<String, dynamic>);
    });
  }
}
