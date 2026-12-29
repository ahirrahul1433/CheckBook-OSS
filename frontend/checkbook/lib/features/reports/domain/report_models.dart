class PeriodSummaryDto {
  final DateTime date;
  final int invoiceCount;
  final double totalGrossAmount;
  final double totalDiscount;
  final double totalTaxAmount;
  final double totalNetAmount;

  const PeriodSummaryDto({
    required this.date,
    required this.invoiceCount,
    required this.totalGrossAmount,
    required this.totalDiscount,
    required this.totalTaxAmount,
    required this.totalNetAmount,
  });

  factory PeriodSummaryDto.fromJson(Map<String, dynamic> json) {
    return PeriodSummaryDto(
      date: DateTime.tryParse(json['date'] as String? ?? '') ?? DateTime.now(),
      invoiceCount: (json['invoiceCount'] as num?)?.toInt() ?? 0,
      totalGrossAmount: (json['totalGrossAmount'] as num?)?.toDouble() ?? 0,
      totalDiscount: (json['totalDiscount'] as num?)?.toDouble() ?? 0,
      totalTaxAmount: (json['totalTaxAmount'] as num?)?.toDouble() ?? 0,
      totalNetAmount: (json['totalNetAmount'] as num?)?.toDouble() ?? 0,
    );
  }
}

class OutstandingDto {
  final int invoiceId;
  final String invoiceNo;
  final DateTime invoiceDate;
  final String invoiceType;
  final int partyId;
  final int accountId;
  final double totalAmount;
  final double allocatedAmount;
  final double outstandingAmount;

  const OutstandingDto({
    required this.invoiceId,
    required this.invoiceNo,
    required this.invoiceDate,
    required this.invoiceType,
    required this.partyId,
    required this.accountId,
    required this.totalAmount,
    required this.allocatedAmount,
    required this.outstandingAmount,
  });

  factory OutstandingDto.fromJson(Map<String, dynamic> json) {
    return OutstandingDto(
      invoiceId: (json['invoiceId'] as num?)?.toInt() ?? 0,
      invoiceNo: json['invoiceNo'] as String? ?? '',
      invoiceDate:
          DateTime.tryParse(json['invoiceDate'] as String? ?? '') ??
              DateTime.now(),
      invoiceType: json['invoiceType'] as String? ?? '',
      partyId: (json['partyId'] as num?)?.toInt() ?? 0,
      accountId: (json['accountId'] as num?)?.toInt() ?? 0,
      totalAmount: (json['totalAmount'] as num?)?.toDouble() ?? 0,
      allocatedAmount: (json['allocatedAmount'] as num?)?.toDouble() ?? 0,
      outstandingAmount: (json['outstandingAmount'] as num?)?.toDouble() ?? 0,
    );
  }
}

class Gstr1SummaryDto {
  final int invoiceCount;
  final double totalTaxableValue;
  final double totalCGST;
  final double totalSGST;
  final double totalIGST;

  const Gstr1SummaryDto({
    required this.invoiceCount,
    required this.totalTaxableValue,
    required this.totalCGST,
    required this.totalSGST,
    required this.totalIGST,
  });

  factory Gstr1SummaryDto.fromJson(Map<String, dynamic> json) {
    return Gstr1SummaryDto(
      invoiceCount: (json['invoiceCount'] as num?)?.toInt() ?? 0,
      totalTaxableValue: (json['totalTaxableValue'] as num?)?.toDouble() ?? 0,
      totalCGST: (json['totalCGST'] as num?)?.toDouble() ?? 0,
      totalSGST: (json['totalSGST'] as num?)?.toDouble() ?? 0,
      totalIGST: (json['totalIGST'] as num?)?.toDouble() ?? 0,
    );
  }
}

class Gstr3bSummaryDto {
  final double outwardTaxableValue;
  final double outwardCGST;
  final double outwardSGST;
  final double outwardIGST;
  final double eligibleItcCGST;
  final double eligibleItcSGST;
  final double eligibleItcIGST;

  const Gstr3bSummaryDto({
    required this.outwardTaxableValue,
    required this.outwardCGST,
    required this.outwardSGST,
    required this.outwardIGST,
    required this.eligibleItcCGST,
    required this.eligibleItcSGST,
    required this.eligibleItcIGST,
  });

  factory Gstr3bSummaryDto.fromJson(Map<String, dynamic> json) {
    return Gstr3bSummaryDto(
      outwardTaxableValue:
          (json['outwardTaxableValue'] as num?)?.toDouble() ?? 0,
      outwardCGST: (json['outwardCGST'] as num?)?.toDouble() ?? 0,
      outwardSGST: (json['outwardSGST'] as num?)?.toDouble() ?? 0,
      outwardIGST: (json['outwardIGST'] as num?)?.toDouble() ?? 0,
      eligibleItcCGST: (json['eligibleItcCGST'] as num?)?.toDouble() ?? 0,
      eligibleItcSGST: (json['eligibleItcSGST'] as num?)?.toDouble() ?? 0,
      eligibleItcIGST: (json['eligibleItcIGST'] as num?)?.toDouble() ?? 0,
    );
  }
}

class TrialBalanceRowDto {
  final int accountId;
  final String accountCode;
  final String accountName;
  final String accountGroup;
  final double openingDebit;
  final double openingCredit;
  final double periodDebit;
  final double periodCredit;
  final double closingDebit;
  final double closingCredit;

  const TrialBalanceRowDto({
    required this.accountId,
    required this.accountCode,
    required this.accountName,
    required this.accountGroup,
    required this.openingDebit,
    required this.openingCredit,
    required this.periodDebit,
    required this.periodCredit,
    required this.closingDebit,
    required this.closingCredit,
  });

  factory TrialBalanceRowDto.fromJson(Map<String, dynamic> json) {
    return TrialBalanceRowDto(
      accountId: (json['accountId'] as num?)?.toInt() ?? 0,
      accountCode: json['accountCode'] as String? ?? '',
      accountName: json['accountName'] as String? ?? '',
      accountGroup: json['accountGroup'] as String? ?? '',
      openingDebit: (json['openingDebit'] as num?)?.toDouble() ?? 0,
      openingCredit: (json['openingCredit'] as num?)?.toDouble() ?? 0,
      periodDebit: (json['periodDebit'] as num?)?.toDouble() ?? 0,
      periodCredit: (json['periodCredit'] as num?)?.toDouble() ?? 0,
      closingDebit: (json['closingDebit'] as num?)?.toDouble() ?? 0,
      closingCredit: (json['closingCredit'] as num?)?.toDouble() ?? 0,
    );
  }
}

class AccountLedgerListItemDto {
  final int accountId;
  final String accountCode;
  final String accountName;
  final String accountGroup;
  final String? city;
  final double openingBalance;
  final String openingType;
  final double periodDebit;
  final double periodCredit;
  final double closingBalance;
  final String closingType;

  const AccountLedgerListItemDto({
    required this.accountId,
    required this.accountCode,
    required this.accountName,
    required this.accountGroup,
    this.city,
    required this.openingBalance,
    required this.openingType,
    required this.periodDebit,
    required this.periodCredit,
    required this.closingBalance,
    required this.closingType,
  });

  factory AccountLedgerListItemDto.fromJson(Map<String, dynamic> json) {
    return AccountLedgerListItemDto(
      accountId: (json['accountId'] as num?)?.toInt() ?? 0,
      accountCode: json['accountCode'] as String? ?? '',
      accountName: json['accountName'] as String? ?? '',
      accountGroup: json['accountGroup'] as String? ?? '',
      city: json['city'] as String?,
      openingBalance: (json['openingBalance'] as num?)?.toDouble() ?? 0,
      openingType: json['openingType'] as String? ?? 'DB',
      periodDebit: (json['periodDebit'] as num?)?.toDouble() ?? 0,
      periodCredit: (json['periodCredit'] as num?)?.toDouble() ?? 0,
      closingBalance: (json['closingBalance'] as num?)?.toDouble() ?? 0,
      closingType: json['closingType'] as String? ?? 'DB',
    );
  }
}

class AccountLedgerTransactionDto {
  final int journalId;
  final DateTime date;
  final String voucherNo;
  final String voucherType;
  final String particulars;
  final String narration;
  final double debit;
  final double credit;
  final double runningBalance;
  final String runningType;
  final int? sourceInvoiceId;
  final bool isAutoGenerated;

