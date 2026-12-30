import 'package:material_ui/material_ui.dart';
import 'package:flutter/services.dart';
import 'package:flutter_test/flutter_test.dart';
import 'package:flutter_riverpod/flutter_riverpod.dart';
import 'package:flutter_secure_storage/flutter_secure_storage.dart';
import 'package:checkbook/features/auth/domain/auth_models.dart';
import 'package:checkbook/core/storage/secure_storage.dart';
import 'package:checkbook/features/auth/data/auth_repository.dart';
import 'package:checkbook/features/company/data/company_repository.dart';
import 'package:checkbook/features/company/domain/company_models.dart';
import 'package:checkbook/main.dart';

class MockSecureStorage implements SecureStorage {
  String? token = 'existing-token';
  String? refreshTokenValue;

  @override
  Future<void> saveToken(String token) async {
    this.token = token;
  }

  @override
  Future<String?> getToken() async {
    return token;
  }

  @override
  Future<void> deleteToken() async {
    token = null;
  }

  @override
  Future<void> saveRefreshToken(String token) async {
    refreshTokenValue = token;
  }

  @override
  Future<String?> getRefreshToken() async => refreshTokenValue;

  @override
  Future<void> deleteRefreshToken() async {
    refreshTokenValue = null;
  }

  @override
  Future<void> saveTokens({required String token, String? refreshToken}) async {
    this.token = token;
    if (refreshToken != null && refreshToken.isNotEmpty) {
      refreshTokenValue = refreshToken;
    }
  }

  @override
  Future<void> clearTokens() async {
    token = null;
    refreshTokenValue = null;
  }
}

class MockMultiCompanyRepo implements AuthRepository {
  bool returnEmpty = false;
  bool shouldThrow403 = false;
  String role = 'Admin';
  final Set<int> deletedCompanyIds = {};

  @override
  Future<LoginResponse> login(LoginRequest request) async {
    return LoginResponse(
      message: 'Success',
      token: 'fake-jwt',
      userId: 1,
      companyId: 1,
      fullName: role,
      userName: role.toLowerCase(),
      role: role,
    );
  }

  @override
  Future<List<AuthorizedCompany>> getAuthorizedCompanies() async {
    if (returnEmpty) return [];
    final all = [
      AuthorizedCompany(id: 1, companyName: 'Acme Corp'),
      AuthorizedCompany(id: 2, companyName: 'Globex Inc'),
      AuthorizedCompany(id: 3, companyName: 'Initech'),
    ];
    return all.where((c) => !deletedCompanyIds.contains(c.id)).toList();
  }

  @override
  Future<CompanyContextResponse> getCompanyContext(int companyId) async {
    if (shouldThrow403) {
      throw Exception('Permission denied.');
    }
    return CompanyContextResponse(
      company: AuthorizedCompany(id: companyId, companyName: 'Selected Co'),
      financialYear: {'id': 1, 'yearName': '2026-2027'},
      accessMode: 'ReadWrite',
    );
  }

  @override
  Future<RefreshTokenResponse?> refreshToken(
    String refreshToken, {
    int? companyId,
  }) async => null;

  @override
  Future<void> logout() async {}

  @override
  Future<DemoInfo?> getDemoInfo() async => null;
}

class MockCompanyRepository implements CompanyRepository {
  MockCompanyRepository(this.authRepo);

  final MockMultiCompanyRepo authRepo;
  final List<int> deletedIds = [];
  CompanyCreateDto? lastCreatedDto;

  @override
  Future<CompanyDto> getCompany(int id) async {
    throw UnimplementedError();
  }

  @override
  Future<void> updateCompany(int id, CompanyCreateDto dto) async {}

  @override
  Future<int> createCompany(CompanyCreateDto dto) async {
    lastCreatedDto = dto;
    return 99;
  }

  @override
  Future<void> deleteCompany(int id) async {
    deletedIds.add(id);
    authRepo.deletedCompanyIds.add(id);
  }
}

