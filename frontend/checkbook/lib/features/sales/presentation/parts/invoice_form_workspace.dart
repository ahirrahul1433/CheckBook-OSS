part of '../sales_screen.dart';

class _DraftChargeItem {
  String chargeType;
  final TextEditingController chargeNameCtrl;
  final TextEditingController amountCtrl;
  final TextEditingController gstCtrl;

  _DraftChargeItem({
    this.chargeType = 'Freight',
    String chargeName = 'Freight & Forwarding',
    double amount = 0,
    double gstPercent = 0,
  }) : chargeNameCtrl = TextEditingController(text: chargeName),
       amountCtrl = TextEditingController(
         text: amount > 0 ? amount.toStringAsFixed(2) : '',
       ),
       gstCtrl = TextEditingController(
         text: gstPercent > 0 ? gstPercent.toStringAsFixed(0) : '0',
       );

  double get amount => double.tryParse(amountCtrl.text.trim()) ?? 0;
  double get gstPercent => double.tryParse(gstCtrl.text.trim()) ?? 0;
  double get gstAmount => gstPercent > 0
      ? ((amount * (gstPercent / 100)) * 100).roundToDouble() / 100
      : 0;

  void dispose() {
    chargeNameCtrl.dispose();
    amountCtrl.dispose();
    gstCtrl.dispose();
  }
}

class _DraftLineItem {
  ProductDto? product;
  LastRateDto? lastRate;
  double? customRate;
  double schemeBuyQty = 0;
  double schemeFreeQty = 0;
  final TextEditingController productSearchCtrl = TextEditingController();
  final TextEditingController qtyCtrl = TextEditingController(text: '1');
  final TextEditingController freeQtyCtrl = TextEditingController(text: '0');
  final TextEditingController rateCtrl = TextEditingController(text: '0');
  final TextEditingController gstCtrl = TextEditingController(text: '18');
  final TextEditingController cessCtrl = TextEditingController(text: '0');
  final TextEditingController batchCtrl = TextEditingController();
  final FocusNode productFocusNode = FocusNode();
  final FocusNode qtyFocusNode = FocusNode();
  final FocusNode freeQtyFocusNode = FocusNode();
  final FocusNode rateFocusNode = FocusNode();
  final FocusNode gstFocusNode = FocusNode();
  DateTime? mfgDate;
  DateTime? expiryDate;
  bool isBoxMode = false;

  double get rawQty => double.tryParse(qtyCtrl.text.trim()) ?? 0;
  double get unitsPerBox => (product != null && product!.unitsPerBox > 1)
      ? product!.unitsPerBox
      : 1.0;
  double get qty => isBoxMode ? (rawQty * unitsPerBox) : rawQty;
  double get freeQty => double.tryParse(freeQtyCtrl.text.trim()) ?? 0;
  double get rate => double.tryParse(rateCtrl.text.trim()) ?? 0;
  double get gstPercent => double.tryParse(gstCtrl.text.trim()) ?? 0;
  double get cessPercent => double.tryParse(cessCtrl.text.trim()) ?? 0;
  double get taxable => qty * rate;
  double get gstAmount => taxable * (gstPercent / 100);
  double get total => taxable + gstAmount;

  bool get hasScheme => schemeBuyQty > 0 && schemeFreeQty > 0;

  void applyScheme() {
    if (!hasScheme) return;
    final free = computeSchemeFreeQty(
      qty: qty,
      schemeBuyQty: schemeBuyQty,
      schemeFreeQty: schemeFreeQty,
    );
    freeQtyCtrl.text = free == free.roundToDouble()
        ? free.toStringAsFixed(0)
        : free.toStringAsFixed(2);
  }

  InvoiceLineBreakdown breakdown({
    required bool isTaxInclusive,
    required bool isGstBill,
    bool isExportLut = false,
    bool isReverseCharge = false,
    double discount = 0,
  }) => computeInvoiceLineBreakdown(
    qty: qty,
    rate: rate,
    gstPercent: gstPercent,
    cessPercent: cessPercent,
    discount: discount,
    isTaxInclusive: isTaxInclusive,
    isGstBill: isGstBill,
    isExportLut: isExportLut,
    isReverseCharge: isReverseCharge,
  );

  double effectiveExTaxRate({
    required bool isTaxInclusive,
    required bool isGstBill,
    bool isExportLut = false,
  }) {
    if (!isTaxInclusive ||
        !isGstBill ||
        isExportLut ||
        (gstPercent + cessPercent) <= 0) {
      return rate;
    }
    return (rate * 100.0) / (100.0 + gstPercent + cessPercent);
  }

  bool isBelowCost({
    required bool isTaxInclusive,
    required bool isGstBill,
    bool isExportLut = false,
  }) {
    final prod = product;
    if (prod == null || rate <= 0 || prod.purchasePrice <= 0) return false;
    return effectiveExTaxRate(
          isTaxInclusive: isTaxInclusive,
          isGstBill: isGstBill,
          isExportLut: isExportLut,
        ) <
        prod.purchasePrice;
  }

  void dispose() {
    productSearchCtrl.dispose();
    qtyCtrl.dispose();
    freeQtyCtrl.dispose();
    rateCtrl.dispose();
    gstCtrl.dispose();
    cessCtrl.dispose();
    batchCtrl.dispose();
    productFocusNode.dispose();
    qtyFocusNode.dispose();
    freeQtyFocusNode.dispose();
    rateFocusNode.dispose();
    gstFocusNode.dispose();
  }
}

class InvoiceFormWorkspace extends ConsumerStatefulWidget {
  const InvoiceFormWorkspace({
    super.key,
    required this.isPurchase,
    this.isReturn = false,
    this.existingInvoice,
    this.allInvoices,
    this.initialIndex = 0,
    this.wrapInDialog = true,
    this.isActiveTab = true,
    this.onClose,
    this.onDirtyChanged,
  });

  final bool isPurchase;
  final bool isReturn;
  final InvoiceDto? existingInvoice;
  final List<InvoiceDto>? allInvoices;
  final int initialIndex;
  final bool wrapInDialog;
  final bool isActiveTab;
  final ValueChanged<bool>? onClose;
  final ValueChanged<bool>? onDirtyChanged;

  @override
  ConsumerState<InvoiceFormWorkspace> createState() =>
      _InvoiceFormWorkspaceState();
}

class _InvoiceFormWorkspaceState extends ConsumerState<InvoiceFormWorkspace> {
  final _formKey = GlobalKey<FormState>();
  final _invoiceNoCtrl = TextEditingController();
  final _supplierInvCtrl = TextEditingController();
  final _lutNoCtrl = TextEditingController();
  final _remarksCtrl = TextEditingController();
  final _discountCtrl = TextEditingController(text: '0');
  final _partyFocusNode = FocusNode();

  InvoiceDto? _editingInvoice;
  int _currentIndex = 0;
  DateTime _invoiceDate = DateTime.now();
  DateTime? _dueDate;
  int? _selectedPartyId;
  int? _selectedWarehouseId;
  bool _isCashSale = false;
  bool _isGstBill = true;
  bool _isTaxInclusive = false;
  bool _isReverseCharge = false;
  bool _isExportLut = false;
  bool _discountIsPercent = false;
  bool _autoRoundOff = true;
  final List<_DraftLineItem> _lines = [_DraftLineItem()];
  final List<_DraftChargeItem> _charges = [];
  bool _saving = false;
  bool _isDirty = false;
  bool _suppressDirty = false;
  PartyDto? _lastSelectedParty;
  final List<PartyDto> _quickAddedParties = [];
  Timer? _autosaveTimer;
  DraftAutosaveEntry? _pendingDraft;
  DateTime? _draftSavedAt;

  Future<void> _quickAddParty() async {
    final res = await showQuickAddAccountDialog(
      context,
      defaultAccountGroup: widget.isPurchase
          ? 'Sundry Creditors'
          : 'Sundry Debtors',
      title: widget.isPurchase ? 'Quick Add Supplier' : 'Quick Add Customer',
    );
    if (res == null || !mounted) return;
    setState(() {
      _quickAddedParties.removeWhere((p) => p.id == res.party.id);
      _quickAddedParties.add(res.party);
      _selectedPartyId = res.party.id;
      _updateDueDateFromParty(res.party);
    });
    _markDirty();
  }

  bool get _effectiveIsReturn =>
      widget.isReturn ||
      (_editingInvoice?.invoiceType.toLowerCase().contains('return') ?? false);

  void _markDirty() {
    if (_suppressDirty) return;
    _scheduleDraftAutosave();
    if (_isDirty) return;
    _isDirty = true;
    widget.onDirtyChanged?.call(true);
    if (mounted) {
      setState(() {});
    }
  }

  void _clearDirty() {
    if (!_isDirty) return;
    _isDirty = false;
    widget.onDirtyChanged?.call(false);
  }

