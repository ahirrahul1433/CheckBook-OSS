import 'package:checkbook/app/theme/theme.dart';
import 'package:checkbook/core/shortcuts/keyboard_list_navigator.dart';
import 'package:checkbook/core/widgets/searchable_entity_dropdown.dart';
import 'package:checkbook/features/auth/domain/auth_models.dart';
import 'package:checkbook/features/auth/presentation/auth_notifier.dart';
import 'package:checkbook/features/company/data/financial_year_repository.dart';
import 'package:checkbook/features/company/domain/company_models.dart';
import 'package:checkbook/features/company/presentation/company_master_controller.dart';
import 'package:checkbook/features/company/presentation/company_master_screen.dart';
import 'package:checkbook/features/parties/data/party_repository.dart';
import 'package:checkbook/features/parties/domain/party_models.dart';
import 'package:checkbook/features/parties/presentation/party_master_screen.dart';
import 'package:checkbook/features/parties/presentation/party_providers.dart';
import 'package:dio/dio.dart';
import 'package:flutter/services.dart';
import 'package:flutter_riverpod/flutter_riverpod.dart';
import 'package:flutter_test/flutter_test.dart';
import 'package:material_ui/material_ui.dart';

class _FakeAuthNotifier extends AuthNotifier {
  @override
  AuthState build() {
    return AuthState(
      status: AuthStatus.authenticated,
      user: LoginResponse(
        message: 'ok',
        token: 'tok',
        userId: 1,
        companyId: 1,
        fullName: 'Admin',
        userName: 'admin',
        role: 'SuperAdmin',
      ),
      activeContext: CompanyContextResponse(
        company: AuthorizedCompany(id: 1, companyName: 'Demo Traders'),
        financialYear: {'id': 1, 'yearName': '2026-27'},
        accessMode: 'ReadWrite',
      ),
    );
  }
}

class _FakeCompanyMasterController extends CompanyMasterController {
  CompanyCreateDto? lastSaved;

  @override
  CompanyMasterState build() {
    return CompanyMasterState(
      company: CompanyDto(
        id: 1,
        companyName: 'Demo Traders',
        companyCode: 'ME01',
        city: 'Rajkot',
        pinCode: '360001',
        pan: 'AABCM1234F',
        ownerName: 'Admin',
        mobileNo: '9876543210',
        email: 'admin@demotraders.example',
        address: '150ft Ring Road',
        gstNo: '24AAAAA0000A1Z5',
        stateCode: '24',
        registrationType: RegistrationType.regular,
        businessType: CompanyBusinessTypes.partnership,
        isActive: true,
      ),
    );
  }

  @override
  Future<bool> saveCompany(CompanyCreateDto dto) async {
    lastSaved = dto;
    return true;
  }
}

class _FakePartyRepository extends PartyRepository {
  _FakePartyRepository() : super(Dio());

  final List<int> deactivatedIds = [];
  final List<int> reactivatedIds = [];

  @override
  Future<List<AccountGroupDto>> getAccountGroups({
    bool includeInactive = false,
  }) async {
    const all = [
      AccountGroupDto(
        id: 1,
        groupName: 'Sundry Debtors',
        nature: 'Asset',
        parentGroupName: 'Current Assets',
        isSystem: true,
        isActive: true,
        linkedAccountCount: 2,
      ),
      AccountGroupDto(
        id: 2,
        groupName: 'Legacy Export Group',
        nature: 'Income',
        parentGroupName: 'Direct Incomes',
        isSystem: false,
        isActive: false,
        linkedAccountCount: 1,
      ),
    ];
    if (includeInactive) return all;
    return all.where((g) => g.isActive).toList();
  }

  @override
  Future<AccountGroupDto> deactivateAccountGroup(int id) async {
    deactivatedIds.add(id);
    return const AccountGroupDto(
      id: 1,
      groupName: 'Sundry Debtors',
      nature: 'Asset',
      parentGroupName: 'Current Assets',
      isSystem: true,
      isActive: false,
      linkedAccountCount: 2,
    );
  }

  @override
  Future<AccountGroupDto> reactivateAccountGroup(int id) async {
    reactivatedIds.add(id);
    return const AccountGroupDto(
      id: 2,
      groupName: 'Legacy Export Group',
      nature: 'Income',
      parentGroupName: 'Direct Incomes',
      isSystem: false,
      isActive: true,
      linkedAccountCount: 1,
    );
  }
}

