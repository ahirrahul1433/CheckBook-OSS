import 'package:checkbook/core/widgets/searchable_entity_dropdown.dart';
import 'package:checkbook/core/widgets/smart_date_field.dart';
import 'package:checkbook/features/ai/domain/ai_models.dart';
import 'package:checkbook/features/ai/presentation/ai_providers.dart';
import 'package:checkbook/features/auth/domain/auth_models.dart';
import 'package:checkbook/features/auth/presentation/auth_notifier.dart';
import 'package:checkbook/features/company/data/financial_year_repository.dart';
import 'package:checkbook/features/company/domain/financial_year_models.dart';
import 'package:checkbook/features/dashboard/domain/dashboard_models.dart';
import 'package:checkbook/features/dashboard/presentation/dashboard_controller.dart';
import 'package:checkbook/features/dashboard/presentation/dashboard_shell.dart';
import 'package:checkbook/features/dashboard/presentation/workspace_tabs_controller.dart';
import 'package:checkbook/features/inventory/domain/inventory_models.dart';
import 'package:checkbook/features/inventory/presentation/inventory_providers.dart';
import 'package:checkbook/features/inventory/presentation/inventory_screen.dart';
import 'package:checkbook/features/orders/domain/order_models.dart';
import 'package:checkbook/features/orders/presentation/order_providers.dart';
import 'package:checkbook/features/orders/presentation/trade_orders_tab.dart';
import 'package:checkbook/features/parties/domain/party_models.dart';
import 'package:checkbook/features/parties/presentation/party_master_screen.dart';
import 'package:checkbook/features/parties/presentation/party_providers.dart';
import 'package:checkbook/features/sales/domain/invoice_models.dart';
import 'package:checkbook/features/sales/presentation/invoice_providers.dart';
import 'package:checkbook/features/sales/presentation/sales_screen.dart';
import 'package:checkbook/features/vouchers/domain/cash_bank_filter.dart';
import 'package:checkbook/features/vouchers/domain/voucher_models.dart';
import 'package:checkbook/features/vouchers/presentation/smart_entry_dialog.dart';
import 'package:checkbook/features/vouchers/presentation/voucher_providers.dart';
import 'package:checkbook/features/vouchers/presentation/vouchers_screen.dart';
import 'package:flutter/services.dart';
import 'package:flutter_riverpod/flutter_riverpod.dart';
import 'package:flutter_test/flutter_test.dart';
import 'package:material_ui/material_ui.dart';

class _TestAuthNotifier extends AuthNotifier {
  @override
  AuthState build() {
    return AuthState(
      status: AuthStatus.authenticated,
      user: LoginResponse(
        message: 'OK',
        token: 'fake-token',
        userId: 1,
        companyId: 1,
        fullName: 'Rahul Admin',
        userName: 'admin',
        role: 'Admin',
      ),
      activeContext: CompanyContextResponse(
        company: AuthorizedCompany(id: 1, companyName: 'Demo Traders'),
        financialYear: {'id': 1, 'yearName': '2026-2027'},
        accessMode: 'ReadWrite',
      ),
    );
  }

  @override
  Future<void> fetchAuthorizedCompanies() async {}
}

final _sampleAccounts = <AccountDto>[
  const AccountDto(
    id: 1,
    accountCode: 'AST001',
    accountName: 'Cash in Hand',
    accountGroup: 'Cash-in-hand',
    isActive: true,
  ),
  const AccountDto(
    id: 2,
    accountCode: 'AST002',
    accountName: 'HDFC Bank',
    accountGroup: 'Bank Accounts',
    isActive: true,
  ),
  const AccountDto(
    id: 3,
    accountCode: 'AST003',
    accountName: 'Patel Traders',
    accountGroup: 'Sundry Debtors',
    isActive: true,
  ),
  const AccountDto(
    id: 4,
    accountCode: 'EXP010',
    accountName: 'Bank Charges',
    accountGroup: 'Indirect Expenses',
    isActive: true,
  ),
  const AccountDto(
    id: 5,
    accountCode: 'EXP011',
    accountName: 'Cashback Discount',
    accountGroup: 'Indirect Expenses',
    isActive: true,
  ),
  const AccountDto(
    id: 6,
    accountCode: 'AST050',
    accountName: 'Closing Stock Inventory',
    accountGroup: 'Stock-in-Hand',
    isActive: true,
  ),
];

