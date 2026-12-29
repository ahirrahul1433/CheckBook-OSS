import 'package:checkbook/core/utils/api_date.dart';

class FixedAssetDto {
  final int id;
  final int? companyId;
  final String assetName;
  final String assetBlock;
  final double depreciationRate;
  final DateTime purchaseDate;
  final double purchaseCost;
  final double accumulatedDepreciation;
  final double writtenDownValue;

  const FixedAssetDto({
    required this.id,
    this.companyId,
    required this.assetName,
    required this.assetBlock,
    required this.depreciationRate,
    required this.purchaseDate,
    required this.purchaseCost,
    required this.accumulatedDepreciation,
    required this.writtenDownValue,
  });

  factory FixedAssetDto.fromJson(Map<String, dynamic> json) {
    return FixedAssetDto(
      id: (json['id'] as num?)?.toInt() ?? 0,
      companyId: (json['companyId'] as num?)?.toInt(),
      assetName: json['assetName'] as String? ?? '',
      assetBlock: json['assetBlock'] as String? ?? 'PlantMachinery15',
      depreciationRate: (json['depreciationRate'] as num?)?.toDouble() ?? 15,
      purchaseDate:
          DateTime.tryParse(json['purchaseDate'] as String? ?? '') ??
              DateTime.now(),
      purchaseCost: (json['purchaseCost'] as num?)?.toDouble() ?? 0,
      accumulatedDepreciation:
          (json['accumulatedDepreciation'] as num?)?.toDouble() ?? 0,
      writtenDownValue: (json['writtenDownValue'] as num?)?.toDouble() ?? 0,
    );
  }
}

class FixedAssetCreateDto {
  final String assetName;
  final String assetBlock;
  final double? depreciationRate;
  final DateTime purchaseDate;
  final double purchaseCost;
  final bool postAccountingEntry;
  final int? paidFromAccountId;
  final int? financialYearId;

  const FixedAssetCreateDto({
    required this.assetName,
    required this.assetBlock,
    this.depreciationRate,
    required this.purchaseDate,
    required this.purchaseCost,
    this.postAccountingEntry = true,
    this.paidFromAccountId,
    this.financialYearId,
  });

  Map<String, dynamic> toJson() => {
        'assetName': assetName,
        'assetBlock': assetBlock,
        if (depreciationRate != null) 'depreciationRate': depreciationRate,
        'purchaseDate': formatApiDateUtcMidnight(purchaseDate),
        'purchaseCost': purchaseCost,
        'postAccountingEntry': postAccountingEntry,
        if (paidFromAccountId != null) 'paidFromAccountId': paidFromAccountId,
        if (financialYearId != null) 'financialYearId': financialYearId,
      };
}

class FixedAssetDepreciationLineDto {
  final int fixedAssetId;
  final String assetName;
  final String assetBlock;
  final DateTime purchaseDate;
  final double openingWdv;
  final double appliedRatePercent;
  final bool isHalfYearRate;
  final double depreciationAmount;
  final double closingWdv;

  const FixedAssetDepreciationLineDto({
    required this.fixedAssetId,
    required this.assetName,
    required this.assetBlock,
    required this.purchaseDate,
    required this.openingWdv,
    required this.appliedRatePercent,
    required this.isHalfYearRate,
    required this.depreciationAmount,
    required this.closingWdv,
  });

  factory FixedAssetDepreciationLineDto.fromJson(Map<String, dynamic> json) {
    return FixedAssetDepreciationLineDto(
      fixedAssetId: (json['fixedAssetId'] as num?)?.toInt() ?? 0,
      assetName: json['assetName'] as String? ?? '',
      assetBlock: json['assetBlock'] as String? ?? '',
      purchaseDate:
          DateTime.tryParse(json['purchaseDate'] as String? ?? '') ??
              DateTime.now(),
      openingWdv: (json['openingWdv'] as num?)?.toDouble() ?? 0,
      appliedRatePercent:
          (json['appliedRatePercent'] as num?)?.toDouble() ?? 0,
      isHalfYearRate: json['isHalfYearRate'] as bool? ?? false,
      depreciationAmount:
          (json['depreciationAmount'] as num?)?.toDouble() ?? 0,
      closingWdv: (json['closingWdv'] as num?)?.toDouble() ?? 0,
    );
  }
}

