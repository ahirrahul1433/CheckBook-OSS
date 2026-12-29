import 'package:flutter_riverpod/flutter_riverpod.dart';
import 'package:material_ui/material_ui.dart';
import 'package:phosphoricons_flutter/phosphoricons_flutter.dart';
import '../../sales/domain/invoice_models.dart';
import '../../vouchers/domain/voucher_models.dart';

enum WorkspaceTabKind {
  dashboard,
  aiInbox,
  sales,
  purchases,
  vouchers,
  parties,
  inventory,
  reports,
  company,
  settings,
  invoiceForm,
  voucherForm,
  accountLedger,
  productLedger,
}

class WorkspaceTab {
  const WorkspaceTab({
    required this.id,
    required this.kind,
    required this.title,
    required this.icon,
    this.closable = true,
    this.isDirty = false,
    this.subTab,
    this.inventoryTab,
    this.isPurchase = false,
    this.isReturn = false,
    this.existingInvoice,
    this.allInvoices,
    this.initialIndex = 0,
    this.voucherType,
    this.existingVoucher,
    this.ledgerAccountId,
    this.ledgerAccountName,
    this.ledgerProductId,
    this.ledgerProductName,
    this.ledgerFromDate,
    this.ledgerToDate,
    this.ledgerWarehouseId,
  });

  final String id;
  final WorkspaceTabKind kind;
  final String title;
  final IconData icon;
  final bool closable;
  final bool isDirty;
  final int? subTab;
  final int? inventoryTab;
  final bool isPurchase;
  final bool isReturn;
  final InvoiceDto? existingInvoice;
  final List<InvoiceDto>? allInvoices;
  final int initialIndex;
  final String? voucherType;
  final VoucherResponseDto? existingVoucher;
  final int? ledgerAccountId;
  final String? ledgerAccountName;
  final int? ledgerProductId;
  final String? ledgerProductName;
  final DateTime? ledgerFromDate;
  final DateTime? ledgerToDate;
  final int? ledgerWarehouseId;

  WorkspaceTab copyWith({
    String? title,
    IconData? icon,
    bool? closable,
    bool? isDirty,
    int? subTab,
    int? inventoryTab,
    DateTime? ledgerFromDate,
    DateTime? ledgerToDate,
    int? ledgerWarehouseId,
    bool clearLedgerWarehouseId = false,
  }) {
    return WorkspaceTab(
      id: id,
      kind: kind,
      title: title ?? this.title,
      icon: icon ?? this.icon,
      closable: closable ?? this.closable,
      isDirty: isDirty ?? this.isDirty,
      subTab: subTab ?? this.subTab,
      inventoryTab: inventoryTab ?? this.inventoryTab,
      isPurchase: isPurchase,
      isReturn: isReturn,
      existingInvoice: existingInvoice,
      allInvoices: allInvoices,
      initialIndex: initialIndex,
      voucherType: voucherType,
      existingVoucher: existingVoucher,
      ledgerAccountId: ledgerAccountId,
      ledgerAccountName: ledgerAccountName,
      ledgerProductId: ledgerProductId,
      ledgerProductName: ledgerProductName,
      ledgerFromDate: ledgerFromDate ?? this.ledgerFromDate,
      ledgerToDate: ledgerToDate ?? this.ledgerToDate,
      ledgerWarehouseId: clearLedgerWarehouseId
          ? null
          : (ledgerWarehouseId ?? this.ledgerWarehouseId),
    );
  }
}

class WorkspaceTabsState {
  const WorkspaceTabsState({
    required this.tabs,
    required this.activeTabId,
    this.nextSeq = 1,
    this.focusOrder = const {'mod:dashboard': 1},
    this.focusTick = 1,
    this.tabLimitNotice,
    this.tabLimitEventId = 0,
  });

  final List<WorkspaceTab> tabs;
  final String activeTabId;
  final int nextSeq;
  final Map<String, int> focusOrder;
  final int focusTick;
  final String? tabLimitNotice;
  final int tabLimitEventId;

  WorkspaceTab get activeTab {
    for (final t in tabs) {
      if (t.id == activeTabId) return t;
    }
    return tabs.first;
  }

  int get activeIndex {
    final idx = tabs.indexWhere((t) => t.id == activeTabId);
    return idx >= 0 ? idx : 0;
  }

