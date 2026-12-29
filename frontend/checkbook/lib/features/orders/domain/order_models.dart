import 'package:checkbook/core/utils/api_date.dart';

class TradeOrderItemDto {
  final int id;
  final int productId;
  final String productName;
  final String productCode;
  final String unit;
  final String hsnCode;
  final double quantity;
  final double freeQuantity;
  final double rate;
  final double discount;
  final double gstPercent;
  final double taxAmount;
  final double lineTotal;

  const TradeOrderItemDto({
    required this.id,
    required this.productId,
    required this.productName,
    this.productCode = '',
    this.unit = 'PCS',
    this.hsnCode = '',
    required this.quantity,
    this.freeQuantity = 0,
    required this.rate,
    this.discount = 0,
    required this.gstPercent,
    required this.taxAmount,
    required this.lineTotal,
  });

  factory TradeOrderItemDto.fromJson(Map<String, dynamic> json) {
    return TradeOrderItemDto(
      id: (json['id'] as num?)?.toInt() ?? 0,
      productId: (json['productId'] as num?)?.toInt() ?? 0,
      productName: json['productName'] as String? ?? '',
      productCode: json['productCode'] as String? ?? '',
      unit: json['unit'] as String? ?? 'PCS',
      hsnCode: json['hsnCode'] as String? ?? '',
      quantity: (json['quantity'] as num?)?.toDouble() ?? 0,
      freeQuantity: (json['freeQuantity'] as num?)?.toDouble() ?? 0,
      rate: (json['rate'] as num?)?.toDouble() ?? 0,
      discount: (json['discount'] as num?)?.toDouble() ?? 0,
      gstPercent: (json['gstPercent'] as num?)?.toDouble() ?? 0,
      taxAmount: (json['taxAmount'] as num?)?.toDouble() ?? 0,
      lineTotal: (json['lineTotal'] as num?)?.toDouble() ?? 0,
    );
  }
}

class TradeOrderDto {
  final int id;
  final int? companyId;
  final int financialYearId;
  final String orderType;
  final String orderNo;
  final DateTime orderDate;
  final DateTime? validUntilDate;
  final int partyId;
  final String partyName;
  final int? warehouseId;
  final String? warehouseName;
  final String status;
  final double grossAmount;
  final double discountAmount;
  final double taxAmount;
  final double netAmount;
  final String notes;
  final int? convertedInvoiceId;
  final String? convertedInvoiceNo;
  final bool isCancelled;
  final List<TradeOrderItemDto> items;

  const TradeOrderDto({
    required this.id,
    this.companyId,
    required this.financialYearId,
    required this.orderType,
    required this.orderNo,
    required this.orderDate,
    this.validUntilDate,
    required this.partyId,
    required this.partyName,
    this.warehouseId,
    this.warehouseName,
    required this.status,
    required this.grossAmount,
    required this.discountAmount,
    required this.taxAmount,
    required this.netAmount,
    this.notes = '',
    this.convertedInvoiceId,
    this.convertedInvoiceNo,
    required this.isCancelled,
    this.items = const [],
  });

  String get orderTypeLabel => switch (orderType) {
        'Quotation' => 'Quotation',
        'SalesOrder' => 'Sales Order',
        'DeliveryChallan' => 'Delivery Challan',
        'PurchaseOrder' => 'Purchase Order',
        'GRN' => 'GRN',
        _ => orderType,
      };

