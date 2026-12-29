import 'package:flutter_riverpod/flutter_riverpod.dart';
import '../../auth/presentation/auth_notifier.dart';
import '../data/dashboard_repository.dart';
import '../domain/dashboard_models.dart';

final dashboardInitProvider = FutureProvider<DashboardInitDto>((ref) async {
  final repo = ref.watch(dashboardRepositoryProvider);
  return await repo.getDashboardInit();
});

final dashboardTrendProvider = FutureProvider.family<List<DashboardTrendPointDto>, String>((ref, period) async {
  final repo = ref.watch(dashboardRepositoryProvider);
  return await repo.getDashboardTrend(period: period);
});

final dashboardWidgetsProvider = FutureProvider<DashboardWidgetsDto>((ref) async {
  final repo = ref.watch(dashboardRepositoryProvider);
  return await repo.getDashboardWidgets();
});

final accountingHealthCheckProvider =
    FutureProvider<AccountingHealthReportDto>((ref) async {
  final auth = ref.watch(authNotifierProvider);
  final companyId = auth.activeContext?.company.id ?? auth.user?.companyId;
  if (companyId == null) {
    throw StateError('No active company selected.');
  }
  return await ref.watch(dashboardRepositoryProvider).getHealthCheck(companyId);
});
