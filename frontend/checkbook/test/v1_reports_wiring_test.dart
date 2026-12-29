import 'package:flutter_riverpod/flutter_riverpod.dart';
import 'package:flutter_test/flutter_test.dart';
import 'package:material_ui/material_ui.dart';
import 'package:checkbook/app/theme/theme.dart';
import 'package:checkbook/features/dashboard/presentation/widgets/quick_actions.dart';
import 'package:checkbook/features/reports/domain/report_models.dart';
import 'package:checkbook/features/reports/presentation/report_providers.dart';
import 'package:checkbook/features/reports/presentation/reports_screen.dart';
import 'package:checkbook/features/vouchers/domain/voucher_models.dart';
import 'package:checkbook/features/vouchers/presentation/voucher_providers.dart';

void main() {
  group('V1.0 Reports Wiring & Dashboard Polish', () {
    testWidgets(
        'Sales Summary and Purchase Summary switch across Period, Party-Wise, Product-Wise, and Tax Summary',
        (tester) async {
      await tester.pumpWidget(
        ProviderScope(
          overrides: [
            salesSummaryProvider.overrideWith((ref, _) async => [
                  PeriodSummaryDto(
                    date: DateTime(2026, 4, 10),
                    invoiceCount: 3,
                    totalGrossAmount: 3000,
                    totalDiscount: 100,
                    totalTaxAmount: 522,
                    totalNetAmount: 3422,
                  ),
                ]),
            customerWiseSalesProvider.overrideWith((ref, _) async => [
                  const PartyWiseSummaryDto(
                    partyId: 1,
                    partyName: 'Alpha Traders',
                    invoiceCount: 2,
                    totalGrossAmount: 2000,
                    totalDiscount: 0,
                    totalTaxAmount: 360,
                    totalNetAmount: 2360,
                  ),
                ]),
            productWiseSalesProvider.overrideWith((ref, _) async => [
                  const ProductWiseSummaryDto(
                    productId: 5,
                    productName: 'Groundnut Oil 15kg',
                    totalQuantity: 12,
                    totalAmount: 28800,
                  ),
                ]),
            salesTaxSummaryProvider.overrideWith((ref, _) async => [
                  const ReportTaxSummaryDto(
                      taxType: 'CGST', totalTaxAmount: 180),
                  const ReportTaxSummaryDto(
                      taxType: 'SGST', totalTaxAmount: 180),
                ]),
            purchaseSummaryProvider.overrideWith((ref, _) async => [
                  PeriodSummaryDto(
                    date: DateTime(2026, 4, 11),
                    invoiceCount: 1,
                    totalGrossAmount: 1000,
                    totalDiscount: 0,
                    totalTaxAmount: 180,
                    totalNetAmount: 1180,
                  ),
                ]),
            supplierWisePurchaseProvider.overrideWith((ref, _) async => [
                  const PartyWiseSummaryDto(
                    partyId: 9,
                    partyName: 'Saurashtra Mill',
                    invoiceCount: 1,
                    totalGrossAmount: 1000,
                    totalDiscount: 0,
                    totalTaxAmount: 180,
                    totalNetAmount: 1180,
                  ),
                ]),
            productWisePurchaseProvider.overrideWith((ref, _) async => [
                  const ProductWiseSummaryDto(
                    productId: 5,
                    productName: 'Refined Cotton Oil',
                    totalQuantity: 25,
                    totalAmount: 45000,
                  ),
                ]),
            purchaseTaxSummaryProvider.overrideWith((ref, _) async => [
                  const ReportTaxSummaryDto(
                      taxType: 'IGST', totalTaxAmount: 180),
                ]),
          ],
          child: MaterialApp(
            theme: AppTheme.lightTheme,
            home: const Scaffold(body: ReportsScreen(initialTab: 0)),
          ),
        ),
      );
      await tester.pumpAndSettle();

      // Default Sales Period Summary (table cell + Grand Total bar)
      expect(find.text('₹3,422.00'), findsNWidgets(2));
      expect(find.text('Grand Total (1 Days)'), findsOneWidget);

      await tester.tap(find.text('Party-Wise'));
      await tester.pumpAndSettle();
      expect(find.text('Alpha Traders'), findsOneWidget);
      expect(find.text('₹2,360.00'), findsNWidgets(2));
      expect(find.text('Grand Total (1 Parties)'), findsOneWidget);

      await tester.tap(find.text('Product-Wise'));
      await tester.pumpAndSettle();
      expect(find.text('Groundnut Oil 15kg'), findsOneWidget);
      expect(find.text('₹28,800.00'), findsNWidgets(2));
      expect(find.text('Grand Total (1 Products)'), findsOneWidget);

      await tester.tap(find.text('Tax Summary'));
      await tester.pumpAndSettle();
      expect(find.text('CGST'), findsOneWidget);

      // Switch to Purchase Summary tab and verify sub-views
      await tester.tap(find.text('Purchase Summary'));
      await tester.pumpAndSettle();
      expect(find.text('₹1,180.00'), findsNWidgets(2));
      expect(find.text('Grand Total (1 Days)'), findsOneWidget);

      await tester.tap(find.text('Party-Wise'));
      await tester.pumpAndSettle();
      expect(find.text('Saurashtra Mill'), findsOneWidget);

      await tester.tap(find.text('Product-Wise'));
      await tester.pumpAndSettle();
      expect(find.text('Refined Cotton Oil'), findsOneWidget);

      await tester.tap(find.text('Tax Summary'));
      await tester.pumpAndSettle();
      expect(find.text('IGST'), findsOneWidget);
    });

    testWidgets(
        'CashBankBooksTab switches between Cash Book and Bank Book with balances',
        (tester) async {
      await tester.pumpWidget(
        ProviderScope(
          overrides: [
            accountsListProvider.overrideWith((ref) async => const [
                  AccountDto(
                    id: 101,
                    accountCode: 'CASH-1',
                    accountName: 'Cash Counter',
                    accountGroup: 'Cash-in-hand',
                    isActive: true,
                  ),
                  AccountDto(
                    id: 102,
                    accountCode: 'BANK-1',
                    accountName: 'HDFC Current',
                    accountGroup: 'Bank Accounts',
                    isActive: true,
                  ),
                ]),
            cashBankBookProvider.overrideWith((ref, filter) async {
              if (filter.isBank) {
                return CashBankBookDto(
                  accountName: 'HDFC Current',
                  openingBalance: 10000,
                  closingBalance: 15000,
                  entries: [
                    CashBankEntryDto(
                      date: DateTime(2026, 4, 12),
                      voucherNo: 'RV-102',
                      voucherType: 'Receipt',
                      particulars: 'Patel Agro',
                      narration: 'NEFT',
                      receiptAmount: 5000,
                      paymentAmount: 0,
                      runningBalance: 15000,
                    ),
                  ],
                );
              }
              return CashBankBookDto(
                accountName: 'Cash Counter',
                openingBalance: 2000,
                closingBalance: 3500,
                entries: [
                  CashBankEntryDto(
                    date: DateTime(2026, 4, 10),
                    voucherNo: 'RV-101',
                    voucherType: 'Receipt',
                    particulars: 'Retail Sales',
                    narration: 'Counter cash',
                    receiptAmount: 1500,
                    paymentAmount: 0,
                    runningBalance: 3500,
                  ),
                ],
              );
            }),
          ],
          child: MaterialApp(
            theme: AppTheme.lightTheme,
            home: const Scaffold(body: ReportsScreen(initialTab: 12)),
          ),
        ),
      );
      await tester.pumpAndSettle();

      expect(find.text('Cash Counter (CASH-1)'), findsOneWidget);
      expect(find.text('Retail Sales'), findsOneWidget);
      expect(find.text('₹3500.00'), findsWidgets);

      await tester.tap(find.text('Bank Book'));
      await tester.pumpAndSettle();
      expect(find.text('HDFC Current (BANK-1)'), findsOneWidget);
      expect(find.text('Patel Agro'), findsOneWidget);
      expect(find.text('₹15000.00'), findsWidgets);
    });

    testWidgets(
        'InventoryReportsTab renders all 5 inventory report sub-views cleanly',
        (tester) async {
      await tester.pumpWidget(
        ProviderScope(
          overrides: [
            stockStatementProvider.overrideWith((ref, _) async => const [
                  StockStatementDto(
                    productId: 1,
                    productCode: 'OIL-15',
                    productName: 'Groundnut Oil 15L',
                    category: 'Oils',
                    unit: 'TIN',
                    openingQty: 10,
                    inwardQty: 5,
                    outwardQty: 3,
                    closingQty: 12,
                    closingValue: 24000,
                  ),
                ]),
            stockValuationProvider.overrideWith((ref, _) async => const [
                  StockValuationDto(
                    productId: 1,
                    productCode: 'OIL-15',
                    productName: 'Groundnut Oil 15L',
                    category: 'Oils',
                    currentStock: 12,
                    avgCostPrice: 2000,
                    totalValue: 24000,
                  ),
                ]),
            itemWiseGrossProfitProvider.overrideWith((ref, _) async => const [
                  ItemWiseGrossProfitDto(
                    productId: 1,
                    productCode: 'OIL-15',
                    productName: 'Groundnut Oil 15L',
                    category: 'Oils',
                    saleQty: 3,
                    saleValue: 7500,
                    cogs: 6000,
                    grossProfit: 1500,
                    gpMarginPercent: 20,
                  ),
                ]),
            reorderLevelReportProvider.overrideWith((ref) async => const [
                  ReorderLevelDto(
                    productId: 2,
                    productCode: 'GHEE-1',
                    productName: 'Desi Ghee 1L',
                    category: 'Dairy',
                    currentStock: 4,
                    reorderLevel: 12,
                    shortfall: 8,
                  ),
                ]),
            nonMovingStockProvider.overrideWith((ref, _) async => const [
                  NonMovingStockDto(
                    productId: 3,
                    productCode: 'OLD-SKU',
                    productName: 'Legacy Spice Pack',
                    category: 'Spices',
                    currentStock: 19,
                    lastTransactionDate: null,
                    daysSinceLastTransaction: 90,
                  ),
                ]),
          ],
          child: MaterialApp(
            theme: AppTheme.lightTheme,
            home: const Scaffold(body: ReportsScreen(initialTab: 13)),
          ),
        ),
      );
      await tester.pumpAndSettle();

      // 1. Stock Statement (row cell + Grand Total bar)
      expect(find.text('Groundnut Oil 15L'), findsOneWidget);
      expect(find.text('12.00'), findsNWidgets(2));
      expect(find.text('Grand Total (1 Items)'), findsOneWidget);

      // 2. Stock Valuation
      await tester.tap(find.text('Stock Valuation'));
      await tester.pumpAndSettle();
      expect(find.textContaining('Total FIFO Stock Valuation'), findsOneWidget);
      expect(find.text('₹24000.00'), findsWidgets);

      // 3. Item-Wise Gross Profit
      await tester.tap(find.text('Item-Wise Gross Profit'));
      await tester.pumpAndSettle();
      expect(find.text('20.0%'), findsOneWidget);
      expect(find.text('₹1500.00'), findsWidgets);

      // 4. Reorder Level (row cell + Grand Total bar)
      await tester.tap(find.text('Reorder Level'));
      await tester.pumpAndSettle();
      expect(find.text('Desi Ghee 1L'), findsOneWidget);
      expect(find.text('8.00'), findsNWidgets(2));
      expect(find.text('Grand Total (1 Items)'), findsOneWidget);

      // 5. Non-Moving Stock
      await tester.tap(find.text('Non-Moving Stock'));
      await tester.pumpAndSettle();
      expect(find.text('Legacy Spice Pack'), findsOneWidget);
      expect(find.text('90d'), findsOneWidget);
    });

    testWidgets('QuickActions routes all actions without coming soon stubs',
        (tester) async {
      final navigated = <String>[];
      await tester.pumpWidget(
        MaterialApp(
          theme: AppTheme.lightTheme,
          home: Scaffold(
            body: QuickActions(
              onNavigate: (label, {inventoryTab = 0, subTab = 0}) {
                navigated.add(label);
              },
            ),
          ),
        ),
      );
      await tester.pumpAndSettle();

      for (final btn in const [
        'New Sale',
        'New Purchase',
        'Receipt',
        'Payment',
        'Customer',
        'Supplier',
        'Inventory',
      ]) {
        await tester.tap(find.text(btn));
        await tester.pump();
      }

      expect(navigated, [
        'Sales',
        'Purchases',
        'Receipts',
        'Payments',
        'Customers',
        'Suppliers',
        'Inventory',
      ]);
      expect(find.textContaining('coming soon'), findsNothing);
    });
  });
}
