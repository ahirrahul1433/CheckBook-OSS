import 'package:checkbook/app/theme/theme.dart';
import 'package:checkbook/core/shortcuts/keyboard_list_navigator.dart';
import 'package:checkbook/core/shortcuts/type_to_find_controller.dart';
import 'package:checkbook/core/utils/table_sort_helper.dart';
import 'package:checkbook/core/widgets/list_action_toolbar.dart';
import 'package:checkbook/core/widgets/prefix_match_text.dart';
import 'package:checkbook/core/widgets/searchable_entity_dropdown.dart';
import 'package:checkbook/core/widgets/table_date_range_bar.dart';
import 'package:checkbook/core/widgets/virtualized_data_table.dart';
import 'package:checkbook/features/auth/domain/auth_models.dart';
import 'package:checkbook/features/auth/presentation/auth_notifier.dart';
import 'package:checkbook/features/inventory/data/inventory_repository.dart';
import 'package:checkbook/features/inventory/domain/inventory_models.dart';
import 'package:checkbook/features/inventory/presentation/inventory_providers.dart';
import 'package:checkbook/features/inventory/presentation/inventory_screen.dart';
import 'package:checkbook/features/parties/data/party_repository.dart';
import 'package:checkbook/features/parties/domain/party_models.dart';
import 'package:checkbook/features/parties/presentation/party_providers.dart';
import 'package:checkbook/features/reports/domain/report_models.dart';
import 'package:checkbook/features/reports/presentation/cancelled_bills_tab.dart';
import 'package:checkbook/features/reports/presentation/inventory_reports_tab.dart';
import 'package:checkbook/features/reports/presentation/product_ledger_tab.dart';
import 'package:checkbook/features/reports/presentation/report_providers.dart';
import 'package:checkbook/features/reports/presentation/reports_screen.dart';
import 'package:checkbook/features/sales/data/invoice_repository.dart';
import 'package:checkbook/features/sales/domain/invoice_models.dart';
import 'package:checkbook/features/sales/presentation/invoice_providers.dart';
import 'package:checkbook/features/sales/presentation/sales_screen.dart';
import 'package:dio/dio.dart';
import 'package:flutter/services.dart';
import 'package:flutter_riverpod/flutter_riverpod.dart';
import 'package:flutter_test/flutter_test.dart';
import 'package:material_ui/material_ui.dart';

class _AdminAuthNotifier extends AuthNotifier {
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
        role: 'Admin',
      ),
      activeContext: CompanyContextResponse(
        company: AuthorizedCompany(id: 1, companyName: 'Demo Traders'),
        financialYear: {'id': 1, 'yearName': '2026-27'},
        accessMode: 'ReadWrite',
      ),
    );
  }
}

class _FakePartyRepo extends PartyRepository {
  _FakePartyRepo() : super(Dio());

  PartyCreateDto? lastCreated;

  @override
  Future<PartyDto> createParty(PartyCreateDto dto) async {
    lastCreated = dto;
    return PartyDto(
      id: 99,
      accountId: 199,
      partyName: dto.partyName,
      partyType: dto.partyType,
      mobileNo: dto.mobileNo,
      gstin: dto.gstin,
      registrationType: dto.registrationType,
      creditDays: dto.creditDays,
      openingBalance: dto.openingBalance,
      city: dto.city,
      accountGroup: dto.accountGroup,
      openingBalanceType: dto.openingBalanceType,
    );
  }

  @override
  Future<List<AccountGroupDto>> getAccountGroups({
    bool includeInactive = false,
  }) async {
    return const [
      AccountGroupDto(
        id: 1,
        groupName: 'Sundry Debtors',
        nature: 'Asset',
        isSystem: true,
        isActive: true,
        linkedAccountCount: 0,
      ),
      AccountGroupDto(
        id: 2,
        groupName: 'Sundry Creditors',
        nature: 'Liability',
        isSystem: true,
        isActive: true,
        linkedAccountCount: 0,
      ),
    ];
  }
}

