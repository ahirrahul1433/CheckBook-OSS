import 'package:flutter/services.dart';
import 'package:flutter_riverpod/flutter_riverpod.dart';
import 'package:material_ui/material_ui.dart';

import '../../../app/theme/theme.dart';
import '../../../core/constants/indian_gst_states.dart';
import '../../../core/widgets/confirm_discard_dialog.dart';
import '../../../core/widgets/indian_state_dropdown.dart';
import '../../../core/widgets/searchable_entity_dropdown.dart';
import '../../../core/widgets/smart_date_field.dart';
import '../../company/presentation/company_master_controller.dart';
import '../../vouchers/domain/voucher_models.dart';
import '../../vouchers/presentation/voucher_providers.dart';
import '../data/party_repository.dart';
import '../domain/party_models.dart';
import 'party_providers.dart';

/// Result returned when Quick Add Account completes cleanly.
class QuickAddAccountResult {
  const QuickAddAccountResult({required this.party, required this.account});

  final PartyDto party;
  final AccountDto account;
}

const List<String> _defaultAccountGroups = <String>[
  'Bank Accounts',
  'Capital Account',
  'Cash-in-hand',
  'Current Assets',
  'Current Liabilities',
  'Direct Expenses',
  'Direct Incomes',
  'Duties & Taxes',
  'Fixed Assets',
  'Indirect Expenses',
  'Indirect Incomes',
  'Loans (Liability)',
  'Partner Drawings',
  'Partner Remuneration',
  'Sundry Creditors',
  'Sundry Debtors',
];

/// Compact, fast modal dialog to create a Party (Customer / Supplier) or Account
/// Ledger from inside any dropdown (`+` or `Alt+C`) without losing form state.
Future<QuickAddAccountResult?> showQuickAddAccountDialog(
  BuildContext context, {
  String defaultAccountGroup = 'Sundry Debtors',
  bool cashBankOnly = false,
  String title = 'Quick Add Account / Party',
}) {
  return showDialog<QuickAddAccountResult>(
    context: context,
    builder: (ctx) => _QuickAddAccountDialog(
      defaultAccountGroup: defaultAccountGroup,
      cashBankOnly: cashBankOnly,
      title: title,
    ),
  );
}

class _QuickAddAccountDialog extends ConsumerStatefulWidget {
  const _QuickAddAccountDialog({
    required this.defaultAccountGroup,
    required this.cashBankOnly,
    required this.title,
  });

  final String defaultAccountGroup;
  final bool cashBankOnly;
  final String title;

  @override
  ConsumerState<_QuickAddAccountDialog> createState() =>
      _QuickAddAccountDialogState();
}

