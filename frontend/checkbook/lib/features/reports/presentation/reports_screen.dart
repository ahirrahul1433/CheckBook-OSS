import 'dart:convert';

import 'package:file_picker/file_picker.dart';
import 'package:flutter/services.dart';
import 'package:flutter_riverpod/flutter_riverpod.dart';
import 'package:material_ui/material_ui.dart';
import 'package:printing/printing.dart';
import 'package:url_launcher/url_launcher.dart';

import '../../../app/theme/theme.dart';
import '../../../core/l10n/app_strings.dart';
import '../../../core/network/api_error.dart';
import '../../../core/widgets/smart_date_field.dart';
import '../../../core/shortcuts/app_shortcuts.dart';
import '../../../core/shortcuts/keyboard_list_navigator.dart';
import '../../../core/storage/ui_preferences_storage.dart';
import '../../../core/utils/document_drilldown.dart';
import '../../../core/utils/file_save.dart';
import '../../../core/utils/inr_format.dart';
import '../../../core/utils/table_sort_helper.dart';
import '../../../core/utils/tabular_export_helper.dart';
import '../../../core/utils/whatsapp_share.dart';
import '../../../core/widgets/compact_screen_header.dart';
import '../../../core/widgets/dual_axis_scroll_view.dart';
import '../../../core/widgets/virtualized_data_table.dart';
import '../../auth/presentation/auth_notifier.dart';
import '../../company/presentation/company_master_controller.dart';
import '../../dashboard/presentation/widgets/health_check_panel.dart';
import '../../inventory/presentation/inventory_providers.dart';
import '../../parties/domain/party_models.dart';
import '../../parties/presentation/party_providers.dart';
import '../../printing/services/ageing_pdf_service.dart';
import '../../printing/services/ledger_pdf_service.dart';
import '../../printing/services/route_sheet_pdf_service.dart';
import '../../sales/presentation/invoice_providers.dart';
import '../data/report_repository.dart';
import '../domain/report_models.dart';
import 'cancelled_bills_tab.dart';
import 'forecast_analytics_tab.dart';
import 'ai_ca_hub_tab.dart';
import 'cash_bank_books_tab.dart';
import 'compliance_providers.dart';
import 'inventory_reports_tab.dart';
import 'ledger_workspace_tabs.dart';
import 'product_ledger_tab.dart';
import 'report_providers.dart';

part 'parts/reports_sales_purchase_tab.dart';
part 'parts/reports_gst_tab.dart';
part 'parts/reports_accounting_tab.dart';
part 'parts/reports_widgets.dart';
part 'parts/reports_route_and_ageing.dart';

class ReportsScreen extends ConsumerStatefulWidget {
  const ReportsScreen({
    super.key,
    this.initialTab = 0,
    this.onNavigateRouteKey,
    this.onOpenAccountLedger,
    this.onOpenProductLedger,
  });

  final int initialTab;
  final ValueChanged<String>? onNavigateRouteKey;
  final OpenAccountLedgerCallback? onOpenAccountLedger;
  final OpenProductLedgerCallback? onOpenProductLedger;

  @override
  ConsumerState<ReportsScreen> createState() => _ReportsScreenState();
}

class _ReportsScreenState extends ConsumerState<ReportsScreen> {
  late int _selectedTab;
  late DateTime _fromDate;
  late DateTime _toDate;
  bool _showPayable = false;
  bool _showRouteDispatchSheet = false;
  bool _showBillAgeing = false;
  bool _exportingGst = false;
  int _gstSubView = 0; // 0 = Monthly & 2B, 1 = Annual GSTR-9, 2 = TDS / TCS
  int _salesSubView = 0; // 0 = Period Summary, 1 = Party-Wise, 2 = Product-Wise, 3 = Tax Summary
  int _purchaseSubView = 0;
  String _tdsSectionFilter = 'All';
  String _gstr2bStatusFilter = 'All';
  final _gstr2bSearchCtrl = TextEditingController();
  String _gstr2bSearch = '';
  String? _lastGstr2bJson;
  bool _exportingGstr2bExcel = false;
  bool _balanceSheetScheduleIII = false;
  late int _gstYear;
  late int _gstMonth;
  DateTime? _tbAsOf;