  factory TradeOrderDto.fromJson(Map<String, dynamic> json) {
    return TradeOrderDto(
      id: (json['id'] as num?)?.toInt() ?? 0,
      companyId: (json['companyId'] as num?)?.toInt(),
      financialYearId: (json['financialYearId'] as num?)?.toInt() ?? 0,
      orderType: json['orderType'] as String? ?? 'Quotation',
      orderNo: json['orderNo'] as String? ?? '',
      orderDate: DateTime.tryParse(json['orderDate'] as String? ?? '') ??
          DateTime.now(),
      validUntilDate: json['validUntilDate'] != null
          ? DateTime.tryParse(json['validUntilDate'].toString())
          : null,
      partyId: (json['partyId'] as num?)?.toInt() ?? 0,
      partyName: json['partyName'] as String? ?? '',
      warehouseId: (json['warehouseId'] as num?)?.toInt(),
      warehouseName: json['warehouseName'] as String?,
      status: json['status'] as String? ?? 'Draft',
      grossAmount: (json['grossAmount'] as num?)?.toDouble() ?? 0,
      discountAmount: (json['discountAmount'] as num?)?.toDouble() ?? 0,
      taxAmount: (json['taxAmount'] as num?)?.toDouble() ?? 0,
      netAmount: (json['netAmount'] as num?)?.toDouble() ?? 0,
      notes: json['notes'] as String? ?? '',
      convertedInvoiceId: (json['convertedInvoiceId'] as num?)?.toInt(),
      convertedInvoiceNo: json['convertedInvoiceNo'] as String?,
      isCancelled: json['isCancelled'] as bool? ?? false,
      items: (json['items'] as List<dynamic>?)
              ?.map((e) => TradeOrderItemDto.fromJson(e as Map<String, dynamic>))
              .toList() ??
          const [],
    );
  }
}

class TradeOrderItemCreateDto {
  final int productId;
  final double quantity;
  final double freeQuantity;
  final double rate;
  final double discount;
  final double gstPercent;

  const TradeOrderItemCreateDto({
    required this.productId,
    required this.quantity,
    this.freeQuantity = 0,
    required this.rate,
    this.discount = 0,
    required this.gstPercent,
  });

  Map<String, dynamic> toJson() => {
        'productId': productId,
        'quantity': quantity,
        'freeQuantity': freeQuantity,
        'rate': rate,
        'discount': discount,
        'gstPercent': gstPercent,
      };
}

class TradeOrderCreateUpdateDto {
  final int financialYearId;
  final String orderType;
  final String? orderNo;
  final DateTime orderDate;
  final DateTime? validUntilDate;
  final int partyId;
  final int? warehouseId;
  final String status;
  final String notes;
  final List<TradeOrderItemCreateDto> items;

  const TradeOrderCreateUpdateDto({
    required this.financialYearId,
    required this.orderType,
    this.orderNo,
    required this.orderDate,
    this.validUntilDate,
    required this.partyId,
    this.warehouseId,
    this.status = 'Draft',
    this.notes = '',
    required this.items,
  });

  Map<String, dynamic> toJson() => {
        'financialYearId': financialYearId,
        'orderType': orderType,
        if (orderNo != null && orderNo!.isNotEmpty) 'orderNo': orderNo,
        'orderDate': formatApiDateUtcMidnight(orderDate),
        if (validUntilDate != null)
          'validUntilDate': formatApiDateUtcMidnight(validUntilDate!),
        'partyId': partyId,
        'warehouseId': warehouseId,
        'status': status,
        'notes': notes,
        'items': items.map((e) => e.toJson()).toList(),
      };
}

class ConvertOrderToInvoiceResponseDto {
  final TradeOrderDto order;
  final int invoiceId;
  final String invoiceNo;

  const ConvertOrderToInvoiceResponseDto({
    required this.order,
    required this.invoiceId,
    required this.invoiceNo,
  });

  factory ConvertOrderToInvoiceResponseDto.fromJson(Map<String, dynamic> json) {
    final invMap = json['invoice'] as Map<String, dynamic>? ?? const {};
    return ConvertOrderToInvoiceResponseDto(
      order: TradeOrderDto.fromJson(
          json['order'] as Map<String, dynamic>? ?? const {}),
      invoiceId: (invMap['id'] as num?)?.toInt() ?? 0,
      invoiceNo: invMap['invoiceNo'] as String? ?? '',
    );
  }
}
