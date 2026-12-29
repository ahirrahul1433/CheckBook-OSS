import 'package:flutter/services.dart';
import 'package:material_ui/material_ui.dart';

/// Marks a subtree where pressing Enter should keep its native field/row
/// submission behavior (e.g. Sales invoice line-item grid auto-add-row,
/// Autocomplete option confirmation, or explicit search inputs) instead of
/// being intercepted by [EnterToNextHandler].
class EnterSubmitScope extends InheritedWidget {
  const EnterSubmitScope({
    super.key,
    this.enabled = true,
    required super.child,
  });

  final bool enabled;

  static bool isScoped(BuildContext context) {
    final scope =
        context.dependOnInheritedWidgetOfExactType<EnterSubmitScope>();
    return scope?.enabled ?? false;
  }

  @override
  bool updateShouldNotify(EnterSubmitScope oldWidget) =>
      enabled != oldWidget.enabled;
}

/// Global hardware keyboard handler that turns Enter into Tab (nextFocus)
/// and Shift+Enter into Shift+Tab (previousFocus) across editable text fields
/// and form controls (DropdownButton, DropdownButtonFormField, Checkbox, Switch, Radio).
class EnterToNextHandler {
  EnterToNextHandler._();

  static final EnterToNextHandler instance = EnterToNextHandler._();

  bool _installed = false;

  void install() {
    if (_installed) return;
    FocusManager.instance.addEarlyKeyEventHandler(_onEarlyKeyEvent);
    _installed = true;
  }

  void dispose() {
    if (!_installed) return;
    FocusManager.instance.removeEarlyKeyEventHandler(_onEarlyKeyEvent);
    _installed = false;
  }

  KeyEventResult _onEarlyKeyEvent(KeyEvent event) =>
      _onKeyEvent(event) ? KeyEventResult.handled : KeyEventResult.ignored;

  bool _onKeyEvent(KeyEvent event) {
    if (event is! KeyDownEvent) return false;

    final key = event.logicalKey;
    if (key != LogicalKeyboardKey.enter &&
        key != LogicalKeyboardKey.numpadEnter) {
      return false;
    }

    final pressed = HardwareKeyboard.instance.logicalKeysPressed;
    final ctrlOrMeta = pressed.contains(LogicalKeyboardKey.controlLeft) ||
        pressed.contains(LogicalKeyboardKey.controlRight) ||
        pressed.contains(LogicalKeyboardKey.metaLeft) ||
        pressed.contains(LogicalKeyboardKey.metaRight);
    final alt = pressed.contains(LogicalKeyboardKey.altLeft) ||
        pressed.contains(LogicalKeyboardKey.altRight);
    if (ctrlOrMeta || alt) return false;

    final primaryFocus = FocusManager.instance.primaryFocus;
    final ctx = primaryFocus?.context;
    if (primaryFocus == null || ctx == null) return false;

    final shift = pressed.contains(LogicalKeyboardKey.shiftLeft) ||
        pressed.contains(LogicalKeyboardKey.shiftRight);

    final editable = _findEditableText(ctx);
    if (editable == null) {
      // When selecting an item inside an open dropdown PopupRoute via Enter,
      // let Flutter confirm the selection and close the popup, then smoothly
      // advance focus to the next form field on the following frame.
      if (ModalRoute.of(ctx) is PopupRoute) {
        WidgetsBinding.instance.addPostFrameCallback((_) {
          final afterFocus = FocusManager.instance.primaryFocus;
          final afterCtx = afterFocus?.context;
          if (afterFocus != null &&
              afterCtx != null &&
              ModalRoute.of(afterCtx) is! PopupRoute &&
              _isNonEditableFormControl(afterCtx)) {
            if (shift) {
              afterFocus.previousFocus();
            } else {
              afterFocus.nextFocus();
            }
          }
        });
        return false;
      }
      if (EnterSubmitScope.isScoped(ctx)) return false;
      if (_isNonEditableFormControl(ctx)) {
        if (shift) {
          primaryFocus.previousFocus();
        } else {
          primaryFocus.nextFocus();
        }
        return true;
      }
      return false;
    }

    if (_shouldSkip(ctx, editable, shift: shift)) {
      return false;
    }

    if (shift) {
      primaryFocus.previousFocus();
    } else {
      primaryFocus.nextFocus();
    }
    return true;
  }

  bool _isNonEditableFormControl(BuildContext ctx) {
    bool isTargetControl(Widget w) {
      if (w is DropdownButton ||
          w is DropdownButtonFormField ||
          w is SegmentedButton ||
          w is Checkbox ||
          w is CheckboxListTile ||
          w is Switch ||
          w is SwitchListTile ||
          w is Radio ||
          w is RadioListTile) {
        return true;
      }
      final typeName = w.runtimeType.toString();
      return typeName.startsWith('DropdownButton') ||
          typeName.startsWith('_Dropdown') ||
          typeName.startsWith('DropdownMenu') ||
          typeName.startsWith('SegmentedButton') ||
          typeName.startsWith('Checkbox') ||
          typeName.startsWith('Switch') ||
          typeName.startsWith('Radio');
    }

    if (isTargetControl(ctx.widget)) return true;

    bool found = false;
    ctx.visitAncestorElements((el) {
      final w = el.widget;
      if (isTargetControl(w)) {
        found = true;
        return false;
      }
      if (w is Form || w is Dialog || w is Scaffold) {
        return false;
      }
      return true;
    });
    return found;
  }

  EditableText? _findEditableText(BuildContext ctx) {
    if (ctx.widget is EditableText) {
      return ctx.widget as EditableText;
    }
    final ancestor = ctx.findAncestorWidgetOfExactType<EditableText>();
    if (ancestor != null) return ancestor;

    EditableText? descendant;
    void visitor(Element element) {
      if (descendant != null) return;
      if (element.widget is EditableText) {
        descendant = element.widget as EditableText;
        return;
      }
      element.visitChildren(visitor);
    }

    if (ctx is Element) {
      ctx.visitChildren(visitor);
    }
    return descendant;
  }

  bool _shouldSkip(
    BuildContext ctx,
    EditableText editable, {
    required bool shift,
  }) {
    if (EnterSubmitScope.isScoped(ctx)) return true;

    final isMultiLine = editable.maxLines == null ||
        (editable.maxLines ?? 1) > 1 ||
        editable.keyboardType == TextInputType.multiline;
    if (!shift && isMultiLine) return true;

    if (!shift &&
        (editable.textInputAction == TextInputAction.done ||
            editable.textInputAction == TextInputAction.search ||
            editable.textInputAction == TextInputAction.send)) {
      return true;
    }

    bool insideAutocomplete = false;
    ctx.visitAncestorElements((el) {
      final typeName = el.widget.runtimeType.toString();
      if (typeName.startsWith('RawAutocomplete') ||
          typeName.startsWith('Autocomplete')) {
        insideAutocomplete = true;
        return false;
      }
      return true;
    });
    if (insideAutocomplete) return true;

    return false;
  }
}