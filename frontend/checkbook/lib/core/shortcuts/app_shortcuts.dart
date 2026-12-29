import 'package:flutter/services.dart';
import 'package:material_ui/material_ui.dart';

/// Structured definition of a keyboard shortcut in CheckBook ERP.
class AppShortcutDef {
  const AppShortcutDef({
    required this.id,
    required this.category,
    required this.label,
    required this.keysDisplay,
    required this.scope,
  });

  final String id;
  final String category;
  final String label;
  final String keysDisplay;
  final String scope;

  String get tooltipText => '$label  •  $keysDisplay';
}

/// Returns true if the current primary focus belongs to a text input (`EditableText`),
/// so single-key shortcuts (`?`, `/`, `C`, `Y`, `P`, `A`, `E`, `1..9`) never hijack typing.
bool isTextInputFocused() {
  final focus = FocusManager.instance.primaryFocus;
  if (focus == null) return false;
  final ctx = focus.context;
  if (ctx == null) return false;
  if (ctx.widget is EditableText) return true;
  return ctx.findAncestorWidgetOfExactType<EditableText>() != null;
}

bool isActionButtonFocused() {
  final focus = FocusManager.instance.primaryFocus;
  final ctx = focus?.context;
  if (ctx == null) return false;
  return ctx.widget is ButtonStyleButton ||
      ctx.findAncestorWidgetOfExactType<ButtonStyleButton>() != null;
}

/// Returns true if Ctrl (Windows/Linux) or Meta/Cmd (macOS) is pressed.
bool isPrimaryModifierPressed() {
  final keys = HardwareKeyboard.instance.logicalKeysPressed;
  return keys.contains(LogicalKeyboardKey.controlLeft) ||
      keys.contains(LogicalKeyboardKey.controlRight) ||
      keys.contains(LogicalKeyboardKey.metaLeft) ||
      keys.contains(LogicalKeyboardKey.metaRight);
}

bool isAltPressed() {
  final keys = HardwareKeyboard.instance.logicalKeysPressed;
  return keys.contains(LogicalKeyboardKey.altLeft) ||
      keys.contains(LogicalKeyboardKey.altRight);
}

bool isShiftPressed() {
  final keys = HardwareKeyboard.instance.logicalKeysPressed;
  return keys.contains(LogicalKeyboardKey.shiftLeft) ||
      keys.contains(LogicalKeyboardKey.shiftRight);
}

/// Central registry of all keyboard shortcuts in CheckBook ERP.
class AppShortcuts {
  AppShortcuts._();