class DepreciationPostingResultDto {
  final int financialYearId;
  final String financialYearName;
  final int assetsProcessed;
  final double totalDepreciationPosted;
  final int? journalId;
  final String voucherNo;
  final List<FixedAssetDepreciationLineDto> lines;

  const DepreciationPostingResultDto({
    required this.financialYearId,
    required this.financialYearName,
    required this.assetsProcessed,
    required this.totalDepreciationPosted,
    this.journalId,
    required this.voucherNo,
    required this.lines,
  });

  factory DepreciationPostingResultDto.fromJson(Map<String, dynamic> json) {
    return DepreciationPostingResultDto(
      financialYearId: (json['financialYearId'] as num?)?.toInt() ?? 0,
      financialYearName: json['financialYearName'] as String? ?? '',
      assetsProcessed: (json['assetsProcessed'] as num?)?.toInt() ?? 0,
      totalDepreciationPosted:
          (json['totalDepreciationPosted'] as num?)?.toDouble() ?? 0,
      journalId: (json['journalId'] as num?)?.toInt(),
      voucherNo: json['voucherNo'] as String? ?? '',
      lines: (json['lines'] as List<dynamic>?)
              ?.map((e) => FixedAssetDepreciationLineDto.fromJson(
                  e as Map<String, dynamic>))
              .toList() ??
          const [],
    );
  }
}

class TaxCalendarItemDto {
  final String id;
  final String title;
  final String category;
  final String frequency;
  final DateTime dueDate;
  final int daysRemaining;
  final String status; // Overdue | DueSoon | Upcoming
  final double estimatedAmount;
  final String penaltyNote;
  final String description;

  const TaxCalendarItemDto({
    required this.id,
    required this.title,
    required this.category,
    required this.frequency,
    required this.dueDate,
    required this.daysRemaining,
    required this.status,
    required this.estimatedAmount,
    required this.penaltyNote,
    required this.description,
  });

  factory TaxCalendarItemDto.fromJson(Map<String, dynamic> json) {
    return TaxCalendarItemDto(
      id: json['id'] as String? ?? '',
      title: json['title'] as String? ?? '',
      category: json['category'] as String? ?? '',
      frequency: json['frequency'] as String? ?? '',
      dueDate:
          DateTime.tryParse(json['dueDate'] as String? ?? '') ?? DateTime.now(),
      daysRemaining: (json['daysRemaining'] as num?)?.toInt() ?? 0,
      status: json['status'] as String? ?? 'Upcoming',
      estimatedAmount: (json['estimatedAmount'] as num?)?.toDouble() ?? 0,
      penaltyNote: json['penaltyNote'] as String? ?? '',
      description: json['description'] as String? ?? '',
    );
  }
}

class TaxCalendarResponseDto {
  final int companyId;
  final String registrationType;
  final DateTime asOfDate;
  final List<TaxCalendarItemDto> items;

  const TaxCalendarResponseDto({
    required this.companyId,
    required this.registrationType,
    required this.asOfDate,
    required this.items,
  });

  factory TaxCalendarResponseDto.fromJson(Map<String, dynamic> json) {
    return TaxCalendarResponseDto(
      companyId: (json['companyId'] as num?)?.toInt() ?? 0,
      registrationType: json['registrationType'] as String? ?? 'Regular',
      asOfDate: DateTime.tryParse(json['asOfDate'] as String? ?? '') ??
          DateTime.now(),
      items: (json['items'] as List<dynamic>?)
              ?.map(
                  (e) => TaxCalendarItemDto.fromJson(e as Map<String, dynamic>))
              .toList() ??
          const [],
    );
  }
}

class GstPreFilingCheckDto {
  final String checkType;
  final String severity;
  final String title;
  final String message;
  final int affectedCount;
  final List<String> references;

