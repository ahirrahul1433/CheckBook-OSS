import 'package:checkbook/app/theme/theme.dart';
import 'package:checkbook/core/constants/app_version.dart';
import 'package:checkbook/core/storage/ui_preferences_storage.dart';
import 'package:checkbook/core/utils/list_pdf_helper.dart';
import 'package:checkbook/core/utils/tabular_export_helper.dart';
import 'package:checkbook/core/widgets/compact_screen_header.dart';
import 'package:checkbook/features/auth/domain/auth_models.dart';
import 'package:checkbook/features/auth/presentation/auth_notifier.dart';
import 'package:checkbook/features/company/presentation/company_master_controller.dart';
import 'package:checkbook/features/dashboard/domain/dashboard_models.dart';
import 'package:checkbook/features/dashboard/presentation/dashboard_controller.dart';
import 'package:checkbook/features/dashboard/presentation/widgets/health_check_panel.dart';
import 'package:checkbook/features/printing/presentation/invoice_print_preview_dialog.dart';
import 'package:checkbook/features/reports/domain/report_models.dart';
import 'package:checkbook/features/reports/presentation/report_providers.dart';
import 'package:checkbook/features/reports/presentation/reports_screen.dart';
import 'package:checkbook/features/sales/domain/invoice_models.dart';
import 'package:checkbook/features/settings/data/settings_repository.dart';
import 'package:flutter_riverpod/flutter_riverpod.dart';
import 'package:flutter_test/flutter_test.dart';
import 'package:material_ui/material_ui.dart';

class _InMemoryUiPrefsStorage extends UiPreferencesStorage {
  _InMemoryUiPrefsStorage(this._prefs);
  UiPreferences _prefs;

  @override
  Future<UiPreferences> load() async => _prefs;

  @override
  Future<void> saveThemeMode(ThemeMode mode) async {
    _prefs = _prefs.copyWith(themeMode: mode);
  }

  @override
  Future<void> saveCompactDensity(bool value) async {
    _prefs = _prefs.copyWith(isCompactDensity: value);
  }

  @override
  Future<void> saveLanguage(AppLanguage lang) async {
    _prefs = _prefs.copyWith(language: lang);
  }
}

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
        userName: 'Admin',
        fullName: 'Admin',
        role: 'Admin',
      ),
    );
  }
}

class _FakeCompanyMasterController extends CompanyMasterController {
  @override
  CompanyMasterState build() => CompanyMasterState();
}

