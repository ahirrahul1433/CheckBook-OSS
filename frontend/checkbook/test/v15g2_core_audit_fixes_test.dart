import 'package:checkbook/features/auth/presentation/auth_notifier.dart';
import 'package:checkbook/features/company/domain/company_models.dart';
import 'package:checkbook/features/dashboard/data/dashboard_repository.dart';
import 'package:checkbook/features/dashboard/domain/dashboard_models.dart';
import 'package:checkbook/features/dashboard/presentation/dashboard_controller.dart';
import 'package:checkbook/features/dashboard/presentation/widgets/trend_chart.dart';
import 'package:checkbook/features/import/domain/purchase_import_models.dart';
import 'package:checkbook/features/orders/domain/order_models.dart';
import 'package:checkbook/features/printing/canvas_designer/canvas_layout_models.dart';
import 'package:checkbook/features/printing/canvas_designer/canvas_starter_templates.dart';
import 'package:checkbook/features/reports/domain/compliance_models.dart';
import 'package:checkbook/features/sales/domain/invoice_models.dart';
import 'package:checkbook/features/sales/domain/recurring_invoice_models.dart';
import 'package:checkbook/features/vouchers/presentation/smart_entry_dialog.dart';
import 'package:flutter_riverpod/flutter_riverpod.dart';
import 'package:flutter_test/flutter_test.dart';
import 'package:material_ui/material_ui.dart';

class _UnauthenticatedAuthNotifier extends AuthNotifier {
  @override
  AuthState build() => const AuthState(status: AuthStatus.unauthenticated);
}

class _FakeDashboardRepository implements DashboardRepository {
  int? calledCompanyId;

  @override
  Future<AccountingHealthReportDto> getHealthCheck(
    int companyId, {
    DateTime? asOfDate,
  }) async {
    calledCompanyId = companyId;
    throw UnimplementedError('Should not be called when unauthenticated');
  }

  @override
  dynamic noSuchMethod(Invocation invocation) => super.noSuchMethod(invocation);
}

