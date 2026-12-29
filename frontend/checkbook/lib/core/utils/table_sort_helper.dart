/// Reusable sorting utilities for clickable `DataColumn(onSort: ...)` tables.
class TableSortHelper {
  const TableSortHelper._();

  static int compareStrings(String a, String b) =>
      a.trim().toLowerCase().compareTo(b.trim().toLowerCase());

  static int compareNums(num a, num b) => a.compareTo(b);

  static int compareDates(DateTime a, DateTime b) => a.compareTo(b);

  static int compareBools(bool a, bool b) =>
      (a ? 1 : 0).compareTo(b ? 1 : 0);

  /// Sorts a copy of [items] by [compare] according to [ascending].
  static List<T> sortedList<T>(
    Iterable<T> items, {
    required bool ascending,
    required int Function(T a, T b) compare,
  }) {
    final list = items.toList();
    list.sort((a, b) => ascending ? compare(a, b) : compare(b, a));
    return list;
  }
}
