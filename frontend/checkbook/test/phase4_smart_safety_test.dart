import 'package:checkbook/app/theme/theme.dart';
import 'package:checkbook/core/widgets/searchable_entity_dropdown.dart';
import 'package:checkbook/features/ai/presentation/ai_providers.dart';
import 'package:checkbook/features/auth/domain/auth_models.dart';
import 'package:checkbook/features/auth/presentation/auth_notifier.dart';
import 'package:checkbook/features/company/domain/company_models.dart';
import 'package:checkbook/features/company/presentation/company_master_controller.dart';
import 'package:checkbook/features/dashboard/domain/dashboard_models.dart';
import 'package:checkbook/features/dashboard/presentation/dashboard_controller.dart';
import 'package:checkbook/features/dashboard/presentation/dashboard_screen.dart';
import 'package:checkbook/features/inventory/domain/inventory_models.dart';
import 'package:checkbook/features/inventory/presentation/inventory_providers.dart';
import 'package:checkbook/features/parties/domain/party_models.dart';
import 'package:checkbook/features/parties/presentation/party_providers.dart';
import 'package:checkbook/features/printing/services/barcode_label_pdf_service.dart';
import 'package:checkbook/features/reports/domain/report_models.dart';
import 'package:checkbook/features/reports/presentation/report_providers.dart';
import 'package:checkbook/features/reports/presentation/reports_screen.dart';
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

class _FakeCompanyMasterNotifier extends CompanyMasterController {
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
        upiId: 'demotraders@upi',
        registrationType: RegistrationType.regular,
        isActive: true,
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
    return 501;
  }
}

class _FakeGstr2bNotifier extends Gstr2bReconciliationNotifier {
  _FakeGstr2bNotifier(this._initial);
  final Gstr2bReconciliationDto? _initial;

  @override
  AsyncValue<Gstr2bReconciliationDto?> build() => AsyncData(_initial);
}

