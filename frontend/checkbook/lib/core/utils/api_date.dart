/// Formats a calendar [DateTime] as 'yyyy-MM-dd' using its calendar year,
/// month, and day without shifting to UTC (prevents IST -1 day shifts).
String formatApiDate(DateTime d) {
  final y = d.year.toString().padLeft(4, '0');
  final m = d.month.toString().padLeft(2, '0');
  final day = d.day.toString().padLeft(2, '0');
  return '$y-$m-$day';
}

/// Formats a pure calendar [DateTime] as UTC midnight ISO-8601
/// (`YYYY-MM-DDT00:00:00.000Z`) without shifting across local timezones.
String formatApiDateUtcMidnight(DateTime d) {
  return DateTime.utc(d.year, d.month, d.day).toIso8601String();
}
