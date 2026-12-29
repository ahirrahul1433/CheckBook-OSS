import 'package:material_ui/material_ui.dart';
import '../constants/indian_gst_states.dart';
import 'searchable_entity_dropdown.dart';

/// Unified Indian GST State + State Code searchable dropdown (`24 - Gujarat`).
/// Searchable by both 2-digit GST code (`24`) and state/UT name (`Gujarat`).
class IndianStateDropdown extends StatelessWidget {
  const IndianStateDropdown({
    super.key,
    required this.value,
    required this.onChanged,
    this.label = 'State & Code',
    this.hintText = 'Search state or code (e.g. 24)...',
    this.enabled = true,
    this.autofocus = false,
    this.allowClear = false,
    this.isDense = true,
    this.validator,
    this.focusNode,
  });

  final IndianGstState? value;
  final ValueChanged<IndianGstState?> onChanged;
  final String label;
  final String hintText;
  final bool enabled;
  final bool autofocus;
  final bool allowClear;
  final bool isDense;
  final String? Function(IndianGstState?)? validator;
  final FocusNode? focusNode;

  static IndianGstState? _resolveExact(String rawQuery) {
    final q = rawQuery.trim();
    if (q.isEmpty) return null;
    if (RegExp(r'^\d{2}$').hasMatch(q)) {
      return resolveIndianGstState(stateCode: q);
    }
    return resolveIndianGstState(stateName: q);
  }

  @override
  Widget build(BuildContext context) {
    return SearchableDropdownField<IndianGstState>(
      items: indianGstStates,
      value: value,
      label: label,
      hintText: hintText,
      enabled: enabled,
      autofocus: autofocus,
      allowClear: allowClear,
      isDense: isDense,
      focusNode: focusNode,
      labelBuilder: (s) => s.dropdownLabel,
      subtitleBuilder: (s) => s.notes.isNotEmpty ? s.notes : '',
      filterPredicate: (s, q) =>
          s.code.toLowerCase().contains(q) ||
          s.name.toLowerCase().contains(q) ||
          s.displayLabel.toLowerCase().contains(q),
      exactMatchResolver: _resolveExact,
      onChanged: onChanged,
      validator: validator,
    );
  }
}
