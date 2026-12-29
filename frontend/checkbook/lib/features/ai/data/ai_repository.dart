import 'dart:typed_data';
import 'package:dio/dio.dart';
import 'package:flutter_riverpod/flutter_riverpod.dart';
import '../../../core/network/api_error.dart';
import '../../../core/network/dio_client.dart';
import '../domain/ai_models.dart';

final aiRepositoryProvider = Provider<AiRepository>((ref) {
  return AiRepository(ref.watch(dioProvider));
});

class AiRepository {
  final Dio _dio;
  static final Options _aiTimeoutOptions =
      Options(receiveTimeout: const Duration(seconds: 45));
  static final Options _mediaTimeoutOptions = Options(
    sendTimeout: const Duration(seconds: 60),
    receiveTimeout: const Duration(seconds: 60),
  );

  AiRepository(this._dio);

  Future<T> _guard<T>(Future<T> Function() action) async {
    try {
      return await action();
    } on DioException catch (e) {
      throw toApiException(e);
    }
  }

  Future<AiAskResponseDto> askCopilot(String question,
      {String? language}) async {
    return _guard(() async {
      final response = await _dio.post(
        'ai/ask',
        data: {
          'question': question,
          'language': ?language,
        },
        options: _aiTimeoutOptions,
      );
      return AiAskResponseDto.fromJson(response.data as Map<String, dynamic>);
    });
  }

  Future<AiInsightsResponseDto> getInsights() async {
    return _guard(() async {
      final response = await _dio.get('ai/insights');
      return AiInsightsResponseDto.fromJson(
          response.data as Map<String, dynamic>);
    });
  }

  Future<List<AiDraftSuggestionDto>> getDrafts({int? status}) async {
    return _guard(() async {
      final queryParameters = <String, dynamic>{};
      if (status != null) {
        queryParameters['status'] = status;
      }

      final response = await _dio.get(
        'ai/drafts',
        queryParameters: queryParameters,
      );

      return (response.data as List<dynamic>)
          .map((e) => AiDraftSuggestionDto.fromJson(e as Map<String, dynamic>))
          .toList();
    });
  }

  Future<AiDraftSuggestionDto> ingestBankSms(String smsText,
      {String? sender}) async {
    return _guard(() async {
      final response = await _dio.post(
        'ai/ingest/bank-sms',
        data: {
          'rawText': smsText,
          if (sender != null && sender.isNotEmpty) 'sender': sender,
        },
        options: _aiTimeoutOptions,
      );
      return AiDraftSuggestionDto.fromJson(
          response.data as Map<String, dynamic>);
    });
  }

  Future<AiDraftSuggestionDto> ingestOrderText(String text,
      {String? callerPhone}) async {
    return _guard(() async {
      final response = await _dio.post(
        'ai/ingest/order-text',
        data: {
          'rawText': text,
          if (callerPhone != null && callerPhone.isNotEmpty)
            'callerPhone': callerPhone,
        },
        options: _aiTimeoutOptions,
      );
      return AiDraftSuggestionDto.fromJson(
          response.data as Map<String, dynamic>);
    });
  }

  Future<AiDraftSuggestionDto> ingestBillImage(
      Uint8List bytes, String fileName) async {
    return _guard(() async {
      final formData = FormData.fromMap({
        'file': MultipartFile.fromBytes(bytes, filename: fileName),
      });
      final response = await _dio.post(
        'ai/ingest/bill-image',
        data: formData,
        options: _mediaTimeoutOptions,
      );
      return AiDraftSuggestionDto.fromJson(
          response.data as Map<String, dynamic>);
    });
  }

