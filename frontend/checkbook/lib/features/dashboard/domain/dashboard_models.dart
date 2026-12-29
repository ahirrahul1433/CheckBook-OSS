class DashboardInitDto {
  final DashboardKpiDto kpis;
  final DashboardPendingActionDto pendingActions;
  final List<DashboardInventoryAlertDto> inventoryAlerts;

  DashboardInitDto({
    required this.kpis,
    required this.pendingActions,
    required this.inventoryAlerts,
  });

  factory DashboardInitDto.fromJson(Map<String, dynamic> json) {
    return DashboardInitDto(
      kpis: DashboardKpiDto.fromJson(
          (json['kpis'] as Map<String, dynamic>?) ?? const {}),
      pendingActions: DashboardPendingActionDto.fromJson(
          (json['pendingActions'] as Map<String, dynamic>?) ?? const {}),
      inventoryAlerts: (json['inventoryAlerts'] as List<dynamic>?)
              ?.map((e) =>
                  DashboardInventoryAlertDto.fromJson(e as Map<String, dynamic>))
              .toList() ??
          const [],
    );
  }
}

class DashboardKpiDto {
  final num todaysSales;
  final num monthlySales;
  final num receivable;
  final num payable;
  final num cashBalance;
  final num bankBalance;
  final num stockValue;
  final num netProfit;

  DashboardKpiDto({
    required this.todaysSales,
    required this.monthlySales,
    required this.receivable,
    required this.payable,
    required this.cashBalance,
    required this.bankBalance,
    required this.stockValue,
    required this.netProfit,
  });

  factory DashboardKpiDto.fromJson(Map<String, dynamic> json) {
    return DashboardKpiDto(
      todaysSales: json['todaysSales'] ?? 0,
      monthlySales: json['monthlySales'] ?? 0,
      receivable: json['receivable'] ?? 0,
      payable: json['payable'] ?? 0,
      cashBalance: json['cashBalance'] ?? 0,
      bankBalance: json['bankBalance'] ?? 0,
      stockValue: json['stockValue'] ?? 0,
      netProfit: json['netProfit'] ?? 0,
    );
  }
}

class DashboardPendingActionDto {
  final int unpostedVouchers;
  final int overdueReceivables;
  final int lowStock;
  final int expiringStockCount;
  final int pendingChequesCount;

  DashboardPendingActionDto({
    required this.unpostedVouchers,
    required this.overdueReceivables,
    required this.lowStock,
    this.expiringStockCount = 0,
    this.pendingChequesCount = 0,
  });

  factory DashboardPendingActionDto.fromJson(Map<String, dynamic> json) {
    return DashboardPendingActionDto(
      unpostedVouchers: (json['unpostedVouchers'] as num?)?.toInt() ?? 0,
      overdueReceivables: (json['overdueReceivables'] as num?)?.toInt() ?? 0,
      lowStock: (json['lowStock'] as num?)?.toInt() ?? 0,
      expiringStockCount: (json['expiringStockCount'] as num?)?.toInt() ?? 0,
      pendingChequesCount: (json['pendingChequesCount'] as num?)?.toInt() ?? 0,
    );
  }
}

class DashboardInventoryAlertDto {
  final int productId;
  final String productCode;
  final String productName;
  final num currentStock;
  final num reorderLevel;

  DashboardInventoryAlertDto({
    required this.productId,
    required this.productCode,
    required this.productName,
    required this.currentStock,
    required this.reorderLevel,
  });

  factory DashboardInventoryAlertDto.fromJson(Map<String, dynamic> json) {
    return DashboardInventoryAlertDto(
      productId: (json['productId'] as num?)?.toInt() ?? 0,
      productCode: json['productCode'] as String? ?? '',
      productName: json['productName'] as String? ?? '',
      currentStock: json['currentStock'] ?? 0,
      reorderLevel: json['reorderLevel'] ?? 0,
    );
  }
}