  // Phase B filters
  final _ledgerSearchCtrl = TextEditingController();
  final _ledgerCityCtrl = TextEditingController();
  final _ledgerCityFocusNode = FocusNode();
  String _ledgerSearch = '';
  String _ledgerCity = '';
  String _dayBookType = '';
  String? _outstandingRouteCity;
  VoidCallback? _printOutstandingCallback;
  int _summarySortCol = 0;
  bool _summarySortAsc = false;
  int _partySummarySortCol = 5;
  bool _partySummarySortAsc = false;
  int _productSummarySortCol = 2;
  bool _productSummarySortAsc = false;
  bool _outstandingPartyWise = true;
  int _outstandingPartySortCol = 2;
  bool _outstandingPartySortAsc = false;
  int _outstandingSortCol = 3;
  bool _outstandingSortAsc = false;
  int _ledgerListSortCol = 0;
  bool _ledgerListSortAsc = true;
  List<DayBookRowDto> _currentDayBookRows = const [];
  final KeyboardListNavigationController _tableNav =
      KeyboardListNavigationController();
  final ScrollController _outerScrollCtrl = ScrollController();

  @override
  void initState() {
    super.initState();
    _selectedTab = widget.initialTab.clamp(0, 14);
    final now = DateTime.now();
    _fromDate = _resolveFyStartDate(now);
    _toDate = DateTime(now.year, now.month, now.day);
    _gstYear = now.year;
    _gstMonth = now.month;
  }

  DateTime _resolveFyStartDate([DateTime? reference]) {
    final fy = ref.read(authNotifierProvider).activeContext?.financialYear;
    final raw = fy?['startDate']?.toString();
    if (raw != null && raw.isNotEmpty) {
      final parsed = DateTime.tryParse(raw);
      if (parsed != null) {
        return DateTime(parsed.year, parsed.month, parsed.day);
      }
    }
    final now = reference ?? DateTime.now();
    final fyStartYear = now.month >= 4 ? now.year : now.year - 1;
    return DateTime(fyStartYear, 4, 1);
  }

  @override
  void didUpdateWidget(covariant ReportsScreen oldWidget) {
    super.didUpdateWidget(oldWidget);
    if (oldWidget.initialTab != widget.initialTab) {
      _selectedTab = widget.initialTab.clamp(0, 14);
    }
  }

  @override
  void dispose() {
    _gstr2bSearchCtrl.dispose();
    _ledgerSearchCtrl.dispose();
    _ledgerCityCtrl.dispose();
    _ledgerCityFocusNode.dispose();
    _tableNav.dispose();
    _outerScrollCtrl.dispose();
    super.dispose();
  }

  DateRangeFilter get _range => (from: _fromDate, to: _toDate);
  GstPeriodFilter get _gstPeriod => (year: _gstYear, month: _gstMonth);
  LedgerListFilter get _ledgerFilter =>
      (from: _fromDate, to: _toDate, search: _ledgerSearch, city: _ledgerCity);
  DayBookFilter get _dayBookFilter =>
      (from: _fromDate, to: _toDate, voucherType: _dayBookType);

  void _refresh() {
    switch (_selectedTab) {
      case 0:
        ref.invalidate(salesSummaryProvider(_range));
        ref.invalidate(customerWiseSalesProvider(_range));
        ref.invalidate(productWiseSalesProvider(_range));
        ref.invalidate(salesTaxSummaryProvider(_range));
        break;
      case 1:
        ref.invalidate(purchaseSummaryProvider(_range));
        ref.invalidate(supplierWisePurchaseProvider(_range));
        ref.invalidate(productWisePurchaseProvider(_range));
        ref.invalidate(purchaseTaxSummaryProvider(_range));
        break;
      case 2:
        ref.invalidate(customerOutstandingProvider);
        ref.invalidate(supplierOutstandingProvider);
        break;
      case 3:
        ref.invalidate(gstr1SummaryProvider(_gstPeriod));
        ref.invalidate(gstr3bSummaryProvider(_gstPeriod));
        ref.invalidate(cdnrReportProvider(_gstPeriod));
        ref.invalidate(gstr9SummaryProvider);
        ref.invalidate(tdsTcsSummaryProvider);
        break;
      case 4:
        ref.invalidate(trialBalanceProvider(_tbAsOf));
        break;
      case 5:
        ref.invalidate(ledgerListProvider(_ledgerFilter));
        break;
      case 6:
      case 7:
        ref.invalidate(financialStatementsProvider(_range));
        break;
      case 8:
        ref.invalidate(dayBookProvider(_dayBookFilter));
        break;
      case 9:
        ref.invalidate(stockStatementProvider);
        ref.invalidate(productsListProvider);
        ref.invalidate(warehousesListProvider);
        break;
      case 10:
        ref.invalidate(cashFlowForecastProvider);
        ref.invalidate(demandForecastProvider);
        break;
      case 11:
        ref.invalidate(taxCalendarProvider);
        ref.invalidate(gstWizardProvider(_gstPeriod));
        ref.invalidate(noticeShieldProvider);
        ref.invalidate(fixedAssetsProvider);
        break;
      case 12:
        ref.invalidate(cashBankBookProvider);
        break;
      case 13:
        ref.invalidate(stockStatementProvider);
        ref.invalidate(stockValuationProvider);
        ref.invalidate(itemWiseGrossProfitProvider);
        ref.invalidate(reorderLevelReportProvider);
        ref.invalidate(nonMovingStockProvider);
        break;
      case 14:
        ref.invalidate(cancelledInvoicesProvider);
        invalidateAllInvoiceProviders(ref);
        break;
    }
  }

