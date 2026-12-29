import 'package:checkbook/app/theme/theme.dart';
import 'package:checkbook/features/auth/domain/auth_models.dart';
import 'package:checkbook/features/auth/presentation/auth_notifier.dart';
import 'package:checkbook/features/inventory/domain/inventory_models.dart';
import 'package:checkbook/features/inventory/presentation/inventory_providers.dart';
import 'package:checkbook/features/orders/data/order_repository.dart';
import 'package:checkbook/features/orders/domain/order_models.dart';
import 'package:checkbook/features/parties/domain/party_models.dart';
import 'package:checkbook/features/parties/presentation/party_providers.dart';
import 'package:checkbook/features/reports/domain/report_models.dart';
import 'package:checkbook/features/reports/presentation/report_providers.dart';
import 'package:checkbook/features/reports/presentation/reports_screen.dart';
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

class _FakeOrderRepo extends OrderRepository {
  _FakeOrderRepo() : super(Dio());
  TradeOrderCreateUpdateDto? lastCreatedDto;

  @override
  Future<TradeOrderDto> createOrder(TradeOrderCreateUpdateDto dto) async {
    lastCreatedDto = dto;
    return TradeOrderDto(
      id: 99,
      financialYearId: dto.financialYearId,
      orderType: dto.orderType,
      orderNo: 'PO-26-27-000099',
      orderDate: dto.orderDate,
      partyId: dto.partyId,
      partyName: 'Saurashtra Dairy',
      status: dto.status,
      grossAmount: 4200,
      discountAmount: 0,
      taxAmount: 210,
      netAmount: 4410,
      isCancelled: false,
    );
  }
}