final _sampleProducts = <ProductDto>[
  ProductDto(
    id: 101,
    productCode: 'PRD001',
    productName: 'Cotton Yarn 40s',
    barcode: '8901001',
    hsnCode: '5205',
    category: 'Yarn',
    description: '40s Combed',
    unit: 'KG',
    purchasePrice: 210,
    salePrice: 250,
    gstPercent: 5,
    currentStock: 100,
    reorderLevel: 10,
    isStockItem: true,
    isActive: true,
  ),
  ProductDto(
    id: 102,
    productCode: 'PRD002',
    productName: 'Polyester Thread',
    barcode: '8901002',
    hsnCode: '5402',
    category: 'Yarn',
    description: 'Thread',
    unit: 'PCS',
    purchasePrice: 90,
    salePrice: 120,
    gstPercent: 12,
    currentStock: 50,
    reorderLevel: 5,
    isStockItem: true,
    isActive: true,
  ),
];

final _sampleParties = <PartyDto>[
  const PartyDto(
    id: 11,
    accountId: 3,
    partyName: 'Patel Traders',
    partyType: 'Customer',
    accountGroup: 'Sundry Debtors',
    gstin: '24AAAAA0000A1Z5',
    registrationType: 1,
    mobileNo: '9876543210',
    email: '',
    address: 'Surat',
    creditDays: 30,
    creditLimit: 50000,
    openingBalance: 0,
  ),
];

final _sampleWarehouses = <WarehouseDto>[
  const WarehouseDto(
    id: 1,
    warehouseName: 'Main Godown',
    warehouseCode: 'WH01',
    isActive: true,
  ),
];

Widget _buildScopedApp(
  Widget child, {
  List<AccountDto>? accounts,
  _TestAuthNotifier? authNotifier,
}) {
  final auth = authNotifier ?? _TestAuthNotifier();
  return ProviderScope(
    key: UniqueKey(),
    overrides: [
      authNotifierProvider.overrideWith(() => auth),
      aiPendingCountProvider.overrideWith((ref) async => 2),
      aiInsightsProvider.overrideWith(
        (ref) async => AiInsightsResponseDto.fromJson(const {}),
      ),
      aiAnomaliesProvider.overrideWith((ref) async => <AiAnomalyAlertDto>[]),
      financialYearsProvider.overrideWith((ref) async => <FinancialYearDto>[]),
      dashboardInitProvider.overrideWith(
        (ref) async => DashboardInitDto.fromJson(const {}),
      ),
      dashboardWidgetsProvider.overrideWith(
        (ref) async => DashboardWidgetsDto.fromJson(const {}),
      ),
      dashboardTrendProvider.overrideWith(
        (ref, period) async => <DashboardTrendPointDto>[],
      ),
      accountingHealthCheckProvider.overrideWith(
        (ref) async => AccountingHealthReportDto.fromJson(const {}),
      ),
      invoicesListProvider.overrideWith((ref) async => <InvoiceDto>[]),
      vouchersListProvider.overrideWith((ref) async => <VoucherResponseDto>[]),
      pendingChequesProvider.overrideWith((ref) async => <PendingChequeDto>[]),
      tradeOrdersProvider.overrideWith(
        (ref, includeCancelled) async => <TradeOrderDto>[],
      ),
      accountsListProvider
          .overrideWith((ref) async => accounts ?? _sampleAccounts),
      partiesListProvider.overrideWith((ref) async => _sampleParties),
      accountGroupsListProvider.overrideWith((ref) async => <AccountGroupDto>[]),
      productsListProvider.overrideWith((ref) async => _sampleProducts),
      warehousesListProvider.overrideWith((ref) async => _sampleWarehouses),
      productCategoriesProvider
          .overrideWith((ref) async => <ProductCategoryDto>[]),
      productGroupsProvider.overrideWith((ref) async => <ProductGroupDto>[]),
      expiringStockProvider.overrideWith((ref) async => <ExpiringStockDto>[]),
    ],
    child: MaterialApp(home: child),
  );
}

