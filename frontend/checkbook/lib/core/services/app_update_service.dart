import 'dart:io';

import 'package:dio/dio.dart';
import 'package:flutter/foundation.dart';
import 'package:flutter_riverpod/flutter_riverpod.dart';

import '../constants/app_version.dart';
import '../network/dio_client.dart';
import 'local_engine_supervisor.dart';

class AppUpdateInfo {
  const AppUpdateInfo({
    required this.latestVersion,
    required this.buildNumber,
    required this.minSupportedVersion,
    required this.releaseNotes,
    required this.windowsDownloadUrl,
    this.directDownloadAvailable = false,
  });

  final String latestVersion;
  final int buildNumber;
  final String minSupportedVersion;
  final String releaseNotes;
  final String windowsDownloadUrl;
  final bool directDownloadAvailable;

  bool get hasUpdate => buildNumber > kAppBuildNumber;

  factory AppUpdateInfo.fromJson(Map<String, dynamic> json) {
    final rawBuild = json['buildNumber'];
    final buildNumber = rawBuild is int
        ? rawBuild
        : int.tryParse(rawBuild?.toString() ?? '') ?? kAppBuildNumber;

    final rawDirect = json['directDownloadAvailable'];
    final directDownloadAvailable = rawDirect is bool
        ? rawDirect
        : rawDirect?.toString().toLowerCase() == 'true';

    return AppUpdateInfo(
      latestVersion: (json['latestVersion'] ?? kAppVersion).toString(),
      buildNumber: buildNumber,
      minSupportedVersion: (json['minSupportedVersion'] ?? kAppVersion)
          .toString(),
      releaseNotes: (json['releaseNotes'] ?? '').toString(),
      windowsDownloadUrl:
          (json['windowsDownloadUrl'] ??
                  'https://github.com/ahirrahul1433/CheckBook-OSS/releases/latest')
              .toString(),
      directDownloadAvailable: directDownloadAvailable,
    );
  }
}

class AppUpdateService {
  AppUpdateService(this._dio);

  static const _cloudVersionUrl =
      'https://checkbook-erp.onrender.com/api/app/version';
  static const _cloudDownloadUrl =
      'https://checkbook-erp.onrender.com/api/app/download-installer';

  final Dio _dio;

  static bool get isWindowsDesktop => !kIsWeb && Platform.isWindows;

  bool get _usesLoopbackApi {
    final host = Uri.tryParse(_dio.options.baseUrl)?.host.toLowerCase();
    return host == 'localhost' || host == '127.0.0.1' || host == '::1';
  }

  Future<AppUpdateInfo?> fetchLatestVersion() async {
    try {
      final response = _usesLoopbackApi
          ? await _dio.get<dynamic>(
              _cloudVersionUrl,
              options: Options(
                receiveTimeout: const Duration(seconds: 45),
                sendTimeout: const Duration(seconds: 45),
              ),
            )
          : await _dio.get<dynamic>(
              'app/version',
              options: Options(
                receiveTimeout: const Duration(seconds: 45),
                sendTimeout: const Duration(seconds: 45),
              ),
            );
      final data = response.data;
      if (data is Map<String, dynamic>) {
        return AppUpdateInfo.fromJson(data);
      }
      if (data is Map) {
        return AppUpdateInfo.fromJson(Map<String, dynamic>.from(data));
      }
      return null;
    } catch (_) {
      return null;
    }
  }

