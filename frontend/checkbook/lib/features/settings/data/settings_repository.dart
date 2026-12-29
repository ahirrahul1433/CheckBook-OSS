import 'dart:typed_data';

import 'package:dio/dio.dart';
import 'package:flutter_riverpod/flutter_riverpod.dart';

import '../../../core/network/api_error.dart';
import '../../../core/network/dio_client.dart';
import '../../auth/presentation/auth_notifier.dart';
import '../../printing/canvas_designer/canvas_layout_models.dart';

final settingsRepositoryProvider = Provider<SettingsRepository>((ref) {
  return SettingsRepository(ref.watch(dioProvider));
});

final auditLogsProvider = FutureProvider.autoDispose<List<AuditLogDto>>((
  ref,
) async {
  return ref.watch(settingsRepositoryProvider).getAuditLogs();
});

final auditEditLogsProvider = FutureProvider.autoDispose
    .family<List<AuditEditLogDto>, String?>((ref, entityType) async {
      return ref
          .watch(settingsRepositoryProvider)
          .getEditLogs(
            entityType: (entityType == null || entityType.isEmpty)
                ? null
                : entityType,
          );
    });

final numberingSeriesProvider =
    FutureProvider.autoDispose<List<NumberingSeriesDto>>((ref) async {
      return ref.watch(settingsRepositoryProvider).getNumberingSeries();
    });

final numberingHistoryProvider =
    FutureProvider.autoDispose<List<NumberingHistoryDto>>((ref) async {
      return ref.watch(settingsRepositoryProvider).getNumberingHistory();
    });

final printTemplateProvider = FutureProvider.autoDispose<BillPrintTemplateDto>((
  ref,
) async {
  final companyId = ref.watch(
    authNotifierProvider.select((s) => s.activeContext?.company.id),
  );
  if (companyId == null) {
    return BillPrintTemplateDto.createDefault();
  }
  return ref.watch(settingsRepositoryProvider).getPrintTemplate();
});

Future<BillPrintTemplateDto> readCompanyPrintTemplateSafe(WidgetRef ref) async {
  try {
    return await ref.read(printTemplateProvider.future);
  } catch (_) {
    return BillPrintTemplateDto.createDefault();
  }
}

class BillPrintTemplateDto {
  final String defaultPaperSize;
  final bool showLogo;
  final String? logoBase64;
  final bool useCustomTitle;
  final String customTaxInvoiceTitle;
  final String customBillOfSupplyTitle;
  final bool showGstin;
  final bool showGstColumns;
  final bool showPhone;
  final bool showEmail;
  final bool showHsn;
  final bool showBatchNo;
  final bool showExpiry;
  final bool showFreeQty;
  final bool showDiscount;
  final bool showMrp;
  final bool showCess;
  final bool showPreviousBalance;
  final bool showUpiQr;
  final bool showBankDetails;
  final String? bankName;
  final String? bankAccountNo;
  final String? bankIfsc;
  final String? bankBranch;
  final bool showAuthorizedSignatory;
  final String signatoryLabel;
  final bool showAmountInWords;
  final String? headerNote;
  final String? footerNote;
  final String? termsAndConditions;
  final String accentColorHex;
  final Map<String, CanvasPrintLayout>? canvasLayouts;

  const BillPrintTemplateDto({
    this.defaultPaperSize = 'A5',
    this.showLogo = false,
    this.logoBase64,
    this.useCustomTitle = false,
    this.customTaxInvoiceTitle = 'TAX INVOICE',
    this.customBillOfSupplyTitle = 'BILL OF SUPPLY',
    this.showGstin = true,
    this.showGstColumns = true,
    this.showPhone = true,
    this.showEmail = false,
    this.showHsn = true,
    this.showBatchNo = true,
    this.showExpiry = true,
    this.showFreeQty = true,
    this.showDiscount = false,
    this.showMrp = false,
    this.showCess = false,
    this.showPreviousBalance = true,
    this.showUpiQr = true,
    this.showBankDetails = false,
    this.bankName,
    this.bankAccountNo,
    this.bankIfsc,
    this.bankBranch,
    this.showAuthorizedSignatory = true,
    this.signatoryLabel = 'Authorised Signatory',
    this.showAmountInWords = true,
    this.headerNote,
    this.footerNote,
    this.termsAndConditions,
    this.accentColorHex = '#1E3A8A',
    this.canvasLayouts,
  });

