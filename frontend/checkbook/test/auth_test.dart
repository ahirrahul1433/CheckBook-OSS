import 'package:phosphoricons_flutter/phosphoricons_flutter.dart';
import 'package:material_ui/material_ui.dart';
import 'package:flutter_test/flutter_test.dart';
import 'package:flutter_riverpod/flutter_riverpod.dart';
import 'package:flutter_secure_storage/flutter_secure_storage.dart';
import 'package:checkbook/features/auth/domain/auth_models.dart';
import 'package:checkbook/core/constants/app_version.dart';
import 'package:checkbook/core/storage/secure_storage.dart';
import 'package:checkbook/features/auth/data/auth_repository.dart';
import 'package:checkbook/main.dart';

class MockSecureStorage implements SecureStorage {
  String? token;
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

class MockAuthRepository implements AuthRepository {
  bool shouldFail = false;
  LoginRequest? lastLoginRequest;
  DemoInfo? demoInfo;

  @override
  Future<LoginResponse> login(LoginRequest request) async {
    lastLoginRequest = request;
    if (shouldFail) {
      throw Exception('Invalid username or password.');
    }
    return LoginResponse(
      message: 'Success',
      token: 'fake-jwt',
      userId: 1,
      companyId: 1,
      fullName: 'Admin',
      userName: request.userName,
      role: 'Admin',
    );
  }

  @override
  Future<List<AuthorizedCompany>> getAuthorizedCompanies() async {
    return [AuthorizedCompany(id: 1, companyName: 'Test Company')];
  }

