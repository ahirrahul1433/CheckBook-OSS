import 'dart:async';
import 'dart:math' as math;
import 'package:flutter/services.dart';
import 'package:flutter_riverpod/flutter_riverpod.dart';
import 'package:material_ui/material_ui.dart';
import 'package:phosphoricons_flutter/phosphoricons_flutter.dart';
import 'package:printing/printing.dart';
import '../../../app/theme/theme.dart';
import '../../../core/l10n/app_strings.dart';
import '../../../core/shortcuts/app_shortcuts.dart';
import '../../../core/shortcuts/keyboard_list_navigator.dart';
import '../../../core/shortcuts/type_to_find_controller.dart';
import '../../../core/storage/draft_autosave_storage.dart';
import '../../../core/storage/ui_preferences_storage.dart';
import '../../../core/utils/inr_format.dart';
import '../../../core/utils/list_pdf_helper.dart';
import '../../../core/utils/table_sort_helper.dart';
import '../../../core/utils/tabular_export_helper.dart';
import '../../../core/widgets/attachments_dialog.dart';
import '../../../core/widgets/audit_tick_widgets.dart';
import '../../../core/widgets/checkbook_loading.dart';
import '../../../core/widgets/compact_screen_header.dart';
import '../../../core/widgets/confirm_discard_dialog.dart';
import '../../../core/widgets/draft_recovery_banner.dart';
import '../../../core/widgets/dual_axis_scroll_view.dart';
import '../../../core/widgets/list_action_toolbar.dart';
import '../../../core/widgets/searchable_entity_dropdown.dart';
import '../../../core/widgets/smart_date_field.dart';
import '../../../core/widgets/table_date_range_bar.dart';
import '../../../core/widgets/virtualized_data_table.dart';
import '../../auth/presentation/auth_notifier.dart';
import '../../company/presentation/company_master_controller.dart';
import '../../dashboard/presentation/dashboard_controller.dart';
import '../../import/presentation/voucher_bulk_import_dialog.dart';
import '../../parties/domain/party_models.dart';
import '../../parties/presentation/party_providers.dart';
import '../../parties/presentation/quick_add_account_dialog.dart';
import '../../parties/presentation/widgets/party_closing_balance_chip.dart';
import '../../printing/canvas_designer/canvas_pdf_renderer.dart';
import '../../reports/presentation/report_providers.dart';
import '../../settings/data/settings_repository.dart';
import '../data/voucher_repository.dart';
import '../domain/cash_bank_filter.dart';
import '../domain/voucher_models.dart';
import 'bank_statement_recon_section.dart';
import 'voucher_providers.dart';
import 'smart_entry_dialog.dart';

part 'parts/voucher_form_workspace.dart';
part 'parts/voucher_quick_register_tab.dart';

enum VoucherScreenMode {
  payments,
  receipts,
  creditNotes,
  debitNotes,
  journalContra,
  reconciliation,
  quickRegister,
}

Future<bool?> showCreateVoucherDialog(
  BuildContext context, {
  bool isPayment = false,
  String? voucherType,
  VoucherResponseDto? existingVoucher,
}) {
  final resolvedType = voucherType ??
      existingVoucher?.voucherType ??
      (isPayment ? 'Payment' : 'Receipt');
  return showDialog<bool>(
    context: context,
    useSafeArea: false,
    builder: (ctx) => VoucherFormWorkspace(
      voucherType: resolvedType,
      existingVoucher: existingVoucher,
    ),
  );
}

class VouchersScreen extends ConsumerStatefulWidget {
  const VouchersScreen({
    super.key,
    this.initialMode = VoucherScreenMode.receipts,
    this.isActiveTab = true,
    this.onOpenForm,
    this.onQuickRegisterDirtyChanged,
  });

  final VoucherScreenMode initialMode;
  final bool isActiveTab;
  final void Function({
    required String voucherType,
    VoucherResponseDto? existingVoucher,
  })? onOpenForm;
  final ValueChanged<bool>? onQuickRegisterDirtyChanged;

  @override
  ConsumerState<VouchersScreen> createState() => _VouchersScreenState();
}

class _VouchersScreenState extends ConsumerState<VouchersScreen> {
  late int _selectedTab;
  final _vouchersNav = KeyboardListNavigationController();
  final _chequesNav = KeyboardListNavigationController();
  final _typeToFind = TypeToFindController();
  bool _showReversed = false;
  String _journalContraFilter = 'All';
  bool _showQuickRegisterInTab5 = false;
  DateTime? _fromDate;
  DateTime? _toDate;
  int _sortColumnIndex = 1;
  bool _sortAscending = false;

  bool _lastIsListTab = true;
  String _lastCurrentType = 'Receipt';
  List<VoucherResponseDto> _lastCurrentVouchers = const [];
  List<PendingChequeDto> _lastCheques = const [];
  final Set<int> _selectedIds = {};
  int? _activeId;

  KeyboardListNavigationController get _activeNav =>
      _selectedTab == 5 ? _chequesNav : _vouchersNav;

  @override
  void initState() {
    super.initState();
    _selectedTab = _tabForMode(widget.initialMode);
    _showQuickRegisterInTab5 =
        widget.initialMode == VoucherScreenMode.quickRegister;
    HardwareKeyboard.instance.addHandler(_onHardwareKeyEvent);
  }

  @override
  void dispose() {
    HardwareKeyboard.instance.removeHandler(_onHardwareKeyEvent);
    _typeToFind.dispose();
    _vouchersNav.dispose();
    _chequesNav.dispose();
    super.dispose();
  }

