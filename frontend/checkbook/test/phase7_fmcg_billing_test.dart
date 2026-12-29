import 'package:checkbook/app/theme/theme.dart';
import 'package:checkbook/core/widgets/attachments_dialog.dart';
import 'package:checkbook/features/sales/domain/invoice_models.dart';
import 'package:checkbook/features/sales/presentation/sales_screen.dart';
import 'package:dio/dio.dart';
import 'package:flutter_riverpod/flutter_riverpod.dart';
import 'package:flutter_test/flutter_test.dart';
import 'package:material_ui/material_ui.dart';

class _FakeAttachmentRepo extends AttachmentRepository {
  _FakeAttachmentRepo() : super(Dio());

  @override
  Future<List<AttachmentDto>> list({
    required String entityType,
    required int entityId,
  }) async {
    return [
      AttachmentDto(
        id: 1,
        companyId: 1,
        entityType: entityType,
        entityId: entityId,
        fileName: 'original_supplier_bill.pdf',
        contentType: 'application/pdf',
        sizeBytes: 24576,
        uploadedBy: 'admin',
        uploadedAtUtc: DateTime.utc(2026, 12, 3),
      ),
    ];
  }
}

void main() {
  test('Tax-inclusive MRP calculation reverses GST with zero rounding drift',
      () {
    final incl = computeInvoiceLineBreakdown(
      qty: 1,
      rate: 100,
      gstPercent: 18,
      isTaxInclusive: true,
    );
    expect(incl.taxableAmount, 84.75);
    expect(incl.taxAmount, 15.25);
    expect(incl.lineTotal, 100.0);
    expect(incl.taxableAmount + incl.taxAmount, incl.lineTotal);

    final excl = computeInvoiceLineBreakdown(
      qty: 1,
      rate: 100,
      gstPercent: 18,
      isTaxInclusive: false,
    );
    expect(excl.taxableAmount, 100.0);
    expect(excl.taxAmount, 18.0);
    expect(excl.lineTotal, 118.0);
  });

  test('Bill Sundry charges compute GST and serialize cleanly', () {
    const freight = InvoiceChargeDto(
      chargeName: 'Freight & Forwarding',
      chargeType: 'Freight',
      amount: 500,
      gstPercent: 18,
    );
    const packing = InvoiceChargeDto(
      chargeName: 'Packing Charges',
      chargeType: 'Packing',
      amount: 120,
      gstPercent: 0,
    );
    expect(freight.computedTax, 90.0);
    expect(packing.computedTax, 0.0);
    expect(freight.amount + freight.computedTax + packing.amount, 710.0);

    final dto = InvoiceCreateDto(
      financialYearId: 1,
      invoiceType: 'Sales',
      invoiceDate: DateTime(2026, 12, 3),
      partyId: 10,
      isTaxInclusive: true,
      additionalCharges: const [freight, packing],
      items: const [
        InvoiceItemCreateDto(
          productId: 1,
          quantity: 1,
          rate: 118,
          gstPercent: 18,
          amount: 118,
        ),
      ],
    );
    final json = dto.toJson();
    expect(json['isTaxInclusive'], true);
    expect((json['additionalCharges'] as List).length, 2);
  });

  test('Scheme 10 + 1 Free auto-calculates free quantity across bundles', () {
    expect(
      computeSchemeFreeQty(qty: 9, schemeBuyQty: 10, schemeFreeQty: 1),
      0,
    );
    expect(
      computeSchemeFreeQty(qty: 10, schemeBuyQty: 10, schemeFreeQty: 1),
      1,
    );
    expect(
      computeSchemeFreeQty(qty: 25, schemeBuyQty: 10, schemeFreeQty: 1),
      2,
    );
  });

  testWidgets('Low Margin Warning confirmation dialog renders & returns choice',
      (tester) async {
    bool? dialogResult;
    await tester.pumpWidget(
      MaterialApp(
        theme: AppTheme.lightTheme,
        home: Scaffold(
          body: Builder(
            builder: (ctx) => ElevatedButton(
              onPressed: () async {
                dialogResult = await showLowMarginWarningDialog(ctx, const [
                  LowMarginItemInfo(
                    productName: 'Groundnut Oil 1L',
                    sellingRate: 140,
                    costPrice: 165,
                  ),
                ]);
              },
              child: const Text('Open Warning'),
            ),
          ),
        ),
      ),
    );

    await tester.tap(find.text('Open Warning'));
    await tester.pumpAndSettle();

    expect(find.text('Low Margin Warning'), findsOneWidget);
    expect(find.text('Groundnut Oil 1L'), findsOneWidget);
    expect(find.text('Allow & Save Anyway'), findsOneWidget);

    await tester.tap(find.text('Allow & Save Anyway'));
    await tester.pumpAndSettle();
    expect(dialogResult, true);
  });

  testWidgets('AttachmentsDialog renders existing attachments and upload button',
      (tester) async {
    await tester.pumpWidget(
      ProviderScope(
        overrides: [
          attachmentRepositoryProvider
              .overrideWithValue(_FakeAttachmentRepo()),
        ],
        child: MaterialApp(
          theme: AppTheme.lightTheme,
          home: const Scaffold(
            body: AttachmentsDialog(
              entityType: 'Invoice',
              entityId: 42,
              title: 'Attachments — INV-26-27-000042',
            ),
          ),
        ),
      ),
    );
    await tester.pumpAndSettle();

    expect(find.text('Attachments — INV-26-27-000042'), findsOneWidget);
    expect(find.text('Upload File'), findsOneWidget);
    expect(find.text('original_supplier_bill.pdf'), findsOneWidget);
    expect(find.byTooltip('Download'), findsOneWidget);
    expect(find.byTooltip('Delete'), findsOneWidget);
  });
}
