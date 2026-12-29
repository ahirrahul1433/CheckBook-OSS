import '../../../core/utils/api_date.dart';

class BulkImportRowDto {
  int rowNumber;
  int originalRowNumber;
  String productName;
  String productCode;
  String category;
  String productGroup;
  String hsnCode;
  String unit;
  int unitsPerBox;
  String volumePerUnit;
  double gstPercent;
  double purchasePrice;
  double salePrice;
  double mrp;
  double reorderLevel;
  double openingStock;
  String description;

  String partyName;
  String accountName;
  String accountCode;
  String city;
  String area;
  String pincode;
  String mobileNo;
  String gstin;
  String pan;
  String registrationType;
  String aliasName;
  String stateCode;
  int creditDays;
  double openingBalance;
  String openingBalanceType;
  String contactPerson;
  String address;
  String email;
  String accountGroup;
  double creditLimit;
  DateTime? openingDate;
  DateTime? openingAsOnDate;
  String sourceLedgerId;

  bool isDuplicate;
  String? duplicateReason;
  String matchStatus;
  bool needsReview;
  String? reviewReason;
  int? matchedPartyId;
  List<String> validationErrors;
  bool selected;

  BulkImportRowDto({
    required this.rowNumber,
    int? originalRowNumber,
    this.productName = '',
    this.productCode = '',
    this.category = '',
    this.productGroup = '',
    this.hsnCode = '',
    this.unit = 'PCS',
    this.unitsPerBox = 1,
    this.volumePerUnit = '',
    this.gstPercent = 0,
    this.purchasePrice = 0,
    this.salePrice = 0,
    this.mrp = 0,
    this.reorderLevel = 0,
    this.openingStock = 0,
    this.description = '',
    this.partyName = '',
    this.accountName = '',
    this.accountCode = '',
    this.city = '',
    this.area = '',
    this.pincode = '',
    this.mobileNo = '',
    this.gstin = '',
    this.pan = '',
    this.registrationType = '',
    this.aliasName = '',
    this.stateCode = '',
    this.creditDays = 0,
    this.openingBalance = 0,
    this.openingBalanceType = '',
    this.contactPerson = '',
    this.address = '',
    this.email = '',
    this.accountGroup = '',
    this.creditLimit = 0,
    this.openingDate,
    this.openingAsOnDate,
    this.sourceLedgerId = '',
    this.isDuplicate = false,
    this.duplicateReason,
    this.matchStatus = '',
    this.needsReview = false,
    this.reviewReason,
    this.matchedPartyId,
    List<String>? validationErrors,
    bool? selected,
  })  : originalRowNumber = originalRowNumber ?? rowNumber,
        validationErrors = validationErrors ?? <String>[],
        selected = selected ??
            (!isDuplicate && (validationErrors == null || validationErrors.isEmpty));

  bool get isInvalid => validationErrors.isNotEmpty;
  String get statusLabel {
    if (isInvalid) return 'Invalid';
    if (isDuplicate) {
      return matchStatus == 'ExistingPartyMatch' ? 'Existing Match' : 'Duplicate';
    }
    if (needsReview) return 'Review';
    return 'Ready';
  }

