import 'dart:typed_data';
import 'package:checkbook/app/theme/theme.dart';
import 'package:checkbook/features/auth/domain/auth_models.dart';
import 'package:checkbook/features/auth/presentation/auth_notifier.dart';
import 'package:checkbook/features/company/data/financial_year_repository.dart';
import 'package:checkbook/features/company/domain/financial_year_models.dart';
import 'package:checkbook/features/company/presentation/financial_year_manager.dart';
import 'package:checkbook/features/settings/data/backup_repository.dart';
import 'package:checkbook/features/settings/data/settings_repository.dart';
import 'package:checkbook/features/settings/presentation/settings_screen.dart';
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

class _FakeBackupRepository extends BackupRepository {
  _FakeBackupRepository() : super(Dio());

  bool createCalled = false;
  bool createAndDownloadCalled = false;
  String? verifiedFile;
  String? restoredFile;
  bool? restoreConfirmed;

  final List<BackupFileDto> files = [
    BackupFileDto(
      fileName: 'ME01/2026/12/ME01-05.zip',
      displayName: 'ME01-05.zip',
      relativePath: 'ME01/2026/12/ME01-05.zip',
      format: 'zip',
      companyCode: 'ME01',
      sizeBytes: 245760,
      createdAtUtc: DateTime.utc(2026, 12, 5, 9, 30),
    ),
  ];

  @override
  Future<List<BackupFileDto>> listBackups() async => List.of(files);

  @override
  Future<BackupFileDto> createBackup() async {
    createCalled = true;
    final created = BackupFileDto(
      fileName: 'ME01/2026/12/ME01-05.zip',
      displayName: 'ME01-05.zip',
      relativePath: 'ME01/2026/12/ME01-05.zip',
      format: 'zip',
      companyCode: 'ME01',
      sizeBytes: 256000,
      createdAtUtc: DateTime.utc(2026, 12, 5, 9, 45),
    );
    files.insert(0, created);
    return created;
  }

  @override
  Future<BackupDownloadResult> createAndDownloadZipBackup() async {
    createAndDownloadCalled = true;
    return BackupDownloadResult(
      bytes: Uint8List.fromList([0x50, 0x4B, 0x03, 0x04]),
      fileName: 'ME01-05.zip',
    );
  }

  @override
  Future<BackupVerificationResultDto> verifyBackup(String fileName) async {
    verifiedFile = fileName;
    return BackupVerificationResultDto(
      isValid: true,
      fileName: fileName,
      hasChecksums: true,
      verifiedFilesCount: 3,
      message: 'Verified 3 archive file(s) against SHA256SUMS.txt.',
      manifest: BackupManifestDto(
        companyCode: 'ME01',
        databaseName: 'checkbook_db_test',
        pgDumpVersion: 'pg_dump (PostgreSQL) 16.16',
        attachmentCount: 1,
        latestMigration: '20261204130000_HardeningDataProtectionAndAttachments',
        createdBy: 'tester',
      ),
    );
  }

  @override
  Future<Uint8List> downloadBackup(String fileName) async =>
      Uint8List.fromList([1, 2, 3]);

  @override
  Future<BackupRestoreResultDto> restoreBackup(
    String fileName, {
    required bool confirmOverwrite,
  }) async {
    restoredFile = fileName;
    restoreConfirmed = confirmOverwrite;
    return BackupRestoreResultDto(
      restoredFile: fileName,
      safetyBackupFile:
          'CheckBook_checkbook_db_PreRestore_20261203_094600.sql',
    );
  }
}

class _FakeFyRepository extends FinancialYearRepository {
  _FakeFyRepository() : super(Dio());

  int? lockedFyId;
  DateTime? lockedDate;
  int? closedFyId;
  int? closedTargetNextFyId;

  @override
  Future<void> lockPeriod(int id, DateTime lockDate) async {
    lockedFyId = id;
    lockedDate = lockDate;
  }

