import 'package:checkbook/core/utils/api_date.dart';

class VoucherBulkImportRowDto {
  int rowNumber;
  DateTime? voucherDate;
  String rawDate;
  String voucherType;
  String fromAccountName;
  int? creditAccountId;
  String? creditAccountName;
  String toAccountName;
  int? debitAccountId;
  String? debitAccountName;
  double amount;
  String? instrumentNo;
  String? instrumentType;
  String? narration;
  int? financialYearId;
  bool isDuplicate;
  String? duplicateReason;
  String? validationError;
  bool selected;

  /// Non-account server-side error (such as Financial Year boundary),
  /// preserved when the user remaps unresolved accounts in preview.
  final String? serverDateOrTypeError;

  VoucherBulkImportRowDto({
    required this.rowNumber,
    this.voucherDate,
    this.rawDate = '',
    this.voucherType = 'Contra',
    this.fromAccountName = '',
    this.creditAccountId,
    this.creditAccountName,
    this.toAccountName = '',
    this.debitAccountId,
    this.debitAccountName,
    this.amount = 0,
    this.instrumentNo,
    this.instrumentType,
    this.narration,
    this.financialYearId,
    this.isDuplicate = false,
    this.duplicateReason,
    this.validationError,
    this.serverDateOrTypeError,
    bool? selected,
  }) : selected = selected ??
            (!isDuplicate &&
                (validationError == null || validationError.trim().isEmpty));

  bool get hasError =>
      validationError != null && validationError!.trim().isNotEmpty;

  String get statusLabel {
    if (hasError) return 'Error';
    if (isDuplicate) return 'Duplicate';
    return 'Valid';
  }

  static String? _extractNonAccountError(String? serverError) {
    if (serverError == null || serverError.trim().isEmpty) return null;
    final parts = serverError
        .split(';')
        .map((e) => e.trim())
        .where((e) => e.isNotEmpty)
        .where((e) {
      final lower = e.toLowerCase();
      return !lower.contains('from account') &&
          !lower.contains('to account') &&
          !lower.contains('debit and credit accounts cannot be the same');
    }).toList();
    return parts.isEmpty ? null : parts.join('; ');
  }

  factory VoucherBulkImportRowDto.fromJson(Map<String, dynamic> json) {
    final isDup = json['isDuplicate'] as bool? ?? false;
    final rawDateStr = json['rawDate'] as String? ?? '';
    final isoDate = json['voucherDate'] as String?;
    final parsedDate = isoDate != null ? DateTime.tryParse(isoDate) : null;
    final err = json['validationError'] as String?;

    return VoucherBulkImportRowDto(
      rowNumber: (json['rowNumber'] as num?)?.toInt() ?? 0,
      voucherDate: parsedDate,
      rawDate: rawDateStr,
      voucherType: json['voucherType'] as String? ?? 'Contra',
      fromAccountName: json['fromAccountName'] as String? ?? '',
      creditAccountId: (json['creditAccountId'] as num?)?.toInt(),
      creditAccountName: json['creditAccountName'] as String?,
      toAccountName: json['toAccountName'] as String? ?? '',
      debitAccountId: (json['debitAccountId'] as num?)?.toInt(),
      debitAccountName: json['debitAccountName'] as String?,
      amount: (json['amount'] as num?)?.toDouble() ?? 0,
      instrumentNo: json['instrumentNo'] as String?,
      instrumentType: json['instrumentType'] as String?,
      narration: json['narration'] as String?,
      financialYearId: (json['financialYearId'] as num?)?.toInt(),
      isDuplicate: isDup,
      duplicateReason: json['duplicateReason'] as String?,
      validationError: err,
      serverDateOrTypeError: _extractNonAccountError(err),
      selected: !isDup && (err == null || err.trim().isEmpty),
    );
  }

