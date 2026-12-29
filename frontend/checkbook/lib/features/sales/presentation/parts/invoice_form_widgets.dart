part of '../sales_screen.dart';

class _SearchableProductField extends StatelessWidget {
  const _SearchableProductField({
    required this.controller,
    required this.focusNode,
    required this.products,
    this.selectedProduct,
    required this.onSelected,
    this.onBarcodeMatched,
    this.onArrowUp,
    this.onArrowDown,
    required this.onAddNew,
  });

  final TextEditingController controller;
  final FocusNode focusNode;
  final List<ProductDto> products;
  final ProductDto? selectedProduct;
  final ValueChanged<ProductDto> onSelected;
  final ValueChanged<ProductDto>? onBarcodeMatched;
  final VoidCallback? onArrowUp;
  final VoidCallback? onArrowDown;
  final VoidCallback onAddNew;

  ProductDto? _findExactBarcodeMatch(String rawQuery) {
    final q = rawQuery.trim().toLowerCase();
    if (q.isEmpty) return null;
    for (final p in products) {
      if (p.barcode.trim().isNotEmpty && p.barcode.trim().toLowerCase() == q) {
        return p;
      }
    }
    return null;
  }

  @override
  Widget build(BuildContext context) {
    return SearchableDropdownField<ProductDto>(
      items: products,
      value: selectedProduct,
      controller: controller,
      focusNode: focusNode,
      label: '',
      hintText: 'Type name, code, or scan barcode...',
      showBorder: false,
      showDropdownArrow: false,
      filterPredicate: (p, q) =>
          p.productName.toLowerCase().contains(q) ||
          p.productCode.toLowerCase().contains(q) ||
          p.barcode.toLowerCase().contains(q),
      exactMatchResolver: _findExactBarcodeMatch,
      onExactMatchSelected: onBarcodeMatched ?? onSelected,
      labelBuilder: (p) => p.productName,
      subtitleBuilder: (p) =>
          '${p.productCode}${p.barcode.isNotEmpty ? ' · [${p.barcode}]' : ''} · ₹${p.salePrice.toStringAsFixed(2)} · Stock: ${p.currentStock.toStringAsFixed(1)}',
      onAddNew: onAddNew,
      addNewLabel: '+ Add Product',
      quickAddTooltip: 'Quick Add Product',
      onChanged: (p) {
        if (p != null) {
          onSelected(p);
        }
      },
      onArrowUpWhenClosed: onArrowUp,
      onArrowDownWhenClosed: onArrowDown,
    );
  }
}

class _QuickAddProductDialog extends ConsumerStatefulWidget {
  const _QuickAddProductDialog({this.initialName = ''});
  final String initialName;

  @override
  ConsumerState<_QuickAddProductDialog> createState() =>
      _QuickAddProductDialogState();
}

