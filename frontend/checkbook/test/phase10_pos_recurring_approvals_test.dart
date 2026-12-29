import 'package:checkbook/features/ai/data/ai_repository.dart';
import 'package:checkbook/features/ai/domain/ai_models.dart';
import 'package:checkbook/features/ai/presentation/ai_inbox_screen.dart';
import 'package:checkbook/features/ai/presentation/ai_providers.dart';
import 'package:checkbook/features/auth/domain/auth_models.dart';
import 'package:checkbook/features/auth/presentation/auth_notifier.dart';
import 'package:checkbook/features/inventory/domain/inventory_models.dart';
import 'package:checkbook/features/inventory/presentation/inventory_providers.dart';
import 'package:checkbook/features/parties/domain/party_models.dart';
import 'package:checkbook/features/parties/presentation/party_providers.dart';
import 'package:checkbook/features/sales/domain/invoice_models.dart';
import 'package:checkbook/features/sales/domain/pos_models.dart';
import 'package:checkbook/features/sales/domain/recurring_invoice_models.dart';
import 'package:checkbook/features/sales/presentation/invoice_providers.dart';
import 'package:checkbook/features/sales/presentation/pos_counter_tab.dart';
import 'package:checkbook/features/sales/presentation/recurring_invoices_dialog.dart';
import 'package:checkbook/features/sales/presentation/sales_screen.dart';
import 'package:dio/dio.dart';
import 'package:flutter_riverpod/flutter_riverpod.dart';
import 'package:flutter_test/flutter_test.dart';
import 'package:material_ui/material_ui.dart';

class _FakeAdminAuthNotifier extends AuthNotifier {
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

class _FakeAiRepo extends AiRepository {
  _FakeAiRepo() : super(Dio());
  int? lastApprovedId;
  int? lastRejectedId;

  @override
  Future<ApprovalRequestDto> approveRequest(int id,
      {String? reviewNotes}) async {
    lastApprovedId = id;
    return ApprovalRequestDto(
      id: id,
      entityType: 'Invoice',
      entityId: 55,
      reason: 'Discount > 10%',
      amount: 12500,
      requestedBy: 'operator1',
      requestedAtUtc: DateTime.utc(2026, 12, 4),
      status: 'Approved',
      reviewedBy: 'admin',
    );
  }

