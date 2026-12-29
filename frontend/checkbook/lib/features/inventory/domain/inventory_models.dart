import '../../../core/utils/api_date.dart';

class ProductDto {
  final int id;
  final int? companyId;
  final String productCode;
  final String productName;
  final String category;
  final String productGroup;
  final String unit;
  final double unitsPerBox;
  final String volumePerUnit;
  final double mrp;
  final double purchasePrice;
  final double salePrice;
  final double gstPercent;
  final double currentStock;
  final double reorderLevel;
  final bool isActive;
  final bool isStockItem;
  final String hsnCode;
  final String barcode;
  final String description;

  const ProductDto({
    required this.id,
    this.companyId,
    required this.productCode,
    required this.productName,
    required this.category,
    this.productGroup = '',
    required this.unit,
    this.unitsPerBox = 1.0,
    this.volumePerUnit = '',
    this.mrp = 0.0,
    required this.purchasePrice,
    required this.salePrice,
    required this.gstPercent,
    required this.currentStock,
    required this.reorderLevel,
    required this.isActive,
    required this.isStockItem,
    required this.hsnCode,
    required this.barcode,
    required this.description,
  });

  factory ProductDto.fromJson(Map<String, dynamic> json) {
    return ProductDto(
      id: (json['id'] as num?)?.toInt() ?? 0,
      companyId: (json['companyId'] as num?)?.toInt(),
      productCode: json['productCode'] as String? ?? '',
      productName: json['productName'] as String? ?? '',
      category: json['category'] as String? ?? '',
      productGroup: json['productGroup'] as String? ?? '',
      unit: json['unit'] as String? ?? 'PCS',
      unitsPerBox: (json['unitsPerBox'] as num?)?.toDouble() ?? 1.0,
      volumePerUnit: json['volumePerUnit'] as String? ?? '',
      mrp: (json['mrp'] as num?)?.toDouble() ?? 0.0,
      purchasePrice: (json['purchasePrice'] as num?)?.toDouble() ?? 0.0,
      salePrice: (json['salePrice'] as num?)?.toDouble() ?? 0.0,
      gstPercent: (json['gstPercent'] as num?)?.toDouble() ?? 0.0,
      currentStock: (json['currentStock'] as num?)?.toDouble() ?? 0.0,
      reorderLevel: (json['reorderLevel'] as num?)?.toDouble() ?? 0.0,
      isActive: json['isActive'] as bool? ?? true,
      isStockItem: json['isStockItem'] as bool? ?? true,
      hsnCode: json['hsnCode'] as String? ?? '',
      barcode: json['barcode'] as String? ?? '',
      description: json['description'] as String? ?? '',
    );
  }
}

class ProductCreateDto {
  final String productCode;
  final String productName;
  final String category;
  final String productGroup;
  final String unit;
  final double unitsPerBox;
  final String volumePerUnit;
  final double mrp;
  final double purchasePrice;
  final double salePrice;
  final double gstPercent;
  final double reorderLevel;
  final double openingStock;
  final DateTime? openingStockDate;
  final String hsnCode;
  final String barcode;
  final String description;
  final bool isStockItem;

  const ProductCreateDto({
    required this.productCode,
    required this.productName,
    this.category = '',
    this.productGroup = '',
    this.unit = 'PCS',
    this.unitsPerBox = 1.0,
    this.volumePerUnit = '',
    this.mrp = 0.0,
    required this.purchasePrice,
    required this.salePrice,
    required this.gstPercent,
    this.reorderLevel = 0,
    this.openingStock = 0,
    this.openingStockDate,
    this.hsnCode = '',
    this.barcode = '',
    this.description = '',
    this.isStockItem = true,
  });

  Map<String, dynamic> toJson() => {
        'productCode': productCode,
        'productName': productName,
        'category': category,
        'productGroup': productGroup,
        'unit': unit,
        'unitsPerBox': unitsPerBox,
        'volumePerUnit': volumePerUnit,
        'mrp': mrp,
        'purchasePrice': purchasePrice,
        'salePrice': salePrice,
        'gstPercent': gstPercent,
        'reorderLevel': reorderLevel,
        'openingStock': openingStock,
        if (openingStockDate != null)
          'openingStockDate': formatApiDateUtcMidnight(openingStockDate!),
        'hsnCode': hsnCode,
        'barcode': barcode,
        'description': description,
        'isStockItem': isStockItem,
      };
}

class WarehouseDto {
  final int id;
  final String warehouseCode;
  final String warehouseName;
  final bool isActive;

  const WarehouseDto({
    required this.id,
    required this.warehouseCode,
    required this.warehouseName,
    required this.isActive,
  });