  const GstPreFilingCheckDto({
    required this.checkType,
    required this.severity,
    required this.title,
    required this.message,
    required this.affectedCount,
    required this.references,
  });

  factory GstPreFilingCheckDto.fromJson(Map<String, dynamic> json) {
    return GstPreFilingCheckDto(
      checkType: json['checkType'] as String? ?? '',
      severity: json['severity'] as String? ?? 'Pass',
      title: json['title'] as String? ?? '',
      message: json['message'] as String? ?? '',
      affectedCount: (json['affectedCount'] as num?)?.toInt() ?? 0,
      references: (json['references'] as List<dynamic>?)
              ?.map((e) => e.toString())
              .toList() ??
          const [],
    );
  }
}

class GstBlockedItcFlagDto {
  final String sourceType;
  final int sourceId;
  final String documentNo;
  final DateTime documentDate;
  final String description;
  final String matchedKeyword;
  final double flaggedTaxAmount;

  const GstBlockedItcFlagDto({
    required this.sourceType,
    required this.sourceId,
    required this.documentNo,
    required this.documentDate,
    required this.description,
    required this.matchedKeyword,
    required this.flaggedTaxAmount,
  });

  factory GstBlockedItcFlagDto.fromJson(Map<String, dynamic> json) {
    return GstBlockedItcFlagDto(
      sourceType: json['sourceType'] as String? ?? '',
      sourceId: (json['sourceId'] as num?)?.toInt() ?? 0,
      documentNo: json['documentNo'] as String? ?? '',
      documentDate: DateTime.tryParse(json['documentDate'] as String? ?? '') ??
          DateTime.now(),
      description: json['description'] as String? ?? '',
      matchedKeyword: json['matchedKeyword'] as String? ?? '',
      flaggedTaxAmount: (json['flaggedTaxAmount'] as num?)?.toDouble() ?? 0,
    );
  }
}

class Rule88aAllocationRowDto {
  final String taxHead;
  final double outwardLiability;
  final double paidByIgst;
  final double paidByCgst;
  final double paidBySgst;
  final double cashPayablePmt06;
  final double closingItcCarryForward;

  const Rule88aAllocationRowDto({
    required this.taxHead,
    required this.outwardLiability,
    required this.paidByIgst,
    required this.paidByCgst,
    required this.paidBySgst,
    required this.cashPayablePmt06,
    required this.closingItcCarryForward,
  });

  factory Rule88aAllocationRowDto.fromJson(Map<String, dynamic> json) {
    return Rule88aAllocationRowDto(
      taxHead: json['taxHead'] as String? ?? '',
      outwardLiability: (json['outwardLiability'] as num?)?.toDouble() ?? 0,
      paidByIgst: (json['paidByIgst'] as num?)?.toDouble() ?? 0,
      paidByCgst: (json['paidByCgst'] as num?)?.toDouble() ?? 0,
      paidBySgst: (json['paidBySgst'] as num?)?.toDouble() ?? 0,
      cashPayablePmt06: (json['cashPayablePmt06'] as num?)?.toDouble() ?? 0,
      closingItcCarryForward:
          (json['closingItcCarryForward'] as num?)?.toDouble() ?? 0,
    );
  }
}

class Rule88aSetOffSummaryDto {
  final double outputIgst;
  final double outputCgst;
  final double outputSgst;
  final double inputIgst;
  final double inputCgst;
  final double inputSgst;
  final double blockedItc175Total;
  final double pmt06CashIgst;
  final double pmt06CashCgst;
  final double pmt06CashSgst;
  final double totalPmt06CashPayable;
  final double closingItcCarryForward;
  final List<Rule88aAllocationRowDto> rows;

  const Rule88aSetOffSummaryDto({
    required this.outputIgst,
    required this.outputCgst,
    required this.outputSgst,
    required this.inputIgst,
    required this.inputCgst,
    required this.inputSgst,
    required this.blockedItc175Total,
    required this.pmt06CashIgst,
    required this.pmt06CashCgst,
    required this.pmt06CashSgst,
    required this.totalPmt06CashPayable,
    required this.closingItcCarryForward,
    required this.rows,
  });

