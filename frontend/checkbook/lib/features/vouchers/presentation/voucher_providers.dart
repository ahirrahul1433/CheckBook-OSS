import 'package:flutter_riverpod/flutter_riverpod.dart';
import '../../../core/network/tenant_request_guard.dart';
import '../../auth/presentation/auth_notifier.dart';
import '../data/voucher_repository.dart';
import '../domain/voucher_models.dart';

final vouchersListProvider = FutureProvider<List<VoucherResponseDto>>((ref) {
  return ref.watch(voucherRepositoryProvider).getVouchers(
        summaryOnly: true,
        excludeInvoiceJournals: true,
      );
});

final accountsListProvider = FutureProvider<List<AccountDto>>((ref) {
  final companyId = ref.watch(authNotifierProvider).activeContext?.company.id ??
      ref.watch(authNotifierProvider).user?.companyId ??
      1;
  return ref.watch(voucherRepositoryProvider).getAccounts(companyId);
});

final pendingChequesProvider = FutureProvider<List<PendingChequeDto>>((ref) {
  return ref.watch(voucherRepositoryProvider).getPendingCheques();
});

class BankStatementReconNotifier
    extends Notifier<AsyncValue<BankStatementReconPreviewDto?>> {
  @override
  AsyncValue<BankStatementReconPreviewDto?> build() => const AsyncData(null);

  Future<void> importStatement({
    required int bankAccountId,
    required String fileName,
    required String contentBase64,
  }) async {
    state = const AsyncLoading();
    try {
      final preview =
          await ref.read(voucherRepositoryProvider).importBankStatement(
                bankAccountId: bankAccountId,
                fileName: fileName,
                contentBase64: contentBase64,
              );
      state = AsyncData(preview);
    } catch (e, st) {
      if (!ref.mounted || TenantRequestGuard.isTenantSwitchCancel(e)) return;
      state = AsyncError(e, st);
    }
  }

  void clear() {
    state = const AsyncData(null);
  }
}

final bankStatementReconProvider = NotifierProvider<BankStatementReconNotifier,
    AsyncValue<BankStatementReconPreviewDto?>>(
  BankStatementReconNotifier.new,
);
