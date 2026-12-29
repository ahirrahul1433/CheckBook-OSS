import 'dart:async';
import 'dart:math' as math;

import 'package:flutter/services.dart';
import 'package:flutter_riverpod/flutter_riverpod.dart';
import 'package:material_ui/material_ui.dart';
import 'package:phosphoricons_flutter/phosphoricons_flutter.dart';

import '../../../app/theme/theme.dart';
import '../../../core/l10n/app_strings.dart';
import '../../../core/network/api_error.dart';
import '../../../core/shortcuts/app_shortcuts.dart';
import '../../../core/shortcuts/enter_to_next_handler.dart';
import '../../../core/shortcuts/keyboard_list_navigator.dart';
import '../../../core/shortcuts/type_to_find_controller.dart';
import '../../../core/storage/draft_autosave_storage.dart';
import '../../../core/storage/ui_preferences_storage.dart';
import '../../../core/utils/file_save.dart';
import '../../../core/utils/inr_format.dart';
import '../../../core/utils/list_pdf_helper.dart';
import '../../../core/utils/table_sort_helper.dart';
import '../../../core/utils/tabular_export_helper.dart';
import '../../../core/utils/whatsapp_share.dart';
import '../../../core/widgets/attachments_dialog.dart';
import '../../../core/widgets/audit_tick_widgets.dart';
import '../../../core/widgets/checkbook_loading.dart';
import '../../../core/widgets/compact_screen_header.dart';
import '../../../core/widgets/confirm_discard_dialog.dart';
import '../../../core/widgets/draft_recovery_banner.dart';
import '../../../core/widgets/list_action_toolbar.dart';
import '../../../core/widgets/searchable_entity_dropdown.dart';
import '../../../core/widgets/smart_date_field.dart';
import '../../../core/widgets/table_date_range_bar.dart';
import '../../../core/widgets/virtualized_data_table.dart';
import '../../../core/widgets/warehouse_guard_banner.dart';
import '../../auth/presentation/auth_notifier.dart';
import '../../company/presentation/company_master_controller.dart';
import '../../import/presentation/purchase_bulk_import_dialog.dart';
import '../../inventory/data/inventory_repository.dart';
import '../../inventory/domain/inventory_models.dart';
import '../../inventory/presentation/inventory_providers.dart';
import '../../orders/presentation/trade_orders_tab.dart';
import '../../parties/data/party_repository.dart';
import '../../parties/domain/party_models.dart';
import '../../parties/presentation/party_providers.dart';
import '../../parties/presentation/quick_add_account_dialog.dart';
import '../../printing/presentation/invoice_print_preview_dialog.dart';
import '../../printing/services/invoice_pdf_service.dart';
import '../../reports/data/report_repository.dart';
import '../../reports/presentation/report_providers.dart';
import '../../settings/data/billing_preferences_storage.dart';
import '../../settings/data/settings_repository.dart';
import '../data/invoice_repository.dart';
import '../domain/invoice_models.dart';
import 'invoice_providers.dart';
import 'pos_counter_tab.dart';
import 'recurring_invoices_dialog.dart';

part 'parts/invoice_form_workspace.dart';
part 'parts/invoice_form_sections.dart';
part 'parts/invoice_form_widgets.dart';

class LowMarginItemInfo {
  final String productName;
  final double sellingRate;
  final double costPrice;

  const LowMarginItemInfo({
    required this.productName,
    required this.sellingRate,
    required this.costPrice,
  });
}

Future<bool?> showLowMarginWarningDialog(
  BuildContext context,
  List<LowMarginItemInfo> items,
) {
  return showDialog<bool>(
    context: context,
    builder: (ctx) => CallbackShortcuts(
      bindings: {
        const SingleActivator(LogicalKeyboardKey.escape): () =>
            Navigator.of(ctx).pop(false),
      },
      child: AlertDialog(
        title: const Row(
          children: [
            Icon(
              Icons.warning_amber_rounded,
              color: AppTheme.statusWarning,
              size: 24,
            ),
            SizedBox(width: 8),
            Text('Low Margin Warning'),
          ],
        ),
        content: ConstrainedBox(
          constraints: const BoxConstraints(maxWidth: 460),
          child: SizedBox(
            width: double.maxFinite,
            child: Column(
              mainAxisSize: MainAxisSize.min,
              crossAxisAlignment: CrossAxisAlignment.start,
              children: [
                const Text(
                  'The following items are billed below purchase cost:',
                ),
                const SizedBox(height: 12),
                ConstrainedBox(
                  constraints: const BoxConstraints(maxHeight: 200),
                  child: ListView.separated(
                    shrinkWrap: true,
                    itemCount: items.length,
                    separatorBuilder: (_, _) => const Divider(height: 1),
                    itemBuilder: (_, idx) {
                      final it = items[idx];
                      return ListTile(
                        dense: true,
                        title: Text(
                          it.productName,
                          style: const TextStyle(fontWeight: FontWeight.w600),
                        ),
                        subtitle: Text(
                          'Selling: ₹${it.sellingRate.toStringAsFixed(2)}  ·  Cost: ₹${it.costPrice.toStringAsFixed(2)}',
                          style: const TextStyle(color: AppTheme.statusWarning),
                        ),
                      );
                    },
                  ),
                ),
              ],
            ),
          ),
        ),
        actions: [
          TextButton(
            onPressed: () => Navigator.of(ctx).pop(false),
            child: const Text('Cancel'),
          ),
          ElevatedButton(
            style: ElevatedButton.styleFrom(
              backgroundColor: AppTheme.statusWarning,
              foregroundColor: Colors.white,
              minimumSize: const Size(160, 40),
            ),
            onPressed: () => Navigator.of(ctx).pop(true),
            child: const Text('Allow & Save Anyway'),
          ),
        ],
      ),
    ),
  );
}

class SalesScreen extends StatelessWidget {
  const SalesScreen({super.key, this.isActiveTab = true, this.onOpenForm});

  final bool isActiveTab;
  final void Function({
    bool isReturn,
    InvoiceDto? existingInvoice,
    List<InvoiceDto>? allInvoices,
    int initialIndex,
  })?
  onOpenForm;

  @override
  Widget build(BuildContext context) {
    return InvoiceScreen(
      isPurchase: false,
      isActiveTab: isActiveTab,
      onOpenForm: onOpenForm,
    );
  }
}

Future<bool?> showCreateInvoiceDialog(
  BuildContext context, {
  required bool isPurchase,
  bool isReturn = false,
  InvoiceDto? existingInvoice,
  List<InvoiceDto>? allInvoices,
  int initialIndex = 0,
}) {
  return showDialog<bool>(
    context: context,
    useSafeArea: false,
    builder: (ctx) => InvoiceFormWorkspace(
      isPurchase: isPurchase,
      isReturn: isReturn,
      existingInvoice: existingInvoice,
      allInvoices: allInvoices,
      initialIndex: initialIndex,
    ),
  );
}

class InvoiceScreen extends ConsumerStatefulWidget {
  const InvoiceScreen({
    super.key,
    required this.isPurchase,
    this.isActiveTab = true,
    this.onOpenForm,
  });

  final bool isPurchase;
  final bool isActiveTab;
  final void Function({
    bool isReturn,
    InvoiceDto? existingInvoice,
    List<InvoiceDto>? allInvoices,
    int initialIndex,
  })?
  onOpenForm;

  @override
  ConsumerState<InvoiceScreen> createState() => _InvoiceScreenState();
}

class _InvoiceScreenState extends ConsumerState<InvoiceScreen> {
  final _nav = KeyboardListNavigationController();
  final _typeToFind = TypeToFindController();
  int _selectedSubTab = 0;
  DateTime? _fromDate;
  DateTime? _toDate;
  int _sortColumnIndex = 1;
  bool _sortAscending = false;
  bool _cancellingEInvoice = false;

  List<InvoiceDto> _lastFiltered = const [];
  final Set<int> _selectedIds = {};
  int? _activeId;

