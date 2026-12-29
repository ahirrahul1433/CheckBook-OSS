import 'package:material_ui/material_ui.dart';
import 'package:flutter/services.dart';
import 'package:flutter_riverpod/flutter_riverpod.dart';
import 'package:phosphoricons_flutter/phosphoricons_flutter.dart';
import '../../../app/theme/theme.dart';
import '../../../core/l10n/app_strings.dart';
import '../../../core/services/app_update_service.dart';
import '../../../core/widgets/app_update_dialog.dart';
import '../../../core/shortcuts/app_shortcuts.dart';
import '../../../core/shortcuts/keyboard_shortcuts_dialog.dart';
import '../../../core/storage/ui_preferences_storage.dart';
import '../../../core/widgets/confirm_discard_dialog.dart';
import '../../ai/presentation/ai_copilot_dialog.dart';
import '../../ai/presentation/ai_inbox_screen.dart';
import '../../ai/presentation/ai_providers.dart';
import '../../auth/domain/auth_models.dart';
import '../../auth/presentation/auth_notifier.dart';
import '../../company/data/financial_year_repository.dart';
import '../../company/presentation/company_master_screen.dart';
import '../../company/presentation/financial_year_manager.dart';
import '../../company/presentation/widgets/company_switching_view.dart';
import '../../inventory/presentation/inventory_screen.dart';
import '../../parties/presentation/party_master_screen.dart';
import '../../purchases/presentation/purchases_screen.dart';
import '../../reports/presentation/ledger_workspace_tabs.dart';
import '../../reports/presentation/reports_screen.dart';
import '../../sales/domain/invoice_models.dart';
import '../../sales/presentation/sales_screen.dart';
import '../../settings/data/backup_repository.dart';
import '../../settings/presentation/settings_screen.dart';
import '../../vouchers/domain/voucher_models.dart';
import '../../vouchers/presentation/vouchers_screen.dart';
import 'dashboard_screen.dart';
import 'widgets/workspace_tab_bar.dart';
import 'workspace_tabs_controller.dart';

/// ─── Sidebar navigation item descriptor ────────────────────────────────────
class _NavItem {
  const _NavItem(this.icon, this.label, this.shortcutId);
  final IconData icon;
  final String label;
  final String shortcutId;
}

const List<_NavItem> _navItems = [
  _NavItem(PhosphorIconsRegular.squaresFour, 'Dashboard', 'nav.dashboard'),
  _NavItem(PhosphorIconsRegular.tray, 'AI Inbox', 'nav.ai_inbox'),
  _NavItem(PhosphorIconsRegular.receipt, 'Sales', 'nav.sales'),
  _NavItem(PhosphorIconsRegular.shoppingCart, 'Purchase', 'nav.purchases'),
  _NavItem(PhosphorIconsRegular.notebook, 'General Entry', 'nav.general_entry'),
  _NavItem(PhosphorIconsRegular.users, 'Account', 'nav.account'),
  _NavItem(PhosphorIconsRegular.package, 'Product', 'nav.product'),
  _NavItem(PhosphorIconsRegular.chartBar, 'Reports', 'nav.reports'),
  _NavItem(PhosphorIconsRegular.buildings, 'Company', 'nav.company'),
  _NavItem(PhosphorIconsRegular.gear, 'Settings', 'nav.settings'),
];

/// ─── Main App Shell ─────────────────────────────────────────────────────────
/// Layout: persistent sidebar (desktop) + topbar + scrollable content body.
class DashboardShell extends ConsumerStatefulWidget {
  const DashboardShell({super.key});

  @override
  ConsumerState<DashboardShell> createState() => _DashboardShellState();
}

class _DashboardShellState extends ConsumerState<DashboardShell> {
  static const double _minSidebarWidth = 180.0;
  static const double _defaultSidebarWidth = 228.0;
  static const double _maxSidebarWidth = 300.0;
  static const double _collapsedSidebarWidth = 64.0;

  bool _sidebarCollapsed = false;
  double _sidebarWidth = _defaultSidebarWidth;
  bool _copilotOpen = false;
  bool _shortcutsOpen = false;
  bool _updateBannerDismissed = false;

  final Map<String, ValueChanged<bool>> _dirtyCallbacks = {};
  final Map<String, VoidCallback> _closeVoidCallbacks = {};
  final Map<String, ValueChanged<bool>> _closeBoolCallbacks = {};

  ValueChanged<bool> _dirtyCallbackFor(String tabId) {
    return _dirtyCallbacks.putIfAbsent(
      tabId,
      () => (dirty) => ref.read(workspaceTabsProvider.notifier).setDirty(tabId, dirty),
    );
  }

  VoidCallback _closeVoidCallbackFor(String tabId) {
    return _closeVoidCallbacks.putIfAbsent(
      tabId,
      () => () => ref.read(workspaceTabsProvider.notifier).close(tabId),
    );
  }

  ValueChanged<bool> _closeBoolCallbackFor(String tabId) {
    return _closeBoolCallbacks.putIfAbsent(
      tabId,
      () => (saved) => ref.read(workspaceTabsProvider.notifier).close(tabId),
    );
  }

  void _onSelectWorkspaceTab(WorkspaceTab tab) {
    ref.read(workspaceTabsProvider.notifier).activate(tab.id);
  }

  void _onDashboardNavigate(String label, {int inventoryTab = 0, int subTab = 0}) {
    _navigateToModule(
      label,
      inventoryTab: inventoryTab == 0 ? null : inventoryTab,
      subTab: subTab == 0 ? null : subTab,
    );
  }

  void _onOpenSalesForm({
    bool isReturn = false,
    InvoiceDto? existingInvoice,
    List<InvoiceDto>? allInvoices,
    int initialIndex = 0,
  }) {
    _openInvoiceTab(
      isPurchase: false,
      isReturn: isReturn,
      existingInvoice: existingInvoice,
      allInvoices: allInvoices,
      initialIndex: initialIndex,
    );
  }

  void _onOpenPurchaseForm({
    bool isReturn = false,
    InvoiceDto? existingInvoice,
    List<InvoiceDto>? allInvoices,
    int initialIndex = 0,
  }) {
    _openInvoiceTab(
      isPurchase: true,
      isReturn: isReturn,
      existingInvoice: existingInvoice,
      allInvoices: allInvoices,
      initialIndex: initialIndex,
    );
  }

  void _onOpenVoucherForm({
    required String voucherType,
    VoucherResponseDto? existingVoucher,
  }) {
    _openVoucherTab(
      voucherType: voucherType,
      existingVoucher: existingVoucher,
    );
  }

  void _onOpenAccountLedger({
    required int accountId,
    required String accountName,
    required DateTime fromDate,
    required DateTime toDate,
  }) {
    ref.read(workspaceTabsProvider.notifier).openAccountLedgerTab(
          accountId: accountId,
          accountName: accountName,
          fromDate: fromDate,
          toDate: toDate,
        );
  }

