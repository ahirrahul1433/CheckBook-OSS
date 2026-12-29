import 'package:checkbook/app/theme/theme.dart';
import 'package:checkbook/features/ai/presentation/ai_inbox_screen.dart';
import 'package:checkbook/features/ai/presentation/ai_providers.dart';
import 'package:checkbook/features/parties/domain/party_models.dart';
import 'package:checkbook/features/printing/services/indian_number_words.dart';
import 'package:checkbook/features/printing/services/invoice_pdf_service.dart';
import 'package:checkbook/features/printing/services/ledger_pdf_service.dart';
import 'package:checkbook/features/reports/domain/report_models.dart';
import 'package:checkbook/features/sales/domain/invoice_models.dart';
import 'package:flutter_riverpod/flutter_riverpod.dart';
import 'package:flutter_test/flutter_test.dart';
import 'package:material_ui/material_ui.dart';

void main() {
  group('Phase C Indian Number Words & PDF Generation', () {
    test('amountToIndianWords converts rupees and paise accurately', () {
      expect(amountToIndianWords(0), 'Rupees Zero Only');
      expect(amountToIndianWords(12500), 'Rupees Twelve Thousand Five Hundred Only');
      expect(amountToIndianWords(125000), 'Rupees One Lakh Twenty Five Thousand Only');
      expect(amountToIndianWords(10500000), 'Rupees One Crore Five Lakh Only');
      expect(
        amountToIndianWords(1234.56),
        'Rupees One Thousand Two Hundred Thirty Four and Paise Fifty Six Only',
      );
    });

    test('buildInvoicePdf generates non-empty A4 and A5 PDFs', () async {
      final inv = InvoiceDto(
        id: 1,
        financialYearId: 1,
        partyId: 10,
        partyName: 'Patel Agro',
        invoiceType: 'Sales',
        invoiceNo: 'INV-101',
        invoiceDate: DateTime(2026, 12, 1),
        dueDate: DateTime(2026, 12, 16),
        grossAmount: 10000,
        discountAmount: 0,
        taxAmount: 1800,
        netAmount: 11800,
        remarks: 'Credit',
        isCancelled: false,
        items: const [
          InvoiceItemDto(
            id: 1,
            productId: 5,
            productName: 'Groundnut Oil 5L',
            quantity: 10,
            rate: 1000,
            discount: 0,
            gstPercent: 18,
            amount: 11800,
            batchNo: 'B-01',
          ),
        ],
      );

      expect(buildInvoiceTitle(inv), 'TAX INVOICE');

      const party = PartyDto(
        id: 10,
        accountId: 20,
        partyName: 'Patel Agro',
        partyType: 'Customer',
        mobileNo: '9876543210',
        gstin: '24AABCP1234F1Z5',
        registrationType: 1,
        creditDays: 15,
        openingBalance: 0,
        city: 'Rajkot',
      );

      final a4Bytes = await buildInvoicePdf(
        invoice: inv,
        companyName: 'Demo Traders',
        companyGstin: '24AAAAA0000A1Z5',
        party: party,
        productHsnById: const {5: '1508'},
        format: InvoicePrintFormat.a4,
      );
      expect(a4Bytes.length, greaterThan(500));

      final a5Bytes = await buildInvoicePdf(
        invoice: inv,
        companyName: 'Demo Traders',
        party: party,
        format: InvoicePrintFormat.a5,
      );
      expect(a5Bytes.length, greaterThan(500));
    });

    test('buildLedgerPdf generates non-empty PDF and WhatsApp URI formats cleanly',
        () async {
      final stmt = AccountLedgerStatementDto(
        accountId: 20,
        accountCode: 'CUST01',
        accountName: 'Patel Agro',
        accountGroup: 'Sundry Debtors',
        city: 'Rajkot',
        openingBalance: 1000,
        openingType: 'DB',
        closingBalance: 600,
        closingType: 'DB',
        transactions: [
          AccountLedgerTransactionDto(
            journalId: 1,
            date: DateTime(2026, 12, 1),
            voucherNo: 'REC-1',
            voucherType: 'Receipt',
            particulars: 'Cash in Hand',
            narration: 'Part payment',
            debit: 0,
            credit: 400,
            runningBalance: 600,
            runningType: 'DB',
          ),
        ],
      );

      final pdfBytes = await buildLedgerPdf(
        statement: stmt,
        companyName: 'Demo Traders',
        fromDate: DateTime(2026, 11, 1),
        toDate: DateTime(2026, 12, 1),
      );
      expect(pdfBytes.length, greaterThan(500));

      final uri = buildWhatsAppLedgerUri(
        mobileNo: '+91 98765-43210',
        companyName: 'Demo Traders',
        partyName: 'Patel Agro',
        closingBalance: 600,
        closingType: 'DB',
      );
      expect(uri, isNotNull);
      expect(uri!.scheme, 'https');
      expect(uri.host, 'wa.me');
      expect(uri.path, '/919876543210');
      expect(uri.queryParameters['text'], contains('600.00 DB'));

      expect(
        buildWhatsAppLedgerUri(
          mobileNo: '12345',
          companyName: 'Demo Traders',
          partyName: 'Patel Agro',
          closingBalance: 600,
          closingType: 'DB',
        ),
        isNull,
      );
    });
  });

  group('Phase C Multimodal AI Upload UI', () {
    testWidgets(
        'AiInboxScreen displays Upload Bill Photo/PDF and Upload Call Audio buttons',
        (tester) async {
      await tester.pumpWidget(
        ProviderScope(
          overrides: [
            aiDraftsProvider(1).overrideWith((ref) async => []),
          ],
          child: MaterialApp(
            theme: AppTheme.lightTheme,
            home: const Scaffold(body: AiInboxScreen()),
          ),
        ),
      );
      await tester.pumpAndSettle();

      expect(find.text('Upload Bill Photo/PDF'), findsOneWidget);
      expect(find.text('Upload Call Audio'), findsOneWidget);
    });
  });
}