  static const List<AppShortcutDef> all = [
    // ── Global Top Bar & Help ────────────────────────────────────────────────
    AppShortcutDef(
      id: 'global.shortcuts_help',
      category: 'Global & Help',
      label: 'Keyboard Shortcuts',
      keysDisplay: '? / Ctrl+/',
      scope: 'global',
    ),
    AppShortcutDef(
      id: 'global.ask_ai',
      category: 'Global & Help',
      label: 'Ask AI (CFO Copilot)',
      keysDisplay: 'Ctrl+K',
      scope: 'global',
    ),
    AppShortcutDef(
      id: 'global.switch_company',
      category: 'Global & Help',
      label: 'Switch Company',
      keysDisplay: 'C',
      scope: 'dashboard',
    ),
    AppShortcutDef(
      id: 'global.switch_fy',
      category: 'Global & Help',
      label: 'Switch Financial Year',
      keysDisplay: 'Y',
      scope: 'dashboard',
    ),
    AppShortcutDef(
      id: 'global.logout',
      category: 'Global & Help',
      label: 'Logout',
      keysDisplay: 'Alt+L',
      scope: 'global',
    ),
    AppShortcutDef(
      id: 'global.back_dashboard',
      category: 'Global & Help',
      label: 'Return to Dashboard',
      keysDisplay: 'Esc',
      scope: 'global',
    ),

    // ── Sidebar Navigation (10 Modules) ──────────────────────────────────────
    AppShortcutDef(
      id: 'nav.dashboard',
      category: 'Sidebar Navigation',
      label: 'Dashboard',
      keysDisplay: 'Alt+H',
      scope: 'global',
    ),
    AppShortcutDef(
      id: 'nav.ai_inbox',
      category: 'Sidebar Navigation',
      label: 'AI Inbox',
      keysDisplay: 'Alt+A',
      scope: 'global',
    ),
    AppShortcutDef(
      id: 'nav.sales',
      category: 'Sidebar Navigation',
      label: 'Sales',
      keysDisplay: 'Alt+S',
      scope: 'global',
    ),
    AppShortcutDef(
      id: 'nav.purchases',
      category: 'Sidebar Navigation',
      label: 'Purchase',
      keysDisplay: 'Alt+P',
      scope: 'global',
    ),
    AppShortcutDef(
      id: 'nav.general_entry',
      category: 'Sidebar Navigation',
      label: 'General Entry',
      keysDisplay: 'Alt+J',
      scope: 'global',
    ),
    AppShortcutDef(
      id: 'nav.account',
      category: 'Sidebar Navigation',
      label: 'Account',
      keysDisplay: 'Alt+C',
      scope: 'global',
    ),
    AppShortcutDef(
      id: 'nav.product',
      category: 'Sidebar Navigation',
      label: 'Product',
      keysDisplay: 'Alt+I',
      scope: 'global',
    ),
    AppShortcutDef(
      id: 'nav.reports',
      category: 'Sidebar Navigation',
      label: 'Reports',
      keysDisplay: 'Alt+Shift+1',
      scope: 'global',
    ),
    AppShortcutDef(
      id: 'nav.company',
      category: 'Sidebar Navigation',
      label: 'Company',
      keysDisplay: 'Alt+Shift+2',
      scope: 'global',
    ),
    AppShortcutDef(
      id: 'nav.settings',
      category: 'Sidebar Navigation',
      label: 'Settings',
      keysDisplay: 'Alt+Shift+3',
      scope: 'global',
    ),

    // ── Login & Company Selection ────────────────────────────────────────────
    AppShortcutDef(
      id: 'login.submit',
      category: 'Login & Company Selection',
      label: 'Next Field / Submit Login',
      keysDisplay: 'Enter',
      scope: 'login',
    ),
    AppShortcutDef(
      id: 'login.fields',
      category: 'Login & Company Selection',
      label: 'Move Between Fields',
      keysDisplay: 'Tab / ↑ / ↓',
      scope: 'login',
    ),
    AppShortcutDef(
      id: 'company_select.navigate',
      category: 'Login & Company Selection',
      label: 'Move Company Selection',
      keysDisplay: '↑ / ↓',
      scope: 'company_selection',
    ),
    AppShortcutDef(
      id: 'company_select.jump',
      category: 'Login & Company Selection',
      label: 'First / Last Company',
      keysDisplay: 'Home / End',
      scope: 'company_selection',
    ),
    AppShortcutDef(
      id: 'company_select.open',
      category: 'Login & Company Selection',
      label: 'Open Selected Company',
      keysDisplay: 'Enter',
      scope: 'company_selection',
    ),
    AppShortcutDef(
      id: 'company_select.search',
      category: 'Login & Company Selection',
      label: 'Focus Company Search',
      keysDisplay: '/',
      scope: 'company_selection',
    ),
    AppShortcutDef(
      id: 'company_select.new',
      category: 'Login & Company Selection',
      label: 'Create New Company',
      keysDisplay: 'Insert',
      scope: 'company_selection',
    ),
    AppShortcutDef(
      id: 'company_select.delete',
      category: 'Login & Company Selection',
      label: 'Delete Selected Company',
      keysDisplay: 'Delete',
      scope: 'company_selection',
    ),
    AppShortcutDef(
      id: 'company_select.logout',
      category: 'Login & Company Selection',
      label: 'Logout',
      keysDisplay: 'Esc',
      scope: 'company_selection',
    ),

    // ── List Screens ─────────────────────────────────────────────────────────
    AppShortcutDef(
      id: 'list.new',
      category: 'List Screens',
      label: 'New / Add Item',
      keysDisplay: 'Insert',
      scope: 'list',
    ),
    AppShortcutDef(
      id: 'list.search',
      category: 'List Screens',
      label: 'Focus Search',
      keysDisplay: '/',
      scope: 'list',
    ),
    AppShortcutDef(
      id: 'list.bulk_import',
      category: 'List Screens',
      label: 'Bulk Import',
      keysDisplay: 'Alt+Shift+I',
      scope: 'list',
    ),
    AppShortcutDef(
      id: 'list.refresh',
      category: 'List Screens',
      label: 'Refresh Data',
      keysDisplay: 'Alt+U',
      scope: 'list',
    ),
    AppShortcutDef(
      id: 'list.navigate',
      category: 'List Screens',
      label: 'Select Table Row',
      keysDisplay: '↑ / ↓',
      scope: 'list',
    ),
    AppShortcutDef(
      id: 'list.jump',
      category: 'List Screens',
      label: 'First / Last Row',
      keysDisplay: 'Home / End',
      scope: 'list',
    ),
    AppShortcutDef(
      id: 'list.open',
      category: 'List Screens',
      label: 'Open / Edit Selected Row',
      keysDisplay: 'Enter',
      scope: 'list',
    ),
    AppShortcutDef(
      id: 'list.delete',
      category: 'List Screens',
      label: 'Delete Selected Row',
      keysDisplay: 'Delete / Ctrl+Y',
      scope: 'list',
    ),
    AppShortcutDef(
      id: 'list.cancel',
      category: 'List Screens',
      label: 'Cancel Selected Invoice / Voucher',
      keysDisplay: 'Shift+Delete / Ctrl+Shift+Y',
      scope: 'list',
    ),
    AppShortcutDef(
      id: 'list.print',
      category: 'List Screens',
      label: 'Print Selected Bill',
      keysDisplay: 'P / Alt+Shift+P',
      scope: 'list',
    ),

    // ── Sales & Purchase Invoice Form ────────────────────────────────────────
    AppShortcutDef(
      id: 'invoice.next_field',
      category: 'Sales & Purchase Invoice Form',
      label: 'Next Field / Auto-Add Row',
      keysDisplay: 'Enter / Tab',
      scope: 'invoice_form',
    ),
    AppShortcutDef(
      id: 'invoice.prev_field',
      category: 'Sales & Purchase Invoice Form',
      label: 'Previous Field',
      keysDisplay: 'Shift+Enter / Shift+Tab',
      scope: 'invoice_form',
    ),
    AppShortcutDef(
      id: 'invoice.quick_product',
      category: 'Sales & Purchase Invoice Form',
      label: 'Quick Add Product',
      keysDisplay: 'Insert / F3',
      scope: 'invoice_form',
    ),
    AppShortcutDef(
      id: 'invoice.remove_row',
      category: 'Sales & Purchase Invoice Form',
      label: 'Remove Item Row',
      keysDisplay: 'Alt+Backspace / Ctrl+Y',
      scope: 'invoice_form',
    ),
    AppShortcutDef(
      id: 'invoice.toggle_mode',
      category: 'Sales & Purchase Invoice Form',
      label: 'Toggle Credit / Cash / Non-GST',
      keysDisplay: 'Alt+T',
      scope: 'invoice_form',
    ),
    AppShortcutDef(
      id: 'invoice.save',
      category: 'Sales & Purchase Invoice Form',
      label: 'Save Invoice',
      keysDisplay: 'Ctrl+Enter / Ctrl+S',
      scope: 'invoice_form',
    ),
    AppShortcutDef(
      id: 'invoice.save_print',
      category: 'Sales & Purchase Invoice Form',
      label: 'Save & Print Invoice',
      keysDisplay: 'Alt+Shift+P',
      scope: 'invoice_form',
    ),
    AppShortcutDef(
      id: 'invoice.prev_next_bill',
      category: 'Sales & Purchase Invoice Form',
      label: 'Previous / Next Bill',
      keysDisplay: 'PageDown / PageUp',
      scope: 'invoice_form',
    ),
    AppShortcutDef(
      id: 'invoice.close',
      category: 'Sales & Purchase Invoice Form',
      label: 'Close Dropdown / Exit Row / Close Form',
      keysDisplay: 'Esc',
      scope: 'invoice_form',
    ),

    // ── Counter POS ──────────────────────────────────────────────────────────
    AppShortcutDef(
      id: 'pos.checkout',
      category: 'Counter POS',
      label: 'Complete & Print 80mm Receipt',
      keysDisplay: 'Ctrl+Enter',
      scope: 'pos',
    ),

    // ── Vouchers ─────────────────────────────────────────────────────────────
    AppShortcutDef(
      id: 'vouchers.tabs',
      category: 'Vouchers',
      label: 'Switch Voucher Tabs',
      keysDisplay: '1–4',
      scope: 'vouchers',
    ),
    AppShortcutDef(
      id: 'vouchers.next_field',
      category: 'Vouchers',
      label: 'Next Field in Form',
      keysDisplay: 'Enter',
      scope: 'vouchers',
    ),
    AppShortcutDef(
      id: 'vouchers.save',
      category: 'Vouchers',
      label: 'Save Voucher',
      keysDisplay: 'Ctrl+S / Ctrl+Enter',
      scope: 'vouchers',
    ),
    AppShortcutDef(
      id: 'vouchers.post',
      category: 'Vouchers',
      label: 'Post Selected Draft',
      keysDisplay: 'Alt+K',
      scope: 'vouchers',
    ),
    AppShortcutDef(
      id: 'vouchers.reconcile',
      category: 'Vouchers',
      label: 'Reconcile Selected Cheque',
      keysDisplay: 'Alt+Shift+R',
      scope: 'vouchers',
    ),

    // ── Inventory ────────────────────────────────────────────────────────────
    AppShortcutDef(
      id: 'inventory.tabs',
      category: 'Inventory',
      label: 'Switch Inventory Tabs',
      keysDisplay: '1–3',
      scope: 'inventory',
    ),
    AppShortcutDef(
      id: 'inventory.new',
      category: 'Inventory',
      label: 'Add Product / Warehouse',
      keysDisplay: 'Insert',
      scope: 'inventory',
    ),
    AppShortcutDef(
      id: 'inventory.save',
      category: 'Inventory',
      label: 'Save Product / Warehouse',
      keysDisplay: 'Ctrl+S',
      scope: 'inventory',
    ),

    // ── Reports ──────────────────────────────────────────────────────────────
    AppShortcutDef(
      id: 'reports.tabs',
      category: 'Reports',
      label: 'Switch Report Tabs',
      keysDisplay: '1–9 / ← / →',
      scope: 'reports',
    ),
    AppShortcutDef(
      id: 'reports.filter',
      category: 'Reports',
      label: 'Focus City / Date Filter',
      keysDisplay: 'Alt+G',
      scope: 'reports',
    ),
    AppShortcutDef(
      id: 'reports.print',
      category: 'Reports',
      label: 'Print Route Collection Sheet',
      keysDisplay: 'P / Alt+Shift+P',
      scope: 'reports',
    ),

    // ── AI Inbox ─────────────────────────────────────────────────────────────
    AppShortcutDef(
      id: 'ai_inbox.tabs',
      category: 'AI Inbox',
      label: 'Switch Status Tabs',
      keysDisplay: '1–3',
      scope: 'ai_inbox',
    ),
    AppShortcutDef(
      id: 'ai_inbox.navigate',
      category: 'AI Inbox',
      label: 'Select Draft Card',
      keysDisplay: '↑ / ↓',
      scope: 'ai_inbox',
    ),
    AppShortcutDef(
      id: 'ai_inbox.approve',
      category: 'AI Inbox',
      label: 'Approve & Post Draft',
      keysDisplay: 'A',
      scope: 'ai_inbox',
    ),
    AppShortcutDef(
      id: 'ai_inbox.edit',
      category: 'AI Inbox',
      label: 'Edit Draft Payload',
      keysDisplay: 'E',
      scope: 'ai_inbox',
    ),
    AppShortcutDef(
      id: 'ai_inbox.reject',
      category: 'AI Inbox',
      label: 'Reject Draft',
      keysDisplay: 'Delete',
      scope: 'ai_inbox',
    ),

    // ── FY Manager, Company & Settings ───────────────────────────────────────
    AppShortcutDef(
      id: 'fy.new',
      category: 'Company, FY & Settings',
      label: 'New Financial Year',
      keysDisplay: 'Alt+N',
      scope: 'fy_manager',
    ),
    AppShortcutDef(
      id: 'fy.save',
      category: 'Company, FY & Settings',
      label: 'Save Financial Year',
      keysDisplay: 'Ctrl+S',
      scope: 'fy_manager',
    ),
    AppShortcutDef(
      id: 'company.save',
      category: 'Company, FY & Settings',
      label: 'Save Settings / Company',
      keysDisplay: 'Ctrl+S',
      scope: 'company_settings',
    ),
    AppShortcutDef(
      id: 'company.backup',
      category: 'Company, FY & Settings',
      label: 'Download Company Backup',
      keysDisplay: 'Alt+Shift+B',
      scope: 'company_settings',
    ),
    AppShortcutDef(
      id: 'company.audit',
      category: 'Company, FY & Settings',
      label: 'View MCA Audit Trail',
      keysDisplay: 'Alt+Shift+M',
      scope: 'company_settings',
    ),
    AppShortcutDef(
      id: 'company.delete',
      category: 'Company, FY & Settings',
      label: 'Delete Company',
      keysDisplay: 'Delete',
      scope: 'company_settings',
    ),
    AppShortcutDef(
      id: 'dashboard.new_sale',
      category: 'Dashboard Quick Actions',
      label: 'New Sale',
      keysDisplay: 'F2',
      scope: 'dashboard',
    ),
    AppShortcutDef(
      id: 'dashboard.new_purchase',
      category: 'Dashboard Quick Actions',
      label: 'New Purchase',
      keysDisplay: 'F3',
      scope: 'dashboard',
    ),
    AppShortcutDef(
      id: 'dashboard.receipt',
      category: 'Dashboard Quick Actions',
      label: 'Receipt',
      keysDisplay: 'F4',
      scope: 'dashboard',
    ),
    AppShortcutDef(
      id: 'dashboard.payment',
      category: 'Dashboard Quick Actions',
      label: 'Payment',
      keysDisplay: 'F5',
      scope: 'dashboard',
    ),
    AppShortcutDef(
      id: 'dashboard.customer',
      category: 'Dashboard Quick Actions',
      label: 'Customer',
      keysDisplay: 'F6',
      scope: 'dashboard',
    ),
    AppShortcutDef(
      id: 'dashboard.supplier',
      category: 'Dashboard Quick Actions',
      label: 'Supplier',
      keysDisplay: 'F7',
      scope: 'dashboard',
    ),
    AppShortcutDef(
      id: 'dashboard.inventory',
      category: 'Dashboard Quick Actions',
      label: 'Inventory',
      keysDisplay: 'F8',
      scope: 'dashboard',
    ),
  ];

