import 'package:checkbook/core/widgets/searchable_entity_dropdown.dart';
import 'package:checkbook/features/auth/domain/auth_models.dart';
import 'package:checkbook/features/auth/presentation/auth_notifier.dart';
import 'package:checkbook/features/company/presentation/company_master_controller.dart';
import 'package:checkbook/features/inventory/domain/inventory_models.dart';
import 'package:checkbook/features/inventory/presentation/inventory_providers.dart';
import 'package:checkbook/features/parties/domain/party_models.dart';
import 'package:checkbook/features/parties/presentation/party_providers.dart';
import 'package:checkbook/features/printing/services/invoice_pdf_service.dart';
import 'package:checkbook/features/sales/domain/invoice_models.dart';
import 'package:checkbook/features/sales/presentation/sales_screen.dart';
import 'package:checkbook/features/settings/data/billing_preferences_storage.dart';
import 'package:checkbook/features/settings/data/settings_repository.dart';
import 'package:flutter/services.dart';
import 'package:flutter_riverpod/flutter_riverpod.dart';
import 'package:flutter_test/flutter_test.dart';
import 'package:material_ui/material_ui.dart';

class _ModeAuthNotifier extends AuthNotifier {
  _ModeAuthNotifier(this.registrationType);

  final int registrationType;

  @override
  AuthState build() => AuthState(
    status: AuthStatus.authenticated,
    activeContext: CompanyContextResponse(
      company: AuthorizedCompany(
        id: 1,
        companyName: 'Test Company',
        registrationType: registrationType,
      ),
      financialYear: const {'id': 1},
      accessMode: 'ReadWrite',
    ),
  );
}

class _MemoryBillingStorage extends BillingPreferencesStorage {
  BillingPreferences prefs = const BillingPreferences();

  @override
  Future<BillingPreferences> load() async => prefs;

  @override
  Future<void> saveDefaultIsGstBill(bool value) async {
    prefs = prefs.copyWith(defaultIsGstBill: value);
  }

  @override
  Future<void> saveShowInvoiceGstToggle(bool value) async {
    prefs = prefs.copyWith(showInvoiceGstToggle: value);
  }

  @override
  Future<void> saveShowBatchExpiryInInvoice(bool value) async {
    prefs = prefs.copyWith(showBatchExpiryInInvoice: value);
  }
}

class _NoCompanyAuthNotifier extends AuthNotifier {
  @override
  AuthState build() =>
      const AuthState(status: AuthStatus.authenticatedNoContext);
}

class _TestBillingPreferencesNotifier extends BillingPreferencesNotifier {
  @override
  BillingPreferences build() => const BillingPreferences();

  @override
  Future<void> setShowBatchExpiryInInvoice(bool value) async {
    state = state.copyWith(showBatchExpiryInInvoice: value);
  }
}

const _lowStockProduct = ProductDto(
  id: 7,
  productCode: 'MILK-1L',
  productName: 'Milk 1L',
  category: 'Dairy',
  unit: 'PCS',
  unitsPerBox: 12,
  purchasePrice: 20,
  salePrice: 25,
  gstPercent: 5,
  currentStock: 0.5,
  reorderLevel: 2,
  isActive: true,
  isStockItem: true,
  hsnCode: '0401',
  barcode: '',
  description: '',
);

Widget _invoiceWorkspace({required bool isPurchase}) => ProviderScope(
  overrides: [
    authNotifierProvider.overrideWith(_NoCompanyAuthNotifier.new),
    isGstCompanyProvider.overrideWithValue(false),
    billingPreferencesProvider.overrideWith(
      _TestBillingPreferencesNotifier.new,
    ),
    partiesListProvider.overrideWith((ref) async => <PartyDto>[]),
    productsListProvider.overrideWith((ref) async => const <ProductDto>[]),
    warehousesListProvider.overrideWith((ref) async => const []),
    hasZeroActiveWarehousesProvider.overrideWith((ref) => false),
  ],
  child: MaterialApp(
    home: Scaffold(
      body: InvoiceFormWorkspace(isPurchase: isPurchase, wrapInDialog: false),
    ),
  ),
);

