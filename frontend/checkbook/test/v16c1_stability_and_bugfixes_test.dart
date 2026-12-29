import 'package:checkbook/core/utils/inr_format.dart';
import 'package:checkbook/core/widgets/audit_tick_widgets.dart';
import 'package:checkbook/features/sales/domain/invoice_models.dart';
import 'package:checkbook/features/sales/presentation/sales_screen.dart';
import 'package:checkbook/features/vouchers/domain/voucher_models.dart';
import 'package:flutter_test/flutter_test.dart';
import 'package:material_ui/material_ui.dart';

InvoiceDto _makeInvoice({
  required int id,
  required int partyId,
  required DateTime date,
  bool isCancelled = false,
  String invoiceType = 'Sales',
  List<InvoiceItemDto> items = const [],
}) {
  return InvoiceDto(
    id: id,
    financialYearId: 1,
    partyId: partyId,
    partyName: 'Patel Traders',
    invoiceType: invoiceType,
    invoiceNo: 'SAL/26-27/00$id',
    invoiceDate: date,
    grossAmount: 1000,
    discountAmount: 0,
    taxAmount: 180,
    netAmount: 1180,
    remarks: '',
    isCancelled: isCancelled,
    createdBy: 'admin',
    items: items,
  );
}

void main() {
  testWidgets(
      'showUnlockAuditDialog validates, submits, and disposes cleanly without controller leak errors',
      (tester) async {
    String? result;
    await tester.pumpWidget(
      MaterialApp(
        home: Scaffold(
          body: Builder(
            builder: (ctx) => ElevatedButton(
              onPressed: () async {
                result = await showUnlockAuditDialog(
                  ctx,
                  documentLabel: 'SAL/26-27/0042',
                );
              },
              child: const Text('Open'),
            ),
          ),
        ),
      ),
    );

    await tester.tap(find.text('Open'));
    await tester.pumpAndSettle();

    // Too short -> validation error, dialog remains open
    await tester.enterText(find.byType(TextFormField), 'abc');
    await tester.tap(find.text('Confirm Unlock'));
    await tester.pump();
    expect(find.text('Reason must be at least 5 characters.'), findsOneWidget);

    // Valid reason -> closes cleanly and disposes controller without error
    await tester.enterText(find.byType(TextFormField), '  Correcting GSTIN  ');
    await tester.tap(find.text('Confirm Unlock'));
    await tester.pumpAndSettle();

    expect(result, 'Correcting GSTIN');
    expect(tester.takeException(), isNull);
  });

  testWidgets(
      'showRenumberDocumentDialog validates, submits, and disposes cleanly without controller leak errors',
      (tester) async {
    ({String newNumber, String reason})? result;
    await tester.pumpWidget(
      MaterialApp(
        home: Scaffold(
          body: Builder(
            builder: (ctx) => ElevatedButton(
              onPressed: () async {
                result = await showRenumberDocumentDialog(
                  ctx,
                  currentNumber: 'SAL/26-27/0042',
                  label: 'Invoice',
                );
              },
              child: const Text('Open'),
            ),
          ),
        ),
      ),
    );

    await tester.tap(find.text('Open'));
    await tester.pumpAndSettle();

    final fields = find.byType(TextFormField);
    expect(fields, findsNWidgets(2));

    // Invalid character -> validation error
    await tester.enterText(fields.at(0), 'BAD NUMBER!');
    await tester.tap(find.text('Save Number'));
    await tester.pump();
    expect(
      find.text('Only letters, digits, /, -, _ allowed (max 50).'),
      findsOneWidget,
    );

    // Valid number + reason -> closes cleanly
    await tester.enterText(fields.at(0), 'SAL/26-27/0099');
    await tester.enterText(fields.at(1), 'Gap fill');
    await tester.tap(find.text('Save Number'));
    await tester.pumpAndSettle();

    expect(result?.newNumber, 'SAL/26-27/0099');
    expect(result?.reason, 'Gap fill');
    expect(tester.takeException(), isNull);
  });

  testWidgets(
      'showInvoiceReadOnlyDialog and showVoucherReadOnlyDialog wrap DataTables in horizontal scroll without RenderFlex overflow',
      (tester) async {
    tester.view.physicalSize = const Size(400, 800);
    tester.view.devicePixelRatio = 1.0;
    addTearDown(tester.view.resetPhysicalSize);
    addTearDown(tester.view.resetDevicePixelRatio);

    final longName =
        'Ultra Premium Cold-Pressed Groundnut Cooking Oil Tin 15 Litre Commercial Catering Pack';
    final inv = _makeInvoice(
      id: 1,
      partyId: 7,
      date: DateTime.utc(2026, 6, 15),
      items: [
        InvoiceItemDto(
          id: 1,
          productId: 10,
          productName: longName,
          quantity: 5,
          rate: 25000,
          discount: 0,
          gstPercent: 5,
          taxableAmount: 125000,
          amount: 131250,
        ),
      ],
    );

    await tester.pumpWidget(
      MaterialApp(
        home: Scaffold(
          body: Builder(
            builder: (ctx) => Column(
              children: [
                ElevatedButton(
                  onPressed: () => showInvoiceReadOnlyDialog(ctx, invoice: inv),
                  child: const Text('Open Inv'),
                ),
                ElevatedButton(
                  onPressed: () => showVoucherReadOnlyDialog(
                    ctx,
                    voucher: VoucherResponseDto(
                      id: 9,
                      financialYearId: 1,
                      voucherDate: DateTime.utc(2026, 6, 15),
                      voucherType: 'Receipt',
                      voucherNo: 'RCP/26-27/0009',
                      narration: 'Payment received',
                      status: 'Posted',
                      isReconciled: false,
                      lines: const [
                        VoucherLineDto(
                          accountId: 101,
                          debit: 125000,
                          credit: 0,
                          remarks: 'NEFT UTR 12345678901234567890',
                        ),
                      ],
                    ),
                    accountNamesById: {101: longName},
                  ),
                  child: const Text('Open Vch'),
                ),
              ],
            ),
          ),
        ),
      ),
    );

    await tester.tap(find.text('Open Inv'));
    await tester.pumpAndSettle();
    expect(find.byType(DataTable), findsOneWidget);
    expect(find.text(longName), findsOneWidget);
    expect(tester.takeException(), isNull);

    await tester.tap(find.text('Close'));
    await tester.pumpAndSettle();

    await tester.tap(find.text('Open Vch'));
    await tester.pumpAndSettle();
    expect(find.byType(DataTable), findsOneWidget);
    expect(find.text(longName), findsOneWidget);
    expect(tester.takeException(), isNull);
  });

  test('formatInr formats POS totals with Indian 2-2-3 grouping', () {
    expect(formatInr(125000.0), '₹1,25,000.00');
    expect(formatInr(1234567.5), '₹12,34,567.50');
    expect(formatInr(-100000), '-₹1,00,000.00');
    expect(formatInr(0), '₹0.00');
  });

  testWidgets(
      'showCreditBalanceVerificationWarningDialog warns user on balance fetch failure instead of silent bypass',
      (tester) async {
    bool? proceed;
    await tester.pumpWidget(
      MaterialApp(
        home: Scaffold(
          body: Builder(
            builder: (ctx) => ElevatedButton(
              onPressed: () async {
                proceed = await showCreditBalanceVerificationWarningDialog(
                  ctx,
                  partyName: 'Patel Traders',
                  creditLimit: 100000,
                  billAmount: 25000,
                );
              },
              child: const Text('Check'),
            ),
          ),
        ),
      ),
    );

    await tester.tap(find.text('Check'));
    await tester.pumpAndSettle();

    expect(find.text('Credit Balance Unverified'), findsOneWidget);
    expect(
      find.textContaining("Could not verify Patel Traders's live closing balance"),
      findsOneWidget,
    );
    expect(find.textContaining('₹1,00,000.00'), findsOneWidget);
    expect(find.textContaining('₹25,000.00'), findsOneWidget);

    await tester.tap(find.text('Cancel'));
    await tester.pumpAndSettle();
    expect(proceed, isFalse);

    await tester.tap(find.text('Check'));
    await tester.pumpAndSettle();
    await tester.tap(find.text('Proceed Anyway'));
    await tester.pumpAndSettle();
    expect(proceed, isTrue);
  });

  test(
      'isLatestNonCancelledPartyInvoice identifies older historical invoices vs latest',
      () {
    final older = _makeInvoice(
      id: 10,
      partyId: 7,
      date: DateTime.utc(2026, 6, 1),
    );
    final latest = _makeInvoice(
      id: 15,
      partyId: 7,
      date: DateTime.utc(2026, 6, 10),
    );
    final newerCancelled = _makeInvoice(
      id: 20,
      partyId: 7,
      date: DateTime.utc(2026, 6, 15),
      isCancelled: true,
    );
    final otherPartyNewer = _makeInvoice(
      id: 25,
      partyId: 99,
      date: DateTime.utc(2026, 6, 20),
    );

    final loaded = [older, latest, newerCancelled, otherPartyNewer];

    expect(isLatestNonCancelledPartyInvoice(older, loaded), isFalse);
    expect(isLatestNonCancelledPartyInvoice(latest, loaded), isTrue);
    expect(isLatestNonCancelledPartyInvoice(latest, const []), isTrue);
  });
}