  Future<AiDraftSuggestionDto> ingestCallAudio(
    Uint8List bytes,
    String fileName, {
    String? callerPhone,
  }) async {
    return _guard(() async {
      final formData = FormData.fromMap({
        'file': MultipartFile.fromBytes(bytes, filename: fileName),
        if (callerPhone != null && callerPhone.isNotEmpty)
          'callerPhone': callerPhone,
      });
      final response = await _dio.post(
        'ai/ingest/call-audio',
        data: formData,
        options: _mediaTimeoutOptions,
      );
      return AiDraftSuggestionDto.fromJson(
          response.data as Map<String, dynamic>);
    });
  }

  Future<AiDraftSuggestionDto> approveDraft(int id,
      {String? editedPayloadJson}) async {
    return _guard(() async {
      final payload = <String, dynamic>{};
      if (editedPayloadJson != null) {
        payload['editedPayloadJson'] = editedPayloadJson;
      }
      final response = await _dio.post(
        'ai/drafts/$id/approve',
        data: payload,
      );
      return AiDraftSuggestionDto.fromJson(
          response.data as Map<String, dynamic>);
    });
  }

  Future<AiDraftSuggestionDto> rejectDraft(int id, {String? reason}) async {
    return _guard(() async {
      final payload = <String, dynamic>{};
      if (reason != null) {
        payload['reason'] = reason;
      }
      final response = await _dio.post(
        'ai/drafts/$id/reject',
        data: payload,
      );
      return AiDraftSuggestionDto.fromJson(
          response.data as Map<String, dynamic>);
    });
  }

  Future<CompanyAiSettingsDto> getAiSettings() async {
    return _guard(() async {
      final response = await _dio.get('ai/settings');
      return CompanyAiSettingsDto.fromJson(
          response.data as Map<String, dynamic>);
    });
  }

  Future<CompanyAiSettingsDto> updateAiSettings(
      UpdateCompanyAiSettingsDto dto) async {
    return _guard(() async {
      final response = await _dio.put(
        'ai/settings',
        data: dto.toJson(),
      );
      return CompanyAiSettingsDto.fromJson(
          response.data as Map<String, dynamic>);
    });
  }

  Future<BankStatementIngestResponseDto> ingestBankStatement(
      Uint8List bytes, String fileName) async {
    return _guard(() async {
      final formData = FormData.fromMap({
        'file': MultipartFile.fromBytes(bytes, filename: fileName),
      });
      final response = await _dio.post(
        'ai/ingest/bank-statement',
        data: formData,
        options: _mediaTimeoutOptions,
      );
      return BankStatementIngestResponseDto.fromJson(
          response.data as Map<String, dynamic>);
    });
  }

  Future<List<AiAnomalyAlertDto>> getAnomalies() async {
    return _guard(() async {
      final response = await _dio.get('ai/anomalies');
      return (response.data as List<dynamic>)
          .map((e) => AiAnomalyAlertDto.fromJson(e as Map<String, dynamic>))
          .toList();
    });
  }

  Future<List<ApprovalRequestDto>> getApprovals(
      {String status = 'Pending'}) async {
    return _guard(() async {
      final response = await _dio.get(
        'approvals',
        queryParameters: {'status': status},
      );
      return (response.data as List<dynamic>)
          .map((e) => ApprovalRequestDto.fromJson(e as Map<String, dynamic>))
          .toList();
    });
  }

  Future<ApprovalRequestDto> approveRequest(int id,
      {String? reviewNotes}) async {
    return _guard(() async {
      final response = await _dio.post(
        'approvals/$id/approve',
        data: reviewNotes != null ? {'reviewNotes': reviewNotes} : null,
      );
      return ApprovalRequestDto.fromJson(
          response.data as Map<String, dynamic>);
    });
  }

  Future<ApprovalRequestDto> rejectRequest(int id,
      {String? reviewNotes}) async {
    return _guard(() async {
      final response = await _dio.post(
        'approvals/$id/reject',
        data: reviewNotes != null ? {'reviewNotes': reviewNotes} : null,
      );
      return ApprovalRequestDto.fromJson(
          response.data as Map<String, dynamic>);
    });
  }
}