  WorkspaceTabsState copyWith({
    List<WorkspaceTab>? tabs,
    String? activeTabId,
    int? nextSeq,
    Map<String, int>? focusOrder,
    int? focusTick,
    String? tabLimitNotice,
    int? tabLimitEventId,
    bool clearTabLimitNotice = false,
  }) {
    return WorkspaceTabsState(
      tabs: tabs ?? this.tabs,
      activeTabId: activeTabId ?? this.activeTabId,
      nextSeq: nextSeq ?? this.nextSeq,
      focusOrder: focusOrder ?? this.focusOrder,
      focusTick: focusTick ?? this.focusTick,
      tabLimitNotice:
          clearTabLimitNotice ? null : (tabLimitNotice ?? this.tabLimitNotice),
      tabLimitEventId: tabLimitEventId ?? this.tabLimitEventId,
    );
  }
}

WorkspaceTab _createDefaultDashboardTab() {
  return const WorkspaceTab(
    id: 'mod:dashboard',
    kind: WorkspaceTabKind.dashboard,
    title: 'Dashboard',
    icon: PhosphorIconsRegular.squaresFour,
    closable: false,
  );
}

class WorkspaceTabsController extends Notifier<WorkspaceTabsState> {
  static const int maxOpenTabs = 12;

  @override
  WorkspaceTabsState build() {
    return WorkspaceTabsState(
      tabs: [_createDefaultDashboardTab()],
      activeTabId: 'mod:dashboard',
      focusOrder: const {'mod:dashboard': 1},
      focusTick: 1,
    );
  }

  List<WorkspaceTab>? _prepareTabsForNewEntry() {
    if (state.tabs.length < maxOpenTabs) {
      return List<WorkspaceTab>.from(state.tabs);
    }

    // Evict the least-recently-focused non-active, closable, CLEAN tab.
    // Dirty tabs and non-closable tabs (Dashboard) are never evicted.
    int? evictIdx;
    int lowestTick = 1 << 30;
    for (int i = 0; i < state.tabs.length; i++) {
      final candidate = state.tabs[i];
      if (!candidate.closable ||
          candidate.isDirty ||
          candidate.id == state.activeTabId) {
        continue;
      }
      final tick = state.focusOrder[candidate.id] ?? 0;
      if (evictIdx == null || tick < lowestTick) {
        evictIdx = i;
        lowestTick = tick;
      }
    }

    if (evictIdx == null) {
      state = state.copyWith(
        tabLimitNotice:
            'Maximum $maxOpenTabs open tabs reached and all closable tabs have unsaved changes. Please save or close a tab first.',
        tabLimitEventId: state.tabLimitEventId + 1,
      );
      return null;
    }

    final nextTabs = List<WorkspaceTab>.from(state.tabs)..removeAt(evictIdx);
    return nextTabs;
  }

  /// Opens a singleton module tab if not yet open, or activates it without
  /// discarding its existing state. Optional [subTab] / [inventoryTab] override
  /// updates only when explicitly provided.
  void openOrActivateSingleton({
    required String id,
    required WorkspaceTabKind kind,
    required String title,
    required IconData icon,
    bool closable = true,
    int? subTab,
    int? inventoryTab,
  }) {
    final existingIdx = state.tabs.indexWhere((t) => t.id == id);
    final nextTick = state.focusTick + 1;
    final nextFocusOrder = Map<String, int>.from(state.focusOrder)
      ..[id] = nextTick;
    if (existingIdx != -1) {
      final existing = state.tabs[existingIdx];
      final needsUpdate =
          (subTab != null && existing.subTab != subTab) ||
          (inventoryTab != null && existing.inventoryTab != inventoryTab);
      if (needsUpdate) {
        final nextTabs = List<WorkspaceTab>.from(state.tabs);
        nextTabs[existingIdx] = existing.copyWith(
          subTab: subTab ?? existing.subTab,
          inventoryTab: inventoryTab ?? existing.inventoryTab,
        );
        state = state.copyWith(
          tabs: nextTabs,
          activeTabId: id,
          focusOrder: nextFocusOrder,
          focusTick: nextTick,
          clearTabLimitNotice: true,
        );
      } else {
        state = state.copyWith(
          activeTabId: id,
          focusOrder: nextFocusOrder,
          focusTick: nextTick,
          clearTabLimitNotice: true,
        );
      }
      return;
    }

    final preparedTabs = _prepareTabsForNewEntry();
    if (preparedTabs == null) return;

    final nextTab = WorkspaceTab(
      id: id,
      kind: kind,
      title: title,
      icon: icon,
      closable: closable,
      subTab: subTab,
      inventoryTab: inventoryTab,
    );
    state = state.copyWith(
      tabs: [...preparedTabs, nextTab],
      activeTabId: id,
      focusOrder: nextFocusOrder,
      focusTick: nextTick,
      clearTabLimitNotice: true,
    );
  }

