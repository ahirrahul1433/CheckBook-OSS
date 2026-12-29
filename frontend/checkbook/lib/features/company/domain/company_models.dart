import 'package:checkbook/core/utils/api_date.dart';

enum RegistrationType {
  regular(1, 'Regular'),
  composition(2, 'Composition'),
  unregistered(3, 'Unregistered');

  final int value;
  final String label;
  const RegistrationType(this.value, this.label);

  factory RegistrationType.fromInt(int val) {
    return RegistrationType.values.firstWhere((e) => e.value == val, orElse: () => RegistrationType.regular);
  }
}

class CompanyBusinessTypes {
  CompanyBusinessTypes._();

  static const String proprietorship = 'Proprietorship';
  static const String partnership = 'Partnership';
  static const String llp = 'LLP';
  static const String privateLimited = 'PrivateLimited';
  static const String publicLimited = 'PublicLimited';
  static const String huf = 'HUF';
  static const String other = 'Other';

  static const List<MapEntry<String, String>> options = [
    MapEntry(proprietorship, 'Proprietorship'),
    MapEntry(partnership, 'Partnership Firm'),
    MapEntry(llp, 'LLP (Limited Liability Partnership)'),
    MapEntry(privateLimited, 'Private Limited'),
    MapEntry(publicLimited, 'Public Limited'),
    MapEntry(huf, 'HUF'),
    MapEntry(other, 'Other'),
  ];

  static String normalize(String? raw) {
    if (raw == null || raw.trim().isEmpty) return proprietorship;
    final trimmed = raw.trim();
    for (final opt in options) {
      if (opt.key.toLowerCase() == trimmed.toLowerCase()) {
        return opt.key;
      }
    }
    return proprietorship;
  }

  static String labelFor(String? value) {
    final normalized = normalize(value);
    for (final opt in options) {
      if (opt.key == normalized) return opt.value;
    }
    return normalized;
  }

  static bool isPartnershipOrLlp(String? value) {
    final normalized = normalize(value);
    return normalized == partnership || normalized == llp;
  }
}

class CompanyDto {
  final int id;
  final String companyName;
  final String companyCode;
  final String city;
  final String pinCode;
  final String pan;
  final String ownerName;
  final String mobileNo;
  final String email;
  final String address;
  final String gstNo;
  final String stateCode;
  final String timezone;
  final String? upiId;
  final RegistrationType registrationType;
  final String businessType;
  final bool isActive;

  CompanyDto({
    required this.id,
    required this.companyName,
    required this.companyCode,
    required this.city,
    required this.pinCode,
    required this.pan,
    required this.ownerName,
    required this.mobileNo,
    required this.email,
    required this.address,
    required this.gstNo,
    required this.stateCode,
    this.timezone = 'Asia/Kolkata',
    this.upiId,
    required this.registrationType,
    this.businessType = CompanyBusinessTypes.proprietorship,
    required this.isActive,
  });

  static String _parseTimezone(dynamic raw) {
    final trimmed = raw?.toString().trim() ?? '';
    return trimmed.isEmpty ? 'Asia/Kolkata' : trimmed;
  }

  factory CompanyDto.fromJson(Map<String, dynamic> json) {
    return CompanyDto(
      id: json['id'] as int? ?? 0,
      companyName: json['companyName'] as String? ?? '',
      companyCode: json['companyCode'] as String? ?? '',
      city: json['city'] as String? ?? '',
      pinCode: json['pinCode'] as String? ?? '',
      pan: json['pan'] as String? ?? '',
      ownerName: json['ownerName'] as String? ?? '',
      mobileNo: json['mobileNo'] as String? ?? '',
      email: json['email'] as String? ?? '',
      address: json['address'] as String? ?? '',
      gstNo: json['gstNo'] as String? ?? '',
      stateCode: json['stateCode'] as String? ?? '',
      timezone: _parseTimezone(json['timezone']),
      upiId: json['upiId'] as String?,
      registrationType: RegistrationType.fromInt(json['registrationType'] as int? ?? 1),
      businessType: CompanyBusinessTypes.normalize(json['businessType'] as String?),
      isActive: json['isActive'] as bool? ?? false,
    );
  }
}

class CompanyCreateDto {
  final String companyName;
  final String companyCode;
  final String city;
  final String pinCode;
  final String pan;
  final String ownerName;
  final String mobileNo;
  final String email;
  final String address;
  final String gstNo;
  final String stateCode;
  final String timezone;
  final String? upiId;
  final int registrationType;
  final String businessType;
  final String? financialYearName;
  final DateTime? financialYearStartDate;
  final DateTime? financialYearEndDate;

  CompanyCreateDto({
    required this.companyName,
    required this.companyCode,
    required this.city,
    required this.pinCode,
    required this.pan,
    required this.ownerName,
    required this.mobileNo,
    required this.email,
    required this.address,
    required this.gstNo,
    required this.stateCode,
    this.timezone = 'Asia/Kolkata',
    this.upiId,
    required this.registrationType,
    this.businessType = CompanyBusinessTypes.proprietorship,
    this.financialYearName,
    this.financialYearStartDate,
    this.financialYearEndDate,
  });

  Map<String, dynamic> toJson() {
    final normalizedTimezone =
        timezone.trim().isEmpty ? 'Asia/Kolkata' : timezone.trim();
    return {
      'companyName': companyName,
      'companyCode': companyCode,
      'city': city,
      'pinCode': pinCode,
      'pan': pan,
      'ownerName': ownerName,
      'mobileNo': mobileNo,
      'email': email,
      'address': address,
      'gstNo': gstNo,
      'stateCode': stateCode,
      'timezone': normalizedTimezone,
      'upiId': upiId,
      'registrationType': registrationType,
      'businessType': businessType,
      if (financialYearName != null) 'financialYearName': financialYearName,
      if (financialYearStartDate != null)
        'financialYearStartDate':
            formatApiDateUtcMidnight(financialYearStartDate!),
      if (financialYearEndDate != null)
        'financialYearEndDate':
            formatApiDateUtcMidnight(financialYearEndDate!),
    };
  }
}