  // Memoized list computation so row selection/cursor changes are O(1).
  List<InvoiceDto>? _memoFirstPage;
  List<InvoiceDto>? _memoExtraItems;
  String? _memoActiveType;
  DateTime? _memoFromDate;
  DateTime? _memoToDate;
  int? _memoSortCol;
  bool? _memoSortAsc;
  bool? _memoIsGst;
  List<InvoiceDto> _memoAllInvoices = const [];
  List<InvoiceDto> _memoFiltered = const [];
  double _memoSumTaxable = 0;
  double _memoSumGst = 0;
  double _memoSumNet = 0;

  String get _invoiceType => widget.isPurchase ? 'Purchase' : 'Sales';
  String get _activeInvoiceType => _selectedSubTab == 1
      ? (widget.isPurchase ? 'PurchaseReturn' : 'SalesReturn')
      : _invoiceType;
  String get _title => widget.isPurchase ? 'Purchases' : 'Sales';
  String get _newLabel => _selectedSubTab == 1
      ? (widget.isPurchase ? 'New Purchase Return' : 'New Sales Return')
      : (widget.isPurchase ? 'New Purchase' : 'New Sale');

  @override
  void initState() {
    super.initState();
    HardwareKeyboard.instance.addHandler(_onHardwareKeyEvent);
  }

  @override
  void dispose() {
    HardwareKeyboard.instance.removeHandler(_onHardwareKeyEvent);
    _typeToFind.dispose();
    _nav.dispose();
    super.dispose();
  }

  bool _onHardwareKeyEvent(KeyEvent event) {
    if (!mounted || !widget.isActiveTab || event is! KeyDownEvent) return false;
    final route = ModalRoute.of(context);
    if (route != null && !route.isCurrent) return false;
    if (_selectedSubTab == 2 || _selectedSubTab == 3) return false;

    final key = event.logicalKey;
    final ctrl = isPrimaryModifierPressed();
    final alt = isAltPressed();
    final shift = isShiftPressed();
    final typing = isTextInputFocused();

    if (key == LogicalKeyboardKey.insert && !ctrl && !alt) {
      _openCreateDialog();
      return true;
    }
    if (alt && shift && !ctrl && key == LogicalKeyboardKey.keyI) {
      _openBulkImportDialog();
      return true;
    }
    if (alt && !shift && !ctrl && key == LogicalKeyboardKey.keyU) {
      _refresh();
      return true;
    }
    if (_typeToFind.handleKeyEvent<InvoiceDto>(
      event,
      items: _lastFiltered,
      candidates: (inv) => [
        inv.invoiceNo,
        if (inv.documentNo != null && inv.documentNo!.isNotEmpty)
          inv.documentNo!,
        inv.partyName,
      ],
      nav: _nav,
      onStateChanged: () {
        if (mounted) setState(() {});
      },
    )) {
      return true;
    }

    if (_nav.handleKeyEvent(
      event,
      itemCount: _lastFiltered.length,
      onStateChanged: () {
        if (mounted) setState(() {});
      },
      onOpenOrSelect: isActionButtonFocused()
          ? null
          : (idx) {
              final inv = _lastFiltered[idx];
              _openViewDialog(inv, _lastFiltered, idx);
            },
      onEdit: (idx) {
        final inv = _lastFiltered[idx];
        if (inv.isAudited) {
          _showAuditedLockedNotice(inv);
          _openViewDialog(inv, _lastFiltered, idx);
        } else if (!inv.isCancelled) {
          _openEditDialog(inv, _lastFiltered, idx);
        }
      },
    )) {
      return true;
    }

    if (alt &&
        shift &&
        !ctrl &&
        key == LogicalKeyboardKey.keyP &&
        _lastFiltered.isNotEmpty) {
      final idx = _nav.clampedIndex(_lastFiltered.length);
      _printInvoice(_lastFiltered[idx], null);
      return true;
    }
    if (!typing && !ctrl && !alt && _lastFiltered.isNotEmpty) {
      final idx = _nav.clampedIndex(_lastFiltered.length);
      final selectedInv = _lastFiltered[idx];
      if (key == LogicalKeyboardKey.delete && !selectedInv.isCancelled) {
        _cancelInvoice(selectedInv);
        return true;
      }
    }
    if (!typing &&
        ctrl &&
        !alt &&
        key == LogicalKeyboardKey.keyY &&
        _lastFiltered.isNotEmpty) {
      final idx = _nav.clampedIndex(_lastFiltered.length);
      if (!_lastFiltered[idx].isCancelled) {
        _cancelInvoice(_lastFiltered[idx]);
      }
      return true;
    }
    return false;
  }

  void _refresh() {
    invalidateAllInvoiceProviders(ref);
    invalidateAllReportProviders(ref);
  }

  Future<InvoiceDto> _ensureFullInvoice(InvoiceDto inv) async {
    if (inv.items.isNotEmpty) return inv;
    try {
      final fetched = await ref
          .read(invoiceRepositoryProvider)
          .getInvoiceById(inv.id);
      return fetched.items.isNotEmpty ? fetched : inv;
    } catch (_) {
      return inv;
    }
  }

  Future<void> _openCreateDialog() async {
    final isReturn = _selectedSubTab == 1;
    if (widget.onOpenForm != null) {
      widget.onOpenForm!(isReturn: isReturn);
      return;
    }
    final created = await showCreateInvoiceDialog(
      context,
      isPurchase: widget.isPurchase,
      isReturn: isReturn,
    );
    if (created == true) {
      _refresh();
    }
  }

  void _showAuditedLockedNotice(InvoiceDto invoice) {
    ScaffoldMessenger.of(context).showSnackBar(
      SnackBar(
        backgroundColor: AppTheme.statusWarning,
        content: Text(
          'Invoice ${invoice.invoiceNo} is Audited & Locked by ${invoice.auditedBy ?? 'Auditor'}. Ask Admin/SuperAdmin to unlock first.',
        ),
      ),
    );
  }

  Future<void> _openViewDialog(
    InvoiceDto invoice,
    List<InvoiceDto> allInvoices,
    int index,
  ) async {
    final full = await _ensureFullInvoice(invoice);
    if (!mounted) return;
    await showInvoiceReadOnlyDialog(
      context,
      invoice: full,
      onPrint: () => _printInvoice(full, null),
      onEdit: (!full.isCancelled && !full.isAudited)
          ? () => _openEditDialog(full, allInvoices, index)
          : null,
    );
  }

  Future<void> _openEditDialog(
    InvoiceDto invoice,
    List<InvoiceDto> allInvoices,
    int index,
  ) async {
    if (invoice.isCancelled) return;
    if (invoice.isAudited) {
      _showAuditedLockedNotice(invoice);
      await _openViewDialog(invoice, allInvoices, index);
      return;
    }
    final full = await _ensureFullInvoice(invoice);
    if (!mounted) return;
    final isReturn = full.invoiceType.toLowerCase().contains('return');
    if (widget.onOpenForm != null) {
      widget.onOpenForm!(
        isReturn: isReturn,
        existingInvoice: full,
        allInvoices: allInvoices,
        initialIndex: index,
      );
      return;
    }
    final updated = await showCreateInvoiceDialog(
      context,
      isPurchase: widget.isPurchase,
      isReturn: isReturn,
      existingInvoice: full,
      allInvoices: allInvoices,
      initialIndex: index,
    );
    if (updated == true) {
      _refresh();
    }
  }

  Future<void> _auditInvoice(InvoiceDto inv) async {
    try {
      await ref.read(invoiceRepositoryProvider).auditInvoice(inv.id);
      _refresh();
      if (!mounted) return;
      ScaffoldMessenger.of(context).showSnackBar(
        SnackBar(
          backgroundColor: AppTheme.statusSuccess,
          content: Text('${inv.invoiceNo} marked as Audited & Locked.'),
        ),
      );
    } catch (e) {
      if (!mounted) return;
      ScaffoldMessenger.of(context).showSnackBar(
        SnackBar(
          backgroundColor: AppTheme.statusError,
          content: Text(toApiException(e, fallback: 'Audit failed.').message),
        ),
      );
    }
  }

