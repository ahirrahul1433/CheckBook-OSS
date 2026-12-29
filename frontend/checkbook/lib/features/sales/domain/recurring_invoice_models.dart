import 'package:checkbook/core/utils/api_date.dart';
import 'invoice_models.dart';

class RecurringInvoiceDto {
  final int id;
  final int? companyId;
  final String templateName;
  final int partyId;
  final String partyName;
  final int? warehouseId;
  final String frequency;
  final DateTime nextRunDate;
  final DateTime? lastRunDate;
  final String itemsJson;
  final bool isTaxInclusive;
  final bool isActive;
  final DateTime createdAt;

  const RecurringInvoiceDto({
    required this.id,
    this.companyId,
    required this.templateName,
    required this.partyId,
    required this.partyName,
    this.warehouseId,
    required this.frequency,
    required this.nextRunDate,
    this.lastRunDate,
    required this.itemsJson,
    this.isTaxInclusive = false,
    this.isActive = true,
    required this.createdAt,
  });

  factory RecurringInvoiceDto.fromJson(Map<String, dynamic> json) {
    return RecurringInvoiceDto(
      id: (json['id'] as num?)?.toInt() ?? 0,
      companyId: (json['companyId'] as num?)?.toInt(),
      templateName: json['templateName'] as String? ?? '',
      partyId: (json['partyId'] as num?)?.toInt() ?? 0,
      partyName: json['partyName'] as String? ?? '',
      warehouseId: (json['warehouseId'] as num?)?.toInt(),
      frequency: json['frequency'] as String? ?? 'Monthly',
      nextRunDate: DateTime.tryParse(json['nextRunDate'] as String? ?? '') ??
          DateTime.now().toUtc(),
      lastRunDate: json['lastRunDate'] != null
          ? DateTime.tryParse(json['lastRunDate'].toString())
          : null,
      itemsJson: json['itemsJson'] as String? ?? '[]',
      isTaxInclusive: json['isTaxInclusive'] as bool? ?? false,
      isActive: json['isActive'] as bool? ?? true,
      createdAt: DateTime.tryParse(json['createdAt'] as String? ?? '') ??
          DateTime.now().toUtc(),
    );
  }
}

class RecurringInvoiceCreateDto {
  final String templateName;
  final int partyId;
  final int? warehouseId;
  final String frequency;
  final DateTime? nextRunDate;
  final List<InvoiceItemCreateDto> items;
  final bool isTaxInclusive;

  const RecurringInvoiceCreateDto({
    required this.templateName,
    required this.partyId,
    this.warehouseId,
    required this.frequency,
    this.nextRunDate,
    required this.items,
    this.isTaxInclusive = false,
  });

  Map<String, dynamic> toJson() => {
        'templateName': templateName,
        'partyId': partyId,
        if (warehouseId != null) 'warehouseId': warehouseId,
        'frequency': frequency,
        if (nextRunDate != null)
          'nextRunDate': formatApiDateUtcMidnight(nextRunDate!),
        'items': items.map((e) => e.toJson()).toList(),
        'isTaxInclusive': isTaxInclusive,
      };
}

class RecurringRunNowResponseDto {
  final RecurringInvoiceDto recurring;
  final InvoiceDto invoice;

  const RecurringRunNowResponseDto({
    required this.recurring,
    required this.invoice,
  });

  factory RecurringRunNowResponseDto.fromJson(Map<String, dynamic> json) {
    return RecurringRunNowResponseDto(
      recurring: RecurringInvoiceDto.fromJson(
          json['recurring'] as Map<String, dynamic>? ?? {}),
      invoice:
          InvoiceDto.fromJson(json['invoice'] as Map<String, dynamic>? ?? {}),
    );
  }
}