  String _resolveAccountName(int accountId) {
    final ledgerRows = ref
        .read(ledgerListProvider(_ledgerFilter))
        .asData
        ?.value;
    final fromLedger = ledgerRows
        ?.where((r) => r.accountId == accountId)
        .map((r) => r.accountName)
        .firstOrNull;
    if (fromLedger != null && fromLedger.isNotEmpty) return fromLedger;

    final tbRows = ref.read(trialBalanceProvider(_tbAsOf)).asData?.value;
    final fromTb = tbRows
        ?.where((r) => r.accountId == accountId)
        .map((r) => r.accountName)
        .firstOrNull;
    if (fromTb != null && fromTb.isNotEmpty) return fromTb;

    final parties = ref.read(partiesListProvider).asData?.value;
    final fromParty = parties
        ?.where((p) => p.accountId == accountId)
        .map((p) => p.partyName)
        .firstOrNull;
    if (fromParty != null && fromParty.isNotEmpty) return fromParty;

    return 'Account #$accountId';
  }

  void _openLedgerDrillDown(int accountId, {String? accountName}) {
    if (widget.onOpenAccountLedger != null) {
      final resolved = (accountName != null && accountName.trim().isNotEmpty)
          ? accountName.trim()
          : _resolveAccountName(accountId);
      widget.onOpenAccountLedger!(
        accountId: accountId,
        accountName: resolved,
        fromDate: _fromDate,
        toDate: _toDate,
      );
      return;
    }
    showDialog<void>(
      context: context,
      useSafeArea: false,
      builder: (ctx) => _LedgerDrillDownDialog(
        accountId: accountId,
        fromDate: _fromDate,
        toDate: _toDate,
      ),
    );
  }