  void _onOpenProductLedger({
    required int productId,
    required String productName,
    required DateTime fromDate,
    required DateTime toDate,
    int? warehouseId,
  }) {
    ref.read(workspaceTabsProvider.notifier).openProductLedgerTab(
          productId: productId,
          productName: productName,
          fromDate: fromDate,
          toDate: toDate,
          warehouseId: warehouseId,
        );
  }

  @override
  void initState() {
    super.initState();
    HardwareKeyboard.instance.addHandler(_onHardwareKeyEvent);
  }

  @override
  void dispose() {
    HardwareKeyboard.instance.removeHandler(_onHardwareKeyEvent);
    _dirtyCallbacks.clear();
    _closeVoidCallbacks.clear();
    _closeBoolCallbacks.clear();
    super.dispose();
  }

  ({
    String id,
    WorkspaceTabKind kind,
    String title,
    IconData icon,
    bool closable,
  }) _descriptorForModule(String label) {
    final navItem = _navItems.where((e) => e.label == label).firstOrNull;
    final icon = navItem?.icon ?? PhosphorIconsRegular.squaresFour;
    switch (label) {
      case 'Dashboard':
        return (
          id: 'mod:dashboard',
          kind: WorkspaceTabKind.dashboard,
          title: 'Dashboard',
          icon: icon,
          closable: false,
        );
      case 'AI Inbox':
        return (
          id: 'mod:ai_inbox',
          kind: WorkspaceTabKind.aiInbox,
          title: 'AI Inbox',
          icon: icon,
          closable: true,
        );
      case 'Sales':
        return (
          id: 'mod:sales',
          kind: WorkspaceTabKind.sales,
          title: 'Sales',
          icon: icon,
          closable: true,
        );
      case 'Purchase':
        return (
          id: 'mod:purchase',
          kind: WorkspaceTabKind.purchases,
          title: 'Purchase',
          icon: icon,
          closable: true,
        );
      case 'General Entry':
        return (
          id: 'mod:vouchers',
          kind: WorkspaceTabKind.vouchers,
          title: 'General Entry',
          icon: icon,
          closable: true,
        );
      case 'Account':
        return (
          id: 'mod:parties',
          kind: WorkspaceTabKind.parties,
          title: 'Account',
          icon: icon,
          closable: true,
        );
      case 'Product':
        return (
          id: 'mod:inventory',
          kind: WorkspaceTabKind.inventory,
          title: 'Product',
          icon: icon,
          closable: true,
        );
      case 'Reports':
        return (
          id: 'mod:reports',
          kind: WorkspaceTabKind.reports,
          title: 'Reports',
          icon: icon,
          closable: true,
        );
      case 'Company':
        return (
          id: 'mod:company',
          kind: WorkspaceTabKind.company,
          title: 'Company',
          icon: icon,
          closable: true,
        );
      case 'Settings':
        return (
          id: 'mod:settings',
          kind: WorkspaceTabKind.settings,
          title: 'Settings',
          icon: icon,
          closable: true,
        );
      default:
        return (
          id: 'mod:dashboard',
          kind: WorkspaceTabKind.dashboard,
          title: 'Dashboard',
          icon: PhosphorIconsRegular.squaresFour,
          closable: false,
        );
    }
  }

  void _navigateToModule(String label, {int? inventoryTab, int? subTab}) {
    String mappedLabel = label;
    int? mappedSubTab = subTab;
    final int? mappedInvTab = inventoryTab;
    switch (label) {
      case 'Purchases':
        mappedLabel = 'Purchase';
      case 'Receipts':
        mappedLabel = 'General Entry';
        mappedSubTab ??= 1;
      case 'Payments':
        mappedLabel = 'General Entry';
        mappedSubTab ??= 0;
      case 'Customers':
        mappedLabel = 'Account';
        mappedSubTab ??= 0;
      case 'Suppliers':
        mappedLabel = 'Account';
        mappedSubTab ??= 0;
      case 'Inventory':
        mappedLabel = 'Product';
      case 'Account Books':
        mappedLabel = 'Reports';
        mappedSubTab ??= 5;
      case 'AI Settings':
        mappedLabel = 'Settings';
        mappedSubTab ??= 1;
    }
    final desc = _descriptorForModule(mappedLabel);
    ref.read(workspaceTabsProvider.notifier).openOrActivateSingleton(
          id: desc.id,
          kind: desc.kind,
          title: desc.title,
          icon: desc.icon,
          closable: desc.closable,
          subTab: mappedSubTab,
          inventoryTab: mappedInvTab,
        );
  }

  void _openInvoiceTab({
    required bool isPurchase,
    bool isReturn = false,
    InvoiceDto? existingInvoice,
    List<InvoiceDto>? allInvoices,
    int initialIndex = 0,
  }) {
    final title = existingInvoice != null
        ? 'Edit ${existingInvoice.invoiceNo}'
        : (isReturn
            ? (isPurchase ? 'New Purchase Return' : 'New Sales Return')
            : (isPurchase ? 'New Purchase' : 'New Sale'));
    ref.read(workspaceTabsProvider.notifier).openNewInstance(
          singletonEditId: existingInvoice != null
              ? 'form:invoice:edit:${existingInvoice.id}'
              : null,
          kind: WorkspaceTabKind.invoiceForm,
          title: title,
          icon: isPurchase
              ? PhosphorIconsRegular.shoppingCart
              : PhosphorIconsRegular.receipt,
          isPurchase: isPurchase,
          isReturn: isReturn,
          existingInvoice: existingInvoice,
          allInvoices: allInvoices,
          initialIndex: initialIndex,
        );
  }

  void _openVoucherTab({
    required String voucherType,
    VoucherResponseDto? existingVoucher,
  }) {
    final title = existingVoucher != null
        ? 'Edit ${existingVoucher.voucherNo}'
        : 'New $voucherType';
    ref.read(workspaceTabsProvider.notifier).openNewInstance(
          singletonEditId: existingVoucher != null
              ? 'form:voucher:edit:${existingVoucher.id}'
              : null,
          kind: WorkspaceTabKind.voucherForm,
          title: title,
          icon: PhosphorIconsRegular.notebook,
          voucherType: voucherType,
          existingVoucher: existingVoucher,
        );
  }

  Future<void> _handleCloseWorkspaceTab(WorkspaceTab tab) async {
    if (tab.isDirty) {
      final discard = await confirmDiscardChanges(context);
      if (!discard || !mounted) return;
    }
    _dirtyCallbacks.remove(tab.id);
    _closeVoidCallbacks.remove(tab.id);
    _closeBoolCallbacks.remove(tab.id);
    ref.read(workspaceTabsProvider.notifier).close(tab.id);
  }

  Future<void> _openCopilot() async {
    if (_copilotOpen || !mounted) return;
    _copilotOpen = true;
    try {
      await showAiCopilotDialog(context, onNavigate: _navigateByRouteKey);
    } finally {
      _copilotOpen = false;
    }
  }

  Future<void> _openKeyboardShortcuts() async {
    if (_shortcutsOpen || !mounted) return;
    _shortcutsOpen = true;
    try {
      await showKeyboardShortcutsDialog(context);
    } finally {
      _shortcutsOpen = false;
    }
  }

