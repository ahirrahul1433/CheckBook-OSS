class CloudStorageQuotaDto {
  final int? limitBytes;
  final int? usageBytes;
  final int? usageInDriveBytes;

  const CloudStorageQuotaDto({
    this.limitBytes,
    this.usageBytes,
    this.usageInDriveBytes,
  });

  double? get usageRatio {
    final limit = limitBytes;
    final used = usageBytes;
    if (limit == null || limit <= 0 || used == null) return null;
    return (used / limit).clamp(0.0, 1.0);
  }

  factory CloudStorageQuotaDto.fromJson(Map<String, dynamic> json) {
    return CloudStorageQuotaDto(
      limitBytes: (json['limitBytes'] as num?)?.toInt(),
      usageBytes: (json['usageBytes'] as num?)?.toInt(),
      usageInDriveBytes: (json['usageInDriveBytes'] as num?)?.toInt(),
    );
  }
}

class CloudBackupStatusDto {
  final bool isConnected;
  final String provider;
  final String? googleAccountEmail;
  final String? driveFolderId;
  final bool autoBackupEnabled;
  final int dailyRetention;
  final int weeklyRetention;
  final int monthlyRetention;
  final DateTime? lastBackupAtUtc;
  final String lastRunStatus;
  final String? lastErrorMessage;
  final int consecutiveFailures;
  final bool encryptionKeyConfigured;
  final CloudStorageQuotaDto? storageQuota;
  final String? quotaWarning;

  const CloudBackupStatusDto({
    this.isConnected = false,
    this.provider = 'GoogleDrive',
    this.googleAccountEmail,
    this.driveFolderId,
    this.autoBackupEnabled = true,
    this.dailyRetention = 7,
    this.weeklyRetention = 4,
    this.monthlyRetention = 12,
    this.lastBackupAtUtc,
    this.lastRunStatus = 'Never',
    this.lastErrorMessage,
    this.consecutiveFailures = 0,
    this.encryptionKeyConfigured = false,
    this.storageQuota,
    this.quotaWarning,
  });

  factory CloudBackupStatusDto.fromJson(Map<String, dynamic> json) {
    return CloudBackupStatusDto(
      isConnected: json['isConnected'] as bool? ?? false,
      provider: json['provider'] as String? ?? 'GoogleDrive',
      googleAccountEmail: json['googleAccountEmail'] as String?,
      driveFolderId: json['driveFolderId'] as String?,
      autoBackupEnabled: json['autoBackupEnabled'] as bool? ?? true,
      dailyRetention: (json['dailyRetention'] as num?)?.toInt() ?? 7,
      weeklyRetention: (json['weeklyRetention'] as num?)?.toInt() ?? 4,
      monthlyRetention: (json['monthlyRetention'] as num?)?.toInt() ?? 12,
      lastBackupAtUtc: json['lastBackupAtUtc'] is String
          ? DateTime.tryParse(json['lastBackupAtUtc'] as String)
          : null,
      lastRunStatus: json['lastRunStatus'] as String? ?? 'Never',
      lastErrorMessage: json['lastErrorMessage'] as String?,
      consecutiveFailures: (json['consecutiveFailures'] as num?)?.toInt() ?? 0,
      encryptionKeyConfigured:
          json['encryptionKeyConfigured'] as bool? ?? false,
      storageQuota: json['storageQuota'] is Map<String, dynamic>
          ? CloudStorageQuotaDto.fromJson(
              json['storageQuota'] as Map<String, dynamic>)
          : null,
      quotaWarning: json['quotaWarning'] as String?,
    );
  }
}

class CloudBackupRecordDto {
  final int id;
  final String fileName;
  final String? driveFileId;
  final String sha256Hash;
  final int encryptedSizeBytes;
  final String retentionTier;
  final String status;
  final String? errorMessage;
  final String triggeredBy;
  final DateTime createdAtUtc;

  const CloudBackupRecordDto({
    required this.id,
    required this.fileName,
    this.driveFileId,
    required this.sha256Hash,
    required this.encryptedSizeBytes,
    required this.retentionTier,
    required this.status,
    this.errorMessage,
    required this.triggeredBy,
    required this.createdAtUtc,
  });

  String get shortSha256 =>
      sha256Hash.length <= 12 ? sha256Hash : '${sha256Hash.substring(0, 12)}…';

  factory CloudBackupRecordDto.fromJson(Map<String, dynamic> json) {
    return CloudBackupRecordDto(
      id: (json['id'] as num?)?.toInt() ?? 0,
      fileName: json['fileName'] as String? ?? '',
      driveFileId: json['driveFileId'] as String?,
      sha256Hash: json['sha256Hash'] as String? ?? '',
      encryptedSizeBytes: (json['encryptedSizeBytes'] as num?)?.toInt() ?? 0,
      retentionTier: json['retentionTier'] as String? ?? 'Daily',
      status: json['status'] as String? ?? 'Success',
      errorMessage: json['errorMessage'] as String?,
      triggeredBy: json['triggeredBy'] as String? ?? 'Manual',
      createdAtUtc:
          DateTime.tryParse(json['createdAtUtc'] as String? ?? '') ??
              DateTime.now().toUtc(),
    );
  }
}

