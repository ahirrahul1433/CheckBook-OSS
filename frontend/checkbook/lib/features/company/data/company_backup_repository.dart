import 'dart:typed_data';
import 'package:dio/dio.dart';
import 'package:flutter_riverpod/flutter_riverpod.dart';
import '../../../core/network/api_error.dart';
import '../../../core/network/dio_client.dart';
import '../../../core/utils/file_save.dart';
import '../domain/company_backup_models.dart';

typedef SaveBackupFileFn = Future<Uri?> Function({
  required List<int> bytes,
  required String fileName,
  required String mimeType,
  String? dialogTitle,
});

final companyBackupRepositoryProvider =
    Provider<CompanyBackupRepository>((ref) {
  return CompanyBackupRepository(ref.watch(dioProvider));
});

class CompanyBackupRepository {
  CompanyBackupRepository(
    this._dio, {
    SaveBackupFileFn? saveFile,
  }) : _saveFile = saveFile ?? saveExportedFile;

  final Dio _dio;
  final SaveBackupFileFn _saveFile;

  Future<T> _guard<T>(
    Future<T> Function() fn, {
    required String fallback,
  }) async {
    try {
      return await fn();
    } on DioException catch (e) {
      throw toApiException(e, fallback: fallback);
    }
  }

  Future<String> exportCompanyZip({
    required int companyId,
    required String companyName,
  }) {
    return _guard(
      () async {
        final response = await _dio.get<List<int>>(
          'backup/company/$companyId/export',
          options: Options(
            responseType: ResponseType.bytes,
            receiveTimeout: const Duration(minutes: 5),
          ),
        );

        final disp = response.headers.value('content-disposition') ?? '';
        final fileName = _extractZipFileName(disp, companyName, companyId);
        final bytes = Uint8List.fromList(response.data ?? const []);

        final savedUri = await _saveFile(
          bytes: bytes,
          fileName: fileName,
          mimeType: 'application/zip',
          dialogTitle: 'Save Company ZIP Backup',
        );

        if (savedUri != null) {
          final path = savedUri.toString();
          if (path.isNotEmpty) {
            return savedUri.scheme == 'file' ? savedUri.toFilePath() : path;
          }
        }
        return fileName;
      },
      fallback: 'Failed to export company ZIP backup.',
    );
  }

  Future<CompanyRestoreResultDto> restoreCompanyZip({
    required Uint8List fileBytes,
    required String fileName,
    required CompanyRestoreMode mode,
    int? targetCompanyId,
    String? overrideCompanyName,
  }) {
    return _guard(
      () async {
        final trimmedOverride = overrideCompanyName?.trim();
        final formMap = <String, dynamic>{
          'file': MultipartFile.fromBytes(
            fileBytes,
            filename: fileName.trim().isEmpty ? 'company_backup.zip' : fileName,
          ),
          'mode': mode.value,
          'targetCompanyId': ?targetCompanyId,
          if (trimmedOverride != null && trimmedOverride.isNotEmpty)
            'overrideCompanyName': trimmedOverride,
        };

        final response = await _dio.post(
          'backup/company/restore',
          data: FormData.fromMap(formMap),
          options: Options(
            receiveTimeout: const Duration(minutes: 5),
            sendTimeout: const Duration(minutes: 5),
          ),
        );

        return CompanyRestoreResultDto.fromJson(
          response.data as Map<String, dynamic>,
        );
      },
      fallback: 'Failed to restore company from ZIP backup.',
    );
  }

  static String _extractZipFileName(
    String contentDisposition,
    String companyName,
    int companyId,
  ) {
    final utf8Match =
        RegExp(r"filename\*=UTF-8''([^;]+)", caseSensitive: false)
            .firstMatch(contentDisposition);
    if (utf8Match != null) {
      final decoded = Uri.decodeComponent(utf8Match.group(1)!.trim());
      if (decoded.isNotEmpty) return decoded;
    }

    final plainMatch = RegExp(r'filename="?([^";]+)"?', caseSensitive: false)
        .firstMatch(contentDisposition);
    if (plainMatch != null) {
      final raw = plainMatch.group(1)!.trim();
      if (raw.isNotEmpty) return raw;
    }

    final sanitized = companyName
        .trim()
        .replaceAll(RegExp(r'[^A-Za-z0-9_-]+'), '_')
        .replaceAll(RegExp(r'_+'), '_')
        .replaceAll(RegExp(r'^_+|_+$'), '');
    final prefix = sanitized.isEmpty ? 'Company_$companyId' : sanitized;
    return '${prefix}_Backup.zip';
  }
}
