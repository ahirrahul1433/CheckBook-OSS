import 'package:checkbook/app/theme/theme.dart';
import 'package:checkbook/core/constants/app_version.dart';
import 'package:checkbook/core/storage/print_preferences_storage.dart';
import 'package:checkbook/core/widgets/virtualized_data_table.dart';
import 'package:checkbook/features/parties/domain/party_models.dart';
import 'package:checkbook/features/printing/presentation/invoice_print_preview_dialog.dart';
import 'package:checkbook/features/printing/services/invoice_pdf_service.dart';
import 'package:checkbook/features/sales/data/invoice_repository.dart';
import 'package:checkbook/features/sales/domain/invoice_models.dart';
import 'package:checkbook/features/settings/data/settings_repository.dart';
import 'package:dio/dio.dart';
import 'package:flutter_test/flutter_test.dart';
import 'package:material_ui/material_ui.dart';
import 'package:printing/printing.dart';

class _InMemoryPrintPrefsStorage extends PrintPreferencesStorage {
  PrintPreferencesData data = const PrintPreferencesData();

  @override
  Future<PrintPreferencesData> load() async => data;

  @override
  Future<void> save({
    String? lastFormat,
    String? defaultPrinter,
    String? lastOutputMode,
    int? lastCopies,
    String? lastOrientation,
  }) async {
    data = PrintPreferencesData(
      lastFormat: lastFormat ?? data.lastFormat,
      defaultPrinter: defaultPrinter ?? data.defaultPrinter,
      lastOutputMode: lastOutputMode ?? data.lastOutputMode,
      lastCopies: lastCopies ?? data.lastCopies,
      lastOrientation: lastOrientation ?? data.lastOrientation,
    );
  }
}

class _CapturingInvoiceAdapter implements HttpClientAdapter {
  RequestOptions? lastOptions;

  @override
  void close({bool force = false}) {}

  @override
  Future<ResponseBody> fetch(
    RequestOptions options,
    Stream<List<int>>? requestStream,
    Future<void>? cancelFuture,
  ) async {
    lastOptions = options;
    return ResponseBody.fromString(
      '[{"id":10,"invoiceNo":"PUR-010","invoiceDate":"2026-07-01T00:00:00Z","partyId":2,"partyName":"Beta Supplier","invoiceType":"Purchase","grossAmount":500,"discountAmount":0,"taxAmount":90,"netAmount":590,"isCancelled":false,"isAudited":false,"items":[]}]',
      200,
      headers: {
        Headers.contentTypeHeader: [Headers.jsonContentType],
        'x-total-count': ['123'],
        'x-page': ['1'],
        'x-page-size': ['100'],
        'x-has-more': ['true'],
      },
    );
  }
}

