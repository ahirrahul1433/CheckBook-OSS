import 'package:checkbook/app/theme/theme.dart';
import 'package:checkbook/features/auth/domain/auth_models.dart';
import 'package:checkbook/features/auth/presentation/auth_notifier.dart';
import 'package:checkbook/features/dashboard/domain/dashboard_models.dart';
import 'package:checkbook/features/dashboard/presentation/dashboard_controller.dart';
import 'package:checkbook/features/dashboard/presentation/dashboard_screen.dart';
import 'package:checkbook/features/settings/data/cloud_backup_repository.dart';
import 'package:checkbook/features/settings/domain/cloud_backup_models.dart';
import 'package:checkbook/features/settings/presentation/widgets/google_drive_backup_card.dart';
import 'package:dio/dio.dart';
import 'package:flutter_riverpod/flutter_riverpod.dart';
import 'package:flutter_test/flutter_test.dart';
import 'package:material_ui/material_ui.dart';

class _FakeAuthNotifier extends AuthNotifier {
  _FakeAuthNotifier(this._role);
  final String _role;

  @override
  AuthState build() {
    return AuthState(
      status: AuthStatus.authenticated,
      user: LoginResponse(
        message: 'ok',
        token: 'tok',
        userId: 1,
        companyId: 1,
        fullName: 'Test User',
        userName: 'tester',
        role: _role,
      ),
      activeContext: CompanyContextResponse(
        company: AuthorizedCompany(id: 1, companyName: 'Demo Traders'),
        financialYear: {'id': 1, 'yearName': 'Apr 2026 - Mar 2027'},
        accessMode: 'ReadWrite',
      ),
    );
  }
}

class _FakeCloudBackupRepository extends CloudBackupRepository {
  _FakeCloudBackupRepository({
    required this.status,
    this.history = const [],
  }) : super(Dio());

  CloudBackupStatusDto status;
  List<CloudBackupRecordDto> history;

  bool startOAuthCalled = false;
  bool runBackupCalled = false;
  bool disconnectCalled = false;
  int? restoredRecordId;
  bool? restoreConfirmed;

  @override
  Future<CloudBackupStatusDto> getStatus() async => status;

  @override
  Future<List<CloudBackupRecordDto>> getHistory({int limit = 100}) async =>
      List.of(history);

  @override
  Future<CloudBackupOAuthStartDto> startOAuth() async {
    startOAuthCalled = true;
    return const CloudBackupOAuthStartDto(
      authorizationUrl:
          'https://accounts.google.com/o/oauth2/v2/auth?client_id=test&state=abc',
    );
  }

  @override
  Future<CloudBackupRecordDto> runBackup() async {
    runBackupCalled = true;
    final rec = CloudBackupRecordDto(
      id: 99,
      fileName: 'CheckBook_2026-12-08_234500.cbk.enc',
      driveFileId: 'drv-99',
      sha256Hash: 'a1b2c3d4e5f607080910111213141516',
      encryptedSizeBytes: 2048576,
      retentionTier: 'Daily',
      status: 'Success',
      triggeredBy: 'Manual',
      createdAtUtc: DateTime.utc(2026, 12, 8, 18, 15),
    );
    history = [rec, ...history];
    return rec;
  }

  @override
  Future<void> disconnect() async {
    disconnectCalled = true;
    status = const CloudBackupStatusDto(isConnected: false);
  }

  @override
  Future<CloudBackupRestoreResultDto> restoreBackup(
    int recordId, {
    required bool confirmOverwrite,
  }) async {
    restoredRecordId = recordId;
    restoreConfirmed = confirmOverwrite;
    return CloudBackupRestoreResultDto(
      recordId: recordId,
      restoredFile: 'CheckBook_2026-12-08_234500.cbk.enc',
      safetyBackupFile: 'ALL/PreRestore/ALL-PreRestore-20261208.zip',
      sha256Verified: true,
    );
  }
}

