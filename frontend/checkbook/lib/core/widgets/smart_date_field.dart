import 'package:material_ui/material_ui.dart';
import 'package:flutter_riverpod/flutter_riverpod.dart';
import '../../features/auth/presentation/auth_notifier.dart';

enum SmartDateMode {
  standard,
  expiry,
}

class SmartDateParser {
  static const int minYear = 1990;
  static const int maxYear = 2100;

  static String formatDdMmYyyy(DateTime date) {
    final d = date.day.toString().padLeft(2, '0');
    final m = date.month.toString().padLeft(2, '0');
    final y = date.year.toString().padLeft(4, '0');
    return '$d/$m/$y';
  }

  static String formatMmYyyy(DateTime date) {
    final m = date.month.toString().padLeft(2, '0');
    final y = date.year.toString().padLeft(4, '0');
    return '$m/$y';
  }

  static bool isValidCalendarDate(int year, int month, int day) {
    if (year < minYear || year > maxYear) return false;
    if (month < 1 || month > 12) return false;
    if (day < 1 || day > 31) return false;
    final dt = DateTime(year, month, day);
    return dt.year == year && dt.month == month && dt.day == day;
  }

  static int expandTwoDigitYear(int yy) {
    return yy <= 79 ? 2000 + yy : 1900 + yy;
  }

  static int resolveYearForMonth(
    int month, {
    DateTime? fyStart,
    DateTime? fyEnd,
    DateTime? referenceNow,
  }) {
    if (fyStart != null && fyEnd != null) {
      final startNorm = DateTime(fyStart.year, fyStart.month, 1);
      final endNorm = DateTime(fyEnd.year, fyEnd.month, 1);

      final candidateStart = DateTime(fyStart.year, month, 1);
      if (!candidateStart.isBefore(startNorm) && !candidateStart.isAfter(endNorm)) {
        return fyStart.year;
      }

      final candidateEnd = DateTime(fyEnd.year, month, 1);
      if (!candidateEnd.isBefore(startNorm) && !candidateEnd.isAfter(endNorm)) {
        return fyEnd.year;
      }

      // Fallback for standard Apr-Mar boundaries if FY span differs
      if (fyStart.year != fyEnd.year) {
        return month >= fyStart.month ? fyStart.year : fyEnd.year;
      }
      return fyStart.year;
    }

    return (referenceNow ?? DateTime.now()).year;
  }

  /// Parses `MM/yyyy`, `M/yyyy`, `MM/yy`, or `MMyyyy` (when clearly month+4-digit year).
  /// Returns end-of-month [DateTime] if valid.
  static DateTime? tryParseExpiryMonthYear(String raw) {
    final trimmed = raw.trim();
    if (trimmed.isEmpty) return null;

    final slashMatch = RegExp(r'^(\d{1,2})[/\-](\d{2}|\d{4})$').firstMatch(trimmed);
    if (slashMatch != null) {
      final month = int.tryParse(slashMatch.group(1)!);
      final yearRaw = slashMatch.group(2)!;
      var year = int.tryParse(yearRaw);
      if (month == null || year == null) return null;
      if (yearRaw.length == 2) {
        year = expandTwoDigitYear(year);
      }
      if (month < 1 || month > 12 || year < minYear || year > maxYear) {
        return null;
      }
      return DateTime(year, month + 1, 0);
    }

    if (RegExp(r'^\d{6}$').hasMatch(trimmed)) {
      final month = int.tryParse(trimmed.substring(0, 2));
      final year = int.tryParse(trimmed.substring(2, 6));
      if (month != null &&
          year != null &&
          month >= 1 &&
          month <= 12 &&
          year >= minYear &&
          year <= maxYear) {
        return DateTime(year, month + 1, 0);
      }
    }

    return null;
  }