  factory Rule88aSetOffSummaryDto.fromJson(Map<String, dynamic> json) {
    return Rule88aSetOffSummaryDto(
      outputIgst: (json['outputIgst'] as num?)?.toDouble() ?? 0,
      outputCgst: (json['outputCgst'] as num?)?.toDouble() ?? 0,
      outputSgst: (json['outputSgst'] as num?)?.toDouble() ?? 0,
      inputIgst: (json['inputIgst'] as num?)?.toDouble() ?? 0,
      inputCgst: (json['inputCgst'] as num?)?.toDouble() ?? 0,
      inputSgst: (json['inputSgst'] as num?)?.toDouble() ?? 0,
      blockedItc175Total:
          (json['blockedItc17_5Total'] as num?)?.toDouble() ?? 0,
      pmt06CashIgst: (json['pmt06CashIgst'] as num?)?.toDouble() ?? 0,
      pmt06CashCgst: (json['pmt06CashCgst'] as num?)?.toDouble() ?? 0,
      pmt06CashSgst: (json['pmt06CashSgst'] as num?)?.toDouble() ?? 0,
      totalPmt06CashPayable:
          (json['totalPmt06CashPayable'] as num?)?.toDouble() ?? 0,
      closingItcCarryForward:
          (json['closingItcCarryForward'] as num?)?.toDouble() ?? 0,
      rows: (json['rows'] as List<dynamic>?)
              ?.map((e) =>
                  Rule88aAllocationRowDto.fromJson(e as Map<String, dynamic>))
              .toList() ??
          const [],
    );
  }
}

class GstWizardResponseDto {
  final int companyId;
  final int year;
  final int month;
  final String registrationType;
  final List<GstPreFilingCheckDto> preFilingChecks;
  final List<GstBlockedItcFlagDto> blockedItcFlags;
  final Rule88aSetOffSummaryDto rule88aSetOff;

  const GstWizardResponseDto({
    required this.companyId,
    required this.year,
    required this.month,
    required this.registrationType,
    required this.preFilingChecks,
    required this.blockedItcFlags,
    required this.rule88aSetOff,
  });

  factory GstWizardResponseDto.fromJson(Map<String, dynamic> json) {
    return GstWizardResponseDto(
      companyId: (json['companyId'] as num?)?.toInt() ?? 0,
      year: (json['year'] as num?)?.toInt() ?? DateTime.now().year,
      month: (json['month'] as num?)?.toInt() ?? DateTime.now().month,
      registrationType: json['registrationType'] as String? ?? 'Regular',
      preFilingChecks: (json['preFilingChecks'] as List<dynamic>?)
              ?.map((e) =>
                  GstPreFilingCheckDto.fromJson(e as Map<String, dynamic>))
              .toList() ??
          const [],
      blockedItcFlags: (json['blockedItcFlags'] as List<dynamic>?)
              ?.map((e) =>
                  GstBlockedItcFlagDto.fromJson(e as Map<String, dynamic>))
              .toList() ??
          const [],
      rule88aSetOff: Rule88aSetOffSummaryDto.fromJson(
          (json['rule88aSetOff'] as Map<String, dynamic>?) ?? const {}),
    );
  }
}

class NoticeAlertItemDto {
  final String section;
  final String severity;
  final String title;
  final DateTime date;
  final String partyOrAccountName;
  final double amount;
  final double threshold;
  final String documentNo;
  final String message;

  const NoticeAlertItemDto({
    required this.section,
    required this.severity,
    required this.title,
    required this.date,
    required this.partyOrAccountName,
    required this.amount,
    required this.threshold,
    required this.documentNo,
    required this.message,
  });

