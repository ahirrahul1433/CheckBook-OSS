enum AiProviderType {
  deterministic(0, 'Deterministic (Offline)'),
  ollama(1, 'Ollama (Local LLM)'),
  gemini(2, 'Google Gemini'),
  openAiCompatible(3, 'OpenAI-Compatible (OpenAI / Grok / Groq)'),
  anthropic(4, 'Anthropic Claude');

  const AiProviderType(this.value, this.label);
  final int value;
  final String label;

  static AiProviderType fromJson(dynamic raw) {
    if (raw is int) {
      return AiProviderType.values.firstWhere(
        (e) => e.value == raw,
        orElse: () => AiProviderType.deterministic,
      );
    }
    if (raw is String) {
      final lower = raw.toLowerCase();
      return AiProviderType.values.firstWhere(
        (e) => e.name.toLowerCase() == lower,
        orElse: () => AiProviderType.deterministic,
      );
    }
    return AiProviderType.deterministic;
  }
}

class AiVerificationLinkDto {
  final String label;
  final String routeKey;

  const AiVerificationLinkDto({
    required this.label,
    required this.routeKey,
  });

  factory AiVerificationLinkDto.fromJson(Map<String, dynamic> json) {
    return AiVerificationLinkDto(
      label: json['label'] as String? ?? '',
      routeKey: json['routeKey'] as String? ?? '',
    );
  }
}

class AiAskResponseDto {
  final String answer;
  final String groundedFactsJson;
  final String providerUsed;
  final List<String> citations;
  final List<AiVerificationLinkDto> verifiedLinks;

  AiAskResponseDto({
    required this.answer,
    required this.groundedFactsJson,
    required this.providerUsed,
    required this.citations,
    this.verifiedLinks = const [],
  });

  factory AiAskResponseDto.fromJson(Map<String, dynamic> json) {
    return AiAskResponseDto(
      answer: json['answer'] as String? ?? '',
      groundedFactsJson: json['groundedFactsJson'] as String? ?? '{}',
      providerUsed: json['providerUsed'] as String? ?? 'Deterministic',
      citations: (json['citations'] as List<dynamic>?)
              ?.map((e) => e.toString())
              .toList() ??
          const [],
      verifiedLinks: (json['verifiedLinks'] as List<dynamic>?)
              ?.map((e) =>
                  AiVerificationLinkDto.fromJson(e as Map<String, dynamic>))
              .toList() ??
          const [],
    );
  }
}

class AiAnomalyAlertDto {
  final String severity;
  final String category;
  final String title;
  final String description;
  final String targetRoute;

  const AiAnomalyAlertDto({
    required this.severity,
    required this.category,
    required this.title,
    required this.description,
    required this.targetRoute,
  });

  factory AiAnomalyAlertDto.fromJson(Map<String, dynamic> json) {
    return AiAnomalyAlertDto(
      severity: json['severity'] as String? ?? 'Medium',
      category: json['category'] as String? ?? '',
      title: json['title'] as String? ?? '',
      description: json['description'] as String? ?? '',
      targetRoute: json['targetRoute'] as String? ?? '',
    );
  }
}

class BankStatementIngestResponseDto {
  final int createdCount;
  final int duplicateCount;
  final int ambiguousCount;
  final List<AiDraftSuggestionDto> drafts;

  const BankStatementIngestResponseDto({
    required this.createdCount,
    required this.duplicateCount,
    required this.ambiguousCount,
    required this.drafts,
  });

  factory BankStatementIngestResponseDto.fromJson(Map<String, dynamic> json) {
    return BankStatementIngestResponseDto(
      createdCount: (json['createdCount'] as num?)?.toInt() ?? 0,
      duplicateCount: (json['duplicateCount'] as num?)?.toInt() ?? 0,
      ambiguousCount: (json['ambiguousCount'] as num?)?.toInt() ?? 0,
      drafts: (json['drafts'] as List<dynamic>?)
              ?.map((e) =>
                  AiDraftSuggestionDto.fromJson(e as Map<String, dynamic>))
              .toList() ??
          const [],
    );
  }
}

class AiInsightItemDto {
  final String category;
  final String severity;
  final String title;
  final String detail;
  final String actionRoute;

  AiInsightItemDto({
    required this.category,
    required this.severity,
    required this.title,
    required this.detail,
    required this.actionRoute,
  });

