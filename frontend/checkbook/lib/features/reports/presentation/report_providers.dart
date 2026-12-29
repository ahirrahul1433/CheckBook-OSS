import 'package:flutter_riverpod/flutter_riverpod.dart';
import '../../../core/network/tenant_request_guard.dart';
import '../../auth/presentation/auth_notifier.dart';
import '../../dashboard/presentation/dashboard_controller.dart';
import '../../inventory/presentation/inventory_providers.dart';
import '../../sales/data/invoice_repository.dart';
import '../data/report_repository.dart';
import '../domain/report_models.dart';

typedef DateRangeFilter = ({DateTime from, DateTime to});
typedef GstPeriodFilter = ({int year, int month});

final salesSummaryProvider =
    FutureProvider.family<List<PeriodSummaryDto>, DateRangeFilter>(
        (ref, range) {
  return ref
      .watch(reportRepositoryProvider)
      .getSalesSummary(range.from, range.to);
});

final purchaseSummaryProvider =
    FutureProvider.family<List<PeriodSummaryDto>, DateRangeFilter>(
        (ref, range) {
  return ref
      .watch(reportRepositoryProvider)
      .getPurchaseSummary(range.from, range.to);
});

final customerOutstandingProvider =
    FutureProvider<List<OutstandingDto>>((ref) {
  final companyId = ref.watch(authNotifierProvider).activeContext?.company.id ??
      ref.watch(authNotifierProvider).user?.companyId ??
      1;
  return ref.watch(reportRepositoryProvider).getCustomerOutstanding(companyId);
});

final supplierOutstandingProvider =
    FutureProvider<List<OutstandingDto>>((ref) {
  final companyId = ref.watch(authNotifierProvider).activeContext?.company.id ??
      ref.watch(authNotifierProvider).user?.companyId ??
      1;
  return ref.watch(reportRepositoryProvider).getSupplierOutstanding(companyId);
});

final gstr1SummaryProvider =
    FutureProvider.family<Gstr1SummaryDto, GstPeriodFilter>((ref, period) {
  final companyId = ref.watch(authNotifierProvider).activeContext?.company.id ??
      ref.watch(authNotifierProvider).user?.companyId ??
      1;
  return ref
      .watch(reportRepositoryProvider)
      .getGstr1Summary(companyId, period.year, period.month);
});

final gstr3bSummaryProvider =
    FutureProvider.family<Gstr3bSummaryDto, GstPeriodFilter>((ref, period) {
  final companyId = ref.watch(authNotifierProvider).activeContext?.company.id ??
      ref.watch(authNotifierProvider).user?.companyId ??
      1;
  return ref
      .watch(reportRepositoryProvider)
      .getGstr3bSummary(companyId, period.year, period.month);
});

final trialBalanceProvider =
    FutureProvider.family<List<TrialBalanceRowDto>, DateTime?>((ref, asOf) {
  final auth = ref.watch(authNotifierProvider);
  final companyId =
      auth.activeContext?.company.id ?? auth.user?.companyId ?? 1;
  final fyId =
      (auth.activeContext?.financialYear['id'] as num?)?.toInt() ?? 1;
  return ref
      .watch(reportRepositoryProvider)
      .getTrialBalance(companyId, fyId, asOf);
});

typedef LedgerListFilter = ({
  DateTime? from,
  DateTime? to,
  String search,
  String city,
});

typedef AccountLedgerFilter = ({
  int accountId,
  DateTime? from,
  DateTime? to,
});

typedef DayBookFilter = ({
  DateTime? from,
  DateTime? to,
  String voucherType,
});

final ledgerListProvider =
    FutureProvider.family<List<AccountLedgerListItemDto>, LedgerListFilter>(
        (ref, f) {
  return ref.watch(reportRepositoryProvider).getLedgerList(
        fromDate: f.from,
        toDate: f.to,
        search: f.search,
        city: f.city,
      );
});

final accountLedgerProvider =
    FutureProvider.family<AccountLedgerStatementDto, AccountLedgerFilter>(
        (ref, f) {
  return ref.watch(reportRepositoryProvider).getAccountLedger(
        f.accountId,
        fromDate: f.from,
        toDate: f.to,
      );
});

