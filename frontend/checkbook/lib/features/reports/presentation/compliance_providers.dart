import 'package:flutter_riverpod/flutter_riverpod.dart';
import '../../auth/presentation/auth_notifier.dart';
import '../data/compliance_repository.dart';
import '../domain/compliance_models.dart';
import 'report_providers.dart';

typedef IncomeTaxOptFilter = ({
  int? financialYearId,
  double ded80C,
  double ded80D,
});

int _resolveCompanyId(Ref ref) {
  final auth = ref.watch(authNotifierProvider);
  return auth.activeContext?.company.id ?? auth.user?.companyId ?? 1;
}

final taxCalendarProvider = FutureProvider<TaxCalendarResponseDto>((ref) {
  final companyId = _resolveCompanyId(ref);
  return ref.watch(complianceRepositoryProvider).getTaxCalendar(companyId);
});

final gstWizardProvider =
    FutureProvider.family<GstWizardResponseDto, GstPeriodFilter>((ref, p) {
  final companyId = _resolveCompanyId(ref);
  return ref
      .watch(complianceRepositoryProvider)
      .getGstWizard(companyId, year: p.year, month: p.month);
});

final noticeShieldProvider = FutureProvider<NoticeShieldResponseDto>((ref) {
  final companyId = _resolveCompanyId(ref);
  return ref.watch(complianceRepositoryProvider).getNoticeShield(companyId);
});

final fixedAssetsProvider = FutureProvider<List<FixedAssetDto>>((ref) {
  final companyId = _resolveCompanyId(ref);
  return ref.watch(complianceRepositoryProvider).getFixedAssets(companyId);
});

final incomeTaxOptimizerProvider = FutureProvider.family<
    IncomeTaxOptimizerResponseDto, IncomeTaxOptFilter>((ref, f) {
  final companyId = _resolveCompanyId(ref);
  return ref.watch(complianceRepositoryProvider).getIncomeTaxOptimizer(
        companyId,
        financialYearId: f.financialYearId,
        deductions80C: f.ded80C,
        deductions80D: f.ded80D,
      );
});