  const AccountLedgerTransactionDto({
    required this.journalId,
    required this.date,
    required this.voucherNo,
    required this.voucherType,
    required this.particulars,
    required this.narration,
    required this.debit,
    required this.credit,
    required this.runningBalance,
    required this.runningType,
    this.sourceInvoiceId,
    this.isAutoGenerated = false,
  });

  factory AccountLedgerTransactionDto.fromJson(Map<String, dynamic> json) {
    return AccountLedgerTransactionDto(
      journalId: (json['journalId'] as num?)?.toInt() ?? 0,
      date:
          DateTime.tryParse(json['date'] as String? ?? '') ?? DateTime.now(),
      voucherNo: json['voucherNo'] as String? ?? '',
      voucherType: json['voucherType'] as String? ?? '',
      particulars: json['particulars'] as String? ?? '',
      narration: json['narration'] as String? ?? '',
      debit: (json['debit'] as num?)?.toDouble() ?? 0,
      credit: (json['credit'] as num?)?.toDouble() ?? 0,
      runningBalance: (json['runningBalance'] as num?)?.toDouble() ?? 0,
      runningType: json['runningType'] as String? ?? 'DB',
      sourceInvoiceId: (json['sourceInvoiceId'] as num?)?.toInt(),
      isAutoGenerated: json['isAutoGenerated'] as bool? ?? false,
    );
  }
}

class AccountLedgerStatementDto {
  final int accountId;
  final String accountCode;
  final String accountName;
  final String accountGroup;
  final String? city;
  final double openingBalance;
  final String openingType;
  final double closingBalance;
  final String closingType;
  final List<AccountLedgerTransactionDto> transactions;

  const AccountLedgerStatementDto({
    required this.accountId,
    required this.accountCode,
    required this.accountName,
    required this.accountGroup,
    this.city,
    required this.openingBalance,
    required this.openingType,
    required this.closingBalance,
    required this.closingType,
    required this.transactions,
  });

  factory AccountLedgerStatementDto.fromJson(Map<String, dynamic> json) {
    return AccountLedgerStatementDto(
      accountId: (json['accountId'] as num?)?.toInt() ?? 0,
      accountCode: json['accountCode'] as String? ?? '',
      accountName: json['accountName'] as String? ?? '',
      accountGroup: json['accountGroup'] as String? ?? '',
      city: json['city'] as String?,
      openingBalance: (json['openingBalance'] as num?)?.toDouble() ?? 0,
      openingType: json['openingType'] as String? ?? 'DB',
      closingBalance: (json['closingBalance'] as num?)?.toDouble() ?? 0,
      closingType: json['closingType'] as String? ?? 'DB',
      transactions: (json['transactions'] as List<dynamic>?)
              ?.map((e) => AccountLedgerTransactionDto.fromJson(
                  e as Map<String, dynamic>))
              .toList() ??
          const [],
    );
  }
}

class StatementLineDto {
  final int accountId;
  final String accountCode;
  final String accountName;
  final String accountGroup;
  final double amount;

  const StatementLineDto({
    required this.accountId,
    required this.accountCode,
    required this.accountName,
    required this.accountGroup,
    required this.amount,
  });

  factory StatementLineDto.fromJson(Map<String, dynamic> json) {
    return StatementLineDto(
      accountId: (json['accountId'] as num?)?.toInt() ?? 0,
      accountCode: json['accountCode'] as String? ?? '',
      accountName: json['accountName'] as String? ?? '',
      accountGroup: json['accountGroup'] as String? ?? '',
      amount: (json['amount'] as num?)?.toDouble() ?? 0,
    );
  }
}

class TradingAndPnlStatementDto {
  final List<StatementLineDto> directExpenses;
  final List<StatementLineDto> directIncomes;
  final double grossProfit;
  final List<StatementLineDto> indirectExpenses;
  final List<StatementLineDto> indirectIncomes;
  final double totalIncome;
  final double netProfit;
  final double netProfitPercent;

  const TradingAndPnlStatementDto({
    required this.directExpenses,
    required this.directIncomes,
    required this.grossProfit,
    required this.indirectExpenses,
    required this.indirectIncomes,
    required this.totalIncome,
    required this.netProfit,
    required this.netProfitPercent,
  });

  factory TradingAndPnlStatementDto.fromJson(Map<String, dynamic> json) {
    List<StatementLineDto> parseLines(dynamic raw) =>
        (raw as List<dynamic>?)
            ?.map((e) => StatementLineDto.fromJson(e as Map<String, dynamic>))
            .toList() ??
        const [];

    return TradingAndPnlStatementDto(
      directExpenses: parseLines(json['directExpenses']),
      directIncomes: parseLines(json['directIncomes']),
      grossProfit: (json['grossProfit'] as num?)?.toDouble() ?? 0,
      indirectExpenses: parseLines(json['indirectExpenses']),
      indirectIncomes: parseLines(json['indirectIncomes']),
      totalIncome: (json['totalIncome'] as num?)?.toDouble() ?? 0,
      netProfit: (json['netProfit'] as num?)?.toDouble() ?? 0,
      netProfitPercent: (json['netProfitPercent'] as num?)?.toDouble() ?? 0,
    );
  }
}

class BalanceSheetGroupStatementDto {
  final String groupName;
  final double total;
  final List<StatementLineDto> accounts;

  const BalanceSheetGroupStatementDto({
    required this.groupName,
    required this.total,
    required this.accounts,
  });

  factory BalanceSheetGroupStatementDto.fromJson(Map<String, dynamic> json) {
    return BalanceSheetGroupStatementDto(
      groupName: json['groupName'] as String? ?? '',
      total: (json['total'] as num?)?.toDouble() ?? 0,
      accounts: (json['accounts'] as List<dynamic>?)
              ?.map(
                  (e) => StatementLineDto.fromJson(e as Map<String, dynamic>))
              .toList() ??
          const [],
    );
  }
}

class BalanceSheetStatementDto {
  final List<BalanceSheetGroupStatementDto> liabilities;
  final List<BalanceSheetGroupStatementDto> assets;
  final double stockInHand;
  final double netProfit;
  final double totalLiabilities;
  final double totalAssets;
  final bool isBalanced;

  const BalanceSheetStatementDto({
    required this.liabilities,
    required this.assets,
    required this.stockInHand,
    required this.netProfit,
    required this.totalLiabilities,
    required this.totalAssets,
    required this.isBalanced,
  });

  factory BalanceSheetStatementDto.fromJson(Map<String, dynamic> json) {
    List<BalanceSheetGroupStatementDto> parseGroups(dynamic raw) =>
        (raw as List<dynamic>?)
            ?.map((e) => BalanceSheetGroupStatementDto.fromJson(
                e as Map<String, dynamic>))
            .toList() ??
        const [];

    return BalanceSheetStatementDto(
      liabilities: parseGroups(json['liabilities']),
      assets: parseGroups(json['assets']),
      stockInHand: (json['stockInHand'] as num?)?.toDouble() ?? 0,
      netProfit: (json['netProfit'] as num?)?.toDouble() ?? 0,
      totalLiabilities: (json['totalLiabilities'] as num?)?.toDouble() ?? 0,
      totalAssets: (json['totalAssets'] as num?)?.toDouble() ?? 0,
      isBalanced: json['isBalanced'] as bool? ?? true,
    );
  }
}

class ScheduleIIILineItemDto {
  final String lineName;
  final String noteNo;
  final double amount;
  final List<StatementLineDto> accounts;

  const ScheduleIIILineItemDto({
    required this.lineName,
    required this.noteNo,
    required this.amount,
    this.accounts = const [],
  });

  factory ScheduleIIILineItemDto.fromJson(Map<String, dynamic> json) {
    return ScheduleIIILineItemDto(
      lineName: json['lineName'] as String? ?? '',
      noteNo: json['noteNo'] as String? ?? '',
      amount: (json['amount'] as num?)?.toDouble() ?? 0,
      accounts: (json['accounts'] as List<dynamic>?)
              ?.map((e) => StatementLineDto.fromJson(e as Map<String, dynamic>))
              .toList() ??
          const [],
    );
  }
}

class ScheduleIIISectionGroupDto {
  final String heading;
  final double subTotal;
  final List<ScheduleIIILineItemDto> items;

  const ScheduleIIISectionGroupDto({
    required this.heading,
    required this.subTotal,
    this.items = const [],
  });

  factory ScheduleIIISectionGroupDto.fromJson(Map<String, dynamic> json) {
    return ScheduleIIISectionGroupDto(
      heading: json['heading'] as String? ?? '',
      subTotal: (json['subTotal'] as num?)?.toDouble() ?? 0,
      items: (json['items'] as List<dynamic>?)
              ?.map((e) =>
                  ScheduleIIILineItemDto.fromJson(e as Map<String, dynamic>))
              .toList() ??
          const [],
    );
  }
}