  String get _draftFormKey {
    final type = _effectiveIsReturn
        ? (widget.isPurchase ? 'PurchaseReturn' : 'SalesReturn')
        : (widget.isPurchase ? 'Purchase' : 'Sales');
    return 'invoice_$type';
  }

  ({int companyId, int fyId})? _activeTenantIds() {
    final ctx = ref.read(authNotifierProvider).activeContext;
    final companyId = ctx?.company.id;
    final fyId = (ctx?.financialYear['id'] as num?)?.toInt();
    if (companyId == null || fyId == null) return null;
    return (companyId: companyId, fyId: fyId);
  }

  void _scheduleDraftAutosave() {
    if (_editingInvoice != null || widget.existingInvoice != null) return;
    _autosaveTimer?.cancel();
    _autosaveTimer = Timer(const Duration(seconds: 2), _saveDraftSnapshot);
  }

  Future<void> _saveDraftSnapshot() async {
    if (!mounted || _editingInvoice != null || widget.existingInvoice != null) {
      return;
    }
    final tenant = _activeTenantIds();
    if (tenant == null) return;

    final payload = <String, dynamic>{
      'partyId': _selectedPartyId,
      'invoiceDate': _invoiceDate.toIso8601String(),
      'paymentMode': _isCashSale ? 'Cash' : 'Credit',
      'isGstBill': _isGstBill,
      'isTaxInclusive': _isTaxInclusive,
      'remarks': _remarksCtrl.text,
      'lines': _lines
          .map(
            (l) => {
              'productId': l.product?.id,
              'productName': l.product?.productName ?? l.productSearchCtrl.text,
              'qty': l.qtyCtrl.text,
              'freeQty': l.freeQtyCtrl.text,
              'rate': l.rateCtrl.text,
              'gst': l.gstCtrl.text,
              'cess': l.cessCtrl.text,
              'batch': l.batchCtrl.text,
              'isBoxMode': l.isBoxMode,
            },
          )
          .toList(),
      'charges': _charges
          .map(
            (c) => {
              'chargeType': c.chargeType,
              'chargeName': c.chargeNameCtrl.text,
              'amount': c.amountCtrl.text,
              'gstPercent': c.gstCtrl.text,
            },
          )
          .toList(),
    };

    await ref
        .read(draftAutosaveStorageProvider)
        .saveDraft(
          companyId: tenant.companyId,
          fyId: tenant.fyId,
          formKey: _draftFormKey,
          payload: payload,
        );
    if (mounted) {
      setState(() => _draftSavedAt = DateTime.now());
    }
  }

  Future<void> _checkPendingDraft() async {
    if (_editingInvoice != null || widget.existingInvoice != null) return;
    final tenant = _activeTenantIds();
    if (tenant == null) return;
    final entry = await ref
        .read(draftAutosaveStorageProvider)
        .loadDraft(
          companyId: tenant.companyId,
          fyId: tenant.fyId,
          formKey: _draftFormKey,
        );
    if (!mounted || entry == null) return;
    final p = entry.payload;
    final hasMeaningfulData =
        p['partyId'] != null ||
        (p['remarks']?.toString().trim().isNotEmpty ?? false) ||
        (p['lines'] is List &&
            (p['lines'] as List).any(
              (l) =>
                  l is Map &&
                  (l['productId'] != null ||
                      (l['productName']?.toString().trim().isNotEmpty ??
                          false)),
            ));
    if (hasMeaningfulData) {
      setState(() => _pendingDraft = entry);
    }
  }

  Future<void> _clearSavedDraft() async {
    _autosaveTimer?.cancel();
    final tenant = _activeTenantIds();
    if (tenant != null) {
      unawaited(
        ref
            .read(draftAutosaveStorageProvider)
            .clearDraft(
              companyId: tenant.companyId,
              fyId: tenant.fyId,
              formKey: _draftFormKey,
            ),
      );
    }
    if (mounted) {
      setState(() {
        _pendingDraft = null;
        _draftSavedAt = null;
      });
    }
  }

  void _restorePendingDraft() {
    final entry = _pendingDraft;
    if (entry == null) return;
    final p = entry.payload;
    final products =
        ref.read(productsListProvider).asData?.value ?? <ProductDto>[];

    _suppressDirty = true;
    setState(() {
      _selectedPartyId = (p['partyId'] as num?)?.toInt();
      final parsedDate = DateTime.tryParse(p['invoiceDate']?.toString() ?? '');
      if (parsedDate != null) _invoiceDate = parsedDate;
      _isCashSale = p['paymentMode'] == 'Cash';
      _isGstBill = p['isGstBill'] is bool ? p['isGstBill'] as bool : _isGstBill;
      _isTaxInclusive = p['isTaxInclusive'] is bool
          ? p['isTaxInclusive'] as bool
          : _isTaxInclusive;
      _remarksCtrl.text = p['remarks']?.toString() ?? '';

      for (final l in _lines) {
        l.dispose();
      }
      _lines.clear();
      final rawLines = p['lines'] is List ? p['lines'] as List : const [];
      for (final raw in rawLines) {
        if (raw is! Map) continue;
        final line = _DraftLineItem();
        final prodId = (raw['productId'] as num?)?.toInt();
        final prodName = raw['productName']?.toString() ?? '';
        if (prodId != null) {
          line.product =
              products.where((pr) => pr.id == prodId).firstOrNull ??
              ProductDto(
                id: prodId,
                productCode: '',
                productName: prodName,
                description: '',
                category: '',
                hsnCode: '',
                barcode: '',
                unit: 'PCS',
                purchasePrice:
                    double.tryParse(raw['rate']?.toString() ?? '0') ?? 0,
                salePrice: double.tryParse(raw['rate']?.toString() ?? '0') ?? 0,
                gstPercent:
                    double.tryParse(raw['gst']?.toString() ?? '18') ?? 18,
                currentStock: 0,
                reorderLevel: 0,
                isStockItem: true,
                isActive: true,
              );
        }
        line.productSearchCtrl.text = prodName;
        line.qtyCtrl.text = raw['qty']?.toString() ?? '1';
        line.freeQtyCtrl.text = raw['freeQty']?.toString() ?? '0';
        line.rateCtrl.text = raw['rate']?.toString() ?? '0';
        line.gstCtrl.text = raw['gst']?.toString() ?? '18';
        line.cessCtrl.text = raw['cess']?.toString() ?? '0';
        line.batchCtrl.text = raw['batch']?.toString() ?? '';
        line.isBoxMode = raw['isBoxMode'] == true;
        _lines.add(line);
      }
      if (_lines.isEmpty) {
        _lines.add(_DraftLineItem());
      }

      for (final c in _charges) {
        c.dispose();
      }
      _charges.clear();
      final rawCharges = p['charges'] is List ? p['charges'] as List : const [];
      for (final raw in rawCharges) {
        if (raw is! Map) continue;
        _charges.add(
          _DraftChargeItem(
            chargeType: raw['chargeType']?.toString() ?? 'Freight',
            chargeName: raw['chargeName']?.toString() ?? 'Freight & Forwarding',
            amount: double.tryParse(raw['amount']?.toString() ?? '0') ?? 0,
            gstPercent:
                double.tryParse(raw['gstPercent']?.toString() ?? '0') ?? 0,
          ),
        );
      }

      _pendingDraft = null;
      _isDirty = true;
    });
    _suppressDirty = false;
    widget.onDirtyChanged?.call(true);
  }

  Future<void> _requestClose() async {
    if (_saving) return;
    if (_isDirty) {
      final discard = await confirmDiscardChanges(context);
      if (!discard || !mounted) return;
    }
    await _clearSavedDraft();
    _clearDirty();
    _closeSelf(false);
  }

  void _closeSelf(bool saved) {
    if (widget.onClose != null) {
      widget.onClose!(saved);
    } else if (mounted) {
      Navigator.of(context).pop(saved);
    }
  }

  @override
  void initState() {
    super.initState();
    _editingInvoice = widget.existingInvoice;
    _currentIndex = widget.initialIndex;
    if (_editingInvoice != null) {
      _suppressDirty = true;
      _loadInvoiceIntoForm(_editingInvoice!);
      _suppressDirty = false;
    } else {
      final defaultGst = ref.read(billingPreferencesProvider).defaultIsGstBill;
      _isGstBill = defaultGst;
      if (!defaultGst) {
        for (final l in _lines) {
          l.gstCtrl.text = '0';
        }
      }
      Future.microtask(_checkPendingDraft);
    }
    HardwareKeyboard.instance.addHandler(_onFormHardwareKeyEvent);
  }

  @override
  void didUpdateWidget(covariant InvoiceFormWorkspace oldWidget) {
    super.didUpdateWidget(oldWidget);
    if (!oldWidget.isActiveTab && widget.isActiveTab) {
      WidgetsBinding.instance.addPostFrameCallback((_) {
        if (!mounted || !widget.isActiveTab) return;
        if (!FocusScope.of(context).hasFocus && !_isAnyRowFocused()) {
          _partyFocusNode.requestFocus();
        }
      });
    }
  }