class _QuickAddAccountDialogState
    extends ConsumerState<_QuickAddAccountDialog> {
  final _formKey = GlobalKey<FormState>();
  final _nameCtrl = TextEditingController();
  final _openingBalCtrl = TextEditingController(text: '0.00');
  final _cityCtrl = TextEditingController();
  final _mobileCtrl = TextEditingController();
  final _gstinCtrl = TextEditingController();

  late String _accountGroup;
  late String _openingType;
  DateTime? _openingBalanceDate;
  IndianGstState? _selectedState;
  bool _saving = false;
  bool _isDirty = false;
  bool _allowPop = false;
  bool _confirmingDiscard = false;

  @override
  void initState() {
    super.initState();
    _accountGroup = widget.cashBankOnly
        ? (widget.defaultAccountGroup == 'Cash-in-hand'
              ? 'Cash-in-hand'
              : 'Bank Accounts')
        : widget.defaultAccountGroup;
    _openingType = _defaultBalanceTypeFor(_accountGroup);
    final companyStateCode = ref
        .read(companyMasterControllerProvider)
        .company
        ?.stateCode;
    _selectedState =
        resolveIndianGstState(stateCode: companyStateCode) ??
        resolveIndianGstState(stateCode: '24');
  }

  @override
  void dispose() {
    _nameCtrl.dispose();
    _openingBalCtrl.dispose();
    _cityCtrl.dispose();
    _mobileCtrl.dispose();
    _gstinCtrl.dispose();
    super.dispose();
  }

  String _defaultBalanceTypeFor(String group) {
    final g = group.toLowerCase();
    if (g.contains('creditor') ||
        g.contains('liability') ||
        g.contains('capital') ||
        g.contains('income')) {
      return 'Cr';
    }
    return 'Dr';
  }

  String _derivePartyType(String group) {
    final g = group.toLowerCase();
    if (g == 'sundry creditors') return 'Supplier';
    if (g == 'sundry debtors') return 'Customer';
    return 'Account';
  }

  void _markDirty() {
    if (_isDirty) return;
    setState(() => _isDirty = true);
  }

  Future<void> _requestClose() async {
    if (_saving || _confirmingDiscard) return;
    if (_isDirty) {
      _confirmingDiscard = true;
      try {
        final discard = await confirmDiscardChanges(context);
        if (!discard || !mounted) return;
      } finally {
        _confirmingDiscard = false;
      }
    }
    if (!mounted) return;
    setState(() {
      _isDirty = false;
      _allowPop = true;
    });
    WidgetsBinding.instance.addPostFrameCallback((_) {
      if (mounted) Navigator.of(context).pop();
    });
  }

  Future<void> _submit() async {
    if (_saving || !_formKey.currentState!.validate()) return;
    setState(() => _saving = true);

    final isGstCompany = ref.read(isGstCompanyProvider);
    final gstin = isGstCompany ? _gstinCtrl.text.trim().toUpperCase() : '';
    final partyType = _derivePartyType(_accountGroup);
    final isPartyGroup =
        _accountGroup.toLowerCase() == 'sundry debtors' ||
        _accountGroup.toLowerCase() == 'sundry creditors';
    final stateName = isPartyGroup ? (_selectedState?.name ?? '') : '';
    final stateCode = isPartyGroup
        ? (_selectedState?.code ??
              (gstin.length >= 2 ? gstin.substring(0, 2) : ''))
        : '';
    final dto = PartyCreateDto(
      partyName: _nameCtrl.text.trim(),
      partyType: partyType,
      mobileNo: _mobileCtrl.text.trim(),
      gstin: gstin,
      registrationType: isGstCompany && gstin.isNotEmpty ? 1 : 3,
      openingBalance: double.tryParse(_openingBalCtrl.text.trim()) ?? 0.0,
      city: _cityCtrl.text.trim().isEmpty ? null : _cityCtrl.text.trim(),
      state: stateName,
      stateCode: stateCode,
      accountGroup: _accountGroup,
      openingBalanceType: _openingType,
      openingBalanceDate: _openingBalanceDate,
    );

    try {
      final created = await ref.read(partyRepositoryProvider).createParty(dto);
      if (!mounted) return;
      ref.invalidate(partiesListProvider);
      ref.invalidate(accountsListProvider);

      final account = AccountDto(
        id: created.accountId,
        accountCode: '',
        accountName: created.partyName,
        accountGroup: created.accountGroup.isNotEmpty
            ? created.accountGroup
            : _accountGroup,
        isActive: true,
      );

      _allowPop = true;
      _isDirty = false;
      Navigator.of(context)
          .pop(QuickAddAccountResult(party: created, account: account));
    } catch (e) {
      if (!mounted) return;
      setState(() => _saving = false);
      ScaffoldMessenger.of(context).showSnackBar(
        SnackBar(
          backgroundColor: AppTheme.statusError,
          content: Text('Failed to create account: $e'),
        ),
      );
    }
  }

  @override
  Widget build(BuildContext context) {
    final isGstCompany = ref.watch(isGstCompanyProvider);
    final groupsAsync = ref.watch(accountGroupsListProvider);
    final rawGroups = groupsAsync.maybeWhen(
      data: (list) => list.map((g) => g.groupName).toList(),
      orElse: () => List<String>.from(_defaultAccountGroups),
    );
    var groupOptions = widget.cashBankOnly
        ? <String>['Bank Accounts', 'Cash-in-hand']
        : rawGroups.toSet().toList();
    if (!groupOptions.contains(_accountGroup)) {
      groupOptions = [_accountGroup, ...groupOptions];
    }
    groupOptions.sort((a, b) => a.toLowerCase().compareTo(b.toLowerCase()));

    final isPartyGroup =
        _accountGroup.toLowerCase() == 'sundry debtors' ||
        _accountGroup.toLowerCase() == 'sundry creditors';

    return PopScope(
      canPop: _allowPop || (!_isDirty && !_saving),
      onPopInvokedWithResult: (didPop, _) {
        if (!didPop) {
          _requestClose();
        }
      },
      child: CallbackShortcuts(
        bindings: <ShortcutActivator, VoidCallback>{
          const SingleActivator(LogicalKeyboardKey.escape): _requestClose,
          const SingleActivator(LogicalKeyboardKey.enter, control: true):
              _submit,
          const SingleActivator(LogicalKeyboardKey.enter, meta: true): _submit,
          const SingleActivator(LogicalKeyboardKey.keyS, control: true):
              _submit,
          const SingleActivator(LogicalKeyboardKey.keyS, meta: true): _submit,
        },
        child: AlertDialog(
          title: Row(
            children: [
              const Icon(
                Icons.person_add_alt_1_outlined,
                color: AppTheme.primaryBlue,
                size: 20,
              ),
              const SizedBox(width: 8),
              Expanded(child: Text(widget.title)),
            ],
          ),
          content: SizedBox(
            width: 480,
            child: FocusTraversalGroup(
              policy: WidgetOrderTraversalPolicy(),
              child: Form(
                key: _formKey,
                onChanged: _markDirty,
                child: SingleChildScrollView(
                  child: Column(
                    mainAxisSize: MainAxisSize.min,
                    children: [
                      TextFormField(
                        controller: _nameCtrl,
                        autofocus: true,
                        textInputAction: TextInputAction.next,
                        decoration: const InputDecoration(
                          labelText: 'Account / Firm Name *',
                        ),
                        validator: (v) =>
                            (v == null || v.trim().isEmpty) ? 'Required' : null,
                      ),
                      const SizedBox(height: 12),
                      SearchableDropdownField<String>(
                        items: groupOptions,
                        value: _accountGroup,
                        label: 'Account Group *',
                        hintText: 'Select account group...',
                        labelBuilder: (g) => g,
                        onChanged: (g) {
                          if (g == null) return;
                          setState(() {
                            _accountGroup = g;
                            _openingType = _defaultBalanceTypeFor(g);
                          });
                          _markDirty();
                        },
                      ),
                      const SizedBox(height: 12),
                      Row(
                        children: [
                          Expanded(
                            flex: 3,
                            child: TextFormField(
                              controller: _openingBalCtrl,
                              textInputAction: TextInputAction.next,
                              decoration: const InputDecoration(
                                labelText: 'Opening Balance (₹)',
                              ),
                              keyboardType:
                                  const TextInputType.numberWithOptions(
                                    decimal: true,
                                  ),
                            ),
                          ),
                          const SizedBox(width: 8),
                          SegmentedButton<String>(
                            segments: const [
                              ButtonSegment(value: 'Dr', label: Text('Dr')),
                              ButtonSegment(value: 'Cr', label: Text('Cr')),
                            ],
                            selected: {_openingType},
                            onSelectionChanged: (s) {
                              setState(() => _openingType = s.first);
                              _markDirty();
                            },
                          ),
                          const SizedBox(width: 8),
                          Expanded(
                            flex: 3,
                            child: SmartDateField(
                              key: const Key(
                                'quick_account_opening_as_on_date',
                              ),
                              value: _openingBalanceDate,
                              label: 'As on Date',
                              hintText: 'FY Start Date',
                              allowEmpty: true,
                              onChanged: (d) {
                                setState(() => _openingBalanceDate = d);
                                _markDirty();
                              },
                            ),
                          ),
                        ],
                      ),
                      if (isPartyGroup) ...[
                        const SizedBox(height: 12),
                        Row(
                          children: [
                            Expanded(
                              child: TextFormField(
                                controller: _mobileCtrl,
                                textInputAction: TextInputAction.next,
                                decoration: const InputDecoration(
                                  labelText: 'Mobile No',
                                ),
                                keyboardType: TextInputType.phone,
                              ),
                            ),
                            const SizedBox(width: 12),
                            Expanded(
                              child: TextFormField(
                                controller: _cityCtrl,
                                textInputAction: TextInputAction.next,
                                decoration: const InputDecoration(
                                  labelText: 'City',
                                ),
                              ),
                            ),
                          ],
                        ),
                        const SizedBox(height: 12),
                        IndianStateDropdown(
                          value: _selectedState,
                          label: 'State & Code',
                          onChanged: (s) {
                            setState(() => _selectedState = s);
                            _markDirty();
                          },
                        ),
                        const SizedBox(height: 12),
                        if (isGstCompany)
                          TextFormField(
                            controller: _gstinCtrl,
                            textInputAction: TextInputAction.done,
                            textCapitalization: TextCapitalization.characters,
                            decoration: const InputDecoration(
                              labelText: 'GSTIN (Optional)',
                            ),
                            onChanged: (val) {
                              final matched = resolveIndianGstState(gstin: val);
                              if (matched != null &&
                                  matched.code != _selectedState?.code) {
                                setState(() => _selectedState = matched);
                              }
                            },
                            onFieldSubmitted: (_) => _submit(),
                          ),
                      ],
                    ],
                  ),
                ),
              ),
            ),
          ),
          actions: [
            ExcludeFocus(
              child: TextButton(
                onPressed: _saving ? null : _requestClose,
                child: const Text('Cancel'),
              ),
            ),
            ElevatedButton.icon(
              onPressed: _saving ? null : _submit,
              icon: _saving
                  ? const SizedBox(
                      width: 16,
                      height: 16,
                      child: CircularProgressIndicator(
                        strokeWidth: 2,
                        color: Colors.white,
                      ),
                    )
                  : const Icon(Icons.check, size: 18),
              label: const Text('Save & Select'),
            ),
          ],
        ),
      ),
    );
  }
}
