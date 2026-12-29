part of '../party_master_screen.dart';

class _SubTabChip extends StatelessWidget {
  const _SubTabChip({
    required this.label,
    required this.icon,
    required this.selected,
    required this.onTap,
  });

  final String label;
  final IconData icon;
  final bool selected;
  final VoidCallback onTap;

  @override
  Widget build(BuildContext context) {
    final colorScheme = Theme.of(context).colorScheme;
    return ChoiceChip(
      avatar: Icon(
        icon,
        size: 16,
        color: selected ? Colors.white : colorScheme.onSurfaceVariant,
      ),
      label: Text(label),
      selected: selected,
      selectedColor: AppTheme.primaryBlue,
      labelStyle: TextStyle(
        color: selected ? Colors.white : colorScheme.onSurface,
        fontWeight: FontWeight.w600,
      ),
      onSelected: (_) => onTap(),
    );
  }
}

class _PartyFormDialog extends ConsumerStatefulWidget {
  const _PartyFormDialog({required this.defaultAccountGroup, this.existing});

  final String defaultAccountGroup;
  final PartyDto? existing;

  @override
  ConsumerState<_PartyFormDialog> createState() => _PartyFormDialogState();
}

class _PartyFormDialogState extends ConsumerState<_PartyFormDialog> {
  final _formKey = GlobalKey<FormState>();
  late final TextEditingController _firmNameCtrl;
  late final TextEditingController _contactPersonCtrl;
  late final TextEditingController _openingBalCtrl;
  late final TextEditingController _areaCtrl;
  late final TextEditingController _cityCtrl;
  late final TextEditingController _addressCtrl;
  late final TextEditingController _pincodeCtrl;
  late final TextEditingController _mobileCtrl;
  late final TextEditingController _emailCtrl;
  late final TextEditingController _panCtrl;
  late final TextEditingController _gstinCtrl;
  late final TextEditingController _creditDaysCtrl;
  late final TextEditingController _creditLimitCtrl;

  late String _accountGroup;
  late int _registrationType; // 1 = Regular, 3 = Unregistered, 2 = Composition
  late String _openingBalanceType; // 'Dr' or 'Cr'
  DateTime? _openingBalanceDate;
  IndianGstState? _selectedState;
  bool _saving = false;
  bool _isDirty = false;

  void _markDirty() {
    if (_isDirty) return;
    _isDirty = true;
    if (mounted) setState(() {});
  }

  Future<void> _requestClose() async {
    if (_saving) return;
    if (_isDirty) {
      final discard = await confirmDiscardChanges(context);
      if (!discard || !mounted) return;
    }
    if (mounted) Navigator.of(context).pop(false);
  }

  @override
  void initState() {
    super.initState();
    final e = widget.existing;
    _firmNameCtrl = TextEditingController(text: e?.partyName ?? '');
    _contactPersonCtrl = TextEditingController(text: e?.contactPerson ?? '');
    _accountGroup = (e != null && e.accountGroup.isNotEmpty)
        ? e.accountGroup
        : (e?.partyType == 'Supplier'
              ? 'Sundry Creditors'
              : widget.defaultAccountGroup);
    _registrationType = (e != null && e.registrationType > 0)
        ? e.registrationType
        : ((e?.gstin.isNotEmpty ?? false) ? 1 : 3);
    _openingBalCtrl = TextEditingController(
      text: (e?.openingBalance ?? 0).toStringAsFixed(2),
    );
    _openingBalanceType = (e != null && e.openingBalanceType.isNotEmpty)
        ? e.openingBalanceType
        : (_accountGroup == 'Sundry Creditors' ? 'Cr' : 'Dr');
    _openingBalanceDate = e?.openingBalanceDate;
    _areaCtrl = TextEditingController(text: e?.area ?? '');
    _cityCtrl = TextEditingController(text: e?.city ?? '');
    if (e != null) {
      _selectedState = resolveIndianGstState(
        stateCode: e.stateCode,
        stateName: e.state,
        gstin: e.gstin,
      );
    } else {
      final companyStateCode = ref
          .read(companyMasterControllerProvider)
          .company
          ?.stateCode;
      _selectedState =
          resolveIndianGstState(stateCode: companyStateCode) ??
          resolveIndianGstState(stateCode: '24');
    }
    _addressCtrl = TextEditingController(text: e?.address ?? '');
    _pincodeCtrl = TextEditingController(text: e?.pincode ?? '');
    _mobileCtrl = TextEditingController(text: e?.mobileNo ?? '');
    _emailCtrl = TextEditingController(text: e?.email ?? '');
    _panCtrl = TextEditingController(text: e?.pan ?? '');
    _gstinCtrl = TextEditingController(text: e?.gstin ?? '');
    _creditDaysCtrl = TextEditingController(
      text: (e?.creditDays ?? 0).toString(),
    );
    _creditLimitCtrl = TextEditingController(
      text: (e?.creditLimit ?? 0).toStringAsFixed(2),
    );
  }