void main() {
  testWidgets(
      'ReportsScreen GST tab switches cleanly to Annual GSTR-9 and TDS/TCS compliance views',
      (tester) async {
    tester.view.physicalSize = const Size(1440, 1100);
    tester.view.devicePixelRatio = 1.0;
    addTearDown(tester.view.reset);

    final gstr9 = Gstr9SummaryDto(
      companyId: 1,
      fromDate: DateTime(2026, 4, 1),
      toDate: DateTime(2027, 3, 31),
      financialYearName: '2026-27',
      b2bTaxable: 250000,
      b2cTaxable: 120000,
      creditDebitNotesNet: -10000,
      exemptNonGstSales: 5000,
      totalOutwardTaxable: 365000,
      outwardCgst: 21600,
      outwardSgst: 21600,
      outwardIgst: 0,
      totalOutwardTax: 43200,
      inputCgst: 9000,
      inputSgst: 9000,
      inputIgst: 0,
      totalItcAvailed: 18000,
      netCgstPayable: 12600,
      netSgstPayable: 12600,
      netIgstPayable: 0,
      totalNetCashPayable: 25200,
      monthlyBreakdown: [
        Gstr9MonthlyRowDto(
          year: 2026,
          month: 4,
          monthLabel: 'Apr 2026',
          outwardTaxable: 100000,
          outwardTax: 12000,
          inputItc: 5000,
          netPayable: 7000,
        ),
      ],
    );

    final tds = TdsTcsSummaryDto(
      companyId: 1,
      fromDate: DateTime(2026, 4, 1),
      toDate: DateTime(2027, 3, 31),
      actionRequiredCount: 2,
      missingPanRiskCount: 1,
      totalEstimatedTax: 5200,
      sections: const [
        TdsTcsSectionSummaryDto(
          section: '194Q',
          description: 'TDS on Purchase of Goods (> ₹50L)',
          thresholdAmount: 5000000,
          defaultRate: 0.1,
          partyCount: 2,
          actionRequiredCount: 2,
          missingPanCount: 1,
          totalCumulativeAmount: 10300000,
          totalTaxableExcess: 300000,
          totalEstimatedTax: 5200,
        ),
      ],
      rows: const [
        TdsTcsPartyRowDto(
          partyId: 5,
          accountId: 15,
          partyName: 'Unverified Milk Co',
          pan: '',
          section: '194Q',
          cumulativeAmount: 5100000,
          thresholdAmount: 5000000,
          taxableExcess: 100000,
          applicableRate: 5.0,
          estimatedTax: 5000,
          status: 'MissingPanRisk',
        ),
      ],
    );

    await tester.pumpWidget(
      ProviderScope(
        overrides: [
          authNotifierProvider.overrideWith(() => _FakeAuthNotifier()),
          gstr1SummaryProvider.overrideWith((ref, _) async => const Gstr1SummaryDto(
                invoiceCount: 1,
                totalTaxableValue: 10000,
                totalCGST: 900,
                totalSGST: 900,
                totalIGST: 0,
              )),
          gstr3bSummaryProvider.overrideWith((ref, _) async => const Gstr3bSummaryDto(
                outwardTaxableValue: 10000,
                outwardCGST: 900,
                outwardSGST: 900,
                outwardIGST: 0,
                eligibleItcCGST: 450,
                eligibleItcSGST: 450,
                eligibleItcIGST: 0,
              )),
          cdnrReportProvider.overrideWith((ref, _) async => const []),
          gstr9SummaryProvider.overrideWith((ref) async => gstr9),
          tdsTcsSummaryProvider.overrideWith((ref) async => tds),
        ],
        child: MaterialApp(
          theme: AppTheme.lightTheme,
          home: const Scaffold(body: ReportsScreen(initialTab: 3)),
        ),
      ),
    );
    await tester.pumpAndSettle();

    expect(find.text('GSTR-1 Summary (Outward Supplies)'), findsOneWidget);

    await tester.tap(find.text('Annual GSTR-9'));
    await tester.pumpAndSettle();
    expect(find.text('Part II — Outward Supplies'), findsOneWidget);
    expect(find.text('Export GSTR-9 Excel'), findsOneWidget);
    expect(find.text('Apr 2026'), findsOneWidget);

    await tester.tap(find.text('TDS / TCS (194C / 194J / 194Q / 206C)'));
    await tester.pumpAndSettle();
    expect(find.text('Section 194Q'), findsOneWidget);
    expect(find.text('Unverified Milk Co'), findsOneWidget);
    expect(find.text('Missing PAN Risk'), findsOneWidget);
    expect(find.text('Export TDS/TCS Excel'), findsOneWidget);
  });

  testWidgets(
      'AI Forecast tab renders 30/60/90-day cash-flow cards, filter chips, and creates Draft PO',
      (tester) async {
    tester.view.physicalSize = const Size(1440, 1100);
    tester.view.devicePixelRatio = 1.0;
    addTearDown(tester.view.reset);

    final fakeOrderRepo = _FakeOrderRepo();

    final cashFlow = CashFlowForecastDto(
      companyId: 1,
      horizonDays: 90,
      currentCashBalance: 25000,
      currentBankBalance: 175000,
      currentLiquidBalance: 200000,
      avgMonthlyOperatingExpense: 30000,
      totalOpenReceivable: 80000,
      totalOpenPayable: 40000,
      buckets: const [
        CashFlowBucketDto(
          bucketLabel: '30 Days',
          horizonDays: 30,
          projectedInflow: 60000,
          projectedOutflow: 30000,
          netCashFlow: 30000,
          projectedClosingBalance: 230000,
        ),
        CashFlowBucketDto(
          bucketLabel: '60 Days',
          horizonDays: 60,
          projectedInflow: 80000,
          projectedOutflow: 70000,
          netCashFlow: 10000,
          projectedClosingBalance: 210000,
        ),
        CashFlowBucketDto(
          bucketLabel: '90 Days',
          horizonDays: 90,
          projectedInflow: 80000,
          projectedOutflow: 100000,
          netCashFlow: -20000,
          projectedClosingBalance: 180000,
        ),
      ],
      latePaymentRisks: const [
        LatePaymentRiskCustomerDto(
          partyId: 2,
          partyName: 'Delayed Retail Mart',
          mobileNo: '9876543210',
          openBalance: 45000,
          overdueAmount: 30000,
          averageDelayDays: 38,
          oldestOverdueDays: 38,
          riskLevel: 'High',
        ),
      ],
    );

    const demand = DemandForecastReportDto(
      companyId: 1,
      lookbackDays: 90,
      leadTimeDays: 14,
      reorderNowCount: 1,
      lowCoverCount: 0,
      deadStockCount: 1,
      deadStockValue: 10000,
      expiringSoonCount: 0,
      items: [
        DemandForecastItemDto(
          productId: 10,
          productCode: 'GHEE-1L',
          productName: 'A2 Cow Ghee 1L',
          unit: 'PCS',
          unitsPerBox: 12,
          currentStock: 6,
          reorderLevel: 12,
          purchasePrice: 500,
          stockValue: 3000,
          totalSoldInPeriod: 180,
          dailyVelocity: 2.0,
          daysOfCover: 3.0,
          suggestedReorderQty: 84,
          suggestedBoxes: 7,
          estimatedOrderCost: 42000,
          expiringQtyNext45Days: 0,
          status: 'ReorderNow',
        ),
        DemandForecastItemDto(
          productId: 11,
          productCode: 'SLOW-01',
          productName: 'Seasonal Honey 500g',
          unit: 'PCS',
          unitsPerBox: 1,
          currentStock: 50,
          reorderLevel: 0,
          purchasePrice: 200,
          stockValue: 10000,
          totalSoldInPeriod: 0,
          dailyVelocity: 0,
          daysOfCover: 999,
          suggestedReorderQty: 0,
          suggestedBoxes: 0,
          estimatedOrderCost: 0,
          expiringQtyNext45Days: 0,
          status: 'DeadStock',
        ),
      ],
    );

    await tester.pumpWidget(
      ProviderScope(
        overrides: [
          authNotifierProvider.overrideWith(() => _FakeAuthNotifier()),
          orderRepositoryProvider.overrideWithValue(fakeOrderRepo),
          cashFlowForecastProvider.overrideWith((ref) async => cashFlow),
          demandForecastProvider.overrideWith((ref) async => demand),
          partiesListProvider.overrideWith((ref) async => [
                PartyDto(
                  id: 21,
                  partyName: 'Saurashtra Dairy',
                  partyType: 'Supplier',
                  accountId: 50,
                  mobileNo: '9876543210',
                  gstin: '24AABCS1234F1Z2',
                  registrationType: 0,
                  creditDays: 15,
                  openingBalance: 0,
                  state: 'Gujarat',
                  stateCode: '24',
                ),
              ]),
          productsListProvider.overrideWith((ref) async => [
                ProductDto(
                  id: 10,
                  productCode: 'GHEE-1L',
                  productName: 'A2 Cow Ghee 1L',
                  category: 'Dairy',
                  unit: 'PCS',
                  unitsPerBox: 12,
                  purchasePrice: 500,
                  salePrice: 650,
                  gstPercent: 5,
                  currentStock: 6,
                  reorderLevel: 12,
                  isActive: true,
                  isStockItem: true,
                  hsnCode: '0405',
                  barcode: '',
                  description: '',
                ),
              ]),
          warehousesListProvider.overrideWith((ref) async => [
                WarehouseDto(
                  id: 1,
                  warehouseCode: 'MAIN',
                  warehouseName: 'Main Warehouse',
                  isActive: true,
                ),
              ]),
        ],
        child: MaterialApp(
          theme: AppTheme.lightTheme,
          home: const Scaffold(body: ReportsScreen(initialTab: 10)),
        ),
      ),
    );
    await tester.pumpAndSettle();

    expect(find.text('30 Days'), findsOneWidget);
    expect(find.text('60 Days'), findsOneWidget);
    expect(find.text('90 Days'), findsOneWidget);
    expect(find.text('Delayed Retail Mart'), findsOneWidget);
    expect(find.text('WhatsApp Reminder'), findsOneWidget);

    expect(find.text('A2 Cow Ghee 1L'), findsOneWidget);
    expect(find.text('Seasonal Honey 500g'), findsOneWidget);
    expect(find.text('7 Box (84 PCS)'), findsOneWidget);

    await tester.ensureVisible(find.text('Dead Stock (1)'));
    await tester.pumpAndSettle();
    await tester.tap(find.text('Dead Stock (1)'));
    await tester.pumpAndSettle();
    expect(find.text('Seasonal Honey 500g'), findsOneWidget);
    expect(find.text('A2 Cow Ghee 1L'), findsNothing);

    await tester.tap(find.text('Reorder Now (1)'));
    await tester.pumpAndSettle();
    expect(find.text('A2 Cow Ghee 1L'), findsOneWidget);

    await tester.ensureVisible(find.text('Create Draft PO').first);
    await tester.pumpAndSettle();
    await tester.tap(find.text('Create Draft PO').first);
    await tester.pumpAndSettle();

    expect(find.text('Create Draft Purchase Order'), findsOneWidget);
    await tester
        .tap(find.widgetWithText(ElevatedButton, 'Create Draft PO').last);
    await tester.pumpAndSettle();

    expect(fakeOrderRepo.lastCreatedDto, isNotNull);
    expect(fakeOrderRepo.lastCreatedDto!.orderType, 'PurchaseOrder');
    expect(fakeOrderRepo.lastCreatedDto!.status, 'Draft');
    expect(fakeOrderRepo.lastCreatedDto!.partyId, 21);
    expect(fakeOrderRepo.lastCreatedDto!.items.first.quantity, 84);
  });
}