  Future<void> _performLogout() async {
    final shouldBackup = ref.read(backupBeforeLogoutProvider);
    final role = (ref.read(authNotifierProvider).user?.role ?? '').toLowerCase();
    if (shouldBackup && role == 'superadmin') {
      try {
        await ref.read(backupRepositoryProvider).createBackup();
      } catch (e) {
        if (mounted) {
          ScaffoldMessenger.of(context).showSnackBar(
            SnackBar(
              backgroundColor: AppTheme.statusWarning,
              content: Text('Pre-logout backup skipped: $e'),
            ),
          );
        }
      }
    }
    if (mounted) {
      await ref.read(authNotifierProvider.notifier).logout();
    }
  }

  bool _onHardwareKeyEvent(KeyEvent event) {
    if (!mounted || event is! KeyDownEvent) return false;
    final authState = ref.read(authNotifierProvider);
    if (authState.isSwitchingCompany || authState.isSwitchingFinancialYear) {
      return false;
    }

    final ctrlOrMeta = isPrimaryModifierPressed();
    final alt = isAltPressed();
    final shift = isShiftPressed();
    final key = event.logicalKey;

    // Ctrl+K / Cmd+K -> Ask AI
    if (ctrlOrMeta && !alt && key == LogicalKeyboardKey.keyK) {
      _openCopilot();
      return true;
    }

    // Do not intercept shell navigation or modal shortcuts while a dialog/sub-route is on top.
    final route = ModalRoute.of(context);
    if (route != null && !route.isCurrent) {
      return false;
    }

    // Ctrl+/ / Cmd+/ -> Keyboard Shortcuts
    if (ctrlOrMeta && !alt && key == LogicalKeyboardKey.slash) {
      _openKeyboardShortcuts();
      return true;
    }

    // Alt+L -> Logout
    if (alt && !ctrlOrMeta && !shift && key == LogicalKeyboardKey.keyL) {
      _performLogout();
      return true;
    }

    // Sidebar Navigation: Alt+<key> and Alt+Shift+<1..3>
    if (alt && !ctrlOrMeta) {
      if (shift) {
        if (key == LogicalKeyboardKey.digit1 ||
            key == LogicalKeyboardKey.numpad1) {
          _navigateToModule('Reports');
          return true;
        }
        if (key == LogicalKeyboardKey.digit2 ||
            key == LogicalKeyboardKey.numpad2) {
          _navigateToModule('Company');
          return true;
        }
        if (key == LogicalKeyboardKey.digit3 ||
            key == LogicalKeyboardKey.numpad3) {
          _navigateToModule('Settings');
          return true;
        }
      } else {
        final altMap = <LogicalKeyboardKey, String>{
          LogicalKeyboardKey.keyH: 'Dashboard',
          LogicalKeyboardKey.keyA: 'AI Inbox',
          LogicalKeyboardKey.keyS: 'Sales',
          LogicalKeyboardKey.keyP: 'Purchase',
          LogicalKeyboardKey.keyJ: 'General Entry',
          LogicalKeyboardKey.keyC: 'Account',
          LogicalKeyboardKey.keyI: 'Product',
        };
        final target = altMap[key];
        final activeTab = ref.read(workspaceTabsProvider).activeTab;
        if (key == LogicalKeyboardKey.keyC &&
            (activeTab.kind == WorkspaceTabKind.invoiceForm ||
                activeTab.kind == WorkspaceTabKind.voucherForm ||
                isTextInputFocused())) {
          return false;
        }
        if (target != null) {
          _navigateToModule(target);
          return true;
        }
      }
    }

    // Single-key shortcuts (non-typing only, no Ctrl/Alt)
    if (!isTextInputFocused() && !ctrlOrMeta && !alt) {
      if (event.character == '?' ||
          (key == LogicalKeyboardKey.slash && shift)) {
        _openKeyboardShortcuts();
        return true;
      }

      final activeTab = ref.read(workspaceTabsProvider).activeTab;
      if (activeTab.id == 'mod:dashboard') {
        if (!shift) {
          if (key == LogicalKeyboardKey.f2) {
            _navigateToModule('Sales');
            return true;
          }
          if (key == LogicalKeyboardKey.f3) {
            _navigateToModule('Purchases');
            return true;
          }
          if (key == LogicalKeyboardKey.f4) {
            _navigateToModule('Receipts', subTab: 1);
            return true;
          }
          if (key == LogicalKeyboardKey.f5) {
            _navigateToModule('Payments');
            return true;
          }
          if (key == LogicalKeyboardKey.f6) {
            _navigateToModule('Customers');
            return true;
          }
          if (key == LogicalKeyboardKey.f7) {
            _navigateToModule('Suppliers');
            return true;
          }
          if (key == LogicalKeyboardKey.f8) {
            _navigateToModule('Inventory', inventoryTab: 0);
            return true;
          }
        }
        if (key == LogicalKeyboardKey.keyC && !shift) {
          ref.read(authNotifierProvider.notifier).switchCompany();
          return true;
        }
        if (key == LogicalKeyboardKey.keyY && !shift) {
          showManageFinancialYearsDialog(context);
          return true;
        }
      } else if (key == LogicalKeyboardKey.escape &&
          activeTab.kind != WorkspaceTabKind.invoiceForm &&
          activeTab.kind != WorkspaceTabKind.voucherForm) {
        _navigateToModule('Dashboard');
        return true;
      }
    }

    return false;
  }

  void _navigateByRouteKey(String routeKey) {
    switch (routeKey) {
      case 'reports:sales':
        _navigateToModule('Reports', subTab: 0);
      case 'reports:purchase':
        _navigateToModule('Reports', subTab: 1);
      case 'reports:outstanding':
        _navigateToModule('Reports', subTab: 2);
      case 'reports:gst':
        _navigateToModule('Reports', subTab: 3);
      case 'reports:ledger':
        _navigateToModule('Reports', subTab: 5);
      case 'reports:daybook':
        _navigateToModule('Reports', subTab: 8);
      case 'reports:product_ledger':
        _navigateToModule('Reports', subTab: 9);
      case 'reports:forecast':
        _navigateToModule('Reports', subTab: 10);
      case 'reports:ai_ca':
        _navigateToModule('Reports', subTab: 11);
      case 'reports:cash_bank':
        _navigateToModule('Reports', subTab: 12);
      case 'reports:inventory':
        _navigateToModule('Reports', subTab: 13);
      case 'vouchers:cheques':
        _navigateToModule('General Entry', subTab: 5);
      case 'vouchers':
        _navigateToModule('General Entry');
      case 'purchases':
        _navigateToModule('Purchase');
      case 'sales':
        _navigateToModule('Sales');
      case 'account':
        _navigateToModule('Account');
      case 'inventory':
        _navigateToModule('Product');
      case 'inventory:expiring':
        _navigateToModule('Product', inventoryTab: 3);
      case 'ai_inbox':
        _navigateToModule('AI Inbox');
      default:
        _navigateToModule('Dashboard');
    }
  }

