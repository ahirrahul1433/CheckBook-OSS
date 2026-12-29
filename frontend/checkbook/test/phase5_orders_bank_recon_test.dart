import 'package:checkbook/app/theme/theme.dart';
import 'package:checkbook/features/auth/domain/auth_models.dart';
import 'package:checkbook/features/auth/presentation/auth_notifier.dart';
import 'package:checkbook/features/orders/data/order_repository.dart';
import 'package:checkbook/features/orders/domain/order_models.dart';
import 'package:checkbook/features/orders/presentation/order_providers.dart';
import 'package:checkbook/features/parties/presentation/party_providers.dart';
import 'package:checkbook/features/inventory/presentation/inventory_providers.dart';
import 'package:checkbook/features/printing/services/order_pdf_service.dart';
import 'package:checkbook/features/purchases/presentation/purchases_screen.dart';
import 'package:checkbook/features/sales/presentation/invoice_providers.dart';
import 'package:checkbook/features/sales/presentation/sales_screen.dart';
import 'package:checkbook/features/vouchers/domain/voucher_models.dart';
import 'package:checkbook/features/vouchers/presentation/voucher_providers.dart';
import 'package:checkbook/features/vouchers/presentation/vouchers_screen.dart';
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

class _FakeOrderRepository extends OrderRepository {
  _FakeOrderRepository() : super(Dio());
  int? lastConvertedId;

  @override
  Future<ConvertOrderToInvoiceResponseDto> convertToInvoice(
    int id, {
    bool allowNegativeStock = false,
    DateTime? invoiceDate,
    String? paymentMode,
  }) async {
    lastConvertedId = id;
    return ConvertOrderToInvoiceResponseDto(
      order: TradeOrderDto(
        id: id,
        financialYearId: 1,
        orderType: 'Quotation',
        orderNo: 'QTN-26-27-000001',
        orderDate: DateTime(2026, 12, 1),
        partyId: 10,
        partyName: 'Kiran Retail',
        status: 'Converted',
        grossAmount: 1000,
        discountAmount: 0,
        taxAmount: 50,
        netAmount: 1050,
        isCancelled: false,
        convertedInvoiceId: 77,
        convertedInvoiceNo: 'SAL-26-27-000001',
      ),
      invoiceId: 77,
      invoiceNo: 'SAL-26-27-000001',
    );
  }
}

class _FakeBankReconNotifier extends BankStatementReconNotifier {
  _FakeBankReconNotifier(this._initial);
  final BankStatementReconPreviewDto? _initial;

  @override
  AsyncValue<BankStatementReconPreviewDto?> build() => AsyncData(_initial);
}

