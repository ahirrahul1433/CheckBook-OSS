import 'package:checkbook/app/theme/theme.dart';
import 'package:checkbook/core/widgets/searchable_entity_dropdown.dart';
import 'package:checkbook/features/ai/presentation/ai_providers.dart';
import 'package:checkbook/features/auth/domain/auth_models.dart';
import 'package:checkbook/features/auth/presentation/auth_notifier.dart';
import 'package:checkbook/features/dashboard/domain/dashboard_models.dart';
import 'package:checkbook/features/dashboard/presentation/dashboard_controller.dart';
import 'package:checkbook/features/dashboard/presentation/dashboard_shell.dart';
import 'package:checkbook/features/inventory/domain/inventory_models.dart';
import 'package:checkbook/features/inventory/presentation/inventory_providers.dart';
import 'package:checkbook/features/inventory/presentation/inventory_screen.dart';
import 'package:checkbook/features/parties/domain/party_models.dart';
import 'package:checkbook/features/parties/presentation/party_master_screen.dart';
import 'package:checkbook/features/parties/presentation/party_providers.dart';
import 'package:checkbook/features/sales/data/invoice_repository.dart';
import 'package:checkbook/features/sales/domain/invoice_models.dart';
import 'package:checkbook/features/sales/presentation/invoice_providers.dart';
import 'package:checkbook/features/sales/presentation/sales_screen.dart';
import 'package:dio/dio.dart';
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
        fullName: 'SuperAdmin',
        userName: 'superadmin',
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

class _FakeInvoiceRepository extends InvoiceRepository {
  _FakeInvoiceRepository() : super(Dio());
  InvoiceCreateDto? lastCreated;

  @override
  Future<int> createInvoice(InvoiceCreateDto dto) async {
    lastCreated = dto;
    return 101;
  }
}

