import 'dart:async';
import 'dart:convert';
import 'package:dio/dio.dart';
import 'package:material_ui/material_ui.dart';
import 'package:flutter_riverpod/flutter_riverpod.dart';
import 'package:flutter_test/flutter_test.dart';
import 'package:checkbook/core/network/api_url_resolver.dart';
import 'package:checkbook/core/network/dio_client.dart';
import 'package:checkbook/core/storage/secure_storage.dart';
import 'package:checkbook/core/storage/server_config_storage.dart';
import 'package:checkbook/features/auth/presentation/auth_notifier.dart';
import 'package:checkbook/features/auth/presentation/login_screen.dart';

class _InMemoryServerConfigStorage extends ServerConfigStorage {
  String? savedUrl;

  @override
  Future<String?> getServerUrl() async => savedUrl;

  @override
  Future<void> saveServerUrl(String url) async {
    savedUrl = url;
  }

  @override
  Future<void> clearServerUrl() async {
    savedUrl = null;
  }
}

class _DelayedServerConfigStorage extends ServerConfigStorage {
  _DelayedServerConfigStorage(this.savedUrl, this.delay);

  final String? savedUrl;
  final Duration delay;

  @override
  Future<String?> getServerUrl() async {
    await Future<void>.delayed(delay);
    return savedUrl;
  }

  @override
  Future<void> saveServerUrl(String url) async {}

  @override
  Future<void> clearServerUrl() async {}
}

class _RecordingAdapter implements HttpClientAdapter {
  final List<RequestOptions> requests = [];

  @override
  void close({bool force = false}) {}

  @override
  Future<ResponseBody> fetch(
    RequestOptions options,
    Stream<List<int>>? requestStream,
    Future<void>? cancelFuture,
  ) async {
    requests.add(options);
    return ResponseBody.fromString(
      '[{"id":1,"companyName":"Demo Traders"}]',
      200,
      headers: {
        Headers.contentTypeHeader: [Headers.jsonContentType],
      },
    );
  }
}

String _makeTestJwt() {
  final header = base64Url.encode(utf8.encode('{"alg":"HS256","typ":"JWT"}')).replaceAll('=', '');
  final payload = base64Url
      .encode(utf8.encode('{"sub":"1","unique_name":"admin","role":"Admin","exp":4102444800}'))
      .replaceAll('=', '');
  return '$header.$payload.sig';
}

class _FakeSecureStorage extends SecureStorage {
  String? token;

  @override
  Future<String?> getToken() async => token;

  @override
  Future<void> saveToken(String token) async {
    this.token = token;
  }

  @override
  Future<void> deleteToken() async {
    token = null;
  }
}