  bool _onHardwareKeyEvent(KeyEvent event) {
    if (!mounted || !widget.isActiveTab || event is! KeyDownEvent) return false;
    final route = ModalRoute.of(context);
    if (route != null && !route.isCurrent) return false;

    final key = event.logicalKey;
    final ctrl = isPrimaryModifierPressed();
    final alt = isAltPressed();
    final shift = isShiftPressed();
    final typing = isTextInputFocused();

    if (key == LogicalKeyboardKey.insert && !ctrl && !alt && _lastIsListTab) {
      _openCreateDialog(voucherType: _lastCurrentType);
      return true;
    }
    if (alt && !shift && !ctrl && key == LogicalKeyboardKey.keyU) {
      _refresh();
      return true;
    }
    if (alt &&
        !shift &&
        !ctrl &&
        key == LogicalKeyboardKey.keyK &&
        _lastIsListTab &&
        _lastCurrentVouchers.isNotEmpty) {
      final v = _lastCurrentVouchers[
          _vouchersNav.clampedIndex(_lastCurrentVouchers.length)];
      if (v.status.toLowerCase() == 'draft') {
        _postVoucher(v);
      }
      return true;
    }
    if (alt &&
        shift &&
        !ctrl &&
        key == LogicalKeyboardKey.keyR &&
        _selectedTab == 5 &&
        _lastCheques.isNotEmpty) {
      final c = _lastCheques[_chequesNav.clampedIndex(_lastCheques.length)];
      _reconcileCheque(c);
      return true;
    }
    if (!typing && !ctrl && !alt) {
      if (key == LogicalKeyboardKey.digit1 || key == LogicalKeyboardKey.numpad1) {
        setState(() { _selectedTab = 0; _vouchersNav.reset(); });
        return true;
      }
      if (key == LogicalKeyboardKey.digit2 || key == LogicalKeyboardKey.numpad2) {
        setState(() { _selectedTab = 1; _vouchersNav.reset(); });
        return true;
      }
      if (key == LogicalKeyboardKey.digit3 || key == LogicalKeyboardKey.numpad3) {
        setState(() { _selectedTab = 2; _vouchersNav.reset(); });
        return true;
      }
      if (key == LogicalKeyboardKey.digit4 || key == LogicalKeyboardKey.numpad4) {
        setState(() { _selectedTab = 3; _vouchersNav.reset(); });
        return true;
      }
      if (key == LogicalKeyboardKey.digit5 || key == LogicalKeyboardKey.numpad5) {
        setState(() { _selectedTab = 4; _vouchersNav.reset(); });
        return true;
      }
      if (key == LogicalKeyboardKey.digit6 || key == LogicalKeyboardKey.numpad6) {
        setState(() { _selectedTab = 5; _chequesNav.reset(); });
        return true;
      }
    }

    if (!(_selectedTab == 5 && _showQuickRegisterInTab5)) {
      if (_lastIsListTab &&
          _typeToFind.handleKeyEvent<VoucherResponseDto>(
            event,
            items: _lastCurrentVouchers,
            candidates: (v) =>
                [v.voucherNo, v.narration, v.instrumentType ?? ''],
            nav: _vouchersNav,
            onStateChanged: () { if (mounted) setState(() {}); },
          )) {
        return true;
      }
      final maxLen =
          _selectedTab == 5 ? _lastCheques.length : _lastCurrentVouchers.length;
      if (_activeNav.handleKeyEvent(
        event,
        itemCount: maxLen,
        onStateChanged: () {
          if (mounted) setState(() {});
        },
        onOpenOrSelect: isActionButtonFocused()
            ? null
            : (idx) {
                if (_selectedTab == 5 && _lastCheques.isNotEmpty) {
                  _reconcileCheque(_lastCheques[idx]);
                } else if (_lastIsListTab && _lastCurrentVouchers.isNotEmpty) {
                  _openEditDialog(_lastCurrentVouchers[idx]);
                }
              },
        onEdit: (_lastIsListTab && _lastCurrentVouchers.isNotEmpty)
            ? (idx) {
                final v = _lastCurrentVouchers[idx];
                if (v.isAudited || v.isAutoGenerated) {
                  _openViewDialog(v);
                } else {
                  _openEditDialog(v);
                }
              }
            : null,
      )) {
        return true;
      }
    }

    if (!typing &&
        !ctrl &&
        !alt &&
        _lastIsListTab &&
        _lastCurrentVouchers.isNotEmpty &&
        key == LogicalKeyboardKey.delete) {
      final selectedV = _lastCurrentVouchers[
          _vouchersNav.clampedIndex(_lastCurrentVouchers.length)];
      _deleteOrReverseVoucher(selectedV);
      return true;
    }
    if (!typing &&
        ctrl &&
        !alt &&
        key == LogicalKeyboardKey.keyY &&
        _lastIsListTab &&
        _lastCurrentVouchers.isNotEmpty) {
      final selectedV = _lastCurrentVouchers[
          _vouchersNav.clampedIndex(_lastCurrentVouchers.length)];
      _deleteOrReverseVoucher(selectedV);
      return true;
    }
    return false;
  }

  int _tabForMode(VoucherScreenMode mode) {
    switch (mode) {
      case VoucherScreenMode.payments:
        return 0;
      case VoucherScreenMode.receipts:
        return 1;
      case VoucherScreenMode.creditNotes:
        return 2;
      case VoucherScreenMode.debitNotes:
        return 3;
      case VoucherScreenMode.journalContra:
        return 4;
      case VoucherScreenMode.reconciliation:
      case VoucherScreenMode.quickRegister:
        return 5;
    }
  }

  @override
  void didUpdateWidget(covariant VouchersScreen oldWidget) {
    super.didUpdateWidget(oldWidget);
    if (oldWidget.initialMode != widget.initialMode) {
      _selectedTab = _tabForMode(widget.initialMode);
      _showQuickRegisterInTab5 =
          widget.initialMode == VoucherScreenMode.quickRegister;
    }
  }

  void _refresh() {
    if (_selectedTab == 5 && !_showQuickRegisterInTab5) {
      ref.invalidate(pendingChequesProvider);
    } else {
      ref.invalidate(vouchersListProvider);
    }
  }

  String _voucherTypeForTab(int tab) {
    switch (tab) {
      case 0:
        return 'Payment';
      case 1:
        return 'Receipt';
      case 2:
        return 'CreditNote';
      case 3:
        return 'DebitNote';
      case 4:
        return _journalContraFilter == 'Contra' ? 'Contra' : 'Journal';
      default:
        return 'Payment';
    }
  }

  bool _matchesTab(VoucherResponseDto v, int tab) {
    final t = v.voucherType.toLowerCase();
    switch (tab) {
      case 0:
        return t == 'payment';
      case 1:
        return t == 'receipt';
      case 2:
        return t == 'creditnote' || t == 'credit note';
      case 3:
        return t == 'debitnote' || t == 'debit note';
      case 4:
        if (_journalContraFilter == 'Contra') {
          return t == 'contra';
        }
        if (_journalContraFilter == 'Journal') {
          return t == 'journal' || t == 'journal voucher';
        }
        return t == 'journal' || t == 'journal voucher' || t == 'contra';
      default:
        return false;
    }
  }

  Future<void> _openCreateDialog({required String voucherType}) async {
    if (widget.onOpenForm != null) {
      widget.onOpenForm!(voucherType: voucherType);
      return;
    }
    final created = await showCreateVoucherDialog(
      context,
      voucherType: voucherType,
    );
    if (created == true) {
      ref.invalidate(vouchersListProvider);
      ref.invalidate(pendingChequesProvider);
      invalidateAllReportProviders(ref);
    }
  }

  Future<VoucherResponseDto?> _ensureFullVoucher(VoucherResponseDto v) async {
    if (v.lines.isNotEmpty) return v;
    try {
      return await ref.read(voucherRepositoryProvider).getVoucher(v.id);
    } catch (e) {
      if (mounted) {
        ScaffoldMessenger.of(context).showSnackBar(
          SnackBar(
            backgroundColor: AppTheme.statusError,
            content: Text('Failed to load voucher details: $e'),
          ),
        );
      }
      return null;
    }
  }

  Future<void> _printVoucher(VoucherResponseDto v) async {
    final full = await _ensureFullVoucher(v);
    if (full == null || !mounted) return;
    final comp = ref.read(companyMasterControllerProvider).company;
    final companyName = comp?.companyName.isNotEmpty == true
        ? comp!.companyName
        : (ref.read(authNotifierProvider).activeContext?.company.companyName ??
            'CheckBook ERP');
    final accounts =
        ref.read(accountsListProvider).asData?.value ?? <AccountDto>[];
    final map = {for (final a in accounts) a.id: a.accountName};
    final tpl = await readCompanyPrintTemplateSafe(ref);
    await Printing.layoutPdf(
      name: '${full.voucherNo}.pdf',
      onLayout: (_) => buildVoucherPdf(
        voucher: full,
        companyName: companyName,
        companyGstin: comp?.gstNo,
        companyAddress: comp?.address,
        accountNamesById: map,
        template: tpl,
      ),
    );
  }