final financialStatementsProvider =
    FutureProvider.family<FinancialStatementsDto, DateRangeFilter?>(
        (ref, range) {
  return ref.watch(reportRepositoryProvider).getFinancialStatements(
        fromDate: range?.from,
        toDate: range?.to,
      );
});

final scheduleIIIBalanceSheetProvider =
    FutureProvider.family<ScheduleIIIBalanceSheetDto, DateTime?>(
        (ref, asOfDate) {
  final auth = ref.watch(authNotifierProvider);
  final companyId =
      auth.activeContext?.company.id ?? auth.user?.companyId ?? 1;
  final fyId =
      (auth.activeContext?.financialYear['id'] as num?)?.toInt();
  return ref.watch(reportRepositoryProvider).getScheduleIIIBalanceSheet(
        companyId,
        financialYearId: fyId,
        asOfDate: asOfDate,
      );
});

final dayBookProvider =
    FutureProvider.family<List<DayBookRowDto>, DayBookFilter>((ref, f) {
  return ref.watch(reportRepositoryProvider).getDayBook(
        fromDate: f.from,
        toDate: f.to,
        voucherType: f.voucherType,
      );
});

typedef OutstandingAgeingFilter = ({
  String type,
  DateTime? asOfDate,
  String? area,
});

final cdnrReportProvider =
    FutureProvider.family<List<CdnrReportDto>, GstPeriodFilter>((ref, period) {
  final companyId = ref.watch(authNotifierProvider).activeContext?.company.id ??
      ref.watch(authNotifierProvider).user?.companyId ??
      1;
  return ref
      .watch(reportRepositoryProvider)
      .getCdnrReport(companyId, period.year, period.month);
});

final outstandingAgeingProvider =
    FutureProvider.family<OutstandingAgeingReportDto, OutstandingAgeingFilter>(
        (ref, f) {
  final companyId = ref.watch(authNotifierProvider).activeContext?.company.id ??
      ref.watch(authNotifierProvider).user?.companyId ??
      1;
  return ref.watch(reportRepositoryProvider).getOutstandingAgeing(
        companyId,
        type: f.type,
        asOfDate: f.asOfDate,
        area: f.area,
      );
});

class Gstr2bReconciliationNotifier
    extends Notifier<AsyncValue<Gstr2bReconciliationDto?>> {
  @override
  AsyncValue<Gstr2bReconciliationDto?> build() => const AsyncData(null);

  Future<void> reconcile({
    required int companyId,
    required int year,
    required int month,
    required String gstr2bJson,
  }) async {
    state = const AsyncLoading();
    try {
      final result = await ref
          .read(reportRepositoryProvider)
          .reconcileGstr2b(companyId, year, month, gstr2bJson);
      state = AsyncData(result);
    } catch (e, st) {
      if (!ref.mounted || TenantRequestGuard.isTenantSwitchCancel(e)) return;
      state = AsyncError(e, st);
    }
  }

  void clear() {
    state = const AsyncData(null);
  }

  Future<void> setImsAction({
    required int companyId,
    required int invoiceId,
    required String action,
    String? remarks,
  }) async {
    final updatedAction = await ref.read(reportRepositoryProvider).setImsAction(
          companyId,
          invoiceId,
          action: action,
          remarks: remarks,
        );
    final current = state.asData?.value;
    if (current == null) return;
    state = AsyncData(
      Gstr2bReconciliationDto(
        year: current.year,
        month: current.month,
        matchedCount: current.matchedCount,
        amountMismatchCount: current.amountMismatchCount,
        missingIn2BCount: current.missingIn2BCount,
        missingInBooksCount: current.missingInBooksCount,
        totalBooksTaxable: current.totalBooksTaxable,
        totalBooksItc: current.totalBooksItc,
        totalGstr2bTaxable: current.totalGstr2bTaxable,
        totalGstr2bItc: current.totalGstr2bItc,
        atRiskItc: current.atRiskItc,
        rows: current.rows
            .map((r) => r.booksInvoiceId == invoiceId
                ? r.copyWith(imsAction: updatedAction)
                : r)
            .toList(),
      ),
    );
  }
}