void main() {
  testWidgets('Disconnected state shows Connect Google Drive and opens OAuth URL',
      (tester) async {
    tester.view.physicalSize = const Size(1280, 900);
    tester.view.devicePixelRatio = 1.0;
    addTearDown(tester.view.reset);

    final fakeRepo = _FakeCloudBackupRepository(
      status: const CloudBackupStatusDto(
        isConnected: false,
        encryptionKeyConfigured: true,
      ),
    );
    Uri? launchedUri;

    await tester.pumpWidget(
      ProviderScope(
        overrides: [
          authNotifierProvider
              .overrideWith(() => _FakeAuthNotifier('SuperAdmin')),
          cloudBackupRepositoryProvider.overrideWithValue(fakeRepo),
        ],
        child: MaterialApp(
          theme: AppTheme.lightTheme,
          home: Scaffold(
            body: SingleChildScrollView(
              child: GoogleDriveBackupCard(
                onLaunchUrl: (uri) async {
                  launchedUri = uri;
                  return true;
                },
              ),
            ),
          ),
        ),
      ),
    );
    await tester.pumpAndSettle();

    expect(find.text('Google Drive Automatic Backup'), findsOneWidget);
    expect(find.text('Connect Google Drive'), findsOneWidget);
    expect(find.text('Refresh Status'), findsOneWidget);

    await tester.tap(find.text('Connect Google Drive'));
    await tester.pumpAndSettle();

    expect(fakeRepo.startOAuthCalled, isTrue);
    expect(launchedUri?.host, 'accounts.google.com');
  });

  testWidgets(
      'Connected state shows email, storage quota bar, history rows, and Restore checkbox gate',
      (tester) async {
    tester.view.physicalSize = const Size(1280, 1000);
    tester.view.devicePixelRatio = 1.0;
    addTearDown(tester.view.reset);

    const onePointFourTwoGb = 1524713390; // ~1.42 GiB
    const fifteenGb = 16106127360; // 15.00 GiB

    final fakeRepo = _FakeCloudBackupRepository(
      status: const CloudBackupStatusDto(
        isConnected: true,
        googleAccountEmail: 'owner@demotraders.example',
        driveFolderId: 'folder-1',
        autoBackupEnabled: true,
        dailyRetention: 7,
        weeklyRetention: 4,
        monthlyRetention: 12,
        lastRunStatus: 'Success',
        consecutiveFailures: 0,
        encryptionKeyConfigured: true,
        storageQuota: CloudStorageQuotaDto(
          limitBytes: fifteenGb,
          usageBytes: onePointFourTwoGb,
          usageInDriveBytes: onePointFourTwoGb,
        ),
      ),
      history: [
        CloudBackupRecordDto(
          id: 7,
          fileName: 'CheckBook_2026-12-08_234500.cbk.enc',
          driveFileId: 'drv-7',
          sha256Hash:
              'e3b0c44298fc1c149afbf4c8996fb92427ae41e4649b934ca495991b7852b855',
          encryptedSizeBytes: 1572864, // 1.50 MB
          retentionTier: 'Daily',
          status: 'Success',
          triggeredBy: 'Scheduled',
          createdAtUtc: DateTime.utc(2026, 12, 8, 18, 15),
        ),
      ],
    );

    await tester.pumpWidget(
      ProviderScope(
        overrides: [
          authNotifierProvider
              .overrideWith(() => _FakeAuthNotifier('SuperAdmin')),
          cloudBackupRepositoryProvider.overrideWithValue(fakeRepo),
        ],
        child: MaterialApp(
          theme: AppTheme.lightTheme,
          home: const Scaffold(
            body: SingleChildScrollView(child: GoogleDriveBackupCard()),
          ),
        ),
      ),
    );
    await tester.pumpAndSettle();

    expect(find.text('owner@demotraders.example'), findsOneWidget);
    expect(find.text('Daily Auto-Backup (7d / 4w / 12m GFS)'), findsOneWidget);
    expect(find.text('Backup to Drive Now'), findsOneWidget);
    expect(find.text('Disconnect'), findsOneWidget);
    expect(find.byType(LinearProgressIndicator), findsOneWidget);
    expect(find.text('1.42 GB / 15.00 GB used'), findsOneWidget);

    expect(find.text('CheckBook_2026-12-08_234500.cbk.enc'), findsOneWidget);
    expect(find.text('Daily'), findsOneWidget);
    expect(find.text('Success'), findsOneWidget);
    expect(find.textContaining('08/12/2026 23:45 IST'), findsOneWidget);
    expect(find.textContaining('1.50 MB'), findsOneWidget);
    expect(find.textContaining('Scheduled'), findsOneWidget);
    expect(find.textContaining('e3b0c44298fc…'), findsOneWidget);

    await tester.tap(find.text('Restore'));
    await tester.pumpAndSettle();

    expect(find.text('Restore from Google Drive'), findsOneWidget);
    final restoreBtn = tester.widget<ElevatedButton>(
      find.widgetWithText(ElevatedButton, 'Restore Database'),
    );
    expect(restoreBtn.onPressed, isNull);

    await tester.tap(
      find.text(
        'I understand this will overwrite the current database after taking a pre-restore safety backup',
      ),
    );
    await tester.pumpAndSettle();

    final enabledRestoreBtn = tester.widget<ElevatedButton>(
      find.widgetWithText(ElevatedButton, 'Restore Database'),
    );
    expect(enabledRestoreBtn.onPressed, isNotNull);

    await tester.tap(find.widgetWithText(ElevatedButton, 'Restore Database'));
    await tester.pumpAndSettle();

    expect(fakeRepo.restoredRecordId, 7);
    expect(fakeRepo.restoreConfirmed, isTrue);
  });

  testWidgets('Failed state shows Failure Alert banner with error text and Retry Now',
      (tester) async {
    tester.view.physicalSize = const Size(1280, 900);
    tester.view.devicePixelRatio = 1.0;
    addTearDown(tester.view.reset);

    final fakeRepo = _FakeCloudBackupRepository(
      status: const CloudBackupStatusDto(
        isConnected: true,
        googleAccountEmail: 'owner@demotraders.example',
        lastRunStatus: 'Failed',
        consecutiveFailures: 2,
        lastErrorMessage: 'Google Drive API quota exceeded',
        encryptionKeyConfigured: true,
      ),
    );

    await tester.pumpWidget(
      ProviderScope(
        overrides: [
          authNotifierProvider
              .overrideWith(() => _FakeAuthNotifier('SuperAdmin')),
          cloudBackupRepositoryProvider.overrideWithValue(fakeRepo),
        ],
        child: MaterialApp(
          theme: AppTheme.lightTheme,
          home: const Scaffold(
            body: SingleChildScrollView(child: GoogleDriveBackupCard()),
          ),
        ),
      ),
    );
    await tester.pumpAndSettle();

    expect(find.byKey(const ValueKey('cloud_backup_failure_banner')),
        findsOneWidget);
    expect(find.textContaining('2 consecutive failures'), findsOneWidget);
    expect(find.text('Google Drive API quota exceeded'), findsOneWidget);
    expect(find.text('Retry Now'), findsOneWidget);

    await tester.tap(find.text('Retry Now'));
    await tester.pumpAndSettle();
    expect(fakeRepo.runBackupCalled, isTrue);
  });

  testWidgets('Non-SuperAdmin hides GoogleDriveBackupCard', (tester) async {
    final fakeRepo = _FakeCloudBackupRepository(
      status: const CloudBackupStatusDto(isConnected: false),
    );

    await tester.pumpWidget(
      ProviderScope(
        overrides: [
          authNotifierProvider.overrideWith(() => _FakeAuthNotifier('Admin')),
          cloudBackupRepositoryProvider.overrideWithValue(fakeRepo),
        ],
        child: MaterialApp(
          theme: AppTheme.lightTheme,
          home: const Scaffold(body: GoogleDriveBackupCard()),
        ),
      ),
    );
    await tester.pumpAndSettle();

    expect(find.text('Google Drive Automatic Backup'), findsNothing);
    expect(find.text('Connect Google Drive'), findsNothing);
  });

  testWidgets(
      'DashboardScreen shows cloud backup failure banner only for SuperAdmin when connected and Failed',
      (tester) async {
    tester.view.physicalSize = const Size(1440, 1000);
    tester.view.devicePixelRatio = 1.0;
    addTearDown(tester.view.reset);

    final initDto = DashboardInitDto.fromJson(const {});
    final widgetsDto = DashboardWidgetsDto.fromJson(const {});

    String? navigatedTo;

    await tester.pumpWidget(
      ProviderScope(
        overrides: [
          authNotifierProvider
              .overrideWith(() => _FakeAuthNotifier('SuperAdmin')),
          dashboardInitProvider.overrideWith((ref) async => initDto),
          dashboardWidgetsProvider.overrideWith((ref) async => widgetsDto),
          dashboardTrendProvider.overrideWith((ref, period) async => const []),
          cloudBackupStatusProvider.overrideWith(
            (ref) async => const CloudBackupStatusDto(
              isConnected: true,
              lastRunStatus: 'Failed',
              consecutiveFailures: 1,
            ),
          ),
        ],
        child: MaterialApp(
          theme: AppTheme.lightTheme,
          home: Scaffold(
            body: DashboardScreen(
              onNavigate: (label, {inventoryTab = 0, subTab = 0}) {
                navigatedTo = label;
              },
            ),
          ),
        ),
      ),
    );
    await tester.pumpAndSettle();

    expect(
      find.text('Google Drive automatic backup failed — open Settings to retry'),
      findsOneWidget,
    );
    await tester.tap(find.text('Open Settings'));
    await tester.pumpAndSettle();
    expect(navigatedTo, 'Settings');
  });
}
