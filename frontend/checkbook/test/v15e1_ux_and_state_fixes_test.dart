import 'package:checkbook/app/theme/theme.dart';
import 'package:checkbook/core/constants/indian_gst_states.dart';
import 'package:checkbook/core/shortcuts/enter_to_next_handler.dart';
import 'package:checkbook/core/widgets/indian_state_dropdown.dart';
import 'package:checkbook/core/widgets/searchable_entity_dropdown.dart';
import 'package:checkbook/features/parties/domain/party_models.dart';
import 'package:checkbook/features/parties/presentation/party_providers.dart';
import 'package:checkbook/features/parties/presentation/quick_add_account_dialog.dart';
import 'package:flutter/services.dart';
import 'package:flutter_riverpod/flutter_riverpod.dart';
import 'package:flutter_test/flutter_test.dart';
import 'package:material_ui/material_ui.dart';

void main() {
  group('Indian GST States constant & resolver', () {
    test('indianGstStates contains all 39 codes (01..38 and 97)', () {
      expect(indianGstStates.length, 39);
      final codes = indianGstStates.map((s) => s.code).toSet();
      for (int i = 1; i <= 38; i++) {
        expect(codes, contains(i.toString().padLeft(2, '0')));
      }
      expect(codes, contains('97'));
    });

    test(
      'resolveIndianGstState resolves by code, name, legacy state-as-code, and GSTIN prefix',
      () {
        final byCode = resolveIndianGstState(stateCode: '24');
        expect(byCode?.code, '24');
        expect(byCode?.name, 'Gujarat');
        expect(byCode?.displayLabel, '24 - Gujarat');

        final byName = resolveIndianGstState(stateName: 'Gujarat');
        expect(byName?.code, '24');

        final legacyStateAsCode =
            resolveIndianGstState(stateCode: '', stateName: '24');
        expect(legacyStateAsCode?.code, '24');
        expect(legacyStateAsCode?.name, 'Gujarat');

        final byGstin =
            resolveIndianGstState(gstin: '27ABCDE1234F1Z5');
        expect(byGstin?.code, '27');
        expect(byGstin?.name, 'Maharashtra');
      },
    );
  });

  group('Quick Add Cash/Bank Crash Regression (#11)', () {
    testWidgets(
      'showQuickAddAccountDialog(cashBankOnly: true) opens and renders without UnsupportedError',
      (tester) async {
        await tester.pumpWidget(
          ProviderScope(
            overrides: [
              accountGroupsListProvider.overrideWith(
                (ref) async => const <AccountGroupDto>[],
              ),
            ],
            child: MaterialApp(
              theme: AppTheme.lightTheme,
              home: Builder(
                builder: (ctx) => Scaffold(
                  body: Center(
                    child: ElevatedButton(
                      onPressed: () => showQuickAddAccountDialog(
                        ctx,
                        defaultAccountGroup: 'Bank Accounts',
                        cashBankOnly: true,
                        title: 'Quick Add Cash / Bank Account',
                      ),
                      child: const Text('Open Cash/Bank Quick Add'),
                    ),
                  ),
                ),
              ),
            ),
          ),
        );
        await tester.pumpAndSettle();

        await tester.tap(find.text('Open Cash/Bank Quick Add'));
        await tester.pumpAndSettle();

        expect(tester.takeException(), isNull);
        expect(find.text('Quick Add Cash / Bank Account'), findsOneWidget);
        expect(find.text('Account / Firm Name *'), findsOneWidget);
        expect(find.text('Account Group *'), findsOneWidget);
      },
    );

    testWidgets(
      'showQuickAddAccountDialog for party shows IndianStateDropdown and syncs GSTIN prefix',
      (tester) async {
        await tester.pumpWidget(
          ProviderScope(
            overrides: [
              accountGroupsListProvider.overrideWith(
                (ref) async => const <AccountGroupDto>[],
              ),
            ],
            child: MaterialApp(
              theme: AppTheme.lightTheme,
              home: Builder(
                builder: (ctx) => Scaffold(
                  body: Center(
                    child: ElevatedButton(
                      onPressed: () => showQuickAddAccountDialog(
                        ctx,
                        defaultAccountGroup: 'Sundry Debtors',
                      ),
                      child: const Text('Open Party Quick Add'),
                    ),
                  ),
                ),
              ),
            ),
          ),
        );
        await tester.pumpAndSettle();

        await tester.tap(find.text('Open Party Quick Add'));
        await tester.pumpAndSettle();

        expect(find.byType(IndianStateDropdown), findsOneWidget);
        final stateField = tester.widget<TextFormField>(
          find.widgetWithText(TextFormField, 'State & Code'),
        );
        expect(stateField.controller?.text, '24 - Gujarat');

        await tester.enterText(
          find.widgetWithText(TextFormField, 'GSTIN (Optional)'),
          '27ABCDE1234F1Z5',
        );
        await tester.pumpAndSettle();

        expect(stateField.controller?.text, '27 - Maharashtra');
      },
    );
  });

  group('EnterToNextHandler Dropdowns, SegmentedButtons & Open Overlay (#1, #4, #5)', () {
    setUp(() {
      EnterToNextHandler.instance.install();
    });

    tearDown(() {
      EnterToNextHandler.instance.dispose();
    });

    testWidgets(
      'Enter advances focus from closed DropdownButtonFormField and SegmentedButton, and skips while SearchableDropdownField overlay is open',
      (tester) async {
        final dropdownFocus = FocusNode();
        final nextAfterSegFocus = FocusNode();
        final searchableFocus = FocusNode();
        String? selectedParty;
        String openingType = 'Dr';

        addTearDown(() {
          dropdownFocus.dispose();
          nextAfterSegFocus.dispose();
          searchableFocus.dispose();
        });

        await tester.pumpWidget(
          MaterialApp(
            theme: AppTheme.lightTheme,
            home: Scaffold(
              body: FocusTraversalGroup(
                policy: WidgetOrderTraversalPolicy(),
                child: Form(
                  child: Column(
                    children: [
                      DropdownButtonFormField<String>(
                        focusNode: dropdownFocus,
                        initialValue: 'Regular',
                        items: const [
                          DropdownMenuItem(
                              value: 'Regular', child: Text('Regular')),
                          DropdownMenuItem(
                              value: 'Unregistered',
                              child: Text('Unregistered')),
                        ],
                        onChanged: (_) {},
                      ),
                      StatefulBuilder(
                        builder: (ctx, setState) => SegmentedButton<String>(
                          segments: const [
                            ButtonSegment(value: 'Dr', label: Text('Dr')),
                            ButtonSegment(value: 'Cr', label: Text('Cr')),
                          ],
                          selected: {openingType},
                          onSelectionChanged: (s) =>
                              setState(() => openingType = s.first),
                        ),
                      ),
                      TextFormField(focusNode: nextAfterSegFocus),
                      StatefulBuilder(
                        builder: (ctx, setState) => SearchableDropdownField<String>(
                          focusNode: searchableFocus,
                          items: const ['Alpha Traders', 'Patel Agro'],
                          value: selectedParty,
                          label: 'Party',
                          labelBuilder: (s) => s,
                          onChanged: (v) => setState(() => selectedParty = v),
                        ),
                      ),
                    ],
                  ),
                ),
              ),
            ),
          ),
        );
        await tester.pumpAndSettle();

        // 1. Enter on closed DropdownButtonFormField -> advances to SegmentedButton
        dropdownFocus.requestFocus();
        await tester.pump();
        expect(dropdownFocus.hasFocus, isTrue);

        await tester.sendKeyEvent(LogicalKeyboardKey.enter);
        await tester.pump();
        expect(dropdownFocus.hasFocus, isFalse);
        expect(nextAfterSegFocus.hasFocus, isFalse);

        // Focus is now inside SegmentedButton ('Dr'); Enter advances to 'Cr', then to nextAfterSegFocus
        await tester.sendKeyEvent(LogicalKeyboardKey.enter);
        await tester.pump();
        expect(nextAfterSegFocus.hasFocus, isFalse);

        await tester.sendKeyEvent(LogicalKeyboardKey.enter);
        await tester.pump();
        expect(nextAfterSegFocus.hasFocus, isTrue);

        // 2. Open SearchableDropdownField overlay -> Enter selects highlighted item (not stolen by EnterToNextHandler)
        searchableFocus.requestFocus();
        await tester.pump();
        await tester.enterText(
          find.widgetWithText(TextFormField, 'Party'),
          'Patel',
        );
        await tester.pumpAndSettle();

        await tester.sendKeyEvent(LogicalKeyboardKey.enter);
        await tester.pumpAndSettle();
        expect(selectedParty, 'Patel Agro');
      },
    );
  });
}