  @override
  Widget build(BuildContext context) {
    ref.listen<WorkspaceTabsState>(workspaceTabsProvider, (prev, next) {
      if (next.tabLimitEventId != (prev?.tabLimitEventId ?? 0) &&
          next.tabLimitNotice != null &&
          mounted) {
        ScaffoldMessenger.of(context)
          ..hideCurrentSnackBar()
          ..showSnackBar(
            SnackBar(content: Text(next.tabLimitNotice!)),
          );
      }
    });

    ref.listen<AuthState>(authNotifierProvider, (prev, next) {
      if (next.companySelectionError != null &&
          next.companySelectionError != prev?.companySelectionError &&
          next.status == AuthStatus.authenticated &&
          mounted) {
        ScaffoldMessenger.of(context)
          ..hideCurrentSnackBar()
          ..showSnackBar(
            SnackBar(
              backgroundColor: AppTheme.statusError,
              content: Text(next.companySelectionError!),
            ),
          );
        ref.read(authNotifierProvider.notifier).clearCompanySelectionError();
      }
    });

    final authState = ref.watch(authNotifierProvider);
    if (authState.isSwitchingCompany || authState.isSwitchingFinancialYear) {
      final targetLabel = authState.isSwitchingCompany
          ? (authState.switchingCompanyName ?? 'workspace')
          : (authState.switchingFinancialYearName ?? 'Financial Year');
      return Scaffold(
        backgroundColor: Theme.of(context).scaffoldBackgroundColor,
        body: CompanySwitchingView(
          targetName: targetLabel,
          isFinancialYear: !authState.isSwitchingCompany,
        ),
      );
    }

    final tabState = ref.watch(workspaceTabsProvider);
    final userName = authState.user?.userName ?? 'User';
    final companyName = authState.activeContext?.company.companyName ?? '';
    final activeCompanyId = authState.activeContext?.company.id ?? 0;
    final activeFyId =
        (authState.activeContext?.financialYear['id'] as num?)?.toInt() ?? 0;
    final tenantKey = ValueKey('tenant_${activeCompanyId}_fy_$activeFyId');
    final pendingCount = ref.watch(aiPendingCountProvider).maybeWhen(
          data: (c) => c,
          orElse: () => 0,
        );
    final screenWidth = MediaQuery.of(context).size.width;
    final isMobile = screenWidth < 768;

    return Scaffold(
      backgroundColor: Theme.of(context).scaffoldBackgroundColor,
      appBar: _buildTopBar(context, ref, authState, userName, companyName, isMobile),
      drawer: isMobile
          ? _buildSidebar(context, pendingCount, tabState, isDrawer: true)
          : null,
      body: KeyedSubtree(
        key: tenantKey,
        child: isMobile
            ? _buildWorkspaceBody(tabState)
            : Row(
                crossAxisAlignment: CrossAxisAlignment.start,
                children: [
                  _buildSidebar(context, pendingCount, tabState),
                  Expanded(child: _buildWorkspaceBody(tabState)),
                ],
              ),
      ),
    );
  }

  Widget _buildWorkspaceBody(WorkspaceTabsState tabState) {
    final activeId = tabState.activeTab.id;
    return Column(
      children: [
        ExcludeFocus(
          child: WorkspaceTabBar(
            tabs: tabState.tabs,
            activeTabId: activeId,
            labelBuilder: ref.watch(appStringsProvider).navLabel,
            onSelectTab: _onSelectWorkspaceTab,
            onCloseTab: _handleCloseWorkspaceTab,
          ),
        ),
        Expanded(
          child: IndexedStack(
            index: tabState.activeIndex,
            children: [
              for (final tab in tabState.tabs)
                KeyedSubtree(
                  key: ValueKey(tab.id),
                  child: RepaintBoundary(
                    child: TickerMode(
                      enabled: tab.id == activeId,
                      child: ExcludeFocus(
                        excluding: tab.id != activeId,
                        child: FocusScope(
                          canRequestFocus: tab.id == activeId,
                          child: _buildTabContent(tab, activeId),
                        ),
                      ),
                    ),
                  ),
                ),
            ],
          ),
        ),
      ],
    );
  }

  Widget _buildTabContent(WorkspaceTab tab, String activeTabId) {
    final isActive = tab.id == activeTabId;
    switch (tab.kind) {
      case WorkspaceTabKind.dashboard:
        return DashboardScreen(
          onNavigate: _onDashboardNavigate,
          onNavigateRouteKey: _navigateByRouteKey,
        );
      case WorkspaceTabKind.aiInbox:
        return const AiInboxScreen();
      case WorkspaceTabKind.sales:
        return SalesScreen(
          isActiveTab: isActive,
          onOpenForm: _onOpenSalesForm,
        );
      case WorkspaceTabKind.purchases:
        return PurchasesScreen(
          isActiveTab: isActive,
          onOpenForm: _onOpenPurchaseForm,
        );
      case WorkspaceTabKind.vouchers:
        final sub = tab.subTab ?? 0;
        final mode = switch (sub) {
          1 => VoucherScreenMode.receipts,
          2 => VoucherScreenMode.creditNotes,
          3 => VoucherScreenMode.debitNotes,
          4 => VoucherScreenMode.journalContra,
          5 => VoucherScreenMode.reconciliation,
          _ => VoucherScreenMode.payments,
        };
        return VouchersScreen(
          key: ValueKey('general-entry-$sub'),
          initialMode: mode,
          isActiveTab: isActive,
          onOpenForm: _onOpenVoucherForm,
          onQuickRegisterDirtyChanged: _dirtyCallbackFor(tab.id),
        );
      case WorkspaceTabKind.parties:
        final sub = tab.subTab ?? 0;
        return PartyMasterScreen(
          key: ValueKey('account-$sub'),
          initialTab: sub,
        );
      case WorkspaceTabKind.inventory:
        final invTab = tab.inventoryTab ?? 0;
        return InventoryScreen(
          key: ValueKey('inventory-$invTab'),
          initialTab: invTab,
        );
      case WorkspaceTabKind.reports:
        final sub = tab.subTab ?? 0;
        return ReportsScreen(
          key: ValueKey('reports-$sub'),
          initialTab: sub,
          onNavigateRouteKey: _navigateByRouteKey,
          onOpenAccountLedger: _onOpenAccountLedger,
          onOpenProductLedger: _onOpenProductLedger,
        );
      case WorkspaceTabKind.company:
        return const CompanyMasterScreen();
      case WorkspaceTabKind.settings:
        final sub = tab.subTab ?? 0;
        return SettingsScreen(
          key: ValueKey('settings-$sub'),
          initialTab: sub,
        );
      case WorkspaceTabKind.invoiceForm:
        return InvoiceFormWorkspace(
          isPurchase: tab.isPurchase,
          isReturn: tab.isReturn,
          existingInvoice: tab.existingInvoice,
          allInvoices: tab.allInvoices,
          initialIndex: tab.initialIndex,
          wrapInDialog: false,
          isActiveTab: isActive,
          onDirtyChanged: _dirtyCallbackFor(tab.id),
          onClose: _closeBoolCallbackFor(tab.id),
        );
      case WorkspaceTabKind.voucherForm:
        return VoucherFormWorkspace(
          voucherType: tab.voucherType ?? 'Receipt',
          existingVoucher: tab.existingVoucher,
          wrapInDialog: false,
          isActiveTab: isActive,
          onDirtyChanged: _dirtyCallbackFor(tab.id),
          onClose: _closeBoolCallbackFor(tab.id),
        );
      case WorkspaceTabKind.accountLedger:
        final now = DateTime.now();
        return AccountLedgerWorkspace(
          accountId: tab.ledgerAccountId ?? 0,
          initialAccountName: tab.ledgerAccountName,
          initialFromDate:
              tab.ledgerFromDate ?? DateTime(now.year, now.month, 1),
          initialToDate: tab.ledgerToDate ?? now,
          isActiveTab: isActive,
          onClose: _closeVoidCallbackFor(tab.id),
        );
      case WorkspaceTabKind.productLedger:
        final now = DateTime.now();
        return ProductLedgerWorkspace(
          productId: tab.ledgerProductId ?? 0,
          initialProductName: tab.ledgerProductName,
          initialFromDate:
              tab.ledgerFromDate ?? DateTime(now.year, now.month, 1),
          initialToDate: tab.ledgerToDate ?? now,
          initialWarehouseId: tab.ledgerWarehouseId,
          isActiveTab: isActive,
          onClose: _closeVoidCallbackFor(tab.id),
        );
    }
  }