  factory BillPrintTemplateDto.createDefault() => const BillPrintTemplateDto();

  BillPrintTemplateDto copyWith({
    String? defaultPaperSize,
    bool? showLogo,
    String? logoBase64,
    bool clearLogo = false,
    bool? useCustomTitle,
    String? customTaxInvoiceTitle,
    String? customBillOfSupplyTitle,
    bool? showGstin,
    bool? showGstColumns,
    bool? showPhone,
    bool? showEmail,
    bool? showHsn,
    bool? showBatchNo,
    bool? showExpiry,
    bool? showFreeQty,
    bool? showDiscount,
    bool? showMrp,
    bool? showCess,
    bool? showPreviousBalance,
    bool? showUpiQr,
    bool? showBankDetails,
    String? bankName,
    String? bankAccountNo,
    String? bankIfsc,
    String? bankBranch,
    bool? showAuthorizedSignatory,
    String? signatoryLabel,
    bool? showAmountInWords,
    String? headerNote,
    String? footerNote,
    String? termsAndConditions,
    String? accentColorHex,
    Map<String, CanvasPrintLayout>? canvasLayouts,
    bool clearCanvasLayouts = false,
  }) {
    return BillPrintTemplateDto(
      defaultPaperSize: defaultPaperSize ?? this.defaultPaperSize,
      showLogo: showLogo ?? this.showLogo,
      logoBase64: clearLogo ? null : (logoBase64 ?? this.logoBase64),
      useCustomTitle: useCustomTitle ?? this.useCustomTitle,
      customTaxInvoiceTitle:
          customTaxInvoiceTitle ?? this.customTaxInvoiceTitle,
      customBillOfSupplyTitle:
          customBillOfSupplyTitle ?? this.customBillOfSupplyTitle,
      showGstin: showGstin ?? this.showGstin,
      showGstColumns: showGstColumns ?? this.showGstColumns,
      showPhone: showPhone ?? this.showPhone,
      showEmail: showEmail ?? this.showEmail,
      showHsn: showHsn ?? this.showHsn,
      showBatchNo: showBatchNo ?? this.showBatchNo,
      showExpiry: showExpiry ?? this.showExpiry,
      showFreeQty: showFreeQty ?? this.showFreeQty,
      showDiscount: showDiscount ?? this.showDiscount,
      showMrp: showMrp ?? this.showMrp,
      showCess: showCess ?? this.showCess,
      showPreviousBalance: showPreviousBalance ?? this.showPreviousBalance,
      showUpiQr: showUpiQr ?? this.showUpiQr,
      showBankDetails: showBankDetails ?? this.showBankDetails,
      bankName: bankName ?? this.bankName,
      bankAccountNo: bankAccountNo ?? this.bankAccountNo,
      bankIfsc: bankIfsc ?? this.bankIfsc,
      bankBranch: bankBranch ?? this.bankBranch,
      showAuthorizedSignatory:
          showAuthorizedSignatory ?? this.showAuthorizedSignatory,
      signatoryLabel: signatoryLabel ?? this.signatoryLabel,
      showAmountInWords: showAmountInWords ?? this.showAmountInWords,
      headerNote: headerNote ?? this.headerNote,
      footerNote: footerNote ?? this.footerNote,
      termsAndConditions: termsAndConditions ?? this.termsAndConditions,
      accentColorHex: accentColorHex ?? this.accentColorHex,
      canvasLayouts: clearCanvasLayouts
          ? null
          : (canvasLayouts ?? this.canvasLayouts),
    );
  }