  Future<void> _unlockInvoiceAudit(InvoiceDto inv) async {
    final reason = await showUnlockAuditDialog(
      context,
      documentLabel: inv.invoiceNo,
    );
    if (reason == null || !mounted) return;
    try {
      await ref
          .read(invoiceRepositoryProvider)
          .unlockInvoiceAudit(inv.id, reason);
      _refresh();
      if (!mounted) return;
      ScaffoldMessenger.of(context).showSnackBar(
        SnackBar(
          backgroundColor: AppTheme.statusWarning,
          content: Text('${inv.invoiceNo} audit unlocked.'),
        ),
      );
    } catch (e) {
      if (!mounted) return;
      ScaffoldMessenger.of(context).showSnackBar(
        SnackBar(
          backgroundColor: AppTheme.statusError,
          content: Text(toApiException(e, fallback: 'Unlock failed.').message),
        ),
      );
    }
  }

  Future<void> _renumberInvoice(InvoiceDto inv) async {
    final res = await showRenumberDocumentDialog(
      context,
      currentNumber: inv.invoiceNo,
      label: widget.isPurchase ? 'Purchase Bill' : 'Sales Invoice',
    );
    if (res == null || !mounted) return;
    try {
      final newNo = await ref
          .read(invoiceRepositoryProvider)
          .renumberInvoice(inv.id, res.newNumber, reason: res.reason);
      _refresh();
      if (!mounted) return;
      ScaffoldMessenger.of(context).showSnackBar(
        SnackBar(
          backgroundColor: AppTheme.statusSuccess,
          content: Text('Renumbered ${inv.invoiceNo} -> $newNo'),
        ),
      );
    } catch (e) {
      if (!mounted) return;
      ScaffoldMessenger.of(context).showSnackBar(
        SnackBar(
          backgroundColor: AppTheme.statusError,
          content: Text(
            toApiException(e, fallback: 'Renumber failed.').message,
          ),
        ),
      );
    }
  }

  Future<void> _printInvoice(InvoiceDto inv, InvoicePrintFormat? format) async {
    final full = await _ensureFullInvoice(inv);
    if (!mounted) return;
    final comp = ref.read(companyMasterControllerProvider).company;
    final companyName =
        comp?.companyName ??
        ref.read(authNotifierProvider).activeContext?.company.companyName ??
        'CheckBook ERP';
    final parties = ref.read(partiesListProvider).asData?.value ?? <PartyDto>[];
    final party = parties.where((p) => p.id == full.partyId).firstOrNull;
    final products =
        ref.read(productsListProvider).asData?.value ?? <ProductDto>[];
    final hsnMap = {for (final p in products) p.id: p.hsnCode};
    final unitsPerBoxMap = {for (final p in products) p.id: p.unitsPerBox};
    final mrpMap = {for (final p in products) p.id: p.mrp};
    final tpl = await readCompanyPrintTemplateSafe(ref);

    final previousBalance = await _resolvePreviousBalanceForInvoice(full);

    if (!mounted) return;
    await showInvoicePrintPreviewDialog(
      context: context,
      invoice: full,
      isGstCompany: ref.read(isGstCompanyProvider),
      companyName: companyName,
      companyGstin: comp?.gstNo,
      companyAddress: comp?.address,
      companyState: comp?.stateCode,
      companyPhone: comp?.mobileNo,
      companyEmail: comp?.email,
      companyUpiId: comp?.upiId,
      party: party,
      productHsnById: hsnMap,
      productUnitsPerBoxById: unitsPerBoxMap,
      productMrpById: mrpMap,
      previousBalance: previousBalance,
      initialFormat: format,
      template: tpl,
    );
  }

  Future<double?> _resolvePreviousBalanceForInvoice(InvoiceDto inv) async {
    if (widget.isPurchase || inv.partyId <= 0) return null;
    try {
      final bal = await ref
          .read(partyRepositoryProvider)
          .getPartyBalanceBeforeInvoice(inv.partyId, inv.id);
      return bal.balanceType.toUpperCase() == 'CR'
          ? -bal.closingBalance
          : bal.closingBalance;
    } catch (e) {
      debugPrint(
        '[CheckBook] Failed to fetch historical previous balance for invoice ${inv.id}: $e',
      );
      return null;
    }
  }

  Future<void> _shareInvoiceOnWhatsApp(InvoiceDto inv) async {
    final full = await _ensureFullInvoice(inv);
    if (!mounted) return;
    final comp = ref.read(companyMasterControllerProvider).company;
    final companyName =
        comp?.companyName ??
        ref.read(authNotifierProvider).activeContext?.company.companyName ??
        'CheckBook ERP';
    final parties = ref.read(partiesListProvider).asData?.value ?? <PartyDto>[];
    final party = parties.where((p) => p.id == full.partyId).firstOrNull;

    final previousBalance = await _resolvePreviousBalanceForInvoice(full);

    if (!mounted) return;
    final msg = buildInvoiceWhatsAppMessage(
      companyName: companyName,
      invoiceNo: full.invoiceNo,
      invoiceDate: full.invoiceDate,
      netAmount: full.netAmount,
      previousBalance: previousBalance,
      companyUpiId: comp?.upiId,
    );
    await launchWhatsAppShare(
      context,
      phone: party?.mobileNo ?? '',
      message: msg,
    );
  }

  Future<void> _exportEWayBillJson(InvoiceDto inv) async {
    final auth = ref.read(authNotifierProvider);
    final companyId =
        auth.activeContext?.company.id ?? auth.user?.companyId ?? 1;
    try {
      final file = await ref
          .read(reportRepositoryProvider)
          .exportEWayBillJson(companyId, inv.id);
      final savedUri = await saveExportedFile(
        bytes: file.bytes,
        fileName: file.fileName,
        mimeType: file.mimeType,
        dialogTitle: 'Save NIC e-Way Bill JSON',
      );
      if (!mounted) return;
      ScaffoldMessenger.of(context).showSnackBar(
        SnackBar(
          content: Text(
            savedUri != null
                ? 'Exported e-Way Bill JSON: ${file.fileName}'
                : 'Downloaded e-Way Bill JSON: ${file.fileName}',
          ),
        ),
      );
    } catch (e) {
      if (!mounted) return;
      ScaffoldMessenger.of(context).showSnackBar(
        SnackBar(
          backgroundColor: AppTheme.statusError,
          content: Text(
            toApiException(
              e,
              fallback: 'e-Way Bill JSON export failed.',
            ).message,
          ),
        ),
      );
    }
  }

  Future<void> _generateEInvoice(InvoiceDto inv) async {
    final auth = ref.read(authNotifierProvider);
    final companyId =
        auth.activeContext?.company.id ?? auth.user?.companyId ?? 1;
    try {
      final res = await ref
          .read(invoiceRepositoryProvider)
          .generateEInvoice(companyId, inv.id);
      invalidateAllInvoiceProviders(ref);
      if (!mounted) return;
      ScaffoldMessenger.of(context).showSnackBar(
        SnackBar(
          content: Text(
            'e-Invoice generated for ${inv.invoiceNo} (Ack: ${res.ackNo})',
          ),
        ),
      );
    } catch (e) {
      if (!mounted) return;
      ScaffoldMessenger.of(context).showSnackBar(
        SnackBar(
          backgroundColor: AppTheme.statusError,
          content: Text(
            toApiException(
              e,
              fallback: 'Failed to generate e-Invoice.',
            ).message,
          ),
        ),
      );
    }
  }