  @override
  void dispose() {
    _firmNameCtrl.dispose();
    _contactPersonCtrl.dispose();
    _openingBalCtrl.dispose();
    _areaCtrl.dispose();
    _cityCtrl.dispose();
    _addressCtrl.dispose();
    _pincodeCtrl.dispose();
    _mobileCtrl.dispose();
    _emailCtrl.dispose();
    _panCtrl.dispose();
    _gstinCtrl.dispose();
    _creditDaysCtrl.dispose();
    _creditLimitCtrl.dispose();
    super.dispose();
  }

  String _derivePartyType(String group) {
    final g = group.toLowerCase();
    if (g == 'sundry creditors') return 'Supplier';
    if (g == 'sundry debtors') return 'Customer';
    return 'Account';
  }

  Future<void> _submit() async {
    if (!_formKey.currentState!.validate()) return;
    setState(() => _saving = true);

    final isGstCompany = ref.read(isGstCompanyProvider);
    final gstin = !isGstCompany || _registrationType == 3
        ? ''
        : _gstinCtrl.text.trim().toUpperCase();
    final stateName = _selectedState?.name ?? '';
    final stateCode =
        _selectedState?.code ??
        (gstin.length >= 2 ? gstin.substring(0, 2) : '');

    final dto = PartyCreateDto(
      partyName: _firmNameCtrl.text.trim(),
      contactPerson: _contactPersonCtrl.text.trim(),
      partyType: _derivePartyType(_accountGroup),
      accountGroup: _accountGroup,
      registrationType: isGstCompany ? _registrationType : 3,
      openingBalance: double.tryParse(_openingBalCtrl.text.trim()) ?? 0.0,
      openingBalanceType: _openingBalanceType,
      openingBalanceDate: _openingBalanceDate,
      area: _areaCtrl.text.trim(),
      city: _cityCtrl.text.trim().isEmpty ? null : _cityCtrl.text.trim(),
      state: stateName,
      stateCode: stateCode,
      address: _addressCtrl.text.trim(),
      pincode: _pincodeCtrl.text.trim(),
      mobileNo: _mobileCtrl.text.trim(),
      email: _emailCtrl.text.trim(),
      pan: _panCtrl.text.trim().toUpperCase(),
      gstin: gstin,
      creditDays: int.tryParse(_creditDaysCtrl.text.trim()) ?? 0,
      creditLimit: double.tryParse(_creditLimitCtrl.text.trim()) ?? 0.0,
    );

    try {
      final repo = ref.read(partyRepositoryProvider);
      if (widget.existing == null) {
        await repo.createParty(dto);
      } else {
        await repo.updateParty(widget.existing!.id, dto);
      }
      if (!mounted) return;
      Navigator.of(context).pop(true);
    } catch (e) {
      if (!mounted) return;
      setState(() => _saving = false);
      ScaffoldMessenger.of(context).showSnackBar(
        SnackBar(
          backgroundColor: AppTheme.statusError,
          content: Text('Save failed: $e'),
        ),
      );
    }
  }

