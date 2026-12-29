import 'dart:async';
import 'package:flutter/services.dart';
import 'package:material_ui/material_ui.dart';
import '../../app/theme/theme.dart';
import 'app_shortcuts.dart';
import 'keyboard_list_navigator.dart';

/// Direct Type-to-Find controller for transaction & master tables.
///
/// While focus is on a list view (not inside any text input), typing printable
/// characters builds an incremental prefix buffer that automatically jumps
/// [KeyboardListNavigationController] to the first matching row without hiding
/// other rows. Idle after 2.2 seconds or pressing `Esc` clears the buffer.
class TypeToFindController {
  TypeToFindController({
    this.idleResetDuration = const Duration(milliseconds: 2200),
  });

  final Duration idleResetDuration;
  String _buffer = '';
  bool _noMatch = false;
  Timer? _idleTimer;

  String get buffer => _buffer;
  bool get isActive => _buffer.isNotEmpty;
  bool get hasNoMatch => _noMatch;

  void clear({VoidCallback? onStateChanged}) {
    _idleTimer?.cancel();
    _idleTimer = null;
    if (_buffer.isEmpty && !_noMatch) return;
    _buffer = '';
    _noMatch = false;
    onStateChanged?.call();
  }

  void dispose() {
    _idleTimer?.cancel();
    _idleTimer = null;
  }

  void _scheduleReset(VoidCallback? onStateChanged) {
    _idleTimer?.cancel();
    _idleTimer = Timer(idleResetDuration, () {
      _buffer = '';
      _noMatch = false;
      onStateChanged?.call();
    });
  }

  String? _extractPrintableChar(KeyEvent event) {
    final ch = event.character;
    if (ch != null && ch.length == 1) {
      final code = ch.codeUnitAt(0);
      final isAlnum = (code >= 48 && code <= 57) ||
          (code >= 65 && code <= 90) ||
          (code >= 97 && code <= 122);
      final isPunct = ch == '-' || ch == '.' || ch == '/';
      if (isAlnum || isPunct) return ch;
      if (ch == ' ' && _buffer.isNotEmpty) return ch;
      return null;
    }

    // Fallback for headless WidgetTester.sendKeyEvent where character is null.
    final key = event.logicalKey;
    final keyId = key.keyId;
    if (keyId >= LogicalKeyboardKey.keyA.keyId &&
        keyId <= LogicalKeyboardKey.keyZ.keyId) {
      final idx = keyId - LogicalKeyboardKey.keyA.keyId;
      return String.fromCharCode(65 + idx);
    }
    if (keyId >= LogicalKeyboardKey.digit0.keyId &&
        keyId <= LogicalKeyboardKey.digit9.keyId) {
      final idx = keyId - LogicalKeyboardKey.digit0.keyId;
      return String.fromCharCode(48 + idx);
    }
    if (keyId >= LogicalKeyboardKey.numpad0.keyId &&
        keyId <= LogicalKeyboardKey.numpad9.keyId) {
      final idx = keyId - LogicalKeyboardKey.numpad0.keyId;
      return String.fromCharCode(48 + idx);
    }
    if (key == LogicalKeyboardKey.minus) return '-';
    if (key == LogicalKeyboardKey.period) return '.';
    if (key == LogicalKeyboardKey.space && _buffer.isNotEmpty) return ' ';
    return null;
  }

  bool handleKeyEvent<T>(
    KeyEvent event, {
    required List<T> items,
    required Iterable<String> Function(T item) candidates,
    required KeyboardListNavigationController nav,
    VoidCallback? onStateChanged,
  }) {
    if (event is! KeyDownEvent) return false;
    if (isPrimaryModifierPressed() || isAltPressed()) return false;
    if (KeyboardListNavigationController.focusedEditableText() != null ||
        isTextInputFocused()) {
      return false;
    }

    final key = event.logicalKey;
    if (key == LogicalKeyboardKey.escape && _buffer.isNotEmpty) {
      clear(onStateChanged: onStateChanged);
      return true;
    }

    if (key == LogicalKeyboardKey.backspace && _buffer.isNotEmpty) {
      _buffer = _buffer.substring(0, _buffer.length - 1);
      if (_buffer.isEmpty) {
        _noMatch = false;
        _idleTimer?.cancel();
      } else {
        _scheduleReset(onStateChanged);
        _jumpToMatch(
          items: items,
          candidates: candidates,
          nav: nav,
        );
      }
      onStateChanged?.call();
      return true;
    }

    final ch = _extractPrintableChar(event);
    if (ch == null) return false;

    _buffer = '$_buffer$ch';
    _scheduleReset(onStateChanged);
    _jumpToMatch(
      items: items,
      candidates: candidates,
      nav: nav,
    );
    onStateChanged?.call();
    return true;
  }

  void _jumpToMatch<T>({
    required List<T> items,
    required Iterable<String> Function(T item) candidates,
    required KeyboardListNavigationController nav,
  }) {
    if (items.isEmpty || _buffer.isEmpty) {
      _noMatch = false;
      return;
    }
    final prefix = _buffer.toLowerCase();
    for (var i = 0; i < items.length; i++) {
      for (final raw in candidates(items[i])) {
        if (raw.trim().toLowerCase().startsWith(prefix)) {
          _noMatch = false;
          nav.setSelectedIndex(i, itemCount: items.length);
          return;
        }
      }
    }
    _noMatch = true;
  }
}

/// Compact inline chip showing active [TypeToFindController] prefix buffer.
class TypeToFindChip extends StatelessWidget {
  const TypeToFindChip({
    super.key,
    required this.controller,
    required this.onClear,
  });

  final TypeToFindController controller;
  final VoidCallback onClear;

  @override
  Widget build(BuildContext context) {
    if (!controller.isActive) {
      return const SizedBox.shrink();
    }
    final noMatch = controller.hasNoMatch;
    final fg = noMatch ? AppTheme.statusWarning : AppTheme.primaryBlue;
    return Container(
      key: const Key('type_to_find_chip'),
      padding: const EdgeInsets.symmetric(horizontal: 10, vertical: 4),
      decoration: BoxDecoration(
        color: fg.withValues(alpha: 0.12),
        borderRadius: BorderRadius.circular(14),
        border: Border.all(color: fg.withValues(alpha: 0.45)),
      ),
      child: Row(
        mainAxisSize: MainAxisSize.min,
        children: [
          Icon(Icons.manage_search, size: 15, color: fg),
          const SizedBox(width: 6),
          Text(
            noMatch
                ? 'Jump: "${controller.buffer}" (no match)'
                : 'Jump: "${controller.buffer}"',
            style: TextStyle(
              fontSize: 12,
              fontWeight: FontWeight.w600,
              color: fg,
            ),
          ),
          const SizedBox(width: 4),
          InkWell(
            key: const Key('type_to_find_clear'),
            borderRadius: BorderRadius.circular(10),
            onTap: onClear,
            child: Padding(
              padding: const EdgeInsets.all(2),
              child: Icon(Icons.close, size: 13, color: fg),
            ),
          ),
        ],
      ),
    );
  }
}