class DashboardTrendPointDto {
  final DateTime date;
  final String periodLabel;
  final num salesAmount;
  final num purchaseAmount;
  final num profitAmount;

  DashboardTrendPointDto({
    required this.date,
    required this.periodLabel,
    required this.salesAmount,
    required this.purchaseAmount,
    required this.profitAmount,
  });

  factory DashboardTrendPointDto.fromJson(Map<String, dynamic> json) {
    return DashboardTrendPointDto(
      date: DateTime.tryParse(json['date']?.toString() ?? '') ??
          DateTime.fromMillisecondsSinceEpoch(0, isUtc: true),
      periodLabel: json['periodLabel'] as String? ?? '',
      salesAmount: json['salesAmount'] ?? 0,
      purchaseAmount: json['purchaseAmount'] ?? 0,
      profitAmount: json['profitAmount'] ?? 0,
    );
  }
}

class DashboardWidgetsDto {
  final List<DashboardRecentTransactionDto> recentTransactions;
  final List<DashboardTopCustomerDto> topCustomers;
  final List<DashboardFastMovingProductDto> fastMovingProducts;
  final DashboardAgeingBucketsDto receivableAgeing;
  final DashboardAgeingBucketsDto payableAgeing;

  DashboardWidgetsDto({
    required this.recentTransactions,
    required this.topCustomers,
    required this.fastMovingProducts,
    required this.receivableAgeing,
    required this.payableAgeing,
  });

  factory DashboardWidgetsDto.fromJson(Map<String, dynamic> json) {
    return DashboardWidgetsDto(
      recentTransactions: (json['recentTransactions'] as List<dynamic>?)
              ?.map((e) => DashboardRecentTransactionDto.fromJson(
                  e as Map<String, dynamic>))
              .toList() ??
          const [],
      topCustomers: (json['topCustomers'] as List<dynamic>?)
              ?.map((e) =>
                  DashboardTopCustomerDto.fromJson(e as Map<String, dynamic>))
              .toList() ??
          const [],
      fastMovingProducts: (json['fastMovingProducts'] as List<dynamic>?)
              ?.map((e) => DashboardFastMovingProductDto.fromJson(
                  e as Map<String, dynamic>))
              .toList() ??
          const [],
      receivableAgeing: DashboardAgeingBucketsDto.fromJson(
          (json['receivableAgeing'] as Map<String, dynamic>?) ?? const {}),
      payableAgeing: DashboardAgeingBucketsDto.fromJson(
          (json['payableAgeing'] as Map<String, dynamic>?) ?? const {}),
    );
  }
}

class DashboardRecentTransactionDto {
  final DateTime date;
  final String voucherNo;
  final String type;
  final String narration;
  final num amount;
  final String status;

  DashboardRecentTransactionDto({
    required this.date,
    required this.voucherNo,
    required this.type,
    required this.narration,
    required this.amount,
    required this.status,
  });

  factory DashboardRecentTransactionDto.fromJson(Map<String, dynamic> json) {
    return DashboardRecentTransactionDto(
      date: DateTime.tryParse(json['date'] as String? ?? '') ?? DateTime.now(),
      voucherNo: json['voucherNo'] as String? ?? '',
      type: json['type'] as String? ?? '',
      narration: json['narration'] as String? ?? '',
      amount: json['amount'] ?? 0,
      status: json['status'] as String? ?? '',
    );
  }
}

class DashboardTopCustomerDto {
  final int partyId;
  final String partyName;
  final num totalSales;

  DashboardTopCustomerDto({
    required this.partyId,
    required this.partyName,
    required this.totalSales,
  });

  factory DashboardTopCustomerDto.fromJson(Map<String, dynamic> json) {
    return DashboardTopCustomerDto(
      partyId: (json['partyId'] as num?)?.toInt() ?? 0,
      partyName: json['partyName'] as String? ?? '',
      totalSales: json['totalSales'] ?? 0,
    );
  }
}

class DashboardFastMovingProductDto {
  final int productId;
  final String productName;
  final num quantitySold;

