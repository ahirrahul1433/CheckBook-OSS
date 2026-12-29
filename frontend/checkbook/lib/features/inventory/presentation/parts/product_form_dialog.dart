part of '../inventory_screen.dart';

class _ProductFormDialog extends ConsumerStatefulWidget {
  const _ProductFormDialog({this.existing});

  final ProductDto? existing;

  @override
  ConsumerState<_ProductFormDialog> createState() => _ProductFormDialogState();
}

class _ProductFormDialogState extends ConsumerState<_ProductFormDialog> {
  final _formKey = GlobalKey<FormState>();
  late final TextEditingController _codeCtrl;
  late final TextEditingController _nameCtrl;
  late final TextEditingController _hsnCtrl;
  late final TextEditingController _unitCtrl;
  late final TextEditingController _unitsPerBoxCtrl;
  late final TextEditingController _volumePerUnitCtrl;
  late final TextEditingController _mrpCtrl;
  late final TextEditingController _gstCtrl;
  late final TextEditingController _purchaseCtrl;
  late final TextEditingController _saleCtrl;
  late final TextEditingController _reorderCtrl;
  late final TextEditingController _openingStockCtrl;
  late final TextEditingController _barcodeCtrl;
  String _selectedCategory = '';
  String _selectedGroup = '';
  DateTime? _openingStockDate;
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
    _codeCtrl = TextEditingController(text: e?.productCode ?? '');
    _nameCtrl = TextEditingController(text: e?.productName ?? '');
    _selectedCategory = e?.category ?? '';
    _selectedGroup = e?.productGroup ?? '';
    _hsnCtrl = TextEditingController(text: e?.hsnCode ?? '');
    _unitCtrl = TextEditingController(text: e?.unit ?? 'PCS');
    _unitsPerBoxCtrl = TextEditingController(
      text: (e?.unitsPerBox ?? 1).toStringAsFixed(0),
    );
    _volumePerUnitCtrl = TextEditingController(text: e?.volumePerUnit ?? '');
    _mrpCtrl = TextEditingController(text: (e?.mrp ?? 0).toStringAsFixed(2));
    _gstCtrl = TextEditingController(
      text: (e?.gstPercent ?? (ref.read(isGstCompanyProvider) ? 18 : 0))
          .toStringAsFixed(0),
    );
    _purchaseCtrl = TextEditingController(
      text: (e?.purchasePrice ?? 0).toStringAsFixed(2),
    );
    _saleCtrl = TextEditingController(
      text: (e?.salePrice ?? 0).toStringAsFixed(2),
    );
    _reorderCtrl = TextEditingController(
      text: (e?.reorderLevel ?? 0).toStringAsFixed(0),
    );
    _openingStockCtrl = TextEditingController(
      text: (e?.currentStock ?? 0).toStringAsFixed(2),
    );
    _barcodeCtrl = TextEditingController(text: e?.barcode ?? '');
  }

  @override
  void dispose() {
    _codeCtrl.dispose();
    _nameCtrl.dispose();
    _hsnCtrl.dispose();
    _unitCtrl.dispose();
    _unitsPerBoxCtrl.dispose();
    _volumePerUnitCtrl.dispose();
    _mrpCtrl.dispose();
    _gstCtrl.dispose();
    _purchaseCtrl.dispose();
    _saleCtrl.dispose();
    _reorderCtrl.dispose();
    _openingStockCtrl.dispose();
    _barcodeCtrl.dispose();
    super.dispose();
  }

  Future<void> _quickAddMaster(bool isCategory) async {
    final ctrl = TextEditingController();
    final created = await showDialog<String>(
      context: context,
      builder: (ctx) => AlertDialog(
        title: Text(isCategory ? 'New Category' : 'New Product Group'),
        content: TextField(
          controller: ctrl,
          autofocus: true,
          decoration: InputDecoration(
            labelText: isCategory ? 'Category Name *' : 'Group Name *',
          ),
        ),
        actions: [
          ExcludeFocus(
            child: TextButton(
              onPressed: () => Navigator.of(ctx).pop(),
              child: const Text('Cancel'),
            ),
          ),
          ElevatedButton(
            onPressed: () => Navigator.of(ctx).pop(ctrl.text.trim()),
            child: const Text('Add'),
          ),
        ],
      ),
    );
    ctrl.dispose();
    if (created == null || created.isEmpty) return;

    try {
      final repo = ref.read(inventoryRepositoryProvider);
      if (isCategory) {
        await repo.createCategory(ProductMasterNameDto(name: created));
        ref.invalidate(productCategoriesProvider);
        if (mounted) setState(() => _selectedCategory = created);
      } else {
        await repo.createGroup(ProductMasterNameDto(name: created));
        ref.invalidate(productGroupsProvider);
        if (mounted) setState(() => _selectedGroup = created);
      }
    } catch (e) {
      if (!mounted) return;
      ScaffoldMessenger.of(context).showSnackBar(
        SnackBar(
          backgroundColor: AppTheme.statusError,
          content: Text('Failed to add: $e'),
        ),
      );
    }
  }

  Future<void> _submit() async {
    if (!_formKey.currentState!.validate()) return;
    setState(() => _saving = true);

    final isGstCompany = ref.read(isGstCompanyProvider);
    final dto = ProductCreateDto(
      productCode: _codeCtrl.text.trim(),
      productName: _nameCtrl.text.trim(),
      category: _selectedCategory,
      productGroup: _selectedGroup,
      hsnCode: isGstCompany ? _hsnCtrl.text.trim() : '',
      unit: _unitCtrl.text.trim().isEmpty ? 'PCS' : _unitCtrl.text.trim(),
      unitsPerBox: double.tryParse(_unitsPerBoxCtrl.text.trim()) ?? 1.0,
      volumePerUnit: _volumePerUnitCtrl.text.trim(),
      mrp: double.tryParse(_mrpCtrl.text.trim()) ?? 0.0,
      gstPercent: isGstCompany
          ? (double.tryParse(_gstCtrl.text.trim()) ?? 0)
          : 0,
      purchasePrice: double.tryParse(_purchaseCtrl.text.trim()) ?? 0,
      salePrice: double.tryParse(_saleCtrl.text.trim()) ?? 0,
      reorderLevel: double.tryParse(_reorderCtrl.text.trim()) ?? 0,
      openingStock: double.tryParse(_openingStockCtrl.text.trim()) ?? 0,
      openingStockDate: _openingStockDate,
      barcode: _barcodeCtrl.text.trim(),
    );

    try {
      final repo = ref.read(inventoryRepositoryProvider);
      if (widget.existing == null) {
        await repo.createProduct(dto);
      } else {
        await repo.updateProduct(widget.existing!.id, dto);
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
    final catNames = (ref.watch(productCategoriesProvider).asData?.value ?? [])
        .map((c) => c.name)
        .toList();
    if (_selectedCategory.isNotEmpty && !catNames.contains(_selectedCategory)) {
      catNames.insert(0, _selectedCategory);
    }
    final grpNames = (ref.watch(productGroupsProvider).asData?.value ?? [])
        .map((g) => g.name)
        .toList();
    if (_selectedGroup.isNotEmpty && !grpNames.contains(_selectedGroup)) {
      grpNames.insert(0, _selectedGroup);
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
          title: Text(isEdit ? 'Edit Product' : 'Add Product'),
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
                        // 1. Product Name
                        TextFormField(
                          controller: _nameCtrl,
                          autofocus: true,
                          decoration: const InputDecoration(
                            labelText: 'Product Name *',
                          ),
                          validator: (v) => (v == null || v.trim().isEmpty)
                              ? 'Required'
                              : null,
                        ),
                        const SizedBox(height: 12),

                        // 2. Product Category & 3. Product Group
                        Row(
                          children: [
                            Expanded(
                              child: DropdownButtonFormField<String>(
                                isExpanded: true,
                                initialValue: _selectedCategory.isEmpty
                                    ? null
                                    : _selectedCategory,
                                decoration: InputDecoration(
                                  labelText: 'Product Category',
                                  suffixIcon: ExcludeFocus(
                                    child: IconButton(
                                      tooltip: 'Quick Add Category',
                                      icon: const Icon(Icons.add, size: 18),
                                      onPressed: () => _quickAddMaster(true),
                                    ),
                                  ),
                                ),
                                items: catNames
                                    .map(
                                      (c) => DropdownMenuItem(
                                        value: c,
                                        child: Text(
                                          c,
                                          overflow: TextOverflow.ellipsis,
                                        ),
                                      ),
                                    )
                                    .toList(),
                                onChanged: (v) =>
                                    setState(() => _selectedCategory = v ?? ''),
                              ),
                            ),
                            const SizedBox(width: 12),
                            Expanded(
                              child: DropdownButtonFormField<String>(
                                isExpanded: true,
                                initialValue: _selectedGroup.isEmpty
                                    ? null
                                    : _selectedGroup,
                                decoration: InputDecoration(
                                  labelText: 'Product Group',
                                  suffixIcon: ExcludeFocus(
                                    child: IconButton(
                                      tooltip: 'Quick Add Group',
                                      icon: const Icon(Icons.add, size: 18),
                                      onPressed: () => _quickAddMaster(false),
                                    ),
                                  ),
                                ),
                                items: grpNames
                                    .map(
                                      (g) => DropdownMenuItem(
                                        value: g,
                                        child: Text(
                                          g,
                                          overflow: TextOverflow.ellipsis,
                                        ),
                                      ),
                                    )
                                    .toList(),
                                onChanged: (v) =>
                                    setState(() => _selectedGroup = v ?? ''),
                              ),
                            ),
                          ],
                        ),
                        const SizedBox(height: 12),

                        // 4. Tax / GST % + HSN Code
                        if (isGstCompany)
                          Row(
                            children: [
                              Expanded(
                                child: TextFormField(
                                  controller: _gstCtrl,
                                  decoration: const InputDecoration(
                                    labelText: 'Tax / GST %',
                                  ),
                                  keyboardType:
                                      const TextInputType.numberWithOptions(
                                        decimal: true,
                                      ),
                                ),
                              ),
                              const SizedBox(width: 12),
                              Expanded(
                                child: TextFormField(
                                  controller: _hsnCtrl,
                                  decoration: const InputDecoration(
                                    labelText: 'HSN Code',
                                  ),
                                ),
                              ),
                            ],
                          ),
                        const SizedBox(height: 12),

                        // 5. Purchase Rate & 6. Sale Rate
                        Row(
                          children: [
                            Expanded(
                              child: TextFormField(
                                controller: _purchaseCtrl,
                                decoration: const InputDecoration(
                                  labelText: 'Purchase Rate (₹)',
                                ),
                                keyboardType:
                                    const TextInputType.numberWithOptions(
                                      decimal: true,
                                    ),
                              ),
                            ),
                            const SizedBox(width: 12),
                            Expanded(
                              child: TextFormField(
                                controller: _saleCtrl,
                                decoration: const InputDecoration(
                                  labelText: 'Sale Rate (₹) *',
                                ),
                                keyboardType:
                                    const TextInputType.numberWithOptions(
                                      decimal: true,
                                    ),
                                validator: (v) =>
                                    (v == null ||
                                        double.tryParse(v.trim()) == null)
                                    ? 'Valid number required'
                                    : null,
                              ),
                            ),
                          ],
                        ),
                        const SizedBox(height: 12),

                        // 7. Unit / Box (Primary Unit + Units per Box)
                        Row(
                          children: [
                            Expanded(
                              child: TextFormField(
                                controller: _unitCtrl,
                                decoration: const InputDecoration(
                                  labelText: 'Unit (PCS / BOX / LTR / KG)',
                                ),
                              ),
                            ),
                            const SizedBox(width: 12),
                            Expanded(
                              child: TextFormField(
                                controller: _unitsPerBoxCtrl,
                                decoration: const InputDecoration(
                                  labelText: 'Units per Box',
                                ),
                                keyboardType:
                                    const TextInputType.numberWithOptions(
                                      decimal: true,
                                    ),
                              ),
                            ),
                          ],
                        ),
                        const SizedBox(height: 12),

                        // 8. ML / LTR / GM per Unit & 9. MRP / Unit
                        Row(
                          children: [
                            Expanded(
                              child: TextFormField(
                                controller: _volumePerUnitCtrl,
                                decoration: const InputDecoration(
                                  labelText: 'ML / LTR / GM per Unit',
                                ),
                              ),
                            ),
                            const SizedBox(width: 12),
                            Expanded(
                              child: TextFormField(
                                controller: _mrpCtrl,
                                decoration: const InputDecoration(
                                  labelText: 'MRP / Unit (₹)',
                                ),
                                keyboardType:
                                    const TextInputType.numberWithOptions(
                                      decimal: true,
                                    ),
                              ),
                            ),
                          ],
                        ),
                        const SizedBox(height: 12),

                        // 10. Opening Qty + As on Date + Reorder Level (+ Product Code + Barcode)
                        if (!isEdit) ...[
                          Row(
                            children: [
                              Expanded(
                                child: TextFormField(
                                  controller: _openingStockCtrl,
                                  decoration: const InputDecoration(
                                    labelText: 'Opening Qty',
                                  ),
                                  keyboardType:
                                      const TextInputType.numberWithOptions(
                                        decimal: true,
                                      ),
                                ),
                              ),
                              const SizedBox(width: 12),
                              Expanded(
                                child: SmartDateField(
                                  key: const Key('product_opening_as_on_date'),
                                  value: _openingStockDate,
                                  label: 'As on Date',
                                  hintText: 'FY Start Date',
                                  allowEmpty: true,
                                  onChanged: (d) {
                                    setState(() => _openingStockDate = d);
                                    _markDirty();
                                  },
                                ),
                              ),
                              const SizedBox(width: 12),
                              Expanded(
                                child: TextFormField(
                                  controller: _reorderCtrl,
                                  decoration: const InputDecoration(
                                    labelText: 'Reorder Level',
                                  ),
                                  keyboardType:
                                      const TextInputType.numberWithOptions(
                                        decimal: true,
                                      ),
                                ),
                              ),
                            ],
                          ),
                          const SizedBox(height: 12),
                          Row(
                            children: [
                              Expanded(
                                child: TextFormField(
                                  controller: _codeCtrl,
                                  decoration: const InputDecoration(
                                    labelText: 'Product Code',
                                    hintText: 'Auto if blank',
                                  ),
                                ),
                              ),
                              const SizedBox(width: 12),
                              Expanded(
                                child: TextFormField(
                                  controller: _barcodeCtrl,
                                  decoration: const InputDecoration(
                                    labelText: 'Barcode',
                                  ),
                                ),
                              ),
                            ],
                          ),
                        ] else
                          Row(
                            children: [
                              Expanded(
                                child: TextFormField(
                                  controller: _reorderCtrl,
                                  decoration: const InputDecoration(
                                    labelText: 'Reorder Level',
                                  ),
                                  keyboardType:
                                      const TextInputType.numberWithOptions(
                                        decimal: true,
                                      ),
                                ),
                              ),
                              const SizedBox(width: 12),
                              Expanded(
                                child: TextFormField(
                                  controller: _codeCtrl,
                                  decoration: const InputDecoration(
                                    labelText: 'Product Code',
                                    hintText: 'Auto if blank',
                                  ),
                                ),
                              ),
                              const SizedBox(width: 12),
                              Expanded(
                                child: TextFormField(
                                  controller: _barcodeCtrl,
                                  decoration: const InputDecoration(
                                    labelText: 'Barcode',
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