  @override
  Widget build(BuildContext context) {
    ref.listen<AuthState>(authNotifierProvider, (prev, next) {
      final prevCompanyId = prev?.activeContext?.company.id;
      final nextCompanyId = next.activeContext?.company.id;
      final prevFyId = prev?.activeContext?.financialYear['id'];
      final nextFyId = next.activeContext?.financialYear['id'];
      if ((prevCompanyId != nextCompanyId || prevFyId != nextFyId) && mounted) {
        setState(() {
          if (prevFyId != nextFyId) {
            _fromDate = _resolveFyStartDate();
          }
          _lastGstr2bJson = null;
        });
      }
    });

    return Focus(
      onKeyEvent: (node, event) {
        if (event is! KeyDownEvent) return KeyEventResult.ignored;
        final key = event.logicalKey;
        final ctrl = isPrimaryModifierPressed();
        final alt = isAltPressed();
        final shift = isShiftPressed();
        final typing = isTextInputFocused();

        if (alt && !shift && !ctrl && key == LogicalKeyboardKey.keyU) {
          _refresh();
          return KeyEventResult.handled;
        }
        if (alt && !shift && !ctrl && key == LogicalKeyboardKey.keyG) {
          if (_selectedTab == 5) {
            _ledgerCityFocusNode.requestFocus();
          }
          return KeyEventResult.handled;
        }
        if (alt && shift && !ctrl && key == LogicalKeyboardKey.keyP) {
          _printOutstandingCallback?.call();
          return KeyEventResult.handled;
        }
        if (!typing && !ctrl && !alt) {
          if (_selectedTab == 8 && _currentDayBookRows.isNotEmpty) {
            final handled = _tableNav.handleKeyEvent(
              event,
              itemCount: _currentDayBookRows.length,
              onStateChanged: () {
                if (mounted) setState(() {});
              },
              onOpenOrSelect: (idx) {
                if (idx >= 0 && idx < _currentDayBookRows.length) {
                  final r = _currentDayBookRows[idx];
                  openDocumentDrillDown(
                    context,
                    ref,
                    journalId: r.journalId,
                    sourceInvoiceId: r.sourceInvoiceId,
                    isAutoGenerated: r.isAutoGenerated,
                    onAfterEdit: _refresh,
                  );
                }
              },
            );
            if (handled) return KeyEventResult.handled;
          }
          final digitKeys = [
            LogicalKeyboardKey.digit1,
            LogicalKeyboardKey.digit2,
            LogicalKeyboardKey.digit3,
            LogicalKeyboardKey.digit4,
            LogicalKeyboardKey.digit5,
            LogicalKeyboardKey.digit6,
            LogicalKeyboardKey.digit7,
            LogicalKeyboardKey.digit8,
            LogicalKeyboardKey.digit9,
          ];
          final digitIdx = digitKeys.indexOf(key);
          if (digitIdx != -1) {
            setState(() => _selectedTab = digitIdx);
            return KeyEventResult.handled;
          }
          if (key == LogicalKeyboardKey.arrowRight) {
            setState(() => _selectedTab = (_selectedTab + 1).clamp(0, 14));
            return KeyEventResult.handled;
          }
          if (key == LogicalKeyboardKey.arrowLeft) {
            setState(() => _selectedTab = (_selectedTab - 1).clamp(0, 14));
            return KeyEventResult.handled;
          }
          if (key == LogicalKeyboardKey.keyP && !shift) {
            _printOutstandingCallback?.call();
            return KeyEventResult.handled;
          }
        }
        return KeyEventResult.ignored;
      },
      child: Padding(
        padding: const EdgeInsets.fromLTRB(16, 8, 16, 16),
        child: Column(
          crossAxisAlignment: CrossAxisAlignment.stretch,
          children: [
            CompactScreenHeader(
              title: ref.watch(appStringsProvider).reportsTitle,
              subtitle:
                  'Account Ledger, Balance Sheet, Trading & P&L, Day Book, Sales, Purchase, Outstanding & GST.',
              isCompactDensity: ref.watch(uiPreferencesProvider).isCompactDensity,
              actions: [
                OutlinedButton.icon(
                  onPressed: () => showMonthEndHealthCheckDialog(
                    context,
                    onNavigateRouteKey: widget.onNavigateRouteKey,
                  ),
                  icon: const Icon(Icons.fact_check_outlined, size: 16),
                  label: const Text('Month-End Checklist'),
                ),
                ShortcutTooltip.fromId(
                  shortcutId: 'list.refresh',
                  fallbackLabel: 'Refresh',
                  child: OutlinedButton.icon(
                    onPressed: _refresh,
                    icon: const Icon(Icons.refresh, size: 16),
                    label: const Text('Refresh'),
                  ),
                ),
              ],
            ),
            const SizedBox(height: 6),
            ShortcutTooltip.fromId(
              shortcutId: 'reports.tabs',
              fallbackLabel: 'Switch Report Tabs',
              child: _buildReportTabsBar(context),
            ),
            const SizedBox(height: 8),
            Expanded(
              child: (_selectedTab == 0 || _selectedTab == 1)
                  ? _buildPeriodSummary(isPurchase: _selectedTab == 1)
                  : Scrollbar(
                      controller: _outerScrollCtrl,
                      thumbVisibility: true,
                      child: SingleChildScrollView(
                        controller: _outerScrollCtrl,
                        child: Column(
                          crossAxisAlignment: CrossAxisAlignment.stretch,
                          children: [
                            if (_selectedTab == 2) _buildOutstanding(),
                            if (_selectedTab == 3 &&
                                ref.watch(isGstCompanyProvider))
                              _buildGstSummary(),
                            if (_selectedTab == 4) _buildTrialBalance(),
                            if (_selectedTab == 5) _buildAccountLedgerList(),
                            if (_selectedTab == 6) _buildBalanceSheet(),
                            if (_selectedTab == 7) _buildTradingAndPnl(),
                            if (_selectedTab == 8) _buildDayBook(),
                            if (_selectedTab == 9)
                              ProductLedgerTab(
                                fromDate: _fromDate,
                                toDate: _toDate,
                                onFromChanged: (d) =>
                                    setState(() => _fromDate = d),
                                onToChanged: (d) => setState(() => _toDate = d),
                                isActiveTab: _selectedTab == 9,
                                onOpenProductLedger: widget.onOpenProductLedger,
                              ),
                            if (_selectedTab == 10)
                              const ForecastAnalyticsTab(),
                            if (_selectedTab == 11) const AiCaHubTab(),
                            if (_selectedTab == 12)
                              CashBankBooksTab(
                                fromDate: _fromDate,
                                toDate: _toDate,
                                onFromChanged: (d) =>
                                    setState(() => _fromDate = d),
                                onToChanged: (d) => setState(() => _toDate = d),
                              ),
                            if (_selectedTab == 13)
                              InventoryReportsTab(
                                fromDate: _fromDate,
                                toDate: _toDate,
                                onFromChanged: (d) =>
                                    setState(() => _fromDate = d),
                                onToChanged: (d) => setState(() => _toDate = d),
                                onOpenProductLedger: widget.onOpenProductLedger,
                              ),
                            if (_selectedTab == 14)
                              CancelledBillsTab(
                                isActiveTab: _selectedTab == 14,
                              ),
                          ],
                        ),
                      ),
                    ),
            ),
          ],
        ),
      ),
    );
  }

