import 'dart:typed_data';
import 'package:dio/dio.dart';
import 'package:flutter_riverpod/flutter_riverpod.dart';
import 'package:flutter_secure_storage/flutter_secure_storage.dart';
import '../../../core/network/api_error.dart';
import '../../../core/network/dio_client.dart';

class BackupFileDto {
  final String fileName;
  final String displayName;
  final String relativePath;
  final String format;
  final String companyCode;
  final int sizeBytes;
  final DateTime createdAtUtc;

  const BackupFileDto({
    required this.fileName,
    String? displayName,
    String? relativePath,
    String? format,
    String? companyCode,
    required this.sizeBytes,
    required this.createdAtUtc,
  })  : displayName = displayName ?? fileName,
        relativePath = relativePath ?? fileName,
        format = format ?? '',
        companyCode = companyCode ?? '';

  String get effectiveDisplayName {
    if (displayName.isNotEmpty && displayName != fileName) return displayName;
    final parts = fileName.split('/');
    return parts.isNotEmpty ? parts.last : fileName;
  }

  String get effectiveFormat {
    if (format.isNotEmpty) return format.toLowerCase();
    final dot = fileName.lastIndexOf('.');
    if (dot >= 0 && dot + 1 < fileName.length) {
      return fileName.substring(dot + 1).toLowerCase();
    }
    return 'sql';
  }

  String get effectiveCompanyCode {
    if (companyCode.isNotEmpty) return companyCode;
    final parts = fileName.split('/');
    if (parts.length > 1 && parts.first.isNotEmpty) return parts.first;
    return 'Legacy';
  }

  factory BackupFileDto.fromJson(Map<String, dynamic> json) {
    final fileName = json['fileName'] as String? ?? '';
    return BackupFileDto(
      fileName: fileName,
      displayName: json['displayName'] as String?,
      relativePath: json['relativePath'] as String?,
      format: json['format'] as String?,
      companyCode: json['companyCode'] as String?,
      sizeBytes: (json['sizeBytes'] as num?)?.toInt() ?? 0,
      createdAtUtc:
          DateTime.tryParse(json['createdAtUtc'] as String? ?? '') ??
              DateTime.now().toUtc(),
    );
  }
}

class BackupManifestDto {
  final String scope;
  final DateTime? createdAtUtc;
  final String createdAtIst;
  final String appVersion;
  final String companyCode;
  final int? companyId;
  final String databaseName;
  final String pgDumpVersion;
  final int attachmentCount;
  final String latestMigration;
  final String createdBy;

  const BackupManifestDto({
    this.scope = 'AllTenants',
    this.createdAtUtc,
    this.createdAtIst = '',
    this.appVersion = '',
    this.companyCode = '',
    this.companyId,
    this.databaseName = '',
    this.pgDumpVersion = '',
    this.attachmentCount = 0,
    this.latestMigration = '',
    this.createdBy = '',
  });

  factory BackupManifestDto.fromJson(Map<String, dynamic> json) {
    return BackupManifestDto(
      scope: json['scope'] as String? ?? 'AllTenants',
      createdAtUtc:
          DateTime.tryParse(json['createdAtUtc'] as String? ?? ''),
      createdAtIst: json['createdAtIst'] as String? ?? '',
      appVersion: json['appVersion'] as String? ?? '',
      companyCode: json['companyCode'] as String? ?? '',
      companyId: (json['companyId'] as num?)?.toInt(),
      databaseName: json['databaseName'] as String? ?? '',
      pgDumpVersion: json['pgDumpVersion'] as String? ?? '',
      attachmentCount: (json['attachmentCount'] as num?)?.toInt() ?? 0,
      latestMigration: json['latestMigration'] as String? ?? '',
      createdBy: json['createdBy'] as String? ?? '',
    );
  }
}

class BackupVerificationResultDto {
  final bool isValid;
  final String fileName;
  final bool hasChecksums;
  final int verifiedFilesCount;
  final String message;
  final List<String> errors;
  final BackupManifestDto? manifest;

  const BackupVerificationResultDto({
    required this.isValid,
    required this.fileName,
    this.hasChecksums = true,
    this.verifiedFilesCount = 0,
    this.message = '',
    this.errors = const [],
    this.manifest,
  });

  factory BackupVerificationResultDto.fromJson(Map<String, dynamic> json) {
    return BackupVerificationResultDto(
      isValid: json['isValid'] as bool? ?? false,
      fileName: json['fileName'] as String? ?? '',
      hasChecksums: json['hasChecksums'] as bool? ?? false,
      verifiedFilesCount: (json['verifiedFilesCount'] as num?)?.toInt() ?? 0,
      message: json['message'] as String? ?? '',
      errors: (json['errors'] as List<dynamic>?)
              ?.map((e) => e.toString())
              .toList() ??
          const [],
      manifest: json['manifest'] is Map<String, dynamic>
          ? BackupManifestDto.fromJson(
              json['manifest'] as Map<String, dynamic>)
          : null,
    );
  }
}

class BackupDownloadResult {
  final Uint8List bytes;
  final String fileName;