  factory BulkImportRowDto.fromJson(Map<String, dynamic> json) {
    final errors = (json['validationErrors'] as List<dynamic>?)
            ?.map((e) => e.toString())
            .toList() ??
        <String>[];
    final isDup = json['isDuplicate'] as bool? ?? false;
    return BulkImportRowDto(
      rowNumber: (json['rowNumber'] as num?)?.toInt() ?? 0,
      originalRowNumber: (json['originalRowNumber'] as num?)?.toInt(),
      productName: json['productName'] as String? ?? '',
      productCode: json['productCode'] as String? ?? '',
      category: json['category'] as String? ?? '',
      productGroup: json['productGroup'] as String? ?? '',
      hsnCode: json['hsnCode'] as String? ?? '',
      unit: json['unit'] as String? ?? 'PCS',
      unitsPerBox: (json['unitsPerBox'] as num?)?.toInt() ?? 1,
      volumePerUnit: json['volumePerUnit'] as String? ?? '',
      gstPercent: (json['gstPercent'] as num?)?.toDouble() ?? 0,
      purchasePrice: (json['purchasePrice'] as num?)?.toDouble() ?? 0,
      salePrice: (json['salePrice'] as num?)?.toDouble() ?? 0,
      mrp: (json['mrp'] as num?)?.toDouble() ?? 0,
      reorderLevel: (json['reorderLevel'] as num?)?.toDouble() ?? 0,
      openingStock: (json['openingStock'] as num?)?.toDouble() ?? 0,
      description: json['description'] as String? ?? '',
      partyName: json['partyName'] as String? ?? '',
      accountName: json['accountName'] as String? ?? '',
      accountCode: json['accountCode'] as String? ?? '',
      city: json['city'] as String? ?? '',
      area: json['area'] as String? ?? '',
      pincode: json['pincode'] as String? ?? '',
      mobileNo: json['mobileNo'] as String? ?? '',
      gstin: json['gstin'] as String? ?? '',
      pan: json['pan'] as String? ?? '',
      registrationType: json['registrationType'] as String? ?? '',
      aliasName: json['aliasName'] as String? ?? '',
      stateCode: json['stateCode'] as String? ?? '',
      creditDays: (json['creditDays'] as num?)?.toInt() ?? 0,
      openingBalance: (json['openingBalance'] as num?)?.toDouble() ?? 0,
      openingBalanceType: json['openingBalanceType'] as String? ?? '',
      contactPerson: json['contactPerson'] as String? ?? '',
      address: json['address'] as String? ?? '',
      email: json['email'] as String? ?? '',
      accountGroup: json['accountGroup'] as String? ?? '',
      creditLimit: (json['creditLimit'] as num?)?.toDouble() ?? 0,
      openingDate: json['openingDate'] != null
          ? DateTime.tryParse(json['openingDate'].toString())
          : null,
      openingAsOnDate: json['openingAsOnDate'] != null
          ? DateTime.tryParse(json['openingAsOnDate'].toString())
          : null,
      sourceLedgerId: json['sourceLedgerId'] as String? ?? '',
      isDuplicate: isDup,
      duplicateReason: json['duplicateReason'] as String?,
      matchStatus: json['matchStatus'] as String? ?? '',
      needsReview: json['needsReview'] as bool? ?? false,
      reviewReason: json['reviewReason'] as String?,
      matchedPartyId: (json['matchedPartyId'] as num?)?.toInt(),
      validationErrors: errors,
      selected: !isDup && errors.isEmpty,
    );
  }

  Map<String, dynamic> toJson() => {
        'rowNumber': rowNumber,
        'originalRowNumber': originalRowNumber,
        'productName': productName,
        'productCode': productCode,
        if (category.isNotEmpty) 'category': category,
        if (productGroup.isNotEmpty) 'productGroup': productGroup,
        'hsnCode': hsnCode,
        'unit': unit,
        'unitsPerBox': unitsPerBox,
        if (volumePerUnit.isNotEmpty) 'volumePerUnit': volumePerUnit,
        'gstPercent': gstPercent,
        'purchasePrice': purchasePrice,
        'salePrice': salePrice,
        'mrp': mrp,
        'reorderLevel': reorderLevel,
        'openingStock': openingStock,
        if (description.isNotEmpty) 'description': description,
        'partyName': partyName,
        if (accountName.isNotEmpty) 'accountName': accountName,
        if (accountCode.isNotEmpty) 'accountCode': accountCode,
        'city': city,
        if (area.isNotEmpty) 'area': area,
        if (pincode.isNotEmpty) 'pincode': pincode,
        'mobileNo': mobileNo,
        'gstin': gstin,
        if (pan.isNotEmpty) 'pan': pan,
        if (registrationType.isNotEmpty) 'registrationType': registrationType,
        if (aliasName.isNotEmpty) 'aliasName': aliasName,
        'stateCode': stateCode,
        'creditDays': creditDays,
        'openingBalance': openingBalance,
        if (openingBalanceType.isNotEmpty)
          'openingBalanceType': openingBalanceType,
        if (contactPerson.isNotEmpty) 'contactPerson': contactPerson,
        if (address.isNotEmpty) 'address': address,
        if (email.isNotEmpty) 'email': email,
        if (accountGroup.isNotEmpty) 'accountGroup': accountGroup,
        if (creditLimit != 0) 'creditLimit': creditLimit,
        if (openingDate != null)
          'openingDate': formatApiDateUtcMidnight(openingDate!),
        if (openingAsOnDate != null)
          'openingAsOnDate': formatApiDateUtcMidnight(openingAsOnDate!),
        if (sourceLedgerId.isNotEmpty) 'sourceLedgerId': sourceLedgerId,
      };
}

