import 'package:flutter/services.dart';
import 'package:material_ui/material_ui.dart';
import '../../app/theme/theme.dart';
import 'app_shortcuts.dart';

/// Shared keyboard list navigation controller for tables and vertical lists.
///
/// Supports `ArrowDown` / `ArrowUp`, `Home` / `End`, `Enter` (open/select),
/// `F2` (edit), and `Escape` (unfocus search / close / clear), with per-row
/// [GlobalKey] tracking and smooth [Scrollable.ensureVisible] auto-scrolling.
class KeyboardListNavigationController {
  KeyboardListNavigationController({int initialIndex = 0})
      : _selectedIndex = initialIndex;

  int _selectedIndex;
  bool _movingUp = false;
  final Map<int, GlobalKey> _rowKeys = <int, GlobalKey>{};
  int? _lastTapIndex;
  DateTime? _lastTapTime;

  int get selectedIndex => _selectedIndex;

  int clampedIndex(int itemCount) {
    if (itemCount <= 0) return 0;
    return _selectedIndex.clamp(0, itemCount - 1);
  }

  /// Returns a stable [GlobalKey] attached to the row widget at [index].
  GlobalKey keyForRow(int index) {
    return _rowKeys.putIfAbsent(index, () => GlobalKey());
  }

  void reset() {
    _selectedIndex = 0;
    _movingUp = false;
    _lastTapIndex = null;
    _lastTapTime = null;
  }

  void dispose() {
    _rowKeys.clear();
    _lastTapIndex = null;
    _lastTapTime = null;
  }

  /// Registers a tap on [index] and selects it without redundant scroll jumps.
  ///
  /// Returns `true` only when the same [index] is tapped twice within
  /// [threshold] (matching standard desktop double-click cadence), then resets
  /// tap tracking so a third click does not immediately re-trigger.
  bool registerTap(
    int index, {
    required int itemCount,
    bool scroll = false,
    Duration threshold = const Duration(milliseconds: 350),
  }) {
    setSelectedIndex(index, itemCount: itemCount, scroll: scroll);
    if (itemCount <= 0) {
      _lastTapIndex = null;
      _lastTapTime = null;
      return false;
    }
    final clamped = index.clamp(0, itemCount - 1);
    final now = DateTime.now();
    final isDoubleTap = _lastTapIndex == clamped &&
        _lastTapTime != null &&
        now.difference(_lastTapTime!) <= threshold;
    if (isDoubleTap) {
      _lastTapIndex = null;
      _lastTapTime = null;
      return true;
    }
    _lastTapIndex = clamped;
    _lastTapTime = now;
    return false;
  }

  void setSelectedIndex(
    int index, {
    required int itemCount,
    bool scroll = true,
  }) {
    if (itemCount <= 0) {
      _selectedIndex = 0;
      return;
    }
    final clamped = index.clamp(0, itemCount - 1);
    _movingUp = clamped < _selectedIndex;
    _selectedIndex = clamped;
    if (scroll) {
      ensureSelectedVisible();
    }
  }

  void ensureSelectedVisible() {
    final targetIndex = _selectedIndex;
    final movingUp = _movingUp;
    WidgetsBinding.instance.addPostFrameCallback((_) {
      final key = _rowKeys[targetIndex];
      final ctx = key?.currentContext;
      if (ctx == null || !ctx.mounted) return;
      Scrollable.ensureVisible(
        ctx,
        duration: const Duration(milliseconds: 90),
        curve: Curves.easeOut,
        alignmentPolicy: movingUp
            ? ScrollPositionAlignmentPolicy.keepVisibleAtStart
            : ScrollPositionAlignmentPolicy.keepVisibleAtEnd,
      );
    });
  }