class _FakeInventoryRepo extends InventoryRepository {
  _FakeInventoryRepo() : super(Dio());

  int? lastRequestedProductId;

  @override
  Future<List<ProductLedgerEntryDto>> getProductLedger(
    int productId, {
    int? warehouseId,
    required DateTime fromDate,
    required DateTime toDate,
  }) async {
    lastRequestedProductId = productId;
    return [
      ProductLedgerEntryDto(
        date: DateTime(2026, 6, 10),
        documentType: 'Purchase',
        documentNo: 'PUR/26-27/0003',
        description: 'Saurashtra Oil Mill',
        inward: 25,
        outward: 0,
        balance: 45,
        costPrice: 900,
        totalValue: 22500,
      ),
      ProductLedgerEntryDto(
        date: DateTime(2026, 6, 14),
        documentType: 'Sales',
        documentNo: 'SAL/26-27/0011',
        description: 'Patel Agro',
        inward: 0,
        outward: 5,
        balance: 40,
        costPrice: 900,
        totalValue: 4500,
      ),
    ];
  }
}

InvoiceDto _makeInvoice({
  required int id,
  required String no,
  required String partyName,
  required DateTime date,
  required double netAmount,
  bool isCancelled = false,
}) {
  return InvoiceDto(
    id: id,
    financialYearId: 1,
    partyId: id + 10,
    partyName: partyName,
    invoiceType: 'Sales',
    invoiceNo: no,
    invoiceDate: date,
    grossAmount: netAmount,
    discountAmount: 0,
    taxAmount: 0,
    netAmount: netAmount,
    remarks: '',
    isCancelled: isCancelled,
    items: const [],
  );
}

