import 'package:flutter/services.dart';
import 'package:flutter_riverpod/flutter_riverpod.dart';
import 'package:material_ui/material_ui.dart';
import 'package:phosphoricons_flutter/phosphoricons_flutter.dart';

import '../../../app/theme/theme.dart';
import '../../../core/constants/indian_gst_states.dart';
import '../../../core/network/api_error.dart';
import '../../../core/shortcuts/app_shortcuts.dart';
import '../../../core/shortcuts/keyboard_list_navigator.dart';
import '../../../core/shortcuts/type_to_find_controller.dart';
import '../../../core/storage/ui_preferences_storage.dart';
import '../../../core/utils/inr_format.dart';
import '../../../core/utils/list_pdf_helper.dart';
import '../../../core/utils/table_sort_helper.dart';
import '../../../core/utils/tabular_export_helper.dart';
import '../../../core/widgets/checkbook_loading.dart';
import '../../../core/widgets/compact_screen_header.dart';
import '../../../core/widgets/confirm_discard_dialog.dart';
import '../../../core/widgets/indian_state_dropdown.dart';
import '../../../core/widgets/list_action_toolbar.dart';
import '../../../core/widgets/searchable_entity_dropdown.dart';
import '../../../core/widgets/smart_date_field.dart';
import '../../../core/widgets/virtualized_data_table.dart';
import '../../company/presentation/company_master_controller.dart';
import '../../import/presentation/bulk_import_dialog.dart';
import '../../inventory/domain/inventory_models.dart';
import '../../inventory/presentation/inventory_providers.dart';
import '../../sales/data/invoice_repository.dart';
import '../../sales/domain/invoice_models.dart';
import '../data/party_repository.dart';
import '../domain/party_models.dart';
import 'party_providers.dart';

part 'parts/party_form_dialog.dart';
part 'parts/party_group_and_price_dialogs.dart';

enum _AccountFilter {
  all('All'),
  customers('Customers (Debtors)'),
  suppliers('Suppliers (Creditors)'),
  expenses('Expenses'),
  partners('Partners & Capital'),
  cashBank('Cash & Bank');

  const _AccountFilter(this.label);
  final String label;
}

const List<String> _fallbackAccountGroups = [
  'Sundry Debtors',
  'Sundry Creditors',
  'Cash-in-hand',
  'Bank Accounts',
  'Direct Expenses',
  'Indirect Expenses',
  'Direct Incomes',
  'Indirect Incomes',
  'Capital Account',
  'Partner Remuneration',
  'Partner Drawings',
  'Loans (Liability)',
  'Fixed Assets',
  'Duties & Taxes',
  'Current Assets',
  'Current Liabilities',
];

class PartyMasterScreen extends ConsumerStatefulWidget {
  const PartyMasterScreen({super.key, this.isSupplier, this.initialTab = 0});

  final bool? isSupplier;
  final int initialTab;

  @override
  ConsumerState<PartyMasterScreen> createState() => _PartyMasterScreenState();
}

class _PartyMasterScreenState extends ConsumerState<PartyMasterScreen> {
  final _partiesNav = KeyboardListNavigationController();
  final _groupsNav = KeyboardListNavigationController();
  final _typeToFind = TypeToFindController();
  bool _includeInactiveGroups = false;
  late int _selectedTab;
  late _AccountFilter _filter;

  int _partySortCol = 0;
  bool _partySortAsc = true;
  int _groupSortCol = 0;
  bool _groupSortAsc = true;

  List<PartyDto> _lastFilteredParties = const [];
  List<AccountGroupDto> _lastFilteredGroups = const [];
  final Set<int> _selectedIds = {};
  int? _activeId;

  KeyboardListNavigationController get _activeNav =>
      _selectedTab == 0 ? _partiesNav : _groupsNav;

  @override
  void initState() {
    super.initState();
    _selectedTab = widget.initialTab.clamp(0, 1);
    _filter = widget.isSupplier == true
        ? _AccountFilter.suppliers
        : (widget.isSupplier == false
              ? _AccountFilter.customers
              : _AccountFilter.all);
    HardwareKeyboard.instance.addHandler(_onHardwareKeyEvent);
  }

  @override
  void didUpdateWidget(covariant PartyMasterScreen oldWidget) {
    super.didUpdateWidget(oldWidget);
    if (oldWidget.initialTab != widget.initialTab) {
      _selectedTab = widget.initialTab.clamp(0, 1);
    }
    if (oldWidget.isSupplier != widget.isSupplier) {
      _filter = widget.isSupplier == true
          ? _AccountFilter.suppliers
          : (widget.isSupplier == false
                ? _AccountFilter.customers
                : _AccountFilter.all);
    }
  }

  @override
  void dispose() {
    HardwareKeyboard.instance.removeHandler(_onHardwareKeyEvent);
    _typeToFind.dispose();
    _partiesNav.dispose();
    _groupsNav.dispose();
    super.dispose();
  }

