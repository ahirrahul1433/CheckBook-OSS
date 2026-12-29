/// Formats a numeric amount using Indian Lakh/Crore (2-2-3) grouping.
///
/// Examples:
/// - `formatInr(1234567.5)` -> `"₹12,34,567.50"`
/// - `formatInr(-100000)` -> `"-₹1,00,000.00"`
/// - `formatInr(0)` -> `"₹0.00"`
String formatInr(num value, {bool showSymbol = true, int decimals = 2}) {
  final safeDecimals = decimals < 0 ? 0 : decimals;
  final symbol = showSymbol ? '\u20b9' : '';

  if (value.isNaN || value.isInfinite) {
    final zeroDec = safeDecimals > 0 ? '.${'0' * safeDecimals}' : '';
    return '${symbol}0$zeroDec';
  }

  final fixed = value.abs().toStringAsFixed(safeDecimals);
  final dotIdx = fixed.indexOf('.');
  final intPart = dotIdx >= 0 ? fixed.substring(0, dotIdx) : fixed;
  final decPart = dotIdx >= 0 ? fixed.substring(dotIdx + 1) : '';

  final isZero =
      intPart.replaceAll('0', '').isEmpty && decPart.replaceAll('0', '').isEmpty;
  final sign = (value < 0 && !isZero) ? '-' : '';

  final String grouped;
  if (intPart.length <= 3) {
    grouped = intPart;
  } else {
    final lastThree = intPart.substring(intPart.length - 3);
    final rest = intPart.substring(0, intPart.length - 3);
    final buf = StringBuffer();
    for (int i = 0; i < rest.length; i++) {
      if (i > 0 && (rest.length - i) % 2 == 0) {
        buf.write(',');
      }
      buf.write(rest[i]);
    }
    grouped = '${buf.toString()},$lastThree';
  }

  final decSuffix = safeDecimals > 0 ? '.$decPart' : '';
  return '$sign$symbol$grouped$decSuffix';
}
