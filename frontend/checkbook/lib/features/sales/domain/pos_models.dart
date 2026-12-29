import 'invoice_models.dart';

class PosShiftDto {
  final int id;
  final int? companyId;
  final String cashierUserName;
  final DateTime openedAtUtc;
  final DateTime? closedAtUtc;
  final double openingCash;
  final double expectedCash;
  final double? actualCash;
  final double? variance;
  final int totalSalesCount;
  final double cashSalesTotal;
  final double upiSalesTotal;
  final double cardSalesTotal;
  final String status;
  final String notes;

  const PosShiftDto({
    required this.id,
    this.companyId,
    required this.cashierUserName,
    required this.openedAtUtc,
    this.closedAtUtc,
    required this.openingCash,
    required this.expectedCash,
    this.actualCash,
    this.variance,
    required this.totalSalesCount,
    required this.cashSalesTotal,
    required this.upiSalesTotal,
    required this.cardSalesTotal,
    required this.status,
    this.notes = '',
  });

  factory PosShiftDto.fromJson(Map<String, dynamic> json) {
    return PosShiftDto(
      id: (json['id'] as num?)?.toInt() ?? 0,
      companyId: (json['companyId'] as num?)?.toInt(),
      cashierUserName: json['cashierUserName'] as String? ?? '',
      openedAtUtc: DateTime.tryParse(json['openedAtUtc'] as String? ?? '') ??
          DateTime.now().toUtc(),
      closedAtUtc: json['closedAtUtc'] != null
          ? DateTime.tryParse(json['closedAtUtc'].toString())
          : null,
      openingCash: (json['openingCash'] as num?)?.toDouble() ?? 0,
      expectedCash: (json['expectedCash'] as num?)?.toDouble() ?? 0,
      actualCash: (json['actualCash'] as num?)?.toDouble(),
      variance: (json['variance'] as num?)?.toDouble(),
      totalSalesCount: (json['totalSalesCount'] as num?)?.toInt() ?? 0,
      cashSalesTotal: (json['cashSalesTotal'] as num?)?.toDouble() ?? 0,
      upiSalesTotal: (json['upiSalesTotal'] as num?)?.toDouble() ?? 0,
      cardSalesTotal: (json['cardSalesTotal'] as num?)?.toDouble() ?? 0,
      status: json['status'] as String? ?? 'Open',
      notes: json['notes'] as String? ?? '',
    );
  }
}

class PosCheckoutRequestDto {
  final int? partyId;
  final int? warehouseId;
  final List<InvoiceItemCreateDto> items;
  final bool isTaxInclusive;
  final double cashAmount;
  final double upiAmount;
  final double cardAmount;
  final bool allowNegativeStock;
  final String? remarks;

  const PosCheckoutRequestDto({
    this.partyId,
    this.warehouseId,
    required this.items,
    this.isTaxInclusive = true,
    required this.cashAmount,
    required this.upiAmount,
    required this.cardAmount,
    this.allowNegativeStock = false,
    this.remarks,
  });

  Map<String, dynamic> toJson() => {
        if (partyId != null) 'partyId': partyId,
        if (warehouseId != null) 'warehouseId': warehouseId,
        'items': items.map((e) => e.toJson()).toList(),
        'isTaxInclusive': isTaxInclusive,
        'cashAmount': cashAmount,
        'upiAmount': upiAmount,
        'cardAmount': cardAmount,
        'allowNegativeStock': allowNegativeStock,
        if (remarks != null && remarks!.isNotEmpty) 'remarks': remarks,
      };
}

class PosCheckoutResponseDto {
  final InvoiceDto invoice;
  final PosShiftDto shift;

  const PosCheckoutResponseDto({
    required this.invoice,
    required this.shift,
  });

  factory PosCheckoutResponseDto.fromJson(Map<String, dynamic> json) {
    return PosCheckoutResponseDto(
      invoice:
          InvoiceDto.fromJson(json['invoice'] as Map<String, dynamic>? ?? {}),
      shift: PosShiftDto.fromJson(json['shift'] as Map<String, dynamic>? ?? {}),
    );
  }
}
