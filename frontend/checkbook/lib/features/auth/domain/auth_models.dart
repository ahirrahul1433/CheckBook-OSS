class LoginRequest {
  final String userName;
  final String password;

  LoginRequest({required this.userName, required this.password});

  Map<String, dynamic> toJson() {
    return {'userName': userName, 'password': password};
  }
}

class LoginResponse {
  final String message;
  final String token;
  final String? refreshToken;
  final int userId;
  final int companyId;
  final String fullName;
  final String userName;
  final String role;

  LoginResponse({
    required this.message,
    required this.token,
    this.refreshToken,
    required this.userId,
    required this.companyId,
    required this.fullName,
    required this.userName,
    required this.role,
  });

  factory LoginResponse.fromJson(Map<String, dynamic> json) {
    return LoginResponse(
      message: json['message'] ?? '',
      token: json['token'] ?? '',
      refreshToken: json['refreshToken'] as String?,
      userId: json['userId'] ?? 0,
      companyId: json['companyId'] ?? 0,
      fullName: json['fullName'] ?? '',
      userName: json['userName'] ?? '',
      role: json['role'] ?? '',
    );
  }
}

class RefreshTokenRequest {
  final String refreshToken;
  final int? companyId;

  RefreshTokenRequest({required this.refreshToken, this.companyId});

  Map<String, dynamic> toJson() => {
        'refreshToken': refreshToken,
        if (companyId != null && companyId! > 0) 'companyId': companyId,
      };
}

class RefreshTokenResponse {
  final String token;
  final String refreshToken;
  final int userId;
  final int companyId;
  final String fullName;
  final String userName;
  final String role;

  RefreshTokenResponse({
    required this.token,
    required this.refreshToken,
    required this.userId,
    required this.companyId,
    required this.fullName,
    required this.userName,
    required this.role,
  });

  factory RefreshTokenResponse.fromJson(Map<String, dynamic> json) {
    return RefreshTokenResponse(
      token: json['token'] ?? '',
      refreshToken: json['refreshToken'] ?? '',
      userId: json['userId'] ?? 0,
      companyId: json['companyId'] ?? 0,
      fullName: json['fullName'] ?? '',
      userName: json['userName'] ?? '',
      role: json['role'] ?? '',
    );
  }
}

class AuthorizedCompany {
  final int id;
  final String companyName;
  final int registrationType;

  AuthorizedCompany({
    required this.id,
    required this.companyName,
    this.registrationType = 1,
  });

  factory AuthorizedCompany.fromJson(Map<String, dynamic> json) {
    return AuthorizedCompany(
      id: json['id'],
      companyName: json['companyName'],
      registrationType: (json['registrationType'] as num?)?.toInt() ?? 1,
    );
  }
}

class CompanyContextRequest {
  final int companyId;
  CompanyContextRequest({required this.companyId});

  Map<String, dynamic> toJson() => {'companyId': companyId};
}

class CompanyContextResponse {
  final AuthorizedCompany company;
  final Map<String, dynamic>
  financialYear; // Keep it dynamic for now as we just store it
  final String accessMode;
  final String? token;
  final String? refreshToken;

  CompanyContextResponse({
    required this.company,
    required this.financialYear,
    required this.accessMode,
    this.token,
    this.refreshToken,
  });

  factory CompanyContextResponse.fromJson(Map<String, dynamic> json) {
    return CompanyContextResponse(
      company: AuthorizedCompany.fromJson(json['company']),
      financialYear: json['financialYear'],
      accessMode: json['accessMode'],
      token: json['token'] as String?,
      refreshToken: json['refreshToken'] as String?,
    );
  }
}

class DemoInfo {
  final bool enabled;
  final String? username;
  final String? password;
  final String? companyName;

  const DemoInfo({
    required this.enabled,
    this.username,
    this.password,
    this.companyName,
  });

  bool get isUsable =>
      enabled &&
      username != null &&
      username!.trim().isNotEmpty &&
      password != null &&
      password!.isNotEmpty;

  factory DemoInfo.fromJson(Map<String, dynamic> json) {
    return DemoInfo(
      enabled: json['enabled'] == true,
      username: json['username'] as String?,
      password: json['password'] as String?,
      companyName: json['companyName'] as String?,
    );
  }
}
