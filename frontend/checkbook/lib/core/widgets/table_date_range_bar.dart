import 'package:material_ui/material_ui.dart';
import 'smart_date_field.dart';

/// Compact From – To (`dd/MM/yyyy`) date range filter bar for transaction tables.
class TableDateRangeBar extends StatelessWidget {
  const TableDateRangeBar({
    super.key,
    required this.fromDate,
    required this.toDate,
    required this.onFromChanged,
    required this.onToChanged,
    required this.onClear,
  });

  final DateTime? fromDate;
  final DateTime? toDate;
  final ValueChanged<DateTime?> onFromChanged;
  final ValueChanged<DateTime?> onToChanged;
  final VoidCallback onClear;

  static bool matchesRange(
    DateTime date,
    DateTime? from,
    DateTime? to,
  ) {
    final day = DateTime(date.year, date.month, date.day);
    if (from != null) {
      final f = DateTime(from.year, from.month, from.day);
      if (day.isBefore(f)) return false;
    }
    if (to != null) {
      final t = DateTime(to.year, to.month, to.day);
      if (day.isAfter(t)) return false;
    }
    return true;
  }

  @override
  Widget build(BuildContext context) {
    final hasAny = fromDate != null || toDate != null;
    return Wrap(
      spacing: 8,
      runSpacing: 6,
      crossAxisAlignment: WrapCrossAlignment.center,
      children: [
        SizedBox(
          width: 145,
          child: SmartDateField(
            label: 'From',
            hintText: 'dd/MM/yyyy',
            allowEmpty: true,
            value: fromDate,
            firstDate: DateTime(2020),
            lastDate: DateTime(2035),
            onChanged: onFromChanged,
          ),
        ),
        SizedBox(
          width: 145,
          child: SmartDateField(
            label: 'To',
            hintText: 'dd/MM/yyyy',
            allowEmpty: true,
            value: toDate,
            firstDate: DateTime(2020),
            lastDate: DateTime(2035),
            onChanged: onToChanged,
          ),
        ),
        if (hasAny)
          Tooltip(
            message: 'Clear date range',
            child: TextButton.icon(
              key: const Key('table_date_range_clear'),
              onPressed: onClear,
              icon: const Icon(Icons.clear, size: 15),
              label: const Text('Clear'),
            ),
          ),
      ],
    );
  }
}