  void _loadInvoiceIntoForm(InvoiceDto inv) {
    _editingInvoice = inv;
    _invoiceNoCtrl.text = inv.invoiceNo;
    _invoiceDate = inv.invoiceDate;
    _dueDate = inv.dueDate;
    _selectedPartyId = inv.partyId;
    _selectedWarehouseId = inv.warehouseId;
    _isTaxInclusive = inv.isTaxInclusive;
    _isReverseCharge = inv.isReverseCharge;
    _isExportLut = inv.isExportLut;
    _lutNoCtrl.text = inv.lutNumber ?? '';
    _discountIsPercent = false;
    _discountCtrl.text = inv.discountAmount.toStringAsFixed(2);

    for (final c in _charges) {
      c.dispose();
    }
    _charges.clear();
    for (final c in inv.additionalCharges) {
      _charges.add(
        _DraftChargeItem(
          chargeType: c.chargeType,
          chargeName: c.chargeName,
          amount: c.amount,
          gstPercent: c.gstPercent,
        ),
      );
    }

    // Parse remarks tokens ("Cash | Non-GST | Supplier Inv: ... | ...")
    final parts = inv.remarks
        .split('|')
        .map((e) => e.trim())
        .where((e) => e.isNotEmpty)
        .toList();
    _isCashSale = parts.any((p) => p.toLowerCase() == 'cash');
    _isGstBill = !parts.any((p) => p.toLowerCase() == 'non-gst');
    _supplierInvCtrl.text = inv.documentNo ?? '';
    final extraRemarks = <String>[];
    for (final p in parts) {
      final lower = p.toLowerCase();
      if (lower == 'cash' ||
          lower == 'credit' ||
          lower == 'debit' ||
          lower == 'non-gst') {
        continue;
      }
      if (p.toLowerCase().startsWith('supplier inv:')) {
        if (_supplierInvCtrl.text.isEmpty) {
          _supplierInvCtrl.text = p.substring('supplier inv:'.length).trim();
        }
      } else {
        extraRemarks.add(p);
      }
    }
    _remarksCtrl.text = extraRemarks.join(' | ');

    for (final l in _lines) {
      l.dispose();
    }
    _lines.clear();

    final products =
        ref.read(productsListProvider).asData?.value ?? <ProductDto>[];
    if (inv.items.isEmpty) {
      _lines.add(_DraftLineItem());
    } else {
      for (final item in inv.items) {
        final line = _DraftLineItem();
        final matchedProd = products
            .where((p) => p.id == item.productId)
            .firstOrNull;
        line.product =
            matchedProd ??
            ProductDto(
              id: item.productId,
              productCode: '',
              productName: item.productName,
              barcode: '',
              hsnCode: '',
              category: '',
              description: '',
              unit: 'PCS',
              purchasePrice: item.rate,
              salePrice: item.rate,
              gstPercent: item.gstPercent,
              currentStock: 0,
              reorderLevel: 0,
              isStockItem: true,
              isActive: true,
            );
        line.productSearchCtrl.text = item.productName;
        line.qtyCtrl.text = item.quantity.toString();
        line.freeQtyCtrl.text = item.freeQuantity.toString();
        line.rateCtrl.text = item.rate.toStringAsFixed(2);
        line.gstCtrl.text = _isGstBill
            ? item.gstPercent.toStringAsFixed(0)
            : '0';
        line.cessCtrl.text = item.cessPercent > 0
            ? item.cessPercent.toStringAsFixed(
                item.cessPercent == item.cessPercent.roundToDouble() ? 0 : 2,
              )
            : '0';
        line.batchCtrl.text = item.batchNo ?? '';
        line.mfgDate = item.mfgDate;
        line.expiryDate = item.expiryDate;
        _lines.add(line);
      }
    }
  }

  @override
  void dispose() {
    _autosaveTimer?.cancel();
    HardwareKeyboard.instance.removeHandler(_onFormHardwareKeyEvent);
    _invoiceNoCtrl.dispose();
    _supplierInvCtrl.dispose();
    _lutNoCtrl.dispose();
    _remarksCtrl.dispose();
    _discountCtrl.dispose();
    _partyFocusNode.dispose();
    for (final line in _lines) {
      line.dispose();
    }
    for (final c in _charges) {
      c.dispose();
    }
    super.dispose();
  }

  double get _totalQty => _lines.fold(0, (sum, l) => sum + l.qty);
  double get _rawLineSum => _lines.fold(0, (sum, l) => sum + (l.qty * l.rate));

  double get _discountAmount {
    final val = double.tryParse(_discountCtrl.text.trim()) ?? 0;
    if (val <= 0) return 0;
    return _discountIsPercent ? (_rawLineSum * (val / 100)) : val;
  }

  double _lineDiscFor(_DraftLineItem l) {
    final baseSum = _rawLineSum;
    final discTotal = _discountAmount;
    if (baseSum <= 0 || discTotal <= 0) return 0;
    return discTotal * ((l.qty * l.rate) / baseSum);
  }

  double get _subtotal => _lines.fold(
    0,
    (sum, l) =>
        sum +
        l
            .breakdown(
              isTaxInclusive: _isTaxInclusive,
              isGstBill: _isGstBill,
              isExportLut: _isExportLut && !widget.isPurchase,
              isReverseCharge: _isReverseCharge && widget.isPurchase,
              discount: _isTaxInclusive ? _lineDiscFor(l) : 0,
            )
            .taxableAmount,
  );

  double get _additionalChargesTotal =>
      _charges.fold(0, (sum, c) => sum + c.amount);

  double get _additionalChargesGst =>
      (_isGstBill && !(_isExportLut && !widget.isPurchase))
      ? _charges.fold(0, (sum, c) => sum + c.gstAmount)
      : 0.0;

  double get _totalCess => (_isGstBill && !(_isExportLut && !widget.isPurchase))
      ? _lines.fold<double>(
          0.0,
          (sum, l) =>
              sum +
              l
                  .breakdown(
                    isTaxInclusive: _isTaxInclusive,
                    isGstBill: _isGstBill,
                    isExportLut: _isExportLut && !widget.isPurchase,
                    isReverseCharge: _isReverseCharge && widget.isPurchase,
                    discount: _lineDiscFor(l),
                  )
                  .cessAmount,
        )
      : 0.0;

  double get _totalGst =>
      ((_isGstBill && !(_isExportLut && !widget.isPurchase))
          ? _lines.fold<double>(
              0.0,
              (sum, l) =>
                  sum +
                  l
                      .breakdown(
                        isTaxInclusive: _isTaxInclusive,
                        isGstBill: _isGstBill,
                        isExportLut: _isExportLut && !widget.isPurchase,
                        isReverseCharge: _isReverseCharge && widget.isPurchase,
                        discount: _lineDiscFor(l),
                      )
                      .taxAmount,
            )
          : 0.0) +
      _additionalChargesGst;

  double get _rawTotal {
    final isRcmPurchase = _isReverseCharge && widget.isPurchase;
    final linesNet = _lines.fold(
      0.0,
      (sum, l) =>
          sum +
          l
              .breakdown(
                isTaxInclusive: _isTaxInclusive,
                isGstBill: _isGstBill,
                isExportLut: _isExportLut && !widget.isPurchase,
                isReverseCharge: isRcmPurchase,
                discount: _lineDiscFor(l),
              )
              .lineTotal,
    );
    return math.max(
      0.0,
      linesNet +
          _additionalChargesTotal +
          (isRcmPurchase ? 0.0 : _additionalChargesGst),
    );
  }

  double get _roundOffDelta =>
      _autoRoundOff ? (_rawTotal.roundToDouble() - _rawTotal) : 0.0;

  double get _grandTotal => _rawTotal + _roundOffDelta;

  void _updateDueDateFromParty(PartyDto? party) {
    if (_isCashSale) {
      _dueDate = _invoiceDate;
      return;
    }
    if (party == null) return;
    _dueDate = _invoiceDate.add(Duration(days: party.creditDays));
  }

  void _toggleGstBill(bool isGst) {
    setState(() {
      _isGstBill = isGst;
      for (final l in _lines) {
        if (!isGst) {
          l.gstCtrl.text = '0';
        } else if (l.product != null) {
          l.gstCtrl.text = l.product!.gstPercent.toStringAsFixed(0);
        } else {
          l.gstCtrl.text = '18';
        }
      }
    });
    _markDirty();
  }

