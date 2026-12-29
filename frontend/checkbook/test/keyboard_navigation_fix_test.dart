import 'package:checkbook/core/shortcuts/enter_to_next_handler.dart';
import 'package:checkbook/core/shortcuts/keyboard_shortcuts_dialog.dart';
import 'package:checkbook/features/ai/domain/ai_models.dart';
import 'package:checkbook/features/ai/presentation/ai_copilot_dialog.dart';
import 'package:checkbook/features/ai/presentation/ai_providers.dart';
import 'package:checkbook/features/auth/domain/auth_models.dart';
import 'package:checkbook/features/auth/presentation/auth_notifier.dart';
import 'package:checkbook/features/company/data/financial_year_repository.dart';
import 'package:checkbook/features/company/domain/financial_year_models.dart';
import 'package:checkbook/features/dashboard/domain/dashboard_models.dart';
import 'package:checkbook/features/dashboard/presentation/dashboard_controller.dart';
import 'package:checkbook/features/dashboard/presentation/dashboard_shell.dart';
import 'package:checkbook/features/inventory/domain/inventory_models.dart';
import 'package:checkbook/features/inventory/presentation/inventory_providers.dart';
import 'package:checkbook/features/inventory/presentation/inventory_screen.dart';
import 'package:checkbook/features/parties/domain/party_models.dart';
import 'package:checkbook/features/parties/presentation/party_master_screen.dart';
import 'package:checkbook/features/parties/presentation/party_providers.dart';
import 'package:checkbook/features/purchases/presentation/purchases_screen.dart';
import 'package:checkbook/features/sales/domain/invoice_models.dart';
import 'package:checkbook/features/sales/presentation/invoice_providers.dart';
import 'package:checkbook/features/sales/presentation/sales_screen.dart';
import 'package:flutter/services.dart';
import 'package:flutter_riverpod/flutter_riverpod.dart';
import 'package:flutter_test/flutter_test.dart';
import 'package:material_ui/material_ui.dart';

class _FakeAuthNotifier extends AuthNotifier {
  int switchCompanyCallCount = 0;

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
  Future<void> switchCompany() async {
    switchCompanyCallCount++;
  }
}

Widget _buildScopedShell(_FakeAuthNotifier authNotifier, {Widget? overlay}) {
  return ProviderScope(
    overrides: [
      authNotifierProvider.overrideWith(() => authNotifier),
      aiPendingCountProvider.overrideWith((ref) async => 0),
      aiInsightsProvider.overrideWith(
        (ref) async => AiInsightsResponseDto.fromJson(const {}),
      ),
      aiAnomaliesProvider.overrideWith((ref) async => <AiAnomalyAlertDto>[]),
      financialYearsProvider.overrideWith((ref) async => <FinancialYearDto>[]),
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
      accountGroupsListProvider.overrideWith((ref) async => <AccountGroupDto>[]),
      productsListProvider.overrideWith((ref) async => <ProductDto>[]),
      warehousesListProvider.overrideWith((ref) async => <WarehouseDto>[]),
      productCategoriesProvider
          .overrideWith((ref) async => <ProductCategoryDto>[]),
      productGroupsProvider.overrideWith((ref) async => <ProductGroupDto>[]),
      expiringStockProvider.overrideWith((ref) async => <ExpiringStockDto>[]),
    ],
    child: MaterialApp(
      home: overlay == null
          ? const DashboardShell()
          : Stack(children: [const DashboardShell(), overlay]),
    ),
  );
}