  static DateTime? parse({
    required String raw,
    SmartDateMode mode = SmartDateMode.standard,
    DateTime? fyStart,
    DateTime? fyEnd,
    DateTime? referenceNow,
  }) {
    final trimmed = raw.trim();
    if (trimmed.isEmpty) return null;

    if (mode == SmartDateMode.expiry) {
      final monthYear = tryParseExpiryMonthYear(trimmed);
      if (monthYear != null) return monthYear;
    }

    // 8 compact digits: ddMMyyyy (e.g. 05122026)
    if (RegExp(r'^\d{8}$').hasMatch(trimmed)) {
      final day = int.parse(trimmed.substring(0, 2));
      final month = int.parse(trimmed.substring(2, 4));
      final year = int.parse(trimmed.substring(4, 8));
      if (!isValidCalendarDate(year, month, day)) return null;
      return DateTime(year, month, day);
    }

    // 6 compact digits in standard mode: ddMMyy (e.g. 051226)
    if (mode == SmartDateMode.standard && RegExp(r'^\d{6}$').hasMatch(trimmed)) {
      final day = int.parse(trimmed.substring(0, 2));
      final month = int.parse(trimmed.substring(2, 4));
      final year = expandTwoDigitYear(int.parse(trimmed.substring(4, 6)));
      if (!isValidCalendarDate(year, month, day)) return null;
      return DateTime(year, month, day);
    }

    // Separated 3-part date: d/M/yyyy or d/M/yy (supports '/' or '-')
    final fullMatch = RegExp(r'^(\d{1,2})[/\-](\d{1,2})[/\-](\d{2}|\d{4})$').firstMatch(trimmed);
    if (fullMatch != null) {
      final day = int.tryParse(fullMatch.group(1)!);
      final month = int.tryParse(fullMatch.group(2)!);
      final yearStr = fullMatch.group(3)!;
      var year = int.tryParse(yearStr);
      if (day == null || month == null || year == null) return null;
      if (yearStr.length == 2) {
        year = expandTwoDigitYear(year);
      }
      if (!isValidCalendarDate(year, month, day)) return null;
      return DateTime(year, month, day);
    }

    // Short 2-part date in standard mode: d/M (e.g. 5/12 -> active FY year)
    if (mode == SmartDateMode.standard) {
      final shortMatch = RegExp(r'^(\d{1,2})[/\-](\d{1,2})$').firstMatch(trimmed);
      if (shortMatch != null) {
        final day = int.tryParse(shortMatch.group(1)!);
        final month = int.tryParse(shortMatch.group(2)!);
        if (day == null || month == null || month < 1 || month > 12) return null;
        final year = resolveYearForMonth(
          month,
          fyStart: fyStart,
          fyEnd: fyEnd,
          referenceNow: referenceNow,
        );
        if (!isValidCalendarDate(year, month, day)) return null;
        return DateTime(year, month, day);
      }
    }

    return null;
  }

  /// Auto-formats 8-digit `ddMMyyyy` immediately into `dd/MM/yyyy` if valid.
  static String? tryAutoFormatEightDigits(String raw) {
    final trimmed = raw.trim();
    if (!RegExp(r'^\d{8}$').hasMatch(trimmed)) return null;
    final day = int.parse(trimmed.substring(0, 2));
    final month = int.parse(trimmed.substring(2, 4));
    final year = int.parse(trimmed.substring(4, 8));
    if (!isValidCalendarDate(year, month, day)) return null;
    return formatDdMmYyyy(DateTime(year, month, day));
  }
}

class SmartDateField extends ConsumerStatefulWidget {
  const SmartDateField({
    super.key,
    required this.value,
    required this.onChanged,
    this.label = 'Date',
    this.hintText,
    this.mode = SmartDateMode.standard,
    this.allowEmpty = false,
    this.enabled = true,
    this.firstDate,
    this.lastDate,
    this.focusNode,
    this.textInputAction,
    this.onSubmitted,
    this.isDense = true,
    this.validator,
    this.showCalendarIcon = true,
    this.showBorder = true,
    this.useFormField = true,
  });

  final DateTime? value;
  final ValueChanged<DateTime?> onChanged;
  final String label;
  final String? hintText;
  final SmartDateMode mode;
  final bool allowEmpty;
  final bool enabled;
  final DateTime? firstDate;
  final DateTime? lastDate;
  final FocusNode? focusNode;
  final TextInputAction? textInputAction;
  final VoidCallback? onSubmitted;
  final bool isDense;
  final String? Function(DateTime?)? validator;
  final bool showCalendarIcon;
  final bool showBorder;
  final bool useFormField;

  @override
  ConsumerState<SmartDateField> createState() => _SmartDateFieldState();
}

class _SmartDateFieldState extends ConsumerState<SmartDateField> {
  late final TextEditingController _controller;
  late final FocusNode _internalFocus;
  final FocusNode _calendarFocusNode = FocusNode(
    skipTraversal: true,
    canRequestFocus: false,
  );
  bool _ownFocus = false;
  String? _inlineError;
  DateTime? _lastCommitted;

  FocusNode get _effectiveFocus => widget.focusNode ?? _internalFocus;

