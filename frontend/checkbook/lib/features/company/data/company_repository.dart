import 'package:dio/dio.dart';
import 'package:flutter_riverpod/flutter_riverpod.dart';
import '../../../core/network/api_error.dart';
import '../../../core/network/dio_client.dart';
import '../domain/company_models.dart';

final companyRepositoryProvider = Provider<CompanyRepository>((ref) {
  final dio = ref.watch(dioProvider);
  return CompanyRepository(dio);
});

class CompanyRepository {
  final Dio _dio;
  
  CompanyRepository(this._dio);

  Future<CompanyDto> getCompany(int id) async {
    final response = await _dio.get('Company/$id');
    return CompanyDto.fromJson(response.data);
  }

  Future<void> updateCompany(int id, CompanyCreateDto dto) async {
    await _dio.put('Company/$id', data: dto.toJson());
  }

  Future<int> createCompany(CompanyCreateDto dto) async {
    try {
      final response = await _dio.post('Company', data: dto.toJson());
      final data = response.data as Map<String, dynamic>;
      return (data['id'] ?? data['Id'] ?? 0) as int;
    } on DioException catch (e) {
      throw toApiException(e);
    }
  }

  Future<void> deleteCompany(int id) async {
    try {
      await _dio.delete('Company/$id');
    } on DioException catch (e) {
      throw toApiException(e);
    }
  }
}