void main() {
  TestWidgetsFlutterBinding.ensureInitialized();

  group('v2.1.4 (Build 214) Reports Perfection, Export & UX', () {
    test('Version constants are bumped to v2.1.9 build 219', () {
      expect(kAppVersion, '2.1.9');
      expect(kAppBuildNumber, 219);
    });

    test(
      'TabularExportHelper generates valid Excel (.xls) and Word (.doc) markup with Grand Total rows',
      () async {
        final xlsHtml = TabularExportHelper.buildExcelHtml(
          title: 'Sales Summary',
          companyName: 'Demo & Co',
          subtitle: 'Period: 01/04/2026 to 30/04/2026',
          headers: const ['Date', 'Invoices', 'Net Total'],
          numericColumns: const [false, true, true],
          rows: const [
            ['01/04/2026', '5', '₹12,500.00'],
            ['02/04/2026', '3', '₹7,500.00'],
          ],
          footerRow: const ['Grand Total (2 Days)', '8', '₹20,000.00'],
        );

        expect(xlsHtml, contains('urn:schemas-microsoft-com:office:excel'));
        expect(xlsHtml, contains('Demo &amp; Co'));
        expect(xlsHtml, contains('Sales Summary'));
        expect(xlsHtml, contains('<tfoot>'));
        expect(xlsHtml, contains('Grand Total (2 Days)'));
        expect(xlsHtml, contains('₹20,000.00'));

        final xlsBytes = TabularExportHelper.encodeUtf8WithBom(xlsHtml);
        expect(xlsBytes.take(3).toList(), [0xEF, 0xBB, 0xBF]);

        final docHtml = TabularExportHelper.buildWordHtml(
          title: 'Trial Balance',
          companyName: 'Demo Traders',
          subtitle: 'As Of: Current',
          headers: const ['Account', 'Closing Dr', 'Closing Cr'],
          numericColumns: const [false, true, true],
          rows: const [
            ['Cash', '₹10,000.00', '₹0.00'],
            ['Capital', '₹0.00', '₹10,000.00'],
          ],
          footerRow: const ['Grand Total (2)', '₹10,000.00', '₹10,000.00'],
        );

        expect(docHtml, contains('urn:schemas-microsoft-com:office:word'));
        expect(docHtml, contains('Demo Traders'));
        expect(docHtml, contains('Trial Balance'));
        expect(docHtml, contains('<tfoot>'));
        expect(docHtml, contains('Grand Total (2)'));

        final pdfBytes = await buildSummaryTablePdf(
          title: 'Sales Summary',
          companyName: 'Demo Traders',
          subtitle: 'Period: 01/04/2026 to 30/04/2026',
          headers: const ['Date', 'Invoices', 'Net Total'],
          numericColumns: const [false, true, true],
          rows: const [
            ['01/04/2026', '5', '₹12,500.00'],
          ],
          footerRow: const ['Grand Total', '5', '₹12,500.00'],
        );
        expect(pdfBytes, isNotEmpty);
        expect(String.fromCharCodes(pdfBytes.take(4)), '%PDF');
        expect(sanitizePdfText('₹12,500.00'), 'Rs. 12,500.00');
      },
    );

    testWidgets(
      'InvoicePrintPreviewDialog auto-closes after print completes',
      (tester) async {
        tester.view.physicalSize = const Size(1280, 900);
        tester.view.devicePixelRatio = 1.0;
        addTearDown(tester.view.resetPhysicalSize);

        final invoice = InvoiceDto(
          id: 1,
          invoiceNo: 'INV-214',
          invoiceType: 'Sales',
          invoiceDate: DateTime(2026, 4, 15),
          financialYearId: 1,
          partyId: 1,
          partyName: 'Test Party',
          grossAmount: 500,
          discountAmount: 0,
          taxAmount: 90,
          netAmount: 590,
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
              gstPercent: 18,
              amount: 590,
            ),
          ],
        );

        bool? dialogResult;
        var shouldPrint = false;

        await tester.pumpWidget(
          MaterialApp(
            theme: AppTheme.lightTheme,
            home: Builder(
              builder: (context) => Scaffold(
                body: Center(
                  child: ElevatedButton(
                    onPressed: () async {
                      dialogResult = await showDialog<bool>(
                        context: context,
                        builder: (_) => InvoicePrintPreviewDialog(
                          invoice: invoice,
                          companyName: 'Demo Traders',
                          template: const BillPrintTemplateDto(),
                          onPrintLayout: ({
                            required name,
                            required format,
                            required onLayout,
                          }) async => shouldPrint,
                        ),
                      );
                    },
                    child: const Text('Open Preview'),
                  ),
                ),
              ),
            ),
          ),
        );

        await tester.tap(find.text('Open Preview'));
        await tester.pump();
        await tester.pump(const Duration(milliseconds: 100));

        expect(find.byType(InvoicePrintPreviewDialog), findsOneWidget);

        // Cancelled print should keep preview open
        shouldPrint = false;
        await tester.tap(find.text('Print (Enter)'));
        await tester.pump();
        await tester.pump(const Duration(milliseconds: 50));
        expect(find.byType(InvoicePrintPreviewDialog), findsOneWidget);

        // Completed print should auto-close preview with `true`
        shouldPrint = true;
        await tester.tap(find.text('Print (Enter)'));
        await tester.pump();
        await tester.pump(const Duration(milliseconds: 300));
        expect(find.byType(InvoicePrintPreviewDialog), findsNothing);
        expect(dialogResult, isTrue);
      },
    );

    testWidgets(
      'ReportsScreen renders Grand Totals, ReportExportMenu, and CompactScreenHeader',
      (tester) async {
        tester.view.physicalSize = const Size(1280, 900);
        tester.view.devicePixelRatio = 1.0;
        addTearDown(tester.view.resetPhysicalSize);

        final fakeStorage = _InMemoryUiPrefsStorage(
          const UiPreferences(isCompactDensity: true),
        );

        await tester.pumpWidget(
          ProviderScope(
            overrides: [
              uiPreferencesStorageProvider.overrideWithValue(fakeStorage),
              authNotifierProvider.overrideWith(() => _FakeAuthNotifier()),
              companyMasterControllerProvider.overrideWith(
                () => _FakeCompanyMasterController(),
              ),
              salesSummaryProvider.overrideWith(
                (ref, range) async => [
                  PeriodSummaryDto(
                    date: DateTime(2026, 4, 10),
                    invoiceCount: 4,
                    totalGrossAmount: 10000,
                    totalDiscount: 500,
                    totalTaxAmount: 1710,
                    totalNetAmount: 11210,
                  ),
                  PeriodSummaryDto(
                    date: DateTime(2026, 4, 11),
                    invoiceCount: 6,
                    totalGrossAmount: 15000,
                    totalDiscount: 0,
                    totalTaxAmount: 2700,
                    totalNetAmount: 17700,
                  ),
                ],
              ),
            ],
            child: MaterialApp(
              theme: AppTheme.lightTheme,
              home: const Scaffold(body: ReportsScreen(initialTab: 0)),
            ),
          ),
        );
        await tester.pumpAndSettle();

        expect(find.byType(CompactScreenHeader), findsOneWidget);
        expect(find.byType(ReportExportMenu), findsOneWidget);
        expect(find.byType(ReportGrandTotalBar), findsOneWidget);
        expect(find.text('Grand Total (2 Days)'), findsOneWidget);
        expect(find.text('Print / Export'), findsOneWidget);
        expect(tester.takeException(), isNull);
      },
    );

    testWidgets(
      'Month-End Health Check dialog scrolls cleanly with 35 Negative Stock items',
      (tester) async {
        tester.view.physicalSize = const Size(1280, 800);
        tester.view.devicePixelRatio = 1.0;
        addTearDown(tester.view.resetPhysicalSize);

        final items = List.generate(
          35,
          (i) => HealthCheckItemDto(
            entityId: i + 1,
            label: 'Negative Stock Item #${i + 1}',
            detail: 'Qty: -${i + 1}.00 PCS',
            routeKey: 'inventory',
          ),
        );

        final report = AccountingHealthReportDto(
          companyId: 1,
          asOfDate: DateTime(2026, 4, 30),
          healthScore: 68,
          totalIssues: 35,
          checks: [
            HealthCheckCardDto(
              key: 'neg_stock',
              title: 'Negative Stock Items',
              severity: 'Warning',
              issueCount: 35,
              summary: '35 products have negative stock balances.',
              items: items,
            ),
          ],
        );

        await tester.pumpWidget(
          ProviderScope(
            overrides: [
              accountingHealthCheckProvider.overrideWith((ref) async => report),
            ],
            child: MaterialApp(
              theme: AppTheme.lightTheme,
              home: Builder(
                builder: (context) => Scaffold(
                  body: Center(
                    child: ElevatedButton(
                      onPressed: () => showMonthEndHealthCheckDialog(context),
                      child: const Text('Open Health Check'),
                    ),
                  ),
                ),
              ),
            ),
          ),
        );

        await tester.tap(find.text('Open Health Check'));
        await tester.pumpAndSettle();

        expect(find.text('Negative Stock Items'), findsOneWidget);

        // Expand the 35-item check
        await tester.tap(find.text('Negative Stock Items'));
        await tester.pumpAndSettle();

        expect(find.text('Negative Stock Item #1'), findsOneWidget);

        // Scroll down to reach the 35th item without clipping/overflow
        final scrollable = find.descendant(
          of: find.byType(MonthEndHealthCheckCard),
          matching: find.byType(Scrollable),
        );
        expect(scrollable, findsOneWidget);

        await tester.scrollUntilVisible(
          find.text('Negative Stock Item #35'),
          300,
          scrollable: scrollable,
        );
        await tester.pumpAndSettle();

        expect(find.text('Negative Stock Item #35'), findsOneWidget);
        expect(tester.takeException(), isNull);
      },
    );
  });
}