  factory AiInsightItemDto.fromJson(Map<String, dynamic> json) {
    return AiInsightItemDto(
      category: json['category'] as String? ?? '',
      severity: json['severity'] as String? ?? 'Info',
      title: json['title'] as String? ?? '',
      detail: json['detail'] as String? ?? '',
      actionRoute: json['actionRoute'] as String? ?? '',
    );
  }
}

class AiInsightsResponseDto {
  final List<AiInsightItemDto> insights;
  final int pendingDraftsCount;
  final DateTime generatedAtUtc;

  AiInsightsResponseDto({
    required this.insights,
    required this.pendingDraftsCount,
    required this.generatedAtUtc,
  });

  factory AiInsightsResponseDto.fromJson(Map<String, dynamic> json) {
    return AiInsightsResponseDto(
      insights: (json['insights'] as List<dynamic>?)
              ?.map(
                  (e) => AiInsightItemDto.fromJson(e as Map<String, dynamic>))
              .toList() ??
          const [],
      pendingDraftsCount: (json['pendingDraftsCount'] as num?)?.toInt() ?? 0,
      generatedAtUtc:
          DateTime.tryParse(json['generatedAtUtc'] as String? ?? '') ??
              DateTime.now().toUtc(),
    );
  }
}

class AiDraftSuggestionDto {
  final int id;
  final int sourceType;
  final int targetType;
  final int status;
  final String sourceHash;
  final String? bankAccountHint;
  final String? externalReference;
  final String sourcePreview;
  final String summary;
  final String payloadJson;
  final num confidenceScore;
  final int? matchedPartyId;
  final bool wasEdited;
  final String? rejectionReason;
  final String? createdEntityType;
  final int? createdEntityId;
  final DateTime createdAt;
  final String? createdBy;
  final DateTime? reviewedAt;
  final String? reviewedBy;

  AiDraftSuggestionDto({
    required this.id,
    required this.sourceType,
    required this.targetType,
    required this.status,
    required this.sourceHash,
    this.bankAccountHint,
    this.externalReference,
    required this.sourcePreview,
    required this.summary,
    required this.payloadJson,
    required this.confidenceScore,
    this.matchedPartyId,
    required this.wasEdited,
    this.rejectionReason,
    this.createdEntityType,
    this.createdEntityId,
    required this.createdAt,
    this.createdBy,
    this.reviewedAt,
    this.reviewedBy,
  });

  String get sourceTypeLabel {
    switch (sourceType) {
      case 1:
        return 'Bank SMS';
      case 2:
        return 'Call Audio';
      case 3:
        return 'Order Text';
      case 4:
        return 'Bill Image';
      case 5:
        return 'Chat Prompt';
      default:
        return 'Unknown';
    }
  }

  String get targetTypeLabel {
    switch (targetType) {
      case 1:
        return 'Receipt Voucher';
      case 2:
        return 'Payment Voucher';
      case 3:
        return 'Sales Invoice';
      case 4:
        return 'Purchase Invoice';
      case 5:
        return 'Ambiguous Review';
      default:
        return 'Draft';
    }
  }

  factory AiDraftSuggestionDto.fromJson(Map<String, dynamic> json) {
    return AiDraftSuggestionDto(
      id: (json['id'] as num?)?.toInt() ?? 0,
      sourceType: (json['sourceType'] as num?)?.toInt() ?? 0,
      targetType: (json['targetType'] as num?)?.toInt() ?? 0,
      status: (json['status'] as num?)?.toInt() ?? 1,
      sourceHash: json['sourceHash'] as String? ?? '',
      bankAccountHint: json['bankAccountHint'] as String?,
      externalReference: json['externalReference'] as String?,
      sourcePreview: json['sourcePreview'] as String? ?? '',
      summary: json['summary'] as String? ?? '',
      payloadJson: json['payloadJson'] as String? ?? '{}',
      confidenceScore: json['confidenceScore'] ?? 0,
      matchedPartyId: (json['matchedPartyId'] as num?)?.toInt(),
      wasEdited: json['wasEdited'] as bool? ?? false,
      rejectionReason: json['rejectionReason'] as String?,
      createdEntityType: json['createdEntityType'] as String?,
      createdEntityId: (json['createdEntityId'] as num?)?.toInt(),
      createdAt: DateTime.tryParse(json['createdAt'] as String? ?? '') ??
          DateTime.now().toUtc(),
      createdBy: json['createdBy'] as String?,
      reviewedAt: json['reviewedAt'] != null
          ? DateTime.tryParse(json['reviewedAt'].toString())
          : null,
      reviewedBy: json['reviewedBy'] as String?,
    );
  }
}

