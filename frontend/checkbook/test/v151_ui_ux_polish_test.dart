import 'package:checkbook/app/theme/theme.dart';
import 'package:checkbook/core/utils/inr_format.dart';
import 'package:checkbook/features/auth/domain/auth_models.dart';
import 'package:checkbook/features/auth/presentation/auth_notifier.dart';
import 'package:checkbook/features/dashboard/domain/dashboard_models.dart';
import 'package:checkbook/features/dashboard/presentation/dashboard_screen.dart';
import 'package:checkbook/features/dashboard/presentation/widgets/kpi_card.dart';
import 'package:checkbook/features/inventory/domain/inventory_models.dart';
import 'package:checkbook/features/inventory/presentation/inventory_providers.dart';
import 'package:checkbook/features/parties/domain/party_models.dart';
import 'package:checkbook/features/parties/presentation/party_providers.dart';
import 'package:checkbook/features/sales/domain/pos_models.dart';
import 'package:checkbook/features/sales/presentation/invoice_providers.dart';
import 'package:checkbook/features/sales/presentation/pos_counter_tab.dart';
import 'package:flutter_riverpod/flutter_riverpod.dart';
import 'package:flutter_test/flutter_test.dart';
import 'package:material_ui/material_ui.dart';

class _FakeAuthNotifier extends AuthNotifier {
  @override
  AuthState build() {
    return AuthState(
      status: AuthStatus.authenticated,
      user: LoginResponse(
        message: 'OK',
        token: 'fake-token',
        userId: 1,
        companyId: 1,
        fullName: 'Owner Admin',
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

void main() {
  group('v1.5.1 UX-01 & UX-12 formatInr', () {
    test('formats zero, decimals, Indian 2-2-3 grouping, and negatives', () {
      expect(formatInr(0), '₹0.00');
      expect(formatInr(-0.001), '₹0.00');
      expect(formatInr(999.5), '₹999.50');
      expect(formatInr(1000), '₹1,000.00');
      expect(formatInr(12345.67), '₹12,345.67');
      expect(formatInr(1234567.5), '₹12,34,567.50');
      expect(formatInr(10000000), '₹1,00,00,000.00');
      expect(formatInr(-100000), '-₹1,00,000.00');
      expect(formatInr(1234567.5, showSymbol: false), '12,34,567.50');
      expect(formatInr(1234567, decimals: 0), '₹12,34,567');
      expect(formatInr(12.3, decimals: 3), '₹12.300');
    });
  });

  group('v1.5.1 UX-01 & UX-02 KpiCard and DashboardScreen responsiveness', () {
    testWidgets(
      'KpiCard renders Indian currency cleanly at narrow/mobile and desktop widths without overflow',
      (tester) async {
        // Mobile 360px with 1.4x text scaling
        await tester.binding.setSurfaceSize(const Size(360, 640));
        addTearDown(() => tester.binding.setSurfaceSize(null));

        await tester.pumpWidget(
          MaterialApp(
            theme: AppTheme.lightTheme,
            home: const MediaQuery(
              data: MediaQueryData(textScaler: TextScaler.linear(1.4)),
              child: Scaffold(
                body: Center(
                  child: SizedBox(
                    width: 320,
                    child: KpiCard(
                      title: 'Monthly Sales Turnover',
                      value: 1234567.5,
                      accent: AppTheme.kpiSales,
                      icon: Icons.trending_up_outlined,
                    ),
                  ),
                ),
              ),
            ),
          ),
        );
        await tester.pumpAndSettle();

        expect(find.text('₹12,34,567.50'), findsOneWidget);
        expect(tester.takeException(), isNull);

        // Desktop 1280px
        await tester.binding.setSurfaceSize(const Size(1280, 800));
        await tester.pumpWidget(
          MaterialApp(
            theme: AppTheme.lightTheme,
            home: const Scaffold(
              body: SizedBox(
                width: 280,
                child: KpiCard(
                  title: 'Receivable',
                  value: -100000,
                  accent: AppTheme.kpiReceivable,
                  icon: Icons.call_received_outlined,
                ),
              ),
            ),
          ),
        );
        await tester.pumpAndSettle();

        expect(find.text('-₹1,00,000.00'), findsOneWidget);
        expect(tester.takeException(), isNull);
      },
    );

    testWidgets(
      'Dashboard _KpiGrid does not overflow at 900-1100px or 360px with text scaling',
      (tester) async {
        final kpis = DashboardKpiDto(
          todaysSales: 123456.78,
          monthlySales: 1234567.5,
          receivable: 450000,
          payable: 210000,
          cashBalance: 85000,
          bankBalance: 945000,
          stockValue: 2345678,
          netProfit: 315000,
        );

        Widget buildGrid(double textScale) => MaterialApp(
              theme: AppTheme.lightTheme,
              home: MediaQuery(
                data: MediaQueryData(textScaler: TextScaler.linear(textScale)),
                child: Scaffold(
                  body: SingleChildScrollView(
                    padding: const EdgeInsets.all(24),
                    child: buildDashboardKpiGrid(kpis),
                  ),
                ),
              ),
            );

        // 900px tablet breakpoint (4 columns)
        await tester.binding.setSurfaceSize(const Size(900, 900));
        addTearDown(() => tester.binding.setSurfaceSize(null));
        await tester.pumpWidget(buildGrid(1.0));
        await tester.pumpAndSettle();

        expect(find.text('₹12,34,567.50'), findsOneWidget);
        expect(tester.takeException(), isNull);

        // 1050px mid-tablet breakpoint (4 columns) with 1.2x text scaling
        await tester.binding.setSurfaceSize(const Size(1050, 900));
        await tester.pumpWidget(buildGrid(1.2));
        await tester.pumpAndSettle();

        expect(find.text('₹12,34,567.50'), findsOneWidget);
        expect(tester.takeException(), isNull);

        // 360px mobile breakpoint with 1.4x text scaling
        await tester.binding.setSurfaceSize(const Size(360, 800));
        await tester.pumpWidget(buildGrid(1.4));
        await tester.pumpAndSettle();

        expect(find.text('₹12,34,567.50'), findsOneWidget);
        expect(tester.takeException(), isNull);
      },
    );
  });

  group('v1.5.1 UX-09 PosCounterTab barcode vs partial-name Enter behavior', () {
    final products = [
      const ProductDto(
        id: 1,
        productCode: 'TEA-ASSAM',
        productName: 'Assam Tea 500g',
        category: 'Beverages',
        unit: 'PKT',
        mrp: 250,
        purchasePrice: 180,
        salePrice: 220,
        gstPercent: 5,
        currentStock: 50,
        reorderLevel: 10,
        isActive: true,
        isStockItem: true,
        hsnCode: '0902',
        barcode: '8901234567890',
        description: '',
      ),
      const ProductDto(
        id: 2,
        productCode: 'TEA-GREEN',
        productName: 'Green Tea 250g',
        category: 'Beverages',
        unit: 'PKT',
        mrp: 300,
        purchasePrice: 210,
        salePrice: 260,
        gstPercent: 5,
        currentStock: 30,
        reorderLevel: 5,
        isActive: true,
        isStockItem: true,
        hsnCode: '0902',
        barcode: '8901234567891',
        description: '',
      ),
    ];

    final activeShift = PosShiftDto(
      id: 7,
      companyId: 1,
      cashierUserName: 'cashier1',
      openedAtUtc: DateTime.utc(2026, 12, 4, 8, 0),
      openingCash: 1000,
      expectedCash: 1500,
      totalSalesCount: 2,
      cashSalesTotal: 500,
      upiSalesTotal: 300,
      cardSalesTotal: 200,
      status: 'Open',
    );

    testWidgets(
      'partial-name Enter does not auto-add when 2+ products match, while exact barcode match adds 1 item',
      (tester) async {
        await tester.binding.setSurfaceSize(const Size(1280, 900));
        addTearDown(() => tester.binding.setSurfaceSize(null));

        await tester.pumpWidget(
          ProviderScope(
            overrides: [
              authNotifierProvider.overrideWith(_FakeAuthNotifier.new),
              posActiveShiftProvider.overrideWith((ref) async => activeShift),
              productsListProvider.overrideWith((ref) async => products),
              partiesListProvider.overrideWith((ref) async => const <PartyDto>[]),
              warehousesListProvider
                  .overrideWith((ref) async => const <WarehouseDto>[]),
            ],
            child: const MaterialApp(
              home: Scaffold(
                body: SingleChildScrollView(child: PosCounterTab()),
              ),
            ),
          ),
        );
        await tester.pumpAndSettle();

        final barcodeField =
            find.widgetWithText(TextField, 'Barcode / Product Search');

        // 1. Partial name matching 2 products ("tea") must NOT auto-add
        await tester.enterText(barcodeField, 'tea');
        await tester.testTextInput.receiveAction(TextInputAction.done);
        await tester.pumpAndSettle();

        expect(
          find.text('POS Cart is empty. Scan a barcode or search a product above.'),
          findsOneWidget,
        );
        expect(
          find.text('2 products match "tea" — select one below.'),
          findsOneWidget,
        );
        // Both filtered product chips remain visible
        expect(find.text('Assam Tea 500g (₹250)'), findsOneWidget);
        expect(find.text('Green Tea 250g (₹300)'), findsOneWidget);

        // 2. Exact barcode match adds 1 item to cart
        await tester.enterText(barcodeField, '8901234567890');
        await tester.testTextInput.receiveAction(TextInputAction.done);
        await tester.pumpAndSettle();

        expect(
          find.text('POS Cart is empty. Scan a barcode or search a product above.'),
          findsNothing,
        );
        expect(find.text('Assam Tea 500g'), findsOneWidget);
        expect(find.text('₹250.00'), findsWidgets);
      },
    );
  });
}
