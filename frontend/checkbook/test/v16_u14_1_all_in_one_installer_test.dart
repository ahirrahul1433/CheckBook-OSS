import 'package:checkbook/core/network/api_url_resolver.dart';
import 'package:checkbook/core/services/app_update_service.dart';
import 'package:checkbook/core/services/local_engine_supervisor.dart';
import 'package:flutter_test/flutter_test.dart';

void main() {
  group('v1.6-U14.1 All-in-One Windows Installer & Fail-Closed Updater', () {
    test('ApiUrlResolver defaults to bundled local engine on Windows Release', () {
      final res = ApiUrlResolver.resolve(
        isWeb: false,
        isRelease: true,
        platform: AppTargetPlatform.windows,
        hasBundledLocalEngine: true,
      );

      expect(res.baseUrl, 'http://127.0.0.1:5062/api/');
      expect(res.requiresConfiguration, isFalse);
      expect(res.source, 'bundled_local_engine');
    });

    test('ApiUrlResolver still respects storedServerUrl over bundled engine', () {
      final res = ApiUrlResolver.resolve(
        isWeb: false,
        isRelease: true,
        platform: AppTargetPlatform.windows,
        storedServerUrl: 'http://192.168.1.25:5062/api/',
        hasBundledLocalEngine: true,
      );

      expect(res.baseUrl, 'http://192.168.1.25:5062/api/');
      expect(res.source, 'persisted');
    });

    test('LocalEngineSupervisor safely no-ops when not bundled in test env', () async {
      expect(LocalEngineSupervisor.instance.hasBundledEngine, isFalse);
      await LocalEngineSupervisor.instance.ensureStarted();
      await LocalEngineSupervisor.instance.shutdown();
      expect(LocalEngineSupervisor.instance.isRunning, isFalse);
    });

    test('AppUpdateService.validateSha256Match fails closed on missing/bad hash', () {
      const validHash =
          '0e826c1a89861d42ebd2cbbb39a98a6ee500e5a4777851b28649351813a9dd96';
      const otherHash =
          'ffffffffffffffffffffffffffffffffffffffffffffffffffffffffffffffff';

      expect(
        AppUpdateService.validateSha256Match(
          expectedHeader: null,
          actualHash: validHash,
          processExitCode: 0,
        ),
        isNotNull,
      );
      expect(
        AppUpdateService.validateSha256Match(
          expectedHeader: 'not-a-hash',
          actualHash: validHash,
          processExitCode: 0,
        ),
        isNotNull,
      );
      expect(
        AppUpdateService.validateSha256Match(
          expectedHeader: validHash,
          actualHash: validHash,
          processExitCode: 1,
        ),
        isNotNull,
      );
      expect(
        AppUpdateService.validateSha256Match(
          expectedHeader: validHash,
          actualHash: otherHash,
          processExitCode: 0,
        ),
        contains('verification failed'),
      );
      expect(
        AppUpdateService.validateSha256Match(
          expectedHeader: validHash.toUpperCase(),
          actualHash: validHash,
          processExitCode: 0,
        ),
        isNull,
      );
    });
  });
}