class ScheduleIIIBalanceSheetDto {
  final int companyId;
  final int financialYearId;
  final String financialYearName;
  final DateTime asOfDate;
  final List<ScheduleIIISectionGroupDto> equityAndLiabilities;
  final double totalEquityAndLiabilities;
  final List<ScheduleIIISectionGroupDto> assets;
  final double totalAssets;

  const ScheduleIIIBalanceSheetDto({
    required this.companyId,
    required this.financialYearId,
    required this.financialYearName,
    required this.asOfDate,
    this.equityAndLiabilities = const [],
    required this.totalEquityAndLiabilities,
    this.assets = const [],
    required this.totalAssets,
  });

  factory ScheduleIIIBalanceSheetDto.fromJson(Map<String, dynamic> json) {
    List<ScheduleIIISectionGroupDto> parseSections(dynamic raw) =>
        (raw as List<dynamic>?)
            ?.map((e) =>
                ScheduleIIISectionGroupDto.fromJson(e as Map<String, dynamic>))
            .toList() ??
        const [];

    return ScheduleIIIBalanceSheetDto(
      companyId: (json['companyId'] as num?)?.toInt() ?? 0,
      financialYearId: (json['financialYearId'] as num?)?.toInt() ?? 0,
      financialYearName: json['financialYearName'] as String? ?? '',
      asOfDate:
          DateTime.tryParse((json['asOfDate'] ?? '').toString()) ?? DateTime.now(),
      equityAndLiabilities: parseSections(json['equityAndLiabilities']),
      totalEquityAndLiabilities:
          (json['totalEquityAndLiabilities'] as num?)?.toDouble() ?? 0,
      assets: parseSections(json['assets']),
      totalAssets: (json['totalAssets'] as num?)?.toDouble() ?? 0,
    );
  }
}

class FinancialStatementsDto {
  final TradingAndPnlStatementDto tradingAndPnl;
  final BalanceSheetStatementDto balanceSheet;

  const FinancialStatementsDto({
    required this.tradingAndPnl,
    required this.balanceSheet,
  });

  factory FinancialStatementsDto.fromJson(Map<String, dynamic> json) {
    return FinancialStatementsDto(
      tradingAndPnl: TradingAndPnlStatementDto.fromJson(
          json['tradingAndPnl'] as Map<String, dynamic>? ?? {}),
      balanceSheet: BalanceSheetStatementDto.fromJson(
          json['balanceSheet'] as Map<String, dynamic>? ?? {}),
    );
  }
}

class DayBookRowDto {
  final int journalId;
  final DateTime date;
  final String voucherNo;
  final String voucherType;
  final String accountName;
  final double credit;
  final double debit;
  final int? sourceInvoiceId;
  final bool isAutoGenerated;

  String get particulars => accountName;
  String get narration => '';
  double get amount => debit > 0 ? debit : credit;

  const DayBookRowDto({
    required this.journalId,
    required this.date,
    required this.voucherNo,
    required this.voucherType,
    String? accountName,
    double? credit,
    double? debit,
    String? particulars,
    String? narration,
    double? amount,
    this.sourceInvoiceId,
    this.isAutoGenerated = false,
  }) : accountName = accountName ?? particulars ?? '',
       credit = credit ?? ((debit == null && amount != null) ? amount : 0),
       debit = debit ?? 0;

  factory DayBookRowDto.fromJson(Map<String, dynamic> json) {
    final accountName =
        (json['accountName'] as String?) ??
        (json['particulars'] as String?) ??
        '';
    final legacyAmount = (json['amount'] as num?)?.toDouble() ?? 0;
    final debit = (json['debit'] as num?)?.toDouble() ?? 0;
    final credit =
        (json['credit'] as num?)?.toDouble() ??
        ((json['debit'] == null && legacyAmount > 0) ? legacyAmount : 0);
    return DayBookRowDto(
      journalId: (json['journalId'] as num?)?.toInt() ?? 0,
      date:
          DateTime.tryParse(json['date'] as String? ?? '') ?? DateTime.now(),
      voucherNo: json['voucherNo'] as String? ?? '',
      voucherType: json['voucherType'] as String? ?? '',
      accountName: accountName,
      credit: credit,
      debit: debit,
      sourceInvoiceId: (json['sourceInvoiceId'] as num?)?.toInt(),
      isAutoGenerated: json['isAutoGenerated'] as bool? ?? false,
    );
  }
}

class RouteLoadingItemDto {
  final int productId;
  final String productName;
  final String unit;
  final double unitsPerBox;
  final double totalQty;
  final double totalFreeQty;
  final int totalBoxes;
  final double remainingPcs;

  const RouteLoadingItemDto({
    required this.productId,
    required this.productName,
    required this.unit,
    required this.unitsPerBox,
    required this.totalQty,
    required this.totalFreeQty,
    required this.totalBoxes,
    required this.remainingPcs,
  });

  factory RouteLoadingItemDto.fromJson(Map<String, dynamic> json) {
    return RouteLoadingItemDto(
      productId: (json['productId'] as num?)?.toInt() ?? 0,
      productName: json['productName'] as String? ?? '',
      unit: json['unit'] as String? ?? 'PCS',
      unitsPerBox: (json['unitsPerBox'] as num?)?.toDouble() ?? 1,
      totalQty: (json['totalQty'] as num?)?.toDouble() ?? 0,
      totalFreeQty: (json['totalFreeQty'] as num?)?.toDouble() ?? 0,
      totalBoxes: (json['totalBoxes'] as num?)?.toInt() ?? 0,
      remainingPcs: (json['remainingPcs'] as num?)?.toDouble() ?? 0,
    );
  }
}

class RouteCollectionRowDto {
  final int partyId;
  final String partyName;
  final String contactPerson;
  final String area;
  final String? city;
  final String mobileNo;
  final double previousBalance;
  final double periodSales;
  final double totalReceivable;
  final int invoiceCount;

  const RouteCollectionRowDto({
    required this.partyId,
    required this.partyName,
    this.contactPerson = '',
    this.area = '',
    this.city,
    this.mobileNo = '',
    required this.previousBalance,
    required this.periodSales,
    required this.totalReceivable,
    required this.invoiceCount,
  });

  factory RouteCollectionRowDto.fromJson(Map<String, dynamic> json) {
    return RouteCollectionRowDto(
      partyId: (json['partyId'] as num?)?.toInt() ?? 0,
      partyName: json['partyName'] as String? ?? '',
      contactPerson: json['contactPerson'] as String? ?? '',
      area: json['area'] as String? ?? '',
      city: json['city'] as String?,
      mobileNo: json['mobileNo'] as String? ?? '',
      previousBalance: (json['previousBalance'] as num?)?.toDouble() ?? 0,
      periodSales: (json['periodSales'] as num?)?.toDouble() ?? 0,
      totalReceivable: (json['totalReceivable'] as num?)?.toDouble() ?? 0,
      invoiceCount: (json['invoiceCount'] as num?)?.toInt() ?? 0,
    );
  }
}

class RouteSheetDto {
  final List<String> availableAreas;
  final List<RouteLoadingItemDto> loadingItems;
  final List<RouteCollectionRowDto> collectionRows;

  const RouteSheetDto({
    required this.availableAreas,
    required this.loadingItems,
    required this.collectionRows,
  });

  factory RouteSheetDto.fromJson(Map<String, dynamic> json) {
    return RouteSheetDto(
      availableAreas: (json['availableAreas'] as List<dynamic>?)
              ?.map((e) => e.toString())
              .toList() ??
          const [],
      loadingItems: (json['loadingItems'] as List<dynamic>?)
              ?.map((e) =>
                  RouteLoadingItemDto.fromJson(e as Map<String, dynamic>))
              .toList() ??
          const [],
      collectionRows: (json['collectionRows'] as List<dynamic>?)
              ?.map((e) =>
                  RouteCollectionRowDto.fromJson(e as Map<String, dynamic>))
              .toList() ??
          const [],
    );
  }
}

class CdnrReportDto {
  final String noteNo;
  final String originalInvoiceNo;
  final String noteType;
  final String noteReason;
  final double taxableValue;
  final double cgstAmount;
  final double sgstAmount;
  final double igstAmount;

  const CdnrReportDto({
    required this.noteNo,
    required this.originalInvoiceNo,
    required this.noteType,
    required this.noteReason,
    required this.taxableValue,
    required this.cgstAmount,
    required this.sgstAmount,
    required this.igstAmount,
  });