void main() {
  test(
    'buildBarcodeLabelsPdf generates valid non-empty multi-page A4 PDF',
    () async {
      const product = ProductDto(
        id: 7,
        productCode: 'GHEE-1L',
        productName: 'Pure Cow Ghee 1L Jar',
        category: 'Dairy',
        unit: 'PCS',
        mrp: 650,
        purchasePrice: 500,
        salePrice: 600,
        gstPercent: 12,
        currentStock: 40,
        reorderLevel: 5,
        isActive: true,
        isStockItem: true,
        hsnCode: '0405',
        barcode: '8901234567890',
        description: '',
      );

      final bytes = await buildBarcodeLabelsPdf(
        product: product,
        labelCount: 30,
        companyName: 'Demo Traders',
      );
      expect(bytes.length, greaterThan(1500));
      expect(String.fromCharCodes(bytes.take(4)), '%PDF');
    },
  );

  testWidgets(
    'Credit Limit Exceeded Warning dialog displays breakdown and allows saving on Credit Sales',
    (tester) async {
      tester.view.physicalSize = const Size(1280, 900);
      tester.view.devicePixelRatio = 1.0;
      addTearDown(tester.view.resetPhysicalSize);
      addTearDown(tester.view.resetDevicePixelRatio);

      final fakeInvRepo = _FakeInvoiceRepository();
      const creditParty = PartyDto(
        id: 11,
        accountId: 21,
        partyName: 'Shree Kirana Store',
        partyType: 'Customer',
        mobileNo: '9876543210',
        gstin: '',
        registrationType: 3,
        creditLimit: 5000,
        creditDays: 15,
        openingBalance: 0,
      );
      const product = ProductDto(
        id: 5,
        productCode: 'OIL-1L',
        productName: 'Groundnut Oil 1L',
        category: 'Oils',
        unit: 'PCS',
        purchasePrice: 150,
        salePrice: 1000,
        gstPercent: 0,
        currentStock: 50,
        reorderLevel: 5,
        isActive: true,
        isStockItem: true,
        hsnCode: '1508',
        barcode: '8909990001112',
        description: '',
      );

      await tester.pumpWidget(
        ProviderScope(
          overrides: [
            authNotifierProvider.overrideWith(() => _FakeAuthNotifier()),
            invoiceRepositoryProvider.overrideWithValue(fakeInvRepo),
            invoicesListProvider.overrideWith((ref) async => const []),
            partiesListProvider.overrideWith((ref) async => [creditParty]),
            productsListProvider.overrideWith((ref) async => [product]),
            warehousesListProvider.overrideWith(
              (ref) async => const [
                WarehouseDto(
                  id: 1,
                  warehouseCode: 'MAIN',
                  warehouseName: 'Main',
                  isActive: true,
                ),
              ],
            ),
            partyBalanceProvider.overrideWith(
              (ref, id) async => const PartyBalanceDto(
                partyId: 11,
                accountId: 21,
                closingBalance: 3500,
                balanceType: 'DB',
              ),
            ),
          ],
          child: MaterialApp(
            theme: AppTheme.lightTheme,
            home: Scaffold(
              body: Builder(
                builder: (ctx) => ElevatedButton(
                  onPressed: () =>
                      showCreateInvoiceDialog(ctx, isPurchase: false),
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
      await tester.tap(find.text('Shree Kirana Store').last);
      await tester.pumpAndSettle();

      // Fast-scan barcode + Enter
      final productInput = find.descendant(
        of: find.byType(Table),
        matching: find.byWidgetPredicate(
          (w) =>
              w is TextField &&
              w.decoration?.hintText?.contains('scan barcode') == true,
        ),
      );
      await tester.enterText(productInput.first, '8909990001112');
      await tester.testTextInput.receiveAction(TextInputAction.done);
      await tester.pumpAndSettle();

      // Qty = 2 => Bill Amount = 2000, Projected = 3500 + 2000 = 5500 > 5000 (Excess 500)
      await tester.enterText(
        find.byKey(const ValueKey('invoice-line-qty-0')),
        '2',
      );
      await tester.pumpAndSettle();

      await tester.tap(find.text('Save'));
      await tester.pumpAndSettle();

      expect(find.text('Credit Limit Exceeded Warning'), findsOneWidget);
      expect(find.text('₹5000.00'), findsWidgets);
      expect(find.text('₹3500.00'), findsWidgets);
      expect(find.text('₹2000.00'), findsWidgets);
      expect(find.text('₹5500.00'), findsWidgets);
      expect(find.text('₹500.00'), findsWidgets);
      expect(find.text('Allow & Save Anyway'), findsOneWidget);

      await tester.tap(find.text('Allow & Save Anyway'));
      await tester.pumpAndSettle();

      expect(fakeInvRepo.lastCreated, isNotNull);
      expect(fakeInvRepo.lastCreated!.items.first.quantity, 2);
    },
  );

  testWidgets(
    'Barcode fast-scan increments quantity by +1 when scanned product is already on invoice',
    (tester) async {
      tester.view.physicalSize = const Size(1280, 900);
      tester.view.devicePixelRatio = 1.0;
      addTearDown(tester.view.resetPhysicalSize);
      addTearDown(tester.view.resetDevicePixelRatio);

      const product = ProductDto(
        id: 5,
        productCode: 'OIL-1L',
        productName: 'Groundnut Oil 1L',
        category: 'Oils',
        unit: 'PCS',
        purchasePrice: 150,
        salePrice: 180,
        gstPercent: 5,
        currentStock: 50,
        reorderLevel: 5,
        isActive: true,
        isStockItem: true,
        hsnCode: '1508',
        barcode: '8909990001112',
        description: '',
      );

      await tester.pumpWidget(
        ProviderScope(
          overrides: [
            authNotifierProvider.overrideWith(() => _FakeAuthNotifier()),
            invoicesListProvider.overrideWith((ref) async => const []),
            partiesListProvider.overrideWith((ref) async => const []),
            productsListProvider.overrideWith((ref) async => [product]),
            warehousesListProvider.overrideWith((ref) async => const []),
          ],
          child: MaterialApp(
            theme: AppTheme.lightTheme,
            home: Scaffold(
              body: Builder(
                builder: (ctx) => ElevatedButton(
                  onPressed: () =>
                      showCreateInvoiceDialog(ctx, isPurchase: false),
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

      // Scan barcode in row 1
      var productInputs = find.descendant(
        of: find.byType(Table),
        matching: find.byWidgetPredicate(
          (w) =>
              w is TextField &&
              w.decoration?.hintText?.contains('scan barcode') == true,
        ),
      );
      await tester.enterText(productInputs.first, '8909990001112');
      await tester.testTextInput.receiveAction(TextInputAction.done);
      await tester.pumpAndSettle();

      // Add second row
      await tester.tap(find.text('Add Line'));
      await tester.pumpAndSettle();

      // Scan same barcode in row 2
      productInputs = find.descendant(
        of: find.byType(Table),
        matching: find.byWidgetPredicate(
          (w) =>
              w is TextField &&
              w.decoration?.hintText?.contains('scan barcode') == true,
        ),
      );
      expect(productInputs, findsNWidgets(2));

      await tester.enterText(productInputs.at(1), '8909990001112');
      await tester.testTextInput.receiveAction(TextInputAction.done);
      await tester.pumpAndSettle();

      // Row 1 Qty should now be 2!
      final qtyTextField = tester.widget<TextFormField>(
        find.byKey(const ValueKey('invoice-line-qty-0')),
      );
      expect(qtyTextField.controller?.text, '2');
    },
  );

  testWidgets(
    'GST tab renders GSTR-2B ITC Reconciliation KPI cards, filter chips, and rows',
    (tester) async {
      tester.view.physicalSize = const Size(1440, 1100);
      tester.view.devicePixelRatio = 1.0;
      addTearDown(tester.view.reset);

      const reconResult = Gstr2bReconciliationDto(
        year: 2026,
        month: 11,
        matchedCount: 1,
        amountMismatchCount: 1,
        missingIn2BCount: 1,
        missingInBooksCount: 1,
        totalBooksTaxable: 19000,
        totalBooksItc: 950,
        totalGstr2bTaxable: 16000,
        totalGstr2bItc: 800,
        atRiskItc: 250,
        rows: [
          Gstr2bReconciliationRowDto(
            status: 'Matched',
            supplierGstin: '24AABCA1111A1Z1',
            supplierName: 'Supplier Alpha',
            invoiceNo: 'INV-01',
            gstr2bInvoiceNo: 'INV/001',
            booksTaxable: 10000,
            booksCgst: 250,
            booksSgst: 250,
            booksIgst: 0,
            booksTotalTax: 500,
            gstr2bTaxable: 10000,
            gstr2bCgst: 250,
            gstr2bSgst: 250,
            gstr2bIgst: 0,
            gstr2bTotalTax: 500,
            taxableDifference: 0,
            taxDifference: 0,
          ),
          Gstr2bReconciliationRowDto(
            status: 'MissingIn2B',
            supplierGstin: '24AABCB2222B1Z2',
            supplierName: 'Supplier Beta',
            invoiceNo: 'BETA-99',
            booksTaxable: 4000,
            booksCgst: 100,
            booksSgst: 100,
            booksIgst: 0,
            booksTotalTax: 200,
            gstr2bTaxable: 0,
            gstr2bCgst: 0,
            gstr2bSgst: 0,
            gstr2bIgst: 0,
            gstr2bTotalTax: 0,
            taxableDifference: 4000,
            taxDifference: 200,
          ),
        ],
      );

      await tester.pumpWidget(
        ProviderScope(
          overrides: [
            authNotifierProvider.overrideWith(() => _FakeAuthNotifier()),
            companyMasterControllerProvider.overrideWith(
              () => _FakeCompanyMasterNotifier(),
            ),
            gstr1SummaryProvider.overrideWith(
              (ref, p) async => const Gstr1SummaryDto(
                invoiceCount: 0,
                totalTaxableValue: 0,
                totalCGST: 0,
                totalSGST: 0,
                totalIGST: 0,
              ),
            ),
            gstr3bSummaryProvider.overrideWith(
              (ref, p) async => const Gstr3bSummaryDto(
                outwardTaxableValue: 0,
                outwardCGST: 0,
                outwardSGST: 0,
                outwardIGST: 0,
                eligibleItcCGST: 0,
                eligibleItcSGST: 0,
                eligibleItcIGST: 0,
              ),
            ),
            cdnrReportProvider.overrideWith((ref, p) async => const []),
            gstr2bReconciliationProvider.overrideWith(
              () => _FakeGstr2bNotifier(reconResult),
            ),
          ],
          child: MaterialApp(
            theme: AppTheme.lightTheme,
            home: const Scaffold(body: ReportsScreen(initialTab: 3)),
          ),
        ),
      );
      await tester.pumpAndSettle();

      expect(find.text('GSTR-2B ITC Auto-Reconciliation'), findsOneWidget);
      expect(find.text('Upload GSTR-2B JSON'), findsOneWidget);
      expect(find.text('Missing in 2B (ITC Risk)'), findsOneWidget);
      expect(find.text('At-Risk ITC: ₹250.00'), findsOneWidget);
      expect(find.text('INV-01'), findsOneWidget);
      expect(find.text('BETA-99'), findsOneWidget);

      // Filter to Missing in 2B
      await tester.ensureVisible(find.text('Missing in 2B (1)'));
      await tester.pumpAndSettle();
      await tester.tap(find.text('Missing in 2B (1)'));
      await tester.pumpAndSettle();
      expect(find.text('BETA-99'), findsOneWidget);
      expect(find.text('INV-01'), findsNothing);
    },
  );

  testWidgets(
    'Dashboard Month-End Health Check renders score badge, 5 expandable checklist items & 1-click navigation',
    (tester) async {
      tester.view.physicalSize = const Size(1600, 1400);
      tester.view.devicePixelRatio = 1.0;
      addTearDown(tester.view.reset);

      final emptyInit = DashboardInitDto.fromJson(const {});
      final emptyWidgets = DashboardWidgetsDto.fromJson(const {});
      String? navigatedRouteKey;

      final sampleHealth = AccountingHealthReportDto(
        companyId: 1,
        asOfDate: DateTime.utc(2026, 12, 3),
        healthScore: 70,
        totalIssues: 2,
        checks: const [
          HealthCheckCardDto(
            key: 'duplicate_purchases',
            title: 'Duplicate Purchase Bills',
            severity: 'Critical',
            issueCount: 1,
            summary: '1 potential duplicate purchase bill(s) found.',
            items: [
              HealthCheckItemDto(
                entityId: 44,
                label: 'PUR-002 (Khodiyar Oil Mill)',
                detail: 'Matches PUR-001 within 3 days.',
                amount: 12000,
                routeKey: 'purchases',
              ),
            ],
          ),
          HealthCheckCardDto(
            key: 'negative_stock',
            title: 'Negative Stock Items',
            severity: 'Critical',
            issueCount: 1,
            summary: '1 active product(s) have negative stock.',
            items: [
              HealthCheckItemDto(
                entityId: 9,
                label: 'Groundnut Oil 1L',
                detail: 'Stock: -3.00 PCS',
                amount: -3,
                routeKey: 'inventory',
              ),
            ],
          ),
          HealthCheckCardDto(
            key: 'expiring_batches',
            title: 'Expiring Batches (Next 30 Days)',
            severity: 'Ok',
            issueCount: 0,
            summary: 'No stock batches expiring in the next 30 days.',
          ),
          HealthCheckCardDto(
            key: 'unposted_ai_drafts',
            title: 'Unposted AI Drafts',
            severity: 'Ok',
            issueCount: 0,
            summary: 'No pending AI drafts awaiting review.',
          ),
          HealthCheckCardDto(
            key: 'credit_limit_overruns',
            title: 'Credit Limit Overruns',
            severity: 'Ok',
            issueCount: 0,
            summary: 'All customers are within their credit limits.',
          ),
        ],
      );

      await tester.pumpWidget(
        ProviderScope(
          overrides: [
            authNotifierProvider.overrideWith(() => _FakeAuthNotifier()),
            dashboardInitProvider.overrideWith((ref) async => emptyInit),
            dashboardWidgetsProvider.overrideWith((ref) async => emptyWidgets),
            dashboardTrendProvider('Monthly')
                .overrideWith((ref) async => const []),
            aiAnomaliesProvider.overrideWith((ref) async => const []),
            accountingHealthCheckProvider.overrideWith(
              (ref) async => sampleHealth,
            ),
          ],
          child: MaterialApp(
            theme: AppTheme.lightTheme,
            home: Scaffold(
              body: DashboardScreen(
                onNavigateRouteKey: (rk) => navigatedRouteKey = rk,
              ),
            ),
          ),
        ),
      );
      await tester.pumpAndSettle();

      expect(
        find.text('Month-End Health Check & Anomaly Guardian'),
        findsOneWidget,
      );
      await tester.tap(find.text('Run Scan / View Checklist'));
      await tester.pumpAndSettle();

      expect(find.text('Score: 70/100'), findsOneWidget);
      expect(find.text('Duplicate Purchase Bills'), findsOneWidget);
      expect(find.text('Negative Stock Items'), findsOneWidget);
      expect(find.text('Expiring Batches (Next 30 Days)'), findsOneWidget);
      expect(find.text('Unposted AI Drafts'), findsOneWidget);
      expect(find.text('Credit Limit Overruns'), findsOneWidget);

      // Expand Duplicate Purchase Bills and click Fix
      await tester.tap(find.text('Duplicate Purchase Bills'));
      await tester.pumpAndSettle();
      expect(find.text('PUR-002 (Khodiyar Oil Mill)'), findsOneWidget);

      await tester.tap(find.text('Fix').first);
      await tester.pumpAndSettle();
      expect(navigatedRouteKey, 'purchases');
    },
  );
}