  void _showUpdateDialog(BuildContext context, AppUpdateInfo info) {
    showAppUpdateDialog(context, ref, info);
  }

  PreferredSizeWidget _buildTopBar(
    BuildContext context,
    WidgetRef ref,
    AuthState authState,
    String userName,
    String companyName,
    bool isMobile,
  ) {
    final theme = Theme.of(context);
    final secondaryTextColor = theme.colorScheme.onSurfaceVariant;
    final updateInfo = ref.watch(appUpdateProvider).asData?.value;
    final showUpdateChip =
        updateInfo != null && updateInfo.hasUpdate && !_updateBannerDismissed;
    final authorizedCompanies =
        authState.authorizedCompanies ?? const <AuthorizedCompany>[];
    final activeCompanyId = authState.activeContext?.company.id;
    final appBar = AppBar(
      backgroundColor: theme.colorScheme.surface,
      foregroundColor: theme.colorScheme.onSurface,
      elevation: 0,
      surfaceTintColor: Colors.transparent,
      automaticallyImplyLeading: isMobile,
      title: LayoutBuilder(
        builder: (ctx, constraints) {
          final isCompact = MediaQuery.of(ctx).size.width < 960;
          return Row(
            children: [
              if (isCompact)
                Image.asset(
                  'assets/branding/sidebar-collapsed-icon-2x.png',
                  key: const Key('topbar_brand_logo'),
                  width: 28,
                  height: 28,
                  fit: BoxFit.contain,
                  filterQuality: FilterQuality.medium,
                  errorBuilder: (_, _, _) => Container(
                    width: 28,
                    height: 28,
                    decoration: BoxDecoration(
                      color: AppTheme.primaryBlue,
                      borderRadius: BorderRadius.circular(6),
                    ),
                    alignment: Alignment.center,
                    child: const Text(
                      'CB',
                      style: TextStyle(
                        color: Colors.white,
                        fontWeight: FontWeight.w800,
                        fontSize: 12,
                      ),
                    ),
                  ),
                )
              else
                Image.asset(
                  theme.brightness == Brightness.dark
                      ? 'assets/branding/sidebar-logo-dark-2x.png'
                      : 'assets/branding/sidebar-logo-light-2x.png',
                  key: const Key('topbar_brand_logo'),
                  height: 28,
                  fit: BoxFit.contain,
                  filterQuality: FilterQuality.medium,
                  errorBuilder: (_, _, _) => Text(
                    'CHECKBOOK ERP',
                    overflow: TextOverflow.ellipsis,
                    maxLines: 1,
                    style: TextStyle(
                      color: theme.brightness == Brightness.dark
                          ? Colors.white
                          : AppTheme.primaryNavy,
                      fontWeight: FontWeight.w700,
                      fontSize: 16,
                      letterSpacing: 0.5,
                    ),
                  ),
                ),
              if (companyName.isNotEmpty && isCompact) ...[
                const SizedBox(width: 4),
                ShortcutTooltip.fromId(
                  shortcutId: 'global.switch_company',
                  fallbackLabel: 'Switch Company',
                  child: IconButton(
                    icon: const Icon(Icons.swap_horiz, size: 20),
                    onPressed: () =>
                        ref.read(authNotifierProvider.notifier).switchCompany(),
                  ),
                ),
              ],
              if (companyName.isNotEmpty && !isCompact) ...[
                const SizedBox(width: 12),
                Flexible(
                  child: ShortcutTooltip.fromId(
                    shortcutId: 'global.switch_company',
                    fallbackLabel: 'Switch Company',
                    child: InkWell(
                      borderRadius: BorderRadius.circular(4),
                      onTap: () => ref
                          .read(authNotifierProvider.notifier)
                          .switchCompany(),
                      child: Container(
                        padding: const EdgeInsets.symmetric(
                            horizontal: 8, vertical: 3),
                        decoration: BoxDecoration(
                          color: theme.scaffoldBackgroundColor,
                          border: Border.all(color: theme.dividerColor),
                          borderRadius: BorderRadius.circular(4),
                        ),
                        child: Row(
                          mainAxisSize: MainAxisSize.min,
                          children: [
                            Flexible(
                              child: Text(
                                companyName,
                                overflow: TextOverflow.ellipsis,
                                maxLines: 1,
                                style: TextStyle(
                                  fontSize: 12,
                                  color: secondaryTextColor,
                                  fontWeight: FontWeight.w600,
                                ),
                              ),
                            ),
                            const SizedBox(width: 4),
                            Icon(
                              Icons.swap_horiz,
                              size: 14,
                              color: secondaryTextColor,
                            ),
                          ],
                        ),
                      ),
                    ),
                  ),
                ),
                const SizedBox(width: 8),
                if (authorizedCompanies.length > 1) ...[
                  PopupMenuButton<int>(
                    key: const Key('topbar_company_dropdown'),
                    tooltip: 'Quick Switch Company',
                    onSelected: (value) {
                      if (value == -1) {
                        ref.read(authNotifierProvider.notifier).switchCompany();
                        return;
                      }
                      if (value == activeCompanyId) return;
                      final target = authorizedCompanies
                          .where((c) => c.id == value)
                          .firstOrNull;
                      if (target != null) {
                        ref
                            .read(authNotifierProvider.notifier)
                            .switchToCompany(target);
                      }
                    },
                    itemBuilder: (ctx) => [
                      for (final c in authorizedCompanies)
                        PopupMenuItem<int>(
                          value: c.id,
                          child: Row(
                            children: [
                              Icon(
                                c.id == activeCompanyId
                                    ? Icons.check_circle
                                    : Icons.business_outlined,
                                size: 16,
                                color: c.id == activeCompanyId
                                    ? AppTheme.statusSuccess
                                    : secondaryTextColor,
                              ),
                              const SizedBox(width: 8),
                              Expanded(
                                child: Text(
                                  c.companyName,
                                  overflow: TextOverflow.ellipsis,
                                  style: TextStyle(
                                    fontSize: 13,
                                    fontWeight: c.id == activeCompanyId
                                        ? FontWeight.w700
                                        : FontWeight.w500,
                                  ),
                                ),
                              ),
                            ],
                          ),
                        ),
                      const PopupMenuDivider(),
                      const PopupMenuItem<int>(
                        value: -1,
                        child: Row(
                          children: [
                            Icon(Icons.apps_outlined,
                                size: 16, color: AppTheme.primaryBlue),
                            SizedBox(width: 8),
                            Expanded(
                              child: Text(
                                'All Companies...',
                                overflow: TextOverflow.ellipsis,
                                style: TextStyle(
                                  fontSize: 13,
                                  fontWeight: FontWeight.w600,
                                  color: AppTheme.primaryBlue,
                                ),
                              ),
                            ),
                          ],
                        ),
                      ),
                    ],
                    child: Container(
                      padding: const EdgeInsets.symmetric(
                          horizontal: 4, vertical: 3),
                      decoration: BoxDecoration(
                        color: theme.scaffoldBackgroundColor,
                        border: Border.all(color: theme.dividerColor),
                        borderRadius: BorderRadius.circular(4),
                      ),
                      child: Icon(
                        Icons.arrow_drop_down,
                        size: 16,
                        color: secondaryTextColor,
                      ),
                    ),
                  ),
                  const SizedBox(width: 8),
                ],
                const _FyTopBarChip(),
              ],
            ],
          );
        },
      ),
      actions: [
        if (showUpdateChip)
          Padding(
            padding: const EdgeInsets.symmetric(vertical: 10, horizontal: 4),
            child: Container(
              key: const Key('topbar_update_chip'),
              decoration: BoxDecoration(
                color: AppTheme.primaryBlue.withAlpha(24),
                border: Border.all(color: AppTheme.primaryBlue.withAlpha(110)),
                borderRadius: BorderRadius.circular(16),
              ),
              child: Row(
                mainAxisSize: MainAxisSize.min,
                children: [
                  InkWell(
                    borderRadius: BorderRadius.circular(16),
                    onTap: () => _showUpdateDialog(context, updateInfo),
                    child: Padding(
                      padding: const EdgeInsets.symmetric(
                          horizontal: 10, vertical: 4),
                      child: Row(
                        mainAxisSize: MainAxisSize.min,
                        children: [
                          const Icon(
                            Icons.system_update_alt_outlined,
                            size: 14,
                            color: AppTheme.primaryBlue,
                          ),
                          const SizedBox(width: 5),
                          Text(
                            'Update v${updateInfo.latestVersion}',
                            style: const TextStyle(
                              fontSize: 12,
                              fontWeight: FontWeight.w600,
                              color: AppTheme.primaryBlue,
                            ),
                          ),
                        ],
                      ),
                    ),
                  ),
                  InkWell(
                    key: const Key('topbar_update_chip_dismiss'),
                    borderRadius: BorderRadius.circular(12),
                    onTap: () => setState(() => _updateBannerDismissed = true),
                    child: const Padding(
                      padding: EdgeInsets.fromLTRB(2, 4, 8, 4),
                      child: Icon(
                        Icons.close,
                        size: 13,
                        color: AppTheme.primaryBlue,
                      ),
                    ),
                  ),
                ],
              ),
            ),
          ),
        // Keyboard Shortcuts Help trigger
        Tooltip(
          message: 'Keyboard Shortcuts (?)',
          child: IconButton(
            icon: Icon(PhosphorIconsRegular.keyboard,
                size: 20, color: secondaryTextColor),
            onPressed: () => showKeyboardShortcutsDialog(context),
          ),
        ),
        // Compact Density quick toggle
        Builder(
          builder: (context) {
            final uiPrefs = ref.watch(uiPreferencesProvider);
            final isCompact = uiPrefs.isCompactDensity;
            final isDark = uiPrefs.isDarkMode;
            return Row(
              mainAxisSize: MainAxisSize.min,
              children: [
                Tooltip(
                  message: isCompact
                      ? 'PC Compact Density: On (click for Standard)'
                      : 'PC Compact Density: Off (click for Compact)',
                  child: IconButton(
                    key: const Key('topbar_compact_density_toggle'),
                    visualDensity: VisualDensity.compact,
                    icon: Icon(
                      PhosphorIconsRegular.rows,
                      size: 19,
                      color: isCompact
                          ? AppTheme.primaryBlue
                          : secondaryTextColor,
                    ),
                    onPressed: () => ref
                        .read(uiPreferencesProvider.notifier)
                        .toggleCompactDensity(),
                  ),
                ),
                Tooltip(
                  message: isDark
                      ? 'Switch to Light Mode'
                      : 'Switch to True Dark Mode',
                  child: IconButton(
                    key: const Key('topbar_theme_mode_toggle'),
                    visualDensity: VisualDensity.compact,
                    icon: Icon(
                      isDark
                          ? PhosphorIconsRegular.sun
                          : PhosphorIconsRegular.moon,
                      size: 19,
                      color: isDark
                          ? AppTheme.kpiReceivable
                          : secondaryTextColor,
                    ),
                    onPressed: () => ref
                        .read(uiPreferencesProvider.notifier)
                        .toggleDarkMode(),
                  ),
                ),
                Tooltip(
                  message: 'Switch Language (English / ગુજરાતી)',
                  child: InkWell(
                    key: const Key('topbar_language_toggle'),
                    borderRadius: BorderRadius.circular(6),
                    onTap: () => ref
                        .read(uiPreferencesProvider.notifier)
                        .toggleLanguage(),
                    child: Container(
                      padding: const EdgeInsets.symmetric(
                          horizontal: 7, vertical: 3),
                      decoration: BoxDecoration(
                        borderRadius: BorderRadius.circular(6),
                        border: Border.all(
                          color: uiPrefs.language == AppLanguage.gu
                              ? AppTheme.primaryBlue
                              : theme.dividerColor,
                        ),
                        color: uiPrefs.language == AppLanguage.gu
                            ? AppTheme.primaryBlue.withAlpha(24)
                            : Colors.transparent,
                      ),
                      child: Text(
                        uiPrefs.language == AppLanguage.gu ? 'ગુ' : 'EN',
                        style: TextStyle(
                          fontSize: 11.5,
                          fontWeight: FontWeight.w700,
                          color: uiPrefs.language == AppLanguage.gu
                              ? AppTheme.primaryBlue
                              : secondaryTextColor,
                        ),
                      ),
                    ),
                  ),
                ),
              ],
            );
          },
        ),
        // Ctrl + K AI Command Bar trigger (compact icon/chip on < 960px)
        if (MediaQuery.of(context).size.width < 960)
          ShortcutTooltip.fromId(
            shortcutId: 'global.ask_ai',
            fallbackLabel: 'Ask AI',
            child: IconButton(
              icon: const Icon(PhosphorIconsRegular.sparkle,
                  size: 20, color: AppTheme.primaryBlue),
              onPressed: _openCopilot,
            ),
          )
        else
          Padding(
            padding: const EdgeInsets.symmetric(vertical: 8, horizontal: 6),
            child: ShortcutTooltip.fromId(
              shortcutId: 'global.ask_ai',
              fallbackLabel: 'Ask AI',
              child: OutlinedButton.icon(
                style: OutlinedButton.styleFrom(
                  foregroundColor: theme.colorScheme.onSurface,
                  backgroundColor: theme.scaffoldBackgroundColor,
                  side: BorderSide(color: theme.dividerColor),
                  shape: RoundedRectangleBorder(
                    borderRadius: BorderRadius.circular(AppTheme.radiusButton),
                  ),
                  padding: const EdgeInsets.symmetric(horizontal: 12),
                ),
                onPressed: _openCopilot,
                icon: const Icon(PhosphorIconsRegular.sparkle,
                    size: 16, color: AppTheme.primaryBlue),
                label: const Text(
                  'Ask AI',
                  style: TextStyle(fontSize: 13, fontWeight: FontWeight.w600),
                ),
              ),
            ),
          ),
        // User avatar chip
        Padding(
          padding: const EdgeInsets.symmetric(horizontal: 8),
          child: Row(
            children: [
              if (MediaQuery.of(context).size.width >= 960) ...[
                Text(
                  userName,
                  style: TextStyle(
                      fontSize: 14,
                      color: secondaryTextColor,
                      fontWeight: FontWeight.w500),
                ),
                const SizedBox(width: 8),
              ],
              CircleAvatar(
                radius: 16,
                backgroundColor: AppTheme.primaryBlue,
                child: Text(
                  userName.isNotEmpty ? userName[0].toUpperCase() : 'U',
                  style: const TextStyle(
                      color: Colors.white,
                      fontWeight: FontWeight.bold,
                      fontSize: 14),
                ),
              ),
              const SizedBox(width: 4),
            ],
          ),
        ),
        // Logout
        ShortcutTooltip.fromId(
          shortcutId: 'global.logout',
          fallbackLabel: 'Logout',
          child: IconButton(
            icon: const Icon(PhosphorIconsRegular.signOut, size: 20),
            onPressed: _performLogout,
          ),
        ),
        const SizedBox(width: 8),
      ],
    );
    return PreferredSize(
      preferredSize: appBar.preferredSize,
      child: ExcludeFocus(child: appBar),
    );
  }

