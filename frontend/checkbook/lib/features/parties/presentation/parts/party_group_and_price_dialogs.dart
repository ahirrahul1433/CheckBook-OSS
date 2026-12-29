part of '../party_master_screen.dart';

class _AccountGroupDialog extends ConsumerStatefulWidget {
  const _AccountGroupDialog({this.existing});

  final AccountGroupDto? existing;

  @override
  ConsumerState<_AccountGroupDialog> createState() =>
      _AccountGroupDialogState();
}

class _AccountGroupDialogState extends ConsumerState<_AccountGroupDialog> {
  final _formKey = GlobalKey<FormState>();
  late final TextEditingController _nameCtrl;
  late final TextEditingController _parentCtrl;
  late String _nature;
  bool _saving = false;

  @override
  void initState() {
    super.initState();
    final e = widget.existing;
    _nameCtrl = TextEditingController(text: e?.groupName ?? '');
    _parentCtrl =
        TextEditingController(text: e?.parentGroupName ?? 'Primary');
    _nature = e?.nature ?? 'Expense';
  }

  @override
  void dispose() {
    _nameCtrl.dispose();
    _parentCtrl.dispose();
    super.dispose();
  }

  Future<void> _submit() async {
    if (!_formKey.currentState!.validate()) return;
    setState(() => _saving = true);

    final dto = AccountGroupCreateUpdateDto(
      groupName: _nameCtrl.text.trim(),
      nature: _nature,
      parentGroupName: _parentCtrl.text.trim(),
    );

    try {
      final repo = ref.read(partyRepositoryProvider);
      if (widget.existing == null) {
        await repo.createAccountGroup(dto);
      } else {
        await repo.updateAccountGroup(widget.existing!.id, dto);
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
    final isEdit = widget.existing != null;
    final isSystem = widget.existing?.isSystem == true;

    return AlertDialog(
      title: Text('${isEdit ? 'Edit' : 'Add'} Account Group'),
      content: SizedBox(
        width: 420,
        child: Form(
          key: _formKey,
          child: Column(
            mainAxisSize: MainAxisSize.min,
            children: [
              TextFormField(
                controller: _nameCtrl,
                enabled: !isSystem,
                autofocus: !isSystem,
                decoration: const InputDecoration(labelText: 'Group Name *'),
                validator: (v) =>
                    (v == null || v.trim().isEmpty) ? 'Required' : null,
              ),
              const SizedBox(height: 12),
              DropdownButtonFormField<String>(
                initialValue: _nature,
                decoration: const InputDecoration(labelText: 'Nature'),
                items: const [
                  DropdownMenuItem(value: 'Asset', child: Text('Asset')),
                  DropdownMenuItem(
                      value: 'Liability', child: Text('Liability')),
                  DropdownMenuItem(value: 'Income', child: Text('Income')),
                  DropdownMenuItem(value: 'Expense', child: Text('Expense')),
                ],
                onChanged: (v) {
                  if (v != null) setState(() => _nature = v);
                },
              ),
              const SizedBox(height: 12),
              TextFormField(
                controller: _parentCtrl,
                decoration:
                    const InputDecoration(labelText: 'Under / Parent Group'),
              ),
            ],
          ),
        ),
      ),
      actions: [
        ExcludeFocus(
          child: TextButton(
            onPressed: _saving ? null : () => Navigator.of(context).pop(false),
            child: const Text('Cancel'),
          ),
        ),
        ElevatedButton(
          onPressed: _saving ? null : _submit,
          child: Text(isEdit ? 'Update' : 'Create'),
        ),
      ],
    );
  }
}

class _PartyPriceListDialog extends ConsumerStatefulWidget {
  const _PartyPriceListDialog({required this.party});

  final PartyDto party;

  @override
  ConsumerState<_PartyPriceListDialog> createState() =>
      _PartyPriceListDialogState();
}

class _PartyPriceListDialogState extends ConsumerState<_PartyPriceListDialog> {
  List<PartyPriceListDto> _rules = const [];
  bool _loading = true;
  bool _saving = false;
  int? _selectedProductId;
  final _rateCtrl = TextEditingController();
  final _buyQtyCtrl = TextEditingController(text: '0');
  final _freeQtyCtrl = TextEditingController(text: '0');

  @override
  void initState() {
    super.initState();
    _load();
  }

  @override
  void dispose() {
    _rateCtrl.dispose();
    _buyQtyCtrl.dispose();
    _freeQtyCtrl.dispose();
    super.dispose();
  }

  Future<void> _load() async {
    setState(() => _loading = true);
    try {
      final list = await ref
          .read(invoiceRepositoryProvider)
          .getPartyPrices(partyId: widget.party.id);
      if (mounted) {
        setState(() {
          _rules = list;
          _loading = false;
        });
      }
    } catch (e) {
      if (mounted) {
        setState(() => _loading = false);
        ScaffoldMessenger.of(context).showSnackBar(
          SnackBar(
            backgroundColor: AppTheme.statusError,
            content: Text('Failed to load price list: $e'),
          ),
        );
      }
    }
  }

  Future<void> _saveRule() async {
    if (_selectedProductId == null) return;
    final rate = double.tryParse(_rateCtrl.text.trim()) ?? 0;
    final buy = double.tryParse(_buyQtyCtrl.text.trim()) ?? 0;
    final free = double.tryParse(_freeQtyCtrl.text.trim()) ?? 0;
    setState(() => _saving = true);
    try {
      await ref.read(invoiceRepositoryProvider).upsertPartyPrice(
            PartyPriceUpsertDto(
              partyId: widget.party.id,
              productId: _selectedProductId!,
              customRate: rate,
              schemeBuyQty: buy,
              schemeFreeQty: free,
            ),
          );
      if (!mounted) return;
      _rateCtrl.clear();
      _buyQtyCtrl.text = '0';
      _freeQtyCtrl.text = '0';
      setState(() => _selectedProductId = null);
      await _load();
    } catch (e) {
      if (mounted) {
        ScaffoldMessenger.of(context).showSnackBar(
          SnackBar(
            backgroundColor: AppTheme.statusError,
            content: Text('Save failed: $e'),
          ),
        );
      }
    } finally {
      if (mounted) setState(() => _saving = false);
    }
  }

  Future<void> _deleteRule(int id) async {
    if (_saving) return;
    setState(() => _saving = true);
    try {
      await ref.read(invoiceRepositoryProvider).deletePartyPrice(id);
      if (!mounted) return;
      await _load();
    } catch (e) {
      if (mounted) {
        ScaffoldMessenger.of(context).showSnackBar(
          SnackBar(
            backgroundColor: AppTheme.statusError,
            content: Text('Delete failed: $e'),
          ),
        );
      }
    } finally {
      if (mounted) setState(() => _saving = false);
    }
  }

  @override
  Widget build(BuildContext context) {
    final products =
        ref.watch(productsListProvider).asData?.value ?? const <ProductDto>[];

    return AlertDialog(
      title: Row(
        children: [
          const Icon(Icons.sell_outlined, color: AppTheme.primaryBlue),
          const SizedBox(width: 8),
          Expanded(
            child: Text(
              'Price List & Schemes — ${widget.party.partyName}',
              overflow: TextOverflow.ellipsis,
            ),
          ),
        ],
      ),
      content: SizedBox(
        width: 640,
        child: Column(
          mainAxisSize: MainAxisSize.min,
          crossAxisAlignment: CrossAxisAlignment.stretch,
          children: [
            Wrap(
              spacing: 10,
              runSpacing: 10,
              crossAxisAlignment: WrapCrossAlignment.center,
              children: [
                SizedBox(
                  width: 240,
                  child: SearchableDropdownField<ProductDto>(
                    autofocus: true,
                    items: products,
                    value: products
                        .where((p) => p.id == _selectedProductId)
                        .firstOrNull,
                    label: 'Product',
                    hintText: 'Type product name or SKU...',
                    labelBuilder: (p) =>
                        '${p.productName} (₹${p.salePrice.toStringAsFixed(2)})',
                    subtitleBuilder: (p) =>
                        p.productCode.isNotEmpty ? 'Code: ${p.productCode}' : '',
                    onChanged: (prod) {
                      final v = prod?.id;
                      setState(() {
                        _selectedProductId = v;
                        final existing =
                            _rules.where((r) => r.productId == v).firstOrNull;
                        if (existing != null) {
                          _rateCtrl.text =
                              existing.customRate.toStringAsFixed(2);
                          _buyQtyCtrl.text =
                              existing.schemeBuyQty.toStringAsFixed(0);
                          _freeQtyCtrl.text =
                              existing.schemeFreeQty.toStringAsFixed(0);
                        } else if (prod != null) {
                          _rateCtrl.text = prod.salePrice.toStringAsFixed(2);
                        }
                      });
                    },
                  ),
                ),
                SizedBox(
                  width: 110,
                  child: TextField(
                    controller: _rateCtrl,
                    keyboardType:
                        const TextInputType.numberWithOptions(decimal: true),
                    decoration: const InputDecoration(
                      isDense: true,
                      labelText: 'Custom Rate',
                    ),
                  ),
                ),
                SizedBox(
                  width: 90,
                  child: TextField(
                    controller: _buyQtyCtrl,
                    keyboardType:
                        const TextInputType.numberWithOptions(decimal: true),
                    decoration: const InputDecoration(
                      isDense: true,
                      labelText: 'Buy Qty',
                    ),
                  ),
                ),
                SizedBox(
                  width: 90,
                  child: TextField(
                    controller: _freeQtyCtrl,
                    keyboardType:
                        const TextInputType.numberWithOptions(decimal: true),
                    decoration: const InputDecoration(
                      isDense: true,
                      labelText: 'Free Qty',
                    ),
                  ),
                ),
                ElevatedButton.icon(
                  style: ElevatedButton.styleFrom(
                      minimumSize: const Size(100, 38)),
                  onPressed:
                      (_saving || _selectedProductId == null) ? null : _saveRule,
                  icon: const Icon(Icons.save_outlined, size: 16),
                  label: const Text('Save'),
                ),
              ],
            ),
            const SizedBox(height: 14),
            if (_loading)
              const Padding(
                padding: EdgeInsets.all(24),
                child: Center(child: CircularProgressIndicator(strokeWidth: 2)),
              )
            else if (_rules.isEmpty)
              Container(
                padding: const EdgeInsets.all(20),
                decoration: BoxDecoration(
                  color: AppTheme.bgPage,
                  borderRadius: BorderRadius.circular(8),
                  border: Border.all(color: AppTheme.borderColor),
                ),
                child: const Center(
                  child: Text(
                    'No party-specific rates or schemes configured yet.',
                    style: TextStyle(color: AppTheme.textSecondary),
                  ),
                ),
              )
            else
              ConstrainedBox(
                constraints: const BoxConstraints(maxHeight: 260),
                child: SingleChildScrollView(
                  child: Column(
                    mainAxisSize: MainAxisSize.min,
                    children: [
                      for (int i = 0; i < _rules.length; i++) ...[
                        if (i > 0) const Divider(height: 1),
                        ListTile(
                          dense: true,
                          title: Text(_rules[i].productName,
                              style:
                                  const TextStyle(fontWeight: FontWeight.w600)),
                          subtitle: Text(
                            'Rate: ₹${_rules[i].customRate.toStringAsFixed(2)}'
                            '${(_rules[i].schemeBuyQty > 0 && _rules[i].schemeFreeQty > 0) ? ' · Scheme: ${_rules[i].schemeBuyQty.toStringAsFixed(0)} + ${_rules[i].schemeFreeQty.toStringAsFixed(0)} Free' : ''}',
                          ),
                          trailing: Row(
                            mainAxisSize: MainAxisSize.min,
                            children: [
                              IconButton(
                                tooltip: 'Edit',
                                icon: const Icon(Icons.edit_outlined,
                                    size: 18, color: AppTheme.primaryBlue),
                                onPressed: () {
                                  final r = _rules[i];
                                  setState(() {
                                    _selectedProductId = r.productId;
                                    _rateCtrl.text =
                                        r.customRate.toStringAsFixed(2);
                                    _buyQtyCtrl.text =
                                        r.schemeBuyQty.toStringAsFixed(0);
                                    _freeQtyCtrl.text =
                                        r.schemeFreeQty.toStringAsFixed(0);
                                  });
                                },
                              ),
                              IconButton(
                                tooltip: 'Remove',
                                icon: const Icon(Icons.delete_outline,
                                    size: 18, color: AppTheme.statusError),
                                onPressed: () => _deleteRule(_rules[i].id),
                              ),
                            ],
                          ),
                        ),
                      ],
                    ],
                  ),
                ),
              ),
          ],
        ),
      ),
      actions: [
        ExcludeFocus(
          child: TextButton(
            onPressed: () => Navigator.of(context).pop(),
            child: const Text('Close'),
          ),
        ),
      ],
    );
  }
}