void main() {
  TestWidgetsFlutterBinding.ensureInitialized();

  group('v2.1.5 (Build 215) 60 FPS Virtualized Performance & Print Setup Hub', () {
    test('Version constants are 2.1.9 / 219', () {
      expect(kAppVersion, '2.1.9');
      expect(kAppBuildNumber, 219);
    });

    test(
      'InvoiceRepository.getInvoicesPage passes invoiceType and summaryOnly query params',
      () async {
        final dio = Dio(BaseOptions(baseUrl: 'https://test.local/api/'));
        final adapter = _CapturingInvoiceAdapter();
        dio.httpClientAdapter = adapter;

        final repo = InvoiceRepository(dio);
        final res = await repo.getInvoicesPage(
          page: 1,
          pageSize: 100,
          invoiceType: 'Purchase',
          summaryOnly: true,
        );

        expect(adapter.lastOptions?.queryParameters['invoiceType'], 'Purchase');
        expect(adapter.lastOptions?.queryParameters['summaryOnly'], true);
        expect(res.totalCount, 123);
        expect(res.items.single.invoiceNo, 'PUR-010');
        expect(res.items.single.items, isEmpty);
      },
    );

    testWidgets(
      'VirtualizedDataTable renders 1,500 rows lazily via ListView.builder with sorting & selection and zero overflow',
      (tester) async {
        tester.view.physicalSize = const Size(1280, 720);
        tester.view.devicePixelRatio = 1.0;
        addTearDown(tester.view.resetPhysicalSize);

        final rows = List.generate(
          1500,
          (i) => (id: i + 1, name: 'Bill #${i + 1}', amount: (i + 1) * 100.0),
        );
        var sortCol = 0;
        var sortAsc = true;
        final checked = <int>{};
        final builtIndices = <int>{};

        await tester.pumpWidget(
          MaterialApp(
            theme: AppTheme.lightTheme,
            home: Scaffold(
              body: StatefulBuilder(
                builder: (context, setState) {
                  final sorted = [...rows]
                    ..sort((a, b) {
                      final cmp = sortCol == 0
                          ? a.id.compareTo(b.id)
                          : a.amount.compareTo(b.amount);
                      return sortAsc ? cmp : -cmp;
                    });
                  return Column(
                    children: [
                      Expanded(
                        child: VirtualizedDataTable(
                          sortColumnIndex: sortCol,
                          sortAscending: sortAsc,
                          onSort: (c, asc) => setState(() {
                            sortCol = c;
                            sortAsc = asc;
                          }),
                          showCheckboxColumn: true,
                          onSelectAll: (all) => setState(() {
                            if (all == true) {
                              checked.addAll(sorted.map((r) => r.id));
                            } else {
                              checked.clear();
                            }
                          }),
                          isRowChecked: (i) => checked.contains(sorted[i].id),
                          onRowCheckChanged: (i, v) => setState(() {
                            if (v == true) {
                              checked.add(sorted[i].id);
                            } else {
                              checked.remove(sorted[i].id);
                            }
                          }),
                          columns: const [
                            VirtualizedColumn(
                              label: Text('Bill No'),
                              width: 140,
                              sortable: true,
                            ),
                            VirtualizedColumn(
                              label: Text('Label'),
                              minWidth: 220,
                              flex: 2,
                            ),
                            VirtualizedColumn(
                              label: Text('Amount'),
                              width: 140,
                              numeric: true,
                              sortable: true,
                            ),
                          ],
                          itemCount: sorted.length,
                          rowBuilder: (context, i) {
                            builtIndices.add(i);
                            final r = sorted[i];
                            return [
                              Text('INV-${r.id}'),
                              Text(r.name),
                              Text('₹${r.amount.toStringAsFixed(2)}'),
                            ];
                          },
                        ),
                      ),
                    ],
                  );
                },
              ),
            ),
          ),
        );
        await tester.pumpAndSettle();

        expect(find.byType(ListView), findsOneWidget);
        // Virtualization: only visible viewport rows are built, not all 1,500
        expect(builtIndices.length, lessThan(40));
        expect(find.text('INV-1'), findsOneWidget);

        // Select All checks all 1,500 rows cleanly
        await tester.tap(find.byType(Checkbox).first);
        await tester.pumpAndSettle();
        expect(checked.length, 1500);

        // First tap on Amount sorts ascending (INV-1 at top); second tap sorts descending (INV-1500 at top)
        await tester.tap(find.text('Amount'));
        await tester.pumpAndSettle();
        expect(find.text('INV-1'), findsOneWidget);

        await tester.tap(find.text('Amount'));
        await tester.pumpAndSettle();
        expect(find.text('INV-1500'), findsOneWidget);
        expect(tester.takeException(), isNull);
      },
    );

    testWidgets(
      'Compact InvoicePrintPreviewDialog shows Format list, all 5 Output modes, Printer dropdown, Copies, and auto-closes after direct print',
      (tester) async {
        tester.view.physicalSize = const Size(1280, 800);
        tester.view.devicePixelRatio = 1.0;
        addTearDown(tester.view.resetPhysicalSize);

        final invoice = InvoiceDto(
          id: 5339,
          invoiceNo: 'OB/5339',
          invoiceType: 'Sales',
          invoiceDate: DateTime(2026, 7, 15),
          financialYearId: 1,
          partyId: 7,
          partyName: 'Patel Provision Store',
          grossAmount: 1000,
          discountAmount: 0,
          taxAmount: 180,
          netAmount: 1180,
          isCancelled: false,
          remarks: '',
          items: [
            InvoiceItemDto(
              id: 1,
              productId: 1,
              productName: 'Groundnut Oil 15L',
              quantity: 1,
              rate: 1000,
              discount: 0,
              gstPercent: 18,
              amount: 1180,
            ),
          ],
        );

        const party = PartyDto(
          id: 7,
          accountId: 70,
          partyName: 'Patel Provision Store',
          partyType: 'Customer',
          mobileNo: '9876543210',
          email: 'patel@example.com',
          gstin: '24AAAAA0000A1Z5',
          registrationType: 1,
          creditDays: 15,
          openingBalance: 0,
        );

        final storage = _InMemoryPrintPrefsStorage();
        final printedPrinters = <String>[];
        bool? dialogResult;

        await tester.pumpWidget(
          MaterialApp(
            theme: AppTheme.lightTheme,
            home: Builder(
              builder: (context) => Scaffold(
                body: Center(
                  child: ElevatedButton(
                    onPressed: () async {
                      dialogResult = await showInvoicePrintPreviewDialog(
                        context: context,
                        invoice: invoice,
                        companyName: 'Demo Traders',
                        party: party,
                        template: const BillPrintTemplateDto(),
                        preferencesStorage: storage,
                        listPrintersFn: () async => const [
                          Printer(
                            url: 'canon-lbp2900',
                            name: 'Canon LBP2900',
                            isDefault: true,
                          ),
                          Printer(
                            url: 'ms-pdf',
                            name: 'Microsoft Print to PDF',
                          ),
                        ],
                        directPrintFn: ({
                          required printer,
                          required name,
                          required format,
                          required onLayout,
                        }) async {
                          printedPrinters.add(printer.name);
                          return true;
                        },
                      );
                    },
                    child: const Text('Open Hub'),
                  ),
                ),
              ),
            ),
          ),
        );

        await tester.tap(find.text('Open Hub'));
        await tester.pumpAndSettle();

        expect(find.byType(InvoicePrintPreviewDialog), findsOneWidget);

        // Verify compact dimensions (~620x468)
        final dialogBox = tester.getSize(
          find.byKey(const Key('print_hub_dialog_surface')),
        );
        expect(dialogBox.width, lessThanOrEqualTo(640));
        expect(dialogBox.height, lessThanOrEqualTo(480));

        // Verify Format List
        expect(find.text('Half Page (A4 Top)'), findsOneWidget);
        expect(find.text('Full Page (A4)'), findsOneWidget);
        expect(find.text('Thermal 80mm'), findsOneWidget);

        // Verify Printer dropdown & default selection
        expect(find.text('Canon LBP2900 (Default)'), findsOneWidget);

        // Switch format to Half Page (A4 Top)
        await tester.tap(find.text('Half Page (A4 Top)'));
        await tester.pumpAndSettle();

        // Verify all 5 Output To modes in dropdown
        await tester.tap(find.byKey(const Key('print_hub_output_mode_dropdown')));
        await tester.pumpAndSettle();
        expect(find.text('Printer'), findsWidgets);
        expect(find.text('Screen'), findsOneWidget);
        expect(find.text('File'), findsOneWidget);
        expect(find.text('WhatsApp'), findsOneWidget);
        expect(find.text('E-Mail'), findsOneWidget);

        // Check File mode controls
        await tester.tap(find.text('File').last);
        await tester.pumpAndSettle();
        expect(find.byKey(const Key('print_hub_file_name_input')), findsOneWidget);
        expect(find.text('Save File'), findsOneWidget);

        // Check WhatsApp mode controls
        await tester.tap(find.byKey(const Key('print_hub_output_mode_dropdown')));
        await tester.pumpAndSettle();
        await tester.tap(find.text('WhatsApp').last);
        await tester.pumpAndSettle();
        expect(find.text('9876543210'), findsOneWidget);
        expect(find.text('Send on WhatsApp'), findsOneWidget);

        // Check E-Mail mode controls
        await tester.tap(find.byKey(const Key('print_hub_output_mode_dropdown')));
        await tester.pumpAndSettle();
        await tester.tap(find.text('E-Mail').last);
        await tester.pumpAndSettle();
        expect(find.text('patel@example.com'), findsOneWidget);
        expect(find.text('Send E-Mail'), findsOneWidget);

        // Switch back to Printer mode, increment Copies to 2, and direct print
        await tester.tap(find.byKey(const Key('print_hub_output_mode_dropdown')));
        await tester.pumpAndSettle();
        await tester.tap(find.text('Printer').last);
        await tester.pumpAndSettle();

        await tester.tap(find.byKey(const Key('print_hub_copies_inc')));
        await tester.pumpAndSettle();
        expect(find.text('2'), findsOneWidget);

        await tester.tap(find.text('Print (Enter)'));
        await tester.pumpAndSettle();

        // Printed twice directly to Canon LBP2900, saved prefs, and auto-closed with true
        expect(printedPrinters, ['Canon LBP2900', 'Canon LBP2900']);
        expect(storage.data.lastFormat, InvoicePrintFormat.a5.name);
        expect(storage.data.defaultPrinter, 'canon-lbp2900');
        expect(storage.data.lastCopies, 2);
        expect(dialogResult, isTrue);
        expect(find.byType(InvoicePrintPreviewDialog), findsNothing);
        expect(tester.takeException(), isNull);
      },
    );
  });
}