  Widget _buildSidebar(
    BuildContext context,
    int pendingCount,
    WorkspaceTabsState tabState, {
    bool isDrawer = false,
  }) {
    final isCollapsed = !isDrawer && _sidebarCollapsed;
    final width = isDrawer
        ? _defaultSidebarWidth
        : (isCollapsed ? _collapsedSidebarWidth : _sidebarWidth);
    final activeId = tabState.activeTab.id;

    final sidebarContainer = Container(
      key: const Key('desktop_sidebar_container'),
      width: width,
      color: AppTheme.primaryNavy,
      child: Column(
        crossAxisAlignment:
            isCollapsed ? CrossAxisAlignment.center : CrossAxisAlignment.start,
        children: [
          if (!isDrawer)
            Padding(
              padding: EdgeInsets.fromLTRB(
                isCollapsed ? 8 : 14,
                8,
                isCollapsed ? 8 : 6,
                2,
              ),
              child: isCollapsed
                  ? Center(
                      child: Tooltip(
                        message: 'Expand sidebar',
                        child: IconButton(
                          key: const Key('sidebar_collapse_toggle'),
                          visualDensity: VisualDensity.compact,
                          icon: const Icon(
                            Icons.keyboard_double_arrow_right,
                            color: Color(0xFF94A3B8),
                            size: 18,
                          ),
                          onPressed: () {
                            setState(
                                () => _sidebarCollapsed = !_sidebarCollapsed);
                          },
                        ),
                      ),
                    )
                  : Row(
                      children: [
                        const Expanded(
                          child: Text(
                            'MENU',
                            overflow: TextOverflow.ellipsis,
                            style: TextStyle(
                              color: Color(0xFF94A3B8),
                              fontSize: 11,
                              fontWeight: FontWeight.w700,
                              letterSpacing: 1.2,
                            ),
                          ),
                        ),
                        Tooltip(
                          message: 'Collapse sidebar',
                          child: IconButton(
                            key: const Key('sidebar_collapse_toggle'),
                            visualDensity: VisualDensity.compact,
                            icon: const Icon(
                              Icons.keyboard_double_arrow_left,
                              color: Color(0xFF94A3B8),
                              size: 18,
                            ),
                            onPressed: () {
                              setState(() =>
                                  _sidebarCollapsed = !_sidebarCollapsed);
                            },
                          ),
                        ),
                      ],
                    ),
            )
          else
            Padding(
              padding: const EdgeInsets.fromLTRB(16, 14, 16, 6),
              child: Image.asset(
                'assets/branding/sidebar-logo-dark-2x.png',
                height: 26,
                fit: BoxFit.contain,
                alignment: Alignment.centerLeft,
                filterQuality: FilterQuality.medium,
                errorBuilder: (_, _, _) => const SizedBox.shrink(),
              ),
            ),
          Expanded(
            child: ListView.builder(
              padding: const EdgeInsets.symmetric(vertical: 6),
              itemCount: _navItems.length,
              itemBuilder: (ctx, i) {
                final item = _navItems[i];
                final desc = _descriptorForModule(item.label);
                final isSelected = activeId == desc.id;
                final badge = item.label == 'AI Inbox' && pendingCount > 0
                    ? pendingCount
                    : null;
                final s = ref.watch(appStringsProvider);
                return _NavTile(
                  icon: item.icon,
                  label: s.navLabel(item.label),
                  shortcutId: item.shortcutId,
                  isSelected: isSelected,
                  collapsed: isCollapsed,
                  badgeCount: badge,
                  onTap: () {
                    _navigateToModule(item.label);
                    if (isDrawer) {
                      Navigator.of(context).pop();
                    }
                  },
                );
              },
            ),
          ),
        ],
      ),
    );

    if (isDrawer || isCollapsed) {
      return ExcludeFocus(child: sidebarContainer);
    }

    return ExcludeFocus(
      child: Row(
        mainAxisSize: MainAxisSize.min,
        crossAxisAlignment: CrossAxisAlignment.stretch,
        children: [
          sidebarContainer,
          MouseRegion(
            cursor: SystemMouseCursors.resizeColumn,
            child: GestureDetector(
              key: const Key('sidebar_resize_handle'),
              behavior: HitTestBehavior.translucent,
              onHorizontalDragUpdate: (details) {
                setState(() {
                  _sidebarWidth = (_sidebarWidth + details.delta.dx)
                      .clamp(_minSidebarWidth, _maxSidebarWidth);
                });
              },
              child: Container(
                width: 5,
                color: AppTheme.primaryNavy,
                child: Center(
                  child: Container(
                    width: 1,
                    color: Colors.white24,
                  ),
                ),
              ),
            ),
          ),
        ],
      ),
    );
  }
}