  factory NoticeAlertItemDto.fromJson(Map<String, dynamic> json) {
    return NoticeAlertItemDto(
      section: json['section'] as String? ?? '',
      severity: json['severity'] as String? ?? 'Warning',
      title: json['title'] as String? ?? '',
      date: DateTime.tryParse(json['date'] as String? ?? '') ?? DateTime.now(),
      partyOrAccountName: json['partyOrAccountName'] as String? ?? '',
      amount: (json['amount'] as num?)?.toDouble() ?? 0,
      threshold: (json['threshold'] as num?)?.toDouble() ?? 0,
      documentNo: json['documentNo'] as String? ?? '',
      message: json['message'] as String? ?? '',
    );
  }
}

class ThreeWayGstCheckDto {
  final int year;
  final int month;
  final double salesBooksGst;
  final double gstr1OutwardTax;
  final double gstr3bOutwardTax;
  final double variance;
  final String status;
  final String message;

  const ThreeWayGstCheckDto({
    required this.year,
    required this.month,
    required this.salesBooksGst,
    required this.gstr1OutwardTax,
    required this.gstr3bOutwardTax,
    required this.variance,
    required this.status,
    required this.message,
  });

  factory ThreeWayGstCheckDto.fromJson(Map<String, dynamic> json) {
    return ThreeWayGstCheckDto(
      year: (json['year'] as num?)?.toInt() ?? DateTime.now().year,
      month: (json['month'] as num?)?.toInt() ?? DateTime.now().month,
      salesBooksGst: (json['salesBooksGst'] as num?)?.toDouble() ?? 0,
      gstr1OutwardTax: (json['gstr1OutwardTax'] as num?)?.toDouble() ?? 0,
      gstr3bOutwardTax: (json['gstr3bOutwardTax'] as num?)?.toDouble() ?? 0,
      variance: (json['variance'] as num?)?.toDouble() ?? 0,
      status: json['status'] as String? ?? 'Safe',
      message: json['message'] as String? ?? '',
    );
  }
}

class NoticeShieldResponseDto {
  final int companyId;
  final DateTime fromDate;
  final DateTime toDate;
  final int criticalCount;
  final int warningCount;
  final List<NoticeAlertItemDto> alerts;
  final ThreeWayGstCheckDto threeWayGstCheck;

  const NoticeShieldResponseDto({
    required this.companyId,
    required this.fromDate,
    required this.toDate,
    required this.criticalCount,
    required this.warningCount,
    required this.alerts,
    required this.threeWayGstCheck,
  });

  factory NoticeShieldResponseDto.fromJson(Map<String, dynamic> json) {
    return NoticeShieldResponseDto(
      companyId: (json['companyId'] as num?)?.toInt() ?? 0,
      fromDate:
          DateTime.tryParse(json['fromDate'] as String? ?? '') ?? DateTime.now(),
      toDate:
          DateTime.tryParse(json['toDate'] as String? ?? '') ?? DateTime.now(),
      criticalCount: (json['criticalCount'] as num?)?.toInt() ?? 0,
      warningCount: (json['warningCount'] as num?)?.toInt() ?? 0,
      alerts: (json['alerts'] as List<dynamic>?)
              ?.map(
                  (e) => NoticeAlertItemDto.fromJson(e as Map<String, dynamic>))
              .toList() ??
          const [],
      threeWayGstCheck: ThreeWayGstCheckDto.fromJson(
          (json['threeWayGstCheck'] as Map<String, dynamic>?) ?? const {}),
    );
  }
}

class AdvanceTaxInstallmentDto {
  final String quarter;
  final DateTime dueDate;
  final double cumulativePercent;
  final double cumulativeTaxDue;
  final double installmentAmount;

  const AdvanceTaxInstallmentDto({
    required this.quarter,
    required this.dueDate,
    required this.cumulativePercent,
    required this.cumulativeTaxDue,
    required this.installmentAmount,
  });

  factory AdvanceTaxInstallmentDto.fromJson(Map<String, dynamic> json) {
    return AdvanceTaxInstallmentDto(
      quarter: json['quarter'] as String? ?? '',
      dueDate:
          DateTime.tryParse(json['dueDate'] as String? ?? '') ?? DateTime.now(),
      cumulativePercent: (json['cumulativePercent'] as num?)?.toDouble() ?? 0,
      cumulativeTaxDue: (json['cumulativeTaxDue'] as num?)?.toDouble() ?? 0,
      installmentAmount: (json['installmentAmount'] as num?)?.toDouble() ?? 0,
    );
  }
}

