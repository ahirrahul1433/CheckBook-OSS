import 'package:flutter_riverpod/misc.dart';
import '../../ai/presentation/ai_providers.dart';
import '../../company/data/financial_year_repository.dart';
import '../../company/presentation/company_master_controller.dart';
import '../../dashboard/presentation/dashboard_controller.dart';
import '../../inventory/presentation/inventory_providers.dart';
import '../../orders/presentation/order_providers.dart';
import '../../parties/presentation/party_providers.dart';
import '../../reports/presentation/compliance_providers.dart';
import '../../reports/presentation/report_providers.dart';
import '../../sales/presentation/invoice_providers.dart';
import '../../settings/data/backup_repository.dart';
import '../../settings/data/cloud_backup_repository.dart';
import '../../settings/data/settings_repository.dart';
import '../../vouchers/presentation/voucher_providers.dart';

typedef ProviderInvalidator = void Function(ProviderOrFamily provider);

/// Invalidates every Riverpod provider whose cached data depends on the active
/// Financial Year (dashboard KPIs, transactions, ledgers, reports, compliance,
/// AI insights, and audit logs).
void invalidateFyDependentProvidersWith(ProviderInvalidator invalidate) {
  invalidate(financialYearsProvider);

  // Dashboard
  invalidate(dashboardInitProvider);
  invalidate(dashboardWidgetsProvider);
  invalidate(dashboardTrendProvider);
  invalidate(accountingHealthCheckProvider);

  // Sales, POS, Recurring & Orders
  invalidate(invoicesListProvider);
  invalidate(invoicePaginationProvider);
  invalidate(invoicesByTypeProvider);
  invalidate(typedInvoicePaginationProvider);
  invalidate(cancelledInvoicesProvider);
  invalidate(posActiveShiftProvider);
  invalidate(recurringInvoicesProvider);
  invalidate(tradeOrdersProvider);

  // Vouchers, Banking & Party Balances
  invalidate(vouchersListProvider);
  invalidate(accountsListProvider);
  invalidate(partyBalanceProvider);
  invalidate(pendingChequesProvider);
  invalidate(bankStatementReconProvider);

  // AI
  invalidate(aiInsightsProvider);
  invalidate(aiDraftsProvider);
  invalidate(aiPendingCountProvider);
  invalidate(aiAnomaliesProvider);
  invalidate(ownerApprovalsProvider);

  // Reports & Statutory Compliance
  invalidate(salesSummaryProvider);
  invalidate(purchaseSummaryProvider);
  invalidate(customerOutstandingProvider);
  invalidate(supplierOutstandingProvider);
  invalidate(gstr1SummaryProvider);
  invalidate(gstr3bSummaryProvider);
  invalidate(trialBalanceProvider);
  invalidate(ledgerListProvider);
  invalidate(accountLedgerProvider);
  invalidate(financialStatementsProvider);
  invalidate(scheduleIIIBalanceSheetProvider);
  invalidate(dayBookProvider);
  invalidate(cdnrReportProvider);
  invalidate(outstandingAgeingProvider);
  invalidate(gstr2bReconciliationProvider);
  invalidate(gstr9SummaryProvider);
  invalidate(tdsTcsSummaryProvider);
  invalidate(demandForecastProvider);
  invalidate(cashFlowForecastProvider);
  invalidate(cashBankBookProvider);
  invalidate(customerWiseSalesProvider);
  invalidate(productWiseSalesProvider);
  invalidate(salesTaxSummaryProvider);
  invalidate(supplierWisePurchaseProvider);
  invalidate(productWisePurchaseProvider);
  invalidate(purchaseTaxSummaryProvider);
  invalidate(stockStatementProvider);
  invalidate(stockValuationProvider);
  invalidate(expiringStockProvider);
  invalidate(expiringStockByDaysProvider);
  invalidate(nonMovingStockProvider);
  invalidate(reorderLevelReportProvider);
  invalidate(itemWiseGrossProfitProvider);
  invalidate(taxCalendarProvider);
  invalidate(gstWizardProvider);
  invalidate(noticeShieldProvider);
  invalidate(fixedAssetsProvider);
  invalidate(incomeTaxOptimizerProvider);

  // Audit
  invalidate(auditLogsProvider);
  invalidate(auditEditLogsProvider);
}

/// Invalidates every company-scoped and financial-year-scoped Riverpod provider.
void invalidateCompanyScopedProvidersWith(ProviderInvalidator invalidate) {
  invalidateFyDependentProvidersWith(invalidate);

  // Company Master
  invalidate(companyMasterControllerProvider);

  // Parties & Account Groups
  invalidate(partiesListProvider);
  invalidate(accountGroupsListProvider);
  invalidate(accountGroupsIncludingInactiveProvider);

  // Inventory & Warehouses
  invalidate(productsListProvider);
  invalidate(warehousesListProvider);
  invalidate(productCategoriesProvider);
  invalidate(productGroupsProvider);

  // AI Settings
  invalidate(aiSettingsProvider);

  // Settings, Numbering, Print Templates & Backups
  invalidate(numberingSeriesProvider);
  invalidate(numberingHistoryProvider);
  invalidate(printTemplateProvider);
  invalidate(backupsListProvider);
  invalidate(cloudBackupStatusProvider);
  invalidate(cloudBackupHistoryProvider);
}