final gstr2bReconciliationProvider = NotifierProvider<
    Gstr2bReconciliationNotifier, AsyncValue<Gstr2bReconciliationDto?>>(
  Gstr2bReconciliationNotifier.new,
);

final gstr9SummaryProvider = FutureProvider<Gstr9SummaryDto>((ref) {
  final companyId = ref.watch(authNotifierProvider).activeContext?.company.id ??
      ref.watch(authNotifierProvider).user?.companyId ??
      1;
  return ref.watch(reportRepositoryProvider).getGstr9Summary(companyId);
});

final tdsTcsSummaryProvider = FutureProvider<TdsTcsSummaryDto>((ref) {
  final companyId = ref.watch(authNotifierProvider).activeContext?.company.id ??
      ref.watch(authNotifierProvider).user?.companyId ??
      1;
  return ref.watch(reportRepositoryProvider).getTdsTcsSummary(companyId);
});

final demandForecastProvider = FutureProvider<DemandForecastReportDto>((ref) {
  final companyId = ref.watch(authNotifierProvider).activeContext?.company.id ??
      ref.watch(authNotifierProvider).user?.companyId ??
      1;
  return ref.watch(reportRepositoryProvider).getDemandForecast(companyId);
});

final cashFlowForecastProvider = FutureProvider<CashFlowForecastDto>((ref) {
  final companyId = ref.watch(authNotifierProvider).activeContext?.company.id ??
      ref.watch(authNotifierProvider).user?.companyId ??
      1;
  return ref.watch(reportRepositoryProvider).getCashFlowForecast(companyId);
});

typedef CashBankBookFilter = ({
  bool isBank,
  DateTime from,
  DateTime to,
  int financialYearId,
  int accountId,
});

typedef InventoryRangeFilter = ({
  DateTime from,
  DateTime to,
  String category,
});

typedef StockValuationFilter = ({
  DateTime asOfDate,
  String category,
});

final cashBankBookProvider =
    FutureProvider.family<CashBankBookDto, CashBankBookFilter>((ref, f) {
  return ref.watch(reportRepositoryProvider).getCashOrBankBook(
        isBank: f.isBank,
        fromDate: f.from,
        toDate: f.to,
        financialYearId: f.financialYearId,
        accountId: f.accountId,
      );
});

final customerWiseSalesProvider =
    FutureProvider.family<List<PartyWiseSummaryDto>, DateRangeFilter>(
        (ref, range) {
  return ref
      .watch(reportRepositoryProvider)
      .getCustomerWiseSales(range.from, range.to);
});

final productWiseSalesProvider =
    FutureProvider.family<List<ProductWiseSummaryDto>, DateRangeFilter>(
        (ref, range) {
  return ref
      .watch(reportRepositoryProvider)
      .getProductWiseSales(range.from, range.to);
});

final salesTaxSummaryProvider =
    FutureProvider.family<List<ReportTaxSummaryDto>, DateRangeFilter>(
        (ref, range) {
  return ref
      .watch(reportRepositoryProvider)
      .getSalesTaxSummary(range.from, range.to);
});

final supplierWisePurchaseProvider =
    FutureProvider.family<List<PartyWiseSummaryDto>, DateRangeFilter>(
        (ref, range) {
  return ref
      .watch(reportRepositoryProvider)
      .getSupplierWisePurchase(range.from, range.to);
});

final productWisePurchaseProvider =
    FutureProvider.family<List<ProductWiseSummaryDto>, DateRangeFilter>(
        (ref, range) {
  return ref
      .watch(reportRepositoryProvider)
      .getProductWisePurchase(range.from, range.to);
});

final purchaseTaxSummaryProvider =
    FutureProvider.family<List<ReportTaxSummaryDto>, DateRangeFilter>(
        (ref, range) {
  return ref
      .watch(reportRepositoryProvider)
      .getPurchaseTaxSummary(range.from, range.to);
});

