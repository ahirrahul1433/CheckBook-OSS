import 'package:checkbook/app/theme/theme.dart';
import 'package:checkbook/core/shortcuts/enter_to_next_handler.dart';
import 'package:checkbook/core/widgets/searchable_entity_dropdown.dart';
import 'package:checkbook/features/auth/domain/auth_models.dart';
import 'package:checkbook/features/auth/presentation/auth_notifier.dart';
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
        fullName: 'Test Admin',
        userName: 'admin',
        role: 'Admin',
      ),
      activeContext: CompanyContextResponse(
        company: AuthorizedCompany(id: 1, companyName: 'Test Co'),
        financialYear: {'id': 1, 'yearName': '2026-27'},
        accessMode: 'ReadWrite',
      ),
    );
  }

  @override
  Future<void> fetchAuthorizedCompanies() async {}
}

void main() {
  group('v1.5.2 SearchableDropdownField & Invoice GST % Enter Focus', () {
    setUp(() {
      EnterToNextHandler.instance.install();
    });

    tearDown(() {
      EnterToNextHandler.instance.dispose();
    });

    testWidgets(
      'External focusNode: Enter on unselected opens list; Enter on open list selects once and advances once; Enter on selected closed advances cleanly',
      (tester) async {
        final dropdownFocus = FocusNode();
        final secondFocus = FocusNode();
        final thirdFocus = FocusNode();
        String? selected;

        addTearDown(() {
          dropdownFocus.dispose();
          secondFocus.dispose();
          thirdFocus.dispose();
        });

        await tester.pumpWidget(
          MaterialApp(
            theme: AppTheme.lightTheme,
            home: Scaffold(
              body: FocusTraversalGroup(
                policy: WidgetOrderTraversalPolicy(),
                child: Column(
                  children: [
                    StatefulBuilder(
                      builder: (ctx, setState) =>
                          SearchableDropdownField<String>(
                            focusNode: dropdownFocus,
                            items: const [
                              'Alpha Traders',
                              'Butter Corp',
                              'Zenith Co',
                            ],
                            value: selected,
                            label: 'Customer *',
                            labelBuilder: (s) => s,
                            onChanged: (v) => setState(() => selected = v),
                          ),
                    ),
                    TextFormField(
                      focusNode: secondFocus,
                      decoration: const InputDecoration(
                        labelText: 'Second Field',
                      ),
                    ),
                    TextFormField(
                      focusNode: thirdFocus,
                      decoration: const InputDecoration(
                        labelText: 'Third Field',
                      ),
                    ),
                  ],
                ),
              ),
            ),
          ),
        );
        await tester.pumpAndSettle();

        // 1. Enter on empty, unselected closed dropdown -> opens overlay without jumping to secondFocus
        dropdownFocus.requestFocus();
        await tester.pump();
        expect(dropdownFocus.hasFocus, isTrue);

        await tester.sendKeyEvent(LogicalKeyboardKey.enter);
        await tester.pumpAndSettle();
        expect(find.text('Alpha Traders', findRichText: true), findsOneWidget);
        expect(dropdownFocus.hasFocus, isTrue);
        expect(secondFocus.hasFocus, isFalse);

        // 2. ArrowDown to 'Butter Corp', then Enter -> selects 'Butter Corp' and advances ONCE to secondFocus
        await tester.sendKeyEvent(LogicalKeyboardKey.arrowDown);
        await tester.pumpAndSettle();
        await tester.sendKeyEvent(LogicalKeyboardKey.enter);
        await tester.pumpAndSettle();

        expect(selected, 'Butter Corp');
        expect(secondFocus.hasFocus, isTrue);
        expect(thirdFocus.hasFocus, isFalse);

        // 3. Returning to closed dropdown that ALREADY HAS selected value -> Enter advances cleanly to secondFocus
        dropdownFocus.requestFocus();
        await tester.pump();
        expect(dropdownFocus.hasFocus, isTrue);

        await tester.sendKeyEvent(LogicalKeyboardKey.enter);
        await tester.pumpAndSettle();
        expect(selected, 'Butter Corp');
        expect(secondFocus.hasFocus, isTrue);
        expect(thirdFocus.hasFocus, isFalse);
      },
    );

    testWidgets(
      'Invoice GST % Enter adds Row 2 and focuses Row 2 Product * field (not Batch No)',
      (tester) async {
        tester.view.physicalSize = const Size(1600, 1000);
        tester.view.devicePixelRatio = 1.0;
        addTearDown(tester.view.reset);

        await tester.pumpWidget(
          ProviderScope(
            overrides: [
              authNotifierProvider.overrideWith(_TestAuthNotifier.new),
              partiesListProvider.overrideWith(
                (ref) async => const <PartyDto>[],
              ),
              productsListProvider.overrideWith(
                (ref) async => const <ProductDto>[],
              ),
              warehousesListProvider.overrideWith(
                (ref) async => const <WarehouseDto>[],
              ),
              invoicesListProvider.overrideWith(
                (ref) async => const <InvoiceDto>[],
              ),
            ],
            child: MaterialApp(
              theme: AppTheme.lightTheme,
              home: const Scaffold(
                body: InvoiceFormWorkspace(
                  isPurchase: false,
                  wrapInDialog: false,
                ),
              ),
            ),
          ),
        );
        await tester.pumpAndSettle();

        // Keep the original focus regression coverage with Batch visible.
        await tester.tap(find.text('Batch/Exp'));
        await tester.pumpAndSettle();

        // Tap Row 1 GST % field ('18')
        final gstField = find.widgetWithText(TextFormField, '18').first;
        await tester.ensureVisible(gstField);
        await tester.tap(gstField);
        await tester.pumpAndSettle();

        // Press hardware Enter on Row 1 GST %
        await tester.sendKeyEvent(LogicalKeyboardKey.enter);
        await tester.pumpAndSettle();

        // Row 2 added
        final productFields = find.widgetWithText(
          TextFormField,
          'Type name, code, or scan barcode...',
        );
        expect(productFields, findsNWidgets(2));

        // Focus must land squarely on Row 2's Product * field (NOT Batch No)
        final row2ProductEditable = find.descendant(
          of: productFields.at(1),
          matching: find.byType(EditableText),
        );
        final batchFields = find.widgetWithText(TextFormField, 'Batch');
        expect(batchFields, findsNWidgets(2));
        final row2BatchEditable = find.descendant(
          of: batchFields.at(1),
          matching: find.byType(EditableText),
        );

        final row2ProductFocusNode = tester
            .widget<EditableText>(row2ProductEditable)
            .focusNode;
        final row2BatchFocusNode = tester
            .widget<EditableText>(row2BatchEditable)
            .focusNode;

        expect(row2ProductFocusNode.hasPrimaryFocus, isTrue);
        expect(row2BatchFocusNode.hasPrimaryFocus, isFalse);
        expect(
          FocusManager.instance.primaryFocus,
          equals(row2ProductFocusNode),
        );
      },
    );
  });
}