class IncomeTaxOptimizerResponseDto {
  final int companyId;
  final int financialYearId;
  final String financialYearName;
  final double totalTurnover;
  final double digitalBankTurnover;
  final double cashTurnover;
  final double cashSharePercent;
  final double bookNetProfit;
  final double presumptive44AdProfit;
  final bool is44AdEligible;
  final String? ineligibilityReason;
  final double deductions80C;
  final double deductions80D;
  final double taxRegularOldRegime;
  final double taxRegularNewRegime;
  final double tax44AdOldRegime;
  final double tax44AdNewRegime;
  final String recommendedStrategy;
  final double lowestTaxPayable;
  final double taxSavings;
  final List<AdvanceTaxInstallmentDto> advanceTaxSchedule;

  const IncomeTaxOptimizerResponseDto({
    required this.companyId,
    required this.financialYearId,
    required this.financialYearName,
    required this.totalTurnover,
    required this.digitalBankTurnover,
    required this.cashTurnover,
    required this.cashSharePercent,
    required this.bookNetProfit,
    required this.presumptive44AdProfit,
    required this.is44AdEligible,
    this.ineligibilityReason,
    required this.deductions80C,
    required this.deductions80D,
    required this.taxRegularOldRegime,
    required this.taxRegularNewRegime,
    required this.tax44AdOldRegime,
    required this.tax44AdNewRegime,
    required this.recommendedStrategy,
    required this.lowestTaxPayable,
    required this.taxSavings,
    required this.advanceTaxSchedule,
  });

  factory IncomeTaxOptimizerResponseDto.fromJson(Map<String, dynamic> json) {
    return IncomeTaxOptimizerResponseDto(
      companyId: (json['companyId'] as num?)?.toInt() ?? 0,
      financialYearId: (json['financialYearId'] as num?)?.toInt() ?? 0,
      financialYearName: json['financialYearName'] as String? ?? '',
      totalTurnover: (json['totalTurnover'] as num?)?.toDouble() ?? 0,
      digitalBankTurnover:
          (json['digitalBankTurnover'] as num?)?.toDouble() ?? 0,
      cashTurnover: (json['cashTurnover'] as num?)?.toDouble() ?? 0,
      cashSharePercent: (json['cashSharePercent'] as num?)?.toDouble() ?? 0,
      bookNetProfit: (json['bookNetProfit'] as num?)?.toDouble() ?? 0,
      presumptive44AdProfit:
          (json['presumptive44AdProfit'] as num?)?.toDouble() ?? 0,
      is44AdEligible: json['is44AdEligible'] as bool? ?? true,
      ineligibilityReason: json['ineligibilityReason'] as String?,
      deductions80C: (json['deductions80C'] as num?)?.toDouble() ?? 0,
      deductions80D: (json['deductions80D'] as num?)?.toDouble() ?? 0,
      taxRegularOldRegime:
          (json['taxRegularOldRegime'] as num?)?.toDouble() ?? 0,
      taxRegularNewRegime:
          (json['taxRegularNewRegime'] as num?)?.toDouble() ?? 0,
      tax44AdOldRegime: (json['tax44AdOldRegime'] as num?)?.toDouble() ?? 0,
      tax44AdNewRegime: (json['tax44AdNewRegime'] as num?)?.toDouble() ?? 0,
      recommendedStrategy: json['recommendedStrategy'] as String? ?? '',
      lowestTaxPayable: (json['lowestTaxPayable'] as num?)?.toDouble() ?? 0,
      taxSavings: (json['taxSavings'] as num?)?.toDouble() ?? 0,
      advanceTaxSchedule: (json['advanceTaxSchedule'] as List<dynamic>?)
              ?.map((e) => AdvanceTaxInstallmentDto.fromJson(
                  e as Map<String, dynamic>))
              .toList() ??
          const [],
    );
  }
}
