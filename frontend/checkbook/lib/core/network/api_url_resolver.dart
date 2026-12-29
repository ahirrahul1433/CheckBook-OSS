import 'package:flutter/foundation.dart';

enum AppTargetPlatform {
  web,
  windows,
  android,
  macos,
  linux,
  ios,
  fuchsia,
}

AppTargetPlatform currentAppTargetPlatform() {
  if (kIsWeb) return AppTargetPlatform.web;
  return switch (defaultTargetPlatform) {
    TargetPlatform.android => AppTargetPlatform.android,
    TargetPlatform.windows => AppTargetPlatform.windows,
    TargetPlatform.macOS => AppTargetPlatform.macos,
    TargetPlatform.linux => AppTargetPlatform.linux,
    TargetPlatform.iOS => AppTargetPlatform.ios,
    TargetPlatform.fuchsia => AppTargetPlatform.fuchsia,
  };
}

class ApiUrlResolution {
  final String? baseUrl;
  final bool isSameOriginWeb;
  final bool requiresConfiguration;
  final String source;

  const ApiUrlResolution({
    required this.baseUrl,
    required this.isSameOriginWeb,
    required this.requiresConfiguration,
    required this.source,
  });
}

class ApiUrlResolver {
  static const String defaultLocalDevBaseUrl = 'http://localhost:5062/api/';
  static const String androidEmulatorDevBaseUrl = 'http://10.0.2.2:5062/api/';

  static bool _isLoopbackOrPrivateLanHost(String host) {
    final normalizedHost =
        host.trim().toLowerCase().replaceAll('[', '').replaceAll(']', '');
    if (normalizedHost == 'localhost' ||
        normalizedHost == '127.0.0.1' ||
        normalizedHost == '10.0.2.2' ||
        normalizedHost == '::1') {
      return true;
    }

    final parts = normalizedHost.split('.');
    if (parts.length != 4) return false;
    final octets = <int>[];
    for (final part in parts) {
      final value = int.tryParse(part);
      if (value == null || value < 0 || value > 255) return false;
      octets.add(value);
    }

    // RFC1918 private IPv4 LAN ranges: 10.0.0.0/8, 172.16.0.0/12, 192.168.0.0/16
    if (octets[0] == 10) return true;
    if (octets[0] == 172 && octets[1] >= 16 && octets[1] <= 31) return true;
    if (octets[0] == 192 && octets[1] == 168) return true;
    return false;
  }

  static String normalizeAndValidate(
    String rawUrl, {
    bool allowCleartextRemote = !kReleaseMode,
  }) {
    final trimmed = rawUrl.trim();
    if (trimmed.isEmpty) {
      throw const FormatException('Server URL cannot be empty.');
    }

    final uri = Uri.tryParse(trimmed);
    if (uri == null ||
        !uri.hasScheme ||
        (uri.scheme != 'http' && uri.scheme != 'https') ||
        uri.host.trim().isEmpty) {
      throw const FormatException(
        'Enter a valid http:// or https:// URL (e.g. https://your-app.onrender.com/api/).',
      );
    }

    if (uri.userInfo.isNotEmpty) {
      throw const FormatException('Server URL must not include embedded credentials.');
    }

    if (uri.hasQuery || uri.hasFragment) {
      throw const FormatException('Server URL must not include query parameters or fragments.');
    }

    if (uri.scheme == 'http' &&
        !allowCleartextRemote &&
        !_isLoopbackOrPrivateLanHost(uri.host)) {
      throw const FormatException(
        'Remote production URLs must use https:// (http:// is allowed only for localhost or private office LAN IPs).',
      );
    }

    final normalized = uri.toString();
    return normalized.endsWith('/') ? normalized : '$normalized/';
  }