  Future<void> _openViewDialog(VoucherResponseDto v) async {
    final full = await _ensureFullVoucher(v);
    if (full == null || !mounted) return;
    final accounts =
        ref.read(accountsListProvider).asData?.value ?? <AccountDto>[];
    final map = {for (final a in accounts) a.id: a.accountName};
    await showVoucherReadOnlyDialog(
      context,
      voucher: full,
      accountNamesById: map,
      onPrint: () => _printVoucher(full),
      onEdit: (!full.isAudited &&
              !full.isAutoGenerated &&
              full.status.toLowerCase() != 'reversed')
          ? () => _openEditDialog(full)
          : null,
    );
  }

  Future<void> _openEditDialog(VoucherResponseDto v) async {
    if (v.status.toLowerCase() == 'reversed') return;
    if (v.isAudited) {
      ScaffoldMessenger.of(context).showSnackBar(
        SnackBar(
          backgroundColor: AppTheme.statusWarning,
          content: Text(
              'Voucher ${v.voucherNo} is Audited & Locked. Ask Admin to unlock first.'),
        ),
      );
      await _openViewDialog(v);
      return;
    }
    if (v.isAutoGenerated) {
      ScaffoldMessenger.of(context).showSnackBar(
        const SnackBar(
          backgroundColor: AppTheme.statusWarning,
          content: Text(
              'Auto-generated invoice journals must be edited from the linked Invoice.'),
        ),
      );
      await _openViewDialog(v);
      return;
    }
    final full = await _ensureFullVoucher(v);
    if (full == null || !mounted) return;
    if (widget.onOpenForm != null) {
      widget.onOpenForm!(
        voucherType: full.voucherType,
        existingVoucher: full,
      );
      return;
    }
    final updated = await showCreateVoucherDialog(
      context,
      voucherType: full.voucherType,
      existingVoucher: full,
    );
    if (updated == true) {
      ref.invalidate(vouchersListProvider);
      ref.invalidate(pendingChequesProvider);
      invalidateAllReportProviders(ref);
    }
  }

  Future<void> _auditVoucher(VoucherResponseDto v) async {
    try {
      await ref.read(voucherRepositoryProvider).auditVoucher(v.id);
      ref.invalidate(vouchersListProvider);
      ref.invalidate(pendingChequesProvider);
      if (!mounted) return;
      ScaffoldMessenger.of(context).showSnackBar(
        SnackBar(
          backgroundColor: AppTheme.statusSuccess,
          content: Text('${v.voucherNo} marked as Audited & Locked.'),
        ),
      );
    } catch (e) {
      if (!mounted) return;
      ScaffoldMessenger.of(context).showSnackBar(
        SnackBar(
          backgroundColor: AppTheme.statusError,
          content: Text('Audit failed: $e'),
        ),
      );
    }
  }

  Future<void> _unlockVoucherAudit(VoucherResponseDto v) async {
    final reason = await showUnlockAuditDialog(
      context,
      documentLabel: v.voucherNo,
    );
    if (reason == null || !mounted) return;
    try {
      await ref
          .read(voucherRepositoryProvider)
          .unlockVoucherAudit(v.id, reason);
      ref.invalidate(vouchersListProvider);
      ref.invalidate(pendingChequesProvider);
      if (!mounted) return;
      ScaffoldMessenger.of(context).showSnackBar(
        SnackBar(
          backgroundColor: AppTheme.statusWarning,
          content: Text('${v.voucherNo} audit unlocked.'),
        ),
      );
    } catch (e) {
      if (!mounted) return;
      ScaffoldMessenger.of(context).showSnackBar(
        SnackBar(
          backgroundColor: AppTheme.statusError,
          content: Text('Unlock failed: $e'),
        ),
      );
    }
  }

  Future<void> _renumberVoucher(VoucherResponseDto v) async {
    final res = await showRenumberDocumentDialog(
      context,
      currentNumber: v.voucherNo,
      label: v.voucherType,
    );
    if (res == null || !mounted) return;
    try {
      final newNo = await ref.read(voucherRepositoryProvider).renumberVoucher(
            v.id,
            res.newNumber,
            reason: res.reason,
          );
      ref.invalidate(vouchersListProvider);
      ref.invalidate(pendingChequesProvider);
      if (!mounted) return;
      ScaffoldMessenger.of(context).showSnackBar(
        SnackBar(
          backgroundColor: AppTheme.statusSuccess,
          content: Text('Renumbered ${v.voucherNo} -> $newNo'),
        ),
      );
    } catch (e) {
      if (!mounted) return;
      ScaffoldMessenger.of(context).showSnackBar(
        SnackBar(
          backgroundColor: AppTheme.statusError,
          content: Text('Renumber failed: $e'),
        ),
      );
    }
  }

  Future<void> _deleteOrReverseVoucher(VoucherResponseDto v) async {
    final isDraft = v.status.toLowerCase() == 'draft';
    final isReversed = v.status.toLowerCase() == 'reversed';
    if (isReversed) return;

    final confirmed = await showDialog<bool>(
      context: context,
      builder: (ctx) => AlertDialog(
        title: Text(isDraft ? 'Delete Draft Voucher' : 'Delete / Reverse Voucher'),
        content: Text(
          isDraft
              ? 'Delete draft ${v.voucherNo}?'
              : 'Reverse and remove ${v.voucherNo} (₹${v.totalAmount.toStringAsFixed(2)})?\n\n'
                'This will post an accounting reversal entry to preserve the audit trail.',
        ),
        actions: [
          TextButton(
            onPressed: () => Navigator.of(ctx).pop(false),
            child: const Text('Cancel'),
          ),
          ElevatedButton(
            style: ElevatedButton.styleFrom(
              backgroundColor: AppTheme.statusError,
              minimumSize: const Size(110, 40),
            ),
            onPressed: () => Navigator.of(ctx).pop(true),
            child: Text(isDraft ? 'Delete' : 'Reverse & Delete'),
          ),
        ],
      ),
    );
    if (confirmed != true) return;

    try {
      final repo = ref.read(voucherRepositoryProvider);
      if (isDraft) {
        await repo.deleteVoucher(v.id);
      } else {
        await repo.reverseVoucher(
          v.id,
          'Deleted by user',
          reversalDate: v.voucherDate,
        );
      }
      ref.invalidate(vouchersListProvider);
      ref.invalidate(pendingChequesProvider);
      invalidateAllReportProviders(ref);
      if (!mounted) return;
      ScaffoldMessenger.of(context).showSnackBar(
        SnackBar(
          backgroundColor: AppTheme.statusSuccess,
          content: Text(isDraft
              ? '${v.voucherNo} deleted.'
              : '${v.voucherNo} reversed.'),
        ),
      );
    } catch (e) {
      if (!mounted) return;
      ScaffoldMessenger.of(context).showSnackBar(
        SnackBar(
          backgroundColor: AppTheme.statusError,
          content: Text('Action failed: $e'),
        ),
      );
    }
  }