/// ─── Sidebar navigation tile ────────────────────────────────────────────────
class _NavTile extends StatelessWidget {
  const _NavTile({
    required this.icon,
    required this.label,
    required this.shortcutId,
    required this.isSelected,
    required this.onTap,
    this.collapsed = false,
    this.badgeCount,
  });

  final IconData icon;
  final String label;
  final String shortcutId;
  final bool isSelected;
  final VoidCallback onTap;
  final bool collapsed;
  final int? badgeCount;

  @override
  Widget build(BuildContext context) {
    final child = Material(
      color: Colors.transparent,
      child: InkWell(
        onTap: onTap,
        hoverColor: AppTheme.sidebarHover,
        splashColor: AppTheme.primaryBlue.withAlpha(50),
        child: Container(
          decoration: isSelected
              ? BoxDecoration(
                  color: AppTheme.primaryBlue,
                  borderRadius: BorderRadius.circular(6),
                )
              : null,
          margin: const EdgeInsets.symmetric(horizontal: 8, vertical: 2),
          padding: EdgeInsets.symmetric(
            horizontal: collapsed ? 8 : 12,
            vertical: 10,
          ),
          child: collapsed
              ? Stack(
                  clipBehavior: Clip.none,
                  alignment: Alignment.center,
                  children: [
                    Center(
                      child: Icon(
                        icon,
                        size: 18,
                        color: isSelected
                            ? Colors.white
                            : const Color(0xFFCBD5E1),
                      ),
                    ),
                    if (badgeCount != null)
                      Positioned(
                        top: -4,
                        right: 4,
                        child: Container(
                          width: 8,
                          height: 8,
                          decoration: const BoxDecoration(
                            color: AppTheme.statusWarning,
                            shape: BoxShape.circle,
                          ),
                        ),
                      ),
                  ],
                )
              : Row(
                  children: [
                    Icon(
                      icon,
                      size: 18,
                      color:
                          isSelected ? Colors.white : const Color(0xFFCBD5E1),
                    ),
                    const SizedBox(width: 12),
                    Expanded(
                      child: Text(
                        label,
                        maxLines: 1,
                        overflow: TextOverflow.ellipsis,
                        style: TextStyle(
                          fontSize: 14,
                          fontWeight:
                              isSelected ? FontWeight.w600 : FontWeight.normal,
                          color: isSelected
                              ? Colors.white
                              : const Color(0xFFCBD5E1),
                        ),
                      ),
                    ),
                    if (badgeCount != null)
                      Container(
                        padding: const EdgeInsets.symmetric(
                            horizontal: 7, vertical: 2),
                        decoration: BoxDecoration(
                          color: AppTheme.statusWarning,
                          borderRadius: BorderRadius.circular(10),
                        ),
                        child: Text(
                          badgeCount.toString(),
                          style: const TextStyle(
                            fontSize: 11,
                            fontWeight: FontWeight.w700,
                            color: Colors.white,
                          ),
                        ),
                      ),
                  ],
                ),
        ),
      ),
    );

    if (collapsed) {
      return Tooltip(
        message: label,
        child: child,
      );
    }

    return ShortcutTooltip.fromId(
      shortcutId: shortcutId,
      fallbackLabel: label,
      child: child,
    );
  }
}

