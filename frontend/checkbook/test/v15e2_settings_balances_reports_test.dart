import 'package:checkbook/app/theme/theme.dart';
import 'package:checkbook/core/shortcuts/app_shortcuts.dart';
import 'package:checkbook/features/ai/domain/ai_models.dart';
import 'package:checkbook/features/ai/presentation/ai_providers.dart';
import 'package:checkbook/features/auth/domain/auth_models.dart';
import 'package:checkbook/features/auth/presentation/auth_notifier.dart';
import 'package:checkbook/features/company/data/financial_year_repository.dart';
import 'package:checkbook/features/company/domain/financial_year_models.dart';
import 'package:checkbook/features/dashboard/domain/dashboard_models.dart';
import 'package:checkbook/features/dashboard/presentation/dashboard_controller.dart';
import 'package:checkbook/features/dashboard/presentation/dashboard_shell.dart';
import 'package:checkbook/features/dashboard/presentation/workspace_tabs_controller.dart';
import 'package:checkbook/features/dashboard/presentation/widgets/quick_actions.dart';
import 'package:checkbook/features/inventory/domain/inventory_models.dart';
import 'package:checkbook/features/inventory/presentation/inventory_providers.dart';
import 'package:checkbook/features/parties/domain/party_models.dart';
import 'package:checkbook/features/parties/presentation/party_providers.dart';
import 'package:checkbook/features/parties/presentation/widgets/party_closing_balance_chip.dart';
import 'package:checkbook/features/reports/domain/report_models.dart';
import 'package:checkbook/features/reports/presentation/report_providers.dart';
import 'package:checkbook/features/reports/presentation/reports_screen.dart';
import 'package:checkbook/features/sales/domain/invoice_models.dart';
import 'package:checkbook/features/sales/presentation/invoice_providers.dart';
import 'package:checkbook/features/sales/presentation/sales_screen.dart';
import 'package:checkbook/features/settings/data/backup_repository.dart';
import 'package:checkbook/features/settings/data/billing_preferences_storage.dart';
import 'package:checkbook/features/settings/data/settings_repository.dart';
import 'package:checkbook/features/settings/presentation/settings_screen.dart';
import 'package:dio/dio.dart';
import 'package:flutter/services.dart';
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
        fullName: 'Rahul Admin',
        userName: 'admin',
        role: 'Admin',
      ),
      activeContext: CompanyContextResponse(
        company: AuthorizedCompany(id: 1, companyName: 'Demo Traders'),
        financialYear: {'id': 1, 'yearName': '2026-2027'},
        accessMode: 'ReadWrite',
      ),
    );
  }
}

class _InMemoryBillingPrefsStorage extends BillingPreferencesStorage {
  _InMemoryBillingPrefsStorage(this._prefs);
  BillingPreferences _prefs;

  @override
  Future<BillingPreferences> load() async => _prefs;

  @override
  Future<void> saveDefaultIsGstBill(bool value) async {
    _prefs = _prefs.copyWith(defaultIsGstBill: value);
  }

  @override
  Future<void> saveShowInvoiceGstToggle(bool value) async {
    _prefs = _prefs.copyWith(showInvoiceGstToggle: value);
  }
}

class _FakeBackupRepository extends BackupRepository {
  _FakeBackupRepository() : super(Dio());

  @override
  Future<List<BackupFileDto>> listBackups() async => const [];

  @override
  Future<BackupDownloadResult> createAndDownloadZipBackup() async =>
      BackupDownloadResult(
        bytes: Uint8List(0),
        fileName: 'backup.zip',
      );
}

