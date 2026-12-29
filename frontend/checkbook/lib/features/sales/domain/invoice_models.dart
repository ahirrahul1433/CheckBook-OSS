import '../../../core/utils/api_date.dart';

class InvoiceChargeDto {
  final int id;
  final String chargeName;
  final String chargeType; // Freight | Packing | Hamali | TCS | Other
  final double amount;
  final double gstPercent;
  final double taxAmount;

  const InvoiceChargeDto({
    this.id = 0,
    required this.chargeName,
    this.chargeType = 'Other',
    required this.amount,
    this.gstPercent = 0,
    this.taxAmount = 0,
  });

  double get computedTax =>
      gstPercent > 0 ? _round2(amount * (gstPercent / 100.0)) : taxAmount;

  factory InvoiceChargeDto.fromJson(Map<String, dynamic> json) {
    return InvoiceChargeDto(
      id: (json['id'] as num?)?.toInt() ?? 0,
      chargeName: json['chargeName'] as String? ?? '',
      chargeType: json['chargeType'] as String? ?? 'Other',
      amount: (json['amount'] as num?)?.toDouble() ?? 0,
      gstPercent: (json['gstPercent'] as num?)?.toDouble() ?? 0,
      taxAmount: (json['taxAmount'] as num?)?.toDouble() ?? 0,
    );
  }

  Map<String, dynamic> toJson() => {
        if (id > 0) 'id': id,
        'chargeName': chargeName,
        'chargeType': chargeType,
        'amount': amount,
        'gstPercent': gstPercent,
        'taxAmount': computedTax,
      };
}

double _round2(double v) => (v * 100).roundToDouble() / 100.0;

class InvoiceLineBreakdown {
  final double taxableAmount;
  final double taxAmount;
  final double cessAmount;
  final double lineTotal;

  const InvoiceLineBreakdown({
    required this.taxableAmount,
    required this.taxAmount,
    this.cessAmount = 0,
    required this.lineTotal,
  });
}

/// Computes taxable value, GST amount, Cess amount, and net line total for either Tax-Exclusive
/// or Tax-Inclusive (MRP) billing with zero rounding drift.
InvoiceLineBreakdown computeInvoiceLineBreakdown({
  required double qty,
  required double rate,
  required double gstPercent,
  double cessPercent = 0,
  double discount = 0,
  required bool isTaxInclusive,
  bool isGstBill = true,
  bool isExportLut = false,
  bool isReverseCharge = false,
}) {
  final gross = _round2(qty * rate);
  final disc = _round2(discount);
  final netBase = (gross - disc).clamp(0.0, double.infinity);
  final effGst = (isGstBill && !isExportLut) ? gstPercent : 0.0;
  final effCess = (isGstBill && !isExportLut) ? cessPercent : 0.0;

  if (effGst <= 0 && effCess <= 0) {
    return InvoiceLineBreakdown(
      taxableAmount: netBase,
      taxAmount: 0,
      cessAmount: 0,
      lineTotal: netBase,
    );
  }

  if (isTaxInclusive) {
    final combinedRate = effGst + effCess;
    final taxable = _round2((netBase * 100.0) / (100.0 + combinedRate));
    final totalCombined = _round2(netBase - taxable);
    final cess = effCess > 0
        ? (effGst > 0
            ? _round2(taxable * (effCess / 100.0)).clamp(0.0, totalCombined)
            : totalCombined)
        : 0.0;
    final gst = _round2(totalCombined - cess);
    return InvoiceLineBreakdown(
      taxableAmount: taxable,
      taxAmount: _round2(gst + cess),
      cessAmount: cess,
      lineTotal: isReverseCharge ? taxable : netBase,
    );
  }

  final gst = effGst > 0 ? _round2(netBase * (effGst / 100.0)) : 0.0;
  final cess = effCess > 0 ? _round2(netBase * (effCess / 100.0)) : 0.0;
  final totalTax = _round2(gst + cess);
  return InvoiceLineBreakdown(
    taxableAmount: netBase,
    taxAmount: totalTax,
    cessAmount: cess,
    lineTotal: isReverseCharge ? netBase : _round2(netBase + totalTax),
  );
}

