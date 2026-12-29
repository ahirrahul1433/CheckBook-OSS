import 'package:checkbook/core/network/api_error.dart';
import 'package:checkbook/features/auth/domain/auth_models.dart';
import 'package:checkbook/features/auth/presentation/auth_notifier.dart';
import 'package:checkbook/features/company/data/company_backup_repository.dart';
import 'package:checkbook/features/company/data/company_repository.dart';
import 'package:checkbook/features/company/data/financial_year_repository.dart';
import 'package:checkbook/features/company/domain/company_backup_models.dart';
import 'package:checkbook/features/company/domain/company_models.dart';
import 'package:checkbook/features/company/domain/financial_year_models.dart';
import 'package:checkbook/features/company/presentation/company_master_screen.dart';
import 'package:checkbook/features/company/presentation/company_selection_screen.dart';
import 'package:checkbook/features/company/presentation/widgets/company_restore_dialog.dart';
import 'package:dio/dio.dart';
import 'package:flutter/services.dart';
import 'package:flutter_riverpod/flutter_riverpod.dart';
import 'package:flutter_test/flutter_test.dart';
import 'package:material_ui/material_ui.dart';

class _FakeAuthNotifier extends AuthNotifier {
  _FakeAuthNotifier(this._initial);
  final AuthState _initial;

  int fetchCompaniesCalls = 0;
  int reloadAfterRestoreCalls = 0;

  @override
  AuthState build() => _initial;

  @override
  Future<void> fetchAuthorizedCompanies() async {
    fetchCompaniesCalls++;
  }

  @override
  Future<void> reloadActiveCompanyAfterRestore({String? companyName}) async {
    reloadAfterRestoreCalls++;
  }
}

class _FakeCompanyRepository extends CompanyRepository {
  _FakeCompanyRepository(this._company) : super(Dio());
  final CompanyDto _company;

  @override
  Future<CompanyDto> getCompany(int id) async => _company;
}

class _FakeCompanyBackupRepository extends CompanyBackupRepository {
  _FakeCompanyBackupRepository({
    this.restoreError,
  }) : super(Dio());

  final Object? restoreError;
  final String exportFileName = 'Demo_Traders_Backup.zip';

  int? lastExportCompanyId;
  String? lastExportCompanyName;

  CompanyRestoreMode? lastRestoreMode;
  int? lastTargetCompanyId;
  String? lastOverrideCompanyName;
  String? lastRestoreFileName;
  Uint8List? lastRestoreBytes;

  @override
  Future<String> exportCompanyZip({
    required int companyId,
    required String companyName,
  }) async {
    lastExportCompanyId = companyId;
    lastExportCompanyName = companyName;
    return exportFileName;
  }

  @override
  Future<CompanyRestoreResultDto> restoreCompanyZip({
    required Uint8List fileBytes,
    required String fileName,
    required CompanyRestoreMode mode,
    int? targetCompanyId,
    String? overrideCompanyName,
  }) async {
    lastRestoreBytes = fileBytes;
    lastRestoreFileName = fileName;
    lastRestoreMode = mode;
    lastTargetCompanyId = targetCompanyId;
    lastOverrideCompanyName = overrideCompanyName;
    if (restoreError != null) {
      throw restoreError!;
    }
    return CompanyRestoreResultDto(
      companyId: targetCompanyId ?? 42,
      companyName: overrideCompanyName ?? 'Restored Co',
      mode: mode,
      totalRecordsRestored: 120,
      tableCounts: const {'Accounts': 20, 'Vouchers': 100},
      restoredAtUtc: DateTime.utc(2026, 4, 1, 10, 0),
    );
  }
}

void _setDesktopViewport(WidgetTester tester) {
  tester.view.physicalSize = const Size(1440, 900);
  tester.view.devicePixelRatio = 1.0;
  addTearDown(() {
    tester.view.resetPhysicalSize();
    tester.view.resetDevicePixelRatio();
  });
}