class BulkImportParseResponseDto {
  final String entityType;
  final String sourceFormat;
  final List<BulkImportRowDto> rows;

  const BulkImportParseResponseDto({
    required this.entityType,
    required this.sourceFormat,
    required this.rows,
  });

  factory BulkImportParseResponseDto.fromJson(Map<String, dynamic> json) {
    return BulkImportParseResponseDto(
      entityType: json['entityType'] as String? ?? '',
      sourceFormat: json['sourceFormat'] as String? ?? '',
      rows: (json['rows'] as List<dynamic>?)
              ?.map((e) => BulkImportRowDto.fromJson(e as Map<String, dynamic>))
              .toList() ??
          <BulkImportRowDto>[],
    );
  }
}

class BulkImportReconciliationSummaryDto {
  final int batchId;
  final int importedCount;
  final int skippedCount;
  final double totalOpeningDebit;
  final double totalOpeningCredit;
  final double balanceDifference;

  const BulkImportReconciliationSummaryDto({
    required this.batchId,
    required this.importedCount,
    required this.skippedCount,
    required this.totalOpeningDebit,
    required this.totalOpeningCredit,
    required this.balanceDifference,
  });

  factory BulkImportReconciliationSummaryDto.fromJson(
      Map<String, dynamic> json) {
    return BulkImportReconciliationSummaryDto(
      batchId: (json['batchId'] as num?)?.toInt() ?? 0,
      importedCount: (json['importedCount'] as num?)?.toInt() ?? 0,
      skippedCount: (json['skippedCount'] as num?)?.toInt() ?? 0,
      totalOpeningDebit: (json['totalOpeningDebit'] as num?)?.toDouble() ?? 0,
      totalOpeningCredit:
          (json['totalOpeningCredit'] as num?)?.toDouble() ?? 0,
      balanceDifference: (json['balanceDifference'] as num?)?.toDouble() ?? 0,
    );
  }
}

class BulkImportCommitResponseDto {
  final int importedCount;
  final int skippedCount;
  final List<String> errors;
  final BulkImportReconciliationSummaryDto? reconciliationSummary;

  const BulkImportCommitResponseDto({
    required this.importedCount,
    required this.skippedCount,
    required this.errors,
    this.reconciliationSummary,
  });

  factory BulkImportCommitResponseDto.fromJson(Map<String, dynamic> json) {
    final reconJson = json['reconciliationSummary'] as Map<String, dynamic>?;
    return BulkImportCommitResponseDto(
      importedCount: (json['importedCount'] as num?)?.toInt() ?? 0,
      skippedCount: (json['skippedCount'] as num?)?.toInt() ?? 0,
      errors: (json['errors'] as List<dynamic>?)
              ?.map((e) => e.toString())
              .toList() ??
          const [],
      reconciliationSummary: reconJson != null
          ? BulkImportReconciliationSummaryDto.fromJson(reconJson)
          : null,
    );
  }
}

class XmlGroupPreviewDto {
  String name;
  String parentGroup;
  String nature;
  bool isDuplicate;
  String? validationError;

  XmlGroupPreviewDto({
    required this.name,
    required this.parentGroup,
    required this.nature,
    this.isDuplicate = false,
    this.validationError,
  });

  factory XmlGroupPreviewDto.fromJson(Map<String, dynamic> json) {
    return XmlGroupPreviewDto(
      name: json['name'] as String? ?? '',
      parentGroup: json['parentGroup'] as String? ?? '',
      nature: json['nature'] as String? ?? 'Asset',
      isDuplicate: json['isDuplicate'] as bool? ?? false,
    );
  }