/// Computes automatic scheme free quantity (e.g. 10 + 1 Free).
double computeSchemeFreeQty({
  required double qty,
  required double schemeBuyQty,
  required double schemeFreeQty,
}) {
  if (qty <= 0 || schemeBuyQty <= 0 || schemeFreeQty <= 0) return 0;
  final bundles = qty ~/ schemeBuyQty;
  return bundles * schemeFreeQty;
}

class InvoiceItemDto {
  final int id;
  final int productId;
  final String productName;
  final double quantity;
  final double freeQuantity;
  final double rate;
  final double discount;
  final double gstPercent;
  final double cessPercent;
  final double cessAmount;
  final double taxableAmount;
  final double amount;
  final String? batchNo;
  final DateTime? mfgDate;
  final DateTime? expiryDate;

  const InvoiceItemDto({
    required this.id,
    required this.productId,
    required this.productName,
    required this.quantity,
    this.freeQuantity = 0,
    required this.rate,
    required this.discount,
    required this.gstPercent,
    this.cessPercent = 0,
    this.cessAmount = 0,
    this.taxableAmount = 0,
    required this.amount,
    this.batchNo,
    this.mfgDate,
    this.expiryDate,
  });

  factory InvoiceItemDto.fromJson(Map<String, dynamic> json) {
    return InvoiceItemDto(
      id: (json['id'] as num?)?.toInt() ?? 0,
      productId: (json['productId'] as num?)?.toInt() ?? 0,
      productName: json['productName'] as String? ?? '',
      quantity: (json['quantity'] as num?)?.toDouble() ?? 0,
      freeQuantity: (json['freeQuantity'] as num?)?.toDouble() ?? 0,
      rate: (json['rate'] as num?)?.toDouble() ?? 0,
      discount: (json['discount'] as num?)?.toDouble() ?? 0,
      gstPercent: (json['gstPercent'] as num?)?.toDouble() ?? 0,
      cessPercent: (json['cessPercent'] as num?)?.toDouble() ?? 0,
      cessAmount: (json['cessAmount'] as num?)?.toDouble() ?? 0,
      taxableAmount: (json['taxableAmount'] as num?)?.toDouble() ?? 0,
      amount: (json['amount'] as num?)?.toDouble() ?? 0,
      batchNo: json['batchNo'] as String?,
      mfgDate: json['mfgDate'] != null
          ? DateTime.tryParse(json['mfgDate'].toString())
          : null,
      expiryDate: json['expiryDate'] != null
          ? DateTime.tryParse(json['expiryDate'].toString())
          : null,
    );
  }
}

class InvoiceDto {
  final int id;
  final int? companyId;
  final int financialYearId;
  final int? warehouseId;
  final int partyId;
  final String partyName;
  final String invoiceType;
  final String invoiceNo;
  final String? documentNo;
  final DateTime invoiceDate;
  final DateTime? dueDate;
  final double grossAmount;
  final double discountAmount;
  final double taxAmount;
  final double cessAmount;
  final double netAmount;
  final bool isTaxInclusive;
  final bool isReverseCharge;
  final bool isExportLut;
  final String? lutNumber;
  final double additionalChargesTotal;
  final String? irn;
  final String? ackNo;
  final DateTime? ackDate;
  final String? signedQrCode;
  final String? eInvoiceStatus;
  final String? imsAction;
  final String remarks;
  final bool isCancelled;
  final String createdBy;
  final bool isAudited;
  final String? auditedBy;
  final DateTime? auditedAt;
  final String? lastAuditUnlockReason;
  final bool requiresReAudit;
  final List<InvoiceItemDto> items;
  final List<InvoiceChargeDto> additionalCharges;

  const InvoiceDto({
    required this.id,
    this.companyId,
    required this.financialYearId,
    this.warehouseId,
    required this.partyId,
    required this.partyName,
    required this.invoiceType,
    required this.invoiceNo,
    this.documentNo,
    required this.invoiceDate,
    this.dueDate,
    required this.grossAmount,
    required this.discountAmount,
    required this.taxAmount,
    this.cessAmount = 0,
    required this.netAmount,
    this.isTaxInclusive = false,
    this.isReverseCharge = false,
    this.isExportLut = false,
    this.lutNumber,
    this.additionalChargesTotal = 0,
    this.irn,
    this.ackNo,
    this.ackDate,
    this.signedQrCode,
    this.eInvoiceStatus,
    this.imsAction,
    required this.remarks,
    required this.isCancelled,
    this.createdBy = '',
    this.isAudited = false,
    this.auditedBy,
    this.auditedAt,
    this.lastAuditUnlockReason,
    this.requiresReAudit = false,
    required this.items,
    this.additionalCharges = const [],
  });