void main() {
  test('buildOrderPdf generates non-empty PDF for Quotation, DeliveryChallan, and PO',
      () async {
    for (final type in const ['Quotation', 'DeliveryChallan', 'PurchaseOrder']) {
      final order = TradeOrderDto(
        id: 1,
        financialYearId: 1,
        orderType: type,
        orderNo: '$type-001',
        orderDate: DateTime(2026, 12, 1),
        validUntilDate: DateTime(2026, 12, 15),
        partyId: 5,
        partyName: 'Shree Traders',
        status: 'Confirmed',
        grossAmount: 1000,
        discountAmount: 0,
        taxAmount: 180,
        netAmount: 1180,
        notes: 'Deliver before 5 PM',
        isCancelled: false,
        items: const [
          TradeOrderItemDto(
            id: 1,
            productId: 2,
            productName: 'Groundnut Oil 5L',
            productCode: 'OIL-5L',
            hsnCode: '1508',
            quantity: 2,
            rate: 500,
            gstPercent: 18,
            taxAmount: 180,
            lineTotal: 1180,
          ),
        ],
      );

      final bytes = await buildOrderPdf(
        order: order,
        companyName: 'Demo Traders',
        companyGstin: '24AAAAA0000A1Z5',
      );
      expect(bytes.length, greaterThan(1000));
      expect(String.fromCharCodes(bytes.take(4)), '%PDF');
    }
  });

  testWidgets(
      'Sales and Purchase Order Cycle tabs render orders and trigger 1-click Convert to Invoice',
      (tester) async {
    tester.view.physicalSize = const Size(1440, 1000);
    tester.view.devicePixelRatio = 1.0;
    addTearDown(tester.view.reset);

    final fakeOrderRepo = _FakeOrderRepository();
    final orders = [
      TradeOrderDto(
        id: 11,
        financialYearId: 1,
        orderType: 'Quotation',
        orderNo: 'QTN-26-27-000001',
        orderDate: DateTime(2026, 12, 1),
        partyId: 10,
        partyName: 'Kiran Retail',
        status: 'Confirmed',
        grossAmount: 1000,
        discountAmount: 0,
        taxAmount: 50,
        netAmount: 1050,
        isCancelled: false,
        items: const [
          TradeOrderItemDto(
            id: 1,
            productId: 5,
            productName: 'Cow Ghee 1L',
            quantity: 2,
            rate: 500,
            gstPercent: 5,
            taxAmount: 50,
            lineTotal: 1050,
          ),
        ],
      ),
      TradeOrderDto(
        id: 12,
        financialYearId: 1,
        orderType: 'PurchaseOrder',
        orderNo: 'PO-26-27-000001',
        orderDate: DateTime(2026, 12, 1),
        partyId: 20,
        partyName: 'Khodiyar Mill',
        status: 'Draft',
        grossAmount: 2000,
        discountAmount: 0,
        taxAmount: 100,
        netAmount: 2100,
        isCancelled: false,
        items: const [
          TradeOrderItemDto(
            id: 2,
            productId: 5,
            productName: 'Cow Ghee 1L',
            quantity: 5,
            rate: 400,
            gstPercent: 5,
            taxAmount: 100,
            lineTotal: 2100,
          ),
        ],
      ),
    ];

    await tester.pumpWidget(
      ProviderScope(
        overrides: [
          authNotifierProvider.overrideWith(() => _FakeAuthNotifier()),
          orderRepositoryProvider.overrideWithValue(fakeOrderRepo),
          invoicesListProvider.overrideWith((ref) async => const []),
          partiesListProvider.overrideWith((ref) async => const []),
          productsListProvider.overrideWith((ref) async => const []),
          warehousesListProvider.overrideWith((ref) async => const []),
          tradeOrdersProvider.overrideWith((ref, _) async => orders),
        ],
        child: MaterialApp(
          theme: AppTheme.lightTheme,
          home: const Scaffold(body: SalesScreen()),
        ),
      ),
    );
    await tester.pumpAndSettle();

    // Switch to Sales -> Orders & Challans sub-tab
    await tester.tap(find.text('Orders & Challans'));
    await tester.pumpAndSettle();

    expect(find.text('QTN-26-27-000001'), findsOneWidget);
    expect(find.text('PO-26-27-000001'), findsNothing);
    expect(find.text('Convert to Invoice'), findsOneWidget);

    await tester.ensureVisible(find.text('Convert to Invoice'));
    await tester.pumpAndSettle();
    await tester.tap(find.text('Convert to Invoice'));
    await tester.pumpAndSettle();
    expect(find.text('Convert to Sales Invoice'), findsOneWidget);

    await tester.tap(find.widgetWithText(ElevatedButton, 'Convert to Invoice'));
    await tester.pumpAndSettle();
    expect(fakeOrderRepo.lastConvertedId, 11);

    // Purchase -> Purchase Orders & GRN sub-tab
    await tester.pumpWidget(
      ProviderScope(
        overrides: [
          authNotifierProvider.overrideWith(() => _FakeAuthNotifier()),
          orderRepositoryProvider.overrideWithValue(fakeOrderRepo),
          invoicesListProvider.overrideWith((ref) async => const []),
          partiesListProvider.overrideWith((ref) async => const []),
          productsListProvider.overrideWith((ref) async => const []),
          warehousesListProvider.overrideWith((ref) async => const []),
          tradeOrdersProvider.overrideWith((ref, _) async => orders),
        ],
        child: MaterialApp(
          theme: AppTheme.lightTheme,
          home: const Scaffold(body: PurchasesScreen()),
        ),
      ),
    );
    await tester.pumpAndSettle();

    await tester.tap(find.text('Purchase Orders & GRN'));
    await tester.pumpAndSettle();

    expect(find.text('PO-26-27-000001'), findsOneWidget);
    expect(find.text('Convert to Bill'), findsOneWidget);
  });

  testWidgets(
      'Bank Statement Auto-Recon panel renders summary chips, match badges, and Approve button',
      (tester) async {
    tester.view.physicalSize = const Size(1440, 1100);
    tester.view.devicePixelRatio = 1.0;
    addTearDown(tester.view.reset);

    final preview = BankStatementReconPreviewDto(
      bankAccountId: 2,
      bankAccountName: 'HDFC Bank Current',
      totalLines: 4,
      matchedVouchers: 1,
      suggestedReceipts: 1,
      suggestedPayments: 1,
      unmatched: 1,
      lines: [
        BankStatementReconLineDto(
          lineIndex: 0,
          txnDate: DateTime(2026, 12, 3),
          narration: 'NEFT BANK CHARGES',
          debit: 1500,
          credit: 0,
          matchStatus: 'MatchedVoucher',
          matchedJournalId: 10,
          matchedVoucherNo: 'PAY-26-27-000005',
          confidenceScore: 0.98,
          matchReason: 'Matches posted voucher PAY-26-27-000005',
        ),
        BankStatementReconLineDto(
          lineIndex: 1,
          txnDate: DateTime(2026, 12, 3),
          narration: 'UPI CR PATEL PROVISION',
          debit: 0,
          credit: 5000,
          matchStatus: 'SuggestedReceipt',
          suggestedPartyId: 7,
          suggestedPartyName: 'Patel Provision',
          suggestedAccountId: 22,
          suggestedAccountName: 'Patel Provision',
          confidenceScore: 0.95,
          matchReason: 'Matches open invoice SAL-001',
        ),
        BankStatementReconLineDto(
          lineIndex: 2,
          txnDate: DateTime(2026, 12, 3),
          narration: 'IMPS DR KHODIYAR MILL',
          debit: 3200,
          credit: 0,
          matchStatus: 'SuggestedPayment',
          suggestedPartyId: 8,
          suggestedPartyName: 'Khodiyar Mill',
          suggestedAccountId: 23,
          suggestedAccountName: 'Khodiyar Mill',
          confidenceScore: 0.90,
          matchReason: 'Matches supplier Khodiyar Mill',
        ),
        BankStatementReconLineDto(
          lineIndex: 3,
          txnDate: DateTime(2026, 12, 3),
          narration: 'ATM WITHDRAWAL',
          debit: 250,
          credit: 0,
          matchStatus: 'Unmatched',
          confidenceScore: 0,
          matchReason: 'No automatic match found',
        ),
      ],
    );

    await tester.pumpWidget(
      ProviderScope(
        overrides: [
          authNotifierProvider.overrideWith(() => _FakeAuthNotifier()),
          vouchersListProvider.overrideWith((ref) async => const []),
          pendingChequesProvider.overrideWith((ref) async => const []),
          accountsListProvider.overrideWith((ref) async => const [
                AccountDto(
                  id: 2,
                  accountCode: 'AST002',
                  accountName: 'HDFC Bank Current',
                  accountGroup: 'Bank Accounts',
                  isActive: true,
                ),
                AccountDto(
                  id: 22,
                  accountCode: 'PTY01',
                  accountName: 'Patel Provision',
                  accountGroup: 'Sundry Debtors',
                  isActive: true,
                ),
                AccountDto(
                  id: 23,
                  accountCode: 'PTY02',
                  accountName: 'Khodiyar Mill',
                  accountGroup: 'Sundry Creditors',
                  isActive: true,
                ),
              ]),
          bankStatementReconProvider
              .overrideWith(() => _FakeBankReconNotifier(preview)),
        ],
        child: MaterialApp(
          theme: AppTheme.lightTheme,
          home: const Scaffold(
            body: VouchersScreen(initialMode: VoucherScreenMode.reconciliation),
          ),
        ),
      ),
    );
    await tester.pumpAndSettle();

    expect(find.text('Bank Statement Auto-Recon'), findsOneWidget);
    expect(find.text('Upload Bank Statement (CSV/PDF)'), findsOneWidget);
    expect(find.text('Matched Vouchers (1)'), findsOneWidget);
    expect(find.text('Suggested Receipts (1)'), findsOneWidget);
    expect(find.text('Suggested Payments (1)'), findsOneWidget);
    expect(find.text('Unmatched (1)'), findsOneWidget);
    expect(find.text('Approve & Post Selected'), findsOneWidget);
    expect(find.text('Matched Voucher (PAY-26-27-000005)'), findsOneWidget);
    expect(find.text('Suggested Receipt'), findsOneWidget);
    expect(find.text('Suggested Payment'), findsOneWidget);
  });
}