  /// Opens a new independent instance tab (e.g. `+ New Sale`, `Edit INV-01`).
  /// If an explicit deterministic [singletonEditId] already exists, activates
  /// that open tab instead of duplicating the same edit form.
  String? openNewInstance({
    String? singletonEditId,
    required WorkspaceTabKind kind,
    required String title,
    required IconData icon,
    bool isPurchase = false,
    bool isReturn = false,
    InvoiceDto? existingInvoice,
    List<InvoiceDto>? allInvoices,
    int initialIndex = 0,
    String? voucherType,
    VoucherResponseDto? existingVoucher,
  }) {
    final nextTick = state.focusTick + 1;
    if (singletonEditId != null) {
      final existingIdx = state.tabs.indexWhere((t) => t.id == singletonEditId);
      if (existingIdx != -1) {
        final nextFocusOrder = Map<String, int>.from(state.focusOrder)
          ..[singletonEditId] = nextTick;
        state = state.copyWith(
          activeTabId: singletonEditId,
          focusOrder: nextFocusOrder,
          focusTick: nextTick,
          clearTabLimitNotice: true,
        );
        return singletonEditId;
      }
    }

    final preparedTabs = _prepareTabsForNewEntry();
    if (preparedTabs == null) return null;

    final seq = state.nextSeq;
    final id = singletonEditId ?? 'form:${kind.name}:$seq';
    final nextFocusOrder = Map<String, int>.from(state.focusOrder)
      ..[id] = nextTick;
    final tab = WorkspaceTab(
      id: id,
      kind: kind,
      title: title,
      icon: icon,
      closable: true,
      isPurchase: isPurchase,
      isReturn: isReturn,
      existingInvoice: existingInvoice,
      allInvoices: allInvoices,
      initialIndex: initialIndex,
      voucherType: voucherType,
      existingVoucher: existingVoucher,
    );
    state = state.copyWith(
      tabs: [...preparedTabs, tab],
      activeTabId: id,
      nextSeq: singletonEditId == null ? seq + 1 : seq,
      focusOrder: nextFocusOrder,
      focusTick: nextTick,
      clearTabLimitNotice: true,
    );
    return id;
  }

  /// Opens or activates a dedicated closable Account Ledger workspace tab,
  /// deduplicated per [accountId] while allowing multiple distinct ledgers.
  String? openAccountLedgerTab({
    required int accountId,
    required String accountName,
    required DateTime fromDate,
    required DateTime toDate,
  }) {
    final id = 'ledger:acct:$accountId';
    final cleanName = accountName.trim().isEmpty
        ? 'Account #$accountId'
        : accountName.trim();
    final title = 'Ledger: $cleanName';
    final existingIdx = state.tabs.indexWhere((t) => t.id == id);
    final nextTick = state.focusTick + 1;
    final nextFocusOrder = Map<String, int>.from(state.focusOrder)
      ..[id] = nextTick;
    if (existingIdx != -1) {
      final existing = state.tabs[existingIdx];
      final nextTabs = List<WorkspaceTab>.from(state.tabs);
      nextTabs[existingIdx] = existing.copyWith(
        title: title,
        ledgerFromDate: fromDate,
        ledgerToDate: toDate,
      );
      state = state.copyWith(
        tabs: nextTabs,
        activeTabId: id,
        focusOrder: nextFocusOrder,
        focusTick: nextTick,
        clearTabLimitNotice: true,
      );
      return id;
    }

    final preparedTabs = _prepareTabsForNewEntry();
    if (preparedTabs == null) return null;

    final tab = WorkspaceTab(
      id: id,
      kind: WorkspaceTabKind.accountLedger,
      title: title,
      icon: PhosphorIconsRegular.bookOpenText,
      closable: true,
      ledgerAccountId: accountId,
      ledgerAccountName: cleanName,
      ledgerFromDate: fromDate,
      ledgerToDate: toDate,
    );
    state = state.copyWith(
      tabs: [...preparedTabs, tab],
      activeTabId: id,
      focusOrder: nextFocusOrder,
      focusTick: nextTick,
      clearTabLimitNotice: true,
    );
    return id;
  }