  @override
  Future<ApprovalRequestDto> rejectRequest(int id,
      {String? reviewNotes}) async {
    lastRejectedId = id;
    return ApprovalRequestDto(
      id: id,
      entityType: 'Voucher',
      entityId: 77,
      reason: 'Cash voucher',
      amount: 15000,
      requestedBy: 'operator1',
      requestedAtUtc: DateTime.utc(2026, 12, 4),
      status: 'Rejected',
      reviewedBy: 'admin',
    );
  }
}

void main() {
  group('Phase 10 Counter POS, Recurring Invoices & Owner Approvals', () {
    final sampleProducts = [
      const ProductDto(
        id: 1,
        productCode: 'TEA-500',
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
    ];

    final sampleParties = [
      const PartyDto(
        id: 10,
        accountId: 100,
        partyName: 'Patel Kirana Store',
        partyType: 'Customer',
        mobileNo: '9876543210',
        gstin: '',
        registrationType: 0,
        creditDays: 15,
        openingBalance: 0,
      ),
    ];

    testWidgets(
        'SalesScreen exposes Counter POS tab and Open Shift card when no shift is open',
        (tester) async {
      await tester.binding.setSurfaceSize(const Size(1440, 900));
      addTearDown(() => tester.binding.setSurfaceSize(null));

      await tester.pumpWidget(
        ProviderScope(
          overrides: [
            authNotifierProvider.overrideWith(() => _FakeAdminAuthNotifier()),
            invoicesListProvider.overrideWith((ref) async => const <InvoiceDto>[]),
            posActiveShiftProvider.overrideWith((ref) async => null),
            productsListProvider.overrideWith((ref) async => sampleProducts),
            partiesListProvider.overrideWith((ref) async => sampleParties),
            warehousesListProvider.overrideWith((ref) async => const <WarehouseDto>[]),
          ],
          child: const MaterialApp(
            home: Scaffold(body: SalesScreen()),
          ),
        ),
      );
      await tester.pumpAndSettle();

      expect(find.text('Counter POS'), findsOneWidget);
      expect(find.text('Recurring'), findsOneWidget);

      await tester.tap(find.text('Counter POS'));
      await tester.pumpAndSettle();

      expect(find.byType(PosCounterTab), findsOneWidget);
      expect(find.text('Open Shift'), findsOneWidget);
      expect(find.text('Opening Cash (₹)'), findsOneWidget);
    });

    testWidgets(
        'PosCounterTab active shift supports barcode add, split payment chips, clean checkout label, and Close Shift Z-Report dialog',
        (tester) async {
      await tester.binding.setSurfaceSize(const Size(1440, 900));
      addTearDown(() => tester.binding.setSurfaceSize(null));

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

      await tester.pumpWidget(
        ProviderScope(
          overrides: [
            authNotifierProvider.overrideWith(() => _FakeAdminAuthNotifier()),
            posActiveShiftProvider.overrideWith((ref) async => activeShift),
            productsListProvider.overrideWith((ref) async => sampleProducts),
            partiesListProvider.overrideWith((ref) async => sampleParties),
            warehousesListProvider.overrideWith((ref) async => const <WarehouseDto>[]),
          ],
          child: const MaterialApp(
            home: Scaffold(
              body: SingleChildScrollView(child: PosCounterTab()),
            ),
          ),
        ),
      );
      await tester.pumpAndSettle();

      expect(find.text('Shift #7 • cashier1'), findsOneWidget);
      expect(find.text('Close Shift & Z-Report'), findsOneWidget);
      expect(find.text('Complete & Print 80mm Receipt'), findsOneWidget);
      expect(find.textContaining('(Ctrl+Enter)'), findsNothing);

      final barcodeField =
          find.widgetWithText(TextField, 'Barcode / Product Search');
      await tester.enterText(barcodeField, '8901234567890');
      await tester.testTextInput.receiveAction(TextInputAction.done);
      await tester.pumpAndSettle();

      expect(find.text('Assam Tea 500g'), findsOneWidget);
      expect(find.text('Full Cash'), findsOneWidget);
      expect(find.text('Full UPI'), findsOneWidget);
      expect(find.text('Full Card'), findsOneWidget);

      await tester.tap(find.text('Close Shift & Z-Report'));
      await tester.pumpAndSettle();
      expect(find.text('Expected Drawer Cash'), findsOneWidget);
      expect(find.text('Actual Cash in Drawer (₹)'), findsOneWidget);
    });

    testWidgets(
        'RecurringInvoicesDialog lists templates and opens Create Template form',
        (tester) async {
      await tester.binding.setSurfaceSize(const Size(1440, 900));
      addTearDown(() => tester.binding.setSurfaceSize(null));

      final fakeTemplates = [
        RecurringInvoiceDto(
          id: 3,
          companyId: 1,
          templateName: 'Monthly Dairy Supply',
          partyId: 10,
          partyName: 'Patel Kirana Store',
          frequency: 'Monthly',
          nextRunDate: DateTime.utc(2026, 12, 10),
          itemsJson: '[]',
          createdAt: DateTime.utc(2026, 11, 10),
        ),
      ];

      await tester.pumpWidget(
        ProviderScope(
          overrides: [
            recurringInvoicesProvider.overrideWith((ref) async => fakeTemplates),
            partiesListProvider.overrideWith((ref) async => sampleParties),
            productsListProvider.overrideWith((ref) async => sampleProducts),
          ],
          child: const MaterialApp(
            home: Scaffold(body: RecurringInvoicesDialog()),
          ),
        ),
      );
      await tester.pumpAndSettle();

      expect(find.text('Recurring Invoices'), findsOneWidget);
      expect(find.text('Monthly Dairy Supply'), findsOneWidget);
      expect(find.text('Monthly'), findsOneWidget);
      expect(find.text('Run Now'), findsOneWidget);

      await tester.tap(find.text('Create Template'));
      await tester.pumpAndSettle();
      expect(find.text('Template Name'), findsOneWidget);
      expect(find.text('Save Template'), findsOneWidget);
    });

    testWidgets(
        'AiInboxScreen Owner Approvals tab renders pending requests and approves on click',
        (tester) async {
      await tester.binding.setSurfaceSize(const Size(1440, 900));
      addTearDown(() => tester.binding.setSurfaceSize(null));

      final fakeAiRepo = _FakeAiRepo();
      final pendingApprovals = [
        ApprovalRequestDto(
          id: 9,
          companyId: 1,
          entityType: 'Invoice',
          entityId: 55,
          reason: 'Special festive discount 12%',
          amount: 12500,
          requestedBy: 'operator1',
          requestedAtUtc: DateTime.utc(2026, 12, 4),
          status: 'Pending',
        ),
      ];

      await tester.pumpWidget(
        ProviderScope(
          overrides: [
            authNotifierProvider.overrideWith(() => _FakeAdminAuthNotifier()),
            aiRepositoryProvider.overrideWithValue(fakeAiRepo),
            aiDraftsProvider(1)
                .overrideWith((ref) async => const <AiDraftSuggestionDto>[]),
            ownerApprovalsProvider('Pending')
                .overrideWith((ref) async => pendingApprovals),
          ],
          child: const MaterialApp(
            home: Scaffold(body: AiInboxScreen()),
          ),
        ),
      );
      await tester.pumpAndSettle();

      await tester.tap(find.text('Owner Approvals'));
      await tester.pumpAndSettle();

      expect(find.text('Invoice #55'), findsOneWidget);
      expect(find.text('Special festive discount 12%'), findsOneWidget);
      expect(find.text('₹12500.00'), findsOneWidget);
      expect(find.text('Approve'), findsOneWidget);
      expect(find.text('Reject'), findsOneWidget);

      await tester.tap(find.text('Approve'));
      await tester.pumpAndSettle();
      expect(fakeAiRepo.lastApprovedId, 9);
    });
  });
}