class CompanyAiSettingsDto {
  final AiProviderType primaryProvider;
  final bool allowExternalProvider;
  final bool hasApiKey;
  final String? apiKeyMask;
  final String? modelName;
  final String? customEndpointUrl;
  final DateTime? updatedAt;
  final String? updatedBy;

  CompanyAiSettingsDto({
    required this.primaryProvider,
    required this.allowExternalProvider,
    required this.hasApiKey,
    this.apiKeyMask,
    this.modelName,
    this.customEndpointUrl,
    this.updatedAt,
    this.updatedBy,
  });

  factory CompanyAiSettingsDto.fromJson(Map<String, dynamic> json) {
    return CompanyAiSettingsDto(
      primaryProvider: AiProviderType.fromJson(json['primaryProvider']),
      allowExternalProvider: json['allowExternalProvider'] as bool? ?? false,
      hasApiKey: json['hasApiKey'] as bool? ?? false,
      apiKeyMask: json['apiKeyMask'] as String?,
      modelName: json['modelName'] as String?,
      customEndpointUrl: json['customEndpointUrl'] as String?,
      updatedAt: json['updatedAt'] != null
          ? DateTime.tryParse(json['updatedAt'].toString())
          : null,
      updatedBy: json['updatedBy'] as String?,
    );
  }
}

class UpdateCompanyAiSettingsDto {
  final AiProviderType primaryProvider;
  final bool allowExternalProvider;
  final String? apiKey;
  final bool clearApiKey;
  final String? modelName;
  final String? customEndpointUrl;

  UpdateCompanyAiSettingsDto({
    required this.primaryProvider,
    required this.allowExternalProvider,
    this.apiKey,
    this.clearApiKey = false,
    this.modelName,
    this.customEndpointUrl,
  });

  Map<String, dynamic> toJson() {
    return {
      'primaryProvider': primaryProvider.value,
      'allowExternalProvider': allowExternalProvider,
      'apiKey': apiKey,
      'clearApiKey': clearApiKey,
      'modelName': modelName,
      'customEndpointUrl': customEndpointUrl,
    };
  }
}

class ApprovalRequestDto {
  final int id;
  final int? companyId;
  final String entityType;
  final int entityId;
  final String reason;
  final double amount;
  final String requestedBy;
  final DateTime requestedAtUtc;
  final String status;
  final String? reviewedBy;
  final DateTime? reviewedAtUtc;
  final String? reviewNotes;

  const ApprovalRequestDto({
    required this.id,
    this.companyId,
    required this.entityType,
    required this.entityId,
    required this.reason,
    required this.amount,
    required this.requestedBy,
    required this.requestedAtUtc,
    required this.status,
    this.reviewedBy,
    this.reviewedAtUtc,
    this.reviewNotes,
  });

  factory ApprovalRequestDto.fromJson(Map<String, dynamic> json) {
    return ApprovalRequestDto(
      id: (json['id'] as num?)?.toInt() ?? 0,
      companyId: (json['companyId'] as num?)?.toInt(),
      entityType: json['entityType'] as String? ?? 'Invoice',
      entityId: (json['entityId'] as num?)?.toInt() ?? 0,
      reason: json['reason'] as String? ?? '',
      amount: (json['amount'] as num?)?.toDouble() ?? 0,
      requestedBy: json['requestedBy'] as String? ?? '',
      requestedAtUtc:
          DateTime.tryParse(json['requestedAtUtc'] as String? ?? '') ??
              DateTime.now().toUtc(),
      status: json['status'] as String? ?? 'Pending',
      reviewedBy: json['reviewedBy'] as String?,
      reviewedAtUtc: json['reviewedAtUtc'] != null
          ? DateTime.tryParse(json['reviewedAtUtc'].toString())
          : null,
      reviewNotes: json['reviewNotes'] as String?,
    );
  }
}