  DashboardFastMovingProductDto({
    required this.productId,
    required this.productName,
    required this.quantitySold,
  });

  factory DashboardFastMovingProductDto.fromJson(Map<String, dynamic> json) {
    return DashboardFastMovingProductDto(
      productId: (json['productId'] as num?)?.toInt() ?? 0,
      productName: json['productName'] as String? ?? '',
      quantitySold: json['quantitySold'] ?? 0,
    );
  }
}

class DashboardAgeingBucketsDto {
  final num bucket0To30;
  final num bucket31To60;
  final num bucket61To90;
  final num bucket90Plus;

  DashboardAgeingBucketsDto({
    required this.bucket0To30,
    required this.bucket31To60,
    required this.bucket61To90,
    required this.bucket90Plus,
  });

  factory DashboardAgeingBucketsDto.fromJson(Map<String, dynamic> json) {
    return DashboardAgeingBucketsDto(
      bucket0To30: json['bucket0To30'] ?? 0,
      bucket31To60: json['bucket31To60'] ?? 0,
      bucket61To90: json['bucket61To90'] ?? 0,
      bucket90Plus: json['bucket90Plus'] ?? 0,
    );
  }
}

class HealthCheckItemDto {
  final int entityId;
  final String label;
  final String detail;
  final double? amount;
  final String routeKey;

  const HealthCheckItemDto({
    required this.entityId,
    required this.label,
    required this.detail,
    this.amount,
    required this.routeKey,
  });

  factory HealthCheckItemDto.fromJson(Map<String, dynamic> json) {
    return HealthCheckItemDto(
      entityId: (json['entityId'] as num?)?.toInt() ?? 0,
      label: json['label'] as String? ?? '',
      detail: json['detail'] as String? ?? '',
      amount: (json['amount'] as num?)?.toDouble(),
      routeKey: json['routeKey'] as String? ?? 'dashboard',
    );
  }
}

class HealthCheckCardDto {
  final String key;
  final String title;
  final String severity; // Ok, Warning, Critical
  final int issueCount;
  final String summary;
  final List<HealthCheckItemDto> items;

  const HealthCheckCardDto({
    required this.key,
    required this.title,
    required this.severity,
    required this.issueCount,
    required this.summary,
    this.items = const [],
  });

  factory HealthCheckCardDto.fromJson(Map<String, dynamic> json) {
    return HealthCheckCardDto(
      key: json['key'] as String? ?? '',
      title: json['title'] as String? ?? '',
      severity: json['severity'] as String? ?? 'Ok',
      issueCount: (json['issueCount'] as num?)?.toInt() ?? 0,
      summary: json['summary'] as String? ?? '',
      items: (json['items'] as List<dynamic>?)
              ?.map(
                  (e) => HealthCheckItemDto.fromJson(e as Map<String, dynamic>))
              .toList() ??
          const [],
    );
  }
}

class AccountingHealthReportDto {
  final int companyId;
  final DateTime asOfDate;
  final int healthScore;
  final int totalIssues;
  final List<HealthCheckCardDto> checks;

  const AccountingHealthReportDto({
    required this.companyId,
    required this.asOfDate,
    required this.healthScore,
    required this.totalIssues,
    this.checks = const [],
  });

  factory AccountingHealthReportDto.fromJson(Map<String, dynamic> json) {
    return AccountingHealthReportDto(
      companyId: (json['companyId'] as num?)?.toInt() ?? 0,
      asOfDate: DateTime.tryParse(json['asOfDate'] as String? ?? '') ??
          DateTime.now(),
      healthScore: (json['healthScore'] as num?)?.toInt() ?? 100,
      totalIssues: (json['totalIssues'] as num?)?.toInt() ?? 0,
      checks: (json['checks'] as List<dynamic>?)
              ?.map(
                  (e) => HealthCheckCardDto.fromJson(e as Map<String, dynamic>))
              .toList() ??
          const [],
    );
  }
}