final stockStatementProvider =
    FutureProvider.family<List<StockStatementDto>, InventoryRangeFilter>(
        (ref, f) {
  return ref
      .watch(reportRepositoryProvider)
      .getStockStatement(f.from, f.to, category: f.category);
});

final stockValuationProvider =
    FutureProvider.family<List<StockValuationDto>, StockValuationFilter>(
        (ref, f) {
  return ref
      .watch(reportRepositoryProvider)
      .getStockValuation(f.asOfDate, category: f.category);
});

final nonMovingStockProvider =
    FutureProvider.family<List<NonMovingStockDto>, int>((ref, minDaysInactive) {
  return ref
      .watch(reportRepositoryProvider)
      .getNonMovingStock(minDaysInactive: minDaysInactive);
});

final reorderLevelReportProvider =
    FutureProvider<List<ReorderLevelDto>>((ref) {
  return ref.watch(reportRepositoryProvider).getReorderLevelReport();
});

final itemWiseGrossProfitProvider =
    FutureProvider.family<List<ItemWiseGrossProfitDto>, InventoryRangeFilter>(
        (ref, f) {
  return ref
      .watch(reportRepositoryProvider)
      .getItemWiseGrossProfit(f.from, f.to, category: f.category);
});

final cancelledInvoicesProvider =
    FutureProvider.family<InvoicePageResult, int>((ref, page) {
  final auth = ref.watch(authNotifierProvider);
  final fyId = (auth.activeContext?.financialYear['id'] as num?)?.toInt();
  return ref.watch(invoiceRepositoryProvider).getInvoicesPage(
        page: page,
        pageSize: 500,
        financialYearId: fyId,
        onlyCancelled: true,
      );
});

/// Invalidates cached report, ledger, stock, and dashboard providers after any
/// accounting, sales, purchase, voucher, or inventory mutation so keep-alive
/// IndexedStack report tabs immediately reflect newly saved entries.
void invalidateAllReportProviders(WidgetRef ref) {
  ref.invalidate(ledgerListProvider);
  ref.invalidate(accountLedgerProvider);
  ref.invalidate(dayBookProvider);
  ref.invalidate(financialStatementsProvider);
  ref.invalidate(scheduleIIIBalanceSheetProvider);
  ref.invalidate(trialBalanceProvider);
  ref.invalidate(salesSummaryProvider);
  ref.invalidate(purchaseSummaryProvider);
  ref.invalidate(customerWiseSalesProvider);
  ref.invalidate(productWiseSalesProvider);
  ref.invalidate(salesTaxSummaryProvider);
  ref.invalidate(supplierWisePurchaseProvider);
  ref.invalidate(productWisePurchaseProvider);
  ref.invalidate(purchaseTaxSummaryProvider);
  ref.invalidate(customerOutstandingProvider);
  ref.invalidate(supplierOutstandingProvider);
  ref.invalidate(outstandingAgeingProvider);
  ref.invalidate(gstr1SummaryProvider);
  ref.invalidate(gstr3bSummaryProvider);
  ref.invalidate(cdnrReportProvider);
  ref.invalidate(gstr9SummaryProvider);
  ref.invalidate(tdsTcsSummaryProvider);
  ref.invalidate(stockStatementProvider);
  ref.invalidate(stockValuationProvider);
  ref.invalidate(expiringStockProvider);
  ref.invalidate(expiringStockByDaysProvider);
  ref.invalidate(nonMovingStockProvider);
  ref.invalidate(reorderLevelReportProvider);
  ref.invalidate(itemWiseGrossProfitProvider);
  ref.invalidate(cashBankBookProvider);
  ref.invalidate(cancelledInvoicesProvider);
  ref.invalidate(demandForecastProvider);
  ref.invalidate(cashFlowForecastProvider);
  ref.invalidate(dashboardInitProvider);
  ref.invalidate(dashboardWidgetsProvider);
  ref.invalidate(dashboardTrendProvider);
  ref.invalidate(accountingHealthCheckProvider);
}