  Future<void> _deleteSelectedVouchers(List<VoucherResponseDto> items) async {
    if (items.isEmpty) return;
    if (items.length == 1) {
      await _deleteOrReverseVoucher(items.first);
      return;
    }
    final confirmed = await showDialog<bool>(
      context: context,
      builder: (ctx) => AlertDialog(
        title: const Text('Delete / Reverse Vouchers'),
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

    final statusNotifier =
        ValueNotifier<String>('Deleting 0 / ${items.length}...');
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
    final repo = ref.read(voucherRepositoryProvider);
    try {
      for (final v in items) {
        final isDraft = v.status.toLowerCase() == 'draft';
        final isReversed = v.status.toLowerCase() == 'reversed';
        if (v.isAudited || isReversed) {
          failed++;
        } else {
          try {
            if (isDraft) {
              await repo.deleteVoucher(v.id);
            } else {
              await repo.reverseVoucher(
                v.id,
                'Deleted by user',
                reversalDate: v.voucherDate,
              );
            }
            _selectedIds.remove(v.id);
            if (_activeId == v.id) _activeId = null;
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
    ref.invalidate(vouchersListProvider);
    ref.invalidate(pendingChequesProvider);
    invalidateAllReportProviders(ref);
    if (!mounted) return;
    setState(() {});
    final msg = failed == 0
        ? 'Processed $deleted selected items.'
        : 'Processed $deleted items; $failed skipped (audited, reversed, or restricted).';
    ScaffoldMessenger.of(context).showSnackBar(
      SnackBar(
        content: Text(msg),
        backgroundColor:
            failed == 0 ? AppTheme.statusSuccess : AppTheme.statusWarning,
      ),
    );
  }

  List<List<String>> _voucherPdfRows(
    List<VoucherResponseDto> items, {
    bool includeCurrencyPrefix = true,
  }) =>
      [
        for (final v in items)
          [
            v.voucherNo,
            SmartDateParser.formatDdMmYyyy(v.voucherDate),
            v.voucherType,
            v.narration.isEmpty ? '-' : v.narration,
            includeCurrencyPrefix
                ? 'Rs. ${v.totalAmount.toStringAsFixed(2)}'
                : v.totalAmount.toStringAsFixed(2),
            v.status,
          ],
      ];

  List<String> _voucherFooterRow(
    List<VoucherResponseDto> items, {
    bool includeCurrencyPrefix = true,
  }) {
    final total = items.fold<double>(0, (s, v) => s + v.totalAmount);
    return [
      'Grand Total (${items.length})',
      '',
      '',
      '',
      includeCurrencyPrefix
          ? 'Rs. ${total.toStringAsFixed(2)}'
          : total.toStringAsFixed(2),
      '',
    ];
  }

  Future<void> _printSelectedVouchers(List<VoucherResponseDto> items) async {
    var resolvedItems = items;
    if (items.length == 1 && items.first.lines.isEmpty) {
      final full = await _ensureFullVoucher(items.first);
      if (full == null || !mounted) return;
      resolvedItems = [full];
    }
    final comp = ref.read(companyMasterControllerProvider).company;
    final companyName = comp?.companyName.isNotEmpty == true
        ? comp!.companyName
        : ref.read(authNotifierProvider).activeContext?.company.companyName;
    await printSummaryTablePdf(
      fileName: 'Vouchers_Summary.pdf',
      title: 'Vouchers Summary',
      companyName: companyName,
      headers: const [
        'Voucher No',
        'Date',
        'Type',
        'Narration',
        'Amount',
        'Status',
      ],
      numericColumns: const [false, false, false, false, true, false],
      rows: _voucherPdfRows(resolvedItems),
      footerRow: _voucherFooterRow(resolvedItems),
    );
  }

  Future<void> _shareSelectedVouchers(List<VoucherResponseDto> items) async {
    var resolvedItems = items;
    if (items.length == 1 && items.first.lines.isEmpty) {
      final full = await _ensureFullVoucher(items.first);
      if (full == null || !mounted) return;
      resolvedItems = [full];
    }
    final comp = ref.read(companyMasterControllerProvider).company;
    final companyName = comp?.companyName.isNotEmpty == true
        ? comp!.companyName
        : ref.read(authNotifierProvider).activeContext?.company.companyName;
    await shareSummaryTablePdf(
      fileName: 'Vouchers_Summary.pdf',
      title: 'Vouchers Summary',
      companyName: companyName,
      headers: const [
        'Voucher No',
        'Date',
        'Type',
        'Narration',
        'Amount',
        'Status',
      ],
      numericColumns: const [false, false, false, false, true, false],
      rows: _voucherPdfRows(resolvedItems),
      footerRow: _voucherFooterRow(resolvedItems),
    );
  }

  Future<void> _postVoucher(VoucherResponseDto v) async {
    try {
      await ref.read(voucherRepositoryProvider).postVoucher(v.id);
      ref.invalidate(vouchersListProvider);
      invalidateAllReportProviders(ref);
      if (!mounted) return;
      ScaffoldMessenger.of(context).showSnackBar(
        SnackBar(
          backgroundColor: AppTheme.statusSuccess,
          content: Text('Voucher ${v.voucherNo} posted.'),
        ),
      );
    } catch (e) {
      if (!mounted) return;
      ScaffoldMessenger.of(context).showSnackBar(
        SnackBar(
          backgroundColor: AppTheme.statusError,
          content: Text('Post failed: $e'),
        ),
      );
    }
  }

  Future<void> _reconcileCheque(PendingChequeDto cheque) async {
    var selectedDate = DateTime.now();
    final clearingDate = await showDialog<DateTime>(
      context: context,
      builder: (ctx) => AlertDialog(
        title: Text('Reconcile ${cheque.voucherNo}'),
        content: SizedBox(
          width: 300,
          child: SmartDateField(
            label: 'Clearing Date',
            value: selectedDate,
            firstDate: DateTime(2020),
            lastDate: DateTime(2035),
            onChanged: (d) {
              if (d != null) selectedDate = d;
            },
          ),
        ),
        actions: [
          TextButton(
            onPressed: () => Navigator.of(ctx).pop(),
            child: const Text('Cancel'),
          ),
          ElevatedButton(
            onPressed: () => Navigator.of(ctx).pop(selectedDate),
            child: const Text('Reconcile'),
          ),
        ],
      ),
    );
    if (clearingDate == null) return;

    try {
      await ref
          .read(voucherRepositoryProvider)
          .reconcileCheque(cheque.journalId, clearingDate);
      if (!mounted) return;
      ScaffoldMessenger.of(context).showSnackBar(
        SnackBar(
          backgroundColor: AppTheme.statusSuccess,
          content: Text('${cheque.voucherNo} reconciled.'),
        ),
      );
      ref.invalidate(pendingChequesProvider);
      ref.invalidate(vouchersListProvider);
    } catch (e) {
      if (!mounted) return;
      ScaffoldMessenger.of(context).showSnackBar(
        SnackBar(
          backgroundColor: AppTheme.statusError,
          content: Text('Reconcile failed: $e'),
        ),
      );
    }
  }

  @override
  Widget build(BuildContext context) {
    final isListTab = _selectedTab >= 0 && _selectedTab <= 4;
    final showBulkImportVouchers = _selectedTab == 0 ||
        _selectedTab == 1 ||
        _selectedTab == 4 ||
        (_selectedTab == 5 && _showQuickRegisterInTab5);
    final currentType = _voucherTypeForTab(_selectedTab);
    final vouchers = ref.watch(vouchersListProvider).asData?.value ??
        const <VoucherResponseDto>[];
    final currentVouchers = vouchers
        .where((v) =>
            _matchesTab(v, _selectedTab) &&
            (_showReversed || v.status.toLowerCase() != 'reversed'))
        .toList();
    final cheques = ref.watch(pendingChequesProvider).asData?.value ??
        const <PendingChequeDto>[];

    _lastIsListTab = isListTab;
    _lastCurrentType = currentType;
    _lastCurrentVouchers = currentVouchers;
    _lastCheques = cheques;

    return LayoutBuilder(
      builder: (context, constraints) {
        final hasBoundedHeight = constraints.hasBoundedHeight;
        final content = Padding(
          padding: const EdgeInsets.fromLTRB(16, 8, 16, 16),
          child: Column(
            crossAxisAlignment: CrossAxisAlignment.stretch,
            children: [
              CompactScreenHeader(
                title: ref.watch(appStringsProvider).navLabel('General Entry'),
                subtitle:
                    'Record Payments, Receipts, Credit Notes, Debit Notes, Journal / Contra & Cheque Reconciliation.',
                isCompactDensity:
                    ref.watch(uiPreferencesProvider).isCompactDensity,
                actions: [
                  ShortcutTooltip.fromId(
                    shortcutId: 'list.refresh',
                    fallbackLabel: 'Refresh',
                    child: OutlinedButton.icon(
                      onPressed: _refresh,
                      icon: const Icon(Icons.refresh, size: 16),
                      label: Text(ref.watch(appStringsProvider).refresh),
                    ),
                  ),
                  if (showBulkImportVouchers)
                    OutlinedButton.icon(
                      onPressed: () async {
                        final imported =
                            await showVoucherBulkImportDialog(context);
                        if (imported == true && mounted) {
                          ref.invalidate(vouchersListProvider);
                          ref.invalidate(pendingChequesProvider);
                          invalidateAllReportProviders(ref);
                        }
                      },
                      icon: const Icon(Icons.upload_file_outlined, size: 16),
                      label: const Text('Bulk Import Vouchers'),
                    ),
                  if (isListTab) ...[
                    OutlinedButton.icon(
                      onPressed: () async {
                        final saved = await showSmartEntryDialog(context);
                        if (saved == true && mounted) _refresh();
                      },
                      icon: const Icon(Icons.auto_awesome, size: 16),
                      label: const Text('Smart Entry'),
                    ),
                    ShortcutTooltip.fromId(
                      shortcutId: 'list.new',
                      fallbackLabel: 'New $currentType',
                      child: ElevatedButton.icon(
                        onPressed: () =>
                            _openCreateDialog(voucherType: currentType),
                        icon: const Icon(Icons.add, size: 17),
                        label: Text(_selectedTab == 4
                            ? (_journalContraFilter == 'Contra'
                                ? 'New Contra'
                                : (_journalContraFilter == 'Journal'
                                    ? 'New Journal'
                                    : 'New Journal / Contra'))
                            : (_selectedTab == 2
                                ? 'New Credit Note'
                                : (_selectedTab == 3
                                    ? 'New Debit Note'
                                    : 'New $currentType'))),
                      ),
                    ),
                  ],
                ],
              ),
              const SizedBox(height: 8),
              Wrap(
                spacing: 12,
                runSpacing: 8,
                crossAxisAlignment: WrapCrossAlignment.center,
                children: [
                  SingleChildScrollView(
                    scrollDirection: Axis.horizontal,
                    child: ShortcutTooltip.fromId(
                      shortcutId: 'vouchers.tabs',
                      fallbackLabel: 'Switch General Entry Tabs',
                      child: SegmentedButton<int>(
                        segments: [
                          ButtonSegment(
                              value: 0,
                              label:
                                  Text(ref.watch(appStringsProvider).payment)),
                          ButtonSegment(
                              value: 1,
                              label:
                                  Text(ref.watch(appStringsProvider).receipt)),
                          const ButtonSegment(
                              value: 2, label: Text('Credit Note')),
                          const ButtonSegment(
                              value: 3, label: Text('Debit Note')),
                          ButtonSegment(
                              value: 4,
                              label: Text(
                                  '${ref.watch(appStringsProvider).journal} / ${ref.watch(appStringsProvider).contra}')),
                          const ButtonSegment(
                              value: 5, label: Text('Cheque Reconciliation')),
                        ],
                        selected: {_selectedTab},
                        onSelectionChanged: (val) => setState(() {
                          _selectedTab = val.first;
                          _vouchersNav.reset();
                          _chequesNav.reset();
                          if (_selectedTab == 5) {
                            _showQuickRegisterInTab5 = false;
                          }
                        }),
                      ),
                    ),
                  ),
                  if (_selectedTab == 4)
                    SegmentedButton<String>(
                      style: const ButtonStyle(
                        visualDensity: VisualDensity.compact,
                        tapTargetSize: MaterialTapTargetSize.shrinkWrap,
                      ),
                      segments: const [
                        ButtonSegment(value: 'All', label: Text('All')),
                        ButtonSegment(value: 'Contra', label: Text('Contra')),
                        ButtonSegment(value: 'Journal', label: Text('Journal')),
                      ],
                      selected: {_journalContraFilter},
                      onSelectionChanged: (val) => setState(() {
                        _journalContraFilter = val.first;
                        _vouchersNav.reset();
                      }),
                    ),
                  if (isListTab)
                    FilterChip(
                      label: const Text('Show Reversed'),
                      selected: _showReversed,
                      onSelected: (v) => setState(() {
                        _showReversed = v;
                        _vouchersNav.reset();
                      }),
                    ),
                  ChoiceChip(
                    label: const Text('Quick Register'),
                    selected: _selectedTab == 5 && _showQuickRegisterInTab5,
                    onSelected: (v) => setState(() {
                      _selectedTab = 5;
                      _showQuickRegisterInTab5 = v;
                      _chequesNav.reset();
                    }),
                  ),
                ],
              ),
              const SizedBox(height: 10),
              if (_selectedTab == 5)
                if (hasBoundedHeight)
                  Expanded(
                    child: SingleChildScrollView(
                      child: _showQuickRegisterInTab5
                          ? _QuickRegisterTab(
                              onDirtyChanged: widget.onQuickRegisterDirtyChanged,
                            )
                          : _buildReconciliationTab(),
                    ),
                  )
                else
                  (_showQuickRegisterInTab5
                      ? _QuickRegisterTab(
                          onDirtyChanged: widget.onQuickRegisterDirtyChanged,
                        )
                      : _buildReconciliationTab())
              else if (hasBoundedHeight)
                Expanded(
                  child: _buildVouchersListTab(
                    _selectedTab,
                    currentType,
                    fillHeight: true,
                  ),
                )
              else
                _buildVouchersListTab(
                  _selectedTab,
                  currentType,
                  fillHeight: false,
                ),
            ],
          ),
        );

        if (hasBoundedHeight) return content;
        return SingleChildScrollView(child: content);
      },
    );
  }

  Widget _buildVouchersListTab(
    int tabIndex,
    String voucherType, {
    bool fillHeight = false,
  }) {
    final vouchersAsync = ref.watch(vouchersListProvider);
    final currentUser = ref.watch(authNotifierProvider).user;
    final isAdmin = AuditPermissionHelper.isAdminOrSuperAdmin(currentUser?.role);
    return vouchersAsync.when(
      data: (vouchers) {
        final rawFiltered = vouchers
            .where((v) =>
                _matchesTab(v, tabIndex) &&
                (_showReversed || v.status.toLowerCase() != 'reversed') &&
                TableDateRangeBar.matchesRange(
                    v.voucherDate, _fromDate, _toDate))
            .toList();

        final filtered = TableSortHelper.sortedList<VoucherResponseDto>(
          rawFiltered,
          ascending: _sortAscending,
          compare: (a, b) => switch (_sortColumnIndex) {
            0 => TableSortHelper.compareStrings(a.voucherNo, b.voucherNo),
            1 => TableSortHelper.compareDates(a.voucherDate, b.voucherDate),
            2 => TableSortHelper.compareStrings(
                a.instrumentType ?? '', b.instrumentType ?? ''),
            3 => TableSortHelper.compareStrings(a.narration, b.narration),
            4 => TableSortHelper.compareNums(a.totalAmount, b.totalAmount),
            5 => TableSortHelper.compareStrings(a.status, b.status),
            6 => TableSortHelper.compareBools(a.isAudited, b.isAudited),
            _ => TableSortHelper.compareDates(a.voucherDate, b.voucherDate),
          },
        );
        _lastCurrentVouchers = filtered;

        final selectedIdx = _vouchersNav.clampedIndex(filtered.length);
        final checkedItems =
            filtered.where((v) => _selectedIds.contains(v.id)).toList();
        final cursorItem = _activeId != null
            ? filtered.where((v) => v.id == _activeId).firstOrNull
            : (filtered.isNotEmpty ? filtered[selectedIdx] : null);
        final editTarget =
            cursorItem ?? (checkedItems.isNotEmpty ? checkedItems.first : null);
        final actionItems = checkedItems.isNotEmpty
            ? checkedItems
            : (editTarget != null ? [editTarget] : <VoucherResponseDto>[]);

        final isSelectedDraft =
            editTarget != null && editTarget.status.toLowerCase() == 'draft';
        final isSelectedReversed =
            editTarget != null && editTarget.status.toLowerCase() == 'reversed';

        void onSort(int col, bool asc) {
          setState(() {
            _sortColumnIndex = col;
            _sortAscending = asc;
            _vouchersNav.reset();
          });
        }

        final grandTotal = filtered.fold<double>(0, (s, v) => s + v.totalAmount);
        final emptyLabel = tabIndex == 4 && _journalContraFilter == 'Contra'
            ? 'contra'
            : (tabIndex == 4 && _journalContraFilter == 'Journal'
                ? 'journal'
                : voucherType.toLowerCase());

        final listCard = filtered.isEmpty
            ? Card(
                child: Padding(
                  padding: const EdgeInsets.all(40),
                  child: Center(
                    child: Column(
                      mainAxisSize: MainAxisSize.min,
                      children: [
                        Icon(
                          voucherType == 'Receipt'
                              ? PhosphorIconsRegular.wallet
                              : PhosphorIconsRegular.money,
                          size: 40,
                          color: AppTheme.textMuted,
                        ),
                        const SizedBox(height: 12),
                        Text(
                          'No $emptyLabel vouchers recorded yet.',
                          style: Theme.of(context).textTheme.titleMedium,
                        ),
                      ],
                    ),
                  ),
                ),
              )
            : Card(
                clipBehavior: Clip.antiAlias,
                child: Column(
                  crossAxisAlignment: CrossAxisAlignment.stretch,
                  children: [
                    if (fillHeight)
                      Expanded(
                        child: _buildVirtualizedVouchersTable(
                          filtered: filtered,
                          selectedIdx: selectedIdx,
                          currentUserRole: currentUser?.role,
                          currentUsername: currentUser?.userName,
                          onSort: onSort,
                        ),
                      )
                    else
                      _buildVirtualizedVouchersTable(
                        filtered: filtered,
                        selectedIdx: selectedIdx,
                        currentUserRole: currentUser?.role,
                        currentUsername: currentUser?.userName,
                        onSort: onSort,
                        maxHeight: 540,
                      ),
                    ReportGrandTotalBar(
                      title: 'Grand Total (${filtered.length} Vouchers)',
                      metrics: [
                        ReportTotalMetric(
                          label: 'Total Amount',
                          value: formatInr(grandTotal),
                          emphasized: true,
                        ),
                      ],
                    ),
                  ],
                ),
              );

        return Column(
          crossAxisAlignment: CrossAxisAlignment.stretch,
          children: [
            ListActionToolbar(
              selectedCount: checkedItems.length,
              selectedSummary: checkedItems.length == 1
                  ? checkedItems.first.voucherNo
                  : (checkedItems.isEmpty ? editTarget?.voucherNo : null),
              actions: [
                ListToolbarAction(
                  icon: Icons.visibility_outlined,
                  label: 'View',
                  tooltip: 'View Voucher Details',
                  onPressed: editTarget == null
                      ? null
                      : () => _openViewDialog(editTarget),
                ),
                ListToolbarAction(
                  icon: Icons.print_outlined,
                  label: 'Print',
                  tooltip: 'Print Voucher PDF',
                  onPressed: actionItems.isEmpty
                      ? null
                      : () => actionItems.length == 1
                          ? _printVoucher(actionItems.first)
                          : _printSelectedVouchers(actionItems),
                ),
                ListToolbarAction(
                  icon: Icons.share_outlined,
                  label: 'Share',
                  tooltip: 'Share Selected Vouchers PDF',
                  onPressed: actionItems.isEmpty
                      ? null
                      : () => _shareSelectedVouchers(actionItems),
                ),
                ListToolbarAction(
                  icon: Icons.check_circle_outline,
                  label: 'Post',
                  color: AppTheme.statusSuccess,
                  tooltip: 'Post Draft Voucher (Alt+K)',
                  onPressed: (editTarget != null &&
                          isSelectedDraft &&
                          !editTarget.isAudited)
                      ? () => _postVoucher(editTarget)
                      : null,
                ),
                ListToolbarAction(
                  icon: Icons.edit_outlined,
                  label: 'Edit',
                  color: AppTheme.primaryBlue,
                  tooltip: editTarget == null
                      ? 'Edit Voucher'
                      : (editTarget.isAudited
                          ? 'Locked: Audited'
                          : (editTarget.isAutoGenerated
                              ? 'Auto-generated from Invoice'
                              : 'Edit Voucher (Enter / F2)')),
                  onPressed: (editTarget == null ||
                          isSelectedReversed ||
                          editTarget.isAudited ||
                          editTarget.isAutoGenerated)
                      ? null
                      : () => _openEditDialog(editTarget),
                ),
                if (isAdmin)
                  ListToolbarAction(
                    icon: Icons.drive_file_rename_outline,
                    label: 'Renumber',
                    tooltip: 'Renumber Voucher (Admin)',
                    onPressed: (editTarget == null ||
                            isSelectedReversed ||
                            editTarget.isAudited ||
                            editTarget.isAutoGenerated)
                        ? null
                        : () => _renumberVoucher(editTarget),
                  ),
                ListToolbarAction(
                  icon: Icons.attach_file,
                  label: 'Attachments',
                  onPressed: editTarget == null
                      ? null
                      : () => showAttachmentsDialog(
                            context,
                            entityType: 'Voucher',
                            entityId: editTarget.id,
                            title: 'Attachments — ${editTarget.voucherNo}',
                          ),
                ),
                ListToolbarAction(
                  icon: Icons.delete_outline,
                  label: (actionItems.length == 1 && isSelectedDraft)
                      ? 'Delete Draft'
                      : 'Delete / Reverse',
                  isDestructive: true,
                  tooltip: (actionItems.length == 1 &&
                          actionItems.first.isAudited)
                      ? 'Locked: Audited'
                      : 'Delete / Reverse (Del)',
                  onPressed: (actionItems.isEmpty ||
                          (actionItems.length == 1 &&
                              (isSelectedReversed ||
                                  actionItems.first.isAudited)))
                      ? null
                      : () => _deleteSelectedVouchers(actionItems),
                ),
              ],
              trailingWidgets: [
                ReportExportMenu(
                  enabled: filtered.isNotEmpty,
                  onBuildData: () {
                    final exportItems =
                        checkedItems.isNotEmpty ? checkedItems : filtered;
                    final comp =
                        ref.read(companyMasterControllerProvider).company;
                    final companyName = comp?.companyName.isNotEmpty == true
                        ? comp!.companyName
                        : ref
                            .read(authNotifierProvider)
                            .activeContext
                            ?.company
                            .companyName;
                    return TabularExportData(
                      fileBaseName: '${voucherType}_Vouchers',
                      title: '$voucherType Vouchers Register',
                      companyName: companyName,
                      subtitle: (_fromDate != null || _toDate != null)
                          ? 'Period: ${_fromDate != null ? SmartDateParser.formatDdMmYyyy(_fromDate!) : '...'} to ${_toDate != null ? SmartDateParser.formatDdMmYyyy(_toDate!) : '...'}'
                          : null,
                      headers: const [
                        'Voucher No',
                        'Date',
                        'Type',
                        'Narration',
                        'Amount',
                        'Status',
                      ],
                      numericColumns: const [
                        false,
                        false,
                        false,
                        false,
                        true,
                        false,
                      ],
                      rows: _voucherPdfRows(
                        exportItems,
                        includeCurrencyPrefix: false,
                      ),
                      footerRow: _voucherFooterRow(
                        exportItems,
                        includeCurrencyPrefix: false,
                      ),
                    );
                  },
                ),
                TypeToFindChip(
                  controller: _typeToFind,
                  onClear: () => _typeToFind.clear(
                    onStateChanged: () { if (mounted) setState(() {}); },
                  ),
                ),
                TableDateRangeBar(
                  fromDate: _fromDate,
                  toDate: _toDate,
                  onFromChanged: (d) => setState(() {
                    _fromDate = d;
                    _vouchersNav.reset();
                  }),
                  onToChanged: (d) => setState(() {
                    _toDate = d;
                    _vouchersNav.reset();
                  }),
                  onClear: () => setState(() {
                    _fromDate = null;
                    _toDate = null;
                    _vouchersNav.reset();
                  }),
                ),
              ],
            ),
            const SizedBox(height: 12),
            if (fillHeight)
              Expanded(child: listCard)
            else
              listCard,
          ],
        );
      },
      loading: () => const Card(
        child: CheckBookLoadingView(message: 'Loading vouchers...'),
      ),
      error: (err, _) => Card(
        child: Padding(
          padding: const EdgeInsets.all(20),
          child: Row(
            children: [
              const Icon(Icons.error_outline, color: AppTheme.statusError),
              const SizedBox(width: 12),
              Expanded(child: Text('Failed to load vouchers: $err')),
              TextButton(onPressed: _refresh, child: const Text('Retry')),
            ],
          ),
        ),
      ),
    );
  }

  Widget _buildVirtualizedVouchersTable({
    required List<VoucherResponseDto> filtered,
    required int selectedIdx,
    required String? currentUserRole,
    required String? currentUsername,
    required void Function(int col, bool asc) onSort,
    double? maxHeight,
  }) {
    return VirtualizedDataTable(
      rowHeight: 42.0,
      headerHeight: 38.0,
      maxHeight: maxHeight,
      sortColumnIndex: _sortColumnIndex,
      sortAscending: _sortAscending,
      onSort: onSort,
      showCheckboxColumn: true,
      activeIndex: selectedIdx,
      onSelectAll: (selectAll) {
        setState(() {
          if (selectAll == true) {
            _selectedIds.addAll(filtered.map((v) => v.id));
            if (_activeId == null && filtered.isNotEmpty) {
              _activeId = filtered.first.id;
            }
          } else {
            _selectedIds.removeAll(filtered.map((v) => v.id));
          }
        });
      },
      isRowChecked: (idx) => _selectedIds.contains(filtered[idx].id),
      onRowCheckChanged: (idx, checked) {
        final v = filtered[idx];
        setState(() {
          _activeId = v.id;
          _vouchersNav.setSelectedIndex(
            idx,
            itemCount: filtered.length,
            scroll: false,
          );
          if (checked == true) {
            _selectedIds.add(v.id);
          } else {
            _selectedIds.remove(v.id);
          }
        });
      },
      isRowSelected: (idx) {
        final v = filtered[idx];
        final isChecked = _selectedIds.contains(v.id);
        final isCursor =
            _activeId != null ? v.id == _activeId : idx == selectedIdx;
        return isChecked || isCursor;
      },
      onRowTap: (idx) {
        final v = filtered[idx];
        final isDouble = _vouchersNav.registerTap(
          idx,
          itemCount: filtered.length,
          scroll: false,
        );
        final willCheck = !_selectedIds.contains(v.id);
        setState(() {
          _activeId = v.id;
          if (willCheck) {
            _selectedIds.add(v.id);
          } else {
            _selectedIds.remove(v.id);
          }
        });
        if (isDouble) {
          _openEditDialog(v);
        }
      },
      columns: const [
        VirtualizedColumn(
          label: Text('Voucher No'),
          minWidth: 130,
          flex: 2,
          sortable: true,
        ),
        VirtualizedColumn(
          label: Text('Date'),
          width: 100,
          sortable: true,
        ),
        VirtualizedColumn(
          label: Text('Mode / Instrument'),
          width: 145,
          sortable: true,
        ),
        VirtualizedColumn(
          label: Text('Narration'),
          minWidth: 180,
          flex: 3,
          sortable: true,
        ),
        VirtualizedColumn(
          label: Text('Amount'),
          width: 130,
          numeric: true,
          sortable: true,
        ),
        VirtualizedColumn(
          label: Text('Status'),
          width: 96,
          sortable: true,
        ),
        VirtualizedColumn(
          label: Text('Audit'),
          width: 165,
          sortable: true,
        ),
      ],
      itemCount: filtered.length,
      rowBuilder: (context, idx) {
        final v = filtered[idx];
        final isChecked = _selectedIds.contains(v.id);
        final isCursor =
            _activeId != null ? v.id == _activeId : idx == selectedIdx;
        final dateStr = SmartDateParser.formatDdMmYyyy(v.voucherDate);
        final instrument = [
          if (v.instrumentType != null && v.instrumentType!.isNotEmpty)
            v.instrumentType!,
          if (v.instrumentNo != null && v.instrumentNo!.isNotEmpty)
            '#${v.instrumentNo}',
        ].join(' ');
        final isDraft = v.status.toLowerCase() == 'draft';
        final isReversed = v.status.toLowerCase() == 'reversed';

        return [
          KeyboardRowLeadCell(
            rowKey: _vouchersNav.keyForRow(idx),
            isSelected: isCursor || isChecked,
            child: Text(
              v.voucherNo,
              maxLines: 1,
              overflow: TextOverflow.ellipsis,
              style: const TextStyle(fontWeight: FontWeight.w600),
            ),
          ),
          Text(dateStr, maxLines: 1, overflow: TextOverflow.ellipsis),
          Text(
            instrument.isEmpty ? 'Cash' : instrument,
            maxLines: 1,
            overflow: TextOverflow.ellipsis,
          ),
          Text(
            v.narration.isEmpty ? '—' : v.narration,
            maxLines: 1,
            overflow: TextOverflow.ellipsis,
          ),
          Text(
            '₹${v.totalAmount.toStringAsFixed(2)}',
            maxLines: 1,
            overflow: TextOverflow.ellipsis,
            style: AppTheme.tabularNumber.copyWith(fontWeight: FontWeight.w600),
          ),
          Text(
            v.status,
            maxLines: 1,
            overflow: TextOverflow.ellipsis,
            style: TextStyle(
              fontWeight: FontWeight.w600,
              color: isReversed
                  ? AppTheme.statusError
                  : (isDraft ? AppTheme.statusWarning : AppTheme.statusSuccess),
            ),
          ),
          AuditTickCell(
            isAudited: v.isAudited,
            auditedBy: v.auditedBy,
            auditedAt: v.auditedAt,
            lastAuditUnlockReason: v.lastAuditUnlockReason,
            requiresReAudit: v.requiresReAudit,
            createdBy: v.createdBy,
            userRole: currentUserRole,
            currentUsername: currentUsername,
            disabled: isReversed || v.isAutoGenerated,
            onAudit: () => _auditVoucher(v),
            onUnlock: () => _unlockVoucherAudit(v),
          ),
        ];
      },
    );
  }

  Widget _buildReconciliationTab() {
    final chequesAsync = ref.watch(pendingChequesProvider);
    return Column(
      crossAxisAlignment: CrossAxisAlignment.start,
      children: [
        chequesAsync.when(
          data: (cheques) {
            if (cheques.isEmpty) {
              return const Card(
                child: Padding(
                  padding: EdgeInsets.all(40),
                  child: Center(
                    child: Column(
                      mainAxisSize: MainAxisSize.min,
                      children: [
                        Icon(Icons.check_circle_outline,
                            size: 40, color: AppTheme.statusSuccess),
                        SizedBox(height: 12),
                        Text('No pending cheques to reconcile.'),
                      ],
                    ),
                  ),
                ),
              );
            }

            return Card(
              child: DualAxisScrollView(
                maxHeight: 540,
                child: DataTable(
                  headingRowColor: WidgetStateProperty.all(
                    Theme.of(context).brightness == Brightness.dark
                        ? const Color(0xFF1E293B)
                        : AppTheme.bgPage,
                  ),
                  dataRowColor: keyboardDataRowColor(),
                  columns: const [
                    DataColumn(label: Text('Voucher No')),
                    DataColumn(label: Text('Type')),
                    DataColumn(label: Text('Cheque No')),
                    DataColumn(label: Text('Cheque Date')),
                    DataColumn(label: Text('Narration')),
                    DataColumn(label: Text('Amount'), numeric: true),
                    DataColumn(label: Text('Action')),
                  ],
                  rows: List.generate(cheques.length, (idx) {
                    final c = cheques[idx];
                    final isSelectedRow =
                        idx == _chequesNav.clampedIndex(cheques.length);
                    final chqDate = c.instrumentDate != null
                        ? c.instrumentDate!.toIso8601String().split('T').first
                        : c.voucherDate.toIso8601String().split('T').first;
                    return DataRow(
                      selected: isSelectedRow,
                      onSelectChanged: (_) {
                        final isDouble = _chequesNav.registerTap(
                          idx,
                          itemCount: cheques.length,
                          scroll: false,
                        );
                        setState(() {});
                        if (isDouble) {
                          _reconcileCheque(c);
                        }
                      },
                      cells: [
                        DataCell(
                          KeyboardRowLeadCell(
                            rowKey: _chequesNav.keyForRow(idx),
                            isSelected: isSelectedRow,
                            child: Text(c.voucherNo,
                                style: const TextStyle(
                                    fontWeight: FontWeight.w600)),
                          ),
                        ),
                        DataCell(Text(c.voucherType)),
                        DataCell(Text(c.instrumentNo ?? '—')),
                        DataCell(Text(chqDate)),
                        DataCell(Text(c.narration.isEmpty ? '—' : c.narration)),
                        DataCell(Text(
                          '₹${c.amount.toStringAsFixed(2)}',
                          style: const TextStyle(fontWeight: FontWeight.w600),
                        )),
                        DataCell(ElevatedButton(
                          style: ElevatedButton.styleFrom(
                              minimumSize: const Size(100, 34)),
                          onPressed: () => _reconcileCheque(c),
                          child: const Text('Reconcile'),
                        )),
                      ],
                    );
                  }),
                ),
              ),
            );
          },
          loading: () => const Card(
            child: CheckBookLoadingView(message: 'Loading pending cheques...'),
          ),
          error: (err, _) => Card(
            child: Padding(
              padding: const EdgeInsets.all(20),
              child: Row(
                children: [
                  const Icon(Icons.error_outline, color: AppTheme.statusError),
                  const SizedBox(width: 12),
                  Expanded(child: Text('Failed to load pending cheques: $err')),
                  TextButton(onPressed: _refresh, child: const Text('Retry')),
                ],
              ),
            ),
          ),
        ),
        const SizedBox(height: 16),
        const BankStatementReconSection(),
      ],
    );
  }
}