  static final Map<String, AppShortcutDef> _byId = {
    for (final s in all) s.id: s,
  };

  static AppShortcutDef? byId(String id) => _byId[id];

  static String tooltipFor(String id, {String? fallbackLabel}) {
    final def = _byId[id];
    if (def != null) return def.tooltipText;
    return fallbackLabel ?? '';
  }

  static List<String> get categories {
    final seen = <String>{};
    final result = <String>[];
    for (final s in all) {
      if (seen.add(s.category)) result.add(s.category);
    }
    return result;
  }
}

/// Reusable tooltip wrapper that shows a crisp `Label  •  Shortcut` hint on mouse hover.
class ShortcutTooltip extends StatelessWidget {
  const ShortcutTooltip({
    super.key,
    required this.label,
    required this.keysDisplay,
    required this.child,
  });

  factory ShortcutTooltip.fromId({
    Key? key,
    required String shortcutId,
    required String fallbackLabel,
    required Widget child,
  }) {
    final def = AppShortcuts.byId(shortcutId);
    return ShortcutTooltip(
      key: key,
      label: def?.label ?? fallbackLabel,
      keysDisplay: def?.keysDisplay ?? '',
      child: child,
    );
  }

  final String label;
  final String keysDisplay;
  final Widget child;

  @override
  Widget build(BuildContext context) {
    final msg = keysDisplay.isEmpty ? label : '$label  •  $keysDisplay';
    return Tooltip(
      message: msg,
      waitDuration: const Duration(milliseconds: 350),
      child: child,
    );
  }
}