  factory BillPrintTemplateDto.fromJson(Map<String, dynamic> json) {
    Map<String, CanvasPrintLayout>? parsedCanvasLayouts;
    final rawCanvasMap = json['canvasLayouts'];
    if (rawCanvasMap is Map) {
      parsedCanvasLayouts = <String, CanvasPrintLayout>{};
      rawCanvasMap.forEach((key, value) {
        if (value is Map<String, dynamic>) {
          parsedCanvasLayouts![key.toString()] = CanvasPrintLayout.fromJson(
            value,
          );
        } else if (value is Map) {
          parsedCanvasLayouts![key.toString()] = CanvasPrintLayout.fromJson(
            value.map((k, v) => MapEntry(k.toString(), v)),
          );
        }
      });
      if (parsedCanvasLayouts.isEmpty) parsedCanvasLayouts = null;
    }

    return BillPrintTemplateDto(
      defaultPaperSize: json['defaultPaperSize'] as String? ?? 'A5',
      showLogo: json['showLogo'] as bool? ?? false,
      logoBase64: json['logoBase64'] as String?,
      useCustomTitle: json['useCustomTitle'] as bool? ?? false,
      customTaxInvoiceTitle:
          json['customTaxInvoiceTitle'] as String? ?? 'TAX INVOICE',
      customBillOfSupplyTitle:
          json['customBillOfSupplyTitle'] as String? ?? 'BILL OF SUPPLY',
      showGstin: json['showGstin'] as bool? ?? true,
      showGstColumns: json['showGstColumns'] as bool? ?? true,
      showPhone: json['showPhone'] as bool? ?? true,
      showEmail: json['showEmail'] as bool? ?? false,
      showHsn: json['showHsn'] as bool? ?? true,
      showBatchNo: json['showBatchNo'] as bool? ?? true,
      showExpiry: json['showExpiry'] as bool? ?? true,
      showFreeQty: json['showFreeQty'] as bool? ?? true,
      showDiscount: json['showDiscount'] as bool? ?? false,
      showMrp: json['showMrp'] as bool? ?? false,
      showCess: json['showCess'] as bool? ?? false,
      showPreviousBalance: json['showPreviousBalance'] as bool? ?? true,
      showUpiQr: json['showUpiQr'] as bool? ?? true,
      showBankDetails: json['showBankDetails'] as bool? ?? false,
      bankName: json['bankName'] as String?,
      bankAccountNo: json['bankAccountNo'] as String?,
      bankIfsc: json['bankIfsc'] as String?,
      bankBranch: json['bankBranch'] as String?,
      showAuthorizedSignatory: json['showAuthorizedSignatory'] as bool? ?? true,
      signatoryLabel:
          json['signatoryLabel'] as String? ?? 'Authorised Signatory',
      showAmountInWords: json['showAmountInWords'] as bool? ?? true,
      headerNote: json['headerNote'] as String?,
      footerNote: json['footerNote'] as String?,
      termsAndConditions: json['termsAndConditions'] as String?,
      accentColorHex: json['accentColorHex'] as String? ?? '#1E3A8A',
      canvasLayouts: parsedCanvasLayouts,
    );
  }

  Map<String, dynamic> toJson() => {
    'defaultPaperSize': defaultPaperSize,
    'showLogo': showLogo,
    'logoBase64': logoBase64,
    'useCustomTitle': useCustomTitle,
    'customTaxInvoiceTitle': customTaxInvoiceTitle,
    'customBillOfSupplyTitle': customBillOfSupplyTitle,
    'showGstin': showGstin,
    'showGstColumns': showGstColumns,
    'showPhone': showPhone,
    'showEmail': showEmail,
    'showHsn': showHsn,
    'showBatchNo': showBatchNo,
    'showExpiry': showExpiry,
    'showFreeQty': showFreeQty,
    'showDiscount': showDiscount,
    'showMrp': showMrp,
    'showCess': showCess,
    'showPreviousBalance': showPreviousBalance,
    'showUpiQr': showUpiQr,
    'showBankDetails': showBankDetails,
    'bankName': bankName,
    'bankAccountNo': bankAccountNo,
    'bankIfsc': bankIfsc,
    'bankBranch': bankBranch,
    'showAuthorizedSignatory': showAuthorizedSignatory,
    'signatoryLabel': signatoryLabel,
    'showAmountInWords': showAmountInWords,
    'headerNote': headerNote,
    'footerNote': footerNote,
    'termsAndConditions': termsAndConditions,
    'accentColorHex': accentColorHex,
    if (canvasLayouts != null && canvasLayouts!.isNotEmpty)
      'canvasLayouts': canvasLayouts!.map(
        (key, value) => MapEntry(key, value.toJson()),
      ),
  };
}