  /// Inspects the currently focused [EditableText], if any (checks self & ancestors only).
  static EditableText? focusedEditableText() {
    final primaryFocus = FocusManager.instance.primaryFocus;
    final ctx = primaryFocus?.context;
    if (primaryFocus == null || ctx == null) return null;

    if (ctx.widget is EditableText) {
      return ctx.widget as EditableText;
    }
    return ctx.findAncestorWidgetOfExactType<EditableText>();
  }

  static bool isMultilineEditable(EditableText? editable) {
    if (editable == null) return false;
    return editable.maxLines == null ||
        (editable.maxLines ?? 1) > 1 ||
        editable.keyboardType == TextInputType.multiline;
  }

  /// Handles keyboard navigation events for a list or table while preserving
  /// normal text cursor keys and multiline editing in form inputs.
  bool handleKeyEvent(
    KeyEvent event, {
    required int itemCount,
    FocusNode? searchFocusNode,
    void Function(int index)? onOpenOrSelect,
    void Function(int index)? onEdit,
    VoidCallback? onEscape,
    VoidCallback? onStateChanged,
  }) {
    if (event is! KeyDownEvent) return false;

    final pressed = HardwareKeyboard.instance.logicalKeysPressed;
    final ctrlOrMeta = pressed.contains(LogicalKeyboardKey.controlLeft) ||
        pressed.contains(LogicalKeyboardKey.controlRight) ||
        pressed.contains(LogicalKeyboardKey.metaLeft) ||
        pressed.contains(LogicalKeyboardKey.metaRight);
    final alt = pressed.contains(LogicalKeyboardKey.altLeft) ||
        pressed.contains(LogicalKeyboardKey.altRight);
    if (ctrlOrMeta || alt) return false;

    final key = event.logicalKey;
    final editable = focusedEditableText();
    final typing = editable != null || isTextInputFocused();
    final multiline = isMultilineEditable(editable);
    final inSearch =
        typing && !multiline && (searchFocusNode?.hasFocus ?? false);

    // 1. Inside a normal form input (not search bar): preserve all cursor/enter keys.
    if (typing && !inSearch) {
      if (key == LogicalKeyboardKey.escape && onEscape != null) {
        onEscape();
        return true;
      }
      return false;
    }

    // 2. Inside single-line search bar above a list:
    //    - ArrowDown / ArrowUp step through list rows
    //    - Enter opens highlighted item
    //    - F2 edits highlighted item
    //    - Home / End / ArrowLeft / ArrowRight stay free for text cursor movement
    //    - Escape unfocuses search / runs onEscape
    if (inSearch) {
      if (key == LogicalKeyboardKey.escape) {
        searchFocusNode?.unfocus();
        onEscape?.call();
        return true;
      }
      if (itemCount <= 0) return false;

      if (key == LogicalKeyboardKey.arrowDown) {
        final cur = clampedIndex(itemCount);
        setSelectedIndex(cur + 1, itemCount: itemCount);
        onStateChanged?.call();
        return true;
      }
      if (key == LogicalKeyboardKey.arrowUp) {
        final cur = clampedIndex(itemCount);
        setSelectedIndex(cur - 1, itemCount: itemCount);
        onStateChanged?.call();
        return true;
      }
      if (key == LogicalKeyboardKey.f2 && onEdit != null) {
        onEdit(clampedIndex(itemCount));
        return true;
      }
      if ((key == LogicalKeyboardKey.enter ||
              key == LogicalKeyboardKey.numpadEnter) &&
          onOpenOrSelect != null) {
        onOpenOrSelect(clampedIndex(itemCount));
        return true;
      }
      return false;
    }

    // 3. List/page focus (not typing in any text field)
    if (key == LogicalKeyboardKey.escape && onEscape != null) {
      onEscape();
      return true;
    }

    if (itemCount <= 0) return false;

    if (key == LogicalKeyboardKey.arrowDown) {
      final cur = clampedIndex(itemCount);
      setSelectedIndex(cur + 1, itemCount: itemCount);
      onStateChanged?.call();
      return true;
    }
    if (key == LogicalKeyboardKey.arrowUp) {
      final cur = clampedIndex(itemCount);
      setSelectedIndex(cur - 1, itemCount: itemCount);
      onStateChanged?.call();
      return true;
    }
    if (key == LogicalKeyboardKey.home) {
      setSelectedIndex(0, itemCount: itemCount);
      onStateChanged?.call();
      return true;
    }
    if (key == LogicalKeyboardKey.end) {
      setSelectedIndex(itemCount - 1, itemCount: itemCount);
      onStateChanged?.call();
      return true;
    }
    if (key == LogicalKeyboardKey.f2 && onEdit != null) {
      onEdit(clampedIndex(itemCount));
      return true;
    }
    if ((key == LogicalKeyboardKey.enter ||
            key == LogicalKeyboardKey.numpadEnter) &&
        !isActionButtonFocused() &&
        onOpenOrSelect != null) {
      onOpenOrSelect(clampedIndex(itemCount));
      return true;
    }

    return false;
  }
}