InvoiceDto _sampleNonGstInvoice() => InvoiceDto(
  id: 1,
  financialYearId: 1,
  partyId: 1,
  partyName: 'Walk-in Customer',
  invoiceType: 'Sales',
  invoiceNo: 'SAL/001',
  invoiceDate: DateTime(2026, 12, 1),
  grossAmount: 500,
  discountAmount: 0,
  taxAmount: 0,
  netAmount: 500,
  remarks: '',
  isCancelled: false,
  items: const [
    InvoiceItemDto(
      id: 1,
      productId: 1,
      productName: 'Product',
      quantity: 2,
      rate: 250,
      discount: 0,
      gstPercent: 0,
      amount: 500,
    ),
  ],
);

void main() {
  group('v2.0 Non-GST mode and compact invoice grid', () {
    test(
      'company mode follows active registration type and refreshes live',
      () {
        final container = ProviderContainer(
          overrides: [
            authNotifierProvider.overrideWith(() => _ModeAuthNotifier(3)),
          ],
        );
        addTearDown(container.dispose);

        expect(container.read(isGstCompanyProvider), isFalse);
        container.read(authNotifierProvider.notifier).state = AuthState(
          status: AuthStatus.authenticated,
          activeContext: CompanyContextResponse(
            company: AuthorizedCompany(
              id: 1,
              companyName: 'Test Company',
              registrationType: 2,
            ),
            financialYear: const {'id': 1},
            accessMode: 'ReadWrite',
          ),
        );
        expect(container.read(isGstCompanyProvider), isTrue);
      },
    );

    test('Batch/Expiry is off by default and persists when toggled', () async {
      final storage = _MemoryBillingStorage();
      final container = ProviderContainer(
        overrides: [
          billingPreferencesStorageProvider.overrideWithValue(storage),
        ],
      );
      addTearDown(container.dispose);

      expect(
        container.read(billingPreferencesProvider).showBatchExpiryInInvoice,
        isFalse,
      );
      await container
          .read(billingPreferencesProvider.notifier)
          .setShowBatchExpiryInInvoice(true);
      expect(
        container.read(billingPreferencesProvider).showBatchExpiryInInvoice,
        isTrue,
      );
      expect(storage.prefs.showBatchExpiryInInvoice, isTrue);
    });

    testWidgets('selected product dropdown uses closed-arrow row callbacks', (
      tester,
    ) async {
      final focusNode = FocusNode();
      var upMoves = 0;
      var downMoves = 0;
      addTearDown(focusNode.dispose);

      await tester.pumpWidget(
        MaterialApp(
          home: Scaffold(
            body: SearchableDropdownField<String>(
              items: const ['Selected Product', 'Other Product'],
              value: 'Selected Product',
              label: 'Product',
              labelBuilder: (value) => value,
              focusNode: focusNode,
              onChanged: (_) {},
              onArrowUpWhenClosed: () => upMoves++,
              onArrowDownWhenClosed: () => downMoves++,
            ),
          ),
        ),
      );
      focusNode.requestFocus();
      await tester.pump();
      await tester.sendKeyEvent(LogicalKeyboardKey.arrowUp);
      await tester.sendKeyEvent(LogicalKeyboardKey.arrowDown);

      expect(upMoves, 1);
      expect(downMoves, 1);
    });

    testWidgets('dropdown flips above its anchor near the viewport bottom', (
      tester,
    ) async {
      tester.view.physicalSize = const Size(800, 600);
      tester.view.devicePixelRatio = 1;
      addTearDown(tester.view.reset);

      await tester.pumpWidget(
        MaterialApp(
          home: Scaffold(
            body: Align(
              alignment: Alignment.bottomCenter,
              child: Padding(
                padding: const EdgeInsets.only(bottom: 8),
                child: SizedBox(
                  width: 320,
                  child: SearchableDropdownField<String>(
                    items: const ['Alpha', 'Bravo', 'Charlie'],
                    value: null,
                    label: 'Product',
                    labelBuilder: (value) => value,
                    onChanged: (_) {},
                  ),
                ),
              ),
            ),
          ),
        ),
      );
      await tester.tap(find.byType(TextFormField));
      await tester.pumpAndSettle();

      final anchorTop = tester.getTopLeft(find.byType(TextFormField)).dy;
      final popupTop = tester.getTopLeft(find.text('Alpha')).dy;
      expect(popupTop, lessThan(anchorTop));
    });

    testWidgets(
      'sales and purchase non-GST grids hide tax columns and toggle batch columns',
      (tester) async {
        for (final isPurchase in [false, true]) {
          await tester.pumpWidget(_invoiceWorkspace(isPurchase: isPurchase));
          await tester.pumpAndSettle();

          expect(find.text('GST %'), findsNothing);
          expect(find.text('Cess %'), findsNothing);
          expect(find.text('Batch No'), findsNothing);
          expect(find.text('Expiry'), findsNothing);
          expect(find.textContaining('Sub Total:'), findsOneWidget);
          expect(find.textContaining('Grand Total:'), findsOneWidget);

          await tester.tap(find.text('Batch/Exp'));
          await tester.pumpAndSettle();
          expect(find.text('Batch No'), findsOneWidget);
          expect(find.text('Expiry'), findsOneWidget);

          // Leave the shared ProviderScope at the default before the next form.
          await tester.tap(find.text('Batch/Exp'));
          await tester.pumpAndSettle();
          expect(find.text('Batch No'), findsNothing);
          expect(find.text('Expiry'), findsNothing);
        }
      },
    );

    testWidgets(
      'compact invoice line keeps BOX and short-stock warning inline',
      (tester) async {
        await tester.pumpWidget(
          ProviderScope(
            overrides: [
              authNotifierProvider.overrideWith(_NoCompanyAuthNotifier.new),
              isGstCompanyProvider.overrideWithValue(false),
              billingPreferencesProvider.overrideWith(
                _TestBillingPreferencesNotifier.new,
              ),
              partiesListProvider.overrideWith((ref) async => <PartyDto>[]),
              productsListProvider.overrideWith(
                (ref) async => const [_lowStockProduct],
              ),
              warehousesListProvider.overrideWith((ref) async => const []),
              hasZeroActiveWarehousesProvider.overrideWith((ref) => false),
            ],
            child: const MaterialApp(
              home: Scaffold(
                body: InvoiceFormWorkspace(
                  isPurchase: false,
                  wrapInDialog: false,
                ),
              ),
            ),
          ),
        );
        await tester.pumpAndSettle();
        await tester.tap(find.byType(SearchableDropdownField<ProductDto>));
        await tester.pumpAndSettle();
        await tester.tap(
          find.textContaining('Milk 1L', findRichText: true).first,
        );
        await tester.pumpAndSettle();

        expect(find.text('BOX'), findsOneWidget);
        expect(find.text('Stock: 0.50 (Short)'), findsOneWidget);
        expect(tester.takeException(), isNull);
      },
    );

    test('Non-GST A5 print produces a clean BILL OF SUPPLY PDF', () async {
      const template = BillPrintTemplateDto(
        defaultPaperSize: 'A5',
        showGstColumns: false,
        showGstin: false,
        showHsn: false,
        showCess: false,
        showBatchNo: false,
        showExpiry: false,
      );
      final invoice = _sampleNonGstInvoice();
      expect(buildInvoiceTitle(invoice, template: template), 'BILL OF SUPPLY');

      final Uint8List bytes = await buildInvoicePdf(
        invoice: invoice,
        companyName: 'Test Company',
        companyGstin: 'SHOULD NOT PRINT',
        template: template,
      );
      expect(bytes.length, greaterThan(600));
      expect(String.fromCharCodes(bytes.take(5)), '%PDF-');
    });
  });
}