class _FyTopBarChip extends ConsumerWidget {
  const _FyTopBarChip();

  @override
  Widget build(BuildContext context, WidgetRef ref) {
    final yearsAsync = ref.watch(financialYearsProvider);
    final authState = ref.watch(authNotifierProvider);
    final years = yearsAsync.asData?.value ?? const [];
    final active = years.where((f) => f.isCurrent).firstOrNull ??
        (years.isNotEmpty ? years.first : null);
    final contextFyName =
        authState.activeContext?.financialYear['yearName']?.toString();
    final label = active != null
        ? 'FY ${active.yearName}'
        : (contextFyName != null && contextFyName.isNotEmpty
            ? 'FY $contextFyName'
            : 'FY');

    return PopupMenuButton<int>(
      tooltip: 'Switch Financial Year',
      onSelected: (value) async {
        if (value == -1) {
          await showManageFinancialYearsDialog(context);
          return;
        }
        final targetFy = years.where((f) => f.id == value).firstOrNull;
        await ref.read(authNotifierProvider.notifier).switchFinancialYear(
              value,
              yearName: targetFy?.yearName,
            );
      },
      itemBuilder: (ctx) => [
        for (final fy in years)
          PopupMenuItem<int>(
            value: fy.id,
            child: Row(
              children: [
                Icon(
                  fy.isCurrent ? Icons.check_circle : Icons.circle_outlined,
                  size: 16,
                  color: fy.isCurrent
                      ? AppTheme.statusSuccess
                      : AppTheme.textMuted,
                ),
                const SizedBox(width: 8),
                Expanded(
                  child: Column(
                    crossAxisAlignment: CrossAxisAlignment.start,
                    mainAxisSize: MainAxisSize.min,
                    children: [
                      Text(
                        fy.yearName,
                        overflow: TextOverflow.ellipsis,
                        style: const TextStyle(
                            fontSize: 13, fontWeight: FontWeight.w600),
                      ),
                      Text(
                        '${formatFyDate(fy.startDate)} – ${formatFyDate(fy.endDate)}',
                        overflow: TextOverflow.ellipsis,
                        style: TextStyle(
                            fontSize: 11,
                            color: Theme.of(ctx).colorScheme.onSurfaceVariant),
                      ),
                    ],
                  ),
                ),
              ],
            ),
          ),
        if (years.isNotEmpty) const PopupMenuDivider(),
        const PopupMenuItem<int>(
          value: -1,
          child: Row(
            children: [
              Icon(Icons.settings_outlined,
                  size: 16, color: AppTheme.primaryBlue),
              SizedBox(width: 8),
              Expanded(
                child: Text('Manage Financial Years...',
                    overflow: TextOverflow.ellipsis,
                    style: TextStyle(
                        fontSize: 13,
                        fontWeight: FontWeight.w600,
                        color: AppTheme.primaryBlue)),
              ),
            ],
          ),
        ),
      ],
      child: Container(
        padding: const EdgeInsets.symmetric(horizontal: 8, vertical: 3),
        decoration: BoxDecoration(
          color: AppTheme.primaryBlue.withAlpha(15),
          border: Border.all(color: AppTheme.primaryBlue.withAlpha(60)),
          borderRadius: BorderRadius.circular(4),
        ),
        child: Row(
          mainAxisSize: MainAxisSize.min,
          children: [
            Text(
              label,
              style: const TextStyle(
                fontSize: 12,
                color: AppTheme.primaryBlue,
                fontWeight: FontWeight.w600,
              ),
            ),
            const SizedBox(width: 2),
            const Icon(
              Icons.arrow_drop_down,
              size: 16,
              color: AppTheme.primaryBlue,
            ),
          ],
        ),
      ),
    );
  }
}