  Future<void> _cancelEInvoice(InvoiceDto inv) async {
    if (_cancellingEInvoice) return;
    final irnDisplay = (inv.irn != null && inv.irn!.trim().isNotEmpty)
        ? inv.irn!.trim()
        : '—';
    final confirmed = await showDialog<bool>(
      context: context,
      builder: (ctx) => AlertDialog(
        title: const Row(
          children: [
            Icon(
              Icons.warning_amber_rounded,
              color: AppTheme.statusError,
              size: 22,
            ),
            SizedBox(width: 8),
            Text('Cancel GST e-Invoice (IRN)'),
          ],
        ),
        content: Column(
          mainAxisSize: MainAxisSize.min,
          crossAxisAlignment: CrossAxisAlignment.start,
          children: [
            Text('Invoice No: ${inv.invoiceNo}'),
            const SizedBox(height: 4),
            SelectableText('IRN: $irnDisplay'),
            const SizedBox(height: 12),
            const Text(
              'Warning: Cancelling a GST e-Invoice (IRN) is irreversible and cannot be undone once submitted.',
              style: TextStyle(color: AppTheme.statusError),
            ),
          ],
        ),
        actions: [
          TextButton(
            onPressed: () => Navigator.of(ctx).pop(false),
            child: const Text('Keep IRN'),
          ),
          ElevatedButton(
            style: ElevatedButton.styleFrom(
              backgroundColor: AppTheme.statusError,
              minimumSize: const Size(120, 40),
            ),
            onPressed: () => Navigator.of(ctx).pop(true),
            child: const Text('Cancel IRN'),
          ),
        ],
      ),
    );
    if (confirmed != true || !mounted) return;

    setState(() => _cancellingEInvoice = true);
    final auth = ref.read(authNotifierProvider);
    final companyId =
        auth.activeContext?.company.id ?? auth.user?.companyId ?? 1;
    try {
      await ref
          .read(invoiceRepositoryProvider)
          .cancelEInvoice(companyId, inv.id);
      if (!mounted) return;
      invalidateAllInvoiceProviders(ref);
      ScaffoldMessenger.of(context).showSnackBar(
        SnackBar(content: Text('e-Invoice cancelled for ${inv.invoiceNo}.')),
      );
    } catch (e) {
      if (!mounted) return;
      ScaffoldMessenger.of(context).showSnackBar(
        SnackBar(
          backgroundColor: AppTheme.statusError,
          content: Text(
            toApiException(e, fallback: 'Failed to cancel e-Invoice.').message,
          ),
        ),
      );
    } finally {
      if (mounted) setState(() => _cancellingEInvoice = false);
    }
  }

  Future<void> _cancelInvoice(InvoiceDto inv) async {
    final confirmed = await showDialog<bool>(
      context: context,
      builder: (ctx) => AlertDialog(
        title: const Text('Cancel Invoice'),
        content: Text('Cancel ${inv.invoiceNo}?'),
        actions: [
          TextButton(
            onPressed: () => Navigator.of(ctx).pop(false),
            child: const Text('No'),
          ),
          ElevatedButton(
            style: ElevatedButton.styleFrom(
              backgroundColor: AppTheme.statusError,
              minimumSize: const Size(110, 40),
            ),
            onPressed: () => Navigator.of(ctx).pop(true),
            child: const Text('Cancel Invoice'),
          ),
        ],
      ),
    );
    if (confirmed != true) return;

    try {
      await ref.read(invoiceRepositoryProvider).cancelInvoice(inv.id);
      if (!mounted) return;
      ScaffoldMessenger.of(context)
          .showSnackBar(SnackBar(content: Text('${inv.invoiceNo} cancelled.')));
      _refresh();
    } catch (e) {
      if (!mounted) return;
      ScaffoldMessenger.of(context).showSnackBar(
        SnackBar(
          backgroundColor: AppTheme.statusError,
          content: Text(toApiException(e, fallback: 'Cancel failed.').message),
        ),
      );
    }
  }

  Future<void> _cancelSelectedInvoices(List<InvoiceDto> items) async {
    if (items.isEmpty) return;
    if (items.length == 1) {
      await _cancelInvoice(items.first);
      return;
    }
    final confirmed = await showDialog<bool>(
      context: context,
      builder: (ctx) => AlertDialog(
        title: const Text('Delete / Cancel Invoices'),
        content: Text('Delete ${items.length} selected items?'),
        actions: [
          TextButton(
            onPressed: () => Navigator.of(ctx).pop(false),
            child: const Text('Cancel'),
          ),
          ElevatedButton(
            style: ElevatedButton.styleFrom(
              backgroundColor: AppTheme.statusError,
              minimumSize: const Size(90, 40),
            ),
            onPressed: () => Navigator.of(ctx).pop(true),
            child: const Text('Delete'),
          ),
        ],
      ),
    );
    if (confirmed != true || !mounted) return;

    final statusNotifier = ValueNotifier<String>(
      'Deleting 0 / ${items.length}...',
    );
    BuildContext? progressCtx;
    bool progressDone = false;
    showDialog<void>(
      context: context,
      barrierDismissible: false,
      builder: (ctx) {
        progressCtx = ctx;
        if (progressDone) {
          WidgetsBinding.instance.addPostFrameCallback((_) {
            if (ctx.mounted) Navigator.of(ctx).pop();
          });
        }
        return PopScope(
          canPop: false,
          child: CheckBookProgressDialog(
            title: 'Bulk Delete',
            statusListenable: statusNotifier,
          ),
        );
      },
    );

    int deleted = 0;
    int failed = 0;
    int processed = 0;
    final repo = ref.read(invoiceRepositoryProvider);
    try {
      for (final inv in items) {
        if (inv.isAudited || inv.isCancelled) {
          failed++;
        } else {
          try {
            await repo.cancelInvoice(inv.id);
            _selectedIds.remove(inv.id);
            if (_activeId == inv.id) _activeId = null;
            deleted++;
          } catch (_) {
            failed++;
          }
        }
        processed++;
        statusNotifier.value = 'Deleting $processed / ${items.length}...';
      }
    } finally {
      progressDone = true;
      if (progressCtx != null && progressCtx!.mounted) {
        Navigator.of(progressCtx!).pop();
      }
      statusNotifier.dispose();
    }
    _refresh();
    if (!mounted) return;
    setState(() {});
    final msg = failed == 0
        ? 'Cancelled $deleted selected items.'
        : 'Cancelled $deleted items; $failed skipped (audited, already cancelled, or restricted).';
    ScaffoldMessenger.of(context).showSnackBar(
      SnackBar(
        content: Text(msg),
        backgroundColor: failed == 0
            ? AppTheme.statusSuccess
            : AppTheme.statusWarning,
      ),
    );
  }

  List<List<String>> _invoicePdfRows(List<InvoiceDto> items) => [
    for (final inv in items)
      [
        inv.invoiceNo,
        SmartDateParser.formatDdMmYyyy(inv.invoiceDate),
        inv.partyName,
        'Rs. ${(inv.grossAmount - inv.discountAmount).toStringAsFixed(2)}',
        'Rs. ${inv.taxAmount.toStringAsFixed(2)}',
        'Rs. ${inv.netAmount.toStringAsFixed(2)}',
        inv.isCancelled ? 'Cancelled' : 'Active',
      ],
  ];

  List<String> _invoiceFooterRow(List<InvoiceDto> items) {
    final taxable = items.fold<double>(
      0,
      (s, inv) => s + (inv.grossAmount - inv.discountAmount),
    );
    final gst = items.fold<double>(0, (s, inv) => s + inv.taxAmount);
    final net = items.fold<double>(0, (s, inv) => s + inv.netAmount);
    return [
      'Grand Total (${items.length})',
      '',
      '',
      'Rs. ${taxable.toStringAsFixed(2)}',
      'Rs. ${gst.toStringAsFixed(2)}',
      'Rs. ${net.toStringAsFixed(2)}',
      '',
    ];
  }

  Future<void> _printSelectedInvoices(List<InvoiceDto> items) async {
    final comp = ref.read(companyMasterControllerProvider).company;
    final companyName =
        comp?.companyName ??
        ref.read(authNotifierProvider).activeContext?.company.companyName;
    await printSummaryTablePdf(
      fileName: '${_activeInvoiceType}_Summary.pdf',
      title: '$_title Summary',
      companyName: companyName,
      headers: [
        'Invoice No',
        'Date',
        widget.isPurchase ? 'Supplier' : 'Customer',
        'Taxable',
        'GST',
        'Net Amount',
        'Status',
      ],
      numericColumns: const [false, false, false, true, true, true, false],
      rows: _invoicePdfRows(items),
      footerRow: _invoiceFooterRow(items),
    );
  }

  Future<void> _shareSelectedInvoices(List<InvoiceDto> items) async {
    final comp = ref.read(companyMasterControllerProvider).company;
    final companyName =
        comp?.companyName ??
        ref.read(authNotifierProvider).activeContext?.company.companyName;
    await shareSummaryTablePdf(
      fileName: '${_activeInvoiceType}_Summary.pdf',
      title: '$_title Summary',
      companyName: companyName,
      headers: [
        'Invoice No',
        'Date',
        widget.isPurchase ? 'Supplier' : 'Customer',
        'Taxable',
        'GST',
        'Net Amount',
        'Status',
      ],
      numericColumns: const [false, false, false, true, true, true, false],
      rows: _invoicePdfRows(items),
      footerRow: _invoiceFooterRow(items),
    );
  }