  bool _onHardwareKeyEvent(KeyEvent event) {
    if (!mounted ||
        !TickerMode.valuesOf(context).enabled ||
        event is! KeyDownEvent) {
      return false;
    }
    final route = ModalRoute.of(context);
    if (route != null && !route.isCurrent) return false;

    final key = event.logicalKey;
    final ctrl = isPrimaryModifierPressed();
    final alt = isAltPressed();
    final shift = isShiftPressed();
    final typing = isTextInputFocused();

    if (key == LogicalKeyboardKey.insert && !ctrl && !alt) {
      if (_selectedTab == 0) {
        _openPartyDialog();
      } else {
        _openGroupDialog();
      }
      return true;
    }
    if (alt && shift && !ctrl && key == LogicalKeyboardKey.keyI) {
      _openBulkImport();
      return true;
    }
    if (alt && !shift && !ctrl && key == LogicalKeyboardKey.keyU) {
      _refresh();
      return true;
    }
    if (!typing && !ctrl && !alt) {
      if (key == LogicalKeyboardKey.digit1 ||
          key == LogicalKeyboardKey.numpad1) {
        setState(() {
          _selectedTab = 0;
          _partiesNav.reset();
          _typeToFind.clear();
        });
        return true;
      }
      if (key == LogicalKeyboardKey.digit2 ||
          key == LogicalKeyboardKey.numpad2) {
        setState(() {
          _selectedTab = 1;
          _groupsNav.reset();
          _typeToFind.clear();
        });
        return true;
      }
    }

    if (_selectedTab == 0) {
      if (_typeToFind.handleKeyEvent<PartyDto>(
        event,
        items: _lastFilteredParties,
        candidates: (p) => [
          p.partyName,
          p.contactPerson,
          p.accountGroup,
          p.city ?? '',
        ],
        nav: _partiesNav,
        onStateChanged: () {
          if (mounted) setState(() {});
        },
      )) {
        return true;
      }
    } else {
      if (_typeToFind.handleKeyEvent<AccountGroupDto>(
        event,
        items: _lastFilteredGroups,
        candidates: (g) => [g.groupName, g.nature, g.parentGroupName],
        nav: _groupsNav,
        onStateChanged: () {
          if (mounted) setState(() {});
        },
      )) {
        return true;
      }
    }

    final activeLen = _selectedTab == 0
        ? _lastFilteredParties.length
        : _lastFilteredGroups.length;
    if (_activeNav.handleKeyEvent(
      event,
      itemCount: activeLen,
      onStateChanged: () {
        if (mounted) setState(() {});
      },
      onOpenOrSelect: isActionButtonFocused()
          ? null
          : (index) {
              if (_selectedTab == 0) {
                _openPartyDialog(existing: _lastFilteredParties[index]);
              } else {
                _openGroupDialog(existing: _lastFilteredGroups[index]);
              }
            },
      onEdit: (index) {
        if (_selectedTab == 0) {
          _openPartyDialog(existing: _lastFilteredParties[index]);
        } else {
          _openGroupDialog(existing: _lastFilteredGroups[index]);
        }
      },
    )) {
      return true;
    }

    if (!typing && !ctrl && !alt && activeLen > 0) {
      if (key == LogicalKeyboardKey.delete && !shift) {
        final idx = _activeNav.clampedIndex(activeLen);
        if (_selectedTab == 0) {
          _deleteParty(_lastFilteredParties[idx]);
        } else {
          _deleteGroup(_lastFilteredGroups[idx]);
        }
        return true;
      }
    }
    return false;
  }

  void _refresh() {
    if (_selectedTab == 0) {
      ref.invalidate(partiesListProvider);
    } else {
      ref.invalidate(accountGroupsListProvider);
      ref.invalidate(accountGroupsIncludingInactiveProvider);
    }
  }

  bool _matchesFilter(PartyDto p) {
    final grp = p.accountGroup.toLowerCase();
    final type = p.partyType.toLowerCase();
    switch (_filter) {
      case _AccountFilter.all:
        return true;
      case _AccountFilter.customers:
        return grp == 'sundry debtors' || (grp.isEmpty && type == 'customer');
      case _AccountFilter.suppliers:
        return grp == 'sundry creditors' || (grp.isEmpty && type == 'supplier');
      case _AccountFilter.expenses:
        return grp.contains('expense');
      case _AccountFilter.partners:
        return grp.contains('capital') || grp.contains('partner');
      case _AccountFilter.cashBank:
        return grp == 'cash-in-hand' || grp == 'bank accounts';
    }
  }

  Future<void> _openPartyDialog({PartyDto? existing}) async {
    final defaultGroup = _filter == _AccountFilter.suppliers
        ? 'Sundry Creditors'
        : 'Sundry Debtors';
    final saved = await showDialog<bool>(
      context: context,
      builder: (ctx) => _PartyFormDialog(
        defaultAccountGroup: defaultGroup,
        existing: existing,
      ),
    );
    if (!mounted) return;
    if (saved == true) {
      ref.invalidate(partiesListProvider);
    }
  }

  Future<void> _openPriceListDialog(PartyDto party) async {
    await showDialog<void>(
      context: context,
      builder: (ctx) => _PartyPriceListDialog(party: party),
    );
  }

  Future<void> _deleteParty(PartyDto party) async {
    final confirmed = await showDialog<bool>(
      context: context,
      builder: (ctx) => AlertDialog(
        title: const Text('Delete Account'),
        content: Text('Delete "${party.partyName}"? This cannot be undone.'),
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
    if (confirmed != true) return;

    try {
      await ref.read(partyRepositoryProvider).deleteParty(party.id);
      if (!mounted) return;
      ScaffoldMessenger.of(context)
          .showSnackBar(SnackBar(content: Text('${party.partyName} deleted.')));
      ref.invalidate(partiesListProvider);
    } catch (e) {
      if (!mounted) return;
      ScaffoldMessenger.of(context).showSnackBar(
        SnackBar(
          backgroundColor: AppTheme.statusError,
          content: Text(toApiException(e, fallback: 'Delete failed.').message),
        ),
      );
    }
  }

  Future<void> _deleteSelectedParties(List<PartyDto> items) async {
    if (items.isEmpty) return;
    if (items.length == 1) {
      await _deleteParty(items.first);
      return;
    }
    final confirmed = await showDialog<bool>(
      context: context,
      builder: (ctx) => AlertDialog(
        title: const Text('Delete Accounts'),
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
            message: 'Deleting ${items.length} selected items...',
          ),
        );
      },
    );

    int deleted = 0;
    int failed = items.length;
    String? errorMsg;
    try {
      final result = await ref
          .read(partyRepositoryProvider)
          .bulkDeleteParties(items.map((p) => p.id).toList());
      deleted = result.deletedCount;
      failed = result.failedCount;
      for (final p in items) {
        _selectedIds.remove(p.id);
        if (_activeId == p.id) _activeId = null;
      }
    } catch (e) {
      errorMsg = toApiException(e, fallback: 'Bulk delete failed.').message;
    } finally {
      progressDone = true;
      if (progressCtx != null && progressCtx!.mounted) {
        Navigator.of(progressCtx!).pop();
      }
    }

    ref.invalidate(partiesListProvider);
    if (!mounted) return;
    setState(() {});
    final msg =
        errorMsg ??
        (failed == 0
            ? 'Deleted $deleted selected items.'
            : 'Deleted $deleted items; $failed could not be deleted (in use or restricted).');
    ScaffoldMessenger.of(context).showSnackBar(
      SnackBar(
        content: Text(msg),
        backgroundColor: errorMsg != null
            ? AppTheme.statusError
            : (failed == 0 ? AppTheme.statusSuccess : AppTheme.statusWarning),
      ),
    );
  }