  factory InvoiceDto.fromJson(Map<String, dynamic> json) {
    return InvoiceDto(
      id: (json['id'] as num?)?.toInt() ?? 0,
      companyId: (json['companyId'] as num?)?.toInt(),
      financialYearId: (json['financialYearId'] as num?)?.toInt() ?? 0,
      warehouseId: (json['warehouseId'] as num?)?.toInt(),
      partyId: (json['partyId'] as num?)?.toInt() ?? 0,
      partyName: (json['partyName'] as String?) ??
          ((json['party'] as Map<String, dynamic>?)?['partyName'] as String?) ??
          '',
      invoiceType: json['invoiceType'] as String? ?? 'Sales',
      invoiceNo: json['invoiceNo'] as String? ?? '',
      documentNo: json['documentNo'] as String?,
      invoiceDate:
          DateTime.tryParse(json['invoiceDate'] as String? ?? '') ??
              DateTime.now(),
      dueDate: json['dueDate'] != null
          ? DateTime.tryParse(json['dueDate'].toString())
          : null,
      grossAmount: (json['grossAmount'] as num?)?.toDouble() ?? 0,
      discountAmount: (json['discountAmount'] as num?)?.toDouble() ?? 0,
      taxAmount: (json['taxAmount'] as num?)?.toDouble() ?? 0,
      cessAmount: (json['cessAmount'] as num?)?.toDouble() ?? 0,
      netAmount: (json['netAmount'] as num?)?.toDouble() ?? 0,
      isTaxInclusive: json['isTaxInclusive'] as bool? ?? false,
      isReverseCharge: json['isReverseCharge'] as bool? ?? false,
      isExportLut: json['isExportLut'] as bool? ?? false,
      lutNumber: json['lutNumber'] as String?,
      additionalChargesTotal:
          (json['additionalChargesTotal'] as num?)?.toDouble() ?? 0,
      irn: json['irn'] as String?,
      ackNo: json['ackNo'] as String?,
      ackDate: json['ackDate'] != null
          ? DateTime.tryParse(json['ackDate'].toString())
          : null,
      signedQrCode: json['signedQrCode'] as String?,
      eInvoiceStatus: json['eInvoiceStatus'] as String?,
      imsAction: json['imsAction'] as String?,
      remarks: json['remarks'] as String? ?? '',
      isCancelled: json['isCancelled'] as bool? ?? false,
      createdBy: json['createdBy'] as String? ?? '',
      isAudited: json['isAudited'] as bool? ?? false,
      auditedBy: json['auditedBy'] as String?,
      auditedAt: json['auditedAt'] != null
          ? DateTime.tryParse(json['auditedAt'].toString())
          : null,
      lastAuditUnlockReason: json['lastAuditUnlockReason'] as String?,
      requiresReAudit: json['requiresReAudit'] as bool? ?? false,
      items: (json['items'] as List<dynamic>?)
              ?.map((e) => InvoiceItemDto.fromJson(e as Map<String, dynamic>))
              .toList() ??
          const [],
      additionalCharges: (json['additionalCharges'] as List<dynamic>?)
              ?.map((e) => InvoiceChargeDto.fromJson(e as Map<String, dynamic>))
              .toList() ??
          const [],
    );
  }
}

class InvoiceItemCreateDto {
  final int productId;
  final double quantity;
  final double freeQuantity;
  final double rate;
  final double discount;
  final double gstPercent;
  final double cessPercent;
  final double amount;
  final String? batchNo;
  final DateTime? mfgDate;
  final DateTime? expiryDate;

  const InvoiceItemCreateDto({
    required this.productId,
    required this.quantity,
    this.freeQuantity = 0,
    required this.rate,
    this.discount = 0,
    required this.gstPercent,
    this.cessPercent = 0,
    required this.amount,
    this.batchNo,
    this.mfgDate,
    this.expiryDate,
  });

  Map<String, dynamic> toJson() => {
        'productId': productId,
        'quantity': quantity,
        'freeQuantity': freeQuantity,
        'rate': rate,
        'discount': discount,
        'gstPercent': gstPercent,
        if (cessPercent > 0) 'cessPercent': cessPercent,
        'amount': amount,
        if (batchNo != null && batchNo!.isNotEmpty) 'batchNo': batchNo,
        if (mfgDate != null) 'mfgDate': formatApiDateUtcMidnight(mfgDate!),
        if (expiryDate != null)
          'expiryDate': formatApiDateUtcMidnight(expiryDate!),
      };
}

