import 'package:flutter/services.dart';
import 'package:material_ui/material_ui.dart';

import '../../app/theme/theme.dart';
import '../shortcuts/app_shortcuts.dart';
import '../shortcuts/enter_to_next_handler.dart';
import 'prefix_match_text.dart';

/// Searchable A->Z non-filtering dropdown / type-ahead field with:
/// - Alphabetical A->Z sorting (case-insensitive trimmed)
/// - Full list kept visible while typing (never hides non-matching items)
/// - Prefix-matching characters rendered normal ([FontWeight.w400]) and
///   remaining characters rendered bold ([FontWeight.w700])
/// - Automatic highlight jump & smooth scroll to first prefix match
/// - `ArrowUp` / `ArrowDown` stepping, `Enter` to select, `Esc` to close/clear
/// - Optional `+` Quick Add button (`Alt+C` shortcut) when [onAddNew] is set
class SearchableDropdownField<T extends Object> extends StatefulWidget {
  const SearchableDropdownField({
    super.key,
    required this.items,
    required this.value,
    required this.labelBuilder,
    required this.onChanged,
    required this.label,
    this.subtitleBuilder,
    this.filterPredicate,
    this.exactMatchResolver,
    this.onExactMatchSelected,
    this.hintText,
    this.enabled = true,
    this.allowClear = false,
    this.isDense = true,
    this.autofocus = false,
    this.showBorder = true,
    this.showDropdownArrow = true,
    this.focusNode,
    this.controller,
    this.onAddNew,
    this.addNewLabel = '+ Quick Add (Alt+C)',
    this.quickAddTooltip = 'Quick Add Account (Alt+C)',
    this.validator,
    this.emptySelectionLabel,
    this.onArrowUpWhenClosed,
    this.onArrowDownWhenClosed,
  });

  final List<T> items;
  final T? value;
  final String Function(T) labelBuilder;
  final String Function(T)? subtitleBuilder;
  final bool Function(T item, String query)? filterPredicate;
  final T? Function(String query)? exactMatchResolver;
  final ValueChanged<T>? onExactMatchSelected;
  final ValueChanged<T?> onChanged;
  final String label;
  final String? hintText;
  final bool enabled;
  final bool allowClear;
  final bool isDense;
  final bool autofocus;
  final bool showBorder;
  final bool showDropdownArrow;
  final FocusNode? focusNode;
  final TextEditingController? controller;
  final VoidCallback? onAddNew;
  final String addNewLabel;
  final String quickAddTooltip;
  final String? Function(T?)? validator;
  final String? emptySelectionLabel;
  final VoidCallback? onArrowUpWhenClosed;
  final VoidCallback? onArrowDownWhenClosed;

  @override
  State<SearchableDropdownField<T>> createState() =>
      _SearchableDropdownFieldState<T>();
}

