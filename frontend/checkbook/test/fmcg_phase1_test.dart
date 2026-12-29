import 'dart:convert';

import 'package:checkbook/app/theme/theme.dart';
import 'package:checkbook/core/widgets/searchable_entity_dropdown.dart';
import 'package:checkbook/core/utils/whatsapp_share.dart';
import 'package:checkbook/features/auth/domain/auth_models.dart';
import 'package:checkbook/features/auth/presentation/auth_notifier.dart';
import 'package:checkbook/features/inventory/domain/inventory_models.dart';
import 'package:checkbook/features/inventory/presentation/inventory_providers.dart';
import 'package:checkbook/features/parties/domain/party_models.dart';
import 'package:checkbook/features/parties/presentation/party_providers.dart';
import 'package:checkbook/features/printing/services/invoice_pdf_service.dart';
import 'package:checkbook/features/printing/services/route_sheet_pdf_service.dart';
import 'package:checkbook/features/reports/domain/report_models.dart';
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
  test('formatQtyWithBoxes converts PCS and Boxes cleanly', () {
    expect(formatQtyWithBoxes(24, 12), '24 PCS (2 Box)');
    expect(formatQtyWithBoxes(26, 12), '26 PCS (2 B+2)');
    expect(formatQtyWithBoxes(5, 1), '5.00');
  });

  test('WhatsApp share formats Indian phone numbers and builds URIs', () {
    expect(formatIndianWhatsAppPhone('98765 43210'), '919876543210');
    expect(formatIndianWhatsAppPhone('09876543210'), '919876543210');
    expect(formatIndianWhatsAppPhone('919876543210'), '919876543210');
    expect(formatIndianWhatsAppPhone('12345'), '');

    final invMsg = buildInvoiceWhatsAppMessage(
      companyName: 'Demo Traders',
      invoiceNo: 'INV-001',
      invoiceDate: DateTime(2026, 12, 3),
      netAmount: 1500,
      previousBalance: 2500,
      companyUpiId: 'demotraders@upi',
    );
    expect(invMsg, contains('INV-001'));
    expect(invMsg, contains('Total Payable: *₹4000.00*'));
    expect(invMsg, contains('demotraders@upi'));

    final remMsg = buildPaymentReminderWhatsAppMessage(
      companyName: 'Demo Traders',
      partyName: 'Kiran Traders',
      outstandingAmount: 4000,
      companyUpiId: 'demotraders@upi',
    );
    expect(remMsg, contains('Kiran Traders'));
    expect(remMsg, contains('4,000.00'));

    final uri = buildWhatsAppShareUri(phone: '9876543210', message: 'Hello');
    expect(uri.toString(), 'https://wa.me/919876543210?text=Hello');
  });

  test('buildInvoicePdf generates A4, A5, and thermal80mm PDFs with balance, boxes & UPI QR', () async {
    final invoice = InvoiceDto(
      id: 1,
      financialYearId: 1,
      partyId: 10,
      partyName: 'Kiran Traders',
      invoiceType: 'Sales',
      invoiceNo: 'INV-101',
      invoiceDate: DateTime(2026, 12, 3),
      grossAmount: 2400,
      discountAmount: 0,
      taxAmount: 120,
      netAmount: 2520,
      remarks: 'Cash',
      isCancelled: false,
      items: const [
        InvoiceItemDto(
          id: 1,
          productId: 5,
          productName: 'Groundnut Oil 1L',
          quantity: 24,
          rate: 100,
          discount: 0,
          gstPercent: 5,
          amount: 2520,
        ),
      ],
    );

    for (final fmt in InvoicePrintFormat.values) {
      final bytes = await buildInvoicePdf(
        invoice: invoice,
        companyName: 'Demo Traders',
        companyGstin: '24AAAAA0000A1Z5',
        companyUpiId: 'demotraders@upi',
        previousBalance: 1000,
        productUnitsPerBoxById: const {5: 12},
        format: fmt,
      );
      expect(bytes.length, greaterThan(500));
      expect(utf8.decode(bytes.take(5).toList()), '%PDF-');
    }
  });

  test(
    'buildRouteSheetPdf generates valid PDF for loading and collection rows',
    () async {
      final sheet = RouteSheetDto(
        availableAreas: const ['Gondal Road'],
        loadingItems: const [
          RouteLoadingItemDto(
            productId: 5,
            productName: 'Groundnut Oil 1L',
            unit: 'PCS',
            unitsPerBox: 12,
            totalQty: 26,
            totalFreeQty: 0,
            totalBoxes: 2,
            remainingPcs: 2,
          ),
        ],
        collectionRows: const [
          RouteCollectionRowDto(
            partyId: 10,
            partyName: 'Kiran Traders',
            area: 'Gondal Road',
            mobileNo: '9876543210',
            previousBalance: 1000,
            periodSales: 2520,
            totalReceivable: 3520,
            invoiceCount: 1,
          ),
        ],
      );

      final bytes = await buildRouteSheetPdf(
        companyName: 'Demo Traders',
        areaLabel: 'Gondal Road',
        fromDate: DateTime(2026, 12, 1),
        toDate: DateTime(2026, 12, 3),
        sheet: sheet,
      );
      expect(bytes.length, greaterThan(500));
      expect(utf8.decode(bytes.take(5).toList()), '%PDF-');
    },
  );

  testWidgets(
    'Sales Box to PCS auto-conversion multiplies box qty by unitsPerBox on submit',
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
        unitsPerBox: 12,
        purchasePrice: 150,
        salePrice: 180,
        gstPercent: 5,
        currentStock: 100,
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

      await tester.tap(find.byType(SearchableDropdownField<PartyDto>).first);
      await tester.pumpAndSettle();
      await tester.tap(find.text('Kiran Traders').last);
      await tester.pumpAndSettle();

      final tableFields = find.descendant(
        of: find.byType(Table),
        matching: find.byType(TextFormField),
      );
      await tester.enterText(tableFields.at(0), 'Groundnut');
      await tester.pumpAndSettle();
      await tester.tap(find.text('Groundnut Oil 1L').last);
      await tester.pumpAndSettle();

      // Switch to BOX mode and enter 2 boxes => 24 PCS
      await tester.tap(find.text('BOX'));
      await tester.pumpAndSettle();
      await tester.enterText(
        find.byKey(const ValueKey('invoice-line-qty-0')),
        '2',
      );
      await tester.pumpAndSettle();

      expect(find.byTooltip('2 Box = 24 PCS'), findsOneWidget);

      await tester.tap(find.text('Save'));
      await tester.pumpAndSettle();

      expect(fakeInvRepo.lastCreated, isNotNull);
      expect(fakeInvRepo.lastCreated!.items.first.quantity, 24.0);
    },
  );
}