  factory CdnrReportDto.fromJson(Map<String, dynamic> json) {
    return CdnrReportDto(
      noteNo: json['noteNo'] as String? ?? '',
      originalInvoiceNo: json['originalInvoiceNo'] as String? ?? '',
      noteType: json['noteType'] as String? ?? '',
      noteReason: json['noteReason'] as String? ?? '',
      taxableValue: (json['taxableValue'] as num?)?.toDouble() ?? 0,
      cgstAmount: (json['cgstAmount'] as num?)?.toDouble() ?? 0,
      sgstAmount: (json['sgstAmount'] as num?)?.toDouble() ?? 0,
      igstAmount: (json['igstAmount'] as num?)?.toDouble() ?? 0,
    );
  }
}

class ExportedBinaryFile {
  final List<int> bytes;
  final String fileName;
  final String mimeType;

  const ExportedBinaryFile({
    required this.bytes,
    required this.fileName,
    required this.mimeType,
  });
}

class BillAgeingDto {
  final int invoiceId;
  final String invoiceNo;
  final DateTime invoiceDate;
  final DateTime? dueDate;
  final double totalAmount;
  final double allocatedAmount;
  final double outstandingAmount;
  final int ageDays;
  final String bucket;

  const BillAgeingDto({
    required this.invoiceId,
    required this.invoiceNo,
    required this.invoiceDate,
    this.dueDate,
    required this.totalAmount,
    required this.allocatedAmount,
    required this.outstandingAmount,
    required this.ageDays,
    required this.bucket,
  });

  factory BillAgeingDto.fromJson(Map<String, dynamic> json) {
    return BillAgeingDto(
      invoiceId: (json['invoiceId'] as num?)?.toInt() ?? 0,
      invoiceNo: json['invoiceNo'] as String? ?? '',
      invoiceDate: DateTime.tryParse(json['invoiceDate'] as String? ?? '') ??
          DateTime.now(),
      dueDate: json['dueDate'] != null
          ? DateTime.tryParse(json['dueDate'].toString())
          : null,
      totalAmount: (json['totalAmount'] as num?)?.toDouble() ?? 0,
      allocatedAmount: (json['allocatedAmount'] as num?)?.toDouble() ?? 0,
      outstandingAmount: (json['outstandingAmount'] as num?)?.toDouble() ?? 0,
      ageDays: (json['ageDays'] as num?)?.toInt() ?? 0,
      bucket: json['bucket'] as String? ?? '0-30',
    );
  }
}

class PartyAgeingRowDto {
  final int partyId;
  final String partyName;
  final String area;
  final String mobileNo;
  final double bucket0To30;
  final double bucket31To60;
  final double bucket61To90;
  final double bucket90Plus;
  final double totalOutstanding;
  final int oldestBillDays;
  final List<BillAgeingDto> bills;

  const PartyAgeingRowDto({
    required this.partyId,
    required this.partyName,
    this.area = '',
    this.mobileNo = '',
    required this.bucket0To30,
    required this.bucket31To60,
    required this.bucket61To90,
    required this.bucket90Plus,
    required this.totalOutstanding,
    required this.oldestBillDays,
    this.bills = const [],
  });

  factory PartyAgeingRowDto.fromJson(Map<String, dynamic> json) {
    return PartyAgeingRowDto(
      partyId: (json['partyId'] as num?)?.toInt() ?? 0,
      partyName: json['partyName'] as String? ?? '',
      area: json['area'] as String? ?? '',
      mobileNo: json['mobileNo'] as String? ?? '',
      bucket0To30: (json['bucket0To30'] as num?)?.toDouble() ?? 0,
      bucket31To60: (json['bucket31To60'] as num?)?.toDouble() ?? 0,
      bucket61To90: (json['bucket61To90'] as num?)?.toDouble() ?? 0,
      bucket90Plus: (json['bucket90Plus'] as num?)?.toDouble() ?? 0,
      totalOutstanding: (json['totalOutstanding'] as num?)?.toDouble() ?? 0,
      oldestBillDays: (json['oldestBillDays'] as num?)?.toInt() ?? 0,
      bills: (json['bills'] as List<dynamic>?)
              ?.map((e) => BillAgeingDto.fromJson(e as Map<String, dynamic>))
              .toList() ??
          const [],
    );
  }
}

class OutstandingAgeingReportDto {
  final DateTime asOfDate;
  final String type;
  final double totalOutstanding;
  final double total0To30;
  final double total31To60;
  final double total61To90;
  final double total90Plus;
  final List<String> availableAreas;
  final List<PartyAgeingRowDto> parties;

  const OutstandingAgeingReportDto({
    required this.asOfDate,
    required this.type,
    required this.totalOutstanding,
    required this.total0To30,
    required this.total31To60,
    required this.total61To90,
    required this.total90Plus,
    this.availableAreas = const [],
    this.parties = const [],
  });

  factory OutstandingAgeingReportDto.fromJson(Map<String, dynamic> json) {
    return OutstandingAgeingReportDto(
      asOfDate: DateTime.tryParse(json['asOfDate'] as String? ?? '') ??
          DateTime.now(),
      type: json['type'] as String? ?? 'Customer',
      totalOutstanding: (json['totalOutstanding'] as num?)?.toDouble() ?? 0,
      total0To30: (json['total0To30'] as num?)?.toDouble() ?? 0,
      total31To60: (json['total31To60'] as num?)?.toDouble() ?? 0,
      total61To90: (json['total61To90'] as num?)?.toDouble() ?? 0,
      total90Plus: (json['total90Plus'] as num?)?.toDouble() ?? 0,
      availableAreas: (json['availableAreas'] as List<dynamic>?)
              ?.map((e) => e.toString())
              .toList() ??
          const [],
      parties: (json['parties'] as List<dynamic>?)
              ?.map(
                  (e) => PartyAgeingRowDto.fromJson(e as Map<String, dynamic>))
              .toList() ??
          const [],
    );
  }
}

class Gstr2bReconciliationRowDto {
  final String status;
  final String supplierGstin;
  final String supplierName;
  final String invoiceNo;
  final String? gstr2bInvoiceNo;
  final String? invoiceDate;
  final int? booksInvoiceId;
  final double booksTaxable;
  final double booksCgst;
  final double booksSgst;
  final double booksIgst;
  final double booksTotalTax;
  final double gstr2bTaxable;
  final double gstr2bCgst;
  final double gstr2bSgst;
  final double gstr2bIgst;
  final double gstr2bTotalTax;
  final double taxableDifference;
  final double taxDifference;
  final String imsAction;
  final String documentType;
  final String? matchNote;

  const Gstr2bReconciliationRowDto({
    required this.status,
    required this.supplierGstin,
    required this.supplierName,
    required this.invoiceNo,
    this.gstr2bInvoiceNo,
    this.invoiceDate,
    this.booksInvoiceId,
    required this.booksTaxable,
    required this.booksCgst,
    required this.booksSgst,
    required this.booksIgst,
    required this.booksTotalTax,
    required this.gstr2bTaxable,
    required this.gstr2bCgst,
    required this.gstr2bSgst,
    required this.gstr2bIgst,
    required this.gstr2bTotalTax,
    required this.taxableDifference,
    required this.taxDifference,
    this.imsAction = 'Pending',
    this.documentType = 'B2B',
    this.matchNote,
  });

  Gstr2bReconciliationRowDto copyWith({String? imsAction}) {
    return Gstr2bReconciliationRowDto(
      status: status,
      supplierGstin: supplierGstin,
      supplierName: supplierName,
      invoiceNo: invoiceNo,
      gstr2bInvoiceNo: gstr2bInvoiceNo,
      invoiceDate: invoiceDate,
      booksInvoiceId: booksInvoiceId,
      booksTaxable: booksTaxable,
      booksCgst: booksCgst,
      booksSgst: booksSgst,
      booksIgst: booksIgst,
      booksTotalTax: booksTotalTax,
      gstr2bTaxable: gstr2bTaxable,
      gstr2bCgst: gstr2bCgst,
      gstr2bSgst: gstr2bSgst,
      gstr2bIgst: gstr2bIgst,
      gstr2bTotalTax: gstr2bTotalTax,
      taxableDifference: taxableDifference,
      taxDifference: taxDifference,
      imsAction: imsAction ?? this.imsAction,
      documentType: documentType,
      matchNote: matchNote,
    );
  }

