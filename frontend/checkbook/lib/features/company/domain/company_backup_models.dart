enum CompanyRestoreMode {
  restoreAsNew(0),
  overwriteExisting(1);

  const CompanyRestoreMode(this.value);
  final int value;

  static CompanyRestoreMode fromJson(dynamic raw) {
    if (raw is num) {
      return raw.toInt() == overwriteExisting.value
          ? overwriteExisting
          : restoreAsNew;
    }
    final str = raw?.toString().trim().toLowerCase() ?? '';
    if (str == '1' || str == 'overwriteexisting') {
      return overwriteExisting;
    }
    return restoreAsNew;
  }
}

class CompanyRestoreResultDto {
  final int companyId;
  final String companyName;
  final CompanyRestoreMode mode;
  final int totalRecordsRestored;
  final Map<String, int> tableCounts;
  final DateTime restoredAtUtc;

  const CompanyRestoreResultDto({
    required this.companyId,
    required this.companyName,
    required this.mode,
    required this.totalRecordsRestored,
    required this.tableCounts,
    required this.restoredAtUtc,
  });

  factory CompanyRestoreResultDto.fromJson(Map<String, dynamic> json) {
    final rawCounts = json['tableCounts'];
    final counts = <String, int>{};
    if (rawCounts is Map) {
      for (final entry in rawCounts.entries) {
        final key = entry.key.toString();
        final val = entry.value;
        if (val is num) {
          counts[key] = val.toInt();
        } else if (val != null) {
          counts[key] = int.tryParse(val.toString()) ?? 0;
        }
      }
    }

    return CompanyRestoreResultDto(
      companyId: (json['companyId'] as num?)?.toInt() ?? 0,
      companyName: json['companyName'] as String? ?? '',
      mode: CompanyRestoreMode.fromJson(json['mode']),
      totalRecordsRestored: (json['totalRecordsRestored'] as num?)?.toInt() ?? 0,
      tableCounts: counts,
      restoredAtUtc:
          DateTime.tryParse(json['restoredAtUtc'] as String? ?? '') ??
              DateTime.now().toUtc(),
    );
  }
}