void main() {
  late MockSecureStorage mockStorage;
  late MockMultiCompanyRepo mockRepo;
  late MockCompanyRepository mockCompanyRepo;

  setUp(() {
    FlutterSecureStorage.setMockInitialValues({});
    mockStorage = MockSecureStorage();
    mockRepo = MockMultiCompanyRepo();
    mockCompanyRepo = MockCompanyRepository(mockRepo);
  });

  Widget createWidgetUnderTest() {
    return ProviderScope(
      overrides: [
        secureStorageProvider.overrideWithValue(mockStorage),
        authRepositoryProvider.overrideWithValue(mockRepo),
        companyRepositoryProvider.overrideWithValue(mockCompanyRepo),
      ],
      child: const CheckbookApp(),
    );
  }

  Future<void> loginAs(WidgetTester tester, String role) async {
    mockRepo.role = role;
    mockStorage.token = null;
    await tester.pumpWidget(createWidgetUnderTest());
    await tester.pumpAndSettle();

    await tester.enterText(find.byType(TextFormField).first, role.toLowerCase());
    await tester.enterText(find.byType(TextFormField).last, 'password');
    await tester.tap(find.text('LOGIN'));
    await tester.pumpAndSettle();
  }

  testWidgets('Multi-company user lands on company selection screen and displays companies', (WidgetTester tester) async {
    await tester.pumpWidget(createWidgetUnderTest());
    await tester.pumpAndSettle();

    expect(find.text('Select Company'), findsOneWidget);
    expect(find.text('Acme Corp'), findsOneWidget);
    expect(find.text('Globex Inc'), findsOneWidget);
    expect(find.text('Initech'), findsOneWidget);
  });

  testWidgets('Search filters companies correctly', (WidgetTester tester) async {
    await tester.pumpWidget(createWidgetUnderTest());
    await tester.pumpAndSettle();

    await tester.enterText(find.byType(TextField), 'globex');
    await tester.pumpAndSettle();

    expect(find.text('Globex Inc'), findsOneWidget);
    expect(find.text('Acme Corp'), findsNothing);
  });

  testWidgets('Single tap highlights without opening; double tap opens company', (WidgetTester tester) async {
    await tester.pumpWidget(createWidgetUnderTest());
    await tester.pumpAndSettle();

    // Single tap only highlights, does not open
    await tester.tap(find.text('Globex Inc'));
    await tester.pump(const Duration(milliseconds: 350));
    await tester.pumpAndSettle();
    expect(find.text('Select Company'), findsOneWidget);

    // Double tap opens the company
    await tester.tap(find.text('Globex Inc'));
    await tester.pump(const Duration(milliseconds: 50));
    await tester.tap(find.text('Globex Inc'));
    await tester.pumpAndSettle();

    expect(find.text('Select Company'), findsNothing);
    expect(find.byKey(const Key('topbar_brand_logo')), findsOneWidget);
  });

  testWidgets('Clicking Open button opens the company', (WidgetTester tester) async {
    await tester.pumpWidget(createWidgetUnderTest());
    await tester.pumpAndSettle();

    await tester.tap(find.text('Open →').at(1));
    await tester.pumpAndSettle();

    expect(find.text('Select Company'), findsNothing);
    expect(find.byKey(const Key('topbar_brand_logo')), findsOneWidget);
  });

  testWidgets('Pressing Enter opens the highlighted company', (WidgetTester tester) async {
    await tester.pumpWidget(createWidgetUnderTest());
    await tester.pumpAndSettle();

    await tester.tap(find.text('Globex Inc'));
    await tester.pumpAndSettle();
    expect(find.text('Select Company'), findsOneWidget);

    await tester.sendKeyEvent(LogicalKeyboardKey.enter);
    await tester.pumpAndSettle();

    expect(find.text('Select Company'), findsNothing);
    expect(find.byKey(const Key('topbar_brand_logo')), findsOneWidget);
  });

  testWidgets('Empty authorization returns controlled error', (WidgetTester tester) async {
    mockRepo.returnEmpty = true;
    await tester.pumpWidget(createWidgetUnderTest());
    await tester.pumpAndSettle();

    expect(find.text('No companies are assigned to your account.'), findsOneWidget);
    expect(find.text('+ Create New Company'), findsNothing);
    expect(find.text('Logout'), findsOneWidget);
  });

  testWidgets('Context call 403 shows error without logging out', (WidgetTester tester) async {
    mockRepo.shouldThrow403 = true;
    await tester.pumpWidget(createWidgetUnderTest());
    await tester.pumpAndSettle();

    await tester.tap(find.text('Open →').first);
    await tester.pumpAndSettle();

    // Still on company selection screen
    expect(find.text('Select Company'), findsOneWidget);
    // Shows error
    expect(find.text('Permission denied.'), findsOneWidget);
    // Did not logout
    expect(mockStorage.token, isNotNull);
  });

  testWidgets('SuperAdmin/Admin sees Create New Company dialog & Switch Company badge works', (WidgetTester tester) async {
    await loginAs(tester, 'Admin');

    expect(find.byType(Checkbox), findsNothing);
    expect(find.text('+ Create New Company'), findsOneWidget);
    await tester.tap(find.text('+ Create New Company'));
    await tester.pumpAndSettle();
    expect(find.text('Create New Company'), findsOneWidget);
    await tester.tap(find.text('Cancel'));
    await tester.pumpAndSettle();

    // Open a company -> Dashboard -> Switch Company badge
    await tester.tap(find.text('Open →').first);
    await tester.pumpAndSettle();
    expect(find.text('Select Company'), findsNothing);
    expect(find.byKey(const Key('topbar_brand_logo')), findsOneWidget);

    await tester.tap(find.byTooltip('Switch Company  •  C'));
    await tester.pumpAndSettle();
    expect(find.text('Select Company'), findsOneWidget);
  });

  testWidgets('SuperAdmin multi-select checkboxes and bulk delete confirmation deletes selected companies', (WidgetTester tester) async {
    tester.view.physicalSize = const Size(1280, 900);
    tester.view.devicePixelRatio = 1.0;
    addTearDown(tester.view.resetPhysicalSize);
    addTearDown(tester.view.resetDevicePixelRatio);

    await loginAs(tester, 'SuperAdmin');

    expect(find.byType(Checkbox), findsNWidgets(3));

    // Check first two companies without opening them
    await tester.tap(find.byType(Checkbox).at(0));
    await tester.pumpAndSettle();
    await tester.tap(find.byType(Checkbox).at(1));
    await tester.pumpAndSettle();

    expect(find.text('Select Company'), findsOneWidget);
    expect(find.text('2 selected'), findsOneWidget);
    expect(find.text('Select All (filtered)'), findsOneWidget);
    expect(find.text('Clear'), findsOneWidget);
    expect(find.text('Delete Selected (2)'), findsOneWidget);

    // Open bulk delete confirmation dialog
    await tester.tap(find.text('Delete Selected (2)'));
    await tester.pumpAndSettle();

    expect(find.text('Delete 2 Companies'), findsNWidgets(2)); // title & button
    expect(find.text('Cancel'), findsOneWidget);

    // Confirm bulk delete
    await tester.tap(find.widgetWithText(ElevatedButton, 'Delete 2 Companies'));
    await tester.pumpAndSettle();

    expect(mockCompanyRepo.deletedIds, [1, 2]);
    expect(find.text('Acme Corp'), findsNothing);
    expect(find.text('Globex Inc'), findsNothing);
    expect(find.text('Initech'), findsOneWidget);
    expect(find.text('2 selected'), findsNothing);
    expect(find.text('Deleted 2 companies.'), findsOneWidget);
  });

  testWidgets('Space toggles selection and Delete key opens bulk delete confirmation for SuperAdmin', (WidgetTester tester) async {
    tester.view.physicalSize = const Size(1280, 900);
    tester.view.devicePixelRatio = 1.0;
    addTearDown(tester.view.resetPhysicalSize);
    addTearDown(tester.view.resetDevicePixelRatio);

    await loginAs(tester, 'SuperAdmin');

    await tester.sendKeyEvent(LogicalKeyboardKey.space);
    await tester.pumpAndSettle();
    expect(find.text('1 selected'), findsOneWidget);

    await tester.sendKeyEvent(LogicalKeyboardKey.arrowDown);
    await tester.pumpAndSettle();
    await tester.sendKeyEvent(LogicalKeyboardKey.space);
    await tester.pumpAndSettle();
    expect(find.text('2 selected'), findsOneWidget);

    await tester.sendKeyEvent(LogicalKeyboardKey.delete);
    await tester.pumpAndSettle();

    expect(find.widgetWithText(ElevatedButton, 'Delete 2 Companies'), findsOneWidget);
    await tester.tap(find.text('Cancel'));
    await tester.pumpAndSettle();

    expect(mockCompanyRepo.deletedIds, isEmpty);
    expect(find.text('Acme Corp'), findsOneWidget);
    expect(find.text('Globex Inc'), findsOneWidget);
  });

  testWidgets('Empty company list shows Create New Company for SuperAdmin/Admin and only Logout for Viewer',
      (WidgetTester tester) async {
    mockRepo.returnEmpty = true;

    // 1. SuperAdmin sees "+ Create New Company" alongside "Logout" and can open dialog via tap & Insert
    await loginAs(tester, 'SuperAdmin');
    expect(
      find.text('No active companies found. Create a new company to get started.'),
      findsOneWidget,
    );
    expect(find.text('+ Create New Company'), findsOneWidget);
    expect(find.text('Logout'), findsOneWidget);

    await tester.tap(find.text('+ Create New Company'));
    await tester.pumpAndSettle();
    expect(find.text('Create New Company'), findsOneWidget);
    await tester.tap(find.text('Cancel'));
    await tester.pumpAndSettle();

    await tester.sendKeyEvent(LogicalKeyboardKey.insert);
    await tester.pumpAndSettle();
    expect(find.text('Create New Company'), findsOneWidget);
    await tester.tap(find.text('Cancel'));
    await tester.pumpAndSettle();

    // Logout before switching to Admin
    await tester.tap(find.text('Logout'));
    await tester.pumpAndSettle();

    // 2. Admin also sees "+ Create New Company"
    await loginAs(tester, 'Admin');
    expect(find.text('+ Create New Company'), findsOneWidget);
    expect(find.text('Logout'), findsOneWidget);

    // Logout via Esc before switching to Viewer
    await tester.sendKeyEvent(LogicalKeyboardKey.escape);
    await tester.pumpAndSettle();

    // 3. Viewer sees only Logout
    await loginAs(tester, 'Viewer');
    expect(find.text('No companies are assigned to your account.'), findsOneWidget);
    expect(find.text('+ Create New Company'), findsNothing);
    expect(find.text('Logout'), findsOneWidget);
  });

  testWidgets(
      'Create New Company dialog captures Proprietor details, Address, GSTIN, auto-fills State Code/PAN, and submits custom FY dates',
      (WidgetTester tester) async {
    tester.view.physicalSize = const Size(1280, 1000);
    tester.view.devicePixelRatio = 1.0;
    addTearDown(tester.view.resetPhysicalSize);
    addTearDown(tester.view.resetDevicePixelRatio);

    await loginAs(tester, 'SuperAdmin');
    await tester.tap(find.text('+ Create New Company'));
    await tester.pumpAndSettle();

    expect(find.text('Create New Company'), findsOneWidget);
    expect(find.text('Proprietor Name'), findsOneWidget);
    expect(find.text('Proprietor Mobile No.'), findsOneWidget);
    expect(find.text('Full Address'), findsOneWidget);
    expect(find.text('GSTIN'), findsOneWidget);
    expect(find.text('Financial Year & Dates'), findsOneWidget);
    expect(find.text('FY Start Date'), findsOneWidget);
    expect(find.text('FY End Date'), findsOneWidget);

    await tester.enterText(
        find.widgetWithText(TextFormField, 'Company Name *'), 'Demo Dairy');
    await tester.enterText(
        find.widgetWithText(TextFormField, 'Company Code *'), 'md01');
    await tester.enterText(
        find.widgetWithText(TextFormField, 'Proprietor Name'), 'Kishorbhai');
    await tester.enterText(
        find.widgetWithText(TextFormField, 'Proprietor Mobile No.'),
        '9898989898');
    await tester.enterText(
        find.widgetWithText(TextFormField, 'Full Address'),
        'Shop 5, Gondal Road, Rajkot');
    await tester.enterText(
        find.widgetWithText(TextFormField, 'City'), 'Rajkot');
    await tester.enterText(
        find.widgetWithText(TextFormField, 'GSTIN'), '24AAAAA0000A1Z5');
    await tester.pumpAndSettle();

    // GSTIN auto-uppercases and fills State Code = 24
    expect(find.widgetWithText(TextFormField, 'State Code'), findsOneWidget);
    await tester.enterText(
        find.widgetWithText(TextFormField, 'FY Name *'), '2026-27 Custom');

    await tester.ensureVisible(find.text('Create Company'));
    await tester.pumpAndSettle();
    await tester.tap(find.text('Create Company'));
    await tester.pumpAndSettle();

    final created = mockCompanyRepo.lastCreatedDto;
    expect(created, isNotNull);
    expect(created!.companyName, 'Demo Dairy');
    expect(created.companyCode, 'MD01');
    expect(created.ownerName, 'Kishorbhai');
    expect(created.mobileNo, '9898989898');
    expect(created.address, 'Shop 5, Gondal Road, Rajkot');
    expect(created.city, 'Rajkot');
    expect(created.gstNo, '24AAAAA0000A1Z5');
    expect(created.stateCode, '24');
    expect(created.pan, 'AAAAA0000A');
    expect(created.financialYearName, '2026-27 Custom');
    expect(created.financialYearStartDate, isNotNull);
    expect(created.financialYearEndDate, isNotNull);
  });
}