  factory Gstr2bReconciliationRowDto.fromJson(Map<String, dynamic> json) {
    return Gstr2bReconciliationRowDto(
      status: json['status'] as String? ?? '',
      supplierGstin: json['supplierGstin'] as String? ?? '',
      supplierName: json['supplierName'] as String? ?? '',
      invoiceNo: json['invoiceNo'] as String? ?? '',
      gstr2bInvoiceNo: json['gstr2bInvoiceNo'] as String?,
      invoiceDate: json['invoiceDate'] as String?,
      booksInvoiceId: (json['booksInvoiceId'] as num?)?.toInt(),
      booksTaxable: (json['booksTaxable'] as num?)?.toDouble() ?? 0,
      booksCgst: (json['booksCgst'] as num?)?.toDouble() ?? 0,
      booksSgst: (json['booksSgst'] as num?)?.toDouble() ?? 0,
      booksIgst: (json['booksIgst'] as num?)?.toDouble() ?? 0,
      booksTotalTax: (json['booksTotalTax'] as num?)?.toDouble() ?? 0,
      gstr2bTaxable: (json['gstr2bTaxable'] as num?)?.toDouble() ?? 0,
      gstr2bCgst: (json['gstr2bCgst'] as num?)?.toDouble() ?? 0,
      gstr2bSgst: (json['gstr2bSgst'] as num?)?.toDouble() ?? 0,
      gstr2bIgst: (json['gstr2bIgst'] as num?)?.toDouble() ?? 0,
      gstr2bTotalTax: (json['gstr2bTotalTax'] as num?)?.toDouble() ?? 0,
      taxableDifference: (json['taxableDifference'] as num?)?.toDouble() ?? 0,
      taxDifference: (json['taxDifference'] as num?)?.toDouble() ?? 0,
      imsAction: json['imsAction'] as String? ?? 'Pending',
      documentType: json['documentType'] as String? ?? 'B2B',
      matchNote: json['matchNote'] as String?,
    );
  }
}

class Gstr2bReconciliationDto {
  final int year;
  final int month;
  final int matchedCount;
  final int amountMismatchCount;
  final int missingIn2BCount;
  final int missingInBooksCount;
  final double totalBooksTaxable;
  final double totalBooksItc;
  final double totalGstr2bTaxable;
  final double totalGstr2bItc;
  final double atRiskItc;
  final List<Gstr2bReconciliationRowDto> rows;

  const Gstr2bReconciliationDto({
    required this.year,
    required this.month,
    required this.matchedCount,
    required this.amountMismatchCount,
    required this.missingIn2BCount,
    required this.missingInBooksCount,
    required this.totalBooksTaxable,
    required this.totalBooksItc,
    required this.totalGstr2bTaxable,
    required this.totalGstr2bItc,
    required this.atRiskItc,
    this.rows = const [],
  });

  factory Gstr2bReconciliationDto.fromJson(Map<String, dynamic> json) {
    return Gstr2bReconciliationDto(
      year: (json['year'] as num?)?.toInt() ?? 0,
      month: (json['month'] as num?)?.toInt() ?? 0,
      matchedCount: (json['matchedCount'] as num?)?.toInt() ?? 0,
      amountMismatchCount: (json['amountMismatchCount'] as num?)?.toInt() ?? 0,
      missingIn2BCount: (json['missingIn2BCount'] as num?)?.toInt() ?? 0,
      missingInBooksCount: (json['missingInBooksCount'] as num?)?.toInt() ?? 0,
      totalBooksTaxable: (json['totalBooksTaxable'] as num?)?.toDouble() ?? 0,
      totalBooksItc: (json['totalBooksItc'] as num?)?.toDouble() ?? 0,
      totalGstr2bTaxable: (json['totalGstr2bTaxable'] as num?)?.toDouble() ?? 0,
      totalGstr2bItc: (json['totalGstr2bItc'] as num?)?.toDouble() ?? 0,
      atRiskItc: (json['atRiskItc'] as num?)?.toDouble() ?? 0,
      rows: (json['rows'] as List<dynamic>?)
              ?.map((e) => Gstr2bReconciliationRowDto.fromJson(
                  e as Map<String, dynamic>))
              .toList() ??
          const [],
    );
  }
}

class Gstr9MonthlyRowDto {
  final int year;
  final int month;
  final String monthLabel;
  final double outwardTaxable;
  final double outwardTax;
  final double inputItc;
  final double netPayable;

  const Gstr9MonthlyRowDto({
    required this.year,
    required this.month,
    required this.monthLabel,
    required this.outwardTaxable,
    required this.outwardTax,
    required this.inputItc,
    required this.netPayable,
  });

  factory Gstr9MonthlyRowDto.fromJson(Map<String, dynamic> json) {
    return Gstr9MonthlyRowDto(
      year: (json['year'] as num?)?.toInt() ?? 0,
      month: (json['month'] as num?)?.toInt() ?? 0,
      monthLabel: json['monthLabel'] as String? ?? '',
      outwardTaxable: (json['outwardTaxable'] as num?)?.toDouble() ?? 0,
      outwardTax: (json['outwardTax'] as num?)?.toDouble() ?? 0,
      inputItc: (json['inputItc'] as num?)?.toDouble() ?? 0,
      netPayable: (json['netPayable'] as num?)?.toDouble() ?? 0,
    );
  }
}

class Gstr9SummaryDto {
  final int companyId;
  final DateTime fromDate;
  final DateTime toDate;
  final String financialYearName;
  final double b2bTaxable;
  final double b2cTaxable;
  final double creditDebitNotesNet;
  final double exemptNonGstSales;
  final double totalOutwardTaxable;
  final double outwardCgst;
  final double outwardSgst;
  final double outwardIgst;
  final double totalOutwardTax;
  final double inputCgst;
  final double inputSgst;
  final double inputIgst;
  final double totalItcAvailed;
  final double netCgstPayable;
  final double netSgstPayable;
  final double netIgstPayable;
  final double totalNetCashPayable;
  final List<Gstr9MonthlyRowDto> monthlyBreakdown;

  const Gstr9SummaryDto({
    required this.companyId,
    required this.fromDate,
    required this.toDate,
    this.financialYearName = '',
    required this.b2bTaxable,
    required this.b2cTaxable,
    required this.creditDebitNotesNet,
    required this.exemptNonGstSales,
    required this.totalOutwardTaxable,
    required this.outwardCgst,
    required this.outwardSgst,
    required this.outwardIgst,
    required this.totalOutwardTax,
    required this.inputCgst,
    required this.inputSgst,
    required this.inputIgst,
    required this.totalItcAvailed,
    required this.netCgstPayable,
    required this.netSgstPayable,
    required this.netIgstPayable,
    required this.totalNetCashPayable,
    this.monthlyBreakdown = const [],
  });

  factory Gstr9SummaryDto.fromJson(Map<String, dynamic> json) {
    return Gstr9SummaryDto(
      companyId: (json['companyId'] as num?)?.toInt() ?? 0,
      fromDate: DateTime.tryParse(json['fromDate'] as String? ?? '') ??
          DateTime.now(),
      toDate:
          DateTime.tryParse(json['toDate'] as String? ?? '') ?? DateTime.now(),
      financialYearName: json['financialYearName'] as String? ?? '',
      b2bTaxable: (json['b2bTaxable'] as num?)?.toDouble() ?? 0,
      b2cTaxable: (json['b2cTaxable'] as num?)?.toDouble() ?? 0,
      creditDebitNotesNet:
          (json['creditDebitNotesNet'] as num?)?.toDouble() ?? 0,
      exemptNonGstSales: (json['exemptNonGstSales'] as num?)?.toDouble() ?? 0,
      totalOutwardTaxable:
          (json['totalOutwardTaxable'] as num?)?.toDouble() ?? 0,
      outwardCgst: (json['outwardCgst'] as num?)?.toDouble() ?? 0,
      outwardSgst: (json['outwardSgst'] as num?)?.toDouble() ?? 0,
      outwardIgst: (json['outwardIgst'] as num?)?.toDouble() ?? 0,
      totalOutwardTax: (json['totalOutwardTax'] as num?)?.toDouble() ?? 0,
      inputCgst: (json['inputCgst'] as num?)?.toDouble() ?? 0,
      inputSgst: (json['inputSgst'] as num?)?.toDouble() ?? 0,
      inputIgst: (json['inputIgst'] as num?)?.toDouble() ?? 0,
      totalItcAvailed: (json['totalItcAvailed'] as num?)?.toDouble() ?? 0,
      netCgstPayable: (json['netCgstPayable'] as num?)?.toDouble() ?? 0,
      netSgstPayable: (json['netSgstPayable'] as num?)?.toDouble() ?? 0,
      netIgstPayable: (json['netIgstPayable'] as num?)?.toDouble() ?? 0,
      totalNetCashPayable:
          (json['totalNetCashPayable'] as num?)?.toDouble() ?? 0,
      monthlyBreakdown: (json['monthlyBreakdown'] as List<dynamic>?)
              ?.map((e) =>
                  Gstr9MonthlyRowDto.fromJson(e as Map<String, dynamic>))
              .toList() ??
          const [],
    );
  }
}