  static const _reportCategories =
      <
        ({
          String id,
          String label,
          IconData icon,
          List<({int index, String label})> tabs,
        })
      >[
        (
          id: 'sales_purchase',
          label: 'Sales & Purchase',
          icon: Icons.receipt_long_outlined,
          tabs: [
            (index: 0, label: 'Sales Summary'),
            (index: 1, label: 'Purchase Summary'),
            (index: 14, label: 'Cancelled Bills'),
          ],
        ),
        (
          id: 'account_books',
          label: 'Account Books',
          icon: Icons.menu_book_outlined,
          tabs: [
            (index: 5, label: 'Account Ledger'),
            (index: 8, label: 'Day Book'),
            (index: 12, label: 'Cash & Bank Books'),
            (index: 2, label: 'Outstanding'),
          ],
        ),
        (
          id: 'final_accounts',
          label: 'Final Accounts',
          icon: Icons.account_balance_outlined,
          tabs: [
            (index: 4, label: 'Trial Balance'),
            (index: 6, label: 'Balance Sheet'),
            (index: 7, label: 'Trading & P&L'),
          ],
        ),
        (
          id: 'inventory',
          label: 'Inventory',
          icon: Icons.inventory_2_outlined,
          tabs: [
            (index: 9, label: 'Product Ledgers'),
            (index: 13, label: 'Inventory Reports'),
          ],
        ),
        (
          id: 'gst_ai',
          label: 'GST & AI-CA',
          icon: Icons.auto_awesome_outlined,
          tabs: [
            (index: 3, label: 'GST Summary'),
            (index: 10, label: 'AI Forecast'),
            (index: 11, label: 'AI-CA Hub'),
          ],
        ),
      ];

  String _reportTabLabel(AppStrings s, String label) {
    if (!s.isGujarati) return label;
    return switch (label) {
      'Account Ledger' => s.accountLedger,
      'Outstanding' => s.outstanding,
      'Trial Balance' => s.trialBalance,
      'Balance Sheet' => s.balanceSheet,
      'Trading & P&L' => s.tradingAndPl,
      'GST Summary' => s.gstSummary,
      'Sales' => s.navLabel('Sales'),
      'Purchase' => s.navLabel('Purchase'),
      'Day Book' => s.daybook,
      'Sales Register' => s.salesRegister,
      'Purchase Register' => s.purchaseRegister,
      'Stock Summary' => s.stockSummary,
      _ => label,
    };
  }