  /// Opens or activates a dedicated closable Product Ledger workspace tab,
  /// deduplicated per [productId] while allowing multiple distinct items.
  String? openProductLedgerTab({
    required int productId,
    required String productName,
    required DateTime fromDate,
    required DateTime toDate,
    int? warehouseId,
  }) {
    final id = 'ledger:prod:$productId';
    final cleanName = productName.trim().isEmpty
        ? 'Product #$productId'
        : productName.trim();
    final title = 'Item: $cleanName';
    final existingIdx = state.tabs.indexWhere((t) => t.id == id);
    final nextTick = state.focusTick + 1;
    final nextFocusOrder = Map<String, int>.from(state.focusOrder)
      ..[id] = nextTick;
    if (existingIdx != -1) {
      final existing = state.tabs[existingIdx];
      final nextTabs = List<WorkspaceTab>.from(state.tabs);
      nextTabs[existingIdx] = existing.copyWith(
        title: title,
        ledgerFromDate: fromDate,
        ledgerToDate: toDate,
        ledgerWarehouseId: warehouseId,
        clearLedgerWarehouseId: warehouseId == null,
      );
      state = state.copyWith(
        tabs: nextTabs,
        activeTabId: id,
        focusOrder: nextFocusOrder,
        focusTick: nextTick,
        clearTabLimitNotice: true,
      );
      return id;
    }

    final preparedTabs = _prepareTabsForNewEntry();
    if (preparedTabs == null) return null;

    final tab = WorkspaceTab(
      id: id,
      kind: WorkspaceTabKind.productLedger,
      title: title,
      icon: PhosphorIconsRegular.package,
      closable: true,
      ledgerProductId: productId,
      ledgerProductName: cleanName,
      ledgerFromDate: fromDate,
      ledgerToDate: toDate,
      ledgerWarehouseId: warehouseId,
    );
    state = state.copyWith(
      tabs: [...preparedTabs, tab],
      activeTabId: id,
      focusOrder: nextFocusOrder,
      focusTick: nextTick,
      clearTabLimitNotice: true,
    );
    return id;
  }

  void activate(String id) {
    if (state.tabs.any((t) => t.id == id)) {
      final nextTick = state.focusTick + 1;
      final nextFocusOrder = Map<String, int>.from(state.focusOrder)
        ..[id] = nextTick;
      state = state.copyWith(
        activeTabId: id,
        focusOrder: nextFocusOrder,
        focusTick: nextTick,
        clearTabLimitNotice: true,
      );
    }
  }

  void setDirty(String id, bool isDirty) {
    final idx = state.tabs.indexWhere((t) => t.id == id);
    if (idx == -1) return;
    if (state.tabs[idx].isDirty == isDirty) return;
    final nextTabs = List<WorkspaceTab>.from(state.tabs);
    nextTabs[idx] = nextTabs[idx].copyWith(isDirty: isDirty);
    state = state.copyWith(tabs: nextTabs);
  }

  void close(String id) {
    final idx = state.tabs.indexWhere((t) => t.id == id);
    if (idx == -1) return;

    final nextTabs = List<WorkspaceTab>.from(state.tabs)..removeAt(idx);
    if (nextTabs.isEmpty) {
      final dash = _createDefaultDashboardTab();
      state = state.copyWith(tabs: [dash], activeTabId: dash.id);
      return;
    }

    var nextActiveId = state.activeTabId;
    if (nextActiveId == id) {
      final fallbackIdx = idx >= nextTabs.length ? nextTabs.length - 1 : idx;
      nextActiveId = nextTabs[fallbackIdx].id;
    }
    state = state.copyWith(tabs: nextTabs, activeTabId: nextActiveId);
  }

  void resetAll() {
    final dash = _createDefaultDashboardTab();
    state = WorkspaceTabsState(
      tabs: [dash],
      activeTabId: dash.id,
      nextSeq: 1,
    );
  }
}

final workspaceTabsProvider =
    NotifierProvider<WorkspaceTabsController, WorkspaceTabsState>(
  WorkspaceTabsController.new,
);
