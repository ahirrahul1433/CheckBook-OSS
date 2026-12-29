import 'package:checkbook/core/utils/api_date.dart';

class PurchaseBillImportItemDto {
  String productName;
  int? matchedProductId;
  String? matchedProductName;
  bool isNewProduct;
  String hsnCode;
  double quantity;
  double freeQuantity;
  double rate;
  double discount;
  double gstPercent;
  double netAmount;

  PurchaseBillImportItemDto({
    required this.productName,
    this.matchedProductId,
    this.matchedProductName,
    this.isNewProduct = true,
    this.hsnCode = '',
    this.quantity = 0,
    this.freeQuantity = 0,
    this.rate = 0,
    this.discount = 0,
    this.gstPercent = 0,
    this.netAmount = 0,
  });

  factory PurchaseBillImportItemDto.fromJson(Map<String, dynamic> json) {
    return PurchaseBillImportItemDto(
      productName: json['productName'] as String? ?? '',
      matchedProductId: (json['matchedProductId'] as num?)?.toInt(),
      matchedProductName: json['matchedProductName'] as String?,
      isNewProduct: json['isNewProduct'] as bool? ?? true,
      hsnCode: json['hsnCode'] as String? ?? '',
      quantity: (json['quantity'] as num?)?.toDouble() ?? 0,
      freeQuantity: (json['freeQuantity'] as num?)?.toDouble() ?? 0,
      rate: (json['rate'] as num?)?.toDouble() ?? 0,
      discount: (json['discount'] as num?)?.toDouble() ?? 0,
      gstPercent: (json['gstPercent'] as num?)?.toDouble() ?? 0,
      netAmount: (json['netAmount'] as num?)?.toDouble() ?? 0,
    );
  }

  Map<String, dynamic> toJson() => {
        'productName': productName,
        'matchedProductId': matchedProductId,
        'matchedProductName': matchedProductName,
        'isNewProduct': isNewProduct,
        'hsnCode': hsnCode,
        'quantity': quantity,
        'freeQuantity': freeQuantity,
        'rate': rate,
        'discount': discount,
        'gstPercent': gstPercent,
        'netAmount': netAmount,
      };
}

class PurchaseBillImportDto {
  String billNo;
  DateTime billDate;
  String supplierName;
  int? matchedSupplierId;
  String? matchedSupplierName;
  bool isNewSupplier;
  double grandTotal;
  bool isDuplicate;
  String? duplicateReason;
  String? validationError;
  List<PurchaseBillImportItemDto> items;
  bool selected;

  PurchaseBillImportDto({
    required this.billNo,
    required this.billDate,
    required this.supplierName,
    this.matchedSupplierId,
    this.matchedSupplierName,
    this.isNewSupplier = true,
    this.grandTotal = 0,
    this.isDuplicate = false,
    this.duplicateReason,
    this.validationError,
    List<PurchaseBillImportItemDto>? items,
    bool? selected,
  })  : items = items ?? <PurchaseBillImportItemDto>[],
        selected = selected ?? !isDuplicate;

  factory PurchaseBillImportDto.fromJson(Map<String, dynamic> json) {
    final isDup = json['isDuplicate'] as bool? ?? false;
    final rawDate = json['billDate'] as String?;
    final parsedDate =
        rawDate != null ? DateTime.tryParse(rawDate) ?? DateTime.now() : DateTime.now();
    return PurchaseBillImportDto(
      billNo: json['billNo'] as String? ?? '',
      billDate: parsedDate,
      supplierName: json['supplierName'] as String? ?? '',
      matchedSupplierId: (json['matchedSupplierId'] as num?)?.toInt(),
      matchedSupplierName: json['matchedSupplierName'] as String?,
      isNewSupplier: json['isNewSupplier'] as bool? ?? true,
      grandTotal: (json['grandTotal'] as num?)?.toDouble() ?? 0,
      isDuplicate: isDup,
      duplicateReason: json['duplicateReason'] as String?,
      validationError: json['validationError'] as String?,
      items: (json['items'] as List<dynamic>?)
              ?.map((e) =>
                  PurchaseBillImportItemDto.fromJson(e as Map<String, dynamic>))
              .toList() ??
          <PurchaseBillImportItemDto>[],
      selected: !isDup,
    );
  }

  Map<String, dynamic> toJson() => {
        'billNo': billNo,
        'billDate': formatApiDateUtcMidnight(billDate),
        'supplierName': supplierName,
        'matchedSupplierId': matchedSupplierId,
        'matchedSupplierName': matchedSupplierName,
        'isNewSupplier': isNewSupplier,
        'grandTotal': grandTotal,
        'isDuplicate': isDuplicate,
        'duplicateReason': duplicateReason,
        'validationError': validationError,
        'items': items.map((i) => i.toJson()).toList(),
      };
}

class PurchaseBillBulkParseResponseDto {
  final String detectedFormat;
  final int totalBills;
  final int totalItems;
  final double grandTotal;
  final int duplicateCount;
  final List<PurchaseBillImportDto> bills;
  final List<String> warnings;

  const PurchaseBillBulkParseResponseDto({
    required this.detectedFormat,
    required this.totalBills,
    required this.totalItems,
    required this.grandTotal,
    required this.duplicateCount,
    required this.bills,
    required this.warnings,
  });

  factory PurchaseBillBulkParseResponseDto.fromJson(Map<String, dynamic> json) {
    return PurchaseBillBulkParseResponseDto(
      detectedFormat: json['detectedFormat'] as String? ?? '',
      totalBills: (json['totalBills'] as num?)?.toInt() ?? 0,
      totalItems: (json['totalItems'] as num?)?.toInt() ?? 0,
      grandTotal: (json['grandTotal'] as num?)?.toDouble() ?? 0,
      duplicateCount: (json['duplicateCount'] as num?)?.toInt() ?? 0,
      bills: (json['bills'] as List<dynamic>?)
              ?.map((e) =>
                  PurchaseBillImportDto.fromJson(e as Map<String, dynamic>))
              .toList() ??
          <PurchaseBillImportDto>[],
      warnings: (json['warnings'] as List<dynamic>?)
              ?.map((e) => e.toString())
              .toList() ??
          <String>[],
    );
  }
}

class PurchaseBillBulkCommitResponseDto {
  final int importedCount;
  final int skippedCount;
  final int createdSuppliersCount;
  final int createdProductsCount;
  final List<String> errors;

  const PurchaseBillBulkCommitResponseDto({
    required this.importedCount,
    required this.skippedCount,
    required this.createdSuppliersCount,
    required this.createdProductsCount,
    required this.errors,
  });

  factory PurchaseBillBulkCommitResponseDto.fromJson(
      Map<String, dynamic> json) {
    return PurchaseBillBulkCommitResponseDto(
      importedCount: (json['importedCount'] as num?)?.toInt() ?? 0,
      skippedCount: (json['skippedCount'] as num?)?.toInt() ?? 0,
      createdSuppliersCount:
          (json['createdSuppliersCount'] as num?)?.toInt() ?? 0,
      createdProductsCount:
          (json['createdProductsCount'] as num?)?.toInt() ?? 0,
      errors: (json['errors'] as List<dynamic>?)
              ?.map((e) => e.toString())
              .toList() ??
          <String>[],
    );
  }
}