  @override
  void initState() {
    super.initState();
    _lastCommitted = widget.value;
    _controller = TextEditingController(
      text: widget.value != null
          ? SmartDateParser.formatDdMmYyyy(widget.value!)
          : '',
    );
    if (widget.focusNode == null) {
      _internalFocus = FocusNode();
      _ownFocus = true;
    } else {
      _internalFocus = FocusNode();
    }
    _effectiveFocus.addListener(_onFocusChange);
  }

  @override
  void didUpdateWidget(covariant SmartDateField oldWidget) {
    super.didUpdateWidget(oldWidget);
    if (widget.focusNode != oldWidget.focusNode) {
      final oldEffective = oldWidget.focusNode ?? _internalFocus;
      oldEffective.removeListener(_onFocusChange);
      _effectiveFocus.addListener(_onFocusChange);
    }

    if (widget.value != oldWidget.value && widget.value != _lastCommitted) {
      _lastCommitted = widget.value;
      final formatted = widget.value != null
          ? SmartDateParser.formatDdMmYyyy(widget.value!)
          : '';
      if (_controller.text != formatted) {
        WidgetsBinding.instance.addPostFrameCallback((_) {
          if (!mounted) return;
          if (_controller.text != formatted && widget.value == _lastCommitted) {
            _controller.value = TextEditingValue(
              text: formatted,
              selection: TextSelection.collapsed(offset: formatted.length),
            );
          }
        });
      }
      _inlineError = null;
    }
  }

  @override
  void dispose() {
    _effectiveFocus.removeListener(_onFocusChange);
    _calendarFocusNode.dispose();
    if (_ownFocus) {
      _internalFocus.dispose();
    } else {
      _internalFocus.dispose();
    }
    _controller.dispose();
    super.dispose();
  }

  ({DateTime? fyStart, DateTime? fyEnd}) _activeFyBounds() {
    try {
      final fy = ref.read(authNotifierProvider).activeContext?.financialYear;
      if (fy == null) return (fyStart: null, fyEnd: null);
      final start = DateTime.tryParse(fy['startDate']?.toString() ?? '');
      final end = DateTime.tryParse(fy['endDate']?.toString() ?? '');
      return (fyStart: start, fyEnd: end);
    } catch (_) {
      return (fyStart: null, fyEnd: null);
    }
  }

  void _onFocusChange() {
    if (!_effectiveFocus.hasFocus) {
      _commitAndFormat(normalizeText: true);
    }
  }

  String? _validateParsed(DateTime? parsed, String raw) {
    if (raw.trim().isEmpty) {
      if (widget.allowEmpty) return null;
      return 'Date is required (dd/MM/yyyy)';
    }
    if (parsed == null) {
      return widget.mode == SmartDateMode.expiry
          ? 'Invalid expiry (use MM/yyyy or dd/MM/yyyy)'
          : 'Invalid date (use dd/MM/yyyy)';
    }
    final min = widget.firstDate ?? DateTime(SmartDateParser.minYear, 1, 1);
    final max = widget.lastDate ?? DateTime(SmartDateParser.maxYear, 12, 31);
    final normalized = DateTime(parsed.year, parsed.month, parsed.day);
    final minNorm = DateTime(min.year, min.month, min.day);
    final maxNorm = DateTime(max.year, max.month, max.day);
    if (normalized.isBefore(minNorm) || normalized.isAfter(maxNorm)) {
      return 'Date must be between ${SmartDateParser.formatDdMmYyyy(minNorm)} and ${SmartDateParser.formatDdMmYyyy(maxNorm)}';
    }
    if (widget.validator != null) {
      return widget.validator!(parsed);
    }
    return null;
  }

  void _handleTextChanged(String text) {
    final autoFormatted = SmartDateParser.tryAutoFormatEightDigits(text);
    if (autoFormatted != null && autoFormatted != text) {
      _controller.value = TextEditingValue(
        text: autoFormatted,
        selection: TextSelection.collapsed(offset: autoFormatted.length),
      );
    }
    _commitAndFormat(normalizeText: false);
  }

