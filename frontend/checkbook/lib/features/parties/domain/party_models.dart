import '../../../core/utils/api_date.dart';

class PartyDto {
  final int id;
  final int? companyId;
  final int accountId;
  final String partyName;
  final String partyType;
  final String mobileNo;
  final String gstin;
  final int registrationType;
  final double creditLimit;
  final int creditDays;
  final double openingBalance;
  final String? city;
  final String email;
  final String address;
  final String contactPerson;
  final String state;
  final String stateCode;
  final String pincode;
  final String pan;
  final String area;
  final String accountGroup;
  final String openingBalanceType;
  final DateTime? openingBalanceDate;

  const PartyDto({
    required this.id,
    this.companyId,
    required this.accountId,
    required this.partyName,
    required this.partyType,
    required this.mobileNo,
    required this.gstin,
    required this.registrationType,
    this.creditLimit = 0.0,
    required this.creditDays,
    required this.openingBalance,
    this.city,
    this.email = '',
    this.address = '',
    this.contactPerson = '',
    this.state = '',
    this.stateCode = '',
    this.pincode = '',
    this.pan = '',
    this.area = '',
    this.accountGroup = '',
    this.openingBalanceType = 'Dr',
    this.openingBalanceDate,
  });

  factory PartyDto.fromJson(Map<String, dynamic> json) {
    return PartyDto(
      id: (json['id'] as num?)?.toInt() ?? 0,
      companyId: (json['companyId'] as num?)?.toInt(),
      accountId: (json['accountId'] as num?)?.toInt() ?? 0,
      partyName: json['partyName'] as String? ?? '',
      partyType: json['partyType'] as String? ?? 'Customer',
      mobileNo: json['mobileNo'] as String? ?? '',
      gstin: json['gstin'] as String? ?? '',
      registrationType: (json['registrationType'] as num?)?.toInt() ?? 0,
      creditLimit: (json['creditLimit'] as num?)?.toDouble() ?? 0.0,
      creditDays: (json['creditDays'] as num?)?.toInt() ?? 0,
      openingBalance: (json['openingBalance'] as num?)?.toDouble() ?? 0.0,
      city: json['city'] as String?,
      email: json['email'] as String? ?? '',
      address: json['address'] as String? ?? '',
      contactPerson: json['contactPerson'] as String? ?? '',
      state: json['state'] as String? ?? '',
      stateCode: json['stateCode'] as String? ?? '',
      pincode: json['pincode'] as String? ?? '',
      pan: json['pan'] as String? ?? '',
      area: json['area'] as String? ?? '',
      accountGroup: json['accountGroup'] as String? ?? '',
      openingBalanceType: json['openingBalanceType'] as String? ?? 'Dr',
      openingBalanceDate: json['openingBalanceDate'] != null
          ? DateTime.tryParse(json['openingBalanceDate'].toString())
          : null,
    );
  }
}

class PartyBalanceDto {
  final int partyId;
  final int accountId;
  final double closingBalance;
  final String balanceType;
  final String? city;

  const PartyBalanceDto({
    required this.partyId,
    required this.accountId,
    required this.closingBalance,
    required this.balanceType,
    this.city,
  });

  factory PartyBalanceDto.fromJson(Map<String, dynamic> json) {
    return PartyBalanceDto(
      partyId: (json['partyId'] as num?)?.toInt() ?? 0,
      accountId: (json['accountId'] as num?)?.toInt() ?? 0,
      closingBalance: (json['closingBalance'] as num?)?.toDouble() ?? 0.0,
      balanceType: json['balanceType'] as String? ?? 'DB',
      city: json['city'] as String?,
    );
  }
}

class PartyCreateDto {
  final String partyName;
  final String partyType;
  final String mobileNo;
  final String email;
  final String address;
  final String gstin;
  final int registrationType;
  final double creditLimit;
  final int creditDays;
  final double openingBalance;
  final String contactPerson;
  final String state;
  final String stateCode;
  final String? city;
  final String pincode;
  final String pan;
  final String area;
  final String accountGroup;
  final String openingBalanceType;
  final DateTime? openingBalanceDate;

  const PartyCreateDto({
    required this.partyName,
    required this.partyType,
    this.mobileNo = '',
    this.email = '',
    this.address = '',
    this.gstin = '',
    this.registrationType = 0,
    this.creditLimit = 0,
    this.creditDays = 0,
    this.openingBalance = 0,
    this.contactPerson = '',
    this.state = '',
    this.stateCode = '',
    this.city,
    this.pincode = '',
    this.pan = '',
    this.area = '',
    this.accountGroup = '',
    this.openingBalanceType = 'Dr',
    this.openingBalanceDate,
  });

  Map<String, dynamic> toJson() => {
        'partyName': partyName,
        'partyType': partyType,
        'mobileNo': mobileNo,
        'email': email,
        'address': address,
        'gstin': gstin,
        'registrationType': registrationType,
        'creditLimit': creditLimit,
        'creditDays': creditDays,
        'openingBalance': openingBalance,
        'contactPerson': contactPerson,
        'state': state,
        'stateCode': stateCode,
        if (city != null && city!.isNotEmpty) 'city': city,
        'pincode': pincode,
        'pan': pan,
        'area': area,
        'accountGroup': accountGroup,
        'openingBalanceType': openingBalanceType,
        if (openingBalanceDate != null)
          'openingBalanceDate': formatApiDateUtcMidnight(openingBalanceDate!),
      };
}

class AccountGroupDto {
  final int id;
  final int? companyId;
  final String groupName;
  final String nature;
  final String parentGroupName;
  final bool isSystem;
  final bool isActive;
  final int linkedAccountCount;

  const AccountGroupDto({
    required this.id,
    this.companyId,
    required this.groupName,
    required this.nature,
    this.parentGroupName = '',
    this.isSystem = false,
    this.isActive = true,
    this.linkedAccountCount = 0,
  });

  factory AccountGroupDto.fromJson(Map<String, dynamic> json) {
    return AccountGroupDto(
      id: (json['id'] as num?)?.toInt() ?? 0,
      companyId: (json['companyId'] as num?)?.toInt(),
      groupName: json['groupName'] as String? ?? '',
      nature: json['nature'] as String? ?? 'Asset',
      parentGroupName: json['parentGroupName'] as String? ?? '',
      isSystem: json['isSystem'] as bool? ?? false,
      isActive: json['isActive'] as bool? ?? true,
      linkedAccountCount: (json['linkedAccountCount'] as num?)?.toInt() ?? 0,
    );
  }
}

class AccountGroupCreateUpdateDto {
  final String groupName;
  final String nature;
  final String parentGroupName;

  const AccountGroupCreateUpdateDto({
    required this.groupName,
    required this.nature,
    this.parentGroupName = '',
  });

  Map<String, dynamic> toJson() => {
        'groupName': groupName,
        'nature': nature,
        'parentGroupName': parentGroupName,
      };
}