class _SearchableDropdownFieldState<T extends Object>
    extends State<SearchableDropdownField<T>> {
  final LayerLink _layerLink = LayerLink();
  final GlobalKey _anchorKey = GlobalKey();
  final OverlayPortalController _overlayController = OverlayPortalController();
  final ScrollController _listScrollController = ScrollController();
  final Object _tapGroupId = Object();
  final FocusNode _quickAddFocusNode = FocusNode(
    skipTraversal: true,
    canRequestFocus: false,
  );
  final FocusNode _arrowFocusNode = FocusNode(
    skipTraversal: true,
    canRequestFocus: false,
  );
  final FocusNode _clearFocusNode = FocusNode(
    skipTraversal: true,
    canRequestFocus: false,
  );

  TextEditingController? _ownedController;
  FocusNode? _ownedFocus;
  FocusNode? _attachedExternalFocus;
  KeyEventResult Function(FocusNode, KeyEvent)? _prevExternalOnKeyEvent;
  int _highlightedIndex = 0;
  bool _hasTyped = false;
  bool _noPrefixMatch = false;
  bool _interactingWithPopup = false;
  bool _pendingAdvanceFocus = false;
  bool _suppressNextFieldSubmit = false;
  double _fieldWidth = 320;

  TextEditingController get _effectiveController =>
      widget.controller ?? (_ownedController ??= TextEditingController());

  FocusNode get _effectiveFocus {
    if (widget.focusNode != null) return widget.focusNode!;
    return _ownedFocus ??= FocusNode(onKeyEvent: _handleFieldKeyEvent);
  }

  KeyEventResult _handleExternalFocusKeyEvent(FocusNode node, KeyEvent event) {
    final res = _handleFieldKeyEvent(node, event);
    if (res != KeyEventResult.ignored) return res;
    return _prevExternalOnKeyEvent?.call(node, event) ?? KeyEventResult.ignored;
  }

  void _attachExternalKeyHandler() {
    final ext = widget.focusNode;
    if (ext == null || identical(_attachedExternalFocus, ext)) return;
    _detachExternalKeyHandler();
    _attachedExternalFocus = ext;
    _prevExternalOnKeyEvent = ext.onKeyEvent;
    ext.onKeyEvent = _handleExternalFocusKeyEvent;
  }

  void _detachExternalKeyHandler() {
    final ext = _attachedExternalFocus;
    if (ext == null) return;
    if (ext.onKeyEvent == _handleExternalFocusKeyEvent) {
      ext.onKeyEvent = _prevExternalOnKeyEvent;
    }
    _attachedExternalFocus = null;
    _prevExternalOnKeyEvent = null;
  }

  String _displayFor(T? value) {
    if (value == null) return widget.emptySelectionLabel ?? '';
    return widget.labelBuilder(value);
  }

  @override
  void initState() {
    super.initState();
    if (_effectiveController.text.isEmpty) {
      _effectiveController.text = _displayFor(widget.value);
    }
    _attachExternalKeyHandler();
    _effectiveFocus.addListener(_onFocusChange);
  }

  void _syncControllerText(String expected) {
    WidgetsBinding.instance.addPostFrameCallback((_) {
      if (!mounted) return;
      if (_effectiveFocus.hasFocus && _hasTyped) return;
      if (_effectiveController.text == expected) return;
      _effectiveController.value = TextEditingValue(
        text: expected,
        selection: TextSelection.collapsed(offset: expected.length),
      );
    });
  }

  double get _popupItemExtent => widget.subtitleBuilder != null ? 44.0 : 34.0;

  void _scrollToHighlighted({bool animate = false}) {
    WidgetsBinding.instance.addPostFrameCallback((_) {
      if (!mounted ||
          !_overlayController.isShowing ||
          !_listScrollController.hasClients) {
        return;
      }
      final pos = _listScrollController.position;
      final extent = _popupItemExtent;
      final target =
          (_highlightedIndex * extent -
                  (pos.viewportDimension / 2) +
                  (extent / 2))
              .clamp(0.0, pos.maxScrollExtent);
      if (animate) {
        _listScrollController.animateTo(
          target,
          duration: const Duration(milliseconds: 70),
          curve: Curves.easeOut,
        );
      } else {
        _listScrollController.jumpTo(target);
      }
    });
  }

  void _onFocusChange() {
    if (!_effectiveFocus.hasFocus) {
      if (_interactingWithPopup) return;
      _closeOverlay(restoreText: true, notifyState: true);
    } else if (!_hasTyped && _effectiveController.text.isNotEmpty) {
      _effectiveController.selection = TextSelection(
        baseOffset: 0,
        extentOffset: _effectiveController.text.length,
      );
    }
  }

  @override
  void didUpdateWidget(covariant SearchableDropdownField<T> oldWidget) {
    super.didUpdateWidget(oldWidget);
    if (widget.focusNode != oldWidget.focusNode) {
      oldWidget.focusNode?.removeListener(_onFocusChange);
      _ownedFocus?.removeListener(_onFocusChange);
      _detachExternalKeyHandler();
      _attachExternalKeyHandler();
      _effectiveFocus.addListener(_onFocusChange);
    }
    if (widget.value != oldWidget.value) {
      _hasTyped = false;
      _noPrefixMatch = false;
      _syncControllerText(_displayFor(widget.value));
    }
  }

  @override
  void dispose() {
    widget.focusNode?.removeListener(_onFocusChange);
    _ownedFocus?.removeListener(_onFocusChange);
    _detachExternalKeyHandler();
    _ownedFocus?.dispose();
    _ownedController?.dispose();
    _quickAddFocusNode.dispose();
    _arrowFocusNode.dispose();
    _clearFocusNode.dispose();
    _listScrollController.dispose();
    super.dispose();
  }

  /// Always keeps ALL items in deterministic A->Z order (never filters out items).
  List<T> _sortedOptions() {
    if (!widget.enabled) return const [];
    final sorted = List<T>.from(widget.items);
    sorted.sort(
      (a, b) => widget
          .labelBuilder(a)
          .trim()
          .toLowerCase()
          .compareTo(widget.labelBuilder(b).trim().toLowerCase()),
    );
    return sorted;
  }

  String get _activePrefix => _hasTyped ? _effectiveController.text.trim() : '';

  int _findBestMatchIndex(List<T> options, String rawQuery) {
    final q = rawQuery.trim().toLowerCase();
    if (q.isEmpty || options.isEmpty) {
      _noPrefixMatch = false;
      if (widget.value != null) {
        final curIdx = options.indexOf(widget.value!);
        if (curIdx >= 0) return curIdx;
      }
      return 0;
    }

    // 1. Exact prefix match on primary label
    for (var i = 0; i < options.length; i++) {
      if (widget.labelBuilder(options[i]).trim().toLowerCase().startsWith(q)) {
        _noPrefixMatch = false;
        return i;
      }
    }

    // 2. Fallback contains / predicate match so highlight still stays helpful
    for (var i = 0; i < options.length; i++) {
      final item = options[i];
      if (widget.filterPredicate != null && widget.filterPredicate!(item, q)) {
        _noPrefixMatch = false;
        return i;
      }
      if (widget.labelBuilder(item).toLowerCase().contains(q) ||
          (widget.subtitleBuilder != null &&
              widget.subtitleBuilder!(item).toLowerCase().contains(q))) {
        _noPrefixMatch = false;
        return i;
      }
    }

    _noPrefixMatch = true;
    return _highlightedIndex.clamp(0, options.length - 1);
  }

  void _openOverlay({bool resetHighlight = false}) {
    if (!widget.enabled || !mounted) return;
    final box = context.findRenderObject() as RenderBox?;
    if (box != null && box.hasSize) {
      _fieldWidth = box.size.width;
    }
    setState(() {
      final opts = _sortedOptions();
      if (opts.isEmpty) {
        _highlightedIndex = 0;
        _noPrefixMatch = false;
      } else if (resetHighlight) {
        _hasTyped = false;
        _noPrefixMatch = false;
        final curIdx = widget.value != null ? opts.indexOf(widget.value!) : 0;
        _highlightedIndex = curIdx >= 0 ? curIdx : 0;
      } else {
        _highlightedIndex = _findBestMatchIndex(opts, _activePrefix);
      }
    });
    if (!_overlayController.isShowing) {
      _overlayController.show();
    }
    _scrollToHighlighted();
  }

  void _closeOverlay({bool restoreText = false, bool notifyState = false}) {
    final wasShowing = _overlayController.isShowing;
    if (wasShowing) {
      _overlayController.hide();
    }
    _hasTyped = false;
    _noPrefixMatch = false;
    if (restoreText) {
      _syncControllerText(_displayFor(widget.value));
    }
    if (notifyState && wasShowing && mounted) {
      setState(() {});
    }
  }

  void _advanceFocusIfNeeded() {
    if (widget.onExactMatchSelected != null) return;
    if (_pendingAdvanceFocus) return;
    _pendingAdvanceFocus = true;
    WidgetsBinding.instance.addPostFrameCallback((_) {
      _pendingAdvanceFocus = false;
      if (mounted && _effectiveFocus.hasFocus) {
        _effectiveFocus.nextFocus();
      }
    });
  }

  void _markSuppressNextFieldSubmit() {
    _suppressNextFieldSubmit = true;
    WidgetsBinding.instance.addPostFrameCallback((_) {
      _suppressNextFieldSubmit = false;
    });
  }

  void _selectItem(T item) {
    _hasTyped = false;
    _noPrefixMatch = false;
    final text = widget.labelBuilder(item);
    _effectiveController.value = TextEditingValue(
      text: text,
      selection: TextSelection.collapsed(offset: text.length),
    );
    if (_overlayController.isShowing) {
      _overlayController.hide();
    }
    widget.onChanged(item);
    setState(() {});
  }

  void _triggerQuickAdd() {
    if (widget.onAddNew == null) return;
    _closeOverlay(restoreText: true, notifyState: true);
    WidgetsBinding.instance.addPostFrameCallback((_) {
      if (!mounted) return;
      widget.onAddNew!();
    });
  }

  KeyEventResult _handleFieldKeyEvent(FocusNode node, KeyEvent event) {
    if (event is! KeyDownEvent || !widget.enabled) {
      return KeyEventResult.ignored;
    }
    final key = event.logicalKey;

    if (widget.onAddNew != null &&
        isAltPressed() &&
        !isPrimaryModifierPressed() &&
        key == LogicalKeyboardKey.keyC) {
      _triggerQuickAdd();
      return KeyEventResult.handled;
    }

    if (key == LogicalKeyboardKey.escape) {
      if (_overlayController.isShowing) {
        setState(() => _closeOverlay(restoreText: true));
        return KeyEventResult.handled;
      }
      if (widget.value != null && widget.allowClear) {
        _hasTyped = false;
        _effectiveController.clear();
        widget.onChanged(null);
        setState(() {});
        return KeyEventResult.handled;
      }
      node.unfocus();
      return KeyEventResult.handled;
    }

    if (key == LogicalKeyboardKey.arrowDown) {
      if (!_overlayController.isShowing) {
        if (isAltPressed()) {
          _openOverlay(resetHighlight: true);
          return KeyEventResult.handled;
        }
        if (widget.value != null &&
            !_hasTyped &&
            widget.onArrowDownWhenClosed != null) {
          widget.onArrowDownWhenClosed!();
          return KeyEventResult.handled;
        }
        _openOverlay(resetHighlight: true);
        return KeyEventResult.handled;
      }
      final opts = _sortedOptions();
      if (opts.isNotEmpty) {
        setState(() {
          _highlightedIndex = (_highlightedIndex + 1).clamp(0, opts.length - 1);
        });
        _scrollToHighlighted(animate: true);
      }
      return KeyEventResult.handled;
    }

    if (key == LogicalKeyboardKey.arrowUp) {
      if (!_overlayController.isShowing) {
        if (widget.value != null &&
            !_hasTyped &&
            widget.onArrowUpWhenClosed != null) {
          widget.onArrowUpWhenClosed!();
          return KeyEventResult.handled;
        }
        _openOverlay(resetHighlight: true);
        return KeyEventResult.handled;
      }
      final opts = _sortedOptions();
      if (opts.isNotEmpty) {
        setState(() {
          _highlightedIndex = (_highlightedIndex - 1).clamp(0, opts.length - 1);
        });
        _scrollToHighlighted(animate: true);
      }
      return KeyEventResult.handled;
    }

    if (key == LogicalKeyboardKey.f4) {
      _openOverlay(resetHighlight: true);
      return KeyEventResult.handled;
    }

    if ((key == LogicalKeyboardKey.enter ||
            key == LogicalKeyboardKey.numpadEnter) &&
        !isPrimaryModifierPressed() &&
        !isAltPressed() &&
        !isShiftPressed()) {
      if (widget.exactMatchResolver != null) {
        final exact = widget.exactMatchResolver!(_effectiveController.text);
        if (exact != null) {
          _markSuppressNextFieldSubmit();
          if (widget.onExactMatchSelected != null) {
            _closeOverlay(restoreText: false, notifyState: true);
            widget.onExactMatchSelected!(exact);
          } else {
            _selectItem(exact);
            _advanceFocusIfNeeded();
          }
          return KeyEventResult.handled;
        }
      }
      if (_overlayController.isShowing) {
        final opts = _sortedOptions();
        if (opts.isNotEmpty) {
          _markSuppressNextFieldSubmit();
          final safeIdx = _highlightedIndex.clamp(0, opts.length - 1);
          _selectItem(opts[safeIdx]);
          _advanceFocusIfNeeded();
          return KeyEventResult.handled;
        }
        _markSuppressNextFieldSubmit();
        _closeOverlay(restoreText: true, notifyState: true);
        return KeyEventResult.handled;
      }
      if (widget.value == null &&
          (widget.emptySelectionLabel == null || _hasTyped)) {
        _markSuppressNextFieldSubmit();
        _openOverlay(resetHighlight: !_hasTyped);
        return KeyEventResult.handled;
      }
    }

    return KeyEventResult.ignored;
  }

  @override
  Widget build(BuildContext context) {
    return TapRegion(
      groupId: _tapGroupId,
      onTapOutside: (_) {
        if (_overlayController.isShowing) {
          setState(() => _closeOverlay(restoreText: true));
        }
      },
      child: OverlayPortal(
        controller: _overlayController,
        overlayChildBuilder: (overlayCtx) {
          final opts = _sortedOptions();
          final clampedHi = opts.isEmpty
              ? 0
              : _highlightedIndex.clamp(0, opts.length - 1);
          final anchor = _anchorKey.currentContext?.findRenderObject();
          final anchorBox = anchor is RenderBox ? anchor : null;
          final anchorTop = anchorBox?.localToGlobal(Offset.zero).dy ?? 0.0;
          final spaceBelow =
              MediaQuery.sizeOf(overlayCtx).height -
              anchorTop -
              (anchorBox?.size.height ?? 0);
          final spaceAbove = anchorTop;
          final flipUp = spaceBelow < 240.0 && spaceAbove > spaceBelow;
          return Positioned(
            width: _fieldWidth.clamp(240.0, 460.0),
            child: CompositedTransformFollower(
              link: _layerLink,
              showWhenUnlinked: false,
              targetAnchor: flipUp ? Alignment.topLeft : Alignment.bottomLeft,
              followerAnchor: flipUp ? Alignment.bottomLeft : Alignment.topLeft,
              offset: Offset(0, flipUp ? -4 : 4),
              child: TapRegion(
                groupId: _tapGroupId,
                child: ExcludeFocus(
                  child: Listener(
                    onPointerDown: (_) => _interactingWithPopup = true,
                    onPointerUp: (_) {
                      Future.microtask(() {
                        if (mounted) _interactingWithPopup = false;
                      });
                    },
                    onPointerCancel: (_) => _interactingWithPopup = false,
                    child: _SearchableOptionsPopup<T>(
                      options: opts,
                      highlightedIndex: clampedHi,
                      scrollController: _listScrollController,
                      itemExtent: _popupItemExtent,
                      typedPrefix: _activePrefix,
                      noPrefixMatch: _noPrefixMatch,
                      labelBuilder: widget.labelBuilder,
                      subtitleBuilder: widget.subtitleBuilder,
                      onSelected: (item) {
                        if (!_overlayController.isShowing) return;
                        _selectItem(item);
                      },
                      onAddNew: widget.onAddNew != null
                          ? _triggerQuickAdd
                          : null,
                      addNewLabel: widget.addNewLabel,
                    ),
                  ),
                ),
              ),
            ),
          );
        },
        child: CompositedTransformTarget(
          link: _layerLink,
          key: _anchorKey,
          child: EnterSubmitScope(
            enabled:
                _overlayController.isShowing ||
                (widget.value == null &&
                    (widget.emptySelectionLabel == null || _hasTyped)),
            child: TextFormField(
              controller: _effectiveController,
              focusNode: _effectiveFocus,
              enabled: widget.enabled,
              autofocus: widget.autofocus,
              decoration: InputDecoration(
                labelText: widget.label.isEmpty ? null : widget.label,
                hintText: widget.hintText ?? 'Type to search...',
                isDense: widget.isDense,
                border: widget.showBorder
                    ? const OutlineInputBorder()
                    : InputBorder.none,
                suffixIcon: Row(
                  mainAxisSize: MainAxisSize.min,
                  children: [
                    if (widget.allowClear &&
                        widget.value != null &&
                        widget.enabled)
                      ExcludeFocus(
                        child: IconButton(
                          focusNode: _clearFocusNode,
                          tooltip: 'Clear selection',
                          padding: EdgeInsets.zero,
                          constraints: const BoxConstraints(
                            minWidth: 26,
                            minHeight: 26,
                          ),
                          icon: const Icon(Icons.close, size: 15),
                          onPressed: () {
                            setState(() {
                              _hasTyped = false;
                              _noPrefixMatch = false;
                              _effectiveController.clear();
                            });
                            widget.onChanged(null);
                          },
                        ),
                      ),
                    if (widget.onAddNew != null && widget.enabled)
                      ExcludeFocus(
                        child: IconButton(
                          key: const Key('dropdown_quick_add_btn'),
                          focusNode: _quickAddFocusNode,
                          tooltip: widget.quickAddTooltip,
                          padding: EdgeInsets.zero,
                          constraints: const BoxConstraints(
                            minWidth: 28,
                            minHeight: 28,
                          ),
                          icon: const Icon(
                            Icons.add_circle_outline,
                            size: 18,
                            color: AppTheme.primaryBlue,
                          ),
                          onPressed: _triggerQuickAdd,
                        ),
                      ),
                    if (widget.showDropdownArrow)
                      ExcludeFocus(
                        child: IconButton(
                          focusNode: _arrowFocusNode,
                          tooltip: 'Show options',
                          padding: EdgeInsets.zero,
                          constraints: const BoxConstraints(
                            minWidth: 28,
                            minHeight: 28,
                          ),
                          icon: const Icon(Icons.arrow_drop_down, size: 20),
                          onPressed: widget.enabled
                              ? () {
                                  _effectiveFocus.requestFocus();
                                  if (_overlayController.isShowing) {
                                    setState(
                                      () => _closeOverlay(restoreText: true),
                                    );
                                  } else {
                                    _openOverlay(resetHighlight: true);
                                  }
                                }
                              : null,
                        ),
                      ),
                  ],
                ),
              ),
              onTap: () {
                if (!_overlayController.isShowing) {
                  _openOverlay(resetHighlight: !_hasTyped);
                }
              },
              onChanged: (raw) {
                final opts = _sortedOptions();
                setState(() {
                  _hasTyped = true;
                  _highlightedIndex = _findBestMatchIndex(opts, raw);
                });
                if (!_overlayController.isShowing) {
                  _openOverlay();
                } else {
                  _scrollToHighlighted();
                }
              },
              onEditingComplete: () {},
              onFieldSubmitted: (_) {
                if (_suppressNextFieldSubmit) {
                  _suppressNextFieldSubmit = false;
                  return;
                }
                if (widget.exactMatchResolver != null) {
                  final exact = widget.exactMatchResolver!(
                    _effectiveController.text,
                  );
                  if (exact != null) {
                    if (widget.onExactMatchSelected != null) {
                      _closeOverlay(restoreText: false, notifyState: true);
                      widget.onExactMatchSelected!(exact);
                    } else {
                      _selectItem(exact);
                      _advanceFocusIfNeeded();
                    }
                    return;
                  }
                }
                if (!_overlayController.isShowing &&
                    widget.value == null &&
                    !_hasTyped &&
                    widget.emptySelectionLabel == null) {
                  _openOverlay(resetHighlight: true);
                  return;
                }
                if (_overlayController.isShowing || _hasTyped) {
                  final opts = _sortedOptions();
                  if (opts.isNotEmpty) {
                    final safeIdx = _highlightedIndex.clamp(0, opts.length - 1);
                    _selectItem(opts[safeIdx]);
                    _advanceFocusIfNeeded();
                  }
                  return;
                }
                if (widget.value != null) {
                  _advanceFocusIfNeeded();
                }
              },
              validator: (_) => widget.validator != null
                  ? widget.validator!(widget.value)
                  : null,
            ),
          ),
        ),
      ),
    );
  }
}

