import 'dart:convert';
import 'dart:typed_data';
import 'package:dio/dio.dart';
import 'package:flutter_riverpod/flutter_riverpod.dart';
import '../../../core/network/api_error.dart';
import '../../../core/network/dio_client.dart';
import '../../../core/utils/api_date.dart';
import '../domain/import_models.dart';
import '../domain/purchase_import_models.dart';
import '../domain/voucher_import_models.dart';

final importRepositoryProvider = Provider<ImportRepository>((ref) {
  return ImportRepository(ref.watch(dioProvider));
});

class ImportRepository {
  ImportRepository(this._dio);

  final Dio _dio;

  Future<T> _guard<T>(Future<T> Function() action) async {
    try {
      return await action();
    } on DioException catch (e) {
      throw toApiException(e);
    }
  }

  Future<BulkImportParseResponseDto> parseFile({
    required String entityType,
    required Uint8List bytes,
    required String fileName,
  }) {
    return _guard(() async {
      final formData = FormData.fromMap({
        'file': MultipartFile.fromBytes(bytes, filename: fileName),
      });
      final response = await _dio.post(
        'import/parse',
        queryParameters: {'entityType': entityType},
        data: formData,
        options: Options(
          sendTimeout: const Duration(seconds: 120),
          receiveTimeout: const Duration(seconds: 180),
        ),
      );
      return BulkImportParseResponseDto.fromJson(
          response.data as Map<String, dynamic>);
    });
  }

  Future<BulkImportCommitResponseDto> commitRows({
    required String entityType,
    required List<BulkImportRowDto> rows,
    DateTime? openingAsOnDate,
    DateTime? openingDate,
    bool atomicAllOrNothing = false,
    bool migrationMode = false,
    String? fileName,
    String? fileHash,
    String? idempotencyKey,
  }) {
    return _guard(() async {
      final effectiveDate = openingDate ?? openingAsOnDate;
      final response = await _dio.post(
        'import/commit',
        data: {
          'entityType': entityType,
          'atomicAllOrNothing': atomicAllOrNothing,
          'migrationMode': migrationMode,
          if (effectiveDate != null) ...{
            'openingDate': formatApiDateUtcMidnight(effectiveDate),
            'openingAsOnDate': formatApiDateUtcMidnight(effectiveDate),
          },
          if (fileName != null && fileName.isNotEmpty) 'fileName': fileName,
          if (fileHash != null && fileHash.isNotEmpty) 'fileHash': fileHash,
          if (idempotencyKey != null && idempotencyKey.isNotEmpty)
            'idempotencyKey': idempotencyKey,
          'rows': rows.map((r) => r.toJson()).toList(),
        },
        options: Options(
          sendTimeout: const Duration(seconds: 120),
          receiveTimeout: const Duration(seconds: 180),
        ),
      );
      return BulkImportCommitResponseDto.fromJson(
          response.data as Map<String, dynamic>);
    });
  }

  Future<PurchaseBillBulkParseResponseDto> parsePurchaseBills({
    required Uint8List bytes,
    required String fileName,
    bool isPurchase = true,
  }) {
    return _guard(() async {
      final formData = FormData.fromMap({
        'file': MultipartFile.fromBytes(bytes, filename: fileName),
      });
      final endpoint = isPurchase
          ? 'import/purchase-bills/parse'
          : 'import/sales-bills/parse';
      final response = await _dio.post(
        endpoint,
        data: formData,
        options: Options(
          sendTimeout: const Duration(seconds: 120),
          receiveTimeout: const Duration(minutes: 10),
        ),
      );
      return PurchaseBillBulkParseResponseDto.fromJson(
          response.data as Map<String, dynamic>);
    });
  }

  Future<PurchaseBillBulkCommitResponseDto> commitPurchaseBills({
    required bool autoCreateMissingMasters,
    required List<PurchaseBillImportDto> bills,
    bool isPurchase = true,
    bool allowNegativeStock = false,
  }) {
    return _guard(() async {
      final endpoint = isPurchase
          ? 'import/purchase-bills/commit'
          : 'import/sales-bills/commit';
      final response = await _dio.post(
        endpoint,
        data: {
          'autoCreateMissingMasters': autoCreateMissingMasters,
          'allowNegativeStock': allowNegativeStock,
          'bills': bills.map((b) => b.toJson()).toList(),
        },
        options: Options(
          sendTimeout: const Duration(seconds: 120),
          receiveTimeout: const Duration(minutes: 10),
        ),
      );
      return PurchaseBillBulkCommitResponseDto.fromJson(
          response.data as Map<String, dynamic>);
    });
  }

  Future<XmlMigrationPreviewDto> parseXmlMigration({
    required String fileName,
    required Uint8List bytes,
  }) {
    return _guard(() async {
      final response = await _dio.post(
        'import/xml-migration/parse',
        data: {
          'fileName': fileName,
          'contentBase64': base64Encode(bytes),
        },
        options: Options(
          sendTimeout: const Duration(seconds: 120),
          receiveTimeout: const Duration(seconds: 180),
        ),
      );
      return XmlMigrationPreviewDto.fromJson(
          response.data as Map<String, dynamic>);
    });
  }

  Future<XmlMigrationCommitResultDto> commitXmlMigration({
    required String fileName,
    Uint8List? bytes,
    XmlMigrationPreviewDto? editedPreview,
  }) {
    return _guard(() async {
      final response = await _dio.post(
        'import/xml-migration/commit',
        data: {
          'fileName': fileName,
          if (bytes != null) 'contentBase64': base64Encode(bytes),
          if (editedPreview != null) 'editedPreview': editedPreview.toJson(),
        },
        options: Options(
          sendTimeout: const Duration(seconds: 120),
          receiveTimeout: const Duration(seconds: 180),
        ),
      );
      return XmlMigrationCommitResultDto.fromJson(
          response.data as Map<String, dynamic>);
    });
  }

  Future<VoucherBulkParseResponseDto> parseVouchers({
    required Uint8List bytes,
    required String fileName,
    int? financialYearId,
  }) {
    return _guard(() async {
      final formData = FormData.fromMap({
        'file': MultipartFile.fromBytes(bytes, filename: fileName),
      });
      final response = await _dio.post(
        'import/vouchers/parse',
        queryParameters: {
          'financialYearId': ?financialYearId,
        },
        data: formData,
        options: Options(
          sendTimeout: const Duration(seconds: 120),
          receiveTimeout: const Duration(seconds: 180),
        ),
      );
      return VoucherBulkParseResponseDto.fromJson(
          response.data as Map<String, dynamic>);
    });
  }

  Future<VoucherBulkCommitResponseDto> commitVouchers({
    required List<VoucherBulkImportRowDto> rows,
    bool autoPost = true,
    bool skipDuplicates = true,
    int? financialYearId,
    String? fileName,
    String? fileHash,
  }) {
    return _guard(() async {
      final response = await _dio.post(
        'import/vouchers/commit',
        data: {
          'autoPost': autoPost,
          'skipDuplicates': skipDuplicates,
          'financialYearId': ?financialYearId,
          if (fileName != null && fileName.isNotEmpty) 'fileName': fileName,
          if (fileHash != null && fileHash.isNotEmpty) 'fileHash': fileHash,
          'rows': rows.map((r) => r.toJson()).toList(),
        },
        options: Options(
          sendTimeout: const Duration(seconds: 120),
          receiveTimeout: const Duration(minutes: 5),
        ),
      );
      return VoucherBulkCommitResponseDto.fromJson(
          response.data as Map<String, dynamic>);
    });
  }
}
