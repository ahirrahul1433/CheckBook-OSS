import 'package:checkbook/core/shortcuts/app_shortcuts.dart';
import 'package:checkbook/core/shortcuts/keyboard_shortcuts_dialog.dart';
import 'package:flutter/services.dart';
import 'package:flutter_test/flutter_test.dart';
import 'package:material_ui/material_ui.dart';

void main() {
  group('AppShortcuts Registry', () {
    test('has zero duplicate key collisions in the same scope', () {
      final seen = <String, String>{};
      for (final def in AppShortcuts.all) {
        final compositeKey = '${def.scope}::${def.keysDisplay.toLowerCase()}';
        expect(
          seen.containsKey(compositeKey),
          isFalse,
          reason:
              'Duplicate shortcut "${def.keysDisplay}" in scope "${def.scope}": '
              '${seen[compositeKey]} vs ${def.id}',
        );
        seen[compositeKey] = def.id;
      }
    });
  });

  group('KeyboardShortcutsDialog', () {
    testWidgets('renders all categories and closes on Esc', (tester) async {
      await tester.pumpWidget(
        MaterialApp(
          home: Builder(
            builder: (context) => Scaffold(
              body: Center(
                child: ElevatedButton(
                  onPressed: () => showKeyboardShortcutsDialog(context),
                  child: const Text('Open Shortcuts'),
                ),
              ),
            ),
          ),
        ),
      );

      await tester.tap(find.text('Open Shortcuts'));
      await tester.pumpAndSettle();

      expect(find.byType(KeyboardShortcutsDialog), findsOneWidget);
      for (final category in AppShortcuts.categories) {
        expect(find.text(category.toUpperCase()), findsOneWidget);
      }

      // Press Escape to close
      await tester.sendKeyEvent(LogicalKeyboardKey.escape);
      await tester.pumpAndSettle();

      expect(find.byType(KeyboardShortcutsDialog), findsNothing);
    });
  });

  group('Text Input Guard (isTextInputFocused)', () {
    testWidgets('single-key shortcuts do not fire when a TextField has focus',
        (tester) async {
      bool singleKeyFired = false;
      final focusNode = FocusNode();

      await tester.pumpWidget(
        MaterialApp(
          home: Scaffold(
            body: Focus(
              onKeyEvent: (node, event) {
                if (event is KeyDownEvent &&
                    !isTextInputFocused() &&
                    event.logicalKey == LogicalKeyboardKey.keyC) {
                  singleKeyFired = true;
                  return KeyEventResult.handled;
                }
                return KeyEventResult.ignored;
              },
              child: TextField(focusNode: focusNode),
            ),
          ),
        ),
      );

      // Focus the TextField and send 'C'
      focusNode.requestFocus();
      await tester.pump();
      expect(isTextInputFocused(), isTrue);

      await tester.sendKeyEvent(LogicalKeyboardKey.keyC);
      await tester.pump();
      expect(singleKeyFired, isFalse);

      // Unfocus the TextField and send 'C'
      focusNode.unfocus();
      await tester.pump();
      expect(isTextInputFocused(), isFalse);
    });
  });

  group('ShortcutTooltip & Clean UI', () {
    testWidgets(
        'hover tooltip displays shortcut hint while visible button text stays clean',
        (tester) async {
      await tester.pumpWidget(
        MaterialApp(
          home: Scaffold(
            body: Center(
              child: ShortcutTooltip.fromId(
                shortcutId: 'global.ask_ai',
                fallbackLabel: 'Ask AI',
                child: ElevatedButton(
                  onPressed: () {},
                  child: const Text('Ask AI'),
                ),
              ),
            ),
          ),
        ),
      );

      // Visible button text is clean (no "(Ctrl+K)")
      expect(find.text('Ask AI'), findsOneWidget);
      expect(find.textContaining('(Ctrl'), findsNothing);
      expect(find.textContaining('(F3)'), findsNothing);

      // Tooltip contains the shortcut hint
      final tooltip = tester.widget<Tooltip>(find.byType(Tooltip));
      expect(tooltip.message, contains('Ctrl+K'));
    });
  });
}