void main() {
  group('ApiUrlResolver unit tests', () {
    test('Production Web uses same-origin /api/ and hides server settings', () {
      final res = ApiUrlResolver.resolve(
        isWeb: true,
        isRelease: true,
        platform: AppTargetPlatform.web,
        browserUri: Uri.parse('https://checkbook.onrender.com/login'),
      );

      expect(res.baseUrl, 'https://checkbook.onrender.com/api/');
      expect(res.isSameOriginWeb, isTrue);
      expect(res.requiresConfiguration, isFalse);
      expect(res.source, 'web_same_origin');
    });

    test('Local Web dev on localhost:5173 resolves http://localhost:5062/api/', () {
      final res = ApiUrlResolver.resolve(
        isWeb: true,
        isRelease: false,
        platform: AppTargetPlatform.web,
        browserUri: Uri.parse('http://localhost:5173/#/login'),
      );

      expect(res.baseUrl, 'http://localhost:5062/api/');
      expect(res.isSameOriginWeb, isFalse);
      expect(res.requiresConfiguration, isFalse);
      expect(res.source, 'web_local_dev');
    });

    test('Local Web release preview on 127.0.0.1:8080 resolves http://127.0.0.1:5062/api/', () {
      final res = ApiUrlResolver.resolve(
        isWeb: true,
        isRelease: true,
        platform: AppTargetPlatform.web,
        browserUri: Uri.parse('http://127.0.0.1:8080/#/login'),
      );

      expect(res.baseUrl, 'http://127.0.0.1:5062/api/');
      expect(res.isSameOriginWeb, isFalse);
      expect(res.requiresConfiguration, isFalse);
      expect(res.source, 'web_local_dev');
    });

    test('Local Web hosted by API on localhost:5062 uses same-origin /api/', () {
      final res = ApiUrlResolver.resolve(
        isWeb: true,
        isRelease: true,
        platform: AppTargetPlatform.web,
        browserUri: Uri.parse('http://localhost:5062/#/login'),
      );

      expect(res.baseUrl, 'http://localhost:5062/api/');
      expect(res.isSameOriginWeb, isTrue);
      expect(res.requiresConfiguration, isFalse);
      expect(res.source, 'web_same_origin');
    });

    test('Custom compile-time API_BASE_URL overrides defaults and normalizes trailing slash', () {
      final res = ApiUrlResolver.resolve(
        isWeb: false,
        isRelease: true,
        platform: AppTargetPlatform.windows,
        compileTimeApiBaseUrl: 'https://custom-erp.example.com/api',
        storedServerUrl: 'https://other.example.com/api/',
      );

      expect(res.baseUrl, 'https://custom-erp.example.com/api/');
      expect(res.requiresConfiguration, isFalse);
      expect(res.source, 'dart_define');
    });

    test('Windows development defaults to http://localhost:5062/api/', () {
      final res = ApiUrlResolver.resolve(
        isWeb: false,
        isRelease: false,
        platform: AppTargetPlatform.windows,
      );

      expect(res.baseUrl, 'http://localhost:5062/api/');
      expect(res.requiresConfiguration, isFalse);
      expect(res.source, 'windows_dev');
    });

    test('Android Emulator development defaults to http://10.0.2.2:5062/api/', () {
      final res = ApiUrlResolver.resolve(
        isWeb: false,
        isRelease: false,
        platform: AppTargetPlatform.android,
        isAndroidEmulator: true,
      );

      expect(res.baseUrl, 'http://10.0.2.2:5062/api/');
      expect(res.requiresConfiguration, isFalse);
      expect(res.source, 'android_emulator_dev');
    });

    test('Physical Android without configured server requires explicit configuration', () {
      final res = ApiUrlResolver.resolve(
        isWeb: false,
        isRelease: false,
        platform: AppTargetPlatform.android,
        isAndroidEmulator: false,
      );

      expect(res.baseUrl, isNull);
      expect(res.requiresConfiguration, isTrue);
      expect(res.source, 'unconfigured');
    });

    test('Persisted custom server URL is used on native clients and normalized', () {
      final res = ApiUrlResolver.resolve(
        isWeb: false,
        isRelease: true,
        platform: AppTargetPlatform.android,
        storedServerUrl: 'https://checkbook.onrender.com/api',
      );

      expect(res.baseUrl, 'https://checkbook.onrender.com/api/');
      expect(res.requiresConfiguration, isFalse);
      expect(res.source, 'persisted');
    });

    test('Invalid URLs are rejected with FormatException', () {
      expect(() => ApiUrlResolver.normalizeAndValidate(''), throwsFormatException);
      expect(() => ApiUrlResolver.normalizeAndValidate('not-a-url'), throwsFormatException);
      expect(() => ApiUrlResolver.normalizeAndValidate('ftp://example.com/api'), throwsFormatException);
      expect(() => ApiUrlResolver.normalizeAndValidate('https://user:pass@example.com/api'), throwsFormatException);
      expect(() => ApiUrlResolver.normalizeAndValidate('https://example.com/api?foo=bar'), throwsFormatException);
    });
  });

  group('Server URL persistence & Dio reconfiguration', () {
    testWidgets('Saving server URL persists, updates dioProvider, and preserves auth interceptor',
        (WidgetTester tester) async {
      final serverStorage = _InMemoryServerConfigStorage();
      final secureStorage = _FakeSecureStorage()..token = 'jwt-test-token';

      late ProviderContainer container;
      await tester.pumpWidget(
        ProviderScope(
          overrides: [
            serverConfigStorageProvider.overrideWithValue(serverStorage),
            secureStorageProvider.overrideWithValue(secureStorage),
          ],
          child: Consumer(
            builder: (context, ref, _) {
              container = ProviderScope.containerOf(context);
              return const MaterialApp(home: LoginScreen());
            },
          ),
        ),
      );
      await tester.pumpAndSettle();

      // Gear icon is visible on non-same-origin LoginScreen
      final gearButton = find.byKey(const Key('server_settings_button'));
      expect(gearButton, findsOneWidget);

      await tester.tap(gearButton);
      await tester.pumpAndSettle();

      await tester.enterText(
        find.byKey(const Key('server_url_field')),
        'https://checkbook-demo.example.com/api',
      );
      await tester.tap(find.byKey(const Key('save_server_url_button')));
      await tester.pumpAndSettle();

      expect(serverStorage.savedUrl, 'https://checkbook-demo.example.com/api/');
      final updatedDio = container.read(dioProvider);
      expect(updatedDio.options.baseUrl, 'https://checkbook-demo.example.com/api/');
      // Auth interceptor + logger/config interceptor remain attached
      expect(updatedDio.interceptors.length, greaterThanOrEqualTo(1));
    });

    test('Persisted server URL is restored into dioProvider after app restart', () async {
      final serverStorage = _InMemoryServerConfigStorage()
        ..savedUrl = 'https://checkbook-demo.example.com/api/';
      final secureStorage = _FakeSecureStorage()..token = 'jwt-test-token';

      final restartContainer = ProviderContainer(
        overrides: [
          serverConfigStorageProvider.overrideWithValue(serverStorage),
          secureStorageProvider.overrideWithValue(secureStorage),
        ],
      );
      addTearDown(restartContainer.dispose);

      restartContainer.read(serverConfigProvider);
      await Future<void>.delayed(const Duration(milliseconds: 10));
      expect(
        restartContainer.read(dioProvider).options.baseUrl,
        'https://checkbook-demo.example.com/api/',
      );
    });

    test('Cold-start with delayed ServerConfigStorage.getServerUrl() and persisted JWT awaits ensureLoaded() and hits persisted URL',
        () async {
      final serverStorage = _DelayedServerConfigStorage(
        'https://checkbook-demo.example.com/api/',
        const Duration(milliseconds: 50),
      );
      final secureStorage = _FakeSecureStorage()..token = _makeTestJwt();
      final adapter = _RecordingAdapter();

      final container = ProviderContainer(
        overrides: [
          serverConfigStorageProvider.overrideWithValue(serverStorage),
          secureStorageProvider.overrideWithValue(secureStorage),
        ],
      );
      addTearDown(container.dispose);

      // Attach recording adapter to initial and rebuilt Dio instances.
      container.listen<Dio>(
        dioProvider,
        (prev, next) {
          next.httpClientAdapter = adapter;
        },
        fireImmediately: true,
      );

      // Kick off cold-start session initialization while serverConfig is still loading.
      expect(container.read(serverConfigProvider).isLoaded, isFalse);
      container.read(authNotifierProvider);

      // Also fire an immediate request on the pre-loaded Dio instance to verify onRequest awaits ensureLoaded().
      final initialDio = container.read(dioProvider);
      await initialDio.get('User/authorized-companies');

      // Wait for AuthNotifier._initializeSession() to complete fetchAuthorizedCompanies().
      for (var i = 0; i < 40; i++) {
        if (container.read(authNotifierProvider).authorizedCompanies != null) {
          break;
        }
        await Future<void>.delayed(const Duration(milliseconds: 15));
      }

      final authState = container.read(authNotifierProvider);
      expect(authState.companySelectionError, isNull);
      expect(authState.authorizedCompanies, hasLength(1));
      expect(authState.authorizedCompanies!.first.companyName, 'Demo Traders');

      expect(adapter.requests.length, greaterThanOrEqualTo(2));
      for (final req in adapter.requests) {
        expect(req.uri.toString(),
            'https://checkbook-demo.example.com/api/User/authorized-companies');
        expect(req.uri.host, isNot('unconfigured.invalid'));
      }
    });
  });
}