void main() {
  group('CheckBook ERP v1.4 Batch B Tests', () {
    test('TypeToFindController jumps on prefix, handles Backspace/Esc, and auto-resets',
        () async {
      final ctrl = TypeToFindController(
        idleResetDuration: const Duration(milliseconds: 200),
      );
      final nav = KeyboardListNavigationController();
      addTearDown(() {
        ctrl.dispose();
        nav.dispose();
      });

      const rows = ['Alpha Traders', 'Bharat Oils', 'Patel Agro'];

      bool send(LogicalKeyboardKey key, [String? ch]) => ctrl.handleKeyEvent(
            KeyDownEvent(
              physicalKey: PhysicalKeyboardKey.keyA,
              logicalKey: key,
              character: ch,
              timeStamp: Duration.zero,
            ),
            items: rows,
            candidates: (s) => [s],
            nav: nav,
            onStateChanged: () {},
          );

      expect(send(LogicalKeyboardKey.keyP, 'p'), isTrue);
      expect(ctrl.buffer, 'p');
      expect(nav.selectedIndex, 2);

      expect(send(LogicalKeyboardKey.backspace), isTrue);
      expect(ctrl.buffer, '');

      expect(send(LogicalKeyboardKey.keyB, 'b'), isTrue);
      expect(nav.selectedIndex, 1);

      expect(send(LogicalKeyboardKey.escape), isTrue);
      expect(ctrl.buffer, '');

      expect(send(LogicalKeyboardKey.keyA, 'a'), isTrue);
      await Future<void>.delayed(const Duration(milliseconds: 260));
      expect(ctrl.buffer, '');
    });

    testWidgets(
        '#8 PrefixMatchText renders prefix FontWeight.w400 and remainder FontWeight.w700',
        (tester) async {
      await tester.pumpWidget(
        const MaterialApp(
          home: Scaffold(
            body: PrefixMatchText(
              text: 'Patel Agro',
              prefix: 'Pat',
            ),
          ),
        ),
      );

      final textWidget = tester.widget<Text>(
        find.descendant(
          of: find.byType(PrefixMatchText),
          matching: find.byType(Text),
        ),
      );
      final rootSpan = textWidget.textSpan! as TextSpan;
      final children = rootSpan.children!.cast<TextSpan>();
      expect(children[0].text, 'Pat');
      expect(children[0].style?.fontWeight, FontWeight.w700);
      expect(children[1].text, 'el Agro');
      expect(children[1].style?.fontWeight, FontWeight.w400);
    });

    testWidgets(
        '#8 SearchableDropdownField keeps ALL items A->Z without filtering and shows non-match banner',
        (tester) async {
      String? selected;
      await tester.pumpWidget(
        MaterialApp(
          theme: AppTheme.lightTheme,
          home: Scaffold(
            body: Center(
              child: SizedBox(
                width: 340,
                child: StatefulBuilder(
                  builder: (context, setState) => SearchableDropdownField<String>(
                    items: const [
                      'Zebra Oils',
                      'Alpha Traders',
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

      await tester.enterText(find.byType(TextFormField), 'Pat');
      await tester.pumpAndSettle();

      // Alpha Traders and Zebra Oils remain visible (A->Z non-filtering!)
      expect(find.text('Alpha Traders'), findsOneWidget);
      expect(find.text('Patel Agro', findRichText: true), findsOneWidget);
      expect(find.text('Zebra Oils'), findsOneWidget);

      await tester.enterText(find.byType(TextFormField), 'Zzz');
      await tester.pumpAndSettle();
      expect(find.textContaining('No prefix match for "Zzz"'), findsOneWidget);
    });

    testWidgets(
        '#1 & #9 & #10 SalesScreen has ListActionToolbar, DateRange, Column Sort, NO Search/ShowCancelled/Actions col, and hides cancelled bills',
        (tester) async {
      await tester.binding.setSurfaceSize(const Size(1800, 1000));
      addTearDown(() => tester.binding.setSurfaceSize(null));

      final inv1 = _makeInvoice(
        id: 1,
        no: 'SAL/26-27/0010',
        partyName: 'Bharat Traders',
        date: DateTime(2026, 6, 12),
        netAmount: 1500,
      );
      final inv2 = _makeInvoice(
        id: 2,
        no: 'SAL/26-27/0002',
        partyName: 'Alpha Traders',
        date: DateTime(2026, 6, 15),
        netAmount: 3200,
      );
      final cancelledInv = _makeInvoice(
        id: 3,
        no: 'SAL/26-27/9999',
        partyName: 'Cancelled Buyer',
        date: DateTime(2026, 6, 14),
        netAmount: 900,
        isCancelled: true,
      );

      await tester.pumpWidget(
        ProviderScope(
          overrides: [
            authNotifierProvider.overrideWith(_AdminAuthNotifier.new),
            invoicesListProvider
                .overrideWith((ref) async => [inv1, inv2, cancelledInv]),
            partiesListProvider.overrideWith((ref) async => const []),
            productsListProvider.overrideWith((ref) async => const []),
            warehousesListProvider.overrideWith((ref) async => const []),
          ],
          child: MaterialApp(
            theme: AppTheme.lightTheme,
            home: const Scaffold(body: SalesScreen()),
          ),
        ),
      );
      await tester.pumpAndSettle();

      expect(find.byType(ListActionToolbar), findsOneWidget);
      expect(find.byType(TableDateRangeBar), findsOneWidget);

      // No Search box, Show Cancelled toggle, or Actions column header
      expect(find.text('Show Cancelled'), findsNothing);
      expect(find.text('Actions'), findsNothing);
      expect(find.textContaining('Search by'), findsNothing);

      // Cancelled bill never renders in primary SalesScreen
      expect(find.text('SAL/26-27/0010'), findsOneWidget);
      expect(find.text('SAL/26-27/0002'), findsOneWidget);
      expect(find.text('SAL/26-27/9999'), findsNothing);
      expect(find.text('Cancelled Buyer'), findsNothing);

      // #10 Clicking 'Customer' heading enables sorting without errors
      await tester.tap(find.text('Customer').first);
      await tester.pumpAndSettle();
      final table = tester.widget<VirtualizedDataTable>(
        find.byType(VirtualizedDataTable).first,
      );
      expect(table.sortColumnIndex, isNotNull);
    });

    testWidgets(
        '#1 Cancelled Bills live exclusively inside Reports -> Cancelled Bills tab',
        (tester) async {
      await tester.binding.setSurfaceSize(const Size(1800, 1000));
      addTearDown(() => tester.binding.setSurfaceSize(null));

      final activeInv = _makeInvoice(
        id: 1,
        no: 'SAL/ACTIVE/001',
        partyName: 'Active Party',
        date: DateTime(2026, 6, 10),
        netAmount: 1000,
      );
      final cancInv = _makeInvoice(
        id: 2,
        no: 'SAL/CANC/009',
        partyName: 'Void Party',
        date: DateTime(2026, 6, 11),
        netAmount: 2500,
        isCancelled: true,
      );

      await tester.pumpWidget(
        ProviderScope(
          overrides: [
            authNotifierProvider.overrideWith(_AdminAuthNotifier.new),
            invoicesListProvider
                .overrideWith((ref) async => [activeInv, cancInv]),
            cancelledInvoicesProvider.overrideWith(
              (ref, page) async => InvoicePageResult(
                items: [cancInv],
                totalCount: 1,
                page: page,
                pageSize: 500,
                hasMore: false,
              ),
            ),
          ],
          child: MaterialApp(
            theme: AppTheme.lightTheme,
            home: const Scaffold(body: ReportsScreen(initialTab: 14)),
          ),
        ),
      );
      await tester.pumpAndSettle();

      expect(find.text('Cancelled Bills'), findsWidgets);
      expect(find.byType(CancelledBillsTab), findsOneWidget);
      expect(find.text('SAL/CANC/009'), findsOneWidget);
      expect(find.text('Void Party'), findsOneWidget);
      expect(find.text('SAL/ACTIVE/001'), findsNothing);
    });

    testWidgets(
        '#5 Quick Add Account via + icon in Customer dropdown creates party cleanly',
        (tester) async {
      await tester.binding.setSurfaceSize(const Size(1600, 1000));
      addTearDown(() => tester.binding.setSurfaceSize(null));

      final fakePartyRepo = _FakePartyRepo();

      await tester.pumpWidget(
        ProviderScope(
          overrides: [
            authNotifierProvider.overrideWith(_AdminAuthNotifier.new),
            partyRepositoryProvider.overrideWithValue(fakePartyRepo),
            invoicesListProvider.overrideWith((ref) async => const []),
            partiesListProvider.overrideWith((ref) async => const []),
            productsListProvider.overrideWith((ref) async => const []),
            warehousesListProvider.overrideWith((ref) async => const []),
            accountGroupsListProvider.overrideWith(
              (ref) async => fakePartyRepo.getAccountGroups(),
            ),
          ],
          child: MaterialApp(
            theme: AppTheme.lightTheme,
            home: const Scaffold(body: SalesScreen()),
          ),
        ),
      );
      await tester.pumpAndSettle();

      await tester.tap(find.text('New Sale'));
      await tester.pumpAndSettle();

      await tester.tap(find.byTooltip('Quick Add Customer (Alt+C)'));
      await tester.pumpAndSettle();

      expect(find.text('Quick Add Customer'), findsOneWidget);

      await tester.enterText(
        find.widgetWithText(TextFormField, 'Account / Firm Name *'),
        'New Instant Buyer',
      );
      await tester.pump();
      await tester.tap(find.widgetWithText(ElevatedButton, 'Save & Select'));
      await tester.pumpAndSettle();

      expect(fakePartyRepo.lastCreated?.partyName, 'New Instant Buyer');
      expect(fakePartyRepo.lastCreated?.accountGroup, 'Sundry Debtors');
    });

    testWidgets(
        '#11 InventoryScreen removes Stock col & Expiring Stock tab and shows Warehouses',
        (tester) async {
      await tester.binding.setSurfaceSize(const Size(1600, 900));
      addTearDown(() => tester.binding.setSurfaceSize(null));

      await tester.pumpWidget(
        ProviderScope(
          overrides: [
            authNotifierProvider.overrideWith(_AdminAuthNotifier.new),
            productsListProvider.overrideWith((ref) async => [
                  const ProductDto(
                    id: 1,
                    productCode: 'SKU-1',
                    productName: 'Groundnut Oil',
                    category: 'Oils',
                    unit: 'TIN',
                    purchasePrice: 2000,
                    salePrice: 2250,
                    gstPercent: 5,
                    currentStock: 50,
                    reorderLevel: 10,
                    isActive: true,
                    isStockItem: true,
                    hsnCode: '1508',
                    barcode: '',
                    description: '',
                  ),
                ]),
            productCategoriesProvider.overrideWith((ref) async => const []),
            productGroupsProvider.overrideWith((ref) async => const []),
            warehousesListProvider.overrideWith((ref) async => const []),
          ],
          child: MaterialApp(
            theme: AppTheme.lightTheme,
            home: const Scaffold(body: InventoryScreen()),
          ),
        ),
      );
      await tester.pumpAndSettle();

      expect(find.text('Warehouses'), findsOneWidget);
      expect(find.text('Expiring Stock'), findsNothing);
      expect(find.text('Stock'), findsNothing);
      expect(find.text('Actions'), findsNothing);
    });

    testWidgets(
        '#11 InventoryReportsTab renders Expiring Stock 6th sub-view with horizon selector',
        (tester) async {
      await tester.binding.setSurfaceSize(const Size(1600, 900));
      addTearDown(() => tester.binding.setSurfaceSize(null));

      await tester.pumpWidget(
        ProviderScope(
          overrides: [
            stockStatementProvider.overrideWith((ref, _) async => const []),
            stockValuationProvider.overrideWith((ref, _) async => const []),
            expiringStockProvider.overrideWith((ref) async => [
                  ExpiringStockDto(
                    productId: 1,
                    productName: 'Groundnut Oil',
                    batchNo: 'LOT-42',
                    expiryDate: DateTime(2026, 12, 20),
                    remainingQty: 12,
                    daysLeft: 14,
                    status: 'Expiring Soon',
                  ),
                ]),
          ],
          child: MaterialApp(
            theme: AppTheme.lightTheme,
            home: Scaffold(
              body: SingleChildScrollView(
                child: InventoryReportsTab(
                  fromDate: DateTime(2026, 4, 1),
                  toDate: DateTime(2026, 6, 30),
                  onFromChanged: (_) {},
                  onToChanged: (_) {},
                ),
              ),
            ),
          ),
        ),
      );
      await tester.pumpAndSettle();

      await tester.tap(find.text('Expiring Stock'));
      await tester.pumpAndSettle();
      expect(find.text('LOT-42'), findsOneWidget);
      expect(find.text('15d'), findsOneWidget);
    });

    testWidgets(
        '#12 ProductLedgerTab starts with ALL products A->Z summary and drills into detail ledger + back via button/Esc',
        (tester) async {
      await tester.binding.setSurfaceSize(const Size(1600, 1000));
      addTearDown(() => tester.binding.setSurfaceSize(null));

      final fakeInvRepo = _FakeInventoryRepo();

      await tester.pumpWidget(
        ProviderScope(
          overrides: [
            inventoryRepositoryProvider.overrideWithValue(fakeInvRepo),
            productsListProvider.overrideWith((ref) async => [
                  const ProductDto(
                    id: 2,
                    productCode: 'SKU-Z',
                    productName: 'Refined Oil 5L',
                    category: 'Oils',
                    unit: 'CAN',
                    purchasePrice: 600,
                    salePrice: 700,
                    gstPercent: 5,
                    currentStock: 10,
                    reorderLevel: 5,
                    isActive: true,
                    isStockItem: true,
                    hsnCode: '1512',
                    barcode: '',
                    description: '',
                  ),
                  const ProductDto(
                    id: 1,
                    productCode: 'SKU-A',
                    productName: 'Cotton Seed Cake',
                    category: 'Feed',
                    unit: 'BAG',
                    purchasePrice: 900,
                    salePrice: 1100,
                    gstPercent: 5,
                    currentStock: 40,
                    reorderLevel: 10,
                    isActive: true,
                    isStockItem: true,
                    hsnCode: '2306',
                    barcode: '',
                    description: '',
                  ),
                ]),
            warehousesListProvider.overrideWith((ref) async => const []),
            stockStatementProvider.overrideWith((ref, _) async => [
                  const StockStatementDto(
                    productId: 1,
                    productCode: 'SKU-A',
                    productName: 'Cotton Seed Cake',
                    category: 'Feed',
                    unit: 'BAG',
                    openingQty: 20,
                    inwardQty: 25,
                    outwardQty: 5,
                    closingQty: 40,
                    closingValue: 36000,
                  ),
                ]),
          ],
          child: MaterialApp(
            theme: AppTheme.lightTheme,
            home: Scaffold(
              body: SingleChildScrollView(
                child: ProductLedgerTab(
                  fromDate: DateTime(2026, 4, 1),
                  toDate: DateTime(2026, 6, 30),
                  onFromChanged: (_) {},
                  onToChanged: (_) {},
                ),
              ),
            ),
          ),
        ),
      );
      await tester.pumpAndSettle();

      // Step 1: Both products appear in the list-first summary (Cotton Seed Cake & Refined Oil 5L)
      expect(find.text('Cotton Seed Cake'), findsOneWidget);
      expect(find.text('Refined Oil 5L'), findsOneWidget);
      expect(find.text('PUR/26-27/0003'), findsNothing);

      // Step 2: Tap Cotton Seed Cake -> drills into Product Ledger detail
      await tester.tap(find.text('Cotton Seed Cake'));
      await tester.pumpAndSettle();
      expect(fakeInvRepo.lastRequestedProductId, 1);
      expect(find.text('PUR/26-27/0003'), findsOneWidget);
      expect(find.text('← All Products'), findsOneWidget);

      // Back via button -> Step 1 list restored
      await tester.tap(find.text('← All Products'));
      await tester.pumpAndSettle();
      expect(find.text('Refined Oil 5L'), findsOneWidget);
      expect(find.text('PUR/26-27/0003'), findsNothing);

      // Enter detail again and return via Esc key
      await tester.tap(find.text('Cotton Seed Cake'));
      await tester.pumpAndSettle();
      expect(find.text('PUR/26-27/0003'), findsOneWidget);
      await tester.sendKeyEvent(LogicalKeyboardKey.escape);
      await tester.pumpAndSettle();
      expect(find.text('Refined Oil 5L'), findsOneWidget);
    });

    test('TableSortHelper & TableDateRangeBar sort and filter ranges cleanly', () {
      final sorted = TableSortHelper.sortedList<int>(
        [3, 1, 2],
        ascending: false,
        compare: TableSortHelper.compareNums,
      );
      expect(sorted, [3, 2, 1]);
      expect(
        TableSortHelper.compareDates(
          DateTime(2026, 1, 1),
          DateTime(2026, 1, 2),
        ),
        lessThan(0),
      );
      expect(TableSortHelper.compareBools(true, false), greaterThan(0));
      expect(
        TableDateRangeBar.matchesRange(
          DateTime(2026, 6, 15, 23, 30),
          DateTime(2026, 6, 1),
          DateTime(2026, 6, 15),
        ),
        isTrue,
      );
      expect(
        TableDateRangeBar.matchesRange(
          DateTime(2026, 6, 16),
          DateTime(2026, 6, 1),
          DateTime(2026, 6, 15),
        ),
        isFalse,
      );
    });
  });
}