  List<List<String>> _partyPdfRows(
    List<PartyDto> items, {
    required bool isGstCompany,
  }) => [
    for (final p in items)
      [
        p.partyName,
        p.accountGroup.isNotEmpty ? p.accountGroup : p.partyType,
        p.city ?? '-',
        p.mobileNo.isEmpty ? '-' : p.mobileNo,
        if (isGstCompany)
          p.gstin.isEmpty ? (p.pan.isEmpty ? '-' : p.pan) : p.gstin,
        '${p.openingBalance.toStringAsFixed(2)} ${p.openingBalanceType}',
      ],
  ];

  List<String> _partyFooterRow(
    List<PartyDto> items, {
    required bool isGstCompany,
  }) {
    final openDr = items
        .where((p) => p.openingBalanceType.toUpperCase() == 'DB')
        .fold<double>(0, (s, p) => s + p.openingBalance);
    final openCr = items
        .where((p) => p.openingBalanceType.toUpperCase() != 'DB')
        .fold<double>(0, (s, p) => s + p.openingBalance);
    return [
      'Grand Total (${items.length} Accounts)',
      '',
      '',
      '',
      if (isGstCompany) '',
      'Dr ${openDr.toStringAsFixed(2)} / Cr ${openCr.toStringAsFixed(2)}',
    ];
  }

  Future<void> _printSelectedParties(List<PartyDto> items) async {
    final isGstCompany = ref.read(isGstCompanyProvider);
    final companyName = ref
        .read(companyMasterControllerProvider)
        .company
        ?.companyName;
    await printSummaryTablePdf(
      fileName: 'Accounts_Summary.pdf',
      title: 'Accounts & Parties Summary',
      companyName: companyName,
      headers: [
        'Firm Name',
        'Group',
        'City',
        'Mobile',
        if (isGstCompany) 'GSTIN / PAN',
        'Opening Bal.',
      ],
      numericColumns: [false, false, false, false, if (isGstCompany) false, true],
      rows: _partyPdfRows(items, isGstCompany: isGstCompany),
      footerRow: _partyFooterRow(items, isGstCompany: isGstCompany),
    );
  }

  Future<void> _shareSelectedParties(List<PartyDto> items) async {
    final isGstCompany = ref.read(isGstCompanyProvider);
    final companyName = ref
        .read(companyMasterControllerProvider)
        .company
        ?.companyName;
    await shareSummaryTablePdf(
      fileName: 'Accounts_Summary.pdf',
      title: 'Accounts & Parties Summary',
      companyName: companyName,
      headers: [
        'Firm Name',
        'Group',
        'City',
        'Mobile',
        if (isGstCompany) 'GSTIN / PAN',
        'Opening Bal.',
      ],
      numericColumns: [false, false, false, false, if (isGstCompany) false, true],
      rows: _partyPdfRows(items, isGstCompany: isGstCompany),
      footerRow: _partyFooterRow(items, isGstCompany: isGstCompany),
    );
  }

  Future<void> _openGroupDialog({AccountGroupDto? existing}) async {
    final saved = await showDialog<bool>(
      context: context,
      builder: (ctx) => _AccountGroupDialog(existing: existing),
    );
    if (!mounted) return;
    if (saved == true) {
      ref.invalidate(accountGroupsListProvider);
      ref.invalidate(accountGroupsIncludingInactiveProvider);
    }
  }

  Future<void> _setGroupActive(AccountGroupDto group, bool active) async {
    try {
      final repo = ref.read(partyRepositoryProvider);
      if (active) {
        await repo.reactivateAccountGroup(group.id);
      } else {
        await repo.deactivateAccountGroup(group.id);
      }
      if (!mounted) return;
      ScaffoldMessenger.of(context).showSnackBar(
        SnackBar(
          content: Text(
            active
                ? '${group.groupName} reactivated.'
                : '${group.groupName} deactivated (existing ledger reports preserved).',
          ),
        ),
      );
      ref.invalidate(accountGroupsListProvider);
      ref.invalidate(accountGroupsIncludingInactiveProvider);
    } catch (e) {
      if (!mounted) return;
      ScaffoldMessenger.of(context).showSnackBar(
        SnackBar(
          backgroundColor: AppTheme.statusError,
          content: Text(
            toApiException(e, fallback: 'Failed to update status.').message,
          ),
        ),
      );
    }
  }