AuthState _buildAuthState({
  required String role,
  AuthStatus status = AuthStatus.authenticated,
}) {
  final company1 = AuthorizedCompany(id: 1, companyName: 'Demo Traders');
  final company2 = AuthorizedCompany(id: 2, companyName: 'Branch Two');
  return AuthState(
    status: status,
    user: LoginResponse(
      message: 'ok',
      token: 'jwt-token',
      userId: 10,
      companyId: 1,
      fullName: 'Test User',
      userName: 'tester',
      role: role,
    ),
    authorizedCompanies: [company1, company2],
    activeContext: status == AuthStatus.authenticated
        ? CompanyContextResponse(
            company: company1,
            financialYear: {'id': 100, 'yearName': 'FY 2025-26'},
            accessMode: 'ReadWrite',
          )
        : null,
  );
}

CompanyDto _sampleCompanyDto() => CompanyDto(
      id: 1,
      companyName: 'Demo Traders',
      companyCode: 'DEMO',
      city: 'Rajkot',
      pinCode: '360001',
      pan: 'ABCDE1234F',
      ownerName: 'Rahul Patel',
      mobileNo: '9876543210',
      email: 'info@demotraders.example',
      address: '101 Ring Road',
      gstNo: '24ABCDE1234F1Z5',
      stateCode: '24',
      registrationType: RegistrationType.regular,
      isActive: true,
    );

