class FinancialYearDto {
  final int id;
  final int? companyId;
  final String yearName;
  final DateTime startDate;
  final DateTime endDate;
  final bool isCurrent;
  final bool isClosed;
  final DateTime? lastLockedDate;

  const FinancialYearDto({
    required this.id,
    this.companyId,
    required this.yearName,
    required this.startDate,
    required this.endDate,
    required this.isCurrent,
    required this.isClosed,
    this.lastLockedDate,
  });

  factory FinancialYearDto.fromJson(Map<String, dynamic> json) {
    return FinancialYearDto(
      id: (json['id'] as num?)?.toInt() ?? 0,
      companyId: (json['companyId'] as num?)?.toInt(),
      yearName: json['yearName'] as String? ?? '',
      startDate: DateTime.tryParse(json['startDate'] as String? ?? '') ??
          DateTime.now(),
      endDate:
          DateTime.tryParse(json['endDate'] as String? ?? '') ?? DateTime.now(),
      isCurrent: json['isCurrent'] as bool? ?? false,
      isClosed: json['isClosed'] as bool? ?? false,
      lastLockedDate: json['lastLockedDate'] != null
          ? DateTime.tryParse(json['lastLockedDate'].toString())
          : null,
    );
  }
}

class FinancialYearCreateUpdateDto {
  final String yearName;
  final DateTime startDate;
  final DateTime endDate;
  final bool isCurrent;

  const FinancialYearCreateUpdateDto({
    required this.yearName,
    required this.startDate,
    required this.endDate,
    this.isCurrent = false,
  });

  Map<String, dynamic> toJson() => {
        'yearName': yearName,
        'startDate': DateTime.utc(startDate.year, startDate.month, startDate.day)
            .toIso8601String(),
        'endDate': DateTime.utc(endDate.year, endDate.month, endDate.day)
            .toIso8601String(),
        'isCurrent': isCurrent,
      };
}