class InvoiceCreateDto {
  final int financialYearId;
  final int? warehouseId;
  final String invoiceType;
  final String? invoiceNo;
  final String? documentNo;
  final DateTime invoiceDate;
  final DateTime? dueDate;
  final String placeOfSupply;
  final int partyId;
  final String remarks;
  final List<InvoiceItemCreateDto> items;
  final bool allowNegativeStock;
  final bool isTaxInclusive;
  final bool isReverseCharge;
  final bool isExportLut;
  final String? lutNumber;
  final String? settlementMode;
  final List<InvoiceChargeDto> additionalCharges;

  const InvoiceCreateDto({
    required this.financialYearId,
    this.warehouseId,
    required this.invoiceType,
    this.invoiceNo,
    this.documentNo,
    required this.invoiceDate,
    this.dueDate,
    this.placeOfSupply = '',
    required this.partyId,
    this.remarks = '',
    required this.items,
    this.allowNegativeStock = false,
    this.isTaxInclusive = false,
    this.isReverseCharge = false,
    this.isExportLut = false,
    this.lutNumber,
    this.settlementMode,
    this.additionalCharges = const [],
  });

  Map<String, dynamic> toJson() => {
        'financialYearId': financialYearId,
        if (warehouseId != null) 'warehouseId': warehouseId,
        'invoiceType': invoiceType,
        if (invoiceNo != null && invoiceNo!.isNotEmpty) 'invoiceNo': invoiceNo,
        if (documentNo != null && documentNo!.isNotEmpty)
          'documentNo': documentNo,
        'invoiceDate': formatApiDateUtcMidnight(invoiceDate),
        if (dueDate != null) 'dueDate': formatApiDateUtcMidnight(dueDate!),
        'placeOfSupply': placeOfSupply,
        'partyId': partyId,
        'remarks': remarks,
        'items': items.map((e) => e.toJson()).toList(),
        'allowNegativeStock': allowNegativeStock,
        'isTaxInclusive': isTaxInclusive,
        if (isReverseCharge) 'isReverseCharge': true,
        if (isExportLut) 'isExportLut': true,
        if (lutNumber != null && lutNumber!.isNotEmpty) 'lutNumber': lutNumber,
        if (settlementMode != null && settlementMode!.isNotEmpty)
          'settlementMode': settlementMode,
        if (additionalCharges.isNotEmpty)
          'additionalCharges':
              additionalCharges.map((e) => e.toJson()).toList(),
      };
}

class EInvoiceResponseDto {
  final int invoiceId;
  final String invoiceNo;
  final String irn;
  final String ackNo;
  final DateTime? ackDate;
  final String signedQrCode;
  final String eInvoiceStatus;
  final bool isSandbox;
  final String? sandboxNotice;

  const EInvoiceResponseDto({
    required this.invoiceId,
    required this.invoiceNo,
    required this.irn,
    required this.ackNo,
    this.ackDate,
    required this.signedQrCode,
    required this.eInvoiceStatus,
    this.isSandbox = false,
    this.sandboxNotice,
  });

  factory EInvoiceResponseDto.fromJson(Map<String, dynamic> json) {
    return EInvoiceResponseDto(
      invoiceId: (json['invoiceId'] as num?)?.toInt() ?? 0,
      invoiceNo: json['invoiceNo'] as String? ?? '',
      irn: json['irn'] as String? ?? '',
      ackNo: json['ackNo'] as String? ?? '',
      ackDate: json['ackDate'] != null
          ? DateTime.tryParse(json['ackDate'].toString())
          : null,
      signedQrCode: json['signedQrCode'] as String? ?? '',
      eInvoiceStatus: json['eInvoiceStatus'] as String? ?? '',
      isSandbox: json['isSandbox'] as bool? ?? false,
      sandboxNotice: json['sandboxNotice'] as String?,
    );
  }
}

class ImsActionResponseDto {
  final int invoiceId;
  final String invoiceNo;
  final String imsAction;
  final String? remarks;

  const ImsActionResponseDto({
    required this.invoiceId,
    required this.invoiceNo,
    required this.imsAction,
    this.remarks,
  });