class TdsTcsSectionSummaryDto {
  final String section;
  final String description;
  final double thresholdAmount;
  final double defaultRate;
  final int partyCount;
  final int actionRequiredCount;
  final int missingPanCount;
  final double totalCumulativeAmount;
  final double totalTaxableExcess;
  final double totalEstimatedTax;

  const TdsTcsSectionSummaryDto({
    required this.section,
    required this.description,
    required this.thresholdAmount,
    required this.defaultRate,
    required this.partyCount,
    required this.actionRequiredCount,
    required this.missingPanCount,
    required this.totalCumulativeAmount,
    required this.totalTaxableExcess,
    required this.totalEstimatedTax,
  });

  factory TdsTcsSectionSummaryDto.fromJson(Map<String, dynamic> json) {
    return TdsTcsSectionSummaryDto(
      section: json['section'] as String? ?? '',
      description: json['description'] as String? ?? '',
      thresholdAmount: (json['thresholdAmount'] as num?)?.toDouble() ?? 0,
      defaultRate: (json['defaultRate'] as num?)?.toDouble() ?? 0,
      partyCount: (json['partyCount'] as num?)?.toInt() ?? 0,
      actionRequiredCount: (json['actionRequiredCount'] as num?)?.toInt() ?? 0,
      missingPanCount: (json['missingPanCount'] as num?)?.toInt() ?? 0,
      totalCumulativeAmount:
          (json['totalCumulativeAmount'] as num?)?.toDouble() ?? 0,
      totalTaxableExcess: (json['totalTaxableExcess'] as num?)?.toDouble() ?? 0,
      totalEstimatedTax: (json['totalEstimatedTax'] as num?)?.toDouble() ?? 0,
    );
  }
}

class TdsTcsPartyRowDto {
  final int partyId;
  final int accountId;
  final String partyName;
  final String pan;
  final String section;
  final double cumulativeAmount;
  final double thresholdAmount;
  final double taxableExcess;
  final double applicableRate;
  final double estimatedTax;
  final String status;

  const TdsTcsPartyRowDto({
    required this.partyId,
    required this.accountId,
    required this.partyName,
    required this.pan,
    required this.section,
    required this.cumulativeAmount,
    required this.thresholdAmount,
    required this.taxableExcess,
    required this.applicableRate,
    required this.estimatedTax,
    required this.status,
  });

  factory TdsTcsPartyRowDto.fromJson(Map<String, dynamic> json) {
    return TdsTcsPartyRowDto(
      partyId: (json['partyId'] as num?)?.toInt() ?? 0,
      accountId: (json['accountId'] as num?)?.toInt() ?? 0,
      partyName: json['partyName'] as String? ?? '',
      pan: json['pan'] as String? ?? '',
      section: json['section'] as String? ?? '',
      cumulativeAmount: (json['cumulativeAmount'] as num?)?.toDouble() ?? 0,
      thresholdAmount: (json['thresholdAmount'] as num?)?.toDouble() ?? 0,
      taxableExcess: (json['taxableExcess'] as num?)?.toDouble() ?? 0,
      applicableRate: (json['applicableRate'] as num?)?.toDouble() ?? 0,
      estimatedTax: (json['estimatedTax'] as num?)?.toDouble() ?? 0,
      status: json['status'] as String? ?? 'BelowThreshold',
    );
  }
}

class TdsTcsSummaryDto {
  final int companyId;
  final DateTime fromDate;
  final DateTime toDate;
  final int actionRequiredCount;
  final int missingPanRiskCount;
  final double totalEstimatedTax;
  final List<TdsTcsSectionSummaryDto> sections;
  final List<TdsTcsPartyRowDto> rows;

  const TdsTcsSummaryDto({
    required this.companyId,
    required this.fromDate,
    required this.toDate,
    required this.actionRequiredCount,
    required this.missingPanRiskCount,
    required this.totalEstimatedTax,
    this.sections = const [],
    this.rows = const [],
  });

  factory TdsTcsSummaryDto.fromJson(Map<String, dynamic> json) {
    return TdsTcsSummaryDto(
      companyId: (json['companyId'] as num?)?.toInt() ?? 0,
      fromDate: DateTime.tryParse(json['fromDate'] as String? ?? '') ??
          DateTime.now(),
      toDate:
          DateTime.tryParse(json['toDate'] as String? ?? '') ?? DateTime.now(),
      actionRequiredCount: (json['actionRequiredCount'] as num?)?.toInt() ?? 0,
      missingPanRiskCount: (json['missingPanRiskCount'] as num?)?.toInt() ?? 0,
      totalEstimatedTax: (json['totalEstimatedTax'] as num?)?.toDouble() ?? 0,
      sections: (json['sections'] as List<dynamic>?)
              ?.map((e) =>
                  TdsTcsSectionSummaryDto.fromJson(e as Map<String, dynamic>))
              .toList() ??
          const [],
      rows: (json['rows'] as List<dynamic>?)
              ?.map(
                  (e) => TdsTcsPartyRowDto.fromJson(e as Map<String, dynamic>))
              .toList() ??
          const [],
    );
  }
}

class DemandForecastItemDto {
  final int productId;
  final String productCode;
  final String productName;
  final String category;
  final String unit;
  final double unitsPerBox;
  final double currentStock;
  final double reorderLevel;
  final double purchasePrice;
  final double stockValue;
  final double totalSoldInPeriod;
  final double dailyVelocity;
  final double daysOfCover;
  final double suggestedReorderQty;
  final int suggestedBoxes;
  final double estimatedOrderCost;
  final double expiringQtyNext45Days;
  final DateTime? earliestExpiryDate;
  final String status;

  const DemandForecastItemDto({
    required this.productId,
    required this.productCode,
    required this.productName,
    this.category = '',
    this.unit = 'PCS',
    required this.unitsPerBox,
    required this.currentStock,
    required this.reorderLevel,
    required this.purchasePrice,
    required this.stockValue,
    required this.totalSoldInPeriod,
    required this.dailyVelocity,
    required this.daysOfCover,
    required this.suggestedReorderQty,
    required this.suggestedBoxes,
    required this.estimatedOrderCost,
    required this.expiringQtyNext45Days,
    this.earliestExpiryDate,
    required this.status,
  });

  factory DemandForecastItemDto.fromJson(Map<String, dynamic> json) {
    return DemandForecastItemDto(
      productId: (json['productId'] as num?)?.toInt() ?? 0,
      productCode: json['productCode'] as String? ?? '',
      productName: json['productName'] as String? ?? '',
      category: json['category'] as String? ?? '',
      unit: json['unit'] as String? ?? 'PCS',
      unitsPerBox: (json['unitsPerBox'] as num?)?.toDouble() ?? 1,
      currentStock: (json['currentStock'] as num?)?.toDouble() ?? 0,
      reorderLevel: (json['reorderLevel'] as num?)?.toDouble() ?? 0,
      purchasePrice: (json['purchasePrice'] as num?)?.toDouble() ?? 0,
      stockValue: (json['stockValue'] as num?)?.toDouble() ?? 0,
      totalSoldInPeriod: (json['totalSoldInPeriod'] as num?)?.toDouble() ?? 0,
      dailyVelocity: (json['dailyVelocity'] as num?)?.toDouble() ?? 0,
      daysOfCover: (json['daysOfCover'] as num?)?.toDouble() ?? 999,
      suggestedReorderQty:
          (json['suggestedReorderQty'] as num?)?.toDouble() ?? 0,
      suggestedBoxes: (json['suggestedBoxes'] as num?)?.toInt() ?? 0,
      estimatedOrderCost: (json['estimatedOrderCost'] as num?)?.toDouble() ?? 0,
      expiringQtyNext45Days:
          (json['expiringQtyNext45Days'] as num?)?.toDouble() ?? 0,
      earliestExpiryDate: json['earliestExpiryDate'] != null
          ? DateTime.tryParse(json['earliestExpiryDate'].toString())
          : null,
      status: json['status'] as String? ?? 'Healthy',
    );
  }
}