  Map<String, dynamic> toJson() => {
        'name': name,
        'parentGroup': parentGroup,
        'nature': nature,
        'isDuplicate': isDuplicate,
      };
}

class XmlLedgerPreviewDto {
  String name;
  String parentGroup;
  String classification;
  String? partyType;
  String gstin;
  String state;
  double openingBalance;
  bool isDebit;
  bool isDuplicate;
  String? validationError;

  XmlLedgerPreviewDto({
    required this.name,
    required this.parentGroup,
    required this.classification,
    this.partyType,
    this.gstin = '',
    this.state = '',
    this.openingBalance = 0,
    this.isDebit = true,
    this.isDuplicate = false,
    this.validationError,
  });

  factory XmlLedgerPreviewDto.fromJson(Map<String, dynamic> json) {
    return XmlLedgerPreviewDto(
      name: json['name'] as String? ?? '',
      parentGroup: json['parentGroup'] as String? ?? '',
      classification: json['classification'] as String? ?? 'Account',
      partyType: json['partyType'] as String?,
      gstin: json['gstin'] as String? ?? '',
      state: json['state'] as String? ?? '',
      openingBalance: (json['openingBalance'] as num?)?.toDouble() ?? 0,
      isDebit: json['isDebit'] as bool? ?? true,
      isDuplicate: json['isDuplicate'] as bool? ?? false,
    );
  }

  Map<String, dynamic> toJson() => {
        'name': name,
        'parentGroup': parentGroup,
        'classification': classification,
        'partyType': partyType,
        'gstin': gstin,
        'state': state,
        'openingBalance': openingBalance,
        'isDebit': isDebit,
        'isDuplicate': isDuplicate,
      };
}

class XmlStockItemPreviewDto {
  String name;
  String stockGroup;
  String baseUnit;
  String hsnCode;
  double gstPercent;
  double openingQty;
  double openingRate;
  bool isDuplicate;
  String? validationError;

  XmlStockItemPreviewDto({
    required this.name,
    required this.stockGroup,
    required this.baseUnit,
    this.hsnCode = '',
    this.gstPercent = 0,
    this.openingQty = 0,
    this.openingRate = 0,
    this.isDuplicate = false,
    this.validationError,
  });

  factory XmlStockItemPreviewDto.fromJson(Map<String, dynamic> json) {
    return XmlStockItemPreviewDto(
      name: json['name'] as String? ?? '',
      stockGroup: json['stockGroup'] as String? ?? '',
      baseUnit: json['baseUnit'] as String? ?? 'PCS',
      hsnCode: json['hsnCode'] as String? ?? '',
      gstPercent: (json['gstPercent'] as num?)?.toDouble() ?? 0,
      openingQty: (json['openingQty'] as num?)?.toDouble() ?? 0,
      openingRate: (json['openingRate'] as num?)?.toDouble() ?? 0,
      isDuplicate: json['isDuplicate'] as bool? ?? false,
    );
  }

  Map<String, dynamic> toJson() => {
        'name': name,
        'stockGroup': stockGroup,
        'baseUnit': baseUnit,
        'hsnCode': hsnCode,
        'gstPercent': gstPercent,
        'openingQty': openingQty,
        'openingRate': openingRate,
        'isDuplicate': isDuplicate,
      };
}

class XmlMigrationPreviewDto {
  String fileName;
  int groupCount;
  int accountCount;
  int partyCount;
  int productCount;
  int duplicateGroups;
  int duplicateAccounts;
  int duplicateParties;
  int duplicateProducts;
  List<XmlGroupPreviewDto> groups;
  List<XmlLedgerPreviewDto> ledgers;
  List<XmlStockItemPreviewDto> stockItems;
  List<String> warnings;

  XmlMigrationPreviewDto({
    required this.fileName,
    this.groupCount = 0,
    this.accountCount = 0,
    this.partyCount = 0,
    this.productCount = 0,
    this.duplicateGroups = 0,
    this.duplicateAccounts = 0,
    this.duplicateParties = 0,
    this.duplicateProducts = 0,
    List<XmlGroupPreviewDto>? groups,
    List<XmlLedgerPreviewDto>? ledgers,
    List<XmlStockItemPreviewDto>? stockItems,
    List<String>? warnings,
  })  : groups = groups ?? <XmlGroupPreviewDto>[],
        ledgers = ledgers ?? <XmlLedgerPreviewDto>[],
        stockItems = stockItems ?? <XmlStockItemPreviewDto>[],
        warnings = warnings ?? <String>[];