void main() {
  group('CompanyBackupModels & Repository', () {
    test('CompanyRestoreResultDto.fromJson parses int and string modes', () {
      final dtoInt = CompanyRestoreResultDto.fromJson({
        'companyId': 7,
        'companyName': 'Alpha Co',
        'mode': 0,
        'totalRecordsRestored': 55,
        'tableCounts': {'Accounts': 12, 'Parties': 43},
        'restoredAtUtc': '2026-04-01T12:30:00Z',
      });
      expect(dtoInt.companyId, 7);
      expect(dtoInt.companyName, 'Alpha Co');
      expect(dtoInt.mode, CompanyRestoreMode.restoreAsNew);
      expect(dtoInt.totalRecordsRestored, 55);
      expect(dtoInt.tableCounts, {'Accounts': 12, 'Parties': 43});

      final dtoStr = CompanyRestoreResultDto.fromJson({
        'companyId': 9,
        'companyName': 'Beta Co',
        'mode': 'OverwriteExisting',
        'totalRecordsRestored': 10,
        'tableCounts': <String, dynamic>{},
        'restoredAtUtc': '2026-04-01T12:30:00Z',
      });
      expect(dtoStr.mode, CompanyRestoreMode.overwriteExisting);
    });

    test('CompanyBackupRepository.exportCompanyZip parses filename and saves bytes',
        () async {
      final dio = Dio();
      dio.interceptors.add(
        InterceptorsWrapper(
          onRequest: (options, handler) {
            expect(options.path, 'backup/company/5/export');
            expect(options.responseType, ResponseType.bytes);
            handler.resolve(
              Response<List<int>>(
                requestOptions: options,
                statusCode: 200,
                data: [0x50, 0x4B, 0x03, 0x04],
                headers: Headers.fromMap({
                  'content-disposition': [
                    'attachment; filename="Custom_Co_20260401.zip"',
                  ],
                }),
              ),
            );
          },
        ),
      );

      String? savedName;
      List<int>? savedBytes;
      final repo = CompanyBackupRepository(
        dio,
        saveFile: ({
          required List<int> bytes,
          required String fileName,
          required String mimeType,
          String? dialogTitle,
        }) async {
          savedName = fileName;
          savedBytes = bytes;
          return Uri.file('/tmp/$fileName');
        },
      );

      final result = await repo.exportCompanyZip(
        companyId: 5,
        companyName: 'Custom Co',
      );
      expect(savedName, 'Custom_Co_20260401.zip');
      expect(savedBytes, [0x50, 0x4B, 0x03, 0x04]);
      expect(result, endsWith('Custom_Co_20260401.zip'));
    });

    test('CompanyBackupRepository.restoreCompanyZip uploads multipart & parses result',
        () async {
      final dio = Dio();
      dio.interceptors.add(
        InterceptorsWrapper(
          onRequest: (options, handler) {
            expect(options.path, 'backup/company/restore');
            expect(options.data, isA<FormData>());
            handler.resolve(
              Response<Map<String, dynamic>>(
                requestOptions: options,
                statusCode: 200,
                data: {
                  'companyId': 15,
                  'companyName': 'Restored Via HTTP',
                  'mode': 0,
                  'totalRecordsRestored': 88,
                  'tableCounts': {'Accounts': 8, 'Vouchers': 80},
                  'restoredAtUtc': '2026-04-01T10:00:00Z',
                },
              ),
            );
          },
        ),
      );

      final repo = CompanyBackupRepository(dio);
      final dto = await repo.restoreCompanyZip(
        fileBytes: Uint8List.fromList([0x50, 0x4B, 0x03, 0x04]),
        fileName: 'snapshot.zip',
        mode: CompanyRestoreMode.restoreAsNew,
        overrideCompanyName: 'Restored Via HTTP',
      );
      expect(dto.companyId, 15);
      expect(dto.companyName, 'Restored Via HTTP');
      expect(dto.totalRecordsRestored, 88);
    });
  });

  group('CompanyRestoreDialog', () {
    testWidgets(
      'disables submit until ZIP picked and submits RestoreAsNew cleanly',
      (tester) async {
        final fakeRepo = _FakeCompanyBackupRepository();
        CompanyRestoreResultDto? returned;

        await tester.pumpWidget(
          ProviderScope(
            overrides: [
              companyBackupRepositoryProvider.overrideWithValue(fakeRepo),
            ],
            child: MaterialApp(
              home: Scaffold(
                body: Builder(
                  builder: (context) => ElevatedButton(
                    onPressed: () async {
                      returned = await showCompanyRestoreDialog(
                        context,
                        companies: [
                          AuthorizedCompany(
                            id: 1,
                            companyName: 'Demo Traders',
                          ),
                        ],
                        onPickZipFile: () async => (
                          name: 'backup_test.zip',
                          bytes: Uint8List.fromList([0x50, 0x4B, 0x03, 0x04]),
                        ),
                      );
                    },
                    child: const Text('Open'),
                  ),
                ),
              ),
            ),
          ),
        );

        await tester.tap(find.text('Open'));
        await tester.pumpAndSettle();

        expect(find.text('Restore Company from ZIP'), findsOneWidget);

        final submitFinder = find.byKey(const Key('company_restore_submit_btn'));
        expect(
          tester.widget<ButtonStyleButton>(submitFinder).onPressed,
          isNull,
        );

        // Pick ZIP file via injected picker hook.
        await tester.tap(find.byKey(const Key('company_restore_pick_file_btn')));
        await tester.pumpAndSettle();

        expect(find.textContaining('backup_test.zip'), findsOneWidget);
        expect(
          tester.widget<ButtonStyleButton>(submitFinder).onPressed,
          isNotNull,
        );

        await tester.enterText(
          find.byKey(const Key('company_restore_new_name_field')),
          'Restored New Corp',
        );
        await tester.pump();

        await tester.tap(submitFinder);
        await tester.pumpAndSettle();

        expect(fakeRepo.lastRestoreMode, CompanyRestoreMode.restoreAsNew);
        expect(fakeRepo.lastOverrideCompanyName, 'Restored New Corp');
        expect(fakeRepo.lastRestoreFileName, 'backup_test.zip');
        expect(returned, isNotNull);
        expect(returned!.companyName, 'Restored New Corp');
      },
    );

    testWidgets(
      'OverwriteExisting requires target company and confirmation checkbox',
      (tester) async {
        final fakeRepo = _FakeCompanyBackupRepository();
        CompanyRestoreResultDto? returned;

        await tester.pumpWidget(
          ProviderScope(
            overrides: [
              companyBackupRepositoryProvider.overrideWithValue(fakeRepo),
            ],
            child: MaterialApp(
              home: Scaffold(
                body: Builder(
                  builder: (context) => ElevatedButton(
                    onPressed: () async {
                      returned = await showCompanyRestoreDialog(
                        context,
                        companies: [
                          AuthorizedCompany(
                            id: 1,
                            companyName: 'Demo Traders',
                          ),
                          AuthorizedCompany(id: 2, companyName: 'Branch Two'),
                        ],
                        onPickZipFile: () async => (
                          name: 'branch.zip',
                          bytes: Uint8List.fromList([0x50, 0x4B, 0x03, 0x04]),
                        ),
                      );
                    },
                    child: const Text('Open'),
                  ),
                ),
              ),
            ),
          ),
        );

        await tester.tap(find.text('Open'));
        await tester.pumpAndSettle();

        await tester.tap(find.byKey(const Key('company_restore_pick_file_btn')));
        await tester.pumpAndSettle();

        await tester.tap(find.text('Replace Existing Company'));
        await tester.pumpAndSettle();

        final submitFinder = find.byKey(const Key('company_restore_submit_btn'));
        expect(
          tester.widget<ButtonStyleButton>(submitFinder).onPressed,
          isNull,
        );

        // Select Target Company 2
        await tester.tap(
          find.byKey(const Key('company_restore_target_dropdown')),
        );
        await tester.pumpAndSettle();
        await tester.tap(find.text('Branch Two').last);
        await tester.pumpAndSettle();

        // Still disabled until checkbox is ticked
        expect(
          tester.widget<ButtonStyleButton>(submitFinder).onPressed,
          isNull,
        );

        expect(
          find.text(
            'I understand this will replace all data in the selected company',
          ),
          findsOneWidget,
        );
        final checkboxFinder =
            find.byKey(const Key('company_restore_confirm_checkbox'));
        await tester.ensureVisible(checkboxFinder);
        await tester.tap(checkboxFinder);
        await tester.pumpAndSettle();

        expect(
          tester.widget<ButtonStyleButton>(submitFinder).onPressed,
          isNotNull,
        );
        await tester.tap(submitFinder);
        await tester.pumpAndSettle();

        expect(fakeRepo.lastRestoreMode, CompanyRestoreMode.overwriteExisting);
        expect(fakeRepo.lastTargetCompanyId, 2);
        expect(returned, isNotNull);
        expect(returned!.mode, CompanyRestoreMode.overwriteExisting);
      },
    );

    testWidgets(
      'displays inline error when restore fails without crashing',
      (tester) async {
        final fakeRepo = _FakeCompanyBackupRepository(
          restoreError: const ApiException('Corrupt backup checksum'),
        );

        await tester.pumpWidget(
          ProviderScope(
            overrides: [
              companyBackupRepositoryProvider.overrideWithValue(fakeRepo),
            ],
            child: MaterialApp(
              home: Scaffold(
                body: Builder(
                  builder: (context) => ElevatedButton(
                    onPressed: () => showCompanyRestoreDialog(
                      context,
                      companies: const [],
                      onPickZipFile: () async => (
                        name: 'bad.zip',
                        bytes: Uint8List.fromList([1, 2, 3, 4]),
                      ),
                    ),
                    child: const Text('Open'),
                  ),
                ),
              ),
            ),
          ),
        );

        await tester.tap(find.text('Open'));
        await tester.pumpAndSettle();
        await tester.tap(find.byKey(const Key('company_restore_pick_file_btn')));
        await tester.pumpAndSettle();
        await tester.tap(find.byKey(const Key('company_restore_submit_btn')));
        await tester.pumpAndSettle();

        expect(find.text('Corrupt backup checksum'), findsOneWidget);
        expect(find.text('Restore Company from ZIP'), findsOneWidget);
      },
    );
  });

  group('CompanyMasterScreen & CompanySelectionScreen RBAC + Backup UI', () {
    testWidgets(
      'CompanyMasterScreen shows Restore and per-row Backup buttons for SuperAdmin and triggers export',
      (tester) async {
        _setDesktopViewport(tester);
        final fakeAuth = _FakeAuthNotifier(_buildAuthState(role: 'SuperAdmin'));
        final fakeBackupRepo = _FakeCompanyBackupRepository();

        await tester.pumpWidget(
          ProviderScope(
            key: const Key('superadmin_master_scope'),
            overrides: [
              authNotifierProvider.overrideWith(() => fakeAuth),
              companyRepositoryProvider.overrideWithValue(
                _FakeCompanyRepository(_sampleCompanyDto()),
              ),
              companyBackupRepositoryProvider.overrideWithValue(fakeBackupRepo),
              financialYearsProvider.overrideWith(
                (ref) async => <FinancialYearDto>[],
              ),
            ],
            child: const MaterialApp(home: CompanyMasterScreen()),
          ),
        );
        await tester.pumpAndSettle();

        expect(
          find.byKey(const Key('company_screen_restore_button')),
          findsOneWidget,
        );
        expect(find.text('Portable Company Backups (.zip)'), findsOneWidget);
        expect(find.byKey(const Key('company_backup_zip_btn_1')), findsOneWidget);
        expect(find.byKey(const Key('company_backup_zip_btn_2')), findsOneWidget);

        await tester.ensureVisible(
          find.byKey(const Key('company_backup_zip_btn_1')),
        );
        await tester.tap(find.byKey(const Key('company_backup_zip_btn_1')));
        await tester.pumpAndSettle();

        expect(fakeBackupRepo.lastExportCompanyId, 1);
        expect(fakeBackupRepo.lastExportCompanyName, 'Demo Traders');
        expect(
          find.text(
            'Exported "Demo Traders" ZIP backup: Demo_Traders_Backup.zip',
          ),
          findsOneWidget,
        );
      },
    );

    testWidgets(
      'CompanyMasterScreen hides Restore for Admin and scopes Backup to active company; Viewer sees neither',
      (tester) async {
        _setDesktopViewport(tester);
        final adminAuth = _FakeAuthNotifier(_buildAuthState(role: 'Admin'));
        await tester.pumpWidget(
          ProviderScope(
            key: const Key('admin_master_scope'),
            overrides: [
              authNotifierProvider.overrideWith(() => adminAuth),
              companyRepositoryProvider.overrideWithValue(
                _FakeCompanyRepository(_sampleCompanyDto()),
              ),
              companyBackupRepositoryProvider.overrideWithValue(
                _FakeCompanyBackupRepository(),
              ),
              financialYearsProvider.overrideWith(
                (ref) async => <FinancialYearDto>[],
              ),
            ],
            child: const MaterialApp(home: CompanyMasterScreen()),
          ),
        );
        await tester.pumpAndSettle();

        expect(
          find.byKey(const Key('company_screen_restore_button')),
          findsNothing,
        );
        expect(find.byKey(const Key('company_backup_zip_btn_1')), findsOneWidget);
        expect(find.byKey(const Key('company_backup_zip_btn_2')), findsNothing);

        final viewerAuth = _FakeAuthNotifier(_buildAuthState(role: 'Viewer'));
        await tester.pumpWidget(
          ProviderScope(
            key: const Key('viewer_master_scope'),
            overrides: [
              authNotifierProvider.overrideWith(() => viewerAuth),
              companyRepositoryProvider.overrideWithValue(
                _FakeCompanyRepository(_sampleCompanyDto()),
              ),
              companyBackupRepositoryProvider.overrideWithValue(
                _FakeCompanyBackupRepository(),
              ),
              financialYearsProvider.overrideWith(
                (ref) async => <FinancialYearDto>[],
              ),
            ],
            child: const MaterialApp(home: CompanyMasterScreen()),
          ),
        );
        await tester.pumpAndSettle();

        expect(
          find.byKey(const Key('company_screen_restore_button')),
          findsNothing,
        );
        expect(find.text('Portable Company Backups (.zip)'), findsNothing);
        expect(find.byKey(const Key('company_backup_zip_btn_1')), findsNothing);
      },
    );

    testWidgets(
      'CompanySelectionScreen shows Restore Company (.zip) only for SuperAdmin',
      (tester) async {
        _setDesktopViewport(tester);
        final superAuth = _FakeAuthNotifier(
          _buildAuthState(
            role: 'SuperAdmin',
            status: AuthStatus.authenticatedNoContext,
          ),
        );
        await tester.pumpWidget(
          ProviderScope(
            key: const Key('superadmin_selection_scope'),
            overrides: [
              authNotifierProvider.overrideWith(() => superAuth),
            ],
            child: const MaterialApp(home: CompanySelectionScreen()),
          ),
        );
        await tester.pumpAndSettle();

        expect(
          find.byKey(const Key('company_select_restore_btn')),
          findsOneWidget,
        );

        final adminAuth = _FakeAuthNotifier(
          _buildAuthState(
            role: 'Admin',
            status: AuthStatus.authenticatedNoContext,
          ),
        );
        await tester.pumpWidget(
          ProviderScope(
            key: const Key('admin_selection_scope'),
            overrides: [
              authNotifierProvider.overrideWith(() => adminAuth),
            ],
            child: const MaterialApp(home: CompanySelectionScreen()),
          ),
        );
        await tester.pumpAndSettle();

        expect(
          find.byKey(const Key('company_select_restore_btn')),
          findsNothing,
        );
      },
    );
  });
}
