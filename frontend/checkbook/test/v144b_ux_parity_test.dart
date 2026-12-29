import 'package:checkbook/core/shortcuts/keyboard_list_navigator.dart';
import 'package:checkbook/features/auth/domain/auth_models.dart';
import 'package:checkbook/features/auth/presentation/auth_notifier.dart';
import 'package:checkbook/features/dashboard/presentation/workspace_tabs_controller.dart';
import 'package:checkbook/features/inventory/domain/inventory_models.dart';
import 'package:checkbook/features/inventory/presentation/inventory_providers.dart';
import 'package:checkbook/features/parties/domain/party_models.dart';
import 'package:checkbook/features/parties/presentation/party_providers.dart';
import 'package:checkbook/features/sales/domain/invoice_models.dart';
import 'package:checkbook/features/sales/presentation/invoice_providers.dart';
import 'package:checkbook/features/sales/presentation/sales_screen.dart';
import 'package:flutter/services.dart';
import 'package:flutter_riverpod/flutter_riverpod.dart';
import 'package:flutter_test/flutter_test.dart';
import 'package:material_ui/material_ui.dart';

class _TestAuthNotifier extends AuthNotifier {
  @override
  AuthState build() {
    return AuthState(
      status: AuthStatus.authenticated,
      user: LoginResponse(
        message: 'OK',
        token: 'fake-token',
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

  @override
  Future<void> fetchAuthorizedCompanies() async {}
}

void main() {
  group('WorkspaceTabsController ledger tabs', () {
    test('deduplicates by account/product id, supports multiples, respects maxOpenTabs=12 without evicting dirty', () {
      final container = ProviderContainer();
      addTearDown(container.dispose);

      final ctrl = container.read(workspaceTabsProvider.notifier);
      final from1 = DateTime(2026, 4, 1);
      final to1 = DateTime(2026, 4, 30);

      final a1 = ctrl.openAccountLedgerTab(
        accountId: 10,
        accountName: 'Patel Traders',
        fromDate: from1,
        toDate: to1,
      );
      expect(a1, 'ledger:acct:10');

      final p1 = ctrl.openProductLedgerTab(
        productId: 101,
        productName: 'Cotton Yarn 40s',
        fromDate: from1,
        toDate: to1,
      );
      expect(p1, 'ledger:prod:101');

      // Multiple distinct ledgers stay open concurrently
      expect(
        container.read(workspaceTabsProvider).tabs.map((t) => t.id),
        containsAll(['mod:dashboard', 'ledger:acct:10', 'ledger:prod:101']),
      );

      // Re-opening same account updates date range & re-activates without duplicating
      final to2 = DateTime(2026, 5, 15);
      final a1Again = ctrl.openAccountLedgerTab(
        accountId: 10,
        accountName: 'Patel Traders',
        fromDate: from1,
        toDate: to2,
      );
      expect(a1Again, 'ledger:acct:10');
      final tabsAfterDedupe = container.read(workspaceTabsProvider).tabs;
      expect(
        tabsAfterDedupe.where((t) => t.id == 'ledger:acct:10').length,
        1,
      );
      expect(
        tabsAfterDedupe.firstWhere((t) => t.id == 'ledger:acct:10').ledgerToDate,
        to2,
      );

      // Mark ledger:acct:10 dirty and fill up past maxOpenTabs = 12
      ctrl.setDirty('ledger:acct:10', true);
      for (var i = 2; i <= 14; i++) {
        ctrl.openAccountLedgerTab(
          accountId: 100 + i,
          accountName: 'Acct $i',
          fromDate: from1,
          toDate: to1,
        );
      }

      final state = container.read(workspaceTabsProvider);
      expect(state.tabs.length, WorkspaceTabsController.maxOpenTabs);
      expect(state.tabs.any((t) => t.id == 'ledger:acct:10'), isTrue);
    });
  });

  group('KeyboardListNavigationController registerTap', () {
    test('detects double tap on same row within threshold and resets cleanly', () {
      final nav = KeyboardListNavigationController();
      addTearDown(nav.dispose);

      expect(nav.registerTap(1, itemCount: 5, scroll: false), isFalse);
      expect(nav.selectedIndex, 1);

      expect(nav.registerTap(1, itemCount: 5, scroll: false), isTrue);
      // 3rd tap starts a new sequence
      expect(nav.registerTap(1, itemCount: 5, scroll: false), isFalse);

      // Different row resets double-tap match
      expect(nav.registerTap(2, itemCount: 5, scroll: false), isFalse);
      expect(nav.selectedIndex, 2);
      expect(nav.registerTap(2, itemCount: 5, scroll: false), isTrue);
    });
  });

  group('InvoiceFormWorkspace Esc in Qty -> Product Select', () {
    testWidgets(
      'Esc inside Qty moves focus back to Product without clearing product; 2nd Esc clears product',
      (tester) async {
        tester.view.physicalSize = const Size(2400, 1400);
        tester.view.devicePixelRatio = 1.0;
        addTearDown(tester.view.reset);

        final auth = _TestAuthNotifier();
        final products = [
          ProductDto(
            id: 101,
            productCode: 'PRD001',
            productName: 'Cotton Yarn 40s',
            barcode: '8901001',
            hsnCode: '5205',
            category: 'Yarn',
            description: '40s Combed',
            unit: 'KG',
            purchasePrice: 210,
            salePrice: 250,
            gstPercent: 5,
            currentStock: 100,
            reorderLevel: 10,
            isStockItem: true,
            isActive: true,
          ),
        ];

        await tester.pumpWidget(
          ProviderScope(
            overrides: [
              authNotifierProvider.overrideWith(() => auth),
              partiesListProvider.overrideWith((ref) async => const <PartyDto>[]),
              productsListProvider.overrideWith((ref) async => products),
              warehousesListProvider
                  .overrideWith((ref) async => const <WarehouseDto>[]),
              invoicesListProvider
                  .overrideWith((ref) async => const <InvoiceDto>[]),
            ],
            child: const MaterialApp(
              home: Scaffold(
                body: InvoiceFormWorkspace(
                  isPurchase: false,
                  wrapInDialog: false,
                ),
              ),
            ),
          ),
        );
        await tester.pumpAndSettle();

        final productFieldFinder = find.widgetWithText(
          TextFormField,
          'Type name, code, or scan barcode...',
        );
        await tester.tap(productFieldFinder.first);
        await tester.pumpAndSettle();
        await tester.enterText(productFieldFinder.first, 'Cotton');
        await tester.pumpAndSettle();
        await tester.tap(find.text('Cotton Yarn 40s').last);
        await tester.pumpAndSettle();

        // After picking a product, focus jumps to Qty field (typing '5' updates Qty).
        final qtyFieldFinder = find.widgetWithText(TextFormField, '1');
        expect(qtyFieldFinder, findsAtLeastNWidgets(1));
        final productEditable = find.descendant(
          of: productFieldFinder.first,
          matching: find.byType(EditableText),
        );
        final qtyEditable = find.descendant(
          of: qtyFieldFinder.first,
          matching: find.byType(EditableText),
        );
        expect(
          Focus.of(tester.element(qtyEditable)).hasFocus,
          isTrue,
        );
        expect(
          tester.widget<TextFormField>(productFieldFinder.first).controller?.text,
          'Cotton Yarn 40s',
        );

        // 1st Esc inside Qty -> moves focus back to Product WITHOUT clearing product or closing form
        await tester.sendKeyEvent(LogicalKeyboardKey.escape);
        await tester.pumpAndSettle();
        expect(find.text('New Sales Invoice'), findsOneWidget);
        expect(
          Focus.of(tester.element(productEditable)).hasFocus,
          isTrue,
        );
        expect(
          tester.widget<TextFormField>(productFieldFinder.first).controller?.text,
          'Cotton Yarn 40s',
        );

        // 2nd Esc inside Product -> clears selected product and keeps form open
        await tester.sendKeyEvent(LogicalKeyboardKey.escape);
        await tester.pumpAndSettle();
        expect(find.text('New Sales Invoice'), findsOneWidget);
        expect(
          tester.widget<TextFormField>(productFieldFinder.first).controller?.text,
          isEmpty,
        );
      },
    );
  });
}