void main() {
  group('EnterToNextHandler', () {
    setUp(() {
      EnterToNextHandler.instance.install();
    });

    tearDown(() {
      EnterToNextHandler.instance.dispose();
    });

    testWidgets(
        'Enter moves focus Field 1 -> 2 -> 3 and Shift+Enter moves 3 -> 2 -> 1',
        (tester) async {
      final f1 = FocusNode();
      final f2 = FocusNode();
      final f3 = FocusNode();
      final fMulti = FocusNode();
      final fScoped = FocusNode();
      int scopedSubmissions = 0;

      addTearDown(() {
        f1.dispose();
        f2.dispose();
        f3.dispose();
        fMulti.dispose();
        fScoped.dispose();
      });

      await tester.pumpWidget(
        MaterialApp(
          home: Scaffold(
            body: FocusTraversalGroup(
              policy: WidgetOrderTraversalPolicy(),
              child: Form(
                child: Column(
                  children: [
                    TextFormField(focusNode: f1, autofocus: true),
                    TextFormField(focusNode: f2),
                    TextFormField(focusNode: f3),
                    TextFormField(
                      focusNode: fMulti,
                      maxLines: 3,
                      keyboardType: TextInputType.multiline,
                    ),
                    EnterSubmitScope(
                      child: TextFormField(
                        focusNode: fScoped,
                        onFieldSubmitted: (_) => scopedSubmissions++,
                      ),
                    ),
                  ],
                ),
              ),
            ),
          ),
        ),
      );
      await tester.pump();

      expect(f1.hasFocus, isTrue);

      await tester.sendKeyEvent(LogicalKeyboardKey.enter);
      await tester.pump();
      expect(f2.hasFocus, isTrue);

      await tester.sendKeyEvent(LogicalKeyboardKey.numpadEnter);
      await tester.pump();
      expect(f3.hasFocus, isTrue);

      // Shift+Enter goes backwards: Field 3 -> Field 2 -> Field 1
      await tester.sendKeyDownEvent(LogicalKeyboardKey.shiftLeft);
      await tester.sendKeyEvent(LogicalKeyboardKey.enter);
      await tester.sendKeyUpEvent(LogicalKeyboardKey.shiftLeft);
      await tester.pump();
      expect(f2.hasFocus, isTrue);

      await tester.sendKeyDownEvent(LogicalKeyboardKey.shiftLeft);
      await tester.sendKeyEvent(LogicalKeyboardKey.enter);
      await tester.sendKeyUpEvent(LogicalKeyboardKey.shiftLeft);
      await tester.pump();
      expect(f1.hasFocus, isTrue);

      // Multiline field keeps Enter without jumping out
      fMulti.requestFocus();
      await tester.pump();
      expect(fMulti.hasFocus, isTrue);
      await tester.sendKeyEvent(LogicalKeyboardKey.enter);
      await tester.pump();
      expect(fMulti.hasFocus, isTrue);

      // EnterSubmitScope field preserves native Enter behavior without moving focus
      fScoped.requestFocus();
      await tester.pump();
      expect(fScoped.hasFocus, isTrue);
      await tester.sendKeyEvent(LogicalKeyboardKey.enter);
      await tester.pump();
      expect(fScoped.hasFocus, isTrue);
    });

    testWidgets(
        'Modal form dialog focuses first field, skips close IconButton, and submits on Ctrl+Enter',
        (tester) async {
      final f1 = FocusNode();
      final f2 = FocusNode();
      bool saved = false;

      addTearDown(() {
        f1.dispose();
        f2.dispose();
      });

      await tester.pumpWidget(
        MaterialApp(
          home: Builder(
            builder: (context) => Scaffold(
              body: Center(
                child: ElevatedButton(
                  onPressed: () {
                    showDialog<void>(
                      context: context,
                      builder: (ctx) => CallbackShortcuts(
                        bindings: {
                          const SingleActivator(LogicalKeyboardKey.enter,
                              control: true): () {
                            saved = true;
                            Navigator.of(ctx).pop();
                          },
                        },
                        child: AlertDialog(
                          title: Row(
                            children: [
                              const Expanded(child: Text('Form Dialog')),
                              ExcludeFocus(
                                child: IconButton(
                                  onPressed: () => Navigator.of(ctx).pop(),
                                  icon: const Icon(Icons.close),
                                ),
                              ),
                            ],
                          ),
                          content: FocusTraversalGroup(
                            policy: WidgetOrderTraversalPolicy(),
                            child: Form(
                              child: Column(
                                mainAxisSize: MainAxisSize.min,
                                children: [
                                  TextFormField(
                                      focusNode: f1, autofocus: true),
                                  TextFormField(focusNode: f2),
                                ],
                              ),
                            ),
                          ),
                        ),
                      ),
                    );
                  },
                  child: const Text('Open Form'),
                ),
              ),
            ),
          ),
        ),
      );

      await tester.tap(find.text('Open Form'));
      await tester.pumpAndSettle();

      expect(f1.hasFocus, isTrue);

      await tester.sendKeyEvent(LogicalKeyboardKey.enter);
      await tester.pump();
      expect(f2.hasFocus, isTrue);

      await tester.sendKeyDownEvent(LogicalKeyboardKey.shiftLeft);
      await tester.sendKeyEvent(LogicalKeyboardKey.enter);
      await tester.sendKeyUpEvent(LogicalKeyboardKey.shiftLeft);
      await tester.pump();
      expect(f1.hasFocus, isTrue);

      await tester.sendKeyDownEvent(LogicalKeyboardKey.controlLeft);
      await tester.sendKeyEvent(LogicalKeyboardKey.enter);
      await tester.sendKeyUpEvent(LogicalKeyboardKey.controlLeft);
      await tester.pumpAndSettle();

      expect(saved, isTrue);
      expect(find.text('Form Dialog'), findsNothing);
    });
  });

  group('DashboardShell HardwareKeyboard Shortcuts', () {
    testWidgets(
        'Alt+S, Alt+P, Alt+C, Alt+I, Ctrl+K, and ? fire cleanly without widget focus',
        (tester) async {
      tester.view.physicalSize = const Size(2400, 1400);
      tester.view.devicePixelRatio = 1.0;
      addTearDown(() {
        tester.view.resetPhysicalSize();
        tester.view.resetDevicePixelRatio();
      });

      final authNotifier = _FakeAuthNotifier();

      await tester.pumpWidget(_buildScopedShell(authNotifier));
      await tester.pumpAndSettle();

      // Clear focus completely to simulate clicking empty non-focusable space
      FocusManager.instance.primaryFocus?.unfocus();
      await tester.pump();

      // Alt+S -> Sales
      await tester.sendKeyDownEvent(LogicalKeyboardKey.altLeft);
      await tester.sendKeyEvent(LogicalKeyboardKey.keyS);
      await tester.sendKeyUpEvent(LogicalKeyboardKey.altLeft);
      await tester.pumpAndSettle();
      expect(find.byType(SalesScreen), findsOneWidget);

      // Alt+P -> Purchase
      await tester.sendKeyDownEvent(LogicalKeyboardKey.altLeft);
      await tester.sendKeyEvent(LogicalKeyboardKey.keyP);
      await tester.sendKeyUpEvent(LogicalKeyboardKey.altLeft);
      await tester.pumpAndSettle();
      expect(find.byType(PurchasesScreen), findsOneWidget);

      // Alt+C -> Account (PartyMasterScreen)
      await tester.sendKeyDownEvent(LogicalKeyboardKey.altLeft);
      await tester.sendKeyEvent(LogicalKeyboardKey.keyC);
      await tester.sendKeyUpEvent(LogicalKeyboardKey.altLeft);
      await tester.pumpAndSettle();
      expect(find.byType(PartyMasterScreen), findsOneWidget);

      // Alt+I -> Product (InventoryScreen)
      await tester.sendKeyDownEvent(LogicalKeyboardKey.altLeft);
      await tester.sendKeyEvent(LogicalKeyboardKey.keyI);
      await tester.sendKeyUpEvent(LogicalKeyboardKey.altLeft);
      await tester.pumpAndSettle();
      expect(find.byType(InventoryScreen), findsOneWidget);

      // ? -> KeyboardShortcutsDialog (unfocus first)
      FocusManager.instance.primaryFocus?.unfocus();
      await tester.pump();
      await tester.sendKeyDownEvent(LogicalKeyboardKey.shiftLeft);
      await tester.sendKeyEvent(LogicalKeyboardKey.slash);
      await tester.sendKeyUpEvent(LogicalKeyboardKey.shiftLeft);
      await tester.pumpAndSettle();
      expect(find.byType(KeyboardShortcutsDialog), findsOneWidget);

      await tester.sendKeyEvent(LogicalKeyboardKey.escape);
      await tester.pumpAndSettle();
      expect(find.byType(KeyboardShortcutsDialog), findsNothing);

      // Ctrl+K -> Ask AI Copilot Dialog (without widget focus after modal closed)
      FocusManager.instance.primaryFocus?.unfocus();
      await tester.pump();
      await tester.sendKeyDownEvent(LogicalKeyboardKey.controlLeft);
      await tester.sendKeyEvent(LogicalKeyboardKey.keyK);
      await tester.sendKeyUpEvent(LogicalKeyboardKey.controlLeft);
      await tester.pumpAndSettle();
      expect(find.byType(AiCopilotDialog), findsOneWidget);

      await tester.sendKeyEvent(LogicalKeyboardKey.escape);
      await tester.pumpAndSettle();
      expect(find.byType(AiCopilotDialog), findsNothing);
    });

    testWidgets('?, /, and C single-key shortcuts do NOT fire while typing',
        (tester) async {
      tester.view.physicalSize = const Size(2400, 1400);
      tester.view.devicePixelRatio = 1.0;
      addTearDown(() {
        tester.view.resetPhysicalSize();
        tester.view.resetDevicePixelRatio();
      });

      final authNotifier = _FakeAuthNotifier();
      final textFocus = FocusNode();
      addTearDown(textFocus.dispose);

      await tester.pumpWidget(
        _buildScopedShell(
          authNotifier,
          overlay: Align(
            alignment: Alignment.bottomRight,
            child: SizedBox(
              width: 200,
              child: Material(
                child: TextField(focusNode: textFocus),
              ),
            ),
          ),
        ),
      );
      await tester.pumpAndSettle();

      textFocus.requestFocus();
      await tester.pump();
      expect(textFocus.hasFocus, isTrue);

      await tester.sendKeyDownEvent(LogicalKeyboardKey.shiftLeft);
      await tester.sendKeyEvent(LogicalKeyboardKey.slash);
      await tester.sendKeyUpEvent(LogicalKeyboardKey.shiftLeft);
      await tester.sendKeyEvent(LogicalKeyboardKey.slash);
      await tester.sendKeyEvent(LogicalKeyboardKey.keyC);
      await tester.pumpAndSettle();

      expect(find.byType(KeyboardShortcutsDialog), findsNothing);
      expect(authNotifier.switchCompanyCallCount, equals(0));
    });
  });
}