class CloudBackupOAuthStartDto {
  final String authorizationUrl;

  const CloudBackupOAuthStartDto({required this.authorizationUrl});

  factory CloudBackupOAuthStartDto.fromJson(Map<String, dynamic> json) {
    return CloudBackupOAuthStartDto(
      authorizationUrl: json['authorizationUrl'] as String? ?? '',
    );
  }
}

class CloudBackupRestoreResultDto {
  final int recordId;
  final String restoredFile;
  final String safetyBackupFile;
  final bool sha256Verified;

  const CloudBackupRestoreResultDto({
    required this.recordId,
    required this.restoredFile,
    required this.safetyBackupFile,
    required this.sha256Verified,
  });

  factory CloudBackupRestoreResultDto.fromJson(Map<String, dynamic> json) {
    return CloudBackupRestoreResultDto(
      recordId: (json['recordId'] as num?)?.toInt() ?? 0,
      restoredFile: json['restoredFile'] as String? ?? '',
      safetyBackupFile: json['safetyBackupFile'] as String? ?? '',
      sha256Verified: json['sha256Verified'] as bool? ?? false,
    );
  }
}

class CloudBackupSyncCheckDto {
  final String status;
  final bool isConnected;
  final bool updateAvailable;
  final bool hasConflict;
  final String? conflictReason;
  final int pendingUploadCount;
  final String? driveFileId;
  final String? backupId;
  final String? sourceDeviceId;
  final String? fileName;
  final int? sizeBytes;
  final DateTime? backupCreatedAtUtc;
  final DateTime? localLastBackupAtUtc;
  final String? message;

  const CloudBackupSyncCheckDto({
    this.status = 'UpToDate',
    this.isConnected = false,
    this.updateAvailable = false,
    this.hasConflict = false,
    this.conflictReason,
    this.pendingUploadCount = 0,
    this.driveFileId,
    this.backupId,
    this.sourceDeviceId,
    this.fileName,
    this.sizeBytes,
    this.backupCreatedAtUtc,
    this.localLastBackupAtUtc,
    this.message,
  });

  factory CloudBackupSyncCheckDto.fromJson(Map<String, dynamic> json) {
    return CloudBackupSyncCheckDto(
      status: json['status'] as String? ?? 'UpToDate',
      isConnected: json['isConnected'] as bool? ?? false,
      updateAvailable: json['updateAvailable'] as bool? ?? false,
      hasConflict: json['hasConflict'] as bool? ?? false,
      conflictReason: json['conflictReason'] as String?,
      pendingUploadCount: (json['pendingUploadCount'] as num?)?.toInt() ?? 0,
      driveFileId: json['driveFileId'] as String?,
      backupId: json['backupId'] as String?,
      sourceDeviceId: json['sourceDeviceId'] as String?,
      fileName: json['fileName'] as String?,
      sizeBytes: (json['sizeBytes'] as num?)?.toInt(),
      backupCreatedAtUtc: json['backupCreatedAtUtc'] is String
          ? DateTime.tryParse(json['backupCreatedAtUtc'] as String)
          : null,
      localLastBackupAtUtc: json['localLastBackupAtUtc'] is String
          ? DateTime.tryParse(json['localLastBackupAtUtc'] as String)
          : null,
      message: json['message'] as String?,
    );
  }
}

class WorkspaceKeyStatusDto {
  final bool isConfigured;
  final String workspaceId;
  final String deviceId;
  final String? generatedRecoveryKeyBase64;
  final String message;

  const WorkspaceKeyStatusDto({
    this.isConfigured = false,
    this.workspaceId = '',
    this.deviceId = '',
    this.generatedRecoveryKeyBase64,
    this.message = '',
  });

  factory WorkspaceKeyStatusDto.fromJson(Map<String, dynamic> json) {
    return WorkspaceKeyStatusDto(
      isConfigured: json['isConfigured'] as bool? ?? false,
      workspaceId: json['workspaceId'] as String? ?? '',
      deviceId: json['deviceId'] as String? ?? '',
      generatedRecoveryKeyBase64:
          json['generatedRecoveryKeyBase64'] as String?,
      message: json['message'] as String? ?? '',
    );
  }
}

class CloudBackupShutdownResultDto {
  final String status;
  final bool uploadedToCloud;
  final bool queuedOffline;
  final String? fileName;
  final int pendingUploadCount;
  final String? message;

  const CloudBackupShutdownResultDto({
    this.status = 'Skipped',
    this.uploadedToCloud = false,
    this.queuedOffline = false,
    this.fileName,
    this.pendingUploadCount = 0,
    this.message,
  });

  factory CloudBackupShutdownResultDto.fromJson(Map<String, dynamic> json) {
    return CloudBackupShutdownResultDto(
      status: json['status'] as String? ?? 'Skipped',
      uploadedToCloud: json['uploadedToCloud'] as bool? ?? false,
      queuedOffline: json['queuedOffline'] as bool? ?? false,
      fileName: json['fileName'] as String?,
      pendingUploadCount: (json['pendingUploadCount'] as num?)?.toInt() ?? 0,
      message: json['message'] as String?,
    );
  }
}
