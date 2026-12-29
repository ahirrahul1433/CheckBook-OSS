import 'package:flutter_riverpod/flutter_riverpod.dart';
import '../data/ai_repository.dart';
import '../domain/ai_models.dart';

final aiInsightsProvider =
    FutureProvider.autoDispose<AiInsightsResponseDto>((ref) async {
  final repo = ref.watch(aiRepositoryProvider);
  return await repo.getInsights();
});

final aiDraftsProvider = FutureProvider.family
    .autoDispose<List<AiDraftSuggestionDto>, int?>((ref, status) async {
  final repo = ref.watch(aiRepositoryProvider);
  return await repo.getDrafts(status: status);
});

final aiPendingCountProvider = FutureProvider.autoDispose<int>((ref) async {
  final repo = ref.watch(aiRepositoryProvider);
  final insights = await repo.getInsights();
  return insights.pendingDraftsCount;
});

final aiSettingsProvider =
    FutureProvider.autoDispose<CompanyAiSettingsDto>((ref) async {
  final repo = ref.watch(aiRepositoryProvider);
  return await repo.getAiSettings();
});

final aiAnomaliesProvider =
    FutureProvider.autoDispose<List<AiAnomalyAlertDto>>((ref) async {
  final repo = ref.watch(aiRepositoryProvider);
  return await repo.getAnomalies();
});

final ownerApprovalsProvider = FutureProvider.family
    .autoDispose<List<ApprovalRequestDto>, String>((ref, status) async {
  final repo = ref.watch(aiRepositoryProvider);
  return await repo.getApprovals(status: status);
});