  /// Downloads the Windows installer directly via the backend proxy and
  /// launches it detached so the app can exit for an in-place Inno Setup upgrade.
  Future<bool> downloadAndLaunchInstaller(
    AppUpdateInfo info, {
    void Function(int received, int total)? onProgress,
  }) async {
    if (!isWindowsDesktop) {
      return false;
    }

    final safeVersion = info.latestVersion.replaceAll(
      RegExp(r'[^0-9A-Za-z.\-_]'),
      '',
    );
    final fileName =
        'CheckBook_Setup_v${safeVersion.isEmpty ? 'latest' : safeVersion}.exe';
    final sep = Platform.pathSeparator;
    final savePath = '${Directory.systemTemp.path}$sep$fileName';
    final targetFile = File(savePath);
    if (await targetFile.exists()) {
      await targetFile.delete();
    }

    final response = await _dio.download(
      _usesLoopbackApi ? _cloudDownloadUrl : 'app/download-installer',
      savePath,
      onReceiveProgress: onProgress,
      options: Options(
        sendTimeout: const Duration(seconds: 15),
        receiveTimeout: const Duration(minutes: 5),
        responseType: ResponseType.stream,
      ),
    );

    if (!await targetFile.exists() || await targetFile.length() < 64) {
      throw Exception('Downloaded installer file is empty or incomplete.');
    }

    // Verify Windows PE "MZ" magic header
    final header = await targetFile.openRead(0, 2).first;
    if (header.length < 2 || header[0] != 0x4D || header[1] != 0x5A) {
      throw Exception('Downloaded file is not a valid Windows installer.');
    }

    // Fail-closed SHA-256 verification (mandatory for Windows installer updates)
    final expectedSha256 = response.headers
        .value('x-file-sha256')
        ?.trim()
        .toLowerCase();
    final result = await Process.run('powershell', [
      '-NoProfile',
      '-Command',
      "(Get-FileHash -Path '${savePath.replaceAll("'", "''")}' -Algorithm SHA256).Hash.ToLowerInvariant()",
    ]);
    final shaError = validateSha256Match(
      expectedHeader: expectedSha256,
      actualHash: result.stdout.toString(),
      processExitCode: result.exitCode,
    );
    if (shaError != null) {
      if (await targetFile.exists()) {
        await targetFile.delete();
      }
      throw Exception(shaError);
    }

    // Stop bundled local engine so Inno Setup can upgrade backend/pgsql cleanly
    await LocalEngineSupervisor.instance.shutdown();

    await Process.start(savePath, const [], mode: ProcessStartMode.detached);
    return true;
  }

  static final RegExp _sha256HexPattern = RegExp(r'^[0-9a-f]{64}$');

  static bool isValidSha256Hex(String? value) {
    if (value == null) return false;
    return _sha256HexPattern.hasMatch(value.trim().toLowerCase());
  }

  /// Returns null on valid exact SHA-256 match, or an error message if verification fails.
  static String? validateSha256Match({
    required String? expectedHeader,
    required String? actualHash,
    required int processExitCode,
  }) {
    if (!isValidSha256Hex(expectedHeader)) {
      return 'Installer SHA-256 checksum header is missing or invalid.';
    }
    if (processExitCode != 0 || !isValidSha256Hex(actualHash)) {
      return 'Unable to compute local SHA-256 checksum for downloaded installer.';
    }
    if (actualHash!.trim().toLowerCase() !=
        expectedHeader!.trim().toLowerCase()) {
      return 'Installer SHA-256 verification failed.';
    }
    return null;
  }
}

final appUpdateServiceProvider = Provider<AppUpdateService>((ref) {
  return AppUpdateService(ref.watch(dioProvider));
});

class AppUpdateNotifier extends AsyncNotifier<AppUpdateInfo?> {
  @override
  Future<AppUpdateInfo?> build() async {
    return ref.read(appUpdateServiceProvider).fetchLatestVersion();
  }

  Future<AppUpdateInfo?> checkForUpdates() async {
    state = const AsyncLoading();
    final info = await ref.read(appUpdateServiceProvider).fetchLatestVersion();
    if (!ref.mounted) return info;
    state = AsyncData(info);
    return info;
  }
}

final appUpdateProvider =
    AsyncNotifierProvider<AppUpdateNotifier, AppUpdateInfo?>(
      AppUpdateNotifier.new,
    );