  @override
  Future<void> closeFinancialYear(int id,
      {int? targetNextFinancialYearId}) async {
    closedFyId = id;
    closedTargetNextFyId = targetNextFinancialYearId;
  }
}

void main() {
  testWidgets(
      'Settings Database Backup & Restore creates backups and enforces SuperAdmin restore confirmation',
      (tester) async {
    tester.view.physicalSize = const Size(1440, 1100);
    tester.view.devicePixelRatio = 1.0;
    addTearDown(tester.view.reset);

    final fakeBackupRepo = _FakeBackupRepository();

    await tester.pumpWidget(
      ProviderScope(
        overrides: [
          authNotifierProvider.overrideWith(() => _FakeAuthNotifier('SuperAdmin')),
          backupRepositoryProvider.overrideWithValue(fakeBackupRepo),
          auditLogsProvider.overrideWith((ref) async => const []),
        ],
        child: MaterialApp(
          theme: AppTheme.lightTheme,
          home: const Scaffold(body: SettingsScreen()),
        ),
      ),
    );
    await tester.pumpAndSettle();

    expect(find.text('Database Backup & Restore'), findsOneWidget);
    expect(find.text('Create & Download ZIP Backup'), findsOneWidget);
    expect(find.text('Create Backup Now'), findsOneWidget);
    expect(find.textContaining('Cloud Hosting Tip:'), findsOneWidget);
    expect(find.text('Backup before logout'), findsOneWidget);
    expect(find.text('ME01/2026/12/ME01-05.zip'), findsOneWidget);
    expect(find.text('ME01'), findsOneWidget);
    expect(find.text('.ZIP'), findsOneWidget);
    expect(find.text('Verify Integrity (SHA-256)'), findsOneWidget);
    expect(find.text('Download'), findsOneWidget);
    expect(find.text('Restore'), findsOneWidget);

    await tester.ensureVisible(find.text('Create Backup Now'));
    await tester.tap(find.text('Create Backup Now'));
    await tester.pumpAndSettle();
    expect(fakeBackupRepo.createCalled, isTrue);

    await tester.ensureVisible(find.text('Verify Integrity (SHA-256)').first);
    await tester.tap(find.text('Verify Integrity (SHA-256)').first);
    await tester.pumpAndSettle();
    expect(fakeBackupRepo.verifiedFile, 'ME01/2026/12/ME01-05.zip');
    expect(find.text('Backup Integrity Verified (SHA-256)'), findsOneWidget);
    await tester.tap(find.text('Close'));
    await tester.pumpAndSettle();

    await tester.ensureVisible(find.text('Restore').first);
    await tester.tap(find.text('Restore').first);
    await tester.pumpAndSettle();

    expect(find.text('Confirm Database Restore'), findsOneWidget);
    expect(find.textContaining('Pre-Restore Safety Backup'), findsOneWidget);

    final restoreConfirmBtn =
        tester.widget<ElevatedButton>(find.widgetWithText(ElevatedButton, 'Restore Database'));
    expect(restoreConfirmBtn.onPressed, isNull);

    await tester.tap(find.text('I understand this will overwrite current database data'));
    await tester.pumpAndSettle();

    await tester.tap(find.text('Restore Database'));
    await tester.pumpAndSettle();

    expect(fakeBackupRepo.restoredFile, isNotNull);
    expect(fakeBackupRepo.restoreConfirmed, isTrue);
  });

  testWidgets('Settings hides full DB backup & restore controls for non-SuperAdmin users',
      (tester) async {
    tester.view.physicalSize = const Size(1440, 1100);
    tester.view.devicePixelRatio = 1.0;
    addTearDown(tester.view.reset);

    final fakeBackupRepo = _FakeBackupRepository();

    await tester.pumpWidget(
      ProviderScope(
        overrides: [
          authNotifierProvider.overrideWith(() => _FakeAuthNotifier('Admin')),
          backupRepositoryProvider.overrideWithValue(fakeBackupRepo),
          auditLogsProvider.overrideWith((ref) async => const []),
        ],
        child: MaterialApp(
          theme: AppTheme.lightTheme,
          home: const Scaffold(body: SettingsScreen()),
        ),
      ),
    );
    await tester.pumpAndSettle();

    // Single-company JSON export stays available to Tenant Admin
    expect(find.text('Download Company Backup'), findsOneWidget);
    // Full PostgreSQL rolling ZIP Backup/Restore controls are hidden for non-SuperAdmin
    expect(find.text('Create Backup Now'), findsNothing);
    expect(find.text('Create & Download ZIP Backup'), findsNothing);
    expect(find.text('Backup before logout'), findsNothing);
    expect(find.text('Verify Integrity (SHA-256)'), findsNothing);
    expect(find.text('Download'), findsNothing);
    expect(find.text('Restore'), findsNothing);
    expect(
      find.textContaining('Full PostgreSQL database backups and restores require SuperAdmin privileges'),
      findsOneWidget,
    );
  });

  testWidgets(
      'FinancialYearsSection displays Locked until chip and supports Lock Period & Close FY dialogs',
      (tester) async {
    tester.view.physicalSize = const Size(1440, 960);
    tester.view.devicePixelRatio = 1.0;
    addTearDown(tester.view.reset);

    final fakeFyRepo = _FakeFyRepository();
    final sampleYears = [
      FinancialYearDto(
        id: 2,
        companyId: 1,
        yearName: 'Apr 2027 - Mar 2028',
        startDate: DateTime.utc(2027, 4, 1),
        endDate: DateTime.utc(2028, 3, 31),
        isCurrent: false,
        isClosed: false,
      ),
      FinancialYearDto(
        id: 1,
        companyId: 1,
        yearName: 'Apr 2026 - Mar 2027',
        startDate: DateTime.utc(2026, 4, 1),
        endDate: DateTime.utc(2027, 3, 31),
        isCurrent: true,
        isClosed: false,
        lastLockedDate: DateTime.utc(2026, 10, 31),
      ),
    ];

    await tester.pumpWidget(
      ProviderScope(
        overrides: [
          financialYearRepositoryProvider.overrideWithValue(fakeFyRepo),
          financialYearsProvider.overrideWith((ref) async => sampleYears),
        ],
        child: MaterialApp(
          theme: AppTheme.lightTheme,
          home: const Scaffold(
            body: SingleChildScrollView(child: FinancialYearsSection()),
          ),
        ),
      ),
    );
    await tester.pumpAndSettle();

    expect(find.text('Active'), findsOneWidget);
    expect(find.text('Open'), findsNWidgets(2));
    expect(find.text('Locked until 31/10/2026'), findsOneWidget);
    expect(find.text('Lock Period'), findsNWidgets(2));
    expect(find.text('Close FY & Carry Forward'), findsNWidgets(2));

    // Test Lock Period dialog on FY 2026-27 (second item in descending list)
    await tester.tap(find.text('Lock Period').last);
    await tester.pumpAndSettle();
    expect(find.text('Lock Period — Apr 2026 - Mar 2027'), findsOneWidget);
    await tester.tap(find.widgetWithText(ElevatedButton, 'Lock Period'));
    await tester.pumpAndSettle();
    expect(fakeFyRepo.lockedFyId, 1);
    expect(fakeFyRepo.lockedDate, isNotNull);

    // Test Close FY & Carry Forward dialog on FY 2026-27
    await tester.tap(find.text('Close FY & Carry Forward').last);
    await tester.pumpAndSettle();
    expect(find.text('Close FY & Carry Forward — Apr 2026 - Mar 2027'),
        findsOneWidget);
    expect(find.text('Year-End Closing Summary'), findsOneWidget);
    await tester.tap(find.widgetWithText(ElevatedButton, 'Confirm Close FY'));
    await tester.pumpAndSettle();
    expect(fakeFyRepo.closedFyId, 1);
    expect(fakeFyRepo.closedTargetNextFyId, 2);
  });
}