  Future<void> _openBulkImportDialog() async {
    final imported = await showPurchaseBulkImportDialog(
      context,
      isPurchase: widget.isPurchase,
    );
    if (imported == true && mounted) {
      _refresh();
    }
  }

  void _recomputeMemoIfNeeded({
    required List<InvoiceDto> firstPageInvoices,
    required List<InvoiceDto> extraItems,
    required bool isGstCompany,
  }) {
    final activeType = _activeInvoiceType;
    if (identical(_memoFirstPage, firstPageInvoices) &&
        identical(_memoExtraItems, extraItems) &&
        _memoActiveType == activeType &&
        _memoFromDate == _fromDate &&
        _memoToDate == _toDate &&
        _memoSortCol == _sortColumnIndex &&
        _memoSortAsc == _sortAscending &&
        _memoIsGst == isGstCompany) {
      return;
    }

    final seenIds = <int>{};
    final allInvoices = <InvoiceDto>[
      for (final inv in firstPageInvoices)
        if (seenIds.add(inv.id)) inv,
      for (final inv in extraItems)
        if (seenIds.add(inv.id)) inv,
    ];

    final rawFiltered = allInvoices.where((inv) {
      if (inv.isCancelled) return false;
      if (inv.invoiceType.toLowerCase() != activeType.toLowerCase()) {
        return false;
      }
      return TableDateRangeBar.matchesRange(
        inv.invoiceDate,
        _fromDate,
        _toDate,
      );
    });

    final sortKinds = <_InvoiceSortKind>[
      _InvoiceSortKind.invoiceNo,
      if (widget.isPurchase) _InvoiceSortKind.docNo,
      _InvoiceSortKind.date,
      _InvoiceSortKind.party,
      _InvoiceSortKind.taxable,
      if (isGstCompany) _InvoiceSortKind.gst,
      _InvoiceSortKind.net,
      _InvoiceSortKind.status,
      _InvoiceSortKind.audit,
    ];
    final safeCol = _sortColumnIndex.clamp(0, sortKinds.length - 1);
    final sortKind = sortKinds[safeCol];

    final sorted = TableSortHelper.sortedList<InvoiceDto>(
      rawFiltered,
      ascending: _sortAscending,
      compare: (a, b) => switch (sortKind) {
        _InvoiceSortKind.invoiceNo =>
          TableSortHelper.compareStrings(a.invoiceNo, b.invoiceNo),
        _InvoiceSortKind.docNo => TableSortHelper.compareStrings(
          a.documentNo ?? '',
          b.documentNo ?? '',
        ),
        _InvoiceSortKind.date =>
          TableSortHelper.compareDates(a.invoiceDate, b.invoiceDate),
        _InvoiceSortKind.party =>
          TableSortHelper.compareStrings(a.partyName, b.partyName),
        _InvoiceSortKind.taxable =>
          TableSortHelper.compareNums(a.grossAmount, b.grossAmount),
        _InvoiceSortKind.gst =>
          TableSortHelper.compareNums(a.taxAmount, b.taxAmount),
        _InvoiceSortKind.net =>
          TableSortHelper.compareNums(a.netAmount, b.netAmount),
        _InvoiceSortKind.status =>
          TableSortHelper.compareBools(a.isCancelled, b.isCancelled),
        _InvoiceSortKind.audit =>
          TableSortHelper.compareBools(a.isAudited, b.isAudited),
      },
    );

    double sumTaxable = 0;
    double sumGst = 0;
    double sumNet = 0;
    for (final inv in sorted) {
      sumTaxable += inv.grossAmount - inv.discountAmount;
      sumGst += inv.taxAmount;
      sumNet += inv.netAmount;
    }

    _memoFirstPage = firstPageInvoices;
    _memoExtraItems = extraItems;
    _memoActiveType = activeType;
    _memoFromDate = _fromDate;
    _memoToDate = _toDate;
    _memoSortCol = _sortColumnIndex;
    _memoSortAsc = _sortAscending;
    _memoIsGst = isGstCompany;
    _memoAllInvoices = allInvoices;
    _memoFiltered = sorted;
    _memoSumTaxable = sumTaxable;
    _memoSumGst = sumGst;
    _memoSumNet = sumNet;
  }

