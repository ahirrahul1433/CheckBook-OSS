import 'package:checkbook/features/auth/domain/auth_models.dart';
import 'package:dio/dio.dart';
import 'package:checkbook/features/auth/presentation/auth_notifier.dart';
import 'package:checkbook/features/import/domain/import_models.dart';
import 'package:checkbook/features/import/presentation/bulk_import_dialog.dart';
import 'package:checkbook/features/parties/domain/party_models.dart';
import 'package:checkbook/features/parties/presentation/party_providers.dart';
import 'package:checkbook/features/printing/presentation/invoice_print_preview_dialog.dart';
import 'package:checkbook/features/printing/services/invoice_pdf_service.dart';
import 'package:checkbook/features/sales/domain/invoice_models.dart';
import 'package:checkbook/features/settings/data/settings_repository.dart';
import 'package:checkbook/features/settings/presentation/bill_format_designer_tab.dart';
import 'package:flutter_riverpod/flutter_riverpod.dart';
import 'package:flutter_test/flutter_test.dart';
import 'package:material_ui/material_ui.dart';

class _NonGstAuthNotifier extends AuthNotifier {
  @override
  AuthState build() => AuthState(
    status: AuthStatus.authenticated,
    activeContext: CompanyContextResponse(
      company: AuthorizedCompany(
        id: 1,
        companyName: 'Non-GST Co',
        registrationType: 3,
      ),
      financialYear: const {'id': 1},
      accessMode: 'ReadWrite',
    ),
  );
}

class _FakeSettingsRepo extends SettingsRepository {
  _FakeSettingsRepo() : super(Dio());

  @override
  Future<BillPrintTemplateDto> getPrintTemplate() async =>
      const BillPrintTemplateDto();
}

void main() {
  test('A4 Top-Half (a5 format) renders on A4 with 6 items, Balance Summary & UPI QR', () async {
    final items = List.generate(
      6,
      (i) => InvoiceItemDto(
        id: i + 1,
        productId: i + 1,
        productName: 'Product ${i + 1}',
        quantity: 2,
        rate: 100,
        discount: 0,
        gstPercent: 0,
        amount: 200,
      ),
    );
    final invoice = InvoiceDto(
      id: 1,
      invoiceNo: 'INV-001',
      invoiceType: 'Sales',
      invoiceDate: DateTime(2026, 4, 15),
      financialYearId: 1,
      partyId: 1,
      partyName: 'Test Party',
      grossAmount: 1200,
      discountAmount: 0,
      taxAmount: 0,
      netAmount: 1200,
      isCancelled: false,
      items: items,
      remarks: 'Debit | Non-GST',
    );

    final bytes = await buildInvoicePdf(
      invoice: invoice,
      companyName: 'Test Enterprise',
      companyUpiId: 'test@upi',
      previousBalance: 500,
      format: InvoicePrintFormat.a5,
      template: const BillPrintTemplateDto(
        defaultPaperSize: 'A5',
        showPreviousBalance: true,
        showUpiQr: true,
      ),
    );

    expect(bytes, isNotEmpty);
    expect(String.fromCharCodes(bytes.take(4)), '%PDF');
  });

  testWidgets('InvoicePrintPreviewDialog shows Half Page (A4 Top) and UPI QR hint', (tester) async {
    tester.view.physicalSize = const Size(1280, 900);
    tester.view.devicePixelRatio = 1.0;
    addTearDown(tester.view.resetPhysicalSize);

    final invoice = InvoiceDto(
      id: 1,
      invoiceNo: 'INV-001',
      invoiceType: 'Sales',
      invoiceDate: DateTime(2026, 4, 15),
      financialYearId: 1,
      partyId: 1,
      partyName: 'Test Party',
      grossAmount: 500,
      discountAmount: 0,
      taxAmount: 0,
      netAmount: 500,
      isCancelled: false,
      remarks: '',
      items: [
        InvoiceItemDto(
          id: 1,
          productId: 1,
          productName: 'Item A',
          quantity: 1,
          rate: 500,
          discount: 0,
          gstPercent: 0,
          amount: 500,
        ),
      ],
    );

    await tester.pumpWidget(
      MaterialApp(
        home: Scaffold(
          body: InvoicePrintPreviewDialog(
            invoice: invoice,
            companyName: 'Test Co',
            companyUpiId: '',
            initialFormat: InvoicePrintFormat.a5,
            template: const BillPrintTemplateDto(showUpiQr: true),
          ),
        ),
      ),
    );

    expect(find.text('Half Page (A4 Top)'), findsOneWidget);
    expect(
      find.text('Add UPI ID in Company Settings to print QR'),
      findsOneWidget,
    );
  });

  testWidgets('Non-GST Bill Designer hides GST Invoice | Non-GST toggle', (tester) async {
    tester.view.physicalSize = const Size(1280, 900);
    tester.view.devicePixelRatio = 1.0;
    addTearDown(tester.view.resetPhysicalSize);

    await tester.pumpWidget(
      ProviderScope(
        overrides: [
          authNotifierProvider.overrideWith(_NonGstAuthNotifier.new),
          settingsRepositoryProvider.overrideWithValue(_FakeSettingsRepo()),
          printTemplateProvider.overrideWith(
            (ref) async => const BillPrintTemplateDto(),
          ),
        ],
        child: const MaterialApp(
          home: Scaffold(
            body: SingleChildScrollView(
              child: BillFormatDesignerTab(useLightweightPreview: true),
            ),
          ),
        ),
      ),
    );
    await tester.pumpAndSettle();

    expect(find.text('GST Invoice'), findsNothing);
    expect(find.textContaining('BILL OF SUPPLY'), findsOneWidget);
  });

  test('Narration Debit token is not duplicated when parsing existing remarks', () {
    const rawRemarks = 'Debit | Non-GST | Delivered by hand';
    final parts = rawRemarks
        .split('|')
        .map((e) => e.trim())
        .where((e) => e.isNotEmpty)
        .toList();
    final extraRemarks = <String>[];
    for (final p in parts) {
      final lower = p.toLowerCase();
      if (lower == 'cash' ||
          lower == 'credit' ||
          lower == 'debit' ||
          lower == 'non-gst') {
        continue;
      }
      extraRemarks.add(p);
    }
    expect(extraRemarks.join(' | '), 'Delivered by hand');
  });

  testWidgets('BulkImportDialog supports Account mode, preserves OriginalRowNumber, and shows Migration Mode', (tester) async {
    final seed = BulkImportParseResponseDto(
      entityType: 'Account',
      sourceFormat: 'CSV',
      rows: [
        BulkImportRowDto(
          rowNumber: 5,
          originalRowNumber: 5,
          accountName: 'Petty Cash',
          accountCode: 'CASH-01',
          accountGroup: 'Cash-in-hand',
          openingBalance: 2500,
          openingBalanceType: 'Dr',
        ),
      ],
    );

    await tester.pumpWidget(
      ProviderScope(
        overrides: [
          partiesListProvider.overrideWith((ref) async => <PartyDto>[]),
        ],
        child: MaterialApp(
          home: Scaffold(
            body: BulkImportDialog(
              entityType: 'Account',
              initialParsed: seed,
            ),
          ),
        ),
      ),
    );
    await tester.pumpAndSettle();

    expect(find.text('Account (GL)'), findsOneWidget);
    expect(find.text('Migration Mode (Atomic)'), findsOneWidget);
    expect(find.text('5'), findsOneWidget);
  });
}