void main() {
  group('#4 Cash & Bank strict filter', () {
    test('isCashOrBankAccount allows only Cash-in-hand / Bank Accounts', () {
      expect(isCashOrBankAccount(_sampleAccounts[0]), isTrue); // Cash-in-hand
      expect(isCashOrBankAccount(_sampleAccounts[1]), isTrue); // Bank Accounts
      expect(isCashOrBankAccount(_sampleAccounts[2]), isFalse); // Debtors
      expect(isCashOrBankAccount(_sampleAccounts[3]), isFalse); // Bank Charges
      expect(isCashOrBankAccount(_sampleAccounts[4]), isFalse); // Cashback
      expect(isCashOrBankAccount(_sampleAccounts[5]), isFalse); // Inventory

      // Legacy blank group fallback only allows AST001 / AST002
      expect(
        isCashOrBankAccount(const AccountDto(
          id: 90,
          accountCode: 'AST001',
          accountName: 'Legacy Cash',
          accountGroup: '',
          isActive: true,
        )),
        isTrue,
      );
      expect(
        isCashOrBankAccount(const AccountDto(
          id: 91,
          accountCode: 'AST002',
          accountName: 'Legacy Bank',
          accountGroup: '',
          isActive: true,
        )),
        isTrue,
      );
      expect(
        isCashOrBankAccount(const AccountDto(
          id: 92,
          accountCode: 'EXP999',
          accountName: 'Bank Expense',
          accountGroup: '',
          isActive: true,
        )),
        isFalse,
      );
    });

    testWidgets(
      'Payment, Contra & SmartEntry strictly filter Cash/Bank and Quick Register uses dd/MM/yyyy',
      (tester) async {
        tester.view.physicalSize = const Size(2400, 1400);
        tester.view.devicePixelRatio = 1.0;
        addTearDown(tester.view.reset);

        await tester.pumpWidget(
          _buildScopedApp(
            const Scaffold(
              body: VoucherFormWorkspace(
                voucherType: 'Contra',
                wrapInDialog: false,
              ),
            ),
          ),
        );
        await tester.pumpAndSettle();

        final dropdowns = tester
            .widgetList<SearchableDropdownField<AccountDto>>(
              find.byType(SearchableDropdownField<AccountDto>),
            )
            .toList();
        expect(dropdowns.length, 2);
        for (final dd in dropdowns) {
          final names = dd.items.map((a) => a.accountName).toList();
          expect(names, containsAll(['Cash in Hand', 'HDFC Bank']));
          expect(names, isNot(contains('Patel Traders')));
          expect(names, isNot(contains('Bank Charges')));
          expect(names, isNot(contains('Cashback Discount')));
          expect(names, isNot(contains('Closing Stock Inventory')));
        }

        // Quick Register date format check (dd/MM/yyyy, not yyyy-MM-dd)
        await tester.pumpWidget(
          _buildScopedApp(
            const Scaffold(
              body: VouchersScreen(
                initialMode: VoucherScreenMode.quickRegister,
              ),
            ),
          ),
        );
        await tester.pumpAndSettle();
        final today = DateTime.now();
        final todayDdMmYyyy = SmartDateParser.formatDdMmYyyy(today);
        final todayYyyyMmDd = today.toIso8601String().split('T').first;
        expect(find.text(todayDdMmYyyy), findsAtLeastNWidgets(2));
        expect(find.text(todayYyyyMmDd), findsNothing);

        // Smart Entry with zero Cash/Bank accounts excludes Debtors & Expenses
        await tester.pumpWidget(
          _buildScopedApp(
            Builder(
              builder: (ctx) => Scaffold(
                body: Center(
                  child: ElevatedButton(
                    onPressed: () => showSmartEntryDialog(ctx),
                    child: const Text('Open Smart Entry'),
                  ),
                ),
              ),
            ),
            accounts: [_sampleAccounts[2], _sampleAccounts[3]],
          ),
        );
        await tester.pumpAndSettle();
        await tester.tap(find.text('Open Smart Entry'));
        await tester.pumpAndSettle();
        final smartCashDropdown = tester.widget<SearchableDropdownField<AccountDto>>(
          find.byWidgetPredicate(
            (w) =>
                w is SearchableDropdownField<AccountDto> &&
                w.label == 'Cash / Bank Account',
          ),
        );
        expect(smartCashDropdown.items, isEmpty);
        expect(smartCashDropdown.hintText, 'No Cash / Bank ledger');
      },
    );
  });

  group('#14 Sidebar Collapse & Resize + #15 Multi-Tab Workspace + #13 Inline Forms', () {
    testWidgets(
      'Sidebar collapses to 64px, resizes 180-300px, tabs preserve state, and inline forms open in tabs',
      (tester) async {
        tester.view.physicalSize = const Size(2400, 1400);
        tester.view.devicePixelRatio = 1.0;
        addTearDown(tester.view.reset);

        await tester.pumpWidget(_buildScopedApp(const DashboardShell()));
        await tester.pumpAndSettle();

        final sidebarFinder =
            find.byKey(const Key('desktop_sidebar_container'));
        expect(tester.getSize(sidebarFinder).width, 228.0);

        // Resize drag handle +50px -> 278px, then clamp max 300px & min 180px
        final handleFinder = find.byKey(const Key('sidebar_resize_handle'));
        await tester.drag(handleFinder, const Offset(50, 0));
        await tester.pump();
        expect(tester.getSize(sidebarFinder).width, 278.0);

        await tester.drag(handleFinder, const Offset(-150, 0));
        await tester.pump();
        expect(tester.getSize(sidebarFinder).width, 180.0);

        // Collapse toggle -> 64px
        await tester.tap(find.byKey(const Key('sidebar_collapse_toggle')));
        await tester.pumpAndSettle();
        expect(tester.getSize(sidebarFinder).width, 64.0);

        // Expand back -> 180px
        await tester.tap(find.byKey(const Key('sidebar_collapse_toggle')));
        await tester.pumpAndSettle();
        expect(tester.getSize(sidebarFinder).width, 180.0);

        // Default Dashboard tab is open
        expect(find.byKey(const Key('workspace_tab_mod:dashboard')),
            findsOneWidget);

        // Open Sales via sidebar & switch segment state to Sales Return
        await tester.tap(find.text('Sales').first);
        await tester.pumpAndSettle();
        expect(
            find.byKey(const Key('workspace_tab_mod:sales')), findsOneWidget);
        await tester.tap(find.text('Sales Return'));
        await tester.pumpAndSettle();
        expect(find.text('New Sales Return'), findsOneWidget);

        // Switch back to Dashboard via sidebar, then back to Sales -> state preserved
        await tester.tap(find.text('Dashboard').first);
        await tester.pumpAndSettle();
        await tester.tap(find.text('Sales').first);
        await tester.pumpAndSettle();
        expect(find.text('New Sales Return'), findsOneWidget);

        // #13 New Sale opens inline inside workspace tab (no Dialog)
        await tester.tap(find.text('Sales Invoice'));
        await tester.pumpAndSettle();
        await tester.tap(find.widgetWithText(ElevatedButton, 'New Sale'));
        await tester.pumpAndSettle();
        expect(find.byType(Dialog), findsNothing);
        expect(find.text('New Sales Invoice'), findsOneWidget);
        expect(
            find.byKey(const Key('workspace_tab_form:invoiceForm:1')),
            findsOneWidget);

        // #13 New Sales Return opens inline inside its own tab
        await tester.tap(find.byKey(const Key('workspace_tab_mod:sales')));
        await tester.pumpAndSettle();
        await tester.tap(find.text('Sales Return'));
        await tester.pumpAndSettle();
        await tester.tap(find.text('New Sales Return'));
        await tester.pumpAndSettle();
        expect(find.text('New Sales Return'), findsWidgets);
        expect(
            find.byKey(const Key('workspace_tab_form:invoiceForm:2')),
            findsOneWidget);

        // Close untouched inline tab immediately without confirm dialog
        await tester.tap(
            find.byKey(const Key('workspace_tab_close_form:invoiceForm:2')));
        await tester.pumpAndSettle();
        expect(find.text('Discard unsaved changes?'), findsNothing);
        expect(
            find.byKey(const Key('workspace_tab_form:invoiceForm:2')),
            findsNothing);

        // #2 Unsaved changes guard when dirty on workspace tab
        await tester.tap(
            find.byKey(const Key('workspace_tab_form:invoiceForm:1')));
        await tester.pumpAndSettle();
        await tester.enterText(
            find.widgetWithText(TextFormField, 'Narration / Remarks'),
            'Draft note');
        await tester.pump();
        expect(
            find.byKey(
                const Key('workspace_tab_dirty_form:invoiceForm:1')),
            findsOneWidget);

        // Click × on dirty tab -> Discard dialog appears; Stay keeps tab; Discard closes it
        await tester.tap(
            find.byKey(const Key('workspace_tab_close_form:invoiceForm:1')));
        await tester.pumpAndSettle();
        expect(find.text('Discard unsaved changes?'), findsOneWidget);
        await tester.tap(find.text('Stay'));
        await tester.pumpAndSettle();
        expect(
            find.byKey(const Key('workspace_tab_form:invoiceForm:1')),
            findsOneWidget);

        await tester.tap(
            find.byKey(const Key('workspace_tab_close_form:invoiceForm:1')));
        await tester.pumpAndSettle();
        await tester.tap(find.text('Discard & Close'));
        await tester.pumpAndSettle();
        expect(
            find.byKey(const Key('workspace_tab_form:invoiceForm:1')),
            findsNothing);
      },
    );

    test('WorkspaceTabsController resets all tabs cleanly on resetAll()', () {
      final container = ProviderContainer();
      addTearDown(container.dispose);

      final ctrl = container.read(workspaceTabsProvider.notifier);
      ctrl.openOrActivateSingleton(
        id: 'mod:sales',
        kind: WorkspaceTabKind.sales,
        title: 'Sales',
        icon: Icons.receipt,
      );
      ctrl.openNewInstance(
        kind: WorkspaceTabKind.invoiceForm,
        title: 'New Sale',
        icon: Icons.receipt,
      );
      expect(container.read(workspaceTabsProvider).tabs.length, 3);

      ctrl.resetAll();
      final resetState = container.read(workspaceTabsProvider);
      expect(resetState.tabs.length, 1);
      expect(resetState.activeTab.id, 'mod:dashboard');
    });

    test('F11: evicts LRU non-active clean tab at 12-tab cap, preserving dashboard', () {
      final container = ProviderContainer();
      addTearDown(container.dispose);

      final ctrl = container.read(workspaceTabsProvider.notifier);
      // Starts with mod:dashboard (non-closable). Add 11 clean form tabs -> 12 total.
      final openedIds = <String>[];
      for (int i = 0; i < 11; i++) {
        final id = ctrl.openNewInstance(
          kind: WorkspaceTabKind.invoiceForm,
          title: 'Sale $i',
          icon: Icons.receipt,
        );
        expect(id, isNotNull);
        openedIds.add(id!);
      }
      expect(container.read(workspaceTabsProvider).tabs.length,
          WorkspaceTabsController.maxOpenTabs);

      // Touch the first opened tab so the SECOND opened tab becomes LRU clean candidate.
      ctrl.activate(openedIds.first);

      // Opening a 13th tab must keep total == 12, preserve dashboard & active tab, and evict LRU (openedIds[1]).
      final id13 = ctrl.openNewInstance(
        kind: WorkspaceTabKind.invoiceForm,
        title: 'Sale 12',
        icon: Icons.receipt,
      );
      expect(id13, isNotNull);
      final stateAfter = container.read(workspaceTabsProvider);
      expect(stateAfter.tabs.length, WorkspaceTabsController.maxOpenTabs);
      expect(stateAfter.tabs.any((t) => t.id == 'mod:dashboard'), isTrue);
      expect(stateAfter.tabs.any((t) => t.id == openedIds[0]), isTrue);
      expect(stateAfter.tabs.any((t) => t.id == openedIds[1]), isFalse);
      expect(stateAfter.tabs.any((t) => t.id == id13), isTrue);
    });

    test('F11: refuses to evict dirty tabs when all closable tabs have unsaved changes', () {
      final container = ProviderContainer();
      addTearDown(container.dispose);

      final ctrl = container.read(workspaceTabsProvider.notifier);
      for (int i = 0; i < 11; i++) {
        final id = ctrl.openNewInstance(
          kind: WorkspaceTabKind.invoiceForm,
          title: 'Dirty $i',
          icon: Icons.edit_note,
        );
        ctrl.setDirty(id!, true);
      }

      final blockedId = ctrl.openNewInstance(
        kind: WorkspaceTabKind.invoiceForm,
        title: 'Overflow Tab',
        icon: Icons.edit_note,
      );
      expect(blockedId, isNull);
      final state = container.read(workspaceTabsProvider);
      expect(state.tabs.length, WorkspaceTabsController.maxOpenTabs);
      expect(state.tabLimitNotice, isNotNull);
      expect(state.tabLimitEventId, greaterThan(0));
    });
  });

  group('#6 SmartDateField focus skip + #7 Esc clear line product + #2 Master guards', () {
    testWidgets(
      'SmartDateField Tab/nextFocus skips calendar icon and never pops calendar automatically',
      (tester) async {
        final f1 = FocusNode();
        final fDate = FocusNode();
        final f2 = FocusNode();
        addTearDown(() {
          f1.dispose();
          fDate.dispose();
          f2.dispose();
        });

        await tester.pumpWidget(
          _buildScopedApp(
            Scaffold(
              body: Column(
                children: [
                  TextField(focusNode: f1),
                  SmartDateField(
                    label: 'Entry Date',
                    focusNode: fDate,
                    value: DateTime(2026, 4, 1),
                    firstDate: DateTime(2020),
                    lastDate: DateTime(2035),
                    onChanged: (_) {},
                  ),
                  TextField(focusNode: f2),
                ],
              ),
            ),
          ),
        );
        await tester.pumpAndSettle();

        f1.requestFocus();
        await tester.pump();
        expect(f1.hasFocus, isTrue);

        FocusManager.instance.primaryFocus?.nextFocus();
        await tester.pump();
        expect(fDate.hasFocus, isTrue);

        // Next focus jumps straight to f2, skipping the trailing calendar button
        FocusManager.instance.primaryFocus?.nextFocus();
        await tester.pump();
        expect(f2.hasFocus, isTrue);
        expect(find.byType(DatePickerDialog), findsNothing);
      },
    );

    testWidgets(
      '#7 Esc inside Invoice product field clears only selected product and keeps form open',
      (tester) async {
        tester.view.physicalSize = const Size(2400, 1400);
        tester.view.devicePixelRatio = 1.0;
        addTearDown(tester.view.reset);

        await tester.pumpWidget(
          _buildScopedApp(
            const Scaffold(
              body: InvoiceFormWorkspace(
                isPurchase: false,
                wrapInDialog: false,
              ),
            ),
          ),
        );
        await tester.pumpAndSettle();

        final productField = find.widgetWithText(
            TextFormField, 'Type name, code, or scan barcode...');
        await tester.tap(productField.first);
        await tester.pumpAndSettle();
        await tester.enterText(productField.first, 'Cotton');
        await tester.pumpAndSettle();
        await tester.tap(find.text('Cotton Yarn 40s').last);
        await tester.pumpAndSettle();
        expect(
          tester.widget<TextFormField>(productField.first).controller?.text,
          'Cotton Yarn 40s',
        );

        // Re-focus product field and press Esc -> clears ONLY selected product
        await tester.tap(productField.first);
        await tester.pumpAndSettle();
        await tester.sendKeyEvent(LogicalKeyboardKey.escape);
        await tester.pumpAndSettle();

        expect(find.text('New Sales Invoice'), findsOneWidget);
        expect(
          tester.widget<TextFormField>(productField.first).controller?.text,
          isEmpty,
        );
      },
    );

    testWidgets(
      '#2 Product, Party, and Trade Order dialogs guard unsaved changes on Cancel/Esc',
      (tester) async {
        tester.view.physicalSize = const Size(2400, 1400);
        tester.view.devicePixelRatio = 1.0;
        addTearDown(tester.view.reset);

        // Product dialog dirty guard
        await tester.pumpWidget(
          _buildScopedApp(const Scaffold(body: InventoryScreen())),
        );
        await tester.pumpAndSettle();
        await tester.tap(find.text('Add Product'));
        await tester.pumpAndSettle();
        await tester.enterText(
            find.widgetWithText(TextFormField, 'Product Name *'), 'Steel Bolt');
        await tester.pump();
        await tester.tap(find.text('Cancel'));
        await tester.pumpAndSettle();
        expect(find.text('Discard unsaved changes?'), findsOneWidget);
        await tester.tap(find.text('Discard & Close'));
        await tester.pumpAndSettle();
        expect(find.text('Add Product'), findsOneWidget);

        // Party dialog dirty guard
        await tester.pumpWidget(
          _buildScopedApp(const Scaffold(body: PartyMasterScreen())),
        );
        await tester.pumpAndSettle();
        await tester.tap(find.text('Add Account'));
        await tester.pumpAndSettle();
        await tester.enterText(
            find.widgetWithText(TextFormField, 'Firm Name / પેઢીનું નામ *'),
            'Apex Textiles');
        await tester.pump();
        await tester.tap(find.text('Cancel'));
        await tester.pumpAndSettle();
        expect(find.text('Discard unsaved changes?'), findsOneWidget);
        await tester.tap(find.text('Discard & Close'));
        await tester.pumpAndSettle();

        // Trade Order dialog dirty guard on Esc
        await tester.pumpWidget(
          _buildScopedApp(const Scaffold(body: TradeOrdersTab(isPurchase: false))),
        );
        await tester.pumpAndSettle();
        await tester.tap(find.text('New Quote / Order'));
        await tester.pumpAndSettle();
        await tester.enterText(
            find.widgetWithText(TextFormField, 'Notes'), 'Rush order');
        await tester.pump();
        await tester.sendKeyEvent(LogicalKeyboardKey.escape);
        await tester.pumpAndSettle();
        expect(find.text('Discard unsaved changes?'), findsOneWidget);
      },
    );
  });
}