  @override
  Widget build(BuildContext context) {
    final isGstCompany = ref.watch(isGstCompanyProvider);
    final activeType = _activeInvoiceType;
    final invoicesAsync = ref.watch(invoicesByTypeProvider(activeType));
    final pagination = ref.watch(typedInvoicePaginationProvider(activeType));
    final firstPageInvoices =
        invoicesAsync.asData?.value ?? const <InvoiceDto>[];
    _recomputeMemoIfNeeded(
      firstPageInvoices: firstPageInvoices,
      extraItems: pagination.extraItems,
      isGstCompany: isGstCompany,
    );
    final allInvoices = _memoAllInvoices;
    final currentFiltered = _memoFiltered;
    final totalBillsCount = pagination.totalCount > allInvoices.length
        ? pagination.totalCount
        : allInvoices.length;

    _lastFiltered = currentFiltered;

    return Padding(
      padding: const EdgeInsets.fromLTRB(16, 8, 16, 16),
      child: Column(
        crossAxisAlignment: CrossAxisAlignment.stretch,
        children: [
          CompactScreenHeader(
            title: ref.watch(appStringsProvider).navLabel(_title),
            subtitle: widget.isPurchase
                ? 'Manage supplier purchase bills, batches & inward stock.'
                : 'Manage customer sales invoices, GST & outward stock.',
            isCompactDensity: ref.watch(uiPreferencesProvider).isCompactDensity,
            actions: (_selectedSubTab != 2 && _selectedSubTab != 3)
                ? [
                    if (!widget.isPurchase)
                      OutlinedButton.icon(
                        onPressed: () => showRecurringInvoicesDialog(context),
                        icon: const Icon(
                          PhosphorIconsRegular.arrowsClockwise,
                          size: 16,
                        ),
                        label: const Text('Recurring'),
                      ),
                    ShortcutTooltip.fromId(
                      shortcutId: 'list.refresh',
                      fallbackLabel: 'Refresh',
                      child: OutlinedButton.icon(
                        onPressed: _refresh,
                        icon: const Icon(Icons.refresh, size: 16),
                        label: Text(ref.watch(appStringsProvider).refresh),
                      ),
                    ),
                    ShortcutTooltip.fromId(
                      shortcutId: 'list.bulk_import',
                      fallbackLabel: 'Bulk Import',
                      child: OutlinedButton.icon(
                        onPressed: _openBulkImportDialog,
                        icon: const Icon(Icons.upload_file_outlined, size: 16),
                        label: const Text('Bulk Import'),
                      ),
                    ),
                    ShortcutTooltip.fromId(
                      shortcutId: 'list.new',
                      fallbackLabel: _newLabel,
                      child: ElevatedButton.icon(
                        onPressed: _openCreateDialog,
                        icon: const Icon(Icons.add, size: 17),
                        label: Text(
                          ref.watch(appStringsProvider).navLabel(_newLabel),
                        ),
                      ),
                    ),
                  ]
                : const [],
          ),
          const SizedBox(height: 8),
          SingleChildScrollView(
            scrollDirection: Axis.horizontal,
            child: SegmentedButton<int>(
              segments: widget.isPurchase
                  ? [
                      ButtonSegment(
                        value: 0,
                        label: Text(
                          ref.watch(appStringsProvider).purchaseInvoice,
                        ),
                      ),
                      ButtonSegment(
                        value: 1,
                        label: Text(
                          ref.watch(appStringsProvider).purchaseReturn,
                        ),
                      ),
                      const ButtonSegment(
                        value: 2,
                        label: Text('Purchase Orders & GRN'),
                      ),
                    ]
                  : [
                      ButtonSegment(
                        value: 0,
                        label: Text(ref.watch(appStringsProvider).salesInvoice),
                      ),
                      ButtonSegment(
                        value: 1,
                        label: Text(ref.watch(appStringsProvider).salesReturn),
                      ),
                      const ButtonSegment(
                        value: 2,
                        label: Text('Orders & Challans'),
                      ),
                      const ButtonSegment(value: 3, label: Text('Counter POS')),
                    ],
              selected: {_selectedSubTab},
              onSelectionChanged: (v) => setState(() {
                _selectedSubTab = v.first;
                _typeToFind.clear();
                _nav.reset();
              }),
            ),
          ),
          const SizedBox(height: 10),
          if (_selectedSubTab == 3 && !widget.isPurchase)
            Expanded(
              child: SingleChildScrollView(
                child: PosCounterTab(
                  isActiveTab: widget.isActiveTab && _selectedSubTab == 3,
                ),
              ),
            )
          else if (_selectedSubTab == 2)
            Expanded(
              child: SingleChildScrollView(
                child: TradeOrdersTab(isPurchase: widget.isPurchase),
              ),
            )
          else ...[
            Builder(
              builder: (context) {
                final selectedIdx = _nav.clampedIndex(currentFiltered.length);
                final checkedItems = currentFiltered
                    .where((inv) => _selectedIds.contains(inv.id))
                    .toList();
                final cursorItem = _activeId != null
                    ? currentFiltered
                          .where((inv) => inv.id == _activeId)
                          .firstOrNull
                    : (currentFiltered.isNotEmpty
                          ? currentFiltered[selectedIdx]
                          : null);
                final editTarget =
                    cursorItem ??
                    (checkedItems.isNotEmpty ? checkedItems.first : null);
                final editTargetIdx = editTarget != null
                    ? currentFiltered.indexWhere((i) => i.id == editTarget.id)
                    : selectedIdx;
                final actionItems = checkedItems.isNotEmpty
                    ? checkedItems
                    : (editTarget != null ? [editTarget] : <InvoiceDto>[]);
                final isAdmin = AuditPermissionHelper.isAdminOrSuperAdmin(
                  ref.watch(authNotifierProvider).user?.role,
                );

                return ListActionToolbar(
                  selectedCount: checkedItems.length,
                  selectedSummary: checkedItems.length == 1
                      ? checkedItems.first.invoiceNo
                      : (checkedItems.isEmpty ? editTarget?.invoiceNo : null),
                  actions: [
                    ListToolbarAction(
                      icon: Icons.visibility_outlined,
                      label: 'View',
                      tooltip: 'View Bill Details (Enter)',
                      onPressed: editTarget == null
                          ? null
                          : () => _openViewDialog(
                              editTarget,
                              currentFiltered,
                              editTargetIdx,
                            ),
                    ),
                    ListToolbarAction(
                      icon: Icons.edit_outlined,
                      label: 'Edit',
                      color: AppTheme.primaryBlue,
                      tooltip: editTarget == null
                          ? 'Edit Invoice'
                          : (editTarget.isAudited
                                ? 'Locked: Audited by ${editTarget.auditedBy ?? 'Auditor'}'
                                : 'Edit Invoice (F2)'),
                      onPressed: (editTarget == null || editTarget.isAudited)
                          ? null
                          : () => _openEditDialog(
                              editTarget,
                              currentFiltered,
                              editTargetIdx,
                            ),
                    ),
                    if (isAdmin)
                      ListToolbarAction(
                        icon: Icons.drive_file_rename_outline,
                        label: 'Renumber',
                        tooltip: 'Renumber Invoice (Admin)',
                        onPressed: (editTarget == null || editTarget.isAudited)
                            ? null
                            : () => _renumberInvoice(editTarget),
                      ),
                    ListToolbarAction(
                      icon: Icons.print_outlined,
                      label: 'Print PDF',
                      tooltip: 'Print A4 PDF (Alt+Shift+P)',
                      onPressed: actionItems.isEmpty
                          ? null
                          : () => actionItems.length == 1
                                ? _printInvoice(
                                    actionItems.first,
                                    InvoicePrintFormat.a4,
                                  )
                                : _printSelectedInvoices(actionItems),
                    ),
                    ListToolbarAction(
                      icon: Icons.attach_file,
                      label: 'Attachments',
                      onPressed: editTarget == null
                          ? null
                          : () => showAttachmentsDialog(
                              context,
                              entityType: 'Invoice',
                              entityId: editTarget.id,
                              title: 'Attachments — ${editTarget.invoiceNo}',
                            ),
                    ),
                    if (isGstCompany && !widget.isPurchase)
                      ListToolbarAction(
                        icon: Icons.qr_code_2,
                        label:
                            (editTarget != null &&
                                editTarget.eInvoiceStatus == 'Generated' &&
                                (editTarget.irn ?? '').isNotEmpty)
                            ? 'Cancel IRN'
                            : 'e-Invoice',
                        onPressed: editTarget == null
                            ? null
                            : () {
                                if (editTarget.eInvoiceStatus == 'Generated' &&
                                    (editTarget.irn ?? '').isNotEmpty) {
                                  _cancelEInvoice(editTarget);
                                } else {
                                  _generateEInvoice(editTarget);
                                }
                              },
                      ),
                    if (isGstCompany && !widget.isPurchase)
                      ListToolbarAction(
                        icon: Icons.local_shipping_outlined,
                        label: 'e-Way JSON',
                        onPressed: editTarget == null
                            ? null
                            : () => _exportEWayBillJson(editTarget),
                      ),
                    ListToolbarAction(
                      icon: Icons.share_outlined,
                      label: (!widget.isPurchase && actionItems.length <= 1)
                          ? 'WhatsApp'
                          : 'Share',
                      color: AppTheme.statusSuccess,
                      onPressed: actionItems.isEmpty
                          ? null
                          : () =>
                                (!widget.isPurchase && actionItems.length == 1)
                                ? _shareInvoiceOnWhatsApp(actionItems.first)
                                : _shareSelectedInvoices(actionItems),
                    ),
                    ListToolbarAction(
                      icon: Icons.delete_outline,
                      label: 'Cancel / Delete',
                      isDestructive: true,
                      tooltip:
                          (actionItems.length == 1 &&
                              actionItems.first.isAudited)
                          ? 'Locked: Audited'
                          : 'Cancel / Delete (Del)',
                      onPressed:
                          (actionItems.isEmpty ||
                              (actionItems.length == 1 &&
                                  actionItems.first.isAudited))
                          ? null
                          : () => _cancelSelectedInvoices(actionItems),
                    ),
                  ],
                  trailingWidgets: [
                    ReportExportMenu(
                      enabled: currentFiltered.isNotEmpty,
                      onBuildData: () {
                        final exportItems = checkedItems.isNotEmpty
                            ? checkedItems
                            : currentFiltered;
                        final comp =
                            ref.read(companyMasterControllerProvider).company;
                        final companyName =
                            comp?.companyName ??
                            ref
                                .read(authNotifierProvider)
                                .activeContext
                                ?.company
                                .companyName;
                        return TabularExportData(
                          fileBaseName: '${_activeInvoiceType}_Register',
                          title: '$_title Register',
                          companyName: companyName,
                          subtitle: (_fromDate != null || _toDate != null)
                              ? 'Period: ${_fromDate != null ? SmartDateParser.formatDdMmYyyy(_fromDate!) : '...'} to ${_toDate != null ? SmartDateParser.formatDdMmYyyy(_toDate!) : '...'}'
                              : null,
                          headers: [
                            'Invoice No',
                            'Date',
                            widget.isPurchase ? 'Supplier' : 'Customer',
                            'Taxable',
                            'GST',
                            'Net Amount',
                            'Status',
                          ],
                          numericColumns: const [
                            false,
                            false,
                            false,
                            true,
                            true,
                            true,
                            false,
                          ],
                          rows: _invoicePdfRows(exportItems),
                          footerRow: _invoiceFooterRow(exportItems),
                        );
                      },
                    ),
                    TypeToFindChip(
                      controller: _typeToFind,
                      onClear: () => _typeToFind.clear(
                        onStateChanged: () {
                          if (mounted) setState(() {});
                        },
                      ),
                    ),
                    TableDateRangeBar(
                      fromDate: _fromDate,
                      toDate: _toDate,
                      onFromChanged: (d) => setState(() {
                        _fromDate = d;
                        _nav.reset();
                      }),
                      onToChanged: (d) => setState(() {
                        _toDate = d;
                        _nav.reset();
                      }),
                      onClear: () => setState(() {
                        _fromDate = null;
                        _toDate = null;
                        _nav.reset();
                      }),
                    ),
                  ],
                );
              },
            ),
            const SizedBox(height: 10),
            Expanded(
              child: invoicesAsync.when(
                data: (_) {
                  final filtered = currentFiltered;

                  if (filtered.isEmpty) {
                    return Column(
                      crossAxisAlignment: CrossAxisAlignment.stretch,
                      children: [
                        Card(
                          child: Padding(
                            padding: const EdgeInsets.all(40),
                            child: Center(
                              child: Column(
                                mainAxisSize: MainAxisSize.min,
                                children: [
                                  Icon(
                                    widget.isPurchase
                                        ? PhosphorIconsRegular.shoppingCart
                                        : PhosphorIconsRegular.receipt,
                                    size: 40,
                                    color: AppTheme.textMuted,
                                  ),
                                  const SizedBox(height: 12),
                                  Text(
                                    'No ${_title.toLowerCase()} recorded for this filter.',
                                    style: Theme.of(context)
                                        .textTheme
                                        .titleMedium,
                                  ),
                                ],
                              ),
                            ),
                          ),
                        ),
                        if (pagination.hasMore) ...[
                          const SizedBox(height: 10),
                          Align(
                            alignment: Alignment.centerRight,
                            child: OutlinedButton.icon(
                              onPressed: pagination.isLoadingMore
                                  ? null
                                  : () => ref
                                        .read(
                                          typedInvoicePaginationProvider(
                                            activeType,
                                          ).notifier,
                                        )
                                        .loadNextPage(),
                              icon: const Icon(Icons.expand_more, size: 16),
                              label: Text(
                                pagination.isLoadingMore
                                    ? 'Loading...'
                                    : 'Load More (${allInvoices.length} of $totalBillsCount)',
                              ),
                            ),
                          ),
                        ],
                      ],
                    );
                  }

                  void onSort(int col, bool asc) {
                    setState(() {
                      _sortColumnIndex = col;
                      _sortAscending = asc;
                      _nav.reset();
                    });
                  }

                  final sumTaxable = _memoSumTaxable;
                  final sumGst = _memoSumGst;
                  final sumNet = _memoSumNet;
                  final selectedNavIdx = _nav.clampedIndex(filtered.length);
                  final currentUser = ref.watch(authNotifierProvider).user;

                  return Column(
                    crossAxisAlignment: CrossAxisAlignment.stretch,
                    children: [
                      Expanded(
                        child: Card(
                          clipBehavior: Clip.antiAlias,
                          child: Column(
                            crossAxisAlignment: CrossAxisAlignment.stretch,
                            children: [
                              Expanded(
                                child: VirtualizedDataTable(
                                  sortColumnIndex: _sortColumnIndex,
                                  sortAscending: _sortAscending,
                                  onSort: onSort,
                                  showCheckboxColumn: true,
                                  activeIndex: selectedNavIdx,
                                  onSelectAll: (selectAll) {
                                    setState(() {
                                      if (selectAll == true) {
                                        _selectedIds.addAll(
                                          filtered.map((inv) => inv.id),
                                        );
                                        if (_activeId == null &&
                                            filtered.isNotEmpty) {
                                          _activeId = filtered.first.id;
                                        }
                                      } else {
                                        _selectedIds.removeAll(
                                          filtered.map((inv) => inv.id),
                                        );
                                      }
                                    });
                                  },
                                  isRowChecked: (idx) =>
                                      _selectedIds.contains(filtered[idx].id),
                                  onRowCheckChanged: (idx, checked) {
                                    final inv = filtered[idx];
                                    setState(() {
                                      _activeId = inv.id;
                                      _nav.setSelectedIndex(
                                        idx,
                                        itemCount: filtered.length,
                                        scroll: false,
                                      );
                                      if (checked == true) {
                                        _selectedIds.add(inv.id);
                                      } else {
                                        _selectedIds.remove(inv.id);
                                      }
                                    });
                                  },
                                  isRowSelected: (idx) {
                                    final inv = filtered[idx];
                                    final isChecked =
                                        _selectedIds.contains(inv.id);
                                    final isCursor = _activeId != null
                                        ? inv.id == _activeId
                                        : idx == selectedNavIdx;
                                    return isChecked || isCursor;
                                  },
                                  onRowTap: (idx) {
                                    final inv = filtered[idx];
                                    final isDouble = _nav.registerTap(
                                      idx,
                                      itemCount: filtered.length,
                                      scroll: false,
                                    );
                                    final willCheck =
                                        !_selectedIds.contains(inv.id);
                                    setState(() {
                                      _activeId = inv.id;
                                      if (willCheck) {
                                        _selectedIds.add(inv.id);
                                      } else {
                                        _selectedIds.remove(inv.id);
                                      }
                                    });
                                    if (isDouble) {
                                      _openViewDialog(inv, filtered, idx);
                                    }
                                  },
                                  columns: [
                                    const VirtualizedColumn(
                                      label: Text('Invoice No'),
                                      minWidth: 145,
                                      flex: 2,
                                      sortable: true,
                                    ),
                                    if (widget.isPurchase)
                                      const VirtualizedColumn(
                                        label: Text('Doc No.'),
                                        width: 110,
                                        sortable: true,
                                      ),
                                    const VirtualizedColumn(
                                      label: Text('Date'),
                                      width: 96,
                                      sortable: true,
                                    ),
                                    VirtualizedColumn(
                                      label: Text(
                                        widget.isPurchase
                                            ? 'Supplier'
                                            : 'Customer',
                                      ),
                                      minWidth: 170,
                                      flex: 3,
                                      sortable: true,
                                    ),
                                    VirtualizedColumn(
                                      label: Text(
                                        isGstCompany ? 'Taxable' : 'Sub Total',
                                      ),
                                      width: 112,
                                      numeric: true,
                                      sortable: true,
                                    ),
                                    if (isGstCompany)
                                      const VirtualizedColumn(
                                        label: Text('GST'),
                                        width: 96,
                                        numeric: true,
                                        sortable: true,
                                      ),
                                    const VirtualizedColumn(
                                      label: Text('Net Amount'),
                                      width: 118,
                                      numeric: true,
                                      sortable: true,
                                    ),
                                    const VirtualizedColumn(
                                      label: Text('Status'),
                                      width: 82,
                                      sortable: true,
                                    ),
                                    const VirtualizedColumn(
                                      label: Text('Audit'),
                                      width: 180,
                                      sortable: true,
                                    ),
                                  ],
                                  itemCount: filtered.length,
                                  rowBuilder: (context, idx) {
                                    final inv = filtered[idx];
                                    final isChecked =
                                        _selectedIds.contains(inv.id);
                                    final isCursor = _activeId != null
                                        ? inv.id == _activeId
                                        : idx == selectedNavIdx;
                                    final dateStr =
                                        SmartDateParser.formatDdMmYyyy(
                                          inv.invoiceDate,
                                        );
                                    final hasIrn =
                                        isGstCompany &&
                                        inv.irn != null &&
                                        inv.irn!.isNotEmpty;
                                    final hasFlags =
                                        isGstCompany &&
                                        (inv.isReverseCharge ||
                                            inv.isExportLut);

                                    return [
                                      KeyboardRowLeadCell(
                                        rowKey: _nav.keyForRow(idx),
                                        isSelected: isCursor || isChecked,
                                        child: Column(
                                          mainAxisSize: MainAxisSize.min,
                                          mainAxisAlignment:
                                              MainAxisAlignment.center,
                                          crossAxisAlignment:
                                              CrossAxisAlignment.start,
                                          children: [
                                            Text(
                                              inv.invoiceNo,
                                              maxLines: 1,
                                              overflow: TextOverflow.ellipsis,
                                              style: const TextStyle(
                                                fontWeight: FontWeight.w600,
                                                fontSize: 13,
                                              ),
                                            ),
                                            if (hasIrn || hasFlags)
                                              Row(
                                                mainAxisSize: MainAxisSize.min,
                                                children: [
                                                  if (hasIrn)
                                                    Container(
                                                      padding:
                                                          const EdgeInsets.symmetric(
                                                            horizontal: 5,
                                                            vertical: 0,
                                                          ),
                                                      decoration: BoxDecoration(
                                                        color:
                                                            (inv.eInvoiceStatus ==
                                                                        'Cancelled'
                                                                    ? AppTheme
                                                                          .statusError
                                                                    : AppTheme
                                                                          .statusSuccess)
                                                                .withAlpha(24),
                                                        borderRadius:
                                                            BorderRadius.circular(
                                                              4,
                                                            ),
                                                      ),
                                                      child: Text(
                                                        'IRN: ${inv.eInvoiceStatus ?? 'Generated'}',
                                                        style: TextStyle(
                                                          fontSize: 9.5,
                                                          height: 1.2,
                                                          fontWeight:
                                                              FontWeight.w700,
                                                          color:
                                                              inv.eInvoiceStatus ==
                                                                  'Cancelled'
                                                              ? AppTheme
                                                                    .statusError
                                                              : AppTheme
                                                                    .statusSuccess,
                                                        ),
                                                      ),
                                                    ),
                                                  if (hasIrn && hasFlags)
                                                    const SizedBox(width: 4),
                                                  if (hasFlags)
                                                    Text(
                                                      [
                                                        if (inv.isReverseCharge)
                                                          'RCM',
                                                        if (inv.isExportLut)
                                                          'LUT',
                                                      ].join(' • '),
                                                      style: const TextStyle(
                                                        fontSize: 9.5,
                                                        height: 1.2,
                                                        fontWeight:
                                                            FontWeight.w600,
                                                        color:
                                                            AppTheme.primaryBlue,
                                                      ),
                                                    ),
                                                ],
                                              ),
                                          ],
                                        ),
                                      ),
                                      if (widget.isPurchase)
                                        Text(
                                          inv.documentNo?.isNotEmpty == true
                                              ? inv.documentNo!
                                              : '-',
                                          maxLines: 1,
                                          overflow: TextOverflow.ellipsis,
                                        ),
                                      Text(dateStr),
                                      Text(
                                        inv.partyName,
                                        maxLines: 1,
                                        overflow: TextOverflow.ellipsis,
                                      ),
                                      Text(
                                        '₹${(isGstCompany ? inv.grossAmount : inv.grossAmount - inv.discountAmount).toStringAsFixed(2)}',
                                      ),
                                      if (isGstCompany)
                                        Text(
                                          '₹${inv.taxAmount.toStringAsFixed(2)}',
                                        ),
                                      Text(
                                        '₹${inv.netAmount.toStringAsFixed(2)}',
                                        style: const TextStyle(
                                          fontWeight: FontWeight.w600,
                                        ),
                                      ),
                                      Text(
                                        inv.isCancelled ? 'Cancelled' : 'Posted',
                                        style: TextStyle(
                                          fontWeight: FontWeight.w600,
                                          color: inv.isCancelled
                                              ? AppTheme.statusError
                                              : AppTheme.statusSuccess,
                                        ),
                                      ),
                                      AuditTickCell(
                                        isAudited: inv.isAudited,
                                        auditedBy: inv.auditedBy,
                                        auditedAt: inv.auditedAt,
                                        lastAuditUnlockReason:
                                            inv.lastAuditUnlockReason,
                                        requiresReAudit: inv.requiresReAudit,
                                        createdBy: inv.createdBy,
                                        userRole: currentUser?.role,
                                        currentUsername: currentUser?.userName,
                                        disabled: inv.isCancelled,
                                        onAudit: () => _auditInvoice(inv),
                                        onUnlock: () =>
                                            _unlockInvoiceAudit(inv),
                                      ),
                                    ];
                                  },
                                ),
                              ),
                              ReportGrandTotalBar(
                                title:
                                    'Grand Total (${filtered.length} Bills)',
                                metrics: [
                                  ReportTotalMetric(
                                    label:
                                        isGstCompany ? 'Taxable' : 'Sub Total',
                                    value: formatInr(sumTaxable),
                                  ),
                                  if (isGstCompany)
                                    ReportTotalMetric(
                                      label: 'GST',
                                      value: formatInr(sumGst),
                                    ),
                                  ReportTotalMetric(
                                    label: 'Grand Net Total',
                                    value: formatInr(sumNet),
                                    emphasized: true,
                                  ),
                                ],
                              ),
                            ],
                          ),
                        ),
                      ),
                      const SizedBox(height: 10),
                      SizedBox(
                        width: double.infinity,
                        child: Wrap(
                          alignment: WrapAlignment.spaceBetween,
                          crossAxisAlignment: WrapCrossAlignment.center,
                          spacing: 12,
                          runSpacing: 8,
                          children: [
                            Text(
                              'Showing ${allInvoices.length} of $totalBillsCount bills (${currentFiltered.length} in current view)',
                              style: const TextStyle(
                                fontSize: 12,
                                color: AppTheme.textSecondary,
                              ),
                            ),
                            if (pagination.hasMore)
                              Wrap(
                                spacing: 8,
                                runSpacing: 6,
                                crossAxisAlignment: WrapCrossAlignment.center,
                                children: [
                                  if (pagination.loadMoreError != null)
                                    const Text(
                                      'Load failed — retry',
                                      style: TextStyle(
                                        fontSize: 12,
                                        color: AppTheme.statusError,
                                      ),
                                    ),
                                  OutlinedButton.icon(
                                    onPressed: pagination.isLoadingMore
                                        ? null
                                        : () => ref
                                              .read(
                                                typedInvoicePaginationProvider(
                                                  activeType,
                                                ).notifier,
                                              )
                                              .loadNextPage(),
                                    icon: pagination.isLoadingMore
                                        ? const SizedBox(
                                            width: 14,
                                            height: 14,
                                            child: CircularProgressIndicator(
                                              strokeWidth: 2,
                                            ),
                                          )
                                        : const Icon(
                                            Icons.expand_more,
                                            size: 16,
                                          ),
                                    label: Text(
                                      pagination.isLoadingMore
                                          ? 'Loading...'
                                          : 'Load More',
                                    ),
                                  ),
                                ],
                              ),
                          ],
                        ),
                      ),
                    ],
                  );
                },
                loading: () => Card(
                  child: CheckBookLoadingView(
                    message: 'Loading ${_title.toLowerCase()}...',
                  ),
                ),
                error: (err, _) => Card(
                  child: Padding(
                    padding: const EdgeInsets.all(20),
                    child: Row(
                      children: [
                        const Icon(
                          Icons.error_outline,
                          color: AppTheme.statusError,
                        ),
                        const SizedBox(width: 12),
                        Expanded(child: Text('Failed to load $_title: $err')),
                        TextButton(
                          onPressed: _refresh,
                          child: const Text('Retry'),
                        ),
                      ],
                    ),
                  ),
                ),
              ),
            ),
          ],
        ],
      ),
    );
  }
}