  const BackupDownloadResult({
    required this.bytes,
    required this.fileName,
  });
}

class BackupRestoreResultDto {
  final String restoredFile;
  final String safetyBackupFile;

  const BackupRestoreResultDto({
    required this.restoredFile,
    required this.safetyBackupFile,
  });

  factory BackupRestoreResultDto.fromJson(Map<String, dynamic> json) {
    return BackupRestoreResultDto(
      restoredFile: json['restoredFile'] as String? ?? '',
      safetyBackupFile: json['safetyBackupFile'] as String? ?? '',
    );
  }
}

class BackupPreferenceStorage {
  static const String _backupBeforeLogoutKey = 'backup_before_logout';
  final FlutterSecureStorage _storage = const FlutterSecureStorage();

  Future<bool> getBackupBeforeLogout() async {
    try {
      final raw = await _storage.read(key: _backupBeforeLogoutKey);
      return raw?.toLowerCase() == 'true';
    } catch (_) {
      return false;
    }
  }

  Future<void> setBackupBeforeLogout(bool enabled) async {
    try {
      await _storage.write(
        key: _backupBeforeLogoutKey,
        value: enabled ? 'true' : 'false',
      );
    } catch (_) {
      // Ignore in test environments without platform storage plugin
    }
  }
}

final backupPreferenceStorageProvider =
    Provider<BackupPreferenceStorage>((ref) {
  return BackupPreferenceStorage();
});

class BackupBeforeLogoutNotifier extends Notifier<bool> {
  @override
  bool build() {
    _load();
    return false;
  }

  Future<void> _load() async {
    final stored =
        await ref.read(backupPreferenceStorageProvider).getBackupBeforeLogout();
    if (ref.mounted && state != stored) {
      state = stored;
    }
  }

  Future<void> setEnabled(bool enabled) async {
    state = enabled;
    await ref
        .read(backupPreferenceStorageProvider)
        .setBackupBeforeLogout(enabled);
  }
}

final backupBeforeLogoutProvider =
    NotifierProvider<BackupBeforeLogoutNotifier, bool>(() {
  return BackupBeforeLogoutNotifier();
});

final backupRepositoryProvider = Provider<BackupRepository>((ref) {
  return BackupRepository(ref.watch(dioProvider));
});

final backupsListProvider = FutureProvider<List<BackupFileDto>>((ref) async {
  return ref.watch(backupRepositoryProvider).listBackups();
});

class BackupRepository {
  BackupRepository(this._dio);

  final Dio _dio;

  Future<T> _guard<T>(Future<T> Function() fn) async {
    try {
      return await fn();
    } on DioException catch (e) {
      throw toApiException(e);
    }
  }

  Future<List<BackupFileDto>> listBackups() {
    return _guard(() async {
      final response = await _dio.get('backup/list');
      return (response.data as List<dynamic>)
          .map((e) => BackupFileDto.fromJson(e as Map<String, dynamic>))
          .toList();
    });
  }

  Future<BackupFileDto> createBackup() {
    return _guard(() async {
      final response = await _dio.post('backup/create');
      return BackupFileDto.fromJson(response.data as Map<String, dynamic>);
    });
  }

  Future<BackupDownloadResult> createAndDownloadZipBackup() {
    return _guard(() async {
      final response = await _dio.post<List<int>>(
        'backup/create-and-download',
        options: Options(responseType: ResponseType.bytes),
      );
      final disp = response.headers.value('content-disposition') ?? '';
      final match = RegExp(r'filename="?([^";]+)"?').firstMatch(disp);
      final fileName = match?.group(1) ??
          'checkbook_backup_${DateTime.now().millisecondsSinceEpoch}.zip';
      return BackupDownloadResult(
        bytes: Uint8List.fromList(response.data ?? const []),
        fileName: fileName,
      );
    });
  }

  Future<Uint8List> downloadBackup(String fileName) {
    return _guard(() async {
      final Response<List<int>> response;
      if (fileName.contains('/')) {
        response = await _dio.get<List<int>>(
          'backup/download-zip',
          queryParameters: {'path': fileName},
          options: Options(responseType: ResponseType.bytes),
        );
      } else {
        final encoded = Uri.encodeComponent(fileName);
        response = await _dio.get<List<int>>(
          'backup/download/$encoded',
          options: Options(responseType: ResponseType.bytes),
        );
      }
      return Uint8List.fromList(response.data ?? const []);
    });
  }

  Future<BackupVerificationResultDto> verifyBackup(String fileName) {
    return _guard(() async {
      final response = await _dio.post(
        'backup/verify',
        data: {'fileName': fileName},
      );
      return BackupVerificationResultDto.fromJson(
          response.data as Map<String, dynamic>);
    });
  }

  Future<BackupRestoreResultDto> restoreBackup(
    String fileName, {
    required bool confirmOverwrite,
  }) {
    return _guard(() async {
      final response = await _dio.post(
        'backup/restore',
        data: {
          'fileName': fileName,
          'confirmOverwrite': confirmOverwrite,
        },
      );
      return BackupRestoreResultDto.fromJson(
          response.data as Map<String, dynamic>);
    });
  }
}