  Widget _buildReportTabsBar(BuildContext context) {
    final cs = Theme.of(context).colorScheme;
    final s = ref.watch(appStringsProvider);
    final isGstCompany = ref.watch(isGstCompanyProvider);
    if (!isGstCompany && _selectedTab == 3) {
      WidgetsBinding.instance.addPostFrameCallback((_) {
        if (mounted && !ref.read(isGstCompanyProvider) && _selectedTab == 3) {
          setState(() => _selectedTab = 10);
        }
      });
    }
    final activeCategory = _reportCategories.firstWhere(
      (c) => c.tabs.any((t) => t.index == _selectedTab),
      orElse: () => _reportCategories.first,
    );

    return Column(
      crossAxisAlignment: CrossAxisAlignment.start,
      children: [
        Wrap(
          spacing: 8,
          runSpacing: 6,
          children: [
            for (final cat in _reportCategories.where(
              (cat) => cat.tabs.any((tab) => isGstCompany || tab.index != 3),
            ))
              ChoiceChip(
                key: ValueKey('report_cat_${cat.id}'),
                avatar: Icon(
                  cat.icon,
                  size: 16,
                  color: activeCategory.id == cat.id
                      ? cs.onPrimary
                      : cs.onSurfaceVariant,
                ),
                label: Text(
                  !isGstCompany && cat.id == 'gst_ai'
                      ? 'AI & Analytics'
                      : cat.label,
                ),
                padding: const EdgeInsets.symmetric(
                  horizontal: 10,
                  vertical: 4,
                ),
                selected: activeCategory.id == cat.id,
                showCheckmark: false,
                selectedColor: cs.primary,
                backgroundColor: cs.surfaceContainerHighest.withAlpha(110),
                labelStyle: TextStyle(
                  fontSize: 12.5,
                  fontWeight: FontWeight.w600,
                  color: activeCategory.id == cat.id
                      ? cs.onPrimary
                      : cs.onSurface,
                ),
                materialTapTargetSize: MaterialTapTargetSize.shrinkWrap,
                visualDensity: VisualDensity.compact,
                onSelected: (selected) {
                  if (activeCategory.id != cat.id) {
                    setState(() => _selectedTab = cat.tabs.first.index);
                  }
                },
              ),
          ],
        ),
        const SizedBox(height: 8),
        Container(
          width: double.infinity,
          padding: const EdgeInsets.symmetric(horizontal: 8, vertical: 6),
          decoration: BoxDecoration(
            color: cs.surfaceContainerLowest,
            borderRadius: BorderRadius.circular(8),
            border: Border.all(
              color: Theme.of(context).brightness == Brightness.dark
                  ? AppTheme.darkBorder
                  : AppTheme.borderColor,
            ),
          ),
          child: Wrap(
            spacing: 6,
            runSpacing: 4,
            children: [
              for (final tab in activeCategory.tabs.where(
                (tab) => isGstCompany || tab.index != 3,
              ))
                ChoiceChip(
                  key: ValueKey('report_tab_${tab.index}'),
                  label: Text(_reportTabLabel(s, tab.label)),
                  padding: const EdgeInsets.symmetric(
                    horizontal: 8,
                    vertical: 2,
                  ),
                  labelPadding: const EdgeInsets.symmetric(horizontal: 4),
                  selected: _selectedTab == tab.index,
                  showCheckmark: false,
                  selectedColor: cs.primaryContainer,
                  labelStyle: TextStyle(
                    fontSize: 12,
                    fontWeight: _selectedTab == tab.index
                        ? FontWeight.w600
                        : FontWeight.w500,
                    color: _selectedTab == tab.index
                        ? cs.onPrimaryContainer
                        : cs.onSurface,
                  ),
                  materialTapTargetSize: MaterialTapTargetSize.shrinkWrap,
                  visualDensity: VisualDensity.compact,
                  onSelected: (selected) {
                    if (selected || _selectedTab != tab.index) {
                      setState(() => _selectedTab = tab.index);
                    }
                  },
                ),
            ],
          ),
        ),
      ],
    );
  }

  Widget _buildDateFilterBar() {
    return Wrap(
      spacing: 12,
      runSpacing: 8,
      crossAxisAlignment: WrapCrossAlignment.center,
      children: [
        SizedBox(
          width: 155,
          child: SmartDateField(
            label: 'From Date',
            value: _fromDate,
            firstDate: DateTime(2020),
            lastDate: DateTime(2035),
            onChanged: (d) {
              if (d != null) setState(() => _fromDate = d);
            },
          ),
        ),
        SizedBox(
          width: 155,
          child: SmartDateField(
            label: 'To Date',
            value: _toDate,
            firstDate: DateTime(2020),
            lastDate: DateTime(2035),
            onChanged: (d) {
              if (d != null) setState(() => _toDate = d);
            },
          ),
        ),
      ],
    );
  }

  String get _activeCompanyName =>
      ref.read(authNotifierProvider).activeContext?.company.companyName ??
      'CheckBook ERP';

  String get _periodSubtitle =>
      'Period: ${SmartDateParser.formatDdMmYyyy(_fromDate)} to ${SmartDateParser.formatDdMmYyyy(_toDate)}';

  void _updateState(VoidCallback fn) => setState(fn);
}