  static String? tryNormalize(
    String? rawUrl, {
    bool allowCleartextRemote = !kReleaseMode,
  }) {
    if (rawUrl == null || rawUrl.trim().isEmpty) return null;
    try {
      return normalizeAndValidate(
        rawUrl,
        allowCleartextRemote: allowCleartextRemote,
      );
    } on FormatException {
      return null;
    }
  }

  static ApiUrlResolution resolve({
    required bool isWeb,
    required bool isRelease,
    required AppTargetPlatform platform,
    Uri? browserUri,
    String? compileTimeApiBaseUrl,
    String? storedServerUrl,
    bool isAndroidEmulator = false,
    bool hasBundledLocalEngine = false,
  }) {
    // 1. Explicit --dart-define=API_BASE_URL=...
    final buildTimeUrl = compileTimeApiBaseUrl?.trim();
    if (buildTimeUrl != null && buildTimeUrl.isNotEmpty) {
      final normalized = normalizeAndValidate(
        buildTimeUrl,
        allowCleartextRemote: !isRelease,
      );
      return ApiUrlResolution(
        baseUrl: normalized,
        isSameOriginWeb: false,
        requiresConfiguration: false,
        source: 'dart_define',
      );
    }

    // 2. Web platform: same-origin in production or when served on :5062/:80/:443,
    // and localhost:5062 when served on another local port (e.g. :5173 or :8080 release preview)
    if (isWeb) {
      if (browserUri != null &&
          (browserUri.host == 'localhost' || browserUri.host == '127.0.0.1') &&
          browserUri.port != 5062 &&
          browserUri.port != 80 &&
          browserUri.port != 443) {
        return ApiUrlResolution(
          baseUrl: 'http://${browserUri.host}:5062/api/',
          isSameOriginWeb: false,
          requiresConfiguration: false,
          source: 'web_local_dev',
        );
      }

      if (browserUri != null && browserUri.hasScheme && browserUri.host.isNotEmpty) {
        return ApiUrlResolution(
          baseUrl: browserUri.resolve('/api/').toString(),
          isSameOriginWeb: true,
          requiresConfiguration: false,
          source: 'web_same_origin',
        );
      }

      return const ApiUrlResolution(
        baseUrl: '/api/',
        isSameOriginWeb: true,
        requiresConfiguration: false,
        source: 'web_same_origin',
      );
    }

    // 3. Persisted user-selected server URL on native clients
    final normalizedStored = tryNormalize(
      storedServerUrl,
      allowCleartextRemote: !isRelease,
    );
    if (normalizedStored != null) {
      return ApiUrlResolution(
        baseUrl: normalizedStored,
        isSameOriginWeb: false,
        requiresConfiguration: false,
        source: 'persisted',
      );
    }

    // 3b. All-in-One Windows desktop installer defaults to bundled local API engine
    if (platform == AppTargetPlatform.windows && hasBundledLocalEngine) {
      return const ApiUrlResolution(
        baseUrl: 'http://127.0.0.1:5062/api/',
        isSameOriginWeb: false,
        requiresConfiguration: false,
        source: 'bundled_local_engine',
      );
    }

    // 4. Platform-specific development defaults
    if (!isRelease) {
      if (platform == AppTargetPlatform.windows ||
          platform == AppTargetPlatform.linux ||
          platform == AppTargetPlatform.macos) {
        return const ApiUrlResolution(
          baseUrl: defaultLocalDevBaseUrl,
          isSameOriginWeb: false,
          requiresConfiguration: false,
          source: 'windows_dev',
        );
      }

      if (platform == AppTargetPlatform.android && isAndroidEmulator) {
        return const ApiUrlResolution(
          baseUrl: androidEmulatorDevBaseUrl,
          isSameOriginWeb: false,
          requiresConfiguration: false,
          source: 'android_emulator_dev',
        );
      }
    }

    // Physical Android or Release native build without configured server must prompt explicitly.
    return const ApiUrlResolution(
      baseUrl: null,
      isSameOriginWeb: false,
      requiresConfiguration: true,
      source: 'unconfigured',
    );
  }
}