class NumberingSeriesDto {
  final String documentType;
  final String displayLabel;
  final String defaultPrefix;
  final String prefix;
  final String separator;
  final bool includeFinancialYear;
  final int paddingLength;
  final int startingNumber;
  final int lastNumber;
  final String previewNextNumber;
  final bool isMasterCode;

  const NumberingSeriesDto({
    required this.documentType,
    required this.displayLabel,
    required this.defaultPrefix,
    required this.prefix,
    required this.separator,
    required this.includeFinancialYear,
    required this.paddingLength,
    required this.startingNumber,
    required this.lastNumber,
    required this.previewNextNumber,
    required this.isMasterCode,
  });

  factory NumberingSeriesDto.fromJson(Map<String, dynamic> json) {
    final docType = json['documentType'] as String? ?? '';
    return NumberingSeriesDto(
      documentType: docType,
      displayLabel: json['displayLabel'] as String? ?? '',
      defaultPrefix: json['defaultPrefix'] as String? ?? '',
      prefix: json['prefix'] as String? ?? '',
      separator: json['separator'] as String? ?? '/',
      includeFinancialYear: json['includeFinancialYear'] as bool? ?? true,
      paddingLength: (json['paddingLength'] as num?)?.toInt() ?? 4,
      startingNumber: (json['startingNumber'] as num?)?.toInt() ?? 1,
      lastNumber: (json['lastNumber'] as num?)?.toInt() ?? 0,
      previewNextNumber:
          (json['formattedPreview'] as String?) ??
          (json['previewNextNumber'] as String?) ??
          '',
      isMasterCode:
          (json['isMasterCode'] as bool?) ??
          (docType == 'Product' || docType == 'Account'),
    );
  }
}

class NumberingHistoryDto {
  final int id;
  final DateTime timestamp;
  final String username;
  final String action;
  final String entityType;
  final String documentType;
  final String? oldValue;
  final String? newValue;
  final String? reason;

  const NumberingHistoryDto({
    required this.id,
    required this.timestamp,
    required this.username,
    required this.action,
    required this.entityType,
    required this.documentType,
    this.oldValue,
    this.newValue,
    this.reason,
  });

  factory NumberingHistoryDto.fromJson(Map<String, dynamic> json) {
    return NumberingHistoryDto(
      id: (json['id'] as num?)?.toInt() ?? 0,
      timestamp:
          DateTime.tryParse((json['timestamp'] ?? '').toString()) ??
          DateTime.now(),
      username: (json['username'] ?? 'System').toString(),
      action: (json['action'] ?? '').toString(),
      entityType: (json['entityType'] ?? '').toString(),
      documentType: (json['documentType'] ?? json['entityType'] ?? '')
          .toString(),
      oldValue: (json['oldValue'] ?? json['oldValues'])?.toString(),
      newValue: (json['newValue'] ?? json['newValues'])?.toString(),
      reason: json['reason']?.toString(),
    );
  }
}

class EditLogFieldDiffDto {
  final String fieldName;
  final String? oldValue;
  final String? newValue;

  const EditLogFieldDiffDto({
    required this.fieldName,
    this.oldValue,
    this.newValue,
  });

  factory EditLogFieldDiffDto.fromJson(Map<String, dynamic> json) {
    return EditLogFieldDiffDto(
      fieldName: (json['fieldName'] ?? '').toString(),
      oldValue: json['oldValue']?.toString(),
      newValue: json['newValue']?.toString(),
    );
  }
}

class AuditEditLogDto {
  final int id;
  final DateTime timestamp;
  final String username;
  final String action;
  final String entityType;
  final int entityId;
  final String? oldValues;
  final String? newValues;
  final List<EditLogFieldDiffDto> fieldDiffs;

  const AuditEditLogDto({
    required this.id,
    required this.timestamp,
    required this.username,
    required this.action,
    required this.entityType,
    required this.entityId,
    this.oldValues,
    this.newValues,
    this.fieldDiffs = const [],
  });