  @override
  Widget build(BuildContext context) {
    final isGstCompany = ref.watch(isGstCompanyProvider);
    final isEdit = widget.existing != null;
    final groupsAsync = ref.watch(accountGroupsListProvider);
    final groupNames = groupsAsync.maybeWhen(
      data: (list) => list.map((g) => g.groupName).toList(),
      orElse: () => List<String>.from(_fallbackAccountGroups),
    );
    if (!groupNames.contains(_accountGroup)) {
      groupNames.insert(0, _accountGroup);
    }

    return PopScope(
      canPop: !_isDirty && !_saving,
      onPopInvokedWithResult: (didPop, _) {
        if (!didPop) {
          _requestClose();
        }
      },
      child: CallbackShortcuts(
        bindings: {
          const SingleActivator(LogicalKeyboardKey.enter, control: true): () {
            if (!_saving) _submit();
          },
          const SingleActivator(LogicalKeyboardKey.enter, meta: true): () {
            if (!_saving) _submit();
          },
          const SingleActivator(LogicalKeyboardKey.keyS, control: true): () {
            if (!_saving) _submit();
          },
          const SingleActivator(LogicalKeyboardKey.keyS, meta: true): () {
            if (!_saving) _submit();
          },
          const SingleActivator(LogicalKeyboardKey.escape): _requestClose,
        },
        child: AlertDialog(
          title: Text('${isEdit ? 'Edit' : 'Add'} Account / Party'),
          content: ConstrainedBox(
            constraints: const BoxConstraints(maxWidth: 580),
            child: SizedBox(
              width: double.maxFinite,
              child: FocusTraversalGroup(
                policy: WidgetOrderTraversalPolicy(),
                child: Form(
                  key: _formKey,
                  onChanged: _markDirty,
                  child: SingleChildScrollView(
                    child: Column(
                      mainAxisSize: MainAxisSize.min,
                      children: [
                        // 1. Firm Name
                        TextFormField(
                          controller: _firmNameCtrl,
                          autofocus: true,
                          decoration: const InputDecoration(
                            labelText: 'Firm Name / પેઢીનું નામ *',
                          ),
                          validator: (v) => (v == null || v.trim().isEmpty)
                              ? 'Required'
                              : null,
                        ),
                        const SizedBox(height: 12),

                        // 2. Contact Person
                        TextFormField(
                          controller: _contactPersonCtrl,
                          decoration: const InputDecoration(
                            labelText:
                                'Customer / Trader Name / ગ્રાહક-વેપારીનું નામ',
                          ),
                        ),
                        const SizedBox(height: 12),

                        // 3. Account Group & 4. Registration Type
                        Row(
                          children: [
                            Expanded(
                              flex: 3,
                              child: SearchableDropdownField<String>(
                                items: groupNames,
                                value: _accountGroup,
                                label: 'Account Group *',
                                hintText: 'Search account groups...',
                                labelBuilder: (g) => g,
                                onChanged: (v) {
                                  if (v == null) return;
                                  setState(() => _accountGroup = v);
                                },
                              ),
                            ),
                            if (isGstCompany) const SizedBox(width: 12),
                            if (isGstCompany)
                              Expanded(
                                flex: 2,
                                child: DropdownButtonFormField<int>(
                                  isExpanded: true,
                                  initialValue: _registrationType,
                                  decoration: const InputDecoration(
                                    labelText: 'Registration Type',
                                  ),
                                  items: const [
                                    DropdownMenuItem(
                                      value: 1,
                                      child: Text('Regular'),
                                    ),
                                    DropdownMenuItem(
                                      value: 3,
                                      child: Text('Unregistered'),
                                    ),
                                    DropdownMenuItem(
                                      value: 2,
                                      child: Text('Composition'),
                                    ),
                                  ],
                                  onChanged: (v) {
                                    if (v != null) {
                                      setState(() => _registrationType = v);
                                    }
                                  },
                                ),
                              ),
                          ],
                        ),
                        const SizedBox(height: 12),

                        // 5. Opening Balance + Dr/Cr toggle + As on Date
                        Row(
                          children: [
                            Expanded(
                              flex: 2,
                              child: TextFormField(
                                controller: _openingBalCtrl,
                                decoration: const InputDecoration(
                                  labelText: 'Opening Balance (₹)',
                                ),
                                keyboardType:
                                    const TextInputType.numberWithOptions(
                                      decimal: true,
                                    ),
                              ),
                            ),
                            const SizedBox(width: 12),
                            Expanded(
                              child: DropdownButtonFormField<String>(
                                initialValue: _openingBalanceType,
                                decoration: const InputDecoration(
                                  labelText: 'Dr / Cr',
                                ),
                                items: const [
                                  DropdownMenuItem(
                                    value: 'Dr',
                                    child: Text('Dr'),
                                  ),
                                  DropdownMenuItem(
                                    value: 'Cr',
                                    child: Text('Cr'),
                                  ),
                                ],
                                onChanged: (v) {
                                  if (v != null) {
                                    setState(() => _openingBalanceType = v);
                                  }
                                },
                              ),
                            ),
                            const SizedBox(width: 12),
                            Expanded(
                              flex: 2,
                              child: SmartDateField(
                                key: const Key('party_opening_as_on_date'),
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
                        const SizedBox(height: 12),

                        // 6. Area / Route, City, State
                        Row(
                          children: [
                            Expanded(
                              child: TextFormField(
                                controller: _areaCtrl,
                                decoration: const InputDecoration(
                                  labelText: 'Area / Route',
                                ),
                              ),
                            ),
                            const SizedBox(width: 12),
                            Expanded(
                              child: TextFormField(
                                controller: _cityCtrl,
                                decoration: const InputDecoration(
                                  labelText: 'City',
                                ),
                              ),
                            ),
                            const SizedBox(width: 12),
                            Expanded(
                              flex: 2,
                              child: IndianStateDropdown(
                                value: _selectedState,
                                label: 'State & Code',
                                onChanged: (s) {
                                  setState(() => _selectedState = s);
                                  _markDirty();
                                },
                              ),
                            ),
                          ],
                        ),
                        const SizedBox(height: 12),
                        Row(
                          children: [
                            Expanded(
                              flex: 2,
                              child: TextFormField(
                                controller: _addressCtrl,
                                decoration: const InputDecoration(
                                  labelText: 'Address',
                                ),
                              ),
                            ),
                            const SizedBox(width: 12),
                            Expanded(
                              child: TextFormField(
                                controller: _pincodeCtrl,
                                decoration: const InputDecoration(
                                  labelText: 'Pincode',
                                ),
                              ),
                            ),
                          ],
                        ),
                        const SizedBox(height: 12),

                        // 7. Mobile No. & Email
                        Row(
                          children: [
                            Expanded(
                              child: TextFormField(
                                controller: _mobileCtrl,
                                decoration: const InputDecoration(
                                  labelText: 'Mobile No.',
                                ),
                                keyboardType: TextInputType.phone,
                              ),
                            ),
                            const SizedBox(width: 12),
                            Expanded(
                              child: TextFormField(
                                controller: _emailCtrl,
                                decoration: const InputDecoration(
                                  labelText: 'Email',
                                ),
                                keyboardType: TextInputType.emailAddress,
                              ),
                            ),
                          ],
                        ),
                        const SizedBox(height: 12),

                        // 8. PAN & 9. GSTIN
                        Row(
                          children: [
                            Expanded(
                              child: TextFormField(
                                controller: _panCtrl,
                                decoration: const InputDecoration(
                                  labelText: 'PAN',
                                ),
                              ),
                            ),
                            if (isGstCompany && _registrationType != 3) ...[
                              const SizedBox(width: 12),
                              Expanded(
                                flex: 2,
                                child: TextFormField(
                                  controller: _gstinCtrl,
                                  decoration: const InputDecoration(
                                    labelText: 'GSTIN',
                                  ),
                                  onChanged: (val) {
                                    final matched = resolveIndianGstState(
                                      gstin: val,
                                    );
                                    if (matched != null &&
                                        matched.code != _selectedState?.code) {
                                      setState(() => _selectedState = matched);
                                    }
                                  },
                                ),
                              ),
                            ],
                          ],
                        ),
                        const SizedBox(height: 12),

                        // 10. Credit Days & Credit Limit
                        Row(
                          children: [
                            Expanded(
                              child: TextFormField(
                                controller: _creditDaysCtrl,
                                decoration: const InputDecoration(
                                  labelText: 'Credit Days',
                                ),
                                keyboardType: TextInputType.number,
                              ),
                            ),
                            const SizedBox(width: 12),
                            Expanded(
                              child: TextFormField(
                                controller: _creditLimitCtrl,
                                decoration: const InputDecoration(
                                  labelText: 'Credit Limit (₹)',
                                ),
                                keyboardType:
                                    const TextInputType.numberWithOptions(
                                      decimal: true,
                                    ),
                              ),
                            ),
                          ],
                        ),
                      ],
                    ),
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
            ElevatedButton(
              style: ElevatedButton.styleFrom(minimumSize: const Size(110, 42)),
              onPressed: _saving ? null : _submit,
              child: _saving
                  ? const SizedBox(
                      width: 16,
                      height: 16,
                      child: CircularProgressIndicator(
                        strokeWidth: 2,
                        color: Colors.white,
                      ),
                    )
                  : Text(isEdit ? 'Update' : 'Create'),
            ),
          ],
        ),
      ),
    );
  }
}