void main() {
  testWidgets(
    'KeyboardListNavigationController handles ArrowDown/Up/Home/End/Enter/F2/Escape and protects form/multiline inputs',
    (tester) async {
      final nav = KeyboardListNavigationController();
      addTearDown(nav.dispose);

      final searchFocus = FocusNode();
      final formFocus = FocusNode();
      final multiFocus = FocusNode();
      final listFocus = FocusNode();
      addTearDown(() {
        searchFocus.dispose();
        formFocus.dispose();
        multiFocus.dispose();
        listFocus.dispose();
      });

      int? openedIndex;
      int? editedIndex;
      bool escaped = false;

      await tester.pumpWidget(
        MaterialApp(
          home: Scaffold(
            body: Column(
              children: [
                Focus(
                  focusNode: listFocus,
                  child: const SizedBox(height: 10),
                ),
                TextField(focusNode: searchFocus),
                TextField(focusNode: formFocus),
                TextField(focusNode: multiFocus, maxLines: 4),
              ],
            ),
          ),
        ),
      );

      KeyDownEvent keyDown(LogicalKeyboardKey key) => KeyDownEvent(
            physicalKey: PhysicalKeyboardKey.arrowDown,
            logicalKey: key,
            timeStamp: Duration.zero,
          );

      bool send(LogicalKeyboardKey key) => nav.handleKeyEvent(
            keyDown(key),
            itemCount: 4,
            searchFocusNode: searchFocus,
            onOpenOrSelect: (i) => openedIndex = i,
            onEdit: (i) => editedIndex = i,
            onEscape: () => escaped = true,
          );

      // List focus mode
      listFocus.requestFocus();
      await tester.pump();

      expect(send(LogicalKeyboardKey.arrowDown), isTrue);
      expect(nav.selectedIndex, 1);
      expect(send(LogicalKeyboardKey.end), isTrue);
      expect(nav.selectedIndex, 3);
      expect(send(LogicalKeyboardKey.arrowDown), isTrue);
      expect(nav.selectedIndex, 3); // clamped
      expect(send(LogicalKeyboardKey.home), isTrue);
      expect(nav.selectedIndex, 0);
      expect(send(LogicalKeyboardKey.arrowUp), isTrue);
      expect(nav.selectedIndex, 0); // clamped
      expect(send(LogicalKeyboardKey.arrowDown), isTrue);
      expect(send(LogicalKeyboardKey.enter), isTrue);
      expect(openedIndex, 1);
      expect(send(LogicalKeyboardKey.f2), isTrue);
      expect(editedIndex, 1);
      expect(send(LogicalKeyboardKey.escape), isTrue);
      expect(escaped, isTrue);

      // Form TextField mode: arrows/home/end/enter MUST stay with the text cursor
      formFocus.requestFocus();
      await tester.pump();
      expect(send(LogicalKeyboardKey.arrowDown), isFalse);
      expect(send(LogicalKeyboardKey.arrowUp), isFalse);
      expect(send(LogicalKeyboardKey.home), isFalse);
      expect(send(LogicalKeyboardKey.end), isFalse);
      expect(send(LogicalKeyboardKey.enter), isFalse);

      // Multiline TextField mode: arrows MUST stay inside multiline editor
      multiFocus.requestFocus();
      await tester.pump();
      expect(send(LogicalKeyboardKey.arrowDown), isFalse);
      expect(send(LogicalKeyboardKey.arrowUp), isFalse);

      // Search Bar mode: ArrowUp/Down/Enter/F2 step list & open, Home/End stay free
      searchFocus.requestFocus();
      await tester.pump();
      openedIndex = null;
      editedIndex = null;
      expect(send(LogicalKeyboardKey.home), isFalse);
      expect(send(LogicalKeyboardKey.end), isFalse);
      expect(send(LogicalKeyboardKey.arrowDown), isTrue);
      expect(nav.selectedIndex, 2);
      expect(send(LogicalKeyboardKey.enter), isTrue);
      expect(openedIndex, 2);
      expect(send(LogicalKeyboardKey.f2), isTrue);
      expect(editedIndex, 2);
    },
  );

  testWidgets(
    'SearchableDropdownField keeps A-Z items visible, highlights prefix match, and selects via keyboard',
    (tester) async {
      String? selected;

      await tester.pumpWidget(
        MaterialApp(
          theme: AppTheme.lightTheme,
          home: Scaffold(
            body: Center(
              child: SizedBox(
                width: 320,
                child: StatefulBuilder(
                  builder: (context, setState) => SearchableDropdownField<String>(
                    items: const [
                      'Kiran Traders',
                      'Demo Traders',
                      'Patel Agro',
                    ],
                    value: selected,
                    label: 'Customer *',
                    labelBuilder: (s) => s,
                    onChanged: (v) => setState(() => selected = v),
                  ),
                ),
              ),
            ),
          ),
        ),
      );

      await tester.enterText(find.byType(TextFormField), 'Patel');
      await tester.pumpAndSettle();

      expect(find.text('Patel Agro', findRichText: true), findsOneWidget);
      // #8 Non-filtering typeahead keeps all items visible in A-Z order
      expect(find.text('Kiran Traders'), findsOneWidget);

      await tester.sendKeyEvent(LogicalKeyboardKey.arrowDown);
      await tester.pumpAndSettle();
      await tester.sendKeyEvent(LogicalKeyboardKey.enter);
      await tester.pumpAndSettle();

      expect(selected, 'Patel Agro');
    },
  );

  testWidgets(
    'CompanyMasterScreen displays BusinessType selector with Partnership option',
    (tester) async {
      tester.view.physicalSize = const Size(1400, 1000);
      tester.view.devicePixelRatio = 1.0;
      addTearDown(tester.view.resetPhysicalSize);
      addTearDown(tester.view.resetDevicePixelRatio);

      await tester.pumpWidget(
        ProviderScope(
          overrides: [
            authNotifierProvider.overrideWith(_FakeAuthNotifier.new),
            companyMasterControllerProvider
                .overrideWith(_FakeCompanyMasterController.new),
            financialYearsProvider.overrideWith((ref) async => const []),
          ],
          child: MaterialApp(
            theme: AppTheme.lightTheme,
            home: const CompanyMasterScreen(),
          ),
        ),
      );
      await tester.pumpAndSettle();

      expect(find.text('Business Constitution / Type'), findsOneWidget);
      expect(find.text('Partnership Firm'), findsOneWidget);
      expect(
        find.text('Includes Partner Drawings & Partner Remuneration groups.'),
        findsOneWidget,
      );
    },
  );

  testWidgets(
    'PartyMasterScreen Account Groups tab supports Show Inactive toggle and Deactivate/Reactivate actions',
    (tester) async {
      tester.view.physicalSize = const Size(1600, 1000);
      tester.view.devicePixelRatio = 1.0;
      addTearDown(tester.view.resetPhysicalSize);
      addTearDown(tester.view.resetDevicePixelRatio);

      final fakeRepo = _FakePartyRepository();

      await tester.pumpWidget(
        ProviderScope(
          overrides: [
            authNotifierProvider.overrideWith(_FakeAuthNotifier.new),
            partyRepositoryProvider.overrideWithValue(fakeRepo),
            partiesListProvider.overrideWith((ref) async => const []),
          ],
          child: MaterialApp(
            theme: AppTheme.lightTheme,
            home: const Scaffold(body: PartyMasterScreen(initialTab: 1)),
          ),
        ),
      );
      await tester.pumpAndSettle();

      expect(find.text('Sundry Debtors'), findsOneWidget);
      expect(find.text('Legacy Export Group'), findsNothing);

      // Deactivate Sundry Debtors via top ListActionToolbar
      await tester.tap(find.text('Sundry Debtors'));
      await tester.pumpAndSettle();
      await tester.tap(find.text('Deactivate'));
      await tester.pumpAndSettle();
      expect(fakeRepo.deactivatedIds, contains(1));

      // Toggle Show Inactive Groups
      await tester.tap(find.text('Show Inactive Groups'));
      await tester.pumpAndSettle();
      expect(find.text('Legacy Export Group'), findsOneWidget);
      expect(find.text('Inactive'), findsOneWidget);

      // Select inactive group row and Reactivate via top ListActionToolbar
      await tester.tap(find.text('Legacy Export Group'));
      await tester.pumpAndSettle();
      await tester.tap(find.text('Reactivate'));
      await tester.pumpAndSettle();
      expect(fakeRepo.reactivatedIds, contains(2));
    },
  );
}