class _SearchableOptionsPopup<T extends Object> extends StatelessWidget {
  const _SearchableOptionsPopup({
    required this.options,
    required this.highlightedIndex,
    required this.scrollController,
    required this.itemExtent,
    required this.typedPrefix,
    required this.noPrefixMatch,
    required this.labelBuilder,
    required this.onSelected,
    this.subtitleBuilder,
    this.onAddNew,
    required this.addNewLabel,
  });

  final List<T> options;
  final int highlightedIndex;
  final ScrollController scrollController;
  final double itemExtent;
  final String typedPrefix;
  final bool noPrefixMatch;
  final String Function(T) labelBuilder;
  final String Function(T)? subtitleBuilder;
  final void Function(T) onSelected;
  final VoidCallback? onAddNew;
  final String addNewLabel;

  @override
  Widget build(BuildContext context) {
    final theme = Theme.of(context);
    final colorScheme = theme.colorScheme;
    final isDark = theme.brightness == Brightness.dark;

    return Material(
      elevation: 6,
      shape: RoundedRectangleBorder(
        borderRadius: BorderRadius.circular(8),
        side: BorderSide(
          color: isDark ? AppTheme.darkBorder : colorScheme.outlineVariant,
        ),
      ),
      color: isDark ? colorScheme.surfaceContainerHigh : colorScheme.surface,
      child: ConstrainedBox(
        constraints: const BoxConstraints(maxWidth: 460, maxHeight: 320),
        child: Column(
          mainAxisSize: MainAxisSize.min,
          crossAxisAlignment: CrossAxisAlignment.stretch,
          children: [
            if (typedPrefix.isNotEmpty && noPrefixMatch)
              Container(
                padding: const EdgeInsets.symmetric(
                  horizontal: 12,
                  vertical: 6,
                ),
                color: AppTheme.statusWarning.withValues(alpha: 0.10),
                child: Text(
                  'No prefix match for "$typedPrefix" — showing all A→Z',
                  style: const TextStyle(
                    fontSize: 11.5,
                    fontWeight: FontWeight.w600,
                    color: AppTheme.statusWarning,
                  ),
                ),
              ),
            if (options.isEmpty && onAddNew == null)
              Padding(
                padding: const EdgeInsets.all(14),
                child: Text(
                  'No options available',
                  style: TextStyle(
                    fontSize: 13,
                    color: colorScheme.onSurfaceVariant,
                  ),
                ),
              )
            else
              Flexible(
                child: ListView.builder(
                  controller: scrollController,
                  itemExtent: itemExtent,
                  padding: EdgeInsets.zero,
                  shrinkWrap: true,
                  itemCount: options.length,
                  itemBuilder: (context, idx) {
                    final item = options[idx];
                    final isHighlighted = idx == highlightedIndex;
                    return _HighlightedOptionTile(
                      isHighlighted: isHighlighted,
                      title: labelBuilder(item),
                      typedPrefix: typedPrefix,
                      subtitle: subtitleBuilder != null
                          ? subtitleBuilder!(item)
                          : null,
                      onTap: () => onSelected(item),
                    );
                  },
                ),
              ),
            if (onAddNew != null)
              Column(
                mainAxisSize: MainAxisSize.min,
                children: [
                  const Divider(height: 1),
                  ListTile(
                    dense: true,
                    leading: const Icon(
                      Icons.add,
                      color: AppTheme.primaryBlue,
                      size: 18,
                    ),
                    title: Text(
                      addNewLabel,
                      style: const TextStyle(
                        fontWeight: FontWeight.w700,
                        color: AppTheme.primaryBlue,
                      ),
                    ),
                    onTap: onAddNew,
                  ),
                ],
              ),
          ],
        ),
      ),
    );
  }
}