class DemandForecastReportDto {
  final int companyId;
  final int lookbackDays;
  final int leadTimeDays;
  final int reorderNowCount;
  final int lowCoverCount;
  final int deadStockCount;
  final double deadStockValue;
  final int expiringSoonCount;
  final List<DemandForecastItemDto> items;

  const DemandForecastReportDto({
    required this.companyId,
    required this.lookbackDays,
    required this.leadTimeDays,
    required this.reorderNowCount,
    required this.lowCoverCount,
    required this.deadStockCount,
    required this.deadStockValue,
    required this.expiringSoonCount,
    this.items = const [],
  });

  factory DemandForecastReportDto.fromJson(Map<String, dynamic> json) {
    return DemandForecastReportDto(
      companyId: (json['companyId'] as num?)?.toInt() ?? 0,
      lookbackDays: (json['lookbackDays'] as num?)?.toInt() ?? 90,
      leadTimeDays: (json['leadTimeDays'] as num?)?.toInt() ?? 14,
      reorderNowCount: (json['reorderNowCount'] as num?)?.toInt() ?? 0,
      lowCoverCount: (json['lowCoverCount'] as num?)?.toInt() ?? 0,
      deadStockCount: (json['deadStockCount'] as num?)?.toInt() ?? 0,
      deadStockValue: (json['deadStockValue'] as num?)?.toDouble() ?? 0,
      expiringSoonCount: (json['expiringSoonCount'] as num?)?.toInt() ?? 0,
      items: (json['items'] as List<dynamic>?)
              ?.map((e) =>
                  DemandForecastItemDto.fromJson(e as Map<String, dynamic>))
              .toList() ??
          const [],
    );
  }
}

class CashFlowBucketDto {
  final String bucketLabel;
  final int horizonDays;
  final double projectedInflow;
  final double projectedOutflow;
  final double netCashFlow;
  final double projectedClosingBalance;

  const CashFlowBucketDto({
    required this.bucketLabel,
    required this.horizonDays,
    required this.projectedInflow,
    required this.projectedOutflow,
    required this.netCashFlow,
    required this.projectedClosingBalance,
  });

  factory CashFlowBucketDto.fromJson(Map<String, dynamic> json) {
    return CashFlowBucketDto(
      bucketLabel: json['bucketLabel'] as String? ?? '',
      horizonDays: (json['horizonDays'] as num?)?.toInt() ?? 30,
      projectedInflow: (json['projectedInflow'] as num?)?.toDouble() ?? 0,
      projectedOutflow: (json['projectedOutflow'] as num?)?.toDouble() ?? 0,
      netCashFlow: (json['netCashFlow'] as num?)?.toDouble() ?? 0,
      projectedClosingBalance:
          (json['projectedClosingBalance'] as num?)?.toDouble() ?? 0,
    );
  }
}

class LatePaymentRiskCustomerDto {
  final int partyId;
  final String partyName;
  final String mobileNo;
  final double openBalance;
  final double overdueAmount;
  final int averageDelayDays;
  final int oldestOverdueDays;
  final String riskLevel;

  const LatePaymentRiskCustomerDto({
    required this.partyId,
    required this.partyName,
    this.mobileNo = '',
    required this.openBalance,
    required this.overdueAmount,
    required this.averageDelayDays,
    required this.oldestOverdueDays,
    required this.riskLevel,
  });

  factory LatePaymentRiskCustomerDto.fromJson(Map<String, dynamic> json) {
    return LatePaymentRiskCustomerDto(
      partyId: (json['partyId'] as num?)?.toInt() ?? 0,
      partyName: json['partyName'] as String? ?? '',
      mobileNo: json['mobileNo'] as String? ?? '',
      openBalance: (json['openBalance'] as num?)?.toDouble() ?? 0,
      overdueAmount: (json['overdueAmount'] as num?)?.toDouble() ?? 0,
      averageDelayDays: (json['averageDelayDays'] as num?)?.toInt() ?? 0,
      oldestOverdueDays: (json['oldestOverdueDays'] as num?)?.toInt() ?? 0,
      riskLevel: json['riskLevel'] as String? ?? 'Medium',
    );
  }
}

class CashFlowForecastDto {
  final int companyId;
  final int horizonDays;
  final double currentCashBalance;
  final double currentBankBalance;
  final double currentLiquidBalance;
  final double avgMonthlyOperatingExpense;
  final double totalOpenReceivable;
  final double totalOpenPayable;
  final List<CashFlowBucketDto> buckets;
  final List<LatePaymentRiskCustomerDto> latePaymentRisks;

  const CashFlowForecastDto({
    required this.companyId,
    required this.horizonDays,
    required this.currentCashBalance,
    required this.currentBankBalance,
    required this.currentLiquidBalance,
    required this.avgMonthlyOperatingExpense,
    required this.totalOpenReceivable,
    required this.totalOpenPayable,
    this.buckets = const [],
    this.latePaymentRisks = const [],
  });

  factory CashFlowForecastDto.fromJson(Map<String, dynamic> json) {
    return CashFlowForecastDto(
      companyId: (json['companyId'] as num?)?.toInt() ?? 0,
      horizonDays: (json['horizonDays'] as num?)?.toInt() ?? 90,
      currentCashBalance: (json['currentCashBalance'] as num?)?.toDouble() ?? 0,
      currentBankBalance: (json['currentBankBalance'] as num?)?.toDouble() ?? 0,
      currentLiquidBalance:
          (json['currentLiquidBalance'] as num?)?.toDouble() ?? 0,
      avgMonthlyOperatingExpense:
          (json['avgMonthlyOperatingExpense'] as num?)?.toDouble() ?? 0,
      totalOpenReceivable:
          (json['totalOpenReceivable'] as num?)?.toDouble() ?? 0,
      totalOpenPayable: (json['totalOpenPayable'] as num?)?.toDouble() ?? 0,
      buckets: (json['buckets'] as List<dynamic>?)
              ?.map(
                  (e) => CashFlowBucketDto.fromJson(e as Map<String, dynamic>))
              .toList() ??
          const [],
      latePaymentRisks: (json['latePaymentRisks'] as List<dynamic>?)
              ?.map((e) => LatePaymentRiskCustomerDto.fromJson(
                  e as Map<String, dynamic>))
              .toList() ??
          const [],
    );
  }
}

class CashBankEntryDto {
  final DateTime date;
  final String voucherNo;
  final String voucherType;
  final String particulars;
  final String narration;
  final double receiptAmount;
  final double paymentAmount;
  final double runningBalance;
  final int journalId;
  final int? sourceInvoiceId;
  final bool isAutoGenerated;

  const CashBankEntryDto({
    required this.date,
    required this.voucherNo,
    required this.voucherType,
    required this.particulars,
    required this.narration,
    required this.receiptAmount,
    required this.paymentAmount,
    required this.runningBalance,
    this.journalId = 0,
    this.sourceInvoiceId,
    this.isAutoGenerated = false,
  });

  factory CashBankEntryDto.fromJson(Map<String, dynamic> json) {
    return CashBankEntryDto(
      date: DateTime.tryParse(json['date'] as String? ?? '') ?? DateTime.now(),
      voucherNo: json['voucherNo'] as String? ?? '',
      voucherType: json['voucherType'] as String? ?? '',
      particulars: json['particulars'] as String? ?? '',
      narration: json['narration'] as String? ?? '',
      receiptAmount: (json['receiptAmount'] as num?)?.toDouble() ?? 0,
      paymentAmount: (json['paymentAmount'] as num?)?.toDouble() ?? 0,
      runningBalance: (json['runningBalance'] as num?)?.toDouble() ?? 0,
      journalId: (json['journalId'] as num?)?.toInt() ?? 0,
      sourceInvoiceId: (json['sourceInvoiceId'] as num?)?.toInt(),
      isAutoGenerated: json['isAutoGenerated'] as bool? ?? false,
    );
  }
}

class CashBankBookDto {
  final String accountName;
  final double openingBalance;
  final List<CashBankEntryDto> entries;
  final double closingBalance;

  const CashBankBookDto({
    required this.accountName,
    required this.openingBalance,
    this.entries = const [],
    required this.closingBalance,
  });