  factory WarehouseDto.fromJson(Map<String, dynamic> json) {
    return WarehouseDto(
      id: (json['id'] as num?)?.toInt() ?? 0,
      warehouseCode: json['warehouseCode'] as String? ?? '',
      warehouseName: json['warehouseName'] as String? ?? '',
      isActive: json['isActive'] as bool? ?? true,
    );
  }
}

class WarehouseCreateDto {
  final String warehouseCode;
  final String warehouseName;

  const WarehouseCreateDto({
    required this.warehouseCode,
    required this.warehouseName,
  });

  Map<String, dynamic> toJson() => {
        'warehouseCode': warehouseCode,
        'warehouseName': warehouseName,
      };
}

class ExpiringStockDto {
  final int productId;
  final String productName;
  final String? batchNo;
  final DateTime expiryDate;
  final double remainingQty;
  final int daysLeft;
  final String status;

  const ExpiringStockDto({
    required this.productId,
    required this.productName,
    this.batchNo,
    required this.expiryDate,
    required this.remainingQty,
    required this.daysLeft,
    required this.status,
  });

  factory ExpiringStockDto.fromJson(Map<String, dynamic> json) {
    return ExpiringStockDto(
      productId: (json['productId'] as num?)?.toInt() ?? 0,
      productName: json['productName'] as String? ?? '',
      batchNo: json['batchNo'] as String?,
      expiryDate: DateTime.tryParse(json['expiryDate'] as String? ?? '') ??
          DateTime.now(),
      remainingQty: (json['remainingQty'] as num?)?.toDouble() ?? 0.0,
      daysLeft: (json['daysLeft'] as num?)?.toInt() ?? 0,
      status: json['status'] as String? ?? '',
    );
  }
}

class ProductCategoryDto {
  final int id;
  final int? companyId;
  final String name;
  final String description;
  final bool isActive;

  const ProductCategoryDto({
    required this.id,
    this.companyId,
    required this.name,
    this.description = '',
    this.isActive = true,
  });

  factory ProductCategoryDto.fromJson(Map<String, dynamic> json) {
    return ProductCategoryDto(
      id: (json['id'] as num?)?.toInt() ?? 0,
      companyId: (json['companyId'] as num?)?.toInt(),
      name: json['name'] as String? ?? '',
      description: json['description'] as String? ?? '',
      isActive: json['isActive'] as bool? ?? true,
    );
  }
}

class ProductGroupDto {
  final int id;
  final int? companyId;
  final String name;
  final String description;
  final bool isActive;

  const ProductGroupDto({
    required this.id,
    this.companyId,
    required this.name,
    this.description = '',
    this.isActive = true,
  });

  factory ProductGroupDto.fromJson(Map<String, dynamic> json) {
    return ProductGroupDto(
      id: (json['id'] as num?)?.toInt() ?? 0,
      companyId: (json['companyId'] as num?)?.toInt(),
      name: json['name'] as String? ?? '',
      description: json['description'] as String? ?? '',
      isActive: json['isActive'] as bool? ?? true,
    );
  }
}

class ProductMasterNameDto {
  final String name;
  final String description;

  const ProductMasterNameDto({
    required this.name,
    this.description = '',
  });

  Map<String, dynamic> toJson() => {
        'name': name,
        'description': description,
      };
}

class ProductLedgerEntryDto {
  final DateTime date;
  final String documentType;
  final String documentNo;
  final String description;
  final double inward;
  final double outward;
  final double balance;
  final double costPrice;
  final double totalValue;

  const ProductLedgerEntryDto({
    required this.date,
    required this.documentType,
    required this.documentNo,
    required this.description,
    required this.inward,
    required this.outward,
    required this.balance,
    required this.costPrice,
    required this.totalValue,
  });

  factory ProductLedgerEntryDto.fromJson(Map<String, dynamic> json) {
    return ProductLedgerEntryDto(
      date: DateTime.tryParse(json['date'] as String? ?? '') ?? DateTime.now(),
      documentType: json['documentType'] as String? ?? '',
      documentNo: json['documentNo'] as String? ?? '',
      description: json['description'] as String? ?? '',
      inward: (json['inward'] as num?)?.toDouble() ?? 0.0,
      outward: (json['outward'] as num?)?.toDouble() ?? 0.0,
      balance: (json['balance'] as num?)?.toDouble() ?? 0.0,
      costPrice: (json['costPrice'] as num?)?.toDouble() ?? 0.0,
      totalValue: (json['totalValue'] as num?)?.toDouble() ?? 0.0,
    );
  }
}