  Future<void> _deleteGroup(AccountGroupDto group) async {
    if (group.linkedAccountCount > 0) {
      final action = await showDialog<String>(
        context: context,
        builder: (ctx) => AlertDialog(
          title: const Text('Account Group In Use'),
          content: Text(
            '"${group.groupName}" has ${group.linkedAccountCount} linked account(s), so it cannot be permanently deleted. Would you like to deactivate it instead?\n\nDeactivating preserves historical financial reports while preventing new accounts from choosing this group.',
          ),
          actions: [
            TextButton(
              onPressed: () => Navigator.of(ctx).pop('cancel'),
              child: const Text('Cancel'),
            ),
            if (group.isActive)
              ElevatedButton(
                style: ElevatedButton.styleFrom(
                  backgroundColor: AppTheme.statusWarning,
                  minimumSize: const Size(120, 40),
                ),
                onPressed: () => Navigator.of(ctx).pop('deactivate'),
                child: const Text('Deactivate'),
              ),
          ],
        ),
      );
      if (!mounted) return;
      if (action == 'deactivate') {
        await _setGroupActive(group, false);
      }
      return;
    }

    final confirmed = await showDialog<bool>(
      context: context,
      builder: (ctx) => AlertDialog(
        title: const Text('Delete Account Group'),
        content: Text(
          group.isSystem
              ? 'Delete unused system group "${group.groupName}"? It will not be re-created automatically.'
              : 'Delete "${group.groupName}"?',
        ),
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
    if (confirmed != true) return;

    try {
      await ref.read(partyRepositoryProvider).deleteAccountGroup(group.id);
      if (!mounted) return;
      ScaffoldMessenger.of(context)
          .showSnackBar(SnackBar(content: Text('${group.groupName} deleted.')));
      ref.invalidate(accountGroupsListProvider);
      ref.invalidate(accountGroupsIncludingInactiveProvider);
    } catch (e) {
      if (!mounted) return;
      final msg = e.toString().toLowerCase();
      if (msg.contains('in use') ||
          msg.contains('group_in_use') ||
          msg.contains('linked') ||
          msg.contains('deactivate') ||
          msg.contains('journal')) {
        final deactivateInstead = await showDialog<bool>(
          context: context,
          builder: (ctx) => AlertDialog(
            title: const Text('Group In Use'),
            content: Text(
              '"${group.groupName}" is referenced by existing accounts or journal entries and cannot be deleted. Deactivate it instead?',
            ),
            actions: [
              TextButton(
                onPressed: () => Navigator.of(ctx).pop(false),
                child: const Text('Cancel'),
              ),
              ElevatedButton(
                onPressed: () => Navigator.of(ctx).pop(true),
                child: const Text('Deactivate Instead'),
              ),
            ],
          ),
        );
        if (!mounted) return;
        if (deactivateInstead == true) {
          await _setGroupActive(group, false);
        }
        return;
      }
      if (!mounted) return;
      ScaffoldMessenger.of(context).showSnackBar(
        SnackBar(
          backgroundColor: AppTheme.statusError,
          content: Text(toApiException(e, fallback: 'Delete failed.').message),
        ),
      );
    }
  }

  Future<void> _openBulkImport() async {
    final entityType = switch (_filter) {
      _AccountFilter.suppliers => 'Supplier',
      _AccountFilter.expenses ||
      _AccountFilter.partners ||
      _AccountFilter.cashBank => 'Account',
      _ => 'Customer',
    };
    final imported = await showBulkImportDialog(
      context,
      entityType: entityType,
    );
    if (!mounted) return;
    if (imported == true) _refresh();
  }

  @override
  Widget build(BuildContext context) {
    final partiesAsync = ref.watch(partiesListProvider);
    final groupsAsync = ref.watch(
      _includeInactiveGroups
          ? accountGroupsIncludingInactiveProvider
          : accountGroupsListProvider,
    );

    final allParties = partiesAsync.when(
      skipLoadingOnRefresh: false,
      data: (list) => list,
      loading: () => const <PartyDto>[],
      error: (_, _) => const <PartyDto>[],
    );
    final currentFilteredParties = TableSortHelper.sortedList<PartyDto>(
      allParties.where(_matchesFilter),
      ascending: _partySortAsc,
      compare: (a, b) => switch (_partySortCol) {
        0 => TableSortHelper.compareStrings(a.partyName, b.partyName),
        1 => TableSortHelper.compareStrings(a.accountGroup, b.accountGroup),
        2 => TableSortHelper.compareNums(a.openingBalance, b.openingBalance),
        _ => TableSortHelper.compareStrings(a.partyName, b.partyName),
      },
    );

    final allGroups = groupsAsync.asData?.value ?? const <AccountGroupDto>[];
    final currentFilteredGroups = TableSortHelper.sortedList<AccountGroupDto>(
      allGroups,
      ascending: _groupSortAsc,
      compare: (a, b) => switch (_groupSortCol) {
        0 => TableSortHelper.compareStrings(a.groupName, b.groupName),
        1 => TableSortHelper.compareStrings(a.nature, b.nature),
        2 => TableSortHelper.compareStrings(
          a.parentGroupName,
          b.parentGroupName,
        ),
        3 => TableSortHelper.compareBools(a.isSystem, b.isSystem),
        4 => TableSortHelper.compareNums(
          a.linkedAccountCount,
          b.linkedAccountCount,
        ),
        _ => TableSortHelper.compareStrings(a.groupName, b.groupName),
      },
    );

    _lastFilteredParties = currentFilteredParties;
    _lastFilteredGroups = currentFilteredGroups;

    return Padding(
      padding: const EdgeInsets.fromLTRB(16, 8, 16, 16),
      child: Column(
        crossAxisAlignment: CrossAxisAlignment.stretch,
        children: [
          CompactScreenHeader(
            title: widget.isSupplier == true
                ? 'Suppliers'
                : (widget.isSupplier == false
                      ? 'Customers'
                      : 'Account Master'),
            subtitle:
                'Unified Account & Party Masters — Debtors, Creditors, Expenses, Capital & Account Groups.',
            isCompactDensity: ref.watch(uiPreferencesProvider).isCompactDensity,
            actions: [
              ShortcutTooltip.fromId(
                shortcutId: 'list.refresh',
                fallbackLabel: 'Refresh',
                child: OutlinedButton.icon(
                  onPressed: _refresh,
                  icon: const Icon(Icons.refresh, size: 16),
                  label: const Text('Refresh'),
                ),
              ),
              if (_selectedTab == 0)
                ShortcutTooltip.fromId(
                  shortcutId: 'list.bulk_import',
                  fallbackLabel: 'Bulk Import',
                  child: OutlinedButton.icon(
                    onPressed: _openBulkImport,
                    icon: const Icon(Icons.upload_file_outlined, size: 16),
                    label: const Text('Import (Excel / PDF / Photo)'),
                  ),
                ),
              ShortcutTooltip.fromId(
                shortcutId: 'list.new',
                fallbackLabel: _selectedTab == 0
                    ? 'Add Account'
                    : 'Add Group',
                child: ElevatedButton.icon(
                  onPressed: () => _selectedTab == 0
                      ? _openPartyDialog()
                      : _openGroupDialog(),
                  icon: const Icon(Icons.add, size: 17),
                  label: Text(
                    _selectedTab == 0 ? 'Add Account' : 'Add Group',
                  ),
                ),
              ),
            ],
          ),
          const SizedBox(height: 8),

          // Sub-Tabs: 1. Party / Accounts | 2. Account Group
          Wrap(
            spacing: 8,
            runSpacing: 6,
            children: [
              _SubTabChip(
                label: 'Party / Accounts',
                icon: PhosphorIconsRegular.users,
                selected: _selectedTab == 0,
                onTap: () => setState(() {
                  _selectedTab = 0;
                  _partiesNav.reset();
                }),
              ),
              _SubTabChip(
                label: 'Account Group',
                icon: PhosphorIconsRegular.folders,
                selected: _selectedTab == 1,
                onTap: () => setState(() {
                  _selectedTab = 1;
                  _groupsNav.reset();
                }),
              ),
            ],
          ),
          const SizedBox(height: 8),

          if (_selectedTab == 0) ...[
            // Account Group filter chips
            Wrap(
              spacing: 8,
              runSpacing: 6,
              children: [
                for (final f in _AccountFilter.values)
                  ChoiceChip(
                    label: Text(f.label),
                    selected: _filter == f,
                    onSelected: (_) => setState(() {
                      _filter = f;
                      _partiesNav.reset();
                    }),
                  ),
              ],
            ),
            const SizedBox(height: 8),
          ] else ...[
            Wrap(
              spacing: 8,
              runSpacing: 6,
              crossAxisAlignment: WrapCrossAlignment.center,
              children: [
                FilterChip(
                  label: const Text('Show Inactive Groups'),
                  selected: _includeInactiveGroups,
                  onSelected: (v) => setState(() {
                    _includeInactiveGroups = v;
                    _groupsNav.reset();
                  }),
                ),
                Text(
                  '↑/↓ navigate · Enter/F2 edit · Del delete unused',
                  style: Theme.of(context).textTheme.bodySmall,
                ),
              ],
            ),
            const SizedBox(height: 8),
          ],

          Expanded(
            child: _selectedTab == 0
                ? _buildAccountsList(partiesAsync, currentFilteredParties)
                : _buildGroupsList(groupsAsync, currentFilteredGroups),
          ),
        ],
      ),
    );
  }

  Widget _buildAccountsList(
    AsyncValue<List<PartyDto>> partiesAsync,
    List<PartyDto> filtered,
  ) {
    final selectedIdx = _partiesNav.clampedIndex(filtered.length);
    final checkedItems = filtered
        .where((p) => _selectedIds.contains(p.id))
        .toList();
    final cursorItem = _activeId != null
        ? filtered.where((p) => p.id == _activeId).firstOrNull
        : (filtered.isNotEmpty ? filtered[selectedIdx] : null);
    final editTarget =
        cursorItem ?? (checkedItems.isNotEmpty ? checkedItems.first : null);
    final actionItems = checkedItems.isNotEmpty
        ? checkedItems
        : (editTarget != null ? [editTarget] : <PartyDto>[]);
    final canPriceList =
        editTarget != null &&
        (editTarget.partyType.toLowerCase() == 'customer' ||
            editTarget.accountGroup.toLowerCase() == 'sundry debtors');

    void onSort(int col, bool asc) {
      setState(() {
        _partySortCol = col;
        _partySortAsc = asc;
        _partiesNav.reset();
      });
    }

    return partiesAsync.when(
      skipLoadingOnRefresh: false,
      data: (_) {
        return Column(
          crossAxisAlignment: CrossAxisAlignment.stretch,
          children: [
            ListActionToolbar(
              selectedCount: checkedItems.length,
              selectedSummary: checkedItems.length == 1
                  ? checkedItems.first.partyName
                  : (checkedItems.isEmpty ? editTarget?.partyName : null),
              actions: [
                ListToolbarAction(
                  icon: Icons.sell_outlined,
                  label: 'Price List',
                  color: AppTheme.statusSuccess,
                  tooltip: 'Party Price List & Schemes',
                  onPressed: canPriceList
                      ? () => _openPriceListDialog(editTarget)
                      : null,
                ),
                ListToolbarAction(
                  icon: Icons.edit_outlined,
                  label: 'Edit',
                  tooltip: 'Edit Account (Enter / F2)',
                  onPressed: editTarget == null
                      ? null
                      : () => _openPartyDialog(existing: editTarget),
                ),
                ListToolbarAction(
                  icon: Icons.print_outlined,
                  label: 'Print',
                  tooltip: 'Print Selected Accounts PDF',
                  onPressed: actionItems.isEmpty
                      ? null
                      : () => _printSelectedParties(actionItems),
                ),
                ListToolbarAction(
                  icon: Icons.share_outlined,
                  label: 'Share',
                  tooltip: 'Share Selected Accounts PDF',
                  onPressed: actionItems.isEmpty
                      ? null
                      : () => _shareSelectedParties(actionItems),
                ),
                ListToolbarAction(
                  icon: Icons.delete_outline,
                  label: 'Delete',
                  isDestructive: true,
                  tooltip: 'Delete Account (Del)',
                  onPressed: actionItems.isEmpty
                      ? null
                      : () => _deleteSelectedParties(actionItems),
                ),
              ],
              trailingWidgets: [
                ReportExportMenu(
                  enabled: filtered.isNotEmpty,
                  onBuildData: () {
                    final exportItems =
                        checkedItems.isNotEmpty ? checkedItems : filtered;
                    final isGstCompany = ref.read(isGstCompanyProvider);
                    final companyName = ref
                        .read(companyMasterControllerProvider)
                        .company
                        ?.companyName;
                    return TabularExportData(
                      fileBaseName: 'Accounts_Master',
                      title: 'Accounts & Parties Master',
                      companyName: companyName,
                      subtitle: 'Filter: ${_filter.label}',
                      headers: [
                        'Firm Name',
                        'Group',
                        'City',
                        'Mobile',
                        if (isGstCompany) 'GSTIN / PAN',
                        'Opening Bal.',
                      ],
                      numericColumns: [
                        false,
                        false,
                        false,
                        false,
                        if (isGstCompany) false,
                        true,
                      ],
                      rows: _partyPdfRows(
                        exportItems,
                        isGstCompany: isGstCompany,
                      ),
                      footerRow: _partyFooterRow(
                        exportItems,
                        isGstCompany: isGstCompany,
                      ),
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
              ],
            ),
            const SizedBox(height: 12),
            if (filtered.isEmpty)
              Expanded(
                child: Align(
                  alignment: Alignment.topCenter,
                  child: Card(
                    child: Padding(
                      padding: const EdgeInsets.all(40),
                      child: Center(
                        child: Column(
                          mainAxisSize: MainAxisSize.min,
                          children: [
                            const Icon(
                              PhosphorIconsRegular.users,
                              size: 40,
                              color: AppTheme.textMuted,
                            ),
                            const SizedBox(height: 12),
                            Text(
                              'No accounts found in this filter.',
                              style: Theme.of(context).textTheme.titleMedium,
                            ),
                          ],
                        ),
                      ),
                    ),
                  ),
                ),
              )
            else
              Expanded(
                child: Card(
                  clipBehavior: Clip.antiAlias,
                  child: Column(
                    crossAxisAlignment: CrossAxisAlignment.stretch,
                    children: [
                      Expanded(
                        child: VirtualizedDataTable(
                          sortColumnIndex: _partySortCol,
                          sortAscending: _partySortAsc,
                          onSort: onSort,
                          showCheckboxColumn: true,
                          activeIndex: selectedIdx,
                          onSelectAll: (selectAll) {
                            setState(() {
                              if (selectAll == true) {
                                _selectedIds.addAll(filtered.map((p) => p.id));
                                if (_activeId == null && filtered.isNotEmpty) {
                                  _activeId = filtered.first.id;
                                }
                              } else {
                                _selectedIds.removeAll(
                                  filtered.map((p) => p.id),
                                );
                              }
                            });
                          },
                          isRowChecked: (i) =>
                              _selectedIds.contains(filtered[i].id),
                          onRowCheckChanged: (i, checked) {
                            final p = filtered[i];
                            setState(() {
                              _activeId = p.id;
                              _partiesNav.setSelectedIndex(
                                i,
                                itemCount: filtered.length,
                                scroll: false,
                              );
                              if (checked == true) {
                                _selectedIds.add(p.id);
                              } else {
                                _selectedIds.remove(p.id);
                              }
                            });
                          },
                          isRowSelected: (i) {
                            final p = filtered[i];
                            final isChecked = _selectedIds.contains(p.id);
                            final isCursor = _activeId != null
                                ? p.id == _activeId
                                : i == selectedIdx;
                            return isChecked || isCursor;
                          },
                          onRowTap: (i) {
                            final p = filtered[i];
                            final isDouble = _partiesNav.registerTap(
                              i,
                              itemCount: filtered.length,
                              scroll: false,
                            );
                            final willCheck = !_selectedIds.contains(p.id);
                            setState(() {
                              _activeId = p.id;
                              if (willCheck) {
                                _selectedIds.add(p.id);
                              } else {
                                _selectedIds.remove(p.id);
                              }
                            });
                            if (isDouble) {
                              _openPartyDialog(existing: p);
                            }
                          },
                          columns: const [
                            VirtualizedColumn(
                              label: Text('Party Name'),
                              minWidth: 220,
                              flex: 3,
                              sortable: true,
                            ),
                            VirtualizedColumn(
                              label: Text('Group'),
                              minWidth: 160,
                              flex: 2,
                              sortable: true,
                            ),
                            VirtualizedColumn(
                              label: Text('Opening Bal.'),
                              width: 150,
                              numeric: true,
                              sortable: true,
                            ),
                          ],
                          itemCount: filtered.length,
                          rowBuilder: (context, i) {
                            final p = filtered[i];
                            final isChecked = _selectedIds.contains(p.id);
                            final isCursor = _activeId != null
                                ? p.id == _activeId
                                : i == selectedIdx;
                            final groupLabel = p.accountGroup.isNotEmpty
                                ? p.accountGroup
                                : (p.partyType == 'Supplier'
                                      ? 'Sundry Creditors'
                                      : 'Sundry Debtors');

                            return [
                              KeyboardRowLeadCell(
                                rowKey: _partiesNav.keyForRow(i),
                                isSelected: isCursor || isChecked,
                                child: Text(
                                  p.partyName,
                                  maxLines: 1,
                                  overflow: TextOverflow.ellipsis,
                                  style: const TextStyle(
                                    fontWeight: FontWeight.w600,
                                  ),
                                ),
                              ),
                              Container(
                                padding: const EdgeInsets.symmetric(
                                  horizontal: 8,
                                  vertical: 3,
                                ),
                                decoration: BoxDecoration(
                                  color: AppTheme.primaryBlue.withValues(
                                    alpha: 0.08,
                                  ),
                                  borderRadius: BorderRadius.circular(6),
                                ),
                                child: Text(
                                  groupLabel,
                                  maxLines: 1,
                                  overflow: TextOverflow.ellipsis,
                                  style: const TextStyle(
                                    fontSize: 12,
                                    fontWeight: FontWeight.w600,
                                    color: AppTheme.primaryBlue,
                                  ),
                                ),
                              ),
                              Text(
                                '₹${p.openingBalance.toStringAsFixed(2)} ${p.openingBalanceType}',
                              ),
                            ];
                          },
                        ),
                      ),
                      ReportGrandTotalBar(
                      title: 'Grand Total (${filtered.length} Accounts)',
                      metrics: [
                        ReportTotalMetric(
                          label: 'Opening Dr',
                          value: formatInr(
                            filtered
                                .where(
                                  (p) =>
                                      p.openingBalanceType.toUpperCase() ==
                                      'DB',
                                )
                                .fold<double>(
                                  0,
                                  (s, p) => s + p.openingBalance,
                                ),
                          ),
                        ),
                        ReportTotalMetric(
                          label: 'Opening Cr',
                          value: formatInr(
                            filtered
                                .where(
                                  (p) =>
                                      p.openingBalanceType.toUpperCase() !=
                                      'DB',
                                )
                                .fold<double>(
                                  0,
                                  (s, p) => s + p.openingBalance,
                                ),
                          ),
                          emphasized: true,
                        ),
                      ],
                    ),
                  ],
                ),
              ),
              ),
          ],
        );
      },
      loading: () => const Card(
        child: CheckBookLoadingView(message: 'Loading accounts...'),
      ),
      error: (err, _) => Card(
        child: Padding(
          padding: const EdgeInsets.all(20),
          child: Row(
            children: [
              const Icon(Icons.error_outline, color: AppTheme.statusError),
              const SizedBox(width: 12),
              Expanded(
                child: Text(
                  'Failed to load accounts: $err',
                  style: const TextStyle(color: AppTheme.statusError),
                ),
              ),
              OutlinedButton.icon(
                onPressed: () {
                  ref.invalidate(partiesListProvider);
                  ref.invalidate(accountGroupsListProvider);
                },
                icon: const Icon(Icons.refresh, size: 16),
                label: const Text('Retry'),
              ),
            ],
          ),
        ),
      ),
    );
  }

  Widget _buildGroupsList(
    AsyncValue<List<AccountGroupDto>> groupsAsync,
    List<AccountGroupDto> filtered,
  ) {
    final selected = filtered.isNotEmpty
        ? filtered[_groupsNav.clampedIndex(filtered.length)]
        : null;

    void onSort(int col, bool asc) {
      setState(() {
        _groupSortCol = col;
        _groupSortAsc = asc;
        _groupsNav.reset();
      });
    }

    return groupsAsync.when(
      data: (_) {
        final selectedIdx = _groupsNav.clampedIndex(filtered.length);
        return Column(
          crossAxisAlignment: CrossAxisAlignment.stretch,
          children: [
            ListActionToolbar(
              selectedSummary: selected?.groupName,
              actions: [
                ListToolbarAction(
                  icon: Icons.edit_outlined,
                  label: 'Edit',
                  tooltip: 'Edit Group (Enter / F2)',
                  onPressed: selected == null
                      ? null
                      : () => _openGroupDialog(existing: selected),
                ),
                ListToolbarAction(
                  icon: selected == null || selected.isActive
                      ? Icons.pause_circle_outline
                      : Icons.play_circle_outline,
                  label: selected == null || selected.isActive
                      ? 'Deactivate'
                      : 'Reactivate',
                  color: selected == null || selected.isActive
                      ? AppTheme.statusWarning
                      : AppTheme.statusSuccess,
                  onPressed: selected == null
                      ? null
                      : () => _setGroupActive(selected, !selected.isActive),
                ),
                ListToolbarAction(
                  icon: Icons.delete_outline,
                  label: 'Delete',
                  isDestructive: true,
                  tooltip: 'Delete Group (Del)',
                  onPressed: selected == null || selected.linkedAccountCount > 0
                      ? null
                      : () => _deleteGroup(selected),
                ),
              ],
              trailingWidgets: [
                ReportExportMenu(
                  enabled: filtered.isNotEmpty,
                  onBuildData: () {
                    final companyName = ref
                        .read(companyMasterControllerProvider)
                        .company
                        ?.companyName;
                    final totalLinked = filtered.fold<int>(
                      0,
                      (s, g) => s + g.linkedAccountCount,
                    );
                    return TabularExportData(
                      fileBaseName: 'Account_Groups',
                      title: 'Account Groups',
                      companyName: companyName,
                      headers: const [
                        'Group Name',
                        'Nature',
                        'Under / Parent',
                        'Type',
                        'Linked Accounts',
                      ],
                      numericColumns: const [false, false, false, false, true],
                      rows: [
                        for (final g in filtered)
                          [
                            g.groupName,
                            g.nature,
                            g.parentGroupName,
                            g.isSystem ? 'System' : 'Custom',
                            '${g.linkedAccountCount}',
                          ],
                      ],
                      footerRow: [
                        'Grand Total (${filtered.length} Groups)',
                        '',
                        '',
                        '',
                        '$totalLinked',
                      ],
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
              ],
            ),
            const SizedBox(height: 12),
            if (filtered.isEmpty)
              Expanded(
                child: Align(
                  alignment: Alignment.topCenter,
                  child: Card(
                    child: Padding(
                      padding: const EdgeInsets.all(40),
                      child: Center(
                        child: Text(
                          'No account groups found.',
                          style: Theme.of(context).textTheme.titleMedium,
                        ),
                      ),
                    ),
                  ),
                ),
              )
            else
              Expanded(
                child: Card(
                  clipBehavior: Clip.antiAlias,
                  child: Column(
                    crossAxisAlignment: CrossAxisAlignment.stretch,
                    children: [
                      Expanded(
                        child: VirtualizedDataTable(
                          sortColumnIndex: _groupSortCol,
                          sortAscending: _groupSortAsc,
                          onSort: onSort,
                          activeIndex: selectedIdx,
                          isRowSelected: (i) => i == selectedIdx,
                          onRowTap: (i) {
                            final g = filtered[i];
                            final isDouble = _groupsNav.registerTap(
                              i,
                              itemCount: filtered.length,
                              scroll: false,
                            );
                            setState(() {});
                            if (isDouble) {
                              _openGroupDialog(existing: g);
                            }
                          },
                          columns: const [
                            VirtualizedColumn(
                              label: Text('Group Name'),
                              minWidth: 180,
                              flex: 2,
                              sortable: true,
                            ),
                            VirtualizedColumn(
                              label: Text('Nature'),
                              width: 110,
                              sortable: true,
                            ),
                            VirtualizedColumn(
                              label: Text('Under / Parent'),
                              minWidth: 160,
                              flex: 2,
                              sortable: true,
                            ),
                            VirtualizedColumn(
                              label: Text('Status / Type'),
                              width: 220,
                              sortable: true,
                            ),
                            VirtualizedColumn(
                              label: Text('Linked'),
                              width: 80,
                              numeric: true,
                              sortable: true,
                            ),
                          ],
                          itemCount: filtered.length,
                          rowBuilder: (context, i) {
                            final g = filtered[i];
                            final isSelected = i == selectedIdx;
                            return [
                              KeyboardRowLeadCell(
                                rowKey: _groupsNav.keyForRow(i),
                                isSelected: isSelected,
                                child: Text(
                                  g.groupName,
                                  maxLines: 1,
                                  overflow: TextOverflow.ellipsis,
                                  style: TextStyle(
                                    fontWeight: FontWeight.w600,
                                    color: g.isActive ? null : AppTheme.textMuted,
                                    decoration: g.isActive
                                        ? null
                                        : TextDecoration.lineThrough,
                                  ),
                                ),
                              ),
                              Text(g.nature),
                              Text(
                                g.parentGroupName.isEmpty
                                    ? 'Primary'
                                    : g.parentGroupName,
                                maxLines: 1,
                                overflow: TextOverflow.ellipsis,
                              ),
                              FittedBox(
                                fit: BoxFit.scaleDown,
                                alignment: Alignment.centerLeft,
                                child: Row(
                                  mainAxisSize: MainAxisSize.min,
                                  children: [
                                    Container(
                                      padding: const EdgeInsets.symmetric(
                                        horizontal: 8,
                                        vertical: 3,
                                      ),
                                      decoration: BoxDecoration(
                                        color: g.isSystem
                                            ? (Theme.of(context).brightness ==
                                                      Brightness.dark
                                                  ? Colors.white.withValues(
                                                      alpha: 0.10,
                                                    )
                                                  : AppTheme.primaryNavy
                                                        .withValues(alpha: 0.08))
                                            : AppTheme.statusSuccess.withValues(
                                                alpha: 0.1,
                                              ),
                                        borderRadius: BorderRadius.circular(6),
                                      ),
                                      child: Text(
                                        g.isSystem ? 'System' : 'Custom',
                                        style: TextStyle(
                                          fontSize: 12,
                                          fontWeight: FontWeight.w600,
                                          color: g.isSystem
                                              ? (Theme.of(context).brightness ==
                                                        Brightness.dark
                                                    ? const Color(0xFFE2E8F0)
                                                    : AppTheme.primaryNavy)
                                              : AppTheme.statusSuccess,
                                        ),
                                      ),
                                    ),
                                    if (!g.isActive) ...[
                                      const SizedBox(width: 6),
                                      Container(
                                        padding: const EdgeInsets.symmetric(
                                          horizontal: 8,
                                          vertical: 3,
                                        ),
                                        decoration: BoxDecoration(
                                          color: AppTheme.statusWarning
                                              .withValues(alpha: 0.14),
                                          borderRadius: BorderRadius.circular(6),
                                        ),
                                        child: const Text(
                                          'Inactive',
                                          style: TextStyle(
                                            fontSize: 12,
                                            fontWeight: FontWeight.w600,
                                            color: AppTheme.statusWarning,
                                          ),
                                        ),
                                      ),
                                    ],
                                  ],
                                ),
                              ),
                              Text('${g.linkedAccountCount}'),
                            ];
                          },
                        ),
                      ),
                      ReportGrandTotalBar(
                      title: 'Grand Total (${filtered.length} Groups)',
                      metrics: [
                        ReportTotalMetric(
                          label: 'Linked Accounts',
                          value:
                              '${filtered.fold<int>(0, (s, g) => s + g.linkedAccountCount)}',
                          emphasized: true,
                        ),
                      ],
                    ),
                  ],
                ),
              ),
              ),
          ],
        );
      },
      loading: () => const Card(
        child: CheckBookLoadingView(message: 'Loading account groups...'),
      ),
      error: (err, _) => Card(
        child: Padding(
          padding: const EdgeInsets.all(20),
          child: Row(
            children: [
              const Icon(Icons.error_outline, color: AppTheme.statusError),
              const SizedBox(width: 12),
              Expanded(
                child: Text(
                  'Failed to load account groups: $err',
                  style: const TextStyle(color: AppTheme.statusError),
                ),
              ),
              OutlinedButton.icon(
                onPressed: () {
                  ref.invalidate(accountGroupsIncludingInactiveProvider);
                },
                icon: const Icon(Icons.refresh, size: 16),
                label: const Text('Retry'),
              ),
            ],
          ),
        ),
      ),
    );
  }
}