  factory CashBankBookDto.fromJson(Map<String, dynamic> json) {
    return CashBankBookDto(
      accountName: json['accountName'] as String? ?? '',
      openingBalance: (json['openingBalance'] as num?)?.toDouble() ?? 0,
      entries: (json['entries'] as List<dynamic>?)
              ?.map((e) => CashBankEntryDto.fromJson(e as Map<String, dynamic>))
              .toList() ??
          const [],
      closingBalance: (json['closingBalance'] as num?)?.toDouble() ?? 0,
    );
  }
}

class PartyWiseSummaryDto {
  final int partyId;
  final String partyName;
  final int invoiceCount;
  final double totalGrossAmount;
  final double totalDiscount;
  final double totalTaxAmount;
  final double totalNetAmount;

  const PartyWiseSummaryDto({
    required this.partyId,
    required this.partyName,
    required this.invoiceCount,
    required this.totalGrossAmount,
    required this.totalDiscount,
    required this.totalTaxAmount,
    required this.totalNetAmount,
  });

  factory PartyWiseSummaryDto.fromJson(Map<String, dynamic> json) {
    return PartyWiseSummaryDto(
      partyId: (json['partyId'] as num?)?.toInt() ?? 0,
      partyName: json['partyName'] as String? ?? '',
      invoiceCount: (json['invoiceCount'] as num?)?.toInt() ?? 0,
      totalGrossAmount: (json['totalGrossAmount'] as num?)?.toDouble() ?? 0,
      totalDiscount: (json['totalDiscount'] as num?)?.toDouble() ?? 0,
      totalTaxAmount: (json['totalTaxAmount'] as num?)?.toDouble() ?? 0,
      totalNetAmount: (json['totalNetAmount'] as num?)?.toDouble() ?? 0,
    );
  }
}

class ProductWiseSummaryDto {
  final int productId;
  final String productName;
  final double totalQuantity;
  final double totalAmount;

  const ProductWiseSummaryDto({
    required this.productId,
    required this.productName,
    required this.totalQuantity,
    required this.totalAmount,
  });

  factory ProductWiseSummaryDto.fromJson(Map<String, dynamic> json) {
    return ProductWiseSummaryDto(
      productId: (json['productId'] as num?)?.toInt() ?? 0,
      productName: json['productName'] as String? ?? '',
      totalQuantity: (json['totalQuantity'] as num?)?.toDouble() ?? 0,
      totalAmount: ((json['totalSalesValue'] ?? json['totalPurchaseValue']) as num?)
              ?.toDouble() ??
          0,
    );
  }
}

class ReportTaxSummaryDto {
  final String taxType;
  final double totalTaxAmount;

  const ReportTaxSummaryDto({
    required this.taxType,
    required this.totalTaxAmount,
  });

  factory ReportTaxSummaryDto.fromJson(Map<String, dynamic> json) {
    return ReportTaxSummaryDto(
      taxType: json['taxType'] as String? ?? '',
      totalTaxAmount: (json['totalTaxAmount'] as num?)?.toDouble() ?? 0,
    );
  }
}

class StockStatementDto {
  final int productId;
  final String productCode;
  final String productName;
  final String category;
  final String unit;
  final double openingQty;
  final double inwardQty;
  final double outwardQty;
  final double closingQty;
  final double closingValue;

  const StockStatementDto({
    required this.productId,
    required this.productCode,
    required this.productName,
    required this.category,
    required this.unit,
    required this.openingQty,
    required this.inwardQty,
    required this.outwardQty,
    required this.closingQty,
    required this.closingValue,
  });

  factory StockStatementDto.fromJson(Map<String, dynamic> json) {
    return StockStatementDto(
      productId: (json['productId'] as num?)?.toInt() ?? 0,
      productCode: json['productCode'] as String? ?? '',
      productName: json['productName'] as String? ?? '',
      category: json['category'] as String? ?? '',
      unit: json['unit'] as String? ?? '',
      openingQty: (json['openingQty'] as num?)?.toDouble() ?? 0,
      inwardQty: (json['inwardQty'] as num?)?.toDouble() ?? 0,
      outwardQty: (json['outwardQty'] as num?)?.toDouble() ?? 0,
      closingQty: (json['closingQty'] as num?)?.toDouble() ?? 0,
      closingValue: (json['closingValue'] as num?)?.toDouble() ?? 0,
    );
  }
}

class StockValuationDto {
  final int productId;
  final String productCode;
  final String productName;
  final String category;
  final double currentStock;
  final double avgCostPrice;
  final double totalValue;

  const StockValuationDto({
    required this.productId,
    required this.productCode,
    required this.productName,
    required this.category,
    required this.currentStock,
    required this.avgCostPrice,
    required this.totalValue,
  });

  factory StockValuationDto.fromJson(Map<String, dynamic> json) {
    return StockValuationDto(
      productId: (json['productId'] as num?)?.toInt() ?? 0,
      productCode: json['productCode'] as String? ?? '',
      productName: json['productName'] as String? ?? '',
      category: json['category'] as String? ?? '',
      currentStock: (json['currentStock'] as num?)?.toDouble() ?? 0,
      avgCostPrice: (json['avgCostPrice'] as num?)?.toDouble() ?? 0,
      totalValue: (json['totalValue'] as num?)?.toDouble() ?? 0,
    );
  }
}

class NonMovingStockDto {
  final int productId;
  final String productCode;
  final String productName;
  final String category;
  final double currentStock;
  final DateTime? lastTransactionDate;
  final int daysSinceLastTransaction;

  const NonMovingStockDto({
    required this.productId,
    required this.productCode,
    required this.productName,
    required this.category,
    required this.currentStock,
    this.lastTransactionDate,
    required this.daysSinceLastTransaction,
  });

  factory NonMovingStockDto.fromJson(Map<String, dynamic> json) {
    final rawDate = json['lastTransactionDate'] as String?;
    return NonMovingStockDto(
      productId: (json['productId'] as num?)?.toInt() ?? 0,
      productCode: json['productCode'] as String? ?? '',
      productName: json['productName'] as String? ?? '',
      category: json['category'] as String? ?? '',
      currentStock: (json['currentStock'] as num?)?.toDouble() ?? 0,
      lastTransactionDate:
          rawDate != null ? DateTime.tryParse(rawDate) : null,
      daysSinceLastTransaction:
          (json['daysSinceLastTransaction'] as num?)?.toInt() ?? 0,
    );
  }
}

class ReorderLevelDto {
  final int productId;
  final String productCode;
  final String productName;
  final String category;
  final double currentStock;
  final double reorderLevel;
  final double shortfall;

  const ReorderLevelDto({
    required this.productId,
    required this.productCode,
    required this.productName,
    required this.category,
    required this.currentStock,
    required this.reorderLevel,
    required this.shortfall,
  });

  factory ReorderLevelDto.fromJson(Map<String, dynamic> json) {
    return ReorderLevelDto(
      productId: (json['productId'] as num?)?.toInt() ?? 0,
      productCode: json['productCode'] as String? ?? '',
      productName: json['productName'] as String? ?? '',
      category: json['category'] as String? ?? '',
      currentStock: (json['currentStock'] as num?)?.toDouble() ?? 0,
      reorderLevel: (json['reorderLevel'] as num?)?.toDouble() ?? 0,
      shortfall: (json['shortfall'] as num?)?.toDouble() ?? 0,
    );
  }
}

class ItemWiseGrossProfitDto {
  final int productId;
  final String productCode;
  final String productName;
  final String category;
  final double saleQty;
  final double saleValue;
  final double cogs;
  final double grossProfit;
  final double gpMarginPercent;

  const ItemWiseGrossProfitDto({
    required this.productId,
    required this.productCode,
    required this.productName,
    required this.category,
    required this.saleQty,
    required this.saleValue,
    required this.cogs,
    required this.grossProfit,
    required this.gpMarginPercent,
  });

  factory ItemWiseGrossProfitDto.fromJson(Map<String, dynamic> json) {
    return ItemWiseGrossProfitDto(
      productId: (json['productId'] as num?)?.toInt() ?? 0,
      productCode: json['productCode'] as String? ?? '',
      productName: json['productName'] as String? ?? '',
      category: json['category'] as String? ?? '',
      saleQty: (json['saleQty'] as num?)?.toDouble() ?? 0,
      saleValue: (json['saleValue'] as num?)?.toDouble() ?? 0,
      cogs: ((json['cogs'] ?? json['COGS']) as num?)?.toDouble() ?? 0,
      grossProfit: (json['grossProfit'] as num?)?.toDouble() ?? 0,
      gpMarginPercent:
          ((json['gpMarginPercent'] ?? json['GPMarginPercent']) as num?)
                  ?.toDouble() ??
              0,
    );
  }
}