void main() {
  group('CheckBook v1.5-E2 UX Upgrades', () {
    testWidgets(
        'Settings Billing Preferences switches default GST mode & invoice toggle visibility',
        (tester) async {
      tester.view.physicalSize = const Size(1440, 1100);
      tester.view.devicePixelRatio = 1.0;
      addTearDown(tester.view.reset);

      final storage =
          _InMemoryBillingPrefsStorage(const BillingPreferences());
      final container = ProviderContainer(
        overrides: [
          authNotifierProvider.overrideWith(_FakeAuthNotifier.new),
          backupRepositoryProvider.overrideWithValue(_FakeBackupRepository()),
          billingPreferencesStorageProvider.overrideWithValue(storage),
          auditLogsProvider.overrideWith((ref) async => const []),
        ],
      );
      addTearDown(container.dispose);

      await tester.pumpWidget(
        UncontrolledProviderScope(
          container: container,
          child: MaterialApp(
            theme: AppTheme.lightTheme,
            home: const Scaffold(body: SettingsScreen()),
          ),
        ),
      );
      await tester.pumpAndSettle();

      expect(find.text('Billing Preferences'), findsOneWidget);
      expect(
        find.byKey(const ValueKey('settings_default_gst_mode')),
        findsOneWidget,
      );
      expect(
        find.byKey(const ValueKey('settings_show_invoice_gst_toggle')),
        findsOneWidget,
      );

      // Default Billing Mode -> Non-GST
      await tester.tap(
        find.descendant(
          of: find.byKey(const ValueKey('settings_default_gst_mode')),
          matching: find.text('Non-GST'),
        ),
      );
      await tester.pumpAndSettle();
      expect(container.read(billingPreferencesProvider).defaultIsGstBill, false);
      expect(find.text('Default billing mode set to Non-GST.'), findsOneWidget);

      // Enable Invoice Header toggle
      await tester.tap(
        find.byKey(const ValueKey('settings_show_invoice_gst_toggle')),
      );
      await tester.pumpAndSettle();
      expect(
        container.read(billingPreferencesProvider).showInvoiceGstToggle,
        true,
      );
    });

    testWidgets(
        'Invoice header shows read-only badge when toggle hidden and preserves existing Non-GST edit',
        (tester) async {
      tester.view.physicalSize = const Size(1440, 1000);
      tester.view.devicePixelRatio = 1.0;
      addTearDown(tester.view.reset);

      // Case 1: New bill with default Non-GST and hidden header toggle
      final storageNonGst = _InMemoryBillingPrefsStorage(
        const BillingPreferences(
          defaultIsGstBill: false,
          showInvoiceGstToggle: false,
        ),
      );

      await tester.pumpWidget(
        ProviderScope(
          overrides: [
            billingPreferencesStorageProvider.overrideWithValue(storageNonGst),
            invoicesListProvider.overrideWith((ref) async => []),
            partiesListProvider.overrideWith((ref) async => []),
            productsListProvider.overrideWith((ref) async => []),
            warehousesListProvider.overrideWith((ref) async => []),
          ],
          child: MaterialApp(
            theme: AppTheme.lightTheme,
            home: const Scaffold(
              body: InvoiceFormWorkspace(isPurchase: false),
            ),
          ),
        ),
      );
      await tester.pumpAndSettle();

      expect(
        find.byKey(const ValueKey('invoice_gst_mode_badge')),
        findsOneWidget,
      );
      expect(find.text('Non-GST'), findsOneWidget);
      expect(find.text('GST'), findsNothing);

      // Case 2: Editing saved Non-GST invoice while default is GST + hidden toggle
      final storageDefaultGst = _InMemoryBillingPrefsStorage(
        const BillingPreferences(
          defaultIsGstBill: true,
          showInvoiceGstToggle: false,
        ),
      );
      final existingNonGst = InvoiceDto(
        id: 42,
        financialYearId: 1,
        partyId: 1,
        partyName: 'Cash Buyer',
        invoiceType: 'Sales',
        invoiceNo: 'INV-42',
        invoiceDate: DateTime(2026, 12, 1),
        grossAmount: 1000,
        discountAmount: 0,
        taxAmount: 0,
        netAmount: 1000,
        isCancelled: false,
        remarks: 'Non-GST',
        items: const [],
      );

      await tester.pumpWidget(
        ProviderScope(
          key: const ValueKey('case2_scope'),
          overrides: [
            billingPreferencesStorageProvider
                .overrideWithValue(storageDefaultGst),
            invoicesListProvider.overrideWith((ref) async => [existingNonGst]),
            partiesListProvider.overrideWith((ref) async => []),
            partyBalanceProvider(1).overrideWith(
              (ref) async => const PartyBalanceDto(
                partyId: 1,
                accountId: 1,
                closingBalance: 0,
                balanceType: 'DB',
                city: '',
              ),
            ),
            productsListProvider.overrideWith((ref) async => []),
            warehousesListProvider.overrideWith((ref) async => []),
          ],
          child: MaterialApp(
            theme: AppTheme.lightTheme,
            home: Scaffold(
              body: InvoiceFormWorkspace(
                key: const ValueKey('edit_non_gst'),
                isPurchase: false,
                existingInvoice: existingNonGst,
              ),
            ),
          ),
        ),
      );
      await tester.pumpAndSettle();

      // Saved Non-GST invoice reveals toggle with Non-GST active so operator is never trapped
      expect(find.text('Non-GST'), findsOneWidget);
      expect(find.text('GST'), findsOneWidget);
      expect(
        find.byKey(const ValueKey('invoice_gst_mode_badge')),
        findsNothing,
      );
    });

    testWidgets(
        'PartyClosingBalanceChip renders formatted Dr/Cr balances and resolvePartyIdForAccount maps accounts',
        (tester) async {
      const parties = [
        PartyDto(
          id: 7,
          accountId: 70,
          partyName: 'Shree Ganesh Traders',
          partyType: 'Customer',
          gstin: '',
          registrationType: 0,
          mobileNo: '',
          area: '',
          creditLimit: 0,
          creditDays: 30,
          openingBalance: 0,
          city: 'Rajkot',
        ),
      ];

      expect(resolvePartyIdForAccount(parties, 70), 7);
      expect(resolvePartyIdForAccount(parties, 999), isNull);
      expect(resolvePartyIdForAccount(parties, null), isNull);

      await tester.pumpWidget(
        ProviderScope(
          overrides: [
            partyBalanceProvider(7).overrideWith(
              (ref) async => const PartyBalanceDto(
                partyId: 7,
                accountId: 70,
                closingBalance: 12500.5,
                balanceType: 'DB',
                city: 'Rajkot',
              ),
            ),
          ],
          child: MaterialApp(
            theme: AppTheme.lightTheme,
            home: const Scaffold(
              body: Column(
                children: [
                  PartyClosingBalanceChip(partyId: null),
                  PartyClosingBalanceChip(partyId: 7),
                  PartyClosingBalanceChip(partyId: 7, compact: true),
                ],
              ),
            ),
          ),
        ),
      );
      await tester.pumpAndSettle();

      expect(
        find.byKey(const ValueKey('party_closing_balance_7')),
        findsNWidgets(2),
      );
      expect(find.text('Closing Bal: ₹12500.50 DB'), findsOneWidget);
      expect(find.text('Bal: ₹12500.50 DB'), findsOneWidget);
    });

    testWidgets(
        'Dashboard QuickActions display F2-F8 badges and DashboardShell handles F2-F8 keys',
        (tester) async {
      tester.view.physicalSize = const Size(2400, 1400);
      tester.view.devicePixelRatio = 1.0;
      addTearDown(tester.view.reset);

      // 1. Badges & Shortcut definitions
      await tester.pumpWidget(
        MaterialApp(
          theme: AppTheme.lightTheme,
          home: const Scaffold(body: QuickActions()),
        ),
      );
      for (final fKey in ['F2', 'F3', 'F4', 'F5', 'F6', 'F7', 'F8']) {
        expect(find.text(fKey), findsOneWidget);
      }
      final dashDefs = AppShortcuts.all
          .where((s) => s.category == 'Dashboard Quick Actions')
          .toList();
      expect(dashDefs.length, 7);

      // 2. DashboardShell keyboard navigation F2..F8 when on dashboard
      final shellContainer = ProviderContainer(
        overrides: [
          authNotifierProvider.overrideWith(_FakeAuthNotifier.new),
          aiPendingCountProvider.overrideWith((ref) async => 0),
          aiInsightsProvider.overrideWith(
            (ref) async => AiInsightsResponseDto.fromJson(const {}),
          ),
          aiAnomaliesProvider
              .overrideWith((ref) async => <AiAnomalyAlertDto>[]),
          financialYearsProvider
              .overrideWith((ref) async => <FinancialYearDto>[]),
          dashboardInitProvider.overrideWith(
            (ref) async => DashboardInitDto.fromJson(const {}),
          ),
          dashboardWidgetsProvider.overrideWith(
            (ref) async => DashboardWidgetsDto.fromJson(const {}),
          ),
          dashboardTrendProvider.overrideWith(
            (ref, period) async => <DashboardTrendPointDto>[],
          ),
          accountingHealthCheckProvider.overrideWith(
            (ref) async => AccountingHealthReportDto.fromJson(const {}),
          ),
          invoicesListProvider.overrideWith((ref) async => <InvoiceDto>[]),
          partiesListProvider.overrideWith((ref) async => <PartyDto>[]),
          accountGroupsListProvider
              .overrideWith((ref) async => <AccountGroupDto>[]),
          productsListProvider.overrideWith((ref) async => <ProductDto>[]),
          warehousesListProvider
              .overrideWith((ref) async => <WarehouseDto>[]),
          productCategoriesProvider
              .overrideWith((ref) async => <ProductCategoryDto>[]),
          productGroupsProvider
              .overrideWith((ref) async => <ProductGroupDto>[]),
          expiringStockProvider
              .overrideWith((ref) async => <ExpiringStockDto>[]),
        ],
      );
      addTearDown(shellContainer.dispose);

      await tester.pumpWidget(
        UncontrolledProviderScope(
          container: shellContainer,
          child: MaterialApp(
            theme: AppTheme.lightTheme,
            home: const DashboardShell(),
          ),
        ),
      );
      await tester.pumpAndSettle();

      // F2 on dashboard -> opens Sales module tab
      await tester.sendKeyEvent(LogicalKeyboardKey.f2);
      await tester.pump();
      expect(
        shellContainer.read(workspaceTabsProvider).activeTab.id,
        'mod:sales',
      );
      expect(find.byType(SalesScreen), findsOneWidget);

      // Switch back to Dashboard and press F8 -> opens Inventory module tab
      shellContainer.read(workspaceTabsProvider.notifier).activate('mod:dashboard');
      await tester.pump();
      await tester.sendKeyEvent(LogicalKeyboardKey.f8);
      await tester.pump();
      expect(
        shellContainer.read(workspaceTabsProvider).activeTab.id,
        'mod:inventory',
      );
    });

    testWidgets(
        'ReportsScreen organizes all 15 reports cleanly into 5 primary categories',
        (tester) async {
      tester.view.physicalSize = const Size(1440, 1000);
      tester.view.devicePixelRatio = 1.0;
      addTearDown(tester.view.reset);

      await tester.pumpWidget(
        ProviderScope(
          overrides: [
            authNotifierProvider.overrideWith(_FakeAuthNotifier.new),
            salesSummaryProvider.overrideWith((ref, _) async => []),
            purchaseSummaryProvider.overrideWith((ref, _) async => []),
            customerWiseSalesProvider.overrideWith((ref, _) async => []),
            productWiseSalesProvider.overrideWith((ref, _) async => []),
            salesTaxSummaryProvider.overrideWith((ref, _) async => []),
            stockStatementProvider.overrideWith((ref, _) async => []),
            cdnrReportProvider.overrideWith((ref, _) async => []),
            ledgerListProvider.overrideWith((ref, _) async => []),
            trialBalanceProvider.overrideWith((ref, _) async => []),
            gstr1SummaryProvider.overrideWith(
              (ref, _) async => const Gstr1SummaryDto(
                invoiceCount: 0,
                totalTaxableValue: 0,
                totalCGST: 0,
                totalSGST: 0,
                totalIGST: 0,
              ),
            ),
            gstr3bSummaryProvider.overrideWith(
              (ref, _) async => const Gstr3bSummaryDto(
                outwardTaxableValue: 0,
                outwardCGST: 0,
                outwardSGST: 0,
                outwardIGST: 0,
                eligibleItcCGST: 0,
                eligibleItcSGST: 0,
                eligibleItcIGST: 0,
              ),
            ),
            partiesListProvider.overrideWith((ref) async => []),
            accountGroupsListProvider.overrideWith((ref) async => []),
            productsListProvider.overrideWith((ref) async => []),
            warehousesListProvider.overrideWith((ref) async => []),
          ],
          child: MaterialApp(
            theme: AppTheme.lightTheme,
            home: const Scaffold(body: ReportsScreen()),
          ),
        ),
      );
      await tester.pumpAndSettle();

      // All 5 category pills visible
      expect(
        find.byKey(const ValueKey('report_cat_sales_purchase')),
        findsOneWidget,
      );
      expect(
        find.byKey(const ValueKey('report_cat_account_books')),
        findsOneWidget,
      );
      expect(
        find.byKey(const ValueKey('report_cat_final_accounts')),
        findsOneWidget,
      );
      expect(
        find.byKey(const ValueKey('report_cat_inventory')),
        findsOneWidget,
      );
      expect(
        find.byKey(const ValueKey('report_cat_gst_ai')),
        findsOneWidget,
      );

      // Default Sales & Purchase sub-tabs
      expect(find.byKey(const ValueKey('report_tab_0')), findsOneWidget);
      expect(find.byKey(const ValueKey('report_tab_1')), findsOneWidget);
      expect(find.byKey(const ValueKey('report_tab_14')), findsOneWidget);

      // Account Books
      await tester.tap(find.byKey(const ValueKey('report_cat_account_books')));
      await tester.pump();
      expect(find.byKey(const ValueKey('report_tab_5')), findsOneWidget);
      expect(find.byKey(const ValueKey('report_tab_8')), findsOneWidget);
      expect(find.byKey(const ValueKey('report_tab_12')), findsOneWidget);
      expect(find.byKey(const ValueKey('report_tab_2')), findsOneWidget);

      // Final Accounts
      await tester.tap(find.byKey(const ValueKey('report_cat_final_accounts')));
      await tester.pump();
      expect(find.byKey(const ValueKey('report_tab_4')), findsOneWidget);
      expect(find.byKey(const ValueKey('report_tab_6')), findsOneWidget);
      expect(find.byKey(const ValueKey('report_tab_7')), findsOneWidget);

      // Inventory
      await tester.tap(find.byKey(const ValueKey('report_cat_inventory')));
      await tester.pump();
      expect(find.byKey(const ValueKey('report_tab_9')), findsOneWidget);
      expect(find.byKey(const ValueKey('report_tab_13')), findsOneWidget);

      // GST & AI-CA
      await tester.tap(find.byKey(const ValueKey('report_cat_gst_ai')));
      await tester.pump();
      expect(find.byKey(const ValueKey('report_tab_3')), findsOneWidget);
      expect(find.byKey(const ValueKey('report_tab_10')), findsOneWidget);
      expect(find.byKey(const ValueKey('report_tab_11')), findsOneWidget);
    });
  });
}
