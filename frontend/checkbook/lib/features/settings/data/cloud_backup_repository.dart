import 'package:dio/dio.dart';
import 'package:flutter_riverpod/flutter_riverpod.dart';
import '../../../core/network/api_error.dart';
import '../../../core/network/dio_client.dart';
import '../domain/cloud_backup_models.dart';

final cloudBackupRepositoryProvider = Provider<CloudBackupRepository>((ref) {
  return CloudBackupRepository(ref.watch(dioProvider));
});

final cloudBackupStatusProvider =
    FutureProvider<CloudBackupStatusDto>((ref) async {
  return ref.watch(cloudBackupRepositoryProvider).getStatus();
});

final cloudBackupHistoryProvider =
    FutureProvider<List<CloudBackupRecordDto>>((ref) async {
  return ref.watch(cloudBackupRepositoryProvider).getHistory();
});

class CloudBackupRepository {
  CloudBackupRepository(this._dio);

  final Dio _dio;

  Future<T> _guard<T>(
    Future<T> Function() fn, {
    String fallback = 'Cloud backup request failed.',
  }) async {
    try {
      return await fn();
    } on DioException catch (e) {
      throw toApiException(e, fallback: fallback);
    }
  }

  Future<CloudBackupStatusDto> getStatus() {
    return _guard(
      () async {
        final response = await _dio.get('backup/cloud/status');
        return CloudBackupStatusDto.fromJson(
          response.data as Map<String, dynamic>,
        );
      },
      fallback: 'Unable to load Google Drive backup status.',
    );
  }

  Future<List<CloudBackupRecordDto>> getHistory({int limit = 100}) {
    return _guard(
      () async {
        final response = await _dio.get(
          'backup/cloud/history',
          queryParameters: {'limit': limit},
        );
        return (response.data as List<dynamic>)
            .map((e) => CloudBackupRecordDto.fromJson(e as Map<String, dynamic>))
            .toList();
      },
      fallback: 'Unable to load cloud backup history.',
    );
  }

  Future<CloudBackupOAuthStartDto> startOAuth() {
    return _guard(
      () async {
        final response = await _dio.get('backup/cloud/oauth/start');
        return CloudBackupOAuthStartDto.fromJson(
          response.data as Map<String, dynamic>,
        );
      },
      fallback: 'Unable to start Google Drive authorization.',
    );
  }

  Future<void> disconnect() {
    return _guard(
      () async {
        await _dio.post('backup/cloud/disconnect');
      },
      fallback: 'Failed to disconnect Google Drive.',
    );
  }

  Future<CloudBackupRecordDto> runBackup() {
    return _guard(
      () async {
        final response = await _dio.post(
          'backup/cloud/run',
          options: Options(
            receiveTimeout: const Duration(minutes: 5),
            sendTimeout: const Duration(minutes: 5),
          ),
        );
        return CloudBackupRecordDto.fromJson(
          response.data as Map<String, dynamic>,
        );
      },
      fallback: 'Cloud backup upload failed.',
    );
  }

  Future<CloudBackupRestoreResultDto> restoreBackup(
    int recordId, {
    required bool confirmOverwrite,
  }) {
    return _guard(
      () async {
        final response = await _dio.post(
          'backup/cloud/restore/$recordId',
          data: {'confirmOverwrite': confirmOverwrite},
          options: Options(
            receiveTimeout: const Duration(minutes: 5),
            sendTimeout: const Duration(minutes: 5),
          ),
        );
        return CloudBackupRestoreResultDto.fromJson(
          response.data as Map<String, dynamic>,
        );
      },
      fallback: 'Cloud backup restore failed.',
    );
  }

  Future<CloudBackupSyncCheckDto> checkSync() {
    return _guard(
      () async {
        final response = await _dio.get('backup/cloud/check-sync');
        return CloudBackupSyncCheckDto.fromJson(
          response.data as Map<String, dynamic>,
        );
      },
      fallback: 'Unable to check Google Drive backup sync.',
    );
  }

  Future<CloudBackupRestoreResultDto> restoreRemote(
    String driveFileId, {
    required bool confirmOverwrite,
    bool forceOverwriteConflict = false,
  }) {
    return _guard(
      () async {
        final encodedId = Uri.encodeComponent(driveFileId);
        final response = await _dio.post(
          'backup/cloud/restore-remote/$encodedId',
          data: {
            'confirmOverwrite': confirmOverwrite,
            'forceOverwriteConflict': forceOverwriteConflict,
          },
          options: Options(
            receiveTimeout: const Duration(minutes: 5),
            sendTimeout: const Duration(minutes: 5),
          ),
        );
        return CloudBackupRestoreResultDto.fromJson(
          response.data as Map<String, dynamic>,
        );
      },
      fallback: 'Remote Google Drive backup restore failed.',
    );
  }

  Future<CloudBackupShutdownResultDto> runShutdownBackup() {
    return _guard(
      () async {
        final response = await _dio.post(
          'backup/cloud/shutdown-backup',
          options: Options(
            receiveTimeout: const Duration(minutes: 3),
            sendTimeout: const Duration(minutes: 3),
          ),
        );
        return CloudBackupShutdownResultDto.fromJson(
          response.data as Map<String, dynamic>,
        );
      },
      fallback: 'Shutdown cloud backup failed.',
    );
  }

  Future<int> processPendingUploads() {
    return _guard(
      () async {
        final response = await _dio.post('backup/cloud/process-pending');
        final data = response.data as Map<String, dynamic>?;
        return (data?['uploadedCount'] as num?)?.toInt() ?? 0;
      },
      fallback: 'Unable to upload pending backups.',
    );
  }

  Future<WorkspaceKeyStatusDto> getWorkspaceKeyStatus() {
    return _guard(
      () async {
        final response = await _dio.get('backup/cloud/workspace-key');
        return WorkspaceKeyStatusDto.fromJson(
          response.data as Map<String, dynamic>,
        );
      },
      fallback: 'Unable to load workspace recovery key status.',
    );
  }

  Future<WorkspaceKeyStatusDto> provisionWorkspaceKey({
    String? recoveryKeyBase64,
    bool generateNew = false,
  }) {
    return _guard(
      () async {
        final response = await _dio.post(
          'backup/cloud/workspace-key',
          data: {
            'recoveryKeyBase64': recoveryKeyBase64,
            'generateNew': generateNew,
          },
        );
        return WorkspaceKeyStatusDto.fromJson(
          response.data as Map<String, dynamic>,
        );
      },
      fallback: 'Unable to configure workspace recovery key.',
    );
  }
}