  factory ImsActionResponseDto.fromJson(Map<String, dynamic> json) {
    return ImsActionResponseDto(
      invoiceId: (json['invoiceId'] as num?)?.toInt() ?? 0,
      invoiceNo: json['invoiceNo'] as String? ?? '',
      imsAction: json['imsAction'] as String? ?? 'Pending',
      remarks: json['remarks'] as String?,
    );
  }
}

class LastRateDto {
  final double rate;
  final double gstPercent;
  final DateTime invoiceDate;
  final String invoiceNumber;

  const LastRateDto({
    required this.rate,
    required this.gstPercent,
    required this.invoiceDate,
    required this.invoiceNumber,
  });

  factory LastRateDto.fromJson(Map<String, dynamic> json) {
    return LastRateDto(
      rate: (json['rate'] as num?)?.toDouble() ?? 0,
      gstPercent: (json['gstPercent'] as num?)?.toDouble() ?? 0,
      invoiceDate:
          DateTime.tryParse(json['invoiceDate'] as String? ?? '') ??
              DateTime.now(),
      invoiceNumber: json['invoiceNumber'] as String? ?? '',
    );
  }
}

class PartyPriceListDto {
  final int id;
  final int? companyId;
  final int partyId;
  final String partyName;
  final int productId;
  final String productName;
  final double customRate;
  final double schemeBuyQty;
  final double schemeFreeQty;
  final bool isActive;
  final DateTime updatedAt;

  const PartyPriceListDto({
    required this.id,
    this.companyId,
    required this.partyId,
    required this.partyName,
    required this.productId,
    required this.productName,
    required this.customRate,
    required this.schemeBuyQty,
    required this.schemeFreeQty,
    required this.isActive,
    required this.updatedAt,
  });

  factory PartyPriceListDto.fromJson(Map<String, dynamic> json) {
    return PartyPriceListDto(
      id: (json['id'] as num?)?.toInt() ?? 0,
      companyId: (json['companyId'] as num?)?.toInt(),
      partyId: (json['partyId'] as num?)?.toInt() ?? 0,
      partyName: json['partyName'] as String? ?? '',
      productId: (json['productId'] as num?)?.toInt() ?? 0,
      productName: json['productName'] as String? ?? '',
      customRate: (json['customRate'] as num?)?.toDouble() ?? 0,
      schemeBuyQty: (json['schemeBuyQty'] as num?)?.toDouble() ?? 0,
      schemeFreeQty: (json['schemeFreeQty'] as num?)?.toDouble() ?? 0,
      isActive: json['isActive'] as bool? ?? true,
      updatedAt:
          DateTime.tryParse(json['updatedAt'] as String? ?? '') ??
              DateTime.now(),
    );
  }
}

class PartyPriceUpsertDto {
  final int partyId;
  final int productId;
  final double customRate;
  final double schemeBuyQty;
  final double schemeFreeQty;

  const PartyPriceUpsertDto({
    required this.partyId,
    required this.productId,
    required this.customRate,
    this.schemeBuyQty = 0,
    this.schemeFreeQty = 0,
  });

  Map<String, dynamic> toJson() => {
        'partyId': partyId,
        'productId': productId,
        'customRate': customRate,
        'schemeBuyQty': schemeBuyQty,
        'schemeFreeQty': schemeFreeQty,
      };
}

class PartyPriceResolveDto {
  final double? customRate;
  final double? lastSoldRate;
  final double purchaseRate;
  final double schemeBuyQty;
  final double schemeFreeQty;

  const PartyPriceResolveDto({
    this.customRate,
    this.lastSoldRate,
    this.purchaseRate = 0,
    this.schemeBuyQty = 0,
    this.schemeFreeQty = 0,
  });

  factory PartyPriceResolveDto.fromJson(Map<String, dynamic> json) {
    return PartyPriceResolveDto(
      customRate: (json['customRate'] as num?)?.toDouble(),
      lastSoldRate: (json['lastSoldRate'] as num?)?.toDouble(),
      purchaseRate: (json['purchaseRate'] as num?)?.toDouble() ?? 0,
      schemeBuyQty: (json['schemeBuyQty'] as num?)?.toDouble() ?? 0,
      schemeFreeQty: (json['schemeFreeQty'] as num?)?.toDouble() ?? 0,
    );
  }
}