enum _InvoiceSortKind {
  invoiceNo,
  docNo,
  date,
  party,
  taxable,
  gst,
  net,
  status,
  audit,
}

/// Returns `true` when [target] is the latest non-cancelled invoice for its
/// party and type among [loadedInvoices]. Used to avoid printing/sharing a
/// misleading live "Previous Balance" on older historical invoices.
bool isLatestNonCancelledPartyInvoice(
  InvoiceDto target,
  Iterable<InvoiceDto> loadedInvoices,
) {
  if (target.partyId <= 0) return false;
  final targetType = target.invoiceType.toLowerCase();
  final targetDay = DateTime(
    target.invoiceDate.year,
    target.invoiceDate.month,
    target.invoiceDate.day,
  );
  for (final other in loadedInvoices) {
    if (other.id == target.id) continue;
    if (other.isCancelled) continue;
    if (other.partyId != target.partyId) continue;
    if (other.invoiceType.toLowerCase() != targetType) continue;
    final otherDay = DateTime(
      other.invoiceDate.year,
      other.invoiceDate.month,
      other.invoiceDate.day,
    );
    if (otherDay.isAfter(targetDay)) return false;
    if (otherDay.isAtSameMomentAs(targetDay) && other.id > target.id) {
      return false;
    }
  }
  return true;
}