class _HighlightedOptionTile extends StatelessWidget {
  const _HighlightedOptionTile({
    required this.isHighlighted,
    required this.title,
    required this.typedPrefix,
    this.subtitle,
    required this.onTap,
  });

  final bool isHighlighted;
  final String title;
  final String typedPrefix;
  final String? subtitle;
  final VoidCallback onTap;

  @override
  Widget build(BuildContext context) {
    if (isHighlighted) {
      WidgetsBinding.instance.addPostFrameCallback((_) {
        if (context.mounted) {
          Scrollable.ensureVisible(
            context,
            duration: const Duration(milliseconds: 60),
            alignmentPolicy: ScrollPositionAlignmentPolicy.keepVisibleAtEnd,
          );
        }
      });
    }
    return Container(
      decoration: BoxDecoration(
        border: Border(
          left: BorderSide(
            color: isHighlighted ? AppTheme.primaryBlue : Colors.transparent,
            width: 3,
          ),
        ),
      ),
      child: Material(
        color: isHighlighted
            ? AppTheme.primaryBlue.withValues(alpha: 0.12)
            : Colors.transparent,
        child: InkWell(
          onTap: onTap,
          child: ListTile(
            dense: true,
            title: PrefixMatchText(
              text: title,
              prefix: typedPrefix,
              unmatchedWeight: FontWeight.w400,
            ),
            subtitle: subtitle != null && subtitle!.isNotEmpty
                ? Text(
                    subtitle!,
                    style: TextStyle(
                      fontSize: 12,
                      color: Theme.of(context).colorScheme.onSurfaceVariant,
                    ),
                  )
                : null,
          ),
        ),
      ),
    );
  }
}