void main() {
  group('v1.5-G2 Core Audit Fixes', () {
    test('P2-003..008: DTOs serialize dates as UTC midnight of calendar day', () {
      final d1 = DateTime(2026, 4, 1, 23, 45);
      final d2 = DateTime(2027, 3, 31, 0, 5);

      final companyDto = CompanyCreateDto(
        companyName: 'Test Co',
        companyCode: 'TC01',
        city: 'Surat',
        pinCode: '395001',
        pan: 'AABCM1234F',
        ownerName: 'Owner',
        mobileNo: '9876543210',
        email: 'a@b.com',
        address: 'Addr',
        gstNo: '24AAAAA0000A1Z5',
        stateCode: '24',
        registrationType: 1,
        financialYearStartDate: d1,
        financialYearEndDate: d2,
      ).toJson();
      expect(companyDto['financialYearStartDate'], '2026-04-01T00:00:00.000Z');
      expect(companyDto['financialYearEndDate'], '2027-03-31T00:00:00.000Z');

      final importDto = PurchaseBillImportDto(
        billNo: 'PB-1',
        billDate: d1,
        supplierName: 'Supp',
        isNewSupplier: false,
        grandTotal: 100,
        isDuplicate: false,
        items: const [],
      ).toJson();
      expect(importDto['billDate'], '2026-04-01T00:00:00.000Z');

      final orderDto = TradeOrderCreateUpdateDto(
        financialYearId: 1,
        orderType: 'SalesOrder',
        orderDate: d1,
        validUntilDate: d2,
        partyId: 1,
        items: const [],
      ).toJson();
      expect(orderDto['orderDate'], '2026-04-01T00:00:00.000Z');
      expect(orderDto['validUntilDate'], '2027-03-31T00:00:00.000Z');

      final recurringDto = RecurringInvoiceCreateDto(
        templateName: 'Monthly',
        partyId: 1,
        frequency: 'Monthly',
        nextRunDate: d1,
        items: <InvoiceItemCreateDto>[],
      ).toJson();
      expect(recurringDto['nextRunDate'], '2026-04-01T00:00:00.000Z');

      final assetDto = FixedAssetCreateDto(
        assetName: 'Printer',
        assetBlock: 'PlantMachinery15',
        purchaseDate: d1,
        purchaseCost: 15000,
      ).toJson();
      expect(assetDto['purchaseDate'], '2026-04-01T00:00:00.000Z');
    });

    test('P2-010: Thermal starter layout includes totals.igst', () {
      final layout = CanvasStarterTemplates.buildStarter(
        CanvasDocType.salesInvoice,
        paperSize: 'Thermal80mm',
      );
      final keys = layout.elements
          .map((e) => e.fieldKey)
          .whereType<String>()
          .toSet();
      expect(keys, contains('totals.igst'));
      expect(keys, contains('totals.cgst'));
      expect(keys, contains('totals.sgst'));
    });

    test('P2-016: accountingHealthCheckProvider throws StateError without company', () async {
      final fakeRepo = _FakeDashboardRepository();
      final container = ProviderContainer(
        overrides: [
          authNotifierProvider.overrideWith(() => _UnauthenticatedAuthNotifier()),
          dashboardRepositoryProvider.overrideWithValue(fakeRepo),
        ],
      );
      addTearDown(container.dispose);

      await expectLater(
        container.read(accountingHealthCheckProvider.future),
        throwsStateError,
      );
      expect(fakeRepo.calledCompanyId, isNull);
    });

    testWidgets('P2-017: TrendChart renders 31 daily points at 320px without overflow', (tester) async {
      final points = List.generate(
        31,
        (i) => DashboardTrendPointDto(
          periodLabel: 'D${i + 1}',
          date: DateTime(2026, 5, i + 1),
          salesAmount: (i + 1) * 100,
          purchaseAmount: (i + 1) * 60,
          profitAmount: (i + 1) * 40,
        ),
      );

      await tester.pumpWidget(
        ProviderScope(
          overrides: [
            dashboardTrendProvider('Monthly').overrideWith((ref) async => points),
          ],
          child: const MaterialApp(
            home: Scaffold(
              body: SingleChildScrollView(
                child: SizedBox(
                  width: 320,
                  child: TrendChart(),
                ),
              ),
            ),
          ),
        ),
      );
      await tester.pumpAndSettle();

      expect(tester.takeException(), isNull);
      expect(find.text('D31'), findsOneWidget);
    });

    testWidgets('P2-001: SmartEntryDialog dirty discard closes cleanly without loop', (tester) async {
      bool? dialogResult = true;

      await tester.pumpWidget(
        ProviderScope(
          child: MaterialApp(
            home: Builder(
              builder: (context) => Scaffold(
                body: Center(
                  child: ElevatedButton(
                    onPressed: () async {
                      dialogResult = await showSmartEntryDialog(context);
                    },
                    child: const Text('Open'),
                  ),
                ),
              ),
            ),
          ),
        ),
      );

      await tester.tap(find.text('Open'));
      await tester.pumpAndSettle();
      expect(find.byType(SmartEntryDialog), findsOneWidget);

      // Make dialog dirty by entering an amount
      await tester.enterText(find.byType(TextFormField).first, '250');
      await tester.pump();

      // Trigger close via Cancel button
      await tester.tap(find.widgetWithText(TextButton, 'Cancel'));
      await tester.pumpAndSettle();

      // Discard confirmation appears
      expect(find.text('Discard unsaved changes?'), findsOneWidget);
      await tester.tap(find.text('Discard & Close'));
      await tester.pumpAndSettle();

      expect(find.byType(SmartEntryDialog), findsNothing);
      expect(dialogResult, isFalse);
      expect(tester.takeException(), isNull);
    });
  });
}