  factory AuditEditLogDto.fromJson(Map<String, dynamic> json) {
    return AuditEditLogDto(
      id: (json['id'] as num?)?.toInt() ?? 0,
      timestamp:
          DateTime.tryParse((json['timestamp'] ?? '').toString()) ??
          DateTime.now(),
      username: (json['username'] ?? 'System').toString(),
      action: (json['action'] ?? '').toString(),
      entityType: (json['entityType'] ?? '').toString(),
      entityId: (json['entityId'] as num?)?.toInt() ?? 0,
      oldValues: json['oldValues']?.toString(),
      newValues: json['newValues']?.toString(),
      fieldDiffs:
          (json['fieldDiffs'] as List<dynamic>?)
              ?.map(
                (e) => EditLogFieldDiffDto.fromJson(e as Map<String, dynamic>),
              )
              .toList() ??
          const [],
    );
  }
}

class AuditLogDto {
  final int id;
  final DateTime timestamp;
  final String userName;
  final String action;
  final String entityName;
  final String entityId;
  final String changes;
  final List<EditLogFieldDiffDto> fieldDiffs;

  const AuditLogDto({
    required this.id,
    required this.timestamp,
    required this.userName,
    required this.action,
    required this.entityName,
    required this.entityId,
    required this.changes,
    this.fieldDiffs = const [],
  });

  AuditEditLogDto toEditLogDto() => AuditEditLogDto(
    id: id,
    timestamp: timestamp,
    username: userName,
    action: action,
    entityType: entityName,
    entityId: int.tryParse(entityId) ?? 0,
    newValues: changes,
    fieldDiffs: fieldDiffs,
  );

  factory AuditLogDto.fromJson(Map<String, dynamic> json) {
    return AuditLogDto(
      id: (json['id'] as num?)?.toInt() ?? 0,
      timestamp:
          DateTime.tryParse(
            (json['timestamp'] ?? json['createdAt'] ?? '').toString(),
          ) ??
          DateTime.now(),
      userName:
          (json['userName'] ?? json['username'] ?? json['userId'] ?? 'System')
              .toString(),
      action: (json['action'] ?? '').toString(),
      entityName:
          (json['entityName'] ?? json['entityType'] ?? json['tableName'] ?? '')
              .toString(),
      entityId: (json['entityId'] ?? json['recordId'] ?? '').toString(),
      changes: (json['changes'] ?? json['newValues'] ?? '').toString(),
      fieldDiffs:
          (json['fieldDiffs'] as List<dynamic>?)
              ?.map(
                (e) => EditLogFieldDiffDto.fromJson(e as Map<String, dynamic>),
              )
              .toList() ??
          const [],
    );
  }
}

class CompanyBackupResult {
  final Uint8List bytes;
  final String fileName;

  const CompanyBackupResult({required this.bytes, required this.fileName});
}

class SettingsRepository {
  SettingsRepository(this._dio);

  final Dio _dio;

  Future<void> changePassword({
    required String currentPassword,
    required String newPassword,
  }) async {
    try {
      await _dio.post(
        'User/change-password',
        data: {'currentPassword': currentPassword, 'newPassword': newPassword},
      );
    } on DioException catch (e) {
      throw toApiException(e);
    }
  }

  Future<List<AuditLogDto>> getAuditLogs({
    int pageNumber = 1,
    int pageSize = 50,
  }) async {
    try {
      final res = await _dio.get(
        'audit/edit-log',
        queryParameters: {'page': pageNumber, 'pageSize': pageSize},
      );
      final list = res.data as List<dynamic>? ?? [];
      return list
          .map((e) => AuditLogDto.fromJson(e as Map<String, dynamic>))
          .toList();
    } on DioException catch (e) {
      throw toApiException(e);
    }
  }

  Future<List<AuditEditLogDto>> getEditLogs({
    String? entityType,
    String? username,
    int page = 1,
    int pageSize = 50,
  }) async {
    try {
      final res = await _dio.get(
        'audit/edit-log',
        queryParameters: {
          if (entityType != null && entityType.isNotEmpty)
            'entityType': entityType,
          if (username != null && username.isNotEmpty) 'username': username,
          'page': page,
          'pageSize': pageSize,
        },
      );
      final list = res.data as List<dynamic>? ?? [];
      return list
          .map((e) => AuditEditLogDto.fromJson(e as Map<String, dynamic>))
          .toList();
    } on DioException catch (e) {
      throw toApiException(e);
    }
  }

