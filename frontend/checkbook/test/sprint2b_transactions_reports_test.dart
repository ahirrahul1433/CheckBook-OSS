import 'package:checkbook/app/theme/theme.dart';
import 'package:checkbook/features/ai/domain/ai_models.dart';
import 'package:checkbook/features/ai/presentation/ai_providers.dart';
import 'package:checkbook/features/ai/presentation/ai_settings_screen.dart';
import 'package:checkbook/features/dashboard/domain/dashboard_models.dart';
import 'package:checkbook/features/dashboard/presentation/dashboard_controller.dart';
import 'package:checkbook/features/inventory/domain/inventory_models.dart';
import 'package:checkbook/features/inventory/presentation/inventory_providers.dart';
import 'package:checkbook/features/parties/domain/party_models.dart';
import 'package:checkbook/features/parties/presentation/party_providers.dart';
import 'package:checkbook/features/purchases/presentation/purchases_screen.dart';
import 'package:checkbook/features/reports/domain/report_models.dart';
import 'package:checkbook/features/reports/presentation/report_providers.dart';
import 'package:checkbook/features/reports/presentation/reports_screen.dart';
import 'package:checkbook/features/sales/domain/invoice_models.dart';
import 'package:checkbook/features/sales/presentation/invoice_providers.dart';
import 'package:checkbook/features/sales/presentation/sales_screen.dart';
import 'package:checkbook/features/settings/data/billing_preferences_storage.dart';
import 'package:checkbook/features/vouchers/domain/voucher_models.dart';
import 'package:checkbook/features/vouchers/presentation/voucher_providers.dart';
import 'package:checkbook/features/vouchers/presentation/vouchers_screen.dart';
import 'package:flutter_riverpod/flutter_riverpod.dart';
import 'package:flutter_test/flutter_test.dart';
import 'package:material_ui/material_ui.dart';