  factory XmlMigrationPreviewDto.fromJson(Map<String, dynamic> json) {
    return XmlMigrationPreviewDto(
      fileName: json['fileName'] as String? ?? 'Master.xml',
      groupCount: (json['groupCount'] as num?)?.toInt() ?? 0,
      accountCount: (json['accountCount'] as num?)?.toInt() ?? 0,
      partyCount: (json['partyCount'] as num?)?.toInt() ?? 0,
      productCount: (json['productCount'] as num?)?.toInt() ?? 0,
      duplicateGroups: (json['duplicateGroups'] as num?)?.toInt() ?? 0,
      duplicateAccounts: (json['duplicateAccounts'] as num?)?.toInt() ?? 0,
      duplicateParties: (json['duplicateParties'] as num?)?.toInt() ?? 0,
      duplicateProducts: (json['duplicateProducts'] as num?)?.toInt() ?? 0,
      groups: (json['groups'] as List<dynamic>?)
              ?.map((e) =>
                  XmlGroupPreviewDto.fromJson(e as Map<String, dynamic>))
              .toList() ??
          <XmlGroupPreviewDto>[],
      ledgers: (json['ledgers'] as List<dynamic>?)
              ?.map((e) =>
                  XmlLedgerPreviewDto.fromJson(e as Map<String, dynamic>))
              .toList() ??
          <XmlLedgerPreviewDto>[],
      stockItems: (json['stockItems'] as List<dynamic>?)
              ?.map((e) =>
                  XmlStockItemPreviewDto.fromJson(e as Map<String, dynamic>))
              .toList() ??
          <XmlStockItemPreviewDto>[],
      warnings: (json['warnings'] as List<dynamic>?)
              ?.map((e) => e.toString())
              .toList() ??
          <String>[],
    );
  }

  Map<String, dynamic> toJson() => {
        'fileName': fileName,
        'groupCount': groups.length,
        'accountCount':
            ledgers.where((l) => l.classification != 'Party').length,
        'partyCount': ledgers.where((l) => l.classification == 'Party').length,
        'productCount': stockItems.length,
        'duplicateGroups': groups.where((g) => g.isDuplicate).length,
        'duplicateAccounts': ledgers
            .where((l) => l.classification != 'Party' && l.isDuplicate)
            .length,
        'duplicateParties': ledgers
            .where((l) => l.classification == 'Party' && l.isDuplicate)
            .length,
        'duplicateProducts': stockItems.where((s) => s.isDuplicate).length,
        'groups': groups.map((g) => g.toJson()).toList(),
        'ledgers': ledgers.map((l) => l.toJson()).toList(),
        'stockItems': stockItems.map((s) => s.toJson()).toList(),
        'warnings': warnings,
      };
}

class XmlMigrationCommitResultDto {
  final int importedGroups;
  final int importedAccounts;
  final int importedParties;
  final int importedProducts;
  final int skippedDuplicates;
  final List<String> warnings;

  const XmlMigrationCommitResultDto({
    required this.importedGroups,
    required this.importedAccounts,
    required this.importedParties,
    required this.importedProducts,
    required this.skippedDuplicates,
    this.warnings = const [],
  });

  factory XmlMigrationCommitResultDto.fromJson(Map<String, dynamic> json) {
    return XmlMigrationCommitResultDto(
      importedGroups: (json['importedGroups'] as num?)?.toInt() ?? 0,
      importedAccounts: (json['importedAccounts'] as num?)?.toInt() ?? 0,
      importedParties: (json['importedParties'] as num?)?.toInt() ?? 0,
      importedProducts: (json['importedProducts'] as num?)?.toInt() ?? 0,
      skippedDuplicates: (json['skippedDuplicates'] as num?)?.toInt() ?? 0,
      warnings: (json['warnings'] as List<dynamic>?)
              ?.map((e) => e.toString())
              .toList() ??
          const [],
    );
  }
}