  @override
  Future<CompanyContextResponse> getCompanyContext(int companyId) async {
    return CompanyContextResponse(
      company: AuthorizedCompany(id: 1, companyName: 'Test Company'),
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
  Future<DemoInfo?> getDemoInfo() async => demoInfo;
}

void main() {
  late MockSecureStorage mockStorage;
  late MockAuthRepository mockRepo;

  setUp(() {
    FlutterSecureStorage.setMockInitialValues({});
    mockStorage = MockSecureStorage();
    mockRepo = MockAuthRepository();
  });

  Widget createWidgetUnderTest() {
    return ProviderScope(
      overrides: [
        secureStorageProvider.overrideWithValue(mockStorage),
        authRepositoryProvider.overrideWithValue(mockRepo),
      ],
      child: const CheckbookApp(),
    );
  }

  testWidgets('Login form validation shows errors on empty submit', (WidgetTester tester) async {
    await tester.pumpWidget(createWidgetUnderTest());
    await tester.pumpAndSettle(); // Wait for router to settle on /login

    expect(find.text('CHECKBOOK ERP'), findsOneWidget);

    await tester.tap(find.text('LOGIN'));
    await tester.pump();

    expect(find.text('Please enter username'), findsOneWidget);
    expect(find.text('Please enter password'), findsOneWidget);
  });

  testWidgets('Password visibility toggle works', (WidgetTester tester) async {
    await tester.pumpWidget(createWidgetUnderTest());
    await tester.pumpAndSettle();

    final passwordField = find.byType(TextField).last;
    expect(tester.widget<TextField>(passwordField).obscureText, isTrue);

    await tester.tap(find.byIcon(Icons.visibility_off));
    await tester.pump();

    final passwordFieldAfter = find.byType(TextField).last;
    expect(tester.widget<TextField>(passwordFieldAfter).obscureText, isFalse);
  });

  testWidgets('Successful login navigates to company selection', (WidgetTester tester) async {
    await tester.pumpWidget(createWidgetUnderTest());
    await tester.pumpAndSettle();

    await tester.enterText(find.byType(TextFormField).first, 'admin');
    await tester.enterText(find.byType(TextFormField).last, 'password');
    
    await tester.tap(find.text('LOGIN'));
    await tester.pump(); // Start loading
    await tester.pumpAndSettle(); // Finish loading & navigate

    expect(find.text('Select Company'), findsOneWidget);
    expect(find.text('Test Company'), findsOneWidget);
    expect(find.text('+ Create New Company'), findsOneWidget);
    expect(mockStorage.token, 'fake-jwt');
  });

  testWidgets('Failed login shows error message', (WidgetTester tester) async {
    mockRepo.shouldFail = true;
    await tester.pumpWidget(createWidgetUnderTest());
    await tester.pumpAndSettle();

    await tester.enterText(find.byType(TextFormField).first, 'admin');
    await tester.enterText(find.byType(TextFormField).last, 'wrong');
    
    await tester.tap(find.text('LOGIN'));
    await tester.pump(); 
    await tester.pumpAndSettle(); 

    expect(find.text('Invalid username or password.'), findsOneWidget);
    expect(mockStorage.token, isNull);
  });

  testWidgets('Enter to submit triggers login', (WidgetTester tester) async {
    await tester.pumpWidget(createWidgetUnderTest());
    await tester.pumpAndSettle();

    await tester.enterText(find.byType(TextFormField).first, 'admin');
    await tester.enterText(find.byType(TextFormField).last, 'password');
    
    await tester.testTextInput.receiveAction(TextInputAction.done);
    await tester.pump();
    await tester.pumpAndSettle();

    expect(find.text('Select Company'), findsOneWidget);
  });

  testWidgets('Secure session initialization redirects to company selection if token exists', (WidgetTester tester) async {
    mockStorage.token = 'existing-token';
    await tester.pumpWidget(createWidgetUnderTest());
    await tester.pumpAndSettle();

    expect(find.text('Select Company'), findsOneWidget);
  });

  testWidgets('Logout clears session and navigates to login', (WidgetTester tester) async {
    mockStorage.token = 'existing-token';
    await tester.pumpWidget(createWidgetUnderTest());
    await tester.pumpAndSettle();

    await tester.tap(find.text('Open →').first);
    await tester.pumpAndSettle();

    expect(find.byKey(const Key('topbar_brand_logo')), findsOneWidget);

    await tester.tap(find.byIcon(PhosphorIconsRegular.signOut));
    await tester.pumpAndSettle();

    expect(find.text('Username'), findsOneWidget);
    expect(mockStorage.token, isNull);
  });

  testWidgets(
      'Login trims username whitespace, preserves password whitespace, and disables autocorrect',
      (WidgetTester tester) async {
    await tester.pumpWidget(createWidgetUnderTest());
    await tester.pumpAndSettle();

    final textFields = tester.widgetList<TextField>(find.byType(TextField)).toList();
    expect(textFields.length, 2);
    for (final tf in textFields) {
      expect(tf.autocorrect, isFalse);
      expect(tf.enableSuggestions, isFalse);
      expect(tf.textCapitalization, TextCapitalization.none);
    }

    await tester.enterText(find.byType(TextFormField).first, '  admin  ');
    await tester.enterText(find.byType(TextFormField).last, ' secret123 ');

    await tester.tap(find.text('LOGIN'));
    await tester.pump();
    await tester.pumpAndSettle();

    expect(mockRepo.lastLoginRequest, isNotNull);
    expect(mockRepo.lastLoginRequest!.userName, 'admin');
    expect(mockRepo.lastLoginRequest!.password, ' secret123 ');
  });

  testWidgets(
      'LoginScreen renders cleanly at both 1280x800 and 400x800 without overflow',
      (WidgetTester tester) async {
    addTearDown(tester.view.resetPhysicalSize);
    addTearDown(tester.view.resetDevicePixelRatio);
    tester.view.devicePixelRatio = 1.0;

    // Desktop split-layout (1280x800)
    tester.view.physicalSize = const Size(1280, 800);
    await tester.pumpWidget(createWidgetUnderTest());
    await tester.pumpAndSettle();

    expect(tester.takeException(), isNull);
    expect(find.text('CHECKBOOK ERP'), findsOneWidget);
    expect(find.text('LOGIN'), findsOneWidget);
    expect(find.text('Smart Accounting.\nVerified Every Entry.'), findsOneWidget);
    expect(find.text('Cloud Verified · v$kAppVersion'), findsOneWidget);

    // Compact / mobile layout (400x800)
    tester.view.physicalSize = const Size(400, 800);
    await tester.pumpAndSettle();

    expect(tester.takeException(), isNull);
    expect(find.text('CHECKBOOK ERP'), findsOneWidget);
    expect(find.text('LOGIN'), findsOneWidget);
    expect(find.text('Smart Accounting.\nVerified Every Entry.'), findsNothing);
    expect(find.text('Cloud Verified · v$kAppVersion'), findsOneWidget);
  });

  testWidgets(
      'Public Demo 1-Click Fill button is hidden by default when demoInfo is null',
      (WidgetTester tester) async {
    await tester.pumpWidget(createWidgetUnderTest());
    await tester.pumpAndSettle();

    expect(find.byKey(const Key('demo_fill_button')), findsNothing);
    expect(find.text('Try Demo Traders (1-Click Fill)'), findsNothing);
  });

  testWidgets(
      'Public Demo 1-Click Fill button shows when enabled and fills credentials',
      (WidgetTester tester) async {
    mockRepo.demoInfo = const DemoInfo(
      enabled: true,
      username: 'superadmin',
      password: 'DemoOnlyPassword_AtLeast24Chars!',
      companyName: 'Demo Traders',
    );

    await tester.pumpWidget(createWidgetUnderTest());
    await tester.pumpAndSettle();

    final demoBtn = find.byKey(const Key('demo_fill_button'));
    expect(demoBtn, findsOneWidget);
    expect(find.text('Try Demo Traders (1-Click Fill)'), findsOneWidget);

    await tester.tap(demoBtn);
    await tester.pump();

    final usernameField = tester.widget<TextFormField>(find.byType(TextFormField).first);
    final passwordField = tester.widget<TextFormField>(find.byType(TextFormField).last);
    expect(usernameField.controller?.text, 'superadmin');
    expect(passwordField.controller?.text, 'DemoOnlyPassword_AtLeast24Chars!');

    await tester.tap(find.text('LOGIN'));
    await tester.pump();
    await tester.pumpAndSettle();

    expect(mockRepo.lastLoginRequest, isNotNull);
    expect(mockRepo.lastLoginRequest!.userName, 'superadmin');
    expect(mockRepo.lastLoginRequest!.password, 'DemoOnlyPassword_AtLeast24Chars!');
    expect(find.text('Select Company'), findsOneWidget);
  });
}