void main() {
  group('Sprint 2B Models', () {
    test('InvoiceDto and InvoiceCreateDto parse and serialize cleanly', () {
      final inv = InvoiceDto.fromJson({
        'id': 10,
        'financialYearId': 1,
        'partyId': 7,
        'partyName': 'Patel Traders',
        'invoiceType': 'Sales',
        'invoiceNo': 'INV-0010',
        'invoiceDate': '2026-11-30T00:00:00Z',
        'grossAmount': 1000.0,
        'discountAmount': 0.0,
        'taxAmount': 180.0,
        'netAmount': 1180.0,
        'remarks': 'Test',
        'isCancelled': false,
        'items': [],
      });
      expect(inv.invoiceNo, 'INV-0010');
      expect(inv.netAmount, 1180.0);

      final create = InvoiceCreateDto(
        financialYearId: 1,
        invoiceType: 'Purchase',
        invoiceDate: DateTime(2026, 11, 30),
        partyId: 8,
        items: const [
          InvoiceItemCreateDto(
            productId: 3,
            quantity: 5,
            rate: 100,
            gstPercent: 5,
            amount: 525,
            batchNo: 'B1',
          ),
        ],
      );
      final json = create.toJson();
      expect(json['invoiceType'], 'Purchase');
      expect((json['items'] as List).length, 1);
    });

    test('VoucherResponseDto & PendingChequeDto parse cleanly', () {
      final v = VoucherResponseDto.fromJson({
        'id': 21,
        'financialYearId': 1,
        'voucherDate': '2026-11-30T00:00:00Z',
        'voucherType': 'Receipt',
        'voucherNo': 'REC-0021',
        'narration': 'Advance',
        'status': 'Posted',
        'instrumentType': 'Cheque',
        'instrumentNo': '554433',
        'isReconciled': false,
        'lines': [
          {'accountId': 1, 'debit': 5000, 'credit': 0},
          {'accountId': 2, 'debit': 0, 'credit': 5000},
        ],
      });
      expect(v.voucherNo, 'REC-0021');
      expect(v.totalAmount, 5000.0);

      final chq = PendingChequeDto.fromJson({
        'journalId': 21,
        'voucherNo': 'REC-0021',
        'voucherType': 'Receipt',
        'voucherDate': '2026-11-30T00:00:00Z',
        'narration': 'Advance',
        'instrumentNo': '554433',
        'amount': 5000.0,
      });
      expect(chq.instrumentNo, '554433');
      expect(chq.amount, 5000.0);
    });

    test('Report DTOs parse cleanly', () {
      final summary = PeriodSummaryDto.fromJson({
        'date': '2026-11-30T00:00:00Z',
        'invoiceCount': 3,
        'totalGrossAmount': 3000,
        'totalDiscount': 0,
        'totalTaxAmount': 540,
        'totalNetAmount': 3540,
      });
      expect(summary.invoiceCount, 3);
      expect(summary.totalNetAmount, 3540);

      final out = OutstandingDto.fromJson({
        'invoiceId': 10,
        'invoiceNo': 'INV-10',
        'invoiceDate': '2026-11-30T00:00:00Z',
        'invoiceType': 'Sales',
        'partyId': 7,
        'accountId': 12,
        'totalAmount': 1180,
        'allocatedAmount': 180,
        'outstandingAmount': 1000,
      });
      expect(out.outstandingAmount, 1000);

      final g1 = Gstr1SummaryDto.fromJson({
        'invoiceCount': 4,
        'totalTaxableValue': 10000,
        'totalCGST': 900,
        'totalSGST': 900,
        'totalIGST': 0,
      });
      expect(g1.totalTaxableValue, 10000);

      final tb = TrialBalanceRowDto.fromJson({
        'accountId': 1,
        'accountCode': 'CASH01',
        'accountName': 'Cash in Hand',
        'accountGroup': 'Cash-in-Hand',
        'periodDebit': 5000,
        'periodCredit': 1000,
        'closingDebit': 4000,
        'closingCredit': 0,
      });
      expect(tb.accountName, 'Cash in Hand');
      expect(tb.closingDebit, 4000);
    });
  });

  group('Sprint 2B Widget Tests', () {
    testWidgets('SalesScreen and PurchasesScreen filter by invoiceType',
        (tester) async {
      final sampleInvoices = [
        InvoiceDto(
          id: 1,
          financialYearId: 1,
          partyId: 2,
          partyName: 'Alpha Buyer',
          invoiceType: 'Sales',
          invoiceNo: 'INV-1001',
          invoiceDate: DateTime(2026, 11, 30),
          grossAmount: 1000,
          discountAmount: 0,
          taxAmount: 180,
          netAmount: 1180,
          remarks: '',
          isCancelled: false,
          items: const [],
        ),
        InvoiceDto(
          id: 2,
          financialYearId: 1,
          partyId: 3,
          partyName: 'Beta Vendor',
          invoiceType: 'Purchase',
          invoiceNo: 'PUR-2001',
          invoiceDate: DateTime(2026, 11, 30),
          grossAmount: 2000,
          discountAmount: 0,
          taxAmount: 100,
          netAmount: 2100,
          remarks: '',
          isCancelled: false,
          items: const [],
        ),
      ];

      await tester.pumpWidget(
        ProviderScope(
          overrides: [
            invoicesListProvider.overrideWith((ref) async => sampleInvoices),
          ],
          child: MaterialApp(
            theme: AppTheme.lightTheme,
            home: const Scaffold(body: SalesScreen()),
          ),
        ),
      );
      await tester.pumpAndSettle();

      expect(find.text('INV-1001'), findsOneWidget);
      expect(find.text('PUR-2001'), findsNothing);

      await tester.pumpWidget(
        ProviderScope(
          overrides: [
            invoicesListProvider.overrideWith((ref) async => sampleInvoices),
          ],
          child: MaterialApp(
            theme: AppTheme.lightTheme,
            home: const Scaffold(body: PurchasesScreen()),
          ),
        ),
      );
      await tester.pumpAndSettle();

      expect(find.text('PUR-2001'), findsOneWidget);
      expect(find.text('INV-1001'), findsNothing);
    });

    testWidgets('VouchersScreen renders Receipts and Cheque Reconciliation',
        (tester) async {
      await tester.pumpWidget(
        ProviderScope(
          overrides: [
            vouchersListProvider.overrideWith((ref) async => [
                  VoucherResponseDto(
                    id: 1,
                    financialYearId: 1,
                    voucherDate: DateTime(2026, 11, 30),
                    voucherType: 'Receipt',
                    voucherNo: 'REC-01',
                    narration: 'Cash received',
                    status: 'Posted',
                    isReconciled: false,
                    lines: const [
                      VoucherLineDto(accountId: 1, debit: 2500, credit: 0),
                      VoucherLineDto(accountId: 2, debit: 0, credit: 2500),
                    ],
                  ),
                ]),
            pendingChequesProvider.overrideWith((ref) async => [
                  PendingChequeDto(
                    journalId: 9,
                    voucherNo: 'REC-09',
                    voucherType: 'Receipt',
                    voucherDate: DateTime(2026, 11, 30),
                    narration: 'Cheque clearing',
                    instrumentNo: '998877',
                    amount: 7500,
                  ),
                ]),
          ],
          child: MaterialApp(
            theme: AppTheme.lightTheme,
            home: const Scaffold(body: VouchersScreen()),
          ),
        ),
      );
      await tester.pumpAndSettle();

      expect(find.text('REC-01'), findsOneWidget);

      await tester.ensureVisible(find.text('Cheque Reconciliation'));
      await tester.tap(find.text('Cheque Reconciliation'));
      await tester.pumpAndSettle();
      expect(find.text('998877'), findsOneWidget);
    });

    testWidgets('ReportsScreen renders Sales Summary and Outstanding tabs',
        (tester) async {
      await tester.pumpWidget(
        ProviderScope(
          overrides: [
            salesSummaryProvider.overrideWith((ref, _) async => [
                  PeriodSummaryDto(
                    date: DateTime(2026, 11, 30),
                    invoiceCount: 2,
                    totalGrossAmount: 5000,
                    totalDiscount: 0,
                    totalTaxAmount: 900,
                    totalNetAmount: 5900,
                  ),
                ]),
            customerOutstandingProvider.overrideWith((ref) async => [
                  OutstandingDto(
                    invoiceId: 1,
                    invoiceNo: 'INV-900',
                    invoiceDate: DateTime(2026, 11, 20),
                    invoiceType: 'Sales',
                    partyId: 4,
                    accountId: 8,
                    totalAmount: 5900,
                    allocatedAmount: 900,
                    outstandingAmount: 5000,
                  ),
                ]),
          ],
          child: MaterialApp(
            theme: AppTheme.lightTheme,
            home: const Scaffold(body: ReportsScreen()),
          ),
        ),
      );
      await tester.pumpAndSettle();

      expect(find.text('₹5,900.00'), findsNWidgets(2));

      await tester.tap(find.byKey(const ValueKey('report_cat_account_books')));
      await tester.pump();
      await tester.tap(find.text('Outstanding'));
      await tester.pumpAndSettle();
      expect(find.text('Party Name'), findsOneWidget);
      expect(find.text('#4'), findsOneWidget);
      await tester.tap(find.text('Bill-wise'));
      await tester.pumpAndSettle();
      expect(find.text('INV-900'), findsOneWidget);
    });

    testWidgets(
        'Full-screen Sales workspace has close button and Enter-to-add-row',
        (tester) async {
      await tester.pumpWidget(
        ProviderScope(
          overrides: [
            invoicesListProvider.overrideWith((ref) async => []),
            partiesListProvider.overrideWith((ref) async => [
                  const PartyDto(
                    id: 1,
                    accountId: 10,
                    partyName: 'Alpha Customer',
                    partyType: 'Customer',
                    mobileNo: '9999900001',
                    gstin: '',
                    registrationType: 0,
                    creditDays: 15,
                    openingBalance: 0,
                  ),
                ]),
            productsListProvider.overrideWith((ref) async => [
                  const ProductDto(
                    id: 1,
                    productCode: 'P-1',
                    productName: 'Groundnut Oil',
                    category: '',
                    unit: 'TIN',
                    purchasePrice: 800,
                    salePrice: 950,
                    gstPercent: 5,
                    currentStock: 20,
                    reorderLevel: 5,
                    isActive: true,
                    isStockItem: true,
                    hsnCode: '',
                    barcode: '',
                    description: '',
                  ),
                ]),
            warehousesListProvider.overrideWith((ref) async => [
                  const WarehouseDto(
                    id: 1,
                    warehouseCode: 'MAIN',
                    warehouseName: 'Main Warehouse',
                    isActive: true,
                  ),
                ]),
          ],
          child: MaterialApp(
            theme: AppTheme.lightTheme,
            home: const Scaffold(body: SalesScreen()),
          ),
        ),
      );
      await tester.pumpAndSettle();

      await tester.tap(find.text('New Sale'));
      await tester.pumpAndSettle();

      expect(find.text('New Sales Invoice'), findsOneWidget);
      expect(find.text('Save'), findsOneWidget);
      expect(find.byIcon(Icons.close), findsOneWidget);
      expect(find.widgetWithText(TextFormField, '18'), findsOneWidget);

      // Submit on GST % field ('18') to trigger Enter-to-add-row
      final gstField = find.widgetWithText(TextFormField, '18').first;
      await tester.ensureVisible(gstField);
      await tester.tap(gstField);
      await tester.showKeyboard(gstField);
      await tester.testTextInput.receiveAction(TextInputAction.next);
      await tester.pumpAndSettle();

      expect(find.widgetWithText(TextFormField, '18'), findsNWidgets(2));

      // Close via × button
      await tester.tap(find.byIcon(Icons.close));
      await tester.pumpAndSettle();
      expect(find.text('New Sales Invoice'), findsNothing);
    });

    testWidgets('Full-screen Receipt workspace renders with close button',
        (tester) async {
      await tester.pumpWidget(
        ProviderScope(
          overrides: [
            vouchersListProvider.overrideWith((ref) async => []),
            partiesListProvider.overrideWith((ref) async => []),
            accountsListProvider.overrideWith((ref) async => []),
          ],
          child: MaterialApp(
            theme: AppTheme.lightTheme,
            home: const Scaffold(body: VouchersScreen()),
          ),
        ),
      );
      await tester.pumpAndSettle();

      await tester.tap(find.text('New Receipt'));
      await tester.pumpAndSettle();

      expect(find.text('New Receipt'), findsWidgets);
      expect(find.text('Save'), findsOneWidget);
      expect(find.byIcon(Icons.close), findsOneWidget);
    });

    testWidgets('AiSettingsScreen suggests smart default model on provider change',
        (tester) async {
      await tester.pumpWidget(
        ProviderScope(
          overrides: [
            aiSettingsProvider.overrideWith((ref) async => CompanyAiSettingsDto(
                  primaryProvider: AiProviderType.deterministic,
                  allowExternalProvider: false,
                  hasApiKey: false,
                )),
          ],
          child: MaterialApp(
            theme: AppTheme.lightTheme,
            home: const Scaffold(body: AiSettingsScreen()),
          ),
        ),
      );
      await tester.pumpAndSettle();

      await tester.tap(find.text('Deterministic (Offline)'));
      await tester.pumpAndSettle();
      await tester.tap(find.text('Google Gemini').last);
      await tester.pumpAndSettle();

      expect(find.text('gemini-3.5-flash-lite'), findsWidgets);
    });

    test('PartyBalanceDto & LastRateDto parse cleanly', () {
      final bal = PartyBalanceDto.fromJson({
        'partyId': 7,
        'accountId': 22,
        'closingBalance': 14500.75,
        'balanceType': 'DB',
        'city': 'Rajkot',
      });
      expect(bal.closingBalance, 14500.75);
      expect(bal.balanceType, 'DB');
      expect(bal.city, 'Rajkot');

      final lr = LastRateDto.fromJson({
        'rate': 920.0,
        'gstPercent': 5.0,
        'invoiceDate': '2026-11-28T00:00:00Z',
        'invoiceNumber': 'INV-88',
      });
      expect(lr.rate, 920.0);
      expect(lr.invoiceNumber, 'INV-88');
    });

    testWidgets(
        'Phase A Sales workspace renders Cash/Credit, GST/Non-GST, Party Balance & Quick Register',
        (tester) async {
      await tester.pumpWidget(
        ProviderScope(
          overrides: [
            invoicesListProvider.overrideWith((ref) async => []),
            partiesListProvider.overrideWith((ref) async => [
                  const PartyDto(
                    id: 1,
                    accountId: 10,
                    partyName: 'Patel Agro',
                    partyType: 'Customer',
                    mobileNo: '9999900001',
                    gstin: '',
                    registrationType: 0,
                    creditDays: 15,
                    openingBalance: 0,
                    city: 'Rajkot',
                  ),
                ]),
            partyBalanceProvider(1).overrideWith((ref) async =>
                const PartyBalanceDto(
                  partyId: 1,
                  accountId: 10,
                  closingBalance: 4200,
                  balanceType: 'DB',
                  city: 'Rajkot',
                )),
            productsListProvider.overrideWith((ref) async => []),
            warehousesListProvider.overrideWith((ref) async => []),
            billingPreferencesProvider
                .overrideWith(_ShowToggleBillingPrefsNotifier.new),
          ],
          child: MaterialApp(
            theme: AppTheme.lightTheme,
            home: const Scaffold(body: SalesScreen()),
          ),
        ),
      );
      await tester.pumpAndSettle();

      await tester.tap(find.text('New Sale'));
      await tester.pumpAndSettle();

      expect(find.text('Debit'), findsOneWidget);
      expect(find.text('Cash'), findsOneWidget);
      expect(find.text('GST'), findsOneWidget);
      expect(find.text('Non-GST'), findsOneWidget);
      expect(find.text('Auto Round-Off'), findsOneWidget);
      expect(find.byTooltip('Quick Add Customer (Alt+C)'), findsOneWidget);
      expect(find.byTooltip('Quick Add Product'), findsOneWidget);

      // Select customer to trigger Live Party Info Strip
      await tester.tap(find.text('Customer *'));
      await tester.pumpAndSettle();
      await tester.tap(find.text('Patel Agro (Rajkot)').last);
      await tester.pumpAndSettle();

      expect(find.text('City: Rajkot'), findsOneWidget);
      expect(find.text('Closing Balance: ₹4200.00 DB'), findsOneWidget);
    });

    testWidgets('VouchersScreen Quick Register tab renders entry grid',
        (tester) async {
      await tester.pumpWidget(
        ProviderScope(
          overrides: [
            vouchersListProvider.overrideWith((ref) async => []),
            partiesListProvider.overrideWith((ref) async => []),
            accountsListProvider.overrideWith((ref) async => [
                  const AccountDto(
                    id: 1,
                    accountCode: 'AST001',
                    accountName: 'Cash in Hand',
                    accountGroup: 'Cash-in-hand',
                    isActive: true,
                  ),
                ]),
            dashboardInitProvider.overrideWith((ref) async => DashboardInitDto(
                  kpis: DashboardKpiDto(
                    todaysSales: 0,
                    monthlySales: 0,
                    receivable: 0,
                    payable: 0,
                    cashBalance: 12500,
                    bankBalance: 0,
                    stockValue: 0,
                    netProfit: 0,
                  ),
                  pendingActions: DashboardPendingActionDto(
                    overdueReceivables: 0,
                    unpostedVouchers: 0,
                    lowStock: 0,
                    expiringStockCount: 0,
                    pendingChequesCount: 0,
                  ),
                  inventoryAlerts: const [],
                )),
          ],
          child: MaterialApp(
            theme: AppTheme.lightTheme,
            home: const Scaffold(body: VouchersScreen()),
          ),
        ),
      );
      await tester.pumpAndSettle();

      await tester.ensureVisible(find.text('Quick Register'));
      await tester.tap(find.text('Quick Register'));
      await tester.pumpAndSettle();

      expect(find.text('Live Balance: ₹12500.00'), findsOneWidget);
      expect(find.text('Post (Enter)'), findsOneWidget);
    });

    test('Phase B DTOs parse cleanly', () {
      final item = AccountLedgerListItemDto.fromJson({
        'accountId': 5,
        'accountCode': 'CUST01',
        'accountName': 'Patel Agro',
        'accountGroup': 'Sundry Debtors',
        'city': 'Rajkot',
        'openingBalance': 1000,
        'openingType': 'DB',
        'periodDebit': 0,
        'periodCredit': 400,
        'closingBalance': 600,
        'closingType': 'DB',
      });
      expect(item.accountName, 'Patel Agro');
      expect(item.closingBalance, 600);

      final stmt = AccountLedgerStatementDto.fromJson({
        'accountId': 5,
        'accountCode': 'CUST01',
        'accountName': 'Patel Agro',
        'accountGroup': 'Sundry Debtors',
        'city': 'Rajkot',
        'openingBalance': 1000,
        'openingType': 'DB',
        'closingBalance': 600,
        'closingType': 'DB',
        'transactions': [
          {
            'journalId': 1,
            'date': '2026-11-10T00:00:00Z',
            'voucherNo': 'REC-1',
            'voucherType': 'Receipt',
            'particulars': 'Cash in Hand',
            'narration': 'Part payment',
            'debit': 0,
            'credit': 400,
            'runningBalance': 600,
            'runningType': 'DB',
          }
        ],
      });
      expect(stmt.transactions.length, 1);
      expect(stmt.transactions.first.particulars, 'Cash in Hand');

      final fs = FinancialStatementsDto.fromJson({
        'tradingAndPnl': {
          'directExpenses': [],
          'directIncomes': [
            {
              'accountId': 3,
              'accountCode': 'INC001',
              'accountName': 'Sales',
              'accountGroup': 'Direct Incomes',
              'amount': 5000,
            }
          ],
          'grossProfit': 5000,
          'indirectExpenses': [],
          'indirectIncomes': [],
          'totalIncome': 5000,
          'netProfit': 5000,
          'netProfitPercent': 100,
        },
        'balanceSheet': {
          'liabilities': [],
          'assets': [
            {
              'groupName': 'Cash-in-hand',
              'total': 5000,
              'accounts': [
                {
                  'accountId': 1,
                  'accountCode': 'AST001',
                  'accountName': 'Cash in Hand',
                  'accountGroup': 'Cash-in-hand',
                  'amount': 5000,
                }
              ],
            }
          ],
          'stockInHand': 1200,
          'netProfit': 5000,
          'totalLiabilities': 5000,
          'totalAssets': 5000,
          'isBalanced': true,
        },
      });
      expect(fs.balanceSheet.isBalanced, isTrue);
      expect(fs.tradingAndPnl.netProfitPercent, 100);

      final dbRow = DayBookRowDto.fromJson({
        'journalId': 1,
        'date': '2026-11-10T00:00:00Z',
        'voucherNo': 'REC-1',
        'voucherType': 'Receipt',
        'particulars': 'Cash in Hand / Patel Agro',
        'narration': 'Part payment',
        'amount': 400,
      });
      expect(dbRow.voucherNo, 'REC-1');
      expect(dbRow.amount, 400);
    });

    testWidgets(
        'Phase B Account Ledger drill-down, Balance Sheet, P&L & Day Book render',
        (tester) async {
      final fs = FinancialStatementsDto(
        tradingAndPnl: const TradingAndPnlStatementDto(
          directExpenses: [],
          directIncomes: [
            StatementLineDto(
              accountId: 3,
              accountCode: 'INC001',
              accountName: 'Sales Account',
              accountGroup: 'Direct Incomes',
              amount: 5000,
            ),
          ],
          grossProfit: 5000,
          indirectExpenses: [],
          indirectIncomes: [],
          totalIncome: 5000,
          netProfit: 5000,
          netProfitPercent: 100,
        ),
        balanceSheet: const BalanceSheetStatementDto(
          liabilities: [],
          assets: [
            BalanceSheetGroupStatementDto(
              groupName: 'Cash-in-hand',
              total: 5000,
              accounts: [
                StatementLineDto(
                  accountId: 1,
                  accountCode: 'AST001',
                  accountName: 'Cash in Hand',
                  accountGroup: 'Cash-in-hand',
                  amount: 5000,
                ),
              ],
            ),
          ],
          stockInHand: 1200,
          netProfit: 5000,
          totalLiabilities: 5000,
          totalAssets: 5000,
          isBalanced: true,
        ),
      );

      await tester.pumpWidget(
        ProviderScope(
          overrides: [
            ledgerListProvider.overrideWith((ref, _) async => [
                  const AccountLedgerListItemDto(
                    accountId: 5,
                    accountCode: 'CUST01',
                    accountName: 'Patel Agro',
                    accountGroup: 'Sundry Debtors',
                    city: 'Rajkot',
                    openingBalance: 1000,
                    openingType: 'DB',
                    periodDebit: 0,
                    periodCredit: 400,
                    closingBalance: 600,
                    closingType: 'DB',
                  ),
                ]),
            accountLedgerProvider.overrideWith((ref, _) async =>
                AccountLedgerStatementDto(
                  accountId: 5,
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
                      date: DateTime(2026, 11, 10),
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
                )),
            financialStatementsProvider.overrideWith((ref, _) async => fs),
            dayBookProvider.overrideWith((ref, _) async => [
                  DayBookRowDto(
                    journalId: 1,
                    date: DateTime(2026, 11, 10),
                    voucherNo: 'REC-1',
                    voucherType: 'Receipt',
                    particulars: 'Cash in Hand / Patel Agro',
                    narration: 'Part payment',
                    amount: 400,
                  ),
                ]),
          ],
          child: MaterialApp(
            theme: AppTheme.lightTheme,
            home: const Scaffold(body: ReportsScreen(initialTab: 5)),
          ),
        ),
      );
      await tester.pumpAndSettle();

      // Account Ledger tab
      expect(find.text('Patel Agro'), findsOneWidget);
      expect(find.text('Rajkot'), findsOneWidget);

      // Drill-down on Patel Agro
      await tester.tap(find.text('Patel Agro'));
      await tester.pumpAndSettle();
      expect(find.text('Ledger Statement'), findsOneWidget);
      expect(find.text('REC-1'), findsOneWidget);
      await tester.tap(find.byIcon(Icons.close));
      await tester.pumpAndSettle();

      // Balance Sheet tab (under Final Accounts category)
      await tester.ensureVisible(
          find.byKey(const ValueKey('report_cat_final_accounts')));
      await tester.tap(find.byKey(const ValueKey('report_cat_final_accounts')));
      await tester.pump();
      await tester.ensureVisible(find.text('Balance Sheet'));
      await tester.tap(find.text('Balance Sheet'));
      await tester.pumpAndSettle();
      expect(find.text('Liabilities'), findsOneWidget);
      expect(find.text('Assets'), findsOneWidget);
      expect(find.text('Balanced'), findsOneWidget);

      // Trading & P&L tab
      await tester.ensureVisible(find.text('Trading & P&L'));
      await tester.tap(find.text('Trading & P&L'));
      await tester.pumpAndSettle();
      expect(find.text('Sales Account'), findsOneWidget);

      // Day Book tab (under Account Books category)
      await tester.ensureVisible(
          find.byKey(const ValueKey('report_cat_account_books')));
      await tester.tap(find.byKey(const ValueKey('report_cat_account_books')));
      await tester.pump();
      await tester.ensureVisible(find.text('Day Book'));
      await tester.tap(find.text('Day Book'));
      await tester.pumpAndSettle();
      expect(find.text('REC-1'), findsOneWidget);
    });
  });
}

class _ShowToggleBillingPrefsNotifier extends BillingPreferencesNotifier {
  @override
  BillingPreferences build() =>
      const BillingPreferences(showInvoiceGstToggle: true);
}