  Future<void> _fetchLastRate(
    _DraftLineItem line, {
    bool applyCustomRate = false,
  }) async {
    final partyId = _selectedPartyId;
    final productId = line.product?.id;
    if (partyId == null || productId == null) return;
    try {
      if (!widget.isPurchase) {
        final resolved = await ref
            .read(invoiceRepositoryProvider)
            .resolvePartyPrice(partyId: partyId, productId: productId);
        if (!mounted || line.product?.id != productId) return;
        setState(() {
          line.customRate = resolved.customRate;
          if (applyCustomRate &&
              resolved.customRate != null &&
              resolved.customRate! > 0) {
            line.rateCtrl.text = resolved.customRate!.toStringAsFixed(2);
          }
          if (resolved.lastSoldRate != null) {
            line.lastRate = LastRateDto(
              rate: resolved.lastSoldRate!,
              gstPercent: line.gstPercent,
              invoiceDate: DateTime.now(),
              invoiceNumber: '',
            );
          }
          line.schemeBuyQty = resolved.schemeBuyQty;
          line.schemeFreeQty = resolved.schemeFreeQty;
          line.applyScheme();
        });
      } else {
        final lr = await ref
            .read(invoiceRepositoryProvider)
            .getLastRate(
              partyId: partyId,
              productId: productId,
              invoiceType: 'Purchase',
            );
        if (mounted && line.product?.id == productId) {
          setState(() => line.lastRate = lr);
        }
      }
    } catch (e) {
      debugPrint('[CheckBook] Last rate hint unavailable: $e');
    }
  }

  void _selectProductForLine(_DraftLineItem line, ProductDto prod) {
    setState(() {
      line.product = prod;
      line.productSearchCtrl.text = prod.productName;
      line.rateCtrl.text =
          (widget.isPurchase ? prod.purchasePrice : prod.salePrice)
              .toStringAsFixed(2);
      line.gstCtrl.text = _isGstBill ? prod.gstPercent.toStringAsFixed(0) : '0';
      line.lastRate = null;
      line.customRate = null;
      line.schemeBuyQty = 0;
      line.schemeFreeQty = 0;
    });
    _markDirty();
    _fetchLastRate(line, applyCustomRate: !widget.isPurchase);
    WidgetsBinding.instance.addPostFrameCallback((_) {
      if (mounted) {
        line.qtyFocusNode.requestFocus();
      }
    });
  }

  void _handleBarcodeScanned(_DraftLineItem currentLine, ProductDto prod) {
    final existingLine = _lines
        .where((l) => l != currentLine && l.product?.id == prod.id)
        .firstOrNull;
    if (existingLine != null) {
      final currentQty = double.tryParse(existingLine.qtyCtrl.text.trim()) ?? 1;
      final nextQty = currentQty + 1;
      setState(() {
        existingLine.qtyCtrl.text = nextQty == nextQty.roundToDouble()
            ? nextQty.toStringAsFixed(0)
            : nextQty.toStringAsFixed(2);
        currentLine.product = null;
        currentLine.productSearchCtrl.clear();
      });
      _markDirty();
      WidgetsBinding.instance.addPostFrameCallback((_) {
        if (mounted) {
          currentLine.productFocusNode.requestFocus();
        }
      });
      return;
    }
    _selectProductForLine(currentLine, prod);
  }

  Future<void> _openQuickAddProduct(_DraftLineItem line) async {
    final created = await showDialog<ProductDto>(
      context: context,
      builder: (ctx) => _QuickAddProductDialog(
        initialName: line.productSearchCtrl.text.trim(),
      ),
    );
    if (created != null && mounted) {
      ref.invalidate(productsListProvider);
      _selectProductForLine(line, created);
    }
  }

  void _appendRowAndFocus() {
    final newLine = _DraftLineItem();
    if (!_isGstBill) {
      newLine.gstCtrl.text = '0';
    }
    setState(() => _lines.add(newLine));
    WidgetsBinding.instance.addPostFrameCallback((_) {
      if (mounted) {
        newLine.productFocusNode.requestFocus();
      }
    });
  }

  bool _suppressNextLineSubmit = false;

  void _submitLineToNextRow(int rowIndex, bool isLastRow) {
    if (isLastRow) {
      _appendRowAndFocus();
    } else if (rowIndex + 1 < _lines.length) {
      _lines[rowIndex + 1].productFocusNode.requestFocus();
    }
  }

  void _focusProductRow(int rowIndex) {
    if (rowIndex < 0 || rowIndex >= _lines.length) return;
    final target = _lines[rowIndex];
    target.productFocusNode.requestFocus();
    WidgetsBinding.instance.addPostFrameCallback((_) {
      if (!mounted) return;
      target.productSearchCtrl.selection = TextSelection(
        baseOffset: 0,
        extentOffset: target.productSearchCtrl.text.length,
      );
    });
  }

  KeyEventResult _handleLineEnterKeyEvent(
    KeyEvent event,
    VoidCallback onSubmit,
  ) {
    if (event is! KeyDownEvent) return KeyEventResult.ignored;
    final key = event.logicalKey;
    if ((key == LogicalKeyboardKey.enter ||
            key == LogicalKeyboardKey.numpadEnter) &&
        !isPrimaryModifierPressed() &&
        !isAltPressed() &&
        !isShiftPressed()) {
      _suppressNextLineSubmit = true;
      WidgetsBinding.instance.addPostFrameCallback((_) {
        _suppressNextLineSubmit = false;
      });
      onSubmit();
      return KeyEventResult.handled;
    }
    return KeyEventResult.ignored;
  }

  KeyEventResult _handleLineArrowOrEnterKeyEvent(
    KeyEvent event,
    int rowIndex,
    FocusNode currentFocus,
    TextEditingController currentController,
    VoidCallback onEnter,
  ) {
    if (event is KeyDownEvent &&
        (event.logicalKey == LogicalKeyboardKey.arrowUp ||
            event.logicalKey == LogicalKeyboardKey.arrowDown)) {
      final delta = event.logicalKey == LogicalKeyboardKey.arrowUp ? -1 : 1;
      final targetIndex = rowIndex + delta;
      if (targetIndex < 0 || targetIndex >= _lines.length) {
        return KeyEventResult.handled;
      }
      final currentLine = _lines[rowIndex];
      final targetLine = _lines[targetIndex];
      late final FocusNode targetFocus;
      late final TextEditingController targetController;
      if (identical(currentFocus, currentLine.qtyFocusNode)) {
        targetFocus = targetLine.qtyFocusNode;
        targetController = targetLine.qtyCtrl;
      } else if (identical(currentFocus, currentLine.freeQtyFocusNode)) {
        targetFocus = targetLine.freeQtyFocusNode;
        targetController = targetLine.freeQtyCtrl;
      } else if (identical(currentFocus, currentLine.rateFocusNode)) {
        targetFocus = targetLine.rateFocusNode;
        targetController = targetLine.rateCtrl;
      } else {
        targetFocus = targetLine.gstFocusNode;
        targetController = targetLine.gstCtrl;
      }
      targetFocus.requestFocus();
      WidgetsBinding.instance.addPostFrameCallback((_) {
        if (!mounted) return;
        targetController.selection = TextSelection(
          baseOffset: 0,
          extentOffset: targetController.text.length,
        );
      });
      return KeyEventResult.handled;
    }
    return _handleLineEnterKeyEvent(event, onEnter);
  }

  void _runLineFieldSubmitted(VoidCallback onSubmit) {
    if (_suppressNextLineSubmit) {
      _suppressNextLineSubmit = false;
      return;
    }
    onSubmit();
  }