  Future<CompanyBackupResult> exportMcaEditLogExcel({
    String? entityType,
  }) async {
    try {
      final res = await _dio.get<List<int>>(
        'audit/edit-log/export-excel',
        queryParameters: {
          if (entityType != null && entityType.isNotEmpty)
            'entityType': entityType,
        },
        options: Options(responseType: ResponseType.bytes),
      );
      final disp = res.headers.value('content-disposition') ?? '';
      final match = RegExp(r'filename="?([^";]+)"?').firstMatch(disp);
      final fileName = match?.group(1) ?? 'MCA_Edit_Log.xlsx';
      return CompanyBackupResult(
        bytes: Uint8List.fromList(res.data ?? const []),
        fileName: fileName,
      );
    } on DioException catch (e) {
      throw toApiException(e);
    }
  }

  Future<CompanyBackupResult> downloadCompanyBackup() async {
    try {
      final res = await _dio.post<List<int>>(
        'Company/backup',
        options: Options(responseType: ResponseType.bytes),
      );
      final disp = res.headers.value('content-disposition') ?? '';
      final match = RegExp(r'filename="?([^";]+)"?').firstMatch(disp);
      final fileName =
          match?.group(1) ??
          'checkbook_backup_${DateTime.now().millisecondsSinceEpoch}.json';
      return CompanyBackupResult(
        bytes: Uint8List.fromList(res.data ?? const []),
        fileName: fileName,
      );
    } on DioException catch (e) {
      throw toApiException(e);
    }
  }

  Future<List<NumberingSeriesDto>> getNumberingSeries() async {
    try {
      final res = await _dio.get('settings/numbering');
      final list = res.data as List<dynamic>? ?? [];
      return list
          .map((e) => NumberingSeriesDto.fromJson(e as Map<String, dynamic>))
          .toList();
    } on DioException catch (e) {
      throw toApiException(e);
    }
  }

  Future<NumberingSeriesDto> updateNumberingSeries({
    required String documentType,
    required String prefix,
    required String separator,
    required bool includeFinancialYear,
    required int paddingLength,
    required int startingNumber,
  }) async {
    try {
      final res = await _dio.put(
        'settings/numbering/${Uri.encodeComponent(documentType)}',
        data: {
          'prefix': prefix,
          'separator': separator,
          'includeFinancialYear': includeFinancialYear,
          'paddingLength': paddingLength,
          'startingNumber': startingNumber,
        },
      );
      return NumberingSeriesDto.fromJson(res.data as Map<String, dynamic>);
    } on DioException catch (e) {
      throw toApiException(e);
    }
  }

  Future<List<NumberingHistoryDto>> getNumberingHistory({
    int limit = 50,
  }) async {
    try {
      final res = await _dio.get(
        'settings/numbering/history',
        queryParameters: {'limit': limit},
      );
      final list = res.data as List<dynamic>? ?? [];
      return list
          .map((e) => NumberingHistoryDto.fromJson(e as Map<String, dynamic>))
          .toList();
    } on DioException catch (e) {
      throw toApiException(e);
    }
  }

  Future<BillPrintTemplateDto> getPrintTemplate() async {
    try {
      final res = await _dio.get('settings/print-template');
      return BillPrintTemplateDto.fromJson(res.data as Map<String, dynamic>);
    } on DioException catch (e) {
      throw toApiException(e);
    }
  }

  Future<BillPrintTemplateDto> updatePrintTemplate(
    BillPrintTemplateDto dto,
  ) async {
    try {
      final res = await _dio.put('settings/print-template', data: dto.toJson());
      return BillPrintTemplateDto.fromJson(res.data as Map<String, dynamic>);
    } on DioException catch (e) {
      throw toApiException(e);
    }
  }

  Future<BillPrintTemplateDto> resetPrintTemplate() async {
    try {
      final res = await _dio.post('settings/print-template/reset');
      return BillPrintTemplateDto.fromJson(res.data as Map<String, dynamic>);
    } on DioException catch (e) {
      throw toApiException(e);
    }
  }
}