  void _commitAndFormat({required bool normalizeText}) {
    final raw = _controller.text;
    final trimmed = raw.trim();

    if (trimmed.isEmpty) {
      setState(() {
        _inlineError = widget.allowEmpty ? null : 'Date is required (dd/MM/yyyy)';
      });
      if (widget.allowEmpty && _lastCommitted != null) {
        _lastCommitted = null;
        widget.onChanged(null);
      }
      return;
    }

    final bounds = _activeFyBounds();
    final parsed = SmartDateParser.parse(
      raw: trimmed,
      mode: widget.mode,
      fyStart: bounds.fyStart,
      fyEnd: bounds.fyEnd,
    );

    final err = _validateParsed(parsed, trimmed);
    if (err != null) {
      setState(() => _inlineError = err);
      return;
    }

    if (parsed != null) {
      if (normalizeText) {
        final keepMonthYear = widget.mode == SmartDateMode.expiry &&
            SmartDateParser.tryParseExpiryMonthYear(trimmed) != null;
        final formatted = keepMonthYear
            ? SmartDateParser.formatMmYyyy(parsed)
            : SmartDateParser.formatDdMmYyyy(parsed);
        if (_controller.text != formatted) {
          _controller.value = TextEditingValue(
            text: formatted,
            selection: TextSelection.collapsed(offset: formatted.length),
          );
        }
      }

      setState(() => _inlineError = null);
      if (_lastCommitted != parsed) {
        _lastCommitted = parsed;
        widget.onChanged(parsed);
      }
    }
  }

  Future<void> _openCalendarPicker() async {
    if (!widget.enabled) return;
    final now = DateTime.now();
    final first = widget.firstDate ?? DateTime(1990, 1, 1);
    final last = widget.lastDate ?? DateTime(2100, 12, 31);
    var initial = _lastCommitted ?? widget.value ?? now;
    if (initial.isBefore(first)) initial = first;
    if (initial.isAfter(last)) initial = last;

    final picked = await showDatePicker(
      context: context,
      initialDate: initial,
      firstDate: first,
      lastDate: last,
    );
    if (picked != null && mounted) {
      final normalized = DateTime(picked.year, picked.month, picked.day);
      final formatted = SmartDateParser.formatDdMmYyyy(normalized);
      _controller.value = TextEditingValue(
        text: formatted,
        selection: TextSelection.collapsed(offset: formatted.length),
      );
      setState(() => _inlineError = null);
      _lastCommitted = normalized;
      widget.onChanged(normalized);
    }
  }

  @override
  Widget build(BuildContext context) {
    final defaultHint = widget.mode == SmartDateMode.expiry
        ? 'MM/yyyy or dd/MM/yyyy'
        : 'dd/MM/yyyy';

    final decoration = InputDecoration(
      labelText: widget.label.isEmpty ? null : widget.label,
      hintText: widget.hintText ?? defaultHint,
      isDense: widget.isDense,
      contentPadding: widget.isDense
          ? const EdgeInsets.symmetric(horizontal: 10, vertical: 8)
          : null,
      errorText: _inlineError,
      errorMaxLines: 2,
      border: widget.showBorder ? const OutlineInputBorder() : InputBorder.none,
      suffixIcon: widget.showCalendarIcon
          ? ExcludeFocus(
              child: IconButton(
                focusNode: _calendarFocusNode,
                tooltip: 'Select from calendar',
                padding: EdgeInsets.zero,
                constraints: const BoxConstraints(minWidth: 28, minHeight: 28),
                icon: const Icon(Icons.calendar_today_outlined, size: 15),
                onPressed: widget.enabled ? _openCalendarPicker : null,
              ),
            )
          : null,
    );

    if (!widget.useFormField) {
      return TextField(
        controller: _controller,
        focusNode: _effectiveFocus,
        enabled: widget.enabled,
        keyboardType: TextInputType.datetime,
        textInputAction: widget.textInputAction ?? TextInputAction.next,
        onChanged: _handleTextChanged,
        onSubmitted: (_) {
          _commitAndFormat(normalizeText: true);
          widget.onSubmitted?.call();
        },
        decoration: decoration,
      );
    }

    return TextFormField(
      controller: _controller,
      focusNode: _effectiveFocus,
      enabled: widget.enabled,
      keyboardType: TextInputType.datetime,
      textInputAction: widget.textInputAction ?? TextInputAction.next,
      autovalidateMode: AutovalidateMode.onUserInteraction,
      onChanged: _handleTextChanged,
      onFieldSubmitted: (_) {
        _commitAndFormat(normalizeText: true);
        widget.onSubmitted?.call();
      },
      decoration: decoration,
      validator: (rawValue) {
        final txt = (rawValue ?? '').trim();
        if (txt.isEmpty) {
          return widget.allowEmpty ? null : 'Date is required (dd/MM/yyyy)';
        }
        final bounds = _activeFyBounds();
        final parsed = SmartDateParser.parse(
          raw: txt,
          mode: widget.mode,
          fyStart: bounds.fyStart,
          fyEnd: bounds.fyEnd,
        );
        return _validateParsed(parsed, txt);
      },
    );
  }
}