  Future<bool?> _showCreditLimitWarningDialog({
    required PartyDto party,
    required double currentClosingBalance,
    required double billAmount,
    required double projectedBalance,
  }) {
    final excessAmount = projectedBalance - party.creditLimit;
    Widget metricRow(
      String label,
      String value, {
      Color? valueColor,
      bool bold = false,
    }) {
      return Padding(
        padding: const EdgeInsets.symmetric(vertical: 4),
        child: Row(
          mainAxisAlignment: MainAxisAlignment.spaceBetween,
          children: [
            Text(
              label,
              style: TextStyle(
                fontSize: 13,
                color:
                    Theme.of(context).textTheme.bodyMedium?.color ??
                    AppTheme.textSecondary,
              ),
            ),
            Text(
              value,
              style: TextStyle(
                fontSize: 13,
                fontWeight: bold ? FontWeight.w700 : FontWeight.w600,
                color: valueColor ?? Theme.of(context).colorScheme.onSurface,
              ),
            ),
          ],
        ),
      );
    }

    return showDialog<bool>(
      context: context,
      builder: (ctx) => CallbackShortcuts(
        bindings: {
          const SingleActivator(LogicalKeyboardKey.enter): () =>
              Navigator.of(ctx).pop(true),
          const SingleActivator(LogicalKeyboardKey.numpadEnter): () =>
              Navigator.of(ctx).pop(true),
          const SingleActivator(LogicalKeyboardKey.escape): () =>
              Navigator.of(ctx).pop(false),
        },
        child: AlertDialog(
          title: const Row(
            children: [
              Icon(
                Icons.warning_amber_rounded,
                color: AppTheme.statusError,
                size: 24,
              ),
              SizedBox(width: 8),
              Text('Credit Limit Exceeded Warning'),
            ],
          ),
          content: ConstrainedBox(
            constraints: const BoxConstraints(maxWidth: 440),
            child: SizedBox(
              width: double.maxFinite,
              child: Column(
                mainAxisSize: MainAxisSize.min,
                crossAxisAlignment: CrossAxisAlignment.start,
                children: [
                  Text(
                    'Saving this credit sales invoice will exceed ${party.partyName}\'s approved credit limit.',
                  ),
                  const SizedBox(height: 12),
                  Container(
                    padding: const EdgeInsets.all(12),
                    decoration: BoxDecoration(
                      color: Theme.of(context).scaffoldBackgroundColor,
                      borderRadius: BorderRadius.circular(8),
                      border: Border.all(
                        color: Theme.of(context).brightness == Brightness.dark
                            ? AppTheme.darkBorder
                            : AppTheme.borderColor,
                      ),
                    ),
                    child: Column(
                      children: [
                        metricRow('Customer Name', party.partyName, bold: true),
                        metricRow(
                          'Credit Limit',
                          '₹${party.creditLimit.toStringAsFixed(2)}',
                        ),
                        metricRow(
                          'Current Closing Balance',
                          '₹${currentClosingBalance.toStringAsFixed(2)}',
                        ),
                        metricRow(
                          'This Bill Amount',
                          '₹${billAmount.toStringAsFixed(2)}',
                        ),
                        const Divider(height: 12),
                        metricRow(
                          'Projected New Balance',
                          '₹${projectedBalance.toStringAsFixed(2)}',
                          valueColor: AppTheme.statusError,
                          bold: true,
                        ),
                        metricRow(
                          'Excess Amount',
                          '₹${excessAmount.toStringAsFixed(2)}',
                          valueColor: AppTheme.statusError,
                          bold: true,
                        ),
                      ],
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
              autofocus: true,
              style: ElevatedButton.styleFrom(
                backgroundColor: AppTheme.statusError,
                foregroundColor: Colors.white,
              ),
              onPressed: () => Navigator.of(ctx).pop(true),
              child: const Text('Allow & Save Anyway'),
            ),
          ],
        ),
      ),
    );
  }

  Future<bool?> _showNegativeStockWarningDialog(List<dynamic> shortItems) {
    String fmt(double v) =>
        v == v.roundToDouble() ? v.toStringAsFixed(0) : v.toStringAsFixed(2);
    return showDialog<bool>(
      context: context,
      builder: (ctx) => CallbackShortcuts(
        bindings: {
          const SingleActivator(LogicalKeyboardKey.enter): () =>
              Navigator.of(ctx).pop(true),
          const SingleActivator(LogicalKeyboardKey.numpadEnter): () =>
              Navigator.of(ctx).pop(true),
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
              Text('Negative Stock Warning'),
            ],
          ),
          content: ConstrainedBox(
            constraints: const BoxConstraints(maxWidth: 500),
            child: SizedBox(
              width: double.maxFinite,
              child: Column(
                mainAxisSize: MainAxisSize.min,
                crossAxisAlignment: CrossAxisAlignment.start,
                children: [
                  const Text(
                    'The following items do not have enough stock and will go negative:',
                  ),
                  const SizedBox(height: 12),
                  ConstrainedBox(
                    constraints: const BoxConstraints(maxHeight: 220),
                    child: SingleChildScrollView(
                      child: Table(
                        columnWidths: const {
                          0: FlexColumnWidth(2.4),
                          1: FlexColumnWidth(1.0),
                          2: FlexColumnWidth(1.0),
                          3: FlexColumnWidth(1.0),
                        },
                        border: TableBorder.all(
                          color: Theme.of(context).brightness == Brightness.dark
                              ? AppTheme.darkBorder
                              : AppTheme.borderColor,
                          borderRadius: BorderRadius.circular(6),
                        ),
                        children: [
                          TableRow(
                            decoration: BoxDecoration(
                              color:
                                  Theme.of(context).brightness ==
                                      Brightness.dark
                                  ? const Color(0xFF1E293B)
                                  : AppTheme.bgPage,
                            ),
                            children: const [
                              Padding(
                                padding: EdgeInsets.all(6),
                                child: Text(
                                  'Product',
                                  style: TextStyle(
                                    fontWeight: FontWeight.w700,
                                    fontSize: 12,
                                  ),
                                ),
                              ),
                              Padding(
                                padding: EdgeInsets.all(6),
                                child: Text(
                                  'Avail',
                                  textAlign: TextAlign.right,
                                  style: TextStyle(
                                    fontWeight: FontWeight.w700,
                                    fontSize: 12,
                                  ),
                                ),
                              ),
                              Padding(
                                padding: EdgeInsets.all(6),
                                child: Text(
                                  'Req',
                                  textAlign: TextAlign.right,
                                  style: TextStyle(
                                    fontWeight: FontWeight.w700,
                                    fontSize: 12,
                                  ),
                                ),
                              ),
                              Padding(
                                padding: EdgeInsets.all(6),
                                child: Text(
                                  'Result',
                                  textAlign: TextAlign.right,
                                  style: TextStyle(
                                    fontWeight: FontWeight.w700,
                                    fontSize: 12,
                                  ),
                                ),
                              ),
                            ],
                          ),
                          for (final l in shortItems)
                            TableRow(
                              children: [
                                Padding(
                                  padding: const EdgeInsets.all(6),
                                  child: Text(
                                    l.product!.productName as String,
                                    style: const TextStyle(fontSize: 12),
                                  ),
                                ),
                                Padding(
                                  padding: const EdgeInsets.all(6),
                                  child: Text(
                                    fmt(l.product!.currentStock as double),
                                    textAlign: TextAlign.right,
                                    style: const TextStyle(fontSize: 12),
                                  ),
                                ),
                                Padding(
                                  padding: const EdgeInsets.all(6),
                                  child: Text(
                                    fmt(
                                      (l.qty as double) + (l.freeQty as double),
                                    ),
                                    textAlign: TextAlign.right,
                                    style: const TextStyle(fontSize: 12),
                                  ),
                                ),
                                Padding(
                                  padding: const EdgeInsets.all(6),
                                  child: Text(
                                    fmt(
                                      (l.product!.currentStock as double) -
                                          ((l.qty as double) +
                                              (l.freeQty as double)),
                                    ),
                                    textAlign: TextAlign.right,
                                    style: const TextStyle(
                                      fontSize: 12,
                                      fontWeight: FontWeight.w700,
                                      color: AppTheme.statusError,
                                    ),
                                  ),
                                ),
                              ],
                            ),
                        ],
                      ),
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
              autofocus: true,
              style: ElevatedButton.styleFrom(
                backgroundColor: AppTheme.statusWarning,
                foregroundColor: Colors.white,
              ),
              onPressed: () => Navigator.of(ctx).pop(true),
              child: const Text('Allow & Save Anyway'),
            ),
          ],
        ),
      ),
    );
  }

  Future<void> _submit({bool printAfterSave = false}) async {
    if (!ref.read(isGstCompanyProvider)) {
      _isGstBill = false;
      _isTaxInclusive = false;
      _isExportLut = false;
      _isReverseCharge = false;
      for (final line in _lines) {
        line.gstCtrl.text = '0';
        line.cessCtrl.text = '0';
      }
      for (final charge in _charges) {
        charge.gstCtrl.text = '0';
      }
    }
    if (_saving) return;
    if (!_formKey.currentState!.validate()) return;
    if (_selectedPartyId == null) {
      ScaffoldMessenger.of(context).showSnackBar(
        SnackBar(
          backgroundColor: AppTheme.statusError,
          content: Text(
            'Please select a ${widget.isPurchase ? 'Supplier' : 'Customer'}.',
          ),
        ),
      );
      return;
    }
    final validLines = _lines
        .where((l) => l.product != null && l.qty > 0)
        .toList();
    if (validLines.isEmpty) {
      ScaffoldMessenger.of(context).showSnackBar(
        const SnackBar(
          backgroundColor: AppTheme.statusError,
          content: Text('Add at least one valid product line item.'),
        ),
      );
      return;
    }

    if (ref.read(hasZeroActiveWarehousesProvider)) {
      ScaffoldMessenger.of(context).showSnackBar(
        const SnackBar(
          backgroundColor: AppTheme.statusError,
          content: Text(
            'No active warehouse found. Create or activate at least one warehouse first.',
          ),
        ),
      );
      return;
    }

    if (!widget.isPurchase && !_isCashSale && _selectedPartyId != null) {
      final parties =
          ref.read(partiesListProvider).asData?.value ?? <PartyDto>[];
      final party = parties.where((p) => p.id == _selectedPartyId).firstOrNull;
      if (party != null && party.creditLimit > 0) {
        PartyBalanceDto? bal = ref
            .read(partyBalanceProvider(_selectedPartyId!))
            .asData
            ?.value;
        var balanceFetchFailed = false;
        if (bal == null) {
          try {
            bal = await ref.read(
              partyBalanceProvider(_selectedPartyId!).future,
            );
          } catch (e) {
            debugPrint('[CheckBook] Party balance check failed: $e');
            balanceFetchFailed = true;
          }
        }
        if (balanceFetchFailed) {
          if (!mounted) return;
          final proceed = await showCreditBalanceVerificationWarningDialog(
            context,
            partyName: party.partyName,
            creditLimit: party.creditLimit,
            billAmount: _grandTotal,
          );
          if (proceed != true || !mounted) return;
        } else {
          final currentClosingBalance = bal == null
              ? 0.0
              : (bal.balanceType.toUpperCase() == 'CR'
                    ? -bal.closingBalance
                    : bal.closingBalance);
          final projectedBalance = currentClosingBalance + _grandTotal;
          if (projectedBalance > party.creditLimit) {
            if (!mounted) return;
            final confirmed = await _showCreditLimitWarningDialog(
              party: party,
              currentClosingBalance: currentClosingBalance,
              billAmount: _grandTotal,
              projectedBalance: projectedBalance,
            );
            if (confirmed != true || !mounted) return;
          }
        }
      }
    }

    if (!widget.isPurchase) {
      final belowCostLines = validLines
          .where(
            (l) => l.isBelowCost(
              isTaxInclusive: _isTaxInclusive,
              isGstBill: _isGstBill,
            ),
          )
          .toList();
      if (belowCostLines.isNotEmpty) {
        if (!mounted) return;
        final confirmed = await showLowMarginWarningDialog(
          context,
          belowCostLines
              .map(
                (l) => LowMarginItemInfo(
                  productName: l.product!.productName,
                  sellingRate: l.effectiveExTaxRate(
                    isTaxInclusive: _isTaxInclusive,
                    isGstBill: _isGstBill,
                  ),
                  costPrice: l.product!.purchasePrice,
                ),
              )
              .toList(),
        );
        if (confirmed != true || !mounted) return;
      }
    }

    bool allowNegativeStock = false;
    if (!widget.isPurchase) {
      final shortItems = validLines.where((l) {
        final p = l.product!;
        return p.isStockItem && p.currentStock < (l.qty + l.freeQty);
      }).toList();

      if (shortItems.isNotEmpty) {
        final confirmed = await _showNegativeStockWarningDialog(shortItems);
        if (confirmed != true || !mounted) return;
        allowNegativeStock = true;
      }
    }

    setState(() => _saving = true);

    final fyRaw = ref.read(authNotifierProvider).activeContext?.financialYear;
    final fyId = (fyRaw?['id'] as num?)?.toInt() ?? 1;
    final settlementMode = _isCashSale
        ? 'Cash'
        : (widget.isPurchase ? 'Credit' : 'Debit');

    final isGstCompany = ref.read(isGstCompanyProvider);
    final remarksParts = <String>[
      settlementMode,
      if (isGstCompany && !_isGstBill) 'Non-GST',
      if (widget.isPurchase && _supplierInvCtrl.text.trim().isNotEmpty)
        'Supplier Inv: ${_supplierInvCtrl.text.trim()}',
      if (_remarksCtrl.text.trim().isNotEmpty) _remarksCtrl.text.trim(),
    ];

    // Distribute header discount proportionally across lines if present
    final activeCharges = _charges
        .where((c) => c.amount != 0)
        .map(
          (c) => InvoiceChargeDto(
            chargeName: c.chargeNameCtrl.text.trim().isEmpty
                ? c.chargeType
                : c.chargeNameCtrl.text.trim(),
            chargeType: c.chargeType,
            amount: c.amount,
            gstPercent: _isGstBill ? c.gstPercent : 0,
            taxAmount: _isGstBill ? c.gstAmount : 0,
          ),
        )
        .toList();

    final dto = InvoiceCreateDto(
      financialYearId: fyId,
      warehouseId: _selectedWarehouseId,
      settlementMode: settlementMode,
      invoiceType: _effectiveIsReturn
          ? (widget.isPurchase ? 'PurchaseReturn' : 'SalesReturn')
          : (widget.isPurchase ? 'Purchase' : 'Sales'),
      invoiceNo: _invoiceNoCtrl.text.trim().isEmpty
          ? null
          : _invoiceNoCtrl.text.trim(),
      documentNo: widget.isPurchase && _supplierInvCtrl.text.trim().isNotEmpty
          ? _supplierInvCtrl.text.trim()
          : null,
      invoiceDate: _invoiceDate,
      dueDate: _dueDate,
      partyId: _selectedPartyId!,
      remarks: remarksParts.join(' | '),
      allowNegativeStock: allowNegativeStock,
      isTaxInclusive: _isTaxInclusive,
      isReverseCharge: widget.isPurchase && _isReverseCharge,
      isExportLut: !widget.isPurchase && _isExportLut,
      lutNumber:
          (!widget.isPurchase &&
              _isExportLut &&
              _lutNoCtrl.text.trim().isNotEmpty)
          ? _lutNoCtrl.text.trim()
          : null,
      additionalCharges: activeCharges,
      items: validLines.map((l) {
        final lineDisc = _lineDiscFor(l);
        final effLut = !widget.isPurchase && _isExportLut;
        final effGst = (_isGstBill && !effLut) ? l.gstPercent : 0.0;
        final effCess = (_isGstBill && !effLut) ? l.cessPercent : 0.0;
        final bd = l.breakdown(
          isTaxInclusive: _isTaxInclusive,
          isGstBill: _isGstBill,
          isExportLut: effLut,
          isReverseCharge: widget.isPurchase && _isReverseCharge,
          discount: lineDisc,
        );
        return InvoiceItemCreateDto(
          productId: l.product!.id,
          quantity: l.qty,
          freeQuantity: l.freeQty,
          rate: l.rate,
          discount: lineDisc,
          gstPercent: effGst,
          cessPercent: effCess,
          amount: bd.lineTotal,
          batchNo: l.batchCtrl.text.trim().isEmpty
              ? null
              : l.batchCtrl.text.trim(),
          mfgDate: l.mfgDate,
          expiryDate: l.expiryDate,
        );
      }).toList(),
    );

    try {
      final repo = ref.read(invoiceRepositoryProvider);
      final int savedId;
      if (_editingInvoice != null) {
        await repo.updateInvoice(_editingInvoice!.id, dto);
        savedId = _editingInvoice!.id;
      } else {
        savedId = await repo.createInvoice(dto);
      }
      final parties =
          ref.read(partiesListProvider).asData?.value ?? <PartyDto>[];
      final party = parties.where((p) => p.id == _selectedPartyId).firstOrNull;
      InvoiceDto? fetched;
      if (savedId > 0) {
        try {
          fetched = await repo.getInvoiceById(savedId);
        } catch (e) {
          debugPrint(
            '[CheckBook] Post-save invoice fetch failed for $savedId: $e',
          );
          if (mounted) {
            ScaffoldMessenger.of(context).showSnackBar(
              const SnackBar(
                content: Text(
                  'Saved invoice, but could not refresh full details from server.',
                ),
              ),
            );
          }
        }
      }
      final saved =
          fetched ??
          InvoiceDto(
            id: savedId,
            financialYearId: fyId,
            warehouseId: _selectedWarehouseId,
            partyId: _selectedPartyId!,
            partyName: party?.partyName ?? '',
            invoiceType: dto.invoiceType,
            invoiceNo:
                _editingInvoice?.invoiceNo ??
                (dto.invoiceNo != null && dto.invoiceNo!.isNotEmpty
                    ? dto.invoiceNo!
                    : 'INV-$savedId'),
            invoiceDate: _invoiceDate,
            dueDate: _dueDate,
            grossAmount: _subtotal,
            discountAmount: _discountAmount,
            taxAmount: _totalGst,
            netAmount: _grandTotal,
            isTaxInclusive: _isTaxInclusive,
            isReverseCharge: widget.isPurchase && _isReverseCharge,
            isExportLut: !widget.isPurchase && _isExportLut,
            lutNumber:
                (!widget.isPurchase &&
                    _isExportLut &&
                    _lutNoCtrl.text.trim().isNotEmpty)
                ? _lutNoCtrl.text.trim()
                : null,
            cessAmount: _totalCess,
            additionalChargesTotal: _additionalChargesTotal,
            additionalCharges: activeCharges,
            remarks: dto.remarks,
            isCancelled: false,
            items: validLines
                .map(
                  (l) => InvoiceItemDto(
                    id: 0,
                    productId: l.product!.id,
                    productName: l.product!.productName,
                    quantity: l.qty,
                    freeQuantity: l.freeQty,
                    rate: l.rate,
                    discount: 0,
                    gstPercent: _isGstBill ? l.gstPercent : 0,
                    amount: l
                        .breakdown(
                          isTaxInclusive: _isTaxInclusive,
                          isGstBill: _isGstBill,
                        )
                        .lineTotal,
                    batchNo: l.batchCtrl.text.trim().isEmpty
                        ? null
                        : l.batchCtrl.text.trim(),
                    expiryDate: l.expiryDate,
                  ),
                )
                .toList(),
          );
      _editingInvoice = saved;
      await _clearSavedDraft();
      _clearDirty();
      invalidateAllInvoiceProviders(ref);
      ref.invalidate(productsListProvider);
      invalidateAllReportProviders(ref);
      if (_selectedPartyId != null) {
        ref.invalidate(partyBalanceProvider(_selectedPartyId!));
      }
      if (printAfterSave && mounted) {
        try {
          final comp = ref.read(companyMasterControllerProvider).company;
          final companyName =
              comp?.companyName ??
              ref
                  .read(authNotifierProvider)
                  .activeContext
                  ?.company
                  .companyName ??
              'CheckBook ERP';
          final unitsPerBoxMap = {
            for (final l in validLines)
              if (l.product != null) l.product!.id: l.product!.unitsPerBox,
          };
          final hsnMap = {
            for (final l in validLines)
              if (l.product != null) l.product!.id: l.product!.hsnCode,
          };
          final mrpMap = {
            for (final l in validLines)
              if (l.product != null) l.product!.id: l.product!.mrp,
          };
          final tpl = await readCompanyPrintTemplateSafe(ref);
          double? prevBal;
          if (!widget.isPurchase && _selectedPartyId != null) {
            final bal = ref
                .read(partyBalanceProvider(_selectedPartyId!))
                .asData
                ?.value;
            if (bal != null) {
              prevBal = bal.balanceType.toUpperCase() == 'CR'
                  ? -bal.closingBalance
                  : bal.closingBalance;
            }
          }
          if (mounted) {
            await showInvoicePrintPreviewDialog(
              context: context,
              invoice: saved,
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
              previousBalance: prevBal,
              template: tpl,
            );
          }
        } catch (printErr) {
          if (mounted) {
            ScaffoldMessenger.of(context).showSnackBar(
              SnackBar(
                backgroundColor: AppTheme.statusWarning,
                content: Text(
                  'Invoice ${saved.invoiceNo} saved, but print failed: $printErr',
                ),
              ),
            );
          }
        }
      }
      if (!mounted) return;
      _closeSelf(true);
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

  _DraftLineItem _activeLine() {
    for (final l in _lines) {
      if (l.productFocusNode.hasFocus ||
          l.qtyFocusNode.hasFocus ||
          l.freeQtyFocusNode.hasFocus ||
          l.rateFocusNode.hasFocus ||
          l.gstFocusNode.hasFocus) {
        return l;
      }
    }
    return _lines.last;
  }

  bool _isAnyRowFocused() {
    for (final l in _lines) {
      if (l.productFocusNode.hasFocus ||
          l.qtyFocusNode.hasFocus ||
          l.freeQtyFocusNode.hasFocus ||
          l.rateFocusNode.hasFocus ||
          l.gstFocusNode.hasFocus) {
        return true;
      }
    }
    return false;
  }

  void _cycleInvoiceMode(PartyDto? selectedParty) {
    final showToggle = ref
        .read(billingPreferencesProvider)
        .showInvoiceGstToggle;
    setState(() {
      if (!showToggle) {
        _isCashSale = !_isCashSale;
      } else {
        if (!_isCashSale && _isGstBill) {
          _isCashSale = true;
        } else if (_isCashSale && _isGstBill) {
          _isCashSale = false;
          _isGstBill = false;
        } else if (!_isCashSale && !_isGstBill) {
          _isCashSale = true;
        } else {
          _isCashSale = false;
          _isGstBill = true;
        }
      }
      _updateDueDateFromParty(selectedParty);
      if (showToggle) {
        for (final l in _lines) {
          if (!_isGstBill) {
            l.gstCtrl.text = '0';
          } else if (l.product != null) {
            l.gstCtrl.text = l.product!.gstPercent.toStringAsFixed(0);
          } else {
            l.gstCtrl.text = '18';
          }
        }
      }
    });
  }

  bool _onFormHardwareKeyEvent(KeyEvent event) {
    if (!mounted || !widget.isActiveTab || event is! KeyDownEvent) return false;
    final route = ModalRoute.of(context);
    if (route != null && !route.isCurrent) return false;
    return _handleFormKeyEvent(event, _lastSelectedParty) ==
        KeyEventResult.handled;
  }

  KeyEventResult _handleFormKeyEvent(KeyEvent event, PartyDto? selectedParty) {
    if (event is! KeyDownEvent) return KeyEventResult.ignored;
    final key = event.logicalKey;
    final ctrl = isPrimaryModifierPressed();
    final alt = isAltPressed();
    final shift = isShiftPressed();

    // Ctrl+Enter / Ctrl+S -> Save
    if (ctrl &&
        !alt &&
        (key == LogicalKeyboardKey.enter ||
            key == LogicalKeyboardKey.numpadEnter ||
            key == LogicalKeyboardKey.keyS)) {
      _submit();
      return KeyEventResult.handled;
    }

    // Alt+Shift+P -> Save & Print
    if (alt && shift && !ctrl && key == LogicalKeyboardKey.keyP) {
      _submit(printAfterSave: true);
      return KeyEventResult.handled;
    }

    // Insert or F3 -> Quick Add Product
    if ((key == LogicalKeyboardKey.insert || key == LogicalKeyboardKey.f3) &&
        !ctrl &&
        !alt) {
      _openQuickAddProduct(_activeLine());
      return KeyEventResult.handled;
    }

    // Alt+Backspace or Ctrl+Y -> Remove active item row
    if (((alt && key == LogicalKeyboardKey.backspace) ||
            (ctrl && !shift && key == LogicalKeyboardKey.keyY)) &&
        _lines.length > 1) {
      final active = _activeLine();
      final idx = _lines.indexOf(active);
      setState(() {
        _lines.removeAt(idx);
        active.dispose();
      });
      return KeyEventResult.handled;
    }

    // Alt+T -> Toggle Credit / Cash / Non-GST
    if (alt && !ctrl && !shift && key == LogicalKeyboardKey.keyT) {
      _cycleInvoiceMode(selectedParty);
      return KeyEventResult.handled;
    }

    // Shift+Enter -> Previous field
    if (shift &&
        !ctrl &&
        !alt &&
        (key == LogicalKeyboardKey.enter ||
            key == LogicalKeyboardKey.numpadEnter)) {
      FocusScope.of(context).previousFocus();
      return KeyEventResult.handled;
    }

    // PageDown / PageUp -> Navigate Previous / Next bill when editing
    if (_editingInvoice != null &&
        widget.allInvoices != null &&
        widget.allInvoices!.length > 1 &&
        !ctrl &&
        !alt) {
      if (key == LogicalKeyboardKey.pageDown &&
          _currentIndex < widget.allInvoices!.length - 1) {
        setState(() {
          _currentIndex++;
          _suppressDirty = true;
          _loadInvoiceIntoForm(widget.allInvoices![_currentIndex]);
          _suppressDirty = false;
        });
        _clearDirty();
        return KeyEventResult.handled;
      }
      if (key == LogicalKeyboardKey.pageUp && _currentIndex > 0) {
        setState(() {
          _currentIndex--;
          _suppressDirty = true;
          _loadInvoiceIntoForm(widget.allInvoices![_currentIndex]);
          _suppressDirty = false;
        });
        _clearDirty();
        return KeyEventResult.handled;
      }
    }

    // Esc inside Qty -> jump focus back to that row's Product Select without
    // clearing the product or closing the form.
    // Esc inside Product with product selected -> clear ONLY that line's
    // product and keep focus to pick another (#7). Otherwise 2-step Esc -> close (#2).
    if (key == LogicalKeyboardKey.escape && !ctrl && !alt) {
      final focusedQtyLine = _lines
          .where((l) => l.qtyFocusNode.hasFocus)
          .firstOrNull;
      if (focusedQtyLine != null) {
        focusedQtyLine.productFocusNode.requestFocus();
        WidgetsBinding.instance.addPostFrameCallback((_) {
          if (!mounted) return;
          final len = focusedQtyLine.productSearchCtrl.text.length;
          if (len > 0) {
            focusedQtyLine.productSearchCtrl.selection = TextSelection(
              baseOffset: 0,
              extentOffset: len,
            );
          }
        });
        return KeyEventResult.handled;
      }
      final focusedProductLine = _lines
          .where((l) => l.productFocusNode.hasFocus && l.product != null)
          .firstOrNull;
      if (focusedProductLine != null) {
        setState(() {
          focusedProductLine.product = null;
          focusedProductLine.productSearchCtrl.clear();
          focusedProductLine.lastRate = null;
          focusedProductLine.customRate = null;
          focusedProductLine.schemeBuyQty = 0;
          focusedProductLine.schemeFreeQty = 0;
          focusedProductLine.rateCtrl.text = '0.00';
        });
        _markDirty();
        WidgetsBinding.instance.addPostFrameCallback((_) {
          if (mounted) {
            focusedProductLine.productFocusNode.requestFocus();
          }
        });
        return KeyEventResult.handled;
      }
      if (_isAnyRowFocused()) {
        FocusManager.instance.primaryFocus?.unfocus();
        return KeyEventResult.handled;
      }
      if (!_saving) {
        _requestClose();
      }
      return KeyEventResult.handled;
    }

    return KeyEventResult.ignored;
  }

  void _updateState(VoidCallback fn) => setState(fn);

  @override
  Widget build(BuildContext context) {
    final isGstCompany = ref.watch(isGstCompanyProvider);
    if (!isGstCompany &&
        (_isGstBill || _isTaxInclusive || _isExportLut || _isReverseCharge)) {
      WidgetsBinding.instance.addPostFrameCallback((_) {
        if (!mounted || ref.read(isGstCompanyProvider)) return;
        setState(() {
          _isGstBill = false;
          _isTaxInclusive = false;
          _isExportLut = false;
          _isReverseCharge = false;
          for (final line in _lines) {
            line.gstCtrl.text = '0';
            line.cessCtrl.text = '0';
          }
          for (final charge in _charges) {
            charge.gstCtrl.text = '0';
          }
        });
      });
    }
    ref.listen<BillingPreferences>(billingPreferencesProvider, (prev, next) {
      if (!mounted) return;
      if (_editingInvoice == null &&
          !_isDirty &&
          _lines.length == 1 &&
          _lines.first.product == null &&
          _isGstBill != next.defaultIsGstBill) {
        setState(() {
          _isGstBill = next.defaultIsGstBill;
          for (final l in _lines) {
            l.gstCtrl.text = _isGstBill ? '18' : '0';
          }
        });
      }
    });
    final partiesAsync = ref.watch(partiesListProvider);
    final productsAsync = ref.watch(productsListProvider);
    final warehousesAsync = ref.watch(warehousesListProvider);
    final showWarehouseSelector = ref.watch(
      shouldShowWarehouseSelectorProvider,
    );
    final singleWarehouse = ref.watch(defaultSingleWarehouseProvider);
    final zeroWarehouses = ref.watch(hasZeroActiveWarehousesProvider);

    final baseParties = (partiesAsync.asData?.value ?? <PartyDto>[]).where((p) {
      final t = p.partyType.toLowerCase();
      final g = p.accountGroup.toLowerCase();
      return widget.isPurchase
          ? (t == 'supplier' || t == 'both' || g.contains('creditor'))
          : (t == 'customer' || t == 'both' || g.contains('debtor'));
    }).toList();
    final parties = [
      ...baseParties,
      for (final p in _quickAddedParties)
        if (!baseParties.any((b) => b.id == p.id)) p,
    ];
    final products = productsAsync.asData?.value ?? <ProductDto>[];
    final warehouses = warehousesAsync.asData?.value ?? <WarehouseDto>[];

    if (singleWarehouse != null && _selectedWarehouseId != singleWarehouse.id) {
      WidgetsBinding.instance.addPostFrameCallback((_) {
        if (mounted) {
          setState(() => _selectedWarehouseId = singleWarehouse.id);
        }
      });
    } else if (_selectedWarehouseId == null && warehouses.isNotEmpty) {
      final firstActive =
          warehouses.where((w) => w.isActive).firstOrNull ?? warehouses.first;
      WidgetsBinding.instance.addPostFrameCallback((_) {
        if (mounted && _selectedWarehouseId == null) {
          setState(() => _selectedWarehouseId = firstActive.id);
        }
      });
    }

    final selectedParty = parties
        .where((p) => p.id == _selectedPartyId)
        .firstOrNull;
    _lastSelectedParty = selectedParty;
    final partyBalanceAsync = _selectedPartyId == null
        ? null
        : ref.watch(partyBalanceProvider(_selectedPartyId!));

    final s = ref.watch(appStringsProvider);
    final headerTitle = _editingInvoice != null
        ? (_effectiveIsReturn
              ? (widget.isPurchase
                    ? 'Edit Purchase Return (${_editingInvoice!.invoiceNo})'
                    : 'Edit Sales Return (${_editingInvoice!.invoiceNo})')
              : (widget.isPurchase
                    ? 'Edit Purchase Bill (${_editingInvoice!.invoiceNo})'
                    : '${s.editInvoice} (${_editingInvoice!.invoiceNo})'))
        : (_effectiveIsReturn
              ? (widget.isPurchase ? s.purchaseReturn : s.salesReturn)
              : (widget.isPurchase ? s.newPurchaseBill : s.newSalesInvoice));

    final scaffold = Scaffold(
      backgroundColor: Theme.of(context).scaffoldBackgroundColor,
      body: FocusTraversalGroup(
        policy: WidgetOrderTraversalPolicy(),
        child: Form(
          key: _formKey,
          onChanged: _markDirty,
          child: LayoutBuilder(
            builder: (context, constraints) {
              final useScrollablePage =
                  constraints.maxHeight < 680 || constraints.maxWidth < 840;
              final header = _buildHeaderBar(
                context,
                headerTitle: headerTitle,
                selectedParty: selectedParty,
              );
              final partyStrip = _buildPartyInfoStrip(
                context,
                parties: parties,
                warehouses: warehouses,
                showWarehouseSelector: showWarehouseSelector,
                zeroWarehouses: zeroWarehouses,
                selectedParty: selectedParty,
                partyBalanceAsync: partyBalanceAsync,
              );
              final grid = _buildLineItemsGrid(
                context,
                products: products,
                expand: !useScrollablePage,
              );
              final footer = _buildFooterTotalsBar(
                context,
                zeroWarehouses: zeroWarehouses,
              );
              if (useScrollablePage) {
                return Column(
                  children: [
                    header,
                    if (_pendingDraft != null)
                      DraftRecoveryBanner(
                        savedAt: _pendingDraft!.savedAt,
                        onRestore: _restorePendingDraft,
                        onDiscard: _clearSavedDraft,
                      ),
                    Expanded(
                      child: SingleChildScrollView(
                        child: Column(children: [partyStrip, grid, footer]),
                      ),
                    ),
                  ],
                );
              }
              return Column(
                children: [
                  header,
                  if (_pendingDraft != null)
                    DraftRecoveryBanner(
                      savedAt: _pendingDraft!.savedAt,
                      onRestore: _restorePendingDraft,
                      onDiscard: _clearSavedDraft,
                    ),
                  partyStrip,
                  grid,
                  footer,
                ],
              );
            },
          ),
        ),
      ),
    );

    if (!widget.wrapInDialog) {
      return scaffold;
    }
    return PopScope(
      canPop: !_isDirty && !_saving,
      onPopInvokedWithResult: (didPop, _) {
        if (!didPop) {
          _requestClose();
        }
      },
      child: Dialog.fullscreen(child: scaffold),
    );
  }
}

/// Shown when a party has a credit limit (> 0) but fetching their live closing
/// balance fails due to a network/server error, preventing a silent bypass.
Future<bool?> showCreditBalanceVerificationWarningDialog(
  BuildContext context, {
  required String partyName,
  required double creditLimit,
  required double billAmount,
}) {
  return showDialog<bool>(
    context: context,
    builder: (ctx) => AlertDialog(
      title: const Row(
        children: [
          Icon(
            Icons.warning_amber_rounded,
            color: AppTheme.statusWarning,
            size: 24,
          ),
          SizedBox(width: 8),
          Expanded(child: Text('Credit Balance Unverified')),
        ],
      ),
      content: ConstrainedBox(
        constraints: const BoxConstraints(maxWidth: 440),
        child: SizedBox(
          width: double.maxFinite,
          child: Column(
            mainAxisSize: MainAxisSize.min,
            crossAxisAlignment: CrossAxisAlignment.start,
            children: [
              Text(
                'Could not verify $partyName\'s live closing balance due to a network or server error.',
              ),
              const SizedBox(height: 10),
              Text(
                'Credit Limit: ${formatInr(creditLimit)}   |   This Bill: ${formatInr(billAmount)}',
                style: TextStyle(
                  fontWeight: FontWeight.w600,
                  color:
                      Theme.of(context).textTheme.bodyMedium?.color ??
                      AppTheme.textSecondary,
                ),
              ),
              const SizedBox(height: 10),
              const Text(
                'Proceeding may exceed the customer\'s approved credit limit. Do you want to proceed with this credit sale anyway?',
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
          ),
          onPressed: () => Navigator.of(ctx).pop(true),
          child: const Text('Proceed Anyway'),
        ),
      ],
    ),
  );
}