  Map<String, dynamic> toJson() => {
        'rowNumber': rowNumber,
        'voucherDate':
            voucherDate != null ? formatApiDateUtcMidnight(voucherDate!) : null,
        'rawDate': rawDate,
        'voucherType': voucherType,
        'fromAccountName': fromAccountName,
        'creditAccountId': creditAccountId,
        'creditAccountName': creditAccountName,
        'toAccountName': toAccountName,
        'debitAccountId': debitAccountId,
        'debitAccountName': debitAccountName,
        'amount': amount,
        'instrumentNo': instrumentNo,
        'instrumentType': instrumentType,
        'narration': narration,
        'financialYearId': financialYearId,
        'isDuplicate': isDuplicate,
        'duplicateReason': duplicateReason,
        'validationError': validationError,
        'selected': selected,
      };
}

class VoucherBulkParseResponseDto {
  final String detectedFormat;
  final String fileHash;
  final int totalRows;
  final int validRows;
  final int errorRows;
  final int duplicateRows;
  final double totalAmount;
  final List<VoucherBulkImportRowDto> rows;
  final List<String> warnings;

  const VoucherBulkParseResponseDto({
    required this.detectedFormat,
    required this.fileHash,
    required this.totalRows,
    required this.validRows,
    required this.errorRows,
    required this.duplicateRows,
    required this.totalAmount,
    required this.rows,
    required this.warnings,
  });

  factory VoucherBulkParseResponseDto.fromJson(Map<String, dynamic> json) {
    return VoucherBulkParseResponseDto(
      detectedFormat: json['detectedFormat'] as String? ?? '',
      fileHash: json['fileHash'] as String? ?? '',
      totalRows: (json['totalRows'] as num?)?.toInt() ?? 0,
      validRows: (json['validRows'] as num?)?.toInt() ?? 0,
      errorRows: (json['errorRows'] as num?)?.toInt() ?? 0,
      duplicateRows: (json['duplicateRows'] as num?)?.toInt() ?? 0,
      totalAmount: (json['totalAmount'] as num?)?.toDouble() ?? 0,
      rows: (json['rows'] as List<dynamic>?)
              ?.map((e) =>
                  VoucherBulkImportRowDto.fromJson(e as Map<String, dynamic>))
              .toList() ??
          <VoucherBulkImportRowDto>[],
      warnings: (json['warnings'] as List<dynamic>?)
              ?.map((e) => e.toString())
              .toList() ??
          <String>[],
    );
  }
}

class VoucherBulkCommitResponseDto {
  final int importedCount;
  final int postedCount;
  final int skippedCount;
  final int errorCount;
  final int? importBatchId;
  final List<int> createdVoucherIds;
  final List<String> createdVoucherNos;
  final List<String> errors;

  const VoucherBulkCommitResponseDto({
    required this.importedCount,
    required this.postedCount,
    required this.skippedCount,
    required this.errorCount,
    this.importBatchId,
    required this.createdVoucherIds,
    required this.createdVoucherNos,
    required this.errors,
  });

  factory VoucherBulkCommitResponseDto.fromJson(Map<String, dynamic> json) {
    return VoucherBulkCommitResponseDto(
      importedCount: (json['importedCount'] as num?)?.toInt() ?? 0,
      postedCount: (json['postedCount'] as num?)?.toInt() ?? 0,
      skippedCount: (json['skippedCount'] as num?)?.toInt() ?? 0,
      errorCount: (json['errorCount'] as num?)?.toInt() ?? 0,
      importBatchId: (json['importBatchId'] as num?)?.toInt(),
      createdVoucherIds: (json['createdVoucherIds'] as List<dynamic>?)
              ?.map((e) => (e as num).toInt())
              .toList() ??
          <int>[],
      createdVoucherNos: (json['createdVoucherNos'] as List<dynamic>?)
              ?.map((e) => e.toString())
              .toList() ??
          <String>[],
      errors: (json['errors'] as List<dynamic>?)
              ?.map((e) => e.toString())
              .toList() ??
          <String>[],
    );
  }
}