/// Consistent row highlight color for keyboard-selected [DataTable] rows.
WidgetStateProperty<Color?> keyboardDataRowColor() {
  return WidgetStateProperty.resolveWith<Color?>((states) {
    if (states.contains(WidgetState.selected)) {
      return AppTheme.primaryBlue.withValues(alpha: 0.10);
    }
    return null;
  });
}

/// Wraps the first cell of a [DataRow] with a [GlobalKey] for auto-scrolling
/// and a crisp 3px left accent indicator when selected.
class KeyboardRowLeadCell extends StatelessWidget {
  const KeyboardRowLeadCell({
    super.key,
    required this.rowKey,
    required this.isSelected,
    required this.child,
  });

  final GlobalKey rowKey;
  final bool isSelected;
  final Widget child;

  @override
  Widget build(BuildContext context) {
    return Container(
      key: rowKey,
      padding: const EdgeInsets.only(left: 8),
      decoration: BoxDecoration(
        border: Border(
          left: BorderSide(
            color: isSelected ? AppTheme.primaryBlue : Colors.transparent,
            width: 3,
          ),
        ),
      ),
      child: child,
    );
  }
}

/// Option row wrapper for [RawAutocomplete] overlays that highlights the active
/// keyboard option and auto-scrolls it into view without jitter.
class KeyboardHighlightOptionTile extends StatefulWidget {
  const KeyboardHighlightOptionTile({
    super.key,
    required this.isHighlighted,
    required this.child,
  });

  final bool isHighlighted;
  final Widget child;

  @override
  State<KeyboardHighlightOptionTile> createState() =>
      _KeyboardHighlightOptionTileState();
}

class _KeyboardHighlightOptionTileState
    extends State<KeyboardHighlightOptionTile> {
  @override
  void initState() {
    super.initState();
    if (widget.isHighlighted) {
      _scrollIntoView();
    }
  }

  @override
  void didUpdateWidget(covariant KeyboardHighlightOptionTile oldWidget) {
    super.didUpdateWidget(oldWidget);
    if (widget.isHighlighted && !oldWidget.isHighlighted) {
      _scrollIntoView();
    }
  }

  void _scrollIntoView() {
    WidgetsBinding.instance.addPostFrameCallback((_) {
      if (!mounted) return;
      Scrollable.ensureVisible(
        context,
        alignment: 0.5,
        duration: Duration.zero,
      );
    });
  }

  @override
  Widget build(BuildContext context) {
    return Container(
      decoration: BoxDecoration(
        border: Border(
          left: BorderSide(
            color: widget.isHighlighted
                ? AppTheme.primaryBlue
                : Colors.transparent,
            width: 3,
          ),
        ),
      ),
      child: Material(
        color: widget.isHighlighted
            ? AppTheme.primaryBlue.withValues(alpha: 0.12)
            : Colors.transparent,
        child: widget.child,
      ),
    );
  }
}
