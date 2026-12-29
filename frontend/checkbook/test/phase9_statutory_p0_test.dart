import 'package:checkbook/features/import/domain/import_models.dart';
import 'package:checkbook/features/import/presentation/xml_migration_dialog.dart';
import 'package:checkbook/features/parties/domain/party_models.dart';
import 'package:checkbook/features/printing/services/invoice_pdf_service.dart';
import 'package:checkbook/features/reports/domain/report_models.dart';
import 'package:checkbook/features/reports/presentation/reports_screen.dart';
import 'package:checkbook/features/sales/domain/invoice_models.dart';
import 'package:checkbook/features/settings/data/settings_repository.dart';
import 'package:checkbook/features/settings/presentation/settings_screen.dart';
import 'package:flutter_riverpod/flutter_riverpod.dart';
import 'package:flutter_test/flutter_test.dart';
import 'package:material_ui/material_ui.dart';

void main() {
  group('Phase 9 Statutory P0 & Migration', () {
    test('buildInvoicePdf generates bytes cleanly for IRN, RCM, Export LUT & Cess',
        () async {
      final inv = InvoiceDto(
        id: 101,
        companyId: 1,
        financialYearId: 1,
        partyId: 5,
        partyName: 'Bharat Distributors Pvt Ltd',
        invoiceType: 'Sales',
        invoiceNo: 'INV-2026-0099',
        invoiceDate: DateTime.utc(2026, 7, 1),
        dueDate: DateTime.utc(2026, 7, 15),
        grossAmount: 5000,
        discountAmount: 0,
        taxAmount: 1500,
        cessAmount: 600,
        netAmount: 6500,
        isReverseCharge: true,
        isExportLut: false,
        irn:
            '9f86d081884c7d659a2feaa0c55ad015a3bf4f1b2b0b822cd15d6c15b0f00a08',
        ackNo: '112600001234567',
        ackDate: DateTime.utc(2026, 7, 1),
        signedQrCode: 'eyJ0eXAiOiJKV1QifQ.eyJpc3MiOiJOSUMifQ.sig123',
        eInvoiceStatus: 'Generated',
        remarks: 'Approved',
        isCancelled: false,
        items: const [
          InvoiceItemDto(
            id: 1,
            productId: 10,
            productName: 'Aerated Beverage Pack',
            quantity: 5,
            rate: 1000,
            discount: 0,
            gstPercent: 18,
            cessPercent: 12,
            cessAmount: 600,
            taxableAmount: 5000,
            amount: 6500,
          ),
        ],
      );

      final pdfA4 = await buildInvoicePdf(
        invoice: inv,
        companyName: 'Demo Traders',
        companyGstin: '24AAAAA0000A1Z5',
        party: const PartyDto(
          id: 5,
          accountId: 50,
          partyName: 'Bharat Distributors Pvt Ltd',
          partyType: 'Customer',
          mobileNo: '9876543210',
          gstin: '24AABCU9603R1ZM',
          registrationType: 1,
          creditDays: 15,
          openingBalance: 0,
          city: 'Ahmedabad',
        ),
        format: InvoicePrintFormat.a4,
      );
      expect(pdfA4.length, greaterThan(1500));

      final lutInv = InvoiceDto(
        id: 102,
        companyId: 1,
        financialYearId: 1,
        partyId: 6,
        partyName: 'Gulf Export Trading',
        invoiceType: 'Sales',
        invoiceNo: 'EXP-2026-0001',
        invoiceDate: DateTime.utc(2026, 7, 2),
        grossAmount: 4000,
        discountAmount: 0,
        taxAmount: 0,
        cessAmount: 0,
        netAmount: 4000,
        isExportLut: true,
        lutNumber: 'AD240426000999X',
        remarks: '',
        isCancelled: false,
        items: const [],
      );
      final pdfLut = await buildInvoicePdf(
        invoice: lutInv,
        companyName: 'Demo Traders',
        format: InvoicePrintFormat.a5,
      );
      expect(pdfLut.length, greaterThan(1000));
    });

    test('Line breakdown handles Cess %, Export LUT (0% tax), and Purchase RCM',
        () {
      final cessLine = computeInvoiceLineBreakdown(
        qty: 10,
        rate: 100,
        gstPercent: 18,
        cessPercent: 12,
        isTaxInclusive: false,
      );
      expect(cessLine.taxableAmount, 1000);
      expect(cessLine.cessAmount, 120);
      expect(cessLine.taxAmount, 300);
      expect(cessLine.lineTotal, 1300);

      final lutLine = computeInvoiceLineBreakdown(
        qty: 10,
        rate: 100,
        gstPercent: 18,
        cessPercent: 12,
        isTaxInclusive: false,
        isExportLut: true,
      );
      expect(lutLine.taxAmount, 0);
      expect(lutLine.cessAmount, 0);
      expect(lutLine.lineTotal, 1000);

      final rcmLine = computeInvoiceLineBreakdown(
        qty: 10,
        rate: 500,
        gstPercent: 18,
        isTaxInclusive: false,
        isReverseCharge: true,
      );
      expect(rcmLine.taxableAmount, 5000);
      expect(rcmLine.taxAmount, 900);
      expect(rcmLine.lineTotal, 5000); // Supplier paid Taxable only
    });

    testWidgets(
        'Schedule III Balance Sheet, MCA Edit Log Diffs & XML Migration Dialog render',
        (tester) async {
      await tester.binding.setSurfaceSize(const Size(1280, 800));
      addTearDown(() => tester.binding.setSurfaceSize(null));

      final scheduleIIIReport = ScheduleIIIBalanceSheetDto(
        companyId: 1,
        financialYearId: 1,
        financialYearName: '2026-27',
        asOfDate: DateTime.utc(2027, 3, 31),
        totalEquityAndLiabilities: 150000,
        totalAssets: 150000,
        equityAndLiabilities: const [
          ScheduleIIISectionGroupDto(
            heading: "1. Shareholders' Funds",
            subTotal: 150000,
            items: [
              ScheduleIIILineItemDto(
                lineName: 'Share Capital',
                noteNo: '1',
                amount: 100000,
                accounts: [
                  StatementLineDto(
                    accountId: 1,
                    accountCode: 'EQT001',
                    accountName: 'Equity Capital',
                    accountGroup: 'Capital Account',
                    amount: 100000,
                  ),
                ],
              ),
              ScheduleIIILineItemDto(
                lineName: 'Reserves & Surplus',
                noteNo: '2',
                amount: 50000,
              ),
            ],
          ),
        ],
        assets: const [
          ScheduleIIISectionGroupDto(
            heading: '2. Current Assets',
            subTotal: 150000,
            items: [
              ScheduleIIILineItemDto(
                lineName: 'Cash & Cash Equivalents',
                noteNo: '10',
                amount: 150000,
              ),
            ],
          ),
        ],
      );

      final editLogs = [
        AuditEditLogDto(
          id: 1,
          timestamp: DateTime.utc(2026, 7, 1, 10, 0),
          username: 'admin',
          action: 'Update Product',
          entityType: 'Product',
          entityId: 12,
          fieldDiffs: const [
            EditLogFieldDiffDto(
              fieldName: 'SalePrice',
              oldValue: '100.00',
              newValue: '125.00',
            ),
          ],
        ),
      ];

      await tester.pumpWidget(
        ProviderScope(
          child: MaterialApp(
            home: Scaffold(
              body: SingleChildScrollView(
                child: Column(
                  children: [
                    ScheduleIIIBalanceSheetView(
                      report: scheduleIIIReport,
                      onTapAccount: (_) {},
                    ),
                    const SizedBox(height: 16),
                    McaEditLogDiffList(logs: editLogs),
                  ],
                ),
              ),
            ),
          ),
        ),
      );
      await tester.pumpAndSettle();

      expect(find.text('I. EQUITY AND LIABILITIES'), findsOneWidget);
      expect(find.text('II. ASSETS'), findsOneWidget);
      expect(find.text('Note 1  •  Share Capital'), findsOneWidget);
      expect(find.text('SalePrice: 100.00 → 125.00'), findsOneWidget);

      // Verify XML Migration DTO parsing & Dialog render
      final preview = XmlMigrationPreviewDto.fromJson({
        'fileName': 'Master.xml',
        'groupCount': 2,
        'partyCount': 5,
        'accountCount': 3,
        'productCount': 8,
        'duplicateParties': 1,
      });
      expect(preview.partyCount, 5);
      expect(preview.duplicateParties, 1);

      await tester.pumpWidget(
        const ProviderScope(
          child: MaterialApp(
            home: Scaffold(
              body: XmlMigrationDialog(),
            ),
          ),
        ),
      );
      await tester.pumpAndSettle();
      expect(
          find.text('XML Data Migration (Master.xml)'), findsOneWidget);
      expect(find.text('Pick Accounting XML'), findsOneWidget);
    });
  });
}