class _QuickAddProductDialogState
    extends ConsumerState<_QuickAddProductDialog> {
  final _formKey = GlobalKey<FormState>();
  late final TextEditingController _codeCtrl;
  late final TextEditingController _nameCtrl;
  final _unitCtrl = TextEditingController(text: 'PCS');
  final _gstCtrl = TextEditingController(text: '18');
  final _purchaseCtrl = TextEditingController(text: '0');
  final _saleCtrl = TextEditingController(text: '0');
  bool _saving = false;

  @override
  void initState() {
    super.initState();
    _nameCtrl = TextEditingController(text: widget.initialName);
    final slug = widget.initialName
        .replaceAll(RegExp(r'[^A-Za-z0-9]'), '')
        .toUpperCase();
    _codeCtrl = TextEditingController(
      text: slug.isEmpty
          ? 'PRD-${DateTime.now().millisecondsSinceEpoch % 10000}'
          : slug.substring(0, math.min(6, slug.length)),
    );
  }

  @override
  void dispose() {
    _codeCtrl.dispose();
    _nameCtrl.dispose();
    _unitCtrl.dispose();
    _gstCtrl.dispose();
    _purchaseCtrl.dispose();
    _saleCtrl.dispose();
    super.dispose();
  }

  Future<void> _save() async {
    if (!_formKey.currentState!.validate()) return;
    setState(() => _saving = true);

    final dto = ProductCreateDto(
      productCode: _codeCtrl.text.trim(),
      productName: _nameCtrl.text.trim(),
      unit: _unitCtrl.text.trim().isEmpty ? 'PCS' : _unitCtrl.text.trim(),
      gstPercent: double.tryParse(_gstCtrl.text.trim()) ?? 0,
      purchasePrice: double.tryParse(_purchaseCtrl.text.trim()) ?? 0,
      salePrice: double.tryParse(_saleCtrl.text.trim()) ?? 0,
    );

    try {
      final repo = ref.read(inventoryRepositoryProvider);
      await repo.createProduct(dto);
      final all = await repo.getProducts();
      final created =
          all
              .where(
                (p) =>
                    p.productCode.toLowerCase() ==
                    dto.productCode.toLowerCase(),
              )
              .firstOrNull ??
          all.last;
      if (!mounted) return;
      Navigator.of(context).pop(created);
    } catch (e) {
      if (!mounted) return;
      setState(() => _saving = false);
      ScaffoldMessenger.of(context).showSnackBar(
        SnackBar(
          backgroundColor: AppTheme.statusError,
          content: Text('Add product failed: $e'),
        ),
      );
    }
  }

  @override
  Widget build(BuildContext context) {
    return AlertDialog(
      title: const Text('Quick Add Product'),
      content: SizedBox(
        width: 420,
        child: Form(
          key: _formKey,
          child: Column(
            mainAxisSize: MainAxisSize.min,
            children: [
              Row(
                children: [
                  Expanded(
                    child: TextFormField(
                      controller: _codeCtrl,
                      decoration: const InputDecoration(labelText: 'Code *'),
                      validator: (v) =>
                          (v == null || v.trim().isEmpty) ? 'Required' : null,
                    ),
                  ),
                  const SizedBox(width: 12),
                  Expanded(
                    flex: 2,
                    child: TextFormField(
                      controller: _nameCtrl,
                      autofocus: true,
                      decoration: const InputDecoration(labelText: 'Name *'),
                      validator: (v) =>
                          (v == null || v.trim().isEmpty) ? 'Required' : null,
                    ),
                  ),
                ],
              ),
              const SizedBox(height: 12),
              Row(
                children: [
                  Expanded(
                    child: TextFormField(
                      controller: _unitCtrl,
                      decoration: const InputDecoration(labelText: 'Unit'),
                    ),
                  ),
                  const SizedBox(width: 12),
                  Expanded(
                    child: TextFormField(
                      controller: _gstCtrl,
                      decoration: const InputDecoration(labelText: 'GST %'),
                      keyboardType: const TextInputType.numberWithOptions(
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
                      controller: _purchaseCtrl,
                      decoration: const InputDecoration(
                        labelText: 'Purchase Rate',
                      ),
                      keyboardType: const TextInputType.numberWithOptions(
                        decimal: true,
                      ),
                    ),
                  ),
                  const SizedBox(width: 12),
                  Expanded(
                    child: TextFormField(
                      controller: _saleCtrl,
                      decoration: const InputDecoration(
                        labelText: 'Sale Rate *',
                      ),
                      keyboardType: const TextInputType.numberWithOptions(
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
      actions: [
        ExcludeFocus(
          child: TextButton(
            onPressed: _saving ? null : () => Navigator.of(context).pop(),
            child: const Text('Cancel'),
          ),
        ),
        ElevatedButton(
          style: ElevatedButton.styleFrom(minimumSize: const Size(110, 40)),
          onPressed: _saving ? null : _save,
          child: _saving
              ? const SizedBox(
                  width: 16,
                  height: 16,
                  child: CircularProgressIndicator(
                    strokeWidth: 2,
                    color: Colors.white,
                  ),
                )
              : const Text('Save'),
        ),
      ],
    );
  }
}

String _formatBoxHelper(_DraftLineItem line) {
  String fmt(double v) =>
      v == v.roundToDouble() ? v.toStringAsFixed(0) : v.toStringAsFixed(2);
  final unit = line.product?.unit ?? 'PCS';
  if (line.isBoxMode) {
    return '${fmt(line.rawQty)} Box = ${fmt(line.qty)} $unit';
  }
  final upb = line.unitsPerBox;
  final boxes = (line.qty / upb).floor();
  final rem = line.qty % upb;
  if (boxes <= 0) return '1 Box = ${fmt(upb)} $unit';
  if (rem == 0) return '$boxes Box (${fmt(line.qty)} $unit)';
  return '$boxes Box + ${fmt(rem)} $unit';
}

class _UnitModePill extends StatelessWidget {
  const _UnitModePill({
    required this.label,
    required this.selected,
    required this.onTap,
  });

  final String label;
  final bool selected;
  final VoidCallback onTap;

  @override
  Widget build(BuildContext context) {
    final theme = Theme.of(context);
    final isDark = theme.brightness == Brightness.dark;
    final borderCol = isDark ? AppTheme.darkBorder : AppTheme.borderColor;
    final secondaryTxt =
        theme.textTheme.bodyMedium?.color ?? AppTheme.textSecondary;
    return InkWell(
      onTap: onTap,
      borderRadius: BorderRadius.circular(4),
      child: Container(
        padding: const EdgeInsets.symmetric(horizontal: 5, vertical: 2),
        decoration: BoxDecoration(
          color: selected
              ? AppTheme.primaryBlue
              : theme.scaffoldBackgroundColor,
          borderRadius: BorderRadius.circular(4),
          border: Border.all(
            color: selected ? AppTheme.primaryBlue : borderCol,
          ),
        ),
        child: Text(
          label,
          style: TextStyle(
            fontSize: 9.5,
            fontWeight: FontWeight.w700,
            color: selected ? Colors.white : secondaryTxt,
          ),
        ),
      ),
    );
  }
}

class _StockWarningBadge extends StatelessWidget {
  const _StockWarningBadge({required this.available, required this.requested});

  final double available;
  final double requested;

  @override
  Widget build(BuildContext context) {
    final theme = Theme.of(context);
    final secondaryTxt =
        theme.textTheme.bodyMedium?.color ?? AppTheme.textSecondary;
    final isZeroOrNeg = available <= 0;
    final isShort = available < requested;
    final color = isZeroOrNeg
        ? AppTheme.statusError
        : (isShort ? AppTheme.statusWarning : secondaryTxt);
    final bgColor = isZeroOrNeg
        ? AppTheme.statusError.withValues(alpha: 0.1)
        : (isShort
              ? AppTheme.statusWarning.withValues(alpha: 0.12)
              : theme.scaffoldBackgroundColor);
    final availText = available == available.roundToDouble()
        ? available.toStringAsFixed(0)
        : available.toStringAsFixed(2);

    return Container(
      padding: const EdgeInsets.symmetric(horizontal: 6, vertical: 2),
      decoration: BoxDecoration(
        color: bgColor,
        borderRadius: BorderRadius.circular(4),
        border: Border.all(color: color.withValues(alpha: 0.35)),
      ),
      child: Text(
        isShort ? 'Stock: $availText (Short)' : 'Stock: $availText',
        style: TextStyle(
          fontSize: 10.5,
          fontWeight: isShort ? FontWeight.w700 : FontWeight.w500,
          color: color,
        ),
      ),
    );
  }
}

class _GridHeader extends StatelessWidget {
  const _GridHeader(this.label);
  final String label;

  @override
  Widget build(BuildContext context) {
    final secondaryTxt =
        Theme.of(context).textTheme.bodyMedium?.color ?? AppTheme.textSecondary;
    return Padding(
      padding: const EdgeInsets.symmetric(horizontal: 8, vertical: 10),
      child: Text(
        label,
        style: TextStyle(
          fontSize: 12,
          fontWeight: FontWeight.w700,
          color: secondaryTxt,
        ),
      ),
    );
  }
}