void main() {
  testWidgets('10-menu ERP sidebar renders and navigates cleanly',
      (tester) async {
    tester.view.physicalSize = const Size(1920, 1080);
    tester.view.devicePixelRatio = 1.0;
    addTearDown(tester.view.resetPhysicalSize);
    addTearDown(tester.view.resetDevicePixelRatio);

    await tester.pumpWidget(
      ProviderScope(
        overrides: [
          authNotifierProvider.overrideWith(() => _FakeAuthNotifier()),
          aiPendingCountProvider.overrideWith((ref) async => 2),
          dashboardInitProvider.overrideWith(
            (ref) async => DashboardInitDto(
              kpis: DashboardKpiDto(
                todaysSales: 0,
                monthlySales: 0,
                receivable: 0,
                payable: 0,
                cashBalance: 0,
                bankBalance: 0,
                stockValue: 0,
                netProfit: 0,
              ),
              pendingActions: DashboardPendingActionDto(
                overdueReceivables: 0,
                unpostedVouchers: 0,
                lowStock: 0,
                expiringStockCount: 0,
                pendingChequesCount: 0,
              ),
              inventoryAlerts: const [],
            ),
          ),
          dashboardWidgetsProvider.overrideWith(
            (ref) async => DashboardWidgetsDto.fromJson(const {}),
          ),
          dashboardTrendProvider.overrideWith((ref, period) async => const []),
          partiesListProvider.overrideWith((ref) async => const []),
          accountGroupsListProvider.overrideWith((ref) async => const []),
        ],
        child: MaterialApp(
          theme: AppTheme.lightTheme,
          home: const DashboardShell(),
        ),
      ),
    );
    await tester.pumpAndSettle();

    for (final label in [
      'Dashboard',
      'AI Inbox',
      'Sales',
      'Purchase',
      'General Entry',
      'Account',
      'Product',
      'Reports',
      'Company',
      'Settings',
    ]) {
      expect(find.text(label), findsWidgets);
    }

    // Navigate to Account menu
    await tester.tap(find.text('Account').first);
    await tester.pumpAndSettle();
    expect(find.text('Account Master'), findsOneWidget);
  });

  testWidgets('Sales Negative Stock Warning dialog allows saving with allowNegativeStock=true',
      (tester) async {
    tester.view.physicalSize = const Size(1280, 900);
    tester.view.devicePixelRatio = 1.0;
    addTearDown(tester.view.resetPhysicalSize);
    addTearDown(tester.view.resetDevicePixelRatio);

    final fakeInvRepo = _FakeInvoiceRepository();
    const testParty = PartyDto(
      id: 10,
      accountId: 20,
      partyName: 'Kiran Traders',
      partyType: 'Customer',
      mobileNo: '9876543210',
      gstin: '',
      registrationType: 3,
      creditDays: 0,
      openingBalance: 0,
    );
    const testProduct = ProductDto(
      id: 5,
      productCode: 'OIL-1L',
      productName: 'Groundnut Oil 1L',
      category: 'Oils',
      unit: 'PCS',
      purchasePrice: 150,
      salePrice: 180,
      gstPercent: 5,
      currentStock: 2,
      reorderLevel: 1,
      isActive: true,
      isStockItem: true,
      hsnCode: '1508',
      barcode: '',
      description: '',
    );

    await tester.pumpWidget(
      ProviderScope(
        overrides: [
          authNotifierProvider.overrideWith(() => _FakeAuthNotifier()),
          invoiceRepositoryProvider.overrideWithValue(fakeInvRepo),
          invoicesListProvider.overrideWith((ref) async => const []),
          partiesListProvider.overrideWith((ref) async => [testParty]),
          productsListProvider.overrideWith((ref) async => [testProduct]),
          warehousesListProvider.overrideWith((ref) async => const [
                WarehouseDto(
                    id: 1,
                    warehouseCode: 'MAIN',
                    warehouseName: 'Main',
                    isActive: true)
              ]),
          partyBalanceProvider.overrideWith(
            (ref, id) async => const PartyBalanceDto(
              partyId: 10,
              accountId: 20,
              closingBalance: 0,
              balanceType: 'DB',
            ),
          ),
        ],
        child: MaterialApp(
          theme: AppTheme.lightTheme,
          home: Scaffold(
            body: Builder(
              builder: (ctx) => ElevatedButton(
                onPressed: () => showCreateInvoiceDialog(ctx, isPurchase: false),
                child: const Text('Open Sales'),
              ),
            ),
          ),
        ),
      ),
    );
    await tester.pumpAndSettle();

    await tester.tap(find.text('Open Sales'));
    await tester.pumpAndSettle();

    // Select Customer
    await tester.tap(find.byType(SearchableDropdownField<PartyDto>).first);
    await tester.pumpAndSettle();
    await tester.tap(find.text('Kiran Traders').last);
    await tester.pumpAndSettle();

    // Select Product in first row
    final tableFields = find.descendant(
      of: find.byType(Table),
      matching: find.byType(TextFormField),
    );
    await tester.enterText(tableFields.at(0), 'Groundnut');
    await tester.pumpAndSettle();
    await tester.tap(find.text('Groundnut Oil 1L').last);
    await tester.pumpAndSettle();

    // Enter qty 5 (> available 2)
    await tester.enterText(tableFields.at(2), '5');
    await tester.pumpAndSettle();

    expect(find.text('Stock: 2 (Short)'), findsOneWidget);

    await tester.tap(find.text('Save'));
    await tester.pumpAndSettle();

    expect(find.text('Negative Stock Warning'), findsOneWidget);
    expect(find.text('Allow & Save Anyway'), findsOneWidget);

    await tester.tap(find.text('Allow & Save Anyway'));
    await tester.pumpAndSettle();

    expect(fakeInvRepo.lastCreated, isNotNull);
    expect(fakeInvRepo.lastCreated!.allowNegativeStock, isTrue);
  });

  testWidgets('Unified Account Form renders all new fields',
      (tester) async {
    tester.view.physicalSize = const Size(1280, 900);
    tester.view.devicePixelRatio = 1.0;
    addTearDown(tester.view.resetPhysicalSize);
    addTearDown(tester.view.resetDevicePixelRatio);

    await tester.pumpWidget(
      ProviderScope(
        overrides: [
          partiesListProvider.overrideWith((ref) async => const []),
          accountGroupsListProvider.overrideWith((ref) async => const [
                AccountGroupDto(
                    id: 1,
                    groupName: 'Sundry Debtors',
                    nature: 'Asset',
                    isSystem: true),
              ]),
        ],
        child: MaterialApp(
          theme: AppTheme.lightTheme,
          home: const Scaffold(body: PartyMasterScreen()),
        ),
      ),
    );
    await tester.pumpAndSettle();

    await tester.tap(find.text('Add Account'));
    await tester.pumpAndSettle();
    expect(find.text('Firm Name / પેઢીનું નામ *'), findsOneWidget);
    expect(find.text('Account Group *'), findsOneWidget);
    expect(find.text('PAN'), findsOneWidget);
    expect(find.text('Area / Route'), findsOneWidget);
  });

  testWidgets('FMCG Product Form renders all new fields',
      (tester) async {
    tester.view.physicalSize = const Size(1280, 900);
    tester.view.devicePixelRatio = 1.0;
    addTearDown(tester.view.resetPhysicalSize);
    addTearDown(tester.view.resetDevicePixelRatio);

    await tester.pumpWidget(
      ProviderScope(
        overrides: [
          productsListProvider.overrideWith((ref) async => const []),
          productCategoriesProvider.overrideWith((ref) async => const [
                ProductCategoryDto(id: 1, name: 'Edible Oils'),
              ]),
          productGroupsProvider.overrideWith((ref) async => const [
                ProductGroupDto(id: 1, name: '1 Ltr Pouches'),
              ]),
          expiringStockProvider.overrideWith((ref) async => const []),
          warehousesListProvider.overrideWith((ref) async => const []),
        ],
        child: MaterialApp(
          theme: AppTheme.lightTheme,
          home: const Scaffold(body: InventoryScreen()),
        ),
      ),
    );
    await tester.pumpAndSettle();

    await tester.tap(find.text('Add Product'));
    await tester.pumpAndSettle();
    expect(find.text('Product Category'), findsWidgets);
    expect(find.text('Product Group'), findsWidgets);
    expect(find.text('Units per Box'), findsOneWidget);
    expect(find.text('ML / LTR / GM per Unit'), findsOneWidget);
    expect(find.text('MRP / Unit (₹)'), findsOneWidget);
  });
}
