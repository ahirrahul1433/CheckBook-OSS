part of '../sales_screen.dart';

extension _InvoiceFormSections on _InvoiceFormWorkspaceState {
  Widget _buildHeaderBar(
    BuildContext context, {
    required String headerTitle,
    required PartyDto? selectedParty,
  }) {
    final billingPrefs = ref.watch(billingPreferencesProvider);
    final isGstCompany = ref.watch(isGstCompanyProvider);
    final showGstToggle =
        billingPrefs.showInvoiceGstToggle ||
        (_editingInvoice != null &&
            _isGstBill != billingPrefs.defaultIsGstBill);
    return Container(
      width: double.infinity,
      padding: const EdgeInsets.symmetric(horizontal: 16, vertical: 6),
      decoration: BoxDecoration(
        color: Theme.of(context).colorScheme.surface,
        border: Border(
          bottom: BorderSide(
            color: Theme.of(context).brightness == Brightness.dark
                ? AppTheme.darkBorder
                : AppTheme.borderColor,
          ),
        ),
      ),
      child: Wrap(
        spacing: 8,
        runSpacing: 6,
        alignment: WrapAlignment.spaceBetween,
        crossAxisAlignment: WrapCrossAlignment.center,
        children: [
          Wrap(
            spacing: 8,
            runSpacing: 6,
            crossAxisAlignment: WrapCrossAlignment.center,
            children: [
              Text(headerTitle, style: Theme.of(context).textTheme.titleMedium),
              if (_draftSavedAt != null) const DraftSavedPill(),
              ShortcutTooltip.fromId(
                shortcutId: 'invoice.toggle_mode',
                fallbackLabel: widget.isPurchase
                    ? 'Toggle Cash / Credit'
                    : 'Toggle Cash / Debit',
                child: SegmentedButton<bool>(
                  style: const ButtonStyle(
                    visualDensity: VisualDensity.compact,
                    tapTargetSize: MaterialTapTargetSize.shrinkWrap,
                  ),
                  segments: [
                    ButtonSegment(
                      value: false,
                      label: Text(widget.isPurchase ? 'Credit' : 'Debit'),
                    ),
                    const ButtonSegment(value: true, label: Text('Cash')),
                  ],
                  selected: {_isCashSale},
                  onSelectionChanged: (v) {
                    _updateState(() {
                      _isCashSale = v.first;
                      _updateDueDateFromParty(selectedParty);
                    });
                    _markDirty();
                  },
                ),
              ),
              if (isGstCompany && showGstToggle)
                ShortcutTooltip.fromId(
                  shortcutId: 'invoice.toggle_mode',
                  fallbackLabel: 'Toggle GST / Non-GST',
                  child: SegmentedButton<bool>(
                    style: const ButtonStyle(
                      visualDensity: VisualDensity.compact,
                      tapTargetSize: MaterialTapTargetSize.shrinkWrap,
                    ),
                    segments: const [
                      ButtonSegment(value: true, label: Text('GST')),
                      ButtonSegment(value: false, label: Text('Non-GST')),
                    ],
                    selected: {_isGstBill},
                    onSelectionChanged: (v) => _toggleGstBill(v.first),
                  ),
                )
              else if (isGstCompany)
                Tooltip(
                  message: 'Change default in Settings → Billing Preferences',
                  child: Container(
                    key: const ValueKey('invoice_gst_mode_badge'),
                    padding: const EdgeInsets.symmetric(
                      horizontal: 10,
                      vertical: 5,
                    ),
                    decoration: BoxDecoration(
                      color:
                          (_isGstBill
                                  ? AppTheme.primaryBlue
                                  : Colors.grey.shade700)
                              .withValues(alpha: 0.12),
                      borderRadius: BorderRadius.circular(14),
                      border: Border.all(
                        color:
                            (_isGstBill
                                    ? AppTheme.primaryBlue
                                    : Colors.grey.shade600)
                                .withValues(alpha: 0.35),
                      ),
                    ),
                    child: Text(
                      _isGstBill ? 'GST' : 'Non-GST',
                      style: TextStyle(
                        fontSize: 12,
                        fontWeight: FontWeight.w600,
                        color: _isGstBill
                            ? AppTheme.primaryBlue
                            : Colors.grey.shade800,
                      ),
                    ),
                  ),
                ),
              if (isGstCompany)
                SegmentedButton<bool>(
                  style: const ButtonStyle(
                    visualDensity: VisualDensity.compact,
                    tapTargetSize: MaterialTapTargetSize.shrinkWrap,
                  ),
                  segments: const [
                    ButtonSegment(value: false, label: Text('Tax-Excl')),
                    ButtonSegment(value: true, label: Text('Tax-Incl (MRP)')),
                  ],
                  selected: {_isTaxInclusive},
                  onSelectionChanged: (v) {
                    _updateState(() => _isTaxInclusive = v.first);
                    _markDirty();
                  },
                ),
              if (isGstCompany && widget.isPurchase)
                FilterChip(
                  visualDensity: VisualDensity.compact,
                  materialTapTargetSize: MaterialTapTargetSize.shrinkWrap,
                  label: const Text('RCM'),
                  tooltip: 'GST Reverse Charge Mechanism (Supplier paid Taxable only)',
                  selected: _isReverseCharge,
                  onSelected: (v) {
                    _updateState(() => _isReverseCharge = v);
                    _markDirty();
                  },
                )
              else if (isGstCompany)
                FilterChip(
                  visualDensity: VisualDensity.compact,
                  materialTapTargetSize: MaterialTapTargetSize.shrinkWrap,
                  label: const Text('Export LUT'),
                  tooltip: 'Zero-rated Export under LUT (0% GST & Cess)',
                  selected: _isExportLut,
                  onSelected: (v) {
                    _updateState(() => _isExportLut = v);
                    _markDirty();
                  },
                ),
              FilterChip(
                visualDensity: VisualDensity.compact,
                materialTapTargetSize: MaterialTapTargetSize.shrinkWrap,
                label: const Text('Batch/Exp'),
                selected: billingPrefs.showBatchExpiryInInvoice,
                onSelected: (value) => ref
                    .read(billingPreferencesProvider.notifier)
                    .setShowBatchExpiryInInvoice(value),
              ),
            ],
          ),
          Row(
            mainAxisSize: MainAxisSize.min,
            children: [
              ShortcutTooltip.fromId(
                shortcutId: 'invoice.save_print',
                fallbackLabel: 'Save & Print',
                child: OutlinedButton.icon(
                  onPressed: _saving
                      ? null
                      : () => _submit(printAfterSave: true),
                  icon: const Icon(Icons.print_outlined, size: 18),
                  label: const Text('Save & Print'),
                ),
              ),
              const SizedBox(width: 8),
              ShortcutTooltip.fromId(
                shortcutId: 'invoice.save',
                fallbackLabel: 'Save Invoice',
                child: ElevatedButton.icon(
                  style: ElevatedButton.styleFrom(
                    minimumSize: const Size(125, 40),
                  ),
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
                      : const Icon(Icons.save_outlined, size: 18),
                  label: const Text('Save'),
                ),
              ),
              const SizedBox(width: 8),
              ExcludeFocus(
                child: ShortcutTooltip.fromId(
                  shortcutId: 'invoice.close',
                  fallbackLabel: 'Close',
                  child: IconButton(
                    icon: const Icon(Icons.close),
                    onPressed: _saving ? null : _requestClose,
                  ),
                ),
              ),
            ],
          ),
        ],
      ),
    );
  }

  Widget _buildPartyInfoStrip(
    BuildContext context, {
    required List<PartyDto> parties,
    required List<WarehouseDto> warehouses,
    required bool showWarehouseSelector,
    required bool zeroWarehouses,
    required PartyDto? selectedParty,
    required AsyncValue<PartyBalanceDto>? partyBalanceAsync,
  }) {
    return Container(
      color: Theme.of(context).colorScheme.surface,
      padding: const EdgeInsets.symmetric(horizontal: 20, vertical: 8),
      child: Column(
        crossAxisAlignment: CrossAxisAlignment.start,
        children: [
          if (zeroWarehouses) ...[
            const WarehouseMissingWarningBanner(),
            const SizedBox(height: 8),
          ],
          LayoutBuilder(
            builder: (context, constraints) {
              final partyField = SearchableDropdownField<PartyDto>(
                autofocus: true,
                focusNode: _partyFocusNode,
                items: parties,
                value: parties
                    .where((p) => p.id == _selectedPartyId)
                    .firstOrNull,
                label: widget.isPurchase ? 'Supplier *' : 'Customer *',
                hintText: widget.isPurchase
                    ? 'Search supplier by name, city, phone...'
                    : 'Search customer by name, city, phone...',
                labelBuilder: (p) => p.city != null && p.city!.isNotEmpty
                    ? '${p.partyName} (${p.city})'
                    : p.partyName,
                subtitleBuilder: (p) {
                  final bits = <String>[
                    if (p.area.isNotEmpty) p.area,
                    if (p.mobileNo.isNotEmpty) p.mobileNo,
                    if (p.gstin.isNotEmpty) p.gstin,
                  ];
                  return bits.join(' · ');
                },
                onAddNew: _quickAddParty,
                addNewLabel: widget.isPurchase
                    ? '+ Quick Add Supplier (Alt+C)'
                    : '+ Quick Add Customer (Alt+C)',
                quickAddTooltip: widget.isPurchase
                    ? 'Quick Add Supplier (Alt+C)'
                    : 'Quick Add Customer (Alt+C)',
                onChanged: (party) {
                  final v = party?.id;
                  _updateState(() {
                    _selectedPartyId = v;
                    _updateDueDateFromParty(party);
                  });
                  _markDirty();
                  for (final l in _lines) {
                    if (l.product != null) {
                      _fetchLastRate(l, applyCustomRate: !widget.isPurchase);
                    }
                  }
                },
              );

              final warehouseField = showWarehouseSelector
                  ? DropdownButtonFormField<int>(
                      isExpanded: true,
                      initialValue: _selectedWarehouseId,
                      decoration: const InputDecoration(labelText: 'Warehouse'),
                      items: warehouses
                          .where(
                            (w) => w.isActive || w.id == _selectedWarehouseId,
                          )
                          .map(
                            (w) => DropdownMenuItem(
                              value: w.id,
                              child: Text(
                                w.warehouseName,
                                overflow: TextOverflow.ellipsis,
                              ),
                            ),
                          )
                          .toList(),
                      onChanged: (v) =>
                          _updateState(() => _selectedWarehouseId = v),
                    )
                  : null;

              final invoiceDateField = SmartDateField(
                label: 'Invoice Date',
                value: _invoiceDate,
                firstDate: DateTime(2020),
                lastDate: DateTime(2035),
                onChanged: (d) {
                  if (d == null) return;
                  _updateState(() {
                    _invoiceDate = d;
                    _updateDueDateFromParty(selectedParty);
                  });
                  _markDirty();
                },
              );

              final dueDateField = SmartDateField(
                label: 'Due Date',
                hintText: 'Same day',
                allowEmpty: true,
                value: _dueDate,
                firstDate: DateTime(2020),
                lastDate: DateTime(2035),
                onChanged: (d) {
                  _updateState(() => _dueDate = d);
                  _markDirty();
                },
              );

              final invoiceNoField = TextFormField(
                controller: _invoiceNoCtrl,
                enabled: _editingInvoice == null,
                decoration: InputDecoration(
                  labelText: 'Bill / Invoice No',
                  hintText: _editingInvoice == null ? 'Auto if blank' : null,
                ),
              );

              if (constraints.maxWidth >= 840) {
                return Row(
                  children: [
                    Expanded(flex: 2, child: partyField),
                    const SizedBox(width: 12),
                    if (warehouseField != null) ...[
                      Expanded(child: warehouseField),
                      const SizedBox(width: 12),
                    ],
                    Expanded(child: invoiceDateField),
                    const SizedBox(width: 12),
                    Expanded(child: dueDateField),
                    const SizedBox(width: 12),
                    SizedBox(width: 165, child: invoiceNoField),
                  ],
                );
              }

              if (constraints.maxWidth >= 560) {
                return Column(
                  crossAxisAlignment: CrossAxisAlignment.stretch,
                  children: [
                    Row(
                      children: [
                        Expanded(flex: 2, child: partyField),
                        if (warehouseField != null) ...[
                          const SizedBox(width: 12),
                          Expanded(child: warehouseField),
                        ],
                      ],
                    ),
                    const SizedBox(height: 10),
                    Row(
                      children: [
                        Expanded(child: invoiceDateField),
                        const SizedBox(width: 12),
                        Expanded(child: dueDateField),
                        const SizedBox(width: 12),
                        Expanded(child: invoiceNoField),
                      ],
                    ),
                  ],
                );
              }

              return Column(
                crossAxisAlignment: CrossAxisAlignment.stretch,
                children: [
                  partyField,
                  if (warehouseField != null) ...[
                    const SizedBox(height: 10),
                    warehouseField,
                  ],
                  const SizedBox(height: 10),
                  Row(
                    children: [
                      Expanded(child: invoiceDateField),
                      const SizedBox(width: 12),
                      Expanded(child: dueDateField),
                    ],
                  ),
                  const SizedBox(height: 10),
                  invoiceNoField,
                ],
              );
            },
          ),
          if (partyBalanceAsync != null) ...[
            const SizedBox(height: 8),
            partyBalanceAsync.when(
              data: (bal) {
                final closingDebit = bal.balanceType.toUpperCase() == 'CR'
                    ? -bal.closingBalance
                    : bal.closingBalance;
                final creditLimit = selectedParty?.creditLimit ?? 0;
                final projected = closingDebit + _grandTotal;
                final isExceeded =
                    !widget.isPurchase &&
                    !_isCashSale &&
                    creditLimit > 0 &&
                    projected > creditLimit;
                return Column(
                  crossAxisAlignment: CrossAxisAlignment.stretch,
                  children: [
                    Container(
                      padding: const EdgeInsets.symmetric(
                        horizontal: 12,
                        vertical: 6,
                      ),
                      decoration: BoxDecoration(
                        color: Theme.of(context).scaffoldBackgroundColor,
                        borderRadius: BorderRadius.circular(6),
                        border: Border.all(
                          color: Theme.of(context).brightness == Brightness.dark
                              ? AppTheme.darkBorder
                              : AppTheme.borderColor,
                        ),
                      ),
                      child: Wrap(
                        spacing: 20,
                        children: [
                          Text(
                            'City: ${(bal.city == null || bal.city!.isEmpty) ? '—' : bal.city}',
                            style: const TextStyle(
                              fontSize: 12,
                              fontWeight: FontWeight.w600,
                            ),
                          ),
                          Text(
                            'Closing Balance: ₹${bal.closingBalance.toStringAsFixed(2)} ${bal.balanceType}',
                            style: TextStyle(
                              fontSize: 12,
                              fontWeight: FontWeight.w700,
                              color: bal.balanceType == 'DB'
                                  ? AppTheme.primaryBlue
                                  : AppTheme.statusWarning,
                            ),
                          ),
                          if (creditLimit > 0)
                            Text(
                              'Credit Limit: ₹${creditLimit.toStringAsFixed(2)}',
                              style: TextStyle(
                                fontSize: 12,
                                fontWeight: FontWeight.w600,
                                color: isExceeded
                                    ? AppTheme.statusError
                                    : AppTheme.textSecondary,
                              ),
                            ),
                        ],
                      ),
                    ),
                    if (isExceeded) ...[
                      const SizedBox(height: 6),
                      Container(
                        padding: const EdgeInsets.symmetric(
                          horizontal: 12,
                          vertical: 8,
                        ),
                        decoration: BoxDecoration(
                          color: AppTheme.statusError.withAlpha(20),
                          borderRadius: BorderRadius.circular(6),
                          border: Border.all(
                            color: AppTheme.statusError.withAlpha(120),
                          ),
                        ),
                        child: Row(
                          children: [
                            const Icon(
                              Icons.warning_amber_rounded,
                              color: AppTheme.statusError,
                              size: 18,
                            ),
                            const SizedBox(width: 8),
                            Expanded(
                              child: Text(
                                'Credit Limit Alert: Projected balance ₹${projected.toStringAsFixed(2)} exceeds limit ₹${creditLimit.toStringAsFixed(2)}.',
                                style: const TextStyle(
                                  fontSize: 12.5,
                                  fontWeight: FontWeight.w600,
                                  color: AppTheme.statusError,
                                ),
                              ),
                            ),
                          ],
                        ),
                      ),
                    ],
                  ],
                );
              },
              loading: () => const SizedBox(
                height: 20,
                child: Text(
                  'Loading party balance...',
                  style: TextStyle(fontSize: 12, color: AppTheme.textSecondary),
                ),
              ),
              error: (_, _) => const SizedBox.shrink(),
            ),
          ],
          if (widget.isPurchase) ...[
            const SizedBox(height: 10),
            SizedBox(
              width: 280,
              child: TextFormField(
                controller: _supplierInvCtrl,
                decoration: const InputDecoration(
                  labelText: 'Document No.',
                  hintText: 'Supplier Invoice No.',
                ),
              ),
            ),
          ] else if (_isExportLut) ...[
            const SizedBox(height: 10),
            SizedBox(
              width: 280,
              child: TextFormField(
                controller: _lutNoCtrl,
                decoration: const InputDecoration(
                  labelText: 'LUT No (e.g. AD270426000123A)',
                ),
              ),
            ),
          ],
        ],
      ),
    );
  }

  Widget _buildLineItemsGrid(
    BuildContext context, {
    required List<ProductDto> products,
    bool expand = true,
  }) {
    final isGstCompany = ref.watch(isGstCompanyProvider);
    final showBatchExpiry = ref
        .watch(billingPreferencesProvider)
        .showBatchExpiryInInvoice;
    final gridColumnWidths = <int, TableColumnWidth>{};
    var columnIndex = 0;
    gridColumnWidths[columnIndex++] = const FixedColumnWidth(40);
    gridColumnWidths[columnIndex++] = const FlexColumnWidth(3);
    if (showBatchExpiry) {
      gridColumnWidths[columnIndex++] = const FixedColumnWidth(82);
      gridColumnWidths[columnIndex++] = const FixedColumnWidth(82);
    }
    gridColumnWidths[columnIndex++] = const FixedColumnWidth(106);
    gridColumnWidths[columnIndex++] = const FixedColumnWidth(76);
    gridColumnWidths[columnIndex++] = const FixedColumnWidth(125);
    if (isGstCompany) {
      gridColumnWidths[columnIndex++] = const FixedColumnWidth(70);
      gridColumnWidths[columnIndex++] = const FixedColumnWidth(65);
    }
    gridColumnWidths[columnIndex++] = const FixedColumnWidth(115);
    gridColumnWidths[columnIndex] = const FixedColumnWidth(48);
    final content = SingleChildScrollView(
      padding: const EdgeInsets.all(20),
      child: Column(
        crossAxisAlignment: CrossAxisAlignment.start,
        children: [
          Card(
            child: LayoutBuilder(
              builder: (context, constraints) => SingleChildScrollView(
                scrollDirection: Axis.horizontal,
                child: SizedBox(
                  width: math.max(
                    980.0,
                    constraints.hasBoundedWidth ? constraints.maxWidth : 980.0,
                  ),
                  child: EnterSubmitScope(
                    child: Table(
                      border: TableBorder.all(
                        color: Theme.of(context).brightness == Brightness.dark
                            ? AppTheme.darkBorder
                            : AppTheme.borderColor,
                      ),
                      defaultVerticalAlignment:
                          TableCellVerticalAlignment.middle,
                      columnWidths: gridColumnWidths,
                      children: [
                        TableRow(
                          decoration: BoxDecoration(
                            color:
                                Theme.of(context).brightness == Brightness.dark
                                ? const Color(0xFF1E293B)
                                : AppTheme.bgPage,
                          ),
                          children: [
                            _GridHeader('#'),
                            _GridHeader('Product * (type to search)'),
                            if (showBatchExpiry) ...[
                              const _GridHeader('Batch No'),
                              const _GridHeader('Expiry'),
                            ],
                            _GridHeader('Qty *'),
                            _GridHeader('Free'),
                            _GridHeader('Rate (₹)'),
                            if (isGstCompany) ...[
                              const _GridHeader('GST %'),
                              const _GridHeader('Cess %'),
                            ],
                            _GridHeader('Line Total'),
                            _GridHeader('Del'),
                          ],
                        ),
                        ...List.generate(_lines.length, (i) {
                          final line = _lines[i];
                          final isLastRow = i == _lines.length - 1;
                          return TableRow(
                            children: [
                              Padding(
                                padding: const EdgeInsets.all(8),
                                child: Text(
                                  '${i + 1}',
                                  textAlign: TextAlign.center,
                                ),
                              ),
                              Padding(
                                padding: const EdgeInsets.symmetric(
                                  horizontal: 5,
                                  vertical: 2,
                                ),
                                child: Row(
                                  children: [
                                    Expanded(
                                      child: _SearchableProductField(
                                        controller: line.productSearchCtrl,
                                        focusNode: line.productFocusNode,
                                        products: products,
                                        selectedProduct: line.product,
                                        onSelected: (p) =>
                                            _selectProductForLine(line, p),
                                        onBarcodeMatched: (p) =>
                                            _handleBarcodeScanned(line, p),
                                        onAddNew: () =>
                                            _openQuickAddProduct(line),
                                        onArrowUp: line.product != null && i > 0
                                            ? () => _focusProductRow(i - 1)
                                            : null,
                                        onArrowDown:
                                            line.product != null && !isLastRow
                                            ? () => _focusProductRow(i + 1)
                                            : null,
                                      ),
                                    ),
                                    if (!widget.isPurchase &&
                                        line.product != null &&
                                        line.product!.isStockItem &&
                                        (isLastRow ||
                                            line.product!.currentStock <
                                                line.qty + line.freeQty))
                                      Flexible(
                                        child: _StockWarningBadge(
                                          available: line.product!.currentStock,
                                          requested: line.qty + line.freeQty,
                                        ),
                                      ),
                                  ],
                                ),
                              ),
                              if (showBatchExpiry) ...[
                                Padding(
                                  padding: const EdgeInsets.symmetric(
                                    horizontal: 5,
                                    vertical: 2,
                                  ),
                                  child: TextFormField(
                                    controller: line.batchCtrl,
                                    decoration: const InputDecoration(
                                      isDense: true,
                                      border: InputBorder.none,
                                      hintText: 'Batch',
                                    ),
                                  ),
                                ),
                                Padding(
                                  padding: const EdgeInsets.symmetric(
                                    horizontal: 5,
                                    vertical: 2,
                                  ),
                                  child: SmartDateField(
                                    label: '',
                                    hintText: 'MM/YYYY',
                                    mode: SmartDateMode.expiry,
                                    allowEmpty: true,
                                    showCalendarIcon: false,
                                    showBorder: false,
                                    useFormField: false,
                                    value: line.expiryDate,
                                    firstDate: DateTime(2020),
                                    lastDate: DateTime(2035),
                                    onChanged: (d) {
                                      _updateState(() => line.expiryDate = d);
                                      _markDirty();
                                    },
                                  ),
                                ),
                              ],
                              Padding(
                                padding: const EdgeInsets.symmetric(
                                  horizontal: 5,
                                  vertical: 2,
                                ),
                                child: Row(
                                  children: [
                                    Expanded(
                                      child: Focus(
                                        skipTraversal: true,
                                        onKeyEvent: (_, event) =>
                                            _handleLineArrowOrEnterKeyEvent(
                                              event,
                                              i,
                                              line.qtyFocusNode,
                                              line.qtyCtrl,
                                              () => line.freeQtyFocusNode
                                                  .requestFocus(),
                                            ),
                                        child: TextFormField(
                                          key: ValueKey('invoice-line-qty-$i'),
                                          controller: line.qtyCtrl,
                                          focusNode: line.qtyFocusNode,
                                          textInputAction: TextInputAction.next,
                                          keyboardType:
                                              const TextInputType.numberWithOptions(
                                                decimal: true,
                                              ),
                                          decoration: const InputDecoration(
                                            isDense: true,
                                            border: InputBorder.none,
                                          ),
                                          onChanged: (_) => _updateState(() {
                                            line.applyScheme();
                                          }),
                                          onEditingComplete: () {},
                                          onFieldSubmitted: (_) =>
                                              _runLineFieldSubmitted(
                                                () => line.freeQtyFocusNode
                                                    .requestFocus(),
                                              ),
                                        ),
                                      ),
                                    ),
                                    if (line.product != null &&
                                        line.product!.unitsPerBox > 1)
                                      Tooltip(
                                        message: _formatBoxHelper(line),
                                        child: _UnitModePill(
                                          label: 'BOX',
                                          selected: line.isBoxMode,
                                          onTap: () => _updateState(() {
                                            line.isBoxMode = !line.isBoxMode;
                                            line.applyScheme();
                                          }),
                                        ),
                                      ),
                                  ],
                                ),
                              ),
                              Padding(
                                padding: const EdgeInsets.symmetric(
                                  horizontal: 5,
                                  vertical: 2,
                                ),
                                child: Column(
                                  crossAxisAlignment: CrossAxisAlignment.start,
                                  mainAxisSize: MainAxisSize.min,
                                  children: [
                                    Focus(
                                      skipTraversal: true,
                                      onKeyEvent: (_, event) =>
                                          _handleLineArrowOrEnterKeyEvent(
                                            event,
                                            i,
                                            line.freeQtyFocusNode,
                                            line.freeQtyCtrl,
                                            () => line.rateFocusNode
                                                .requestFocus(),
                                          ),
                                      child: TextFormField(
                                        controller: line.freeQtyCtrl,
                                        focusNode: line.freeQtyFocusNode,
                                        textInputAction: TextInputAction.next,
                                        keyboardType:
                                            const TextInputType.numberWithOptions(
                                              decimal: true,
                                            ),
                                        decoration: const InputDecoration(
                                          isDense: true,
                                          border: InputBorder.none,
                                        ),
                                        onChanged: (_) => _updateState(() {}),
                                        onEditingComplete: () {},
                                        onFieldSubmitted: (_) =>
                                            _runLineFieldSubmitted(
                                              () => line.rateFocusNode
                                                  .requestFocus(),
                                            ),
                                      ),
                                    ),
                                    if (line.hasScheme && isLastRow)
                                      Container(
                                        margin: const EdgeInsets.only(top: 2),
                                        padding: const EdgeInsets.symmetric(
                                          horizontal: 5,
                                          vertical: 2,
                                        ),
                                        decoration: BoxDecoration(
                                          color: AppTheme.statusSuccess
                                              .withAlpha(24),
                                          borderRadius: BorderRadius.circular(
                                            4,
                                          ),
                                        ),
                                        child: Text(
                                          'Scheme ${line.schemeBuyQty.toStringAsFixed(0)}+${line.schemeFreeQty.toStringAsFixed(0)}',
                                          style: const TextStyle(
                                            fontSize: 10,
                                            fontWeight: FontWeight.w600,
                                            color: AppTheme.statusSuccess,
                                          ),
                                        ),
                                      ),
                                  ],
                                ),
                              ),
                              Padding(
                                padding: const EdgeInsets.symmetric(
                                  horizontal: 5,
                                  vertical: 2,
                                ),
                                child: Column(
                                  crossAxisAlignment: CrossAxisAlignment.start,
                                  mainAxisSize: MainAxisSize.min,
                                  children: [
                                    Focus(
                                      skipTraversal: true,
                                      onKeyEvent: (_, event) =>
                                          _handleLineArrowOrEnterKeyEvent(
                                            event,
                                            i,
                                            line.rateFocusNode,
                                            line.rateCtrl,
                                            () {
                                              if (_isGstBill) {
                                                line.gstFocusNode
                                                    .requestFocus();
                                              } else {
                                                _submitLineToNextRow(
                                                  i,
                                                  isLastRow,
                                                );
                                              }
                                            },
                                          ),
                                      child: TextFormField(
                                        controller: line.rateCtrl,
                                        focusNode: line.rateFocusNode,
                                        textInputAction: TextInputAction.next,
                                        keyboardType:
                                            const TextInputType.numberWithOptions(
                                              decimal: true,
                                            ),
                                        decoration: const InputDecoration(
                                          isDense: true,
                                          border: InputBorder.none,
                                        ),
                                        onChanged: (_) => _updateState(() {}),
                                        onEditingComplete: () {},
                                        onFieldSubmitted: (_) =>
                                            _runLineFieldSubmitted(() {
                                              if (_isGstBill) {
                                                line.gstFocusNode
                                                    .requestFocus();
                                              } else {
                                                _submitLineToNextRow(
                                                  i,
                                                  isLastRow,
                                                );
                                              }
                                            }),
                                      ),
                                    ),
                                    if (!widget.isPurchase &&
                                        isLastRow &&
                                        line.isBelowCost(
                                          isTaxInclusive: _isTaxInclusive,
                                          isGstBill: _isGstBill,
                                        ))
                                      Container(
                                        margin: const EdgeInsets.only(top: 2),
                                        padding: const EdgeInsets.symmetric(
                                          horizontal: 6,
                                          vertical: 2,
                                        ),
                                        decoration: BoxDecoration(
                                          color: AppTheme.statusWarning
                                              .withAlpha(28),
                                          borderRadius: BorderRadius.circular(
                                            4,
                                          ),
                                        ),
                                        child: const Text(
                                          'Below Cost',
                                          style: TextStyle(
                                            fontSize: 10.5,
                                            fontWeight: FontWeight.w700,
                                            color: AppTheme.statusWarning,
                                          ),
                                        ),
                                      ),
                                    if (line.lastRate != null && isLastRow)
                                      InkWell(
                                        onTap: () => _updateState(() {
                                          line.rateCtrl.text = line
                                              .lastRate!
                                              .rate
                                              .toStringAsFixed(2);
                                        }),
                                        child: Container(
                                          margin: const EdgeInsets.only(top: 2),
                                          padding: const EdgeInsets.symmetric(
                                            horizontal: 6,
                                            vertical: 2,
                                          ),
                                          decoration: BoxDecoration(
                                            color: AppTheme.primaryBlue
                                                .withAlpha(20),
                                            borderRadius: BorderRadius.circular(
                                              4,
                                            ),
                                          ),
                                          child: Text(
                                            'Last: ₹${line.lastRate!.rate.toStringAsFixed(2)}',
                                            style: const TextStyle(
                                              fontSize: 11,
                                              fontWeight: FontWeight.w600,
                                              color: AppTheme.primaryBlue,
                                            ),
                                          ),
                                        ),
                                      ),
                                  ],
                                ),
                              ),
                              if (isGstCompany) ...[
                                Padding(
                                  padding: const EdgeInsets.symmetric(
                                    horizontal: 5,
                                    vertical: 2,
                                  ),
                                  child: EnterSubmitScope(
                                    enabled: true,
                                    child: Focus(
                                      skipTraversal: true,
                                      onKeyEvent: (_, event) =>
                                          _handleLineArrowOrEnterKeyEvent(
                                            event,
                                            i,
                                            line.gstFocusNode,
                                            line.gstCtrl,
                                            () => _submitLineToNextRow(
                                              i,
                                              isLastRow,
                                            ),
                                          ),
                                      child: TextFormField(
                                        controller: line.gstCtrl,
                                        focusNode: line.gstFocusNode,
                                        enabled:
                                            _isGstBill &&
                                            !(_isExportLut &&
                                                !widget.isPurchase),
                                        textInputAction: TextInputAction.next,
                                        keyboardType:
                                            const TextInputType.numberWithOptions(
                                              decimal: true,
                                            ),
                                        decoration: const InputDecoration(
                                          isDense: true,
                                          border: InputBorder.none,
                                        ),
                                        onChanged: (_) => _updateState(() {}),
                                        onEditingComplete: () {},
                                        onFieldSubmitted: (_) =>
                                            _runLineFieldSubmitted(
                                              () => _submitLineToNextRow(
                                                i,
                                                isLastRow,
                                              ),
                                            ),
                                      ),
                                    ),
                                  ),
                                ),
                                Padding(
                                  padding: const EdgeInsets.symmetric(
                                    horizontal: 5,
                                    vertical: 2,
                                  ),
                                  child: TextFormField(
                                    controller: line.cessCtrl,
                                    enabled:
                                        _isGstBill &&
                                        !(_isExportLut && !widget.isPurchase),
                                    textInputAction: TextInputAction.next,
                                    keyboardType:
                                        const TextInputType.numberWithOptions(
                                          decimal: true,
                                        ),
                                    decoration: const InputDecoration(
                                      isDense: true,
                                      border: InputBorder.none,
                                    ),
                                    onChanged: (_) => _updateState(() {}),
                                  ),
                                ),
                              ],
                              Padding(
                                padding: const EdgeInsets.symmetric(
                                  horizontal: 8,
                                ),
                                child: Text(
                                  '₹${line.breakdown(isTaxInclusive: _isTaxInclusive, isGstBill: _isGstBill, isExportLut: _isExportLut && !widget.isPurchase, isReverseCharge: _isReverseCharge && widget.isPurchase).lineTotal.toStringAsFixed(2)}',
                                  textAlign: TextAlign.right,
                                  style: const TextStyle(
                                    fontWeight: FontWeight.w600,
                                  ),
                                ),
                              ),
                              Center(
                                child: _lines.length > 1
                                    ? IconButton(
                                        icon: const Icon(
                                          Icons.delete_outline,
                                          size: 18,
                                          color: AppTheme.statusError,
                                        ),
                                        onPressed: () {
                                          _updateState(() {
                                            final removed = _lines.removeAt(i);
                                            removed.dispose();
                                          });
                                          _markDirty();
                                        },
                                      )
                                    : const SizedBox.shrink(),
                              ),
                            ],
                          );
                        }),
                      ],
                    ),
                  ),
                ),
              ),
            ),
          ),
          const SizedBox(height: 4),
          Wrap(
            spacing: 12,
            runSpacing: 8,
            crossAxisAlignment: WrapCrossAlignment.center,
            children: [
              OutlinedButton.icon(
                onPressed: _appendRowAndFocus,
                icon: const Icon(Icons.add, size: 16),
                label: const Text('Add Line'),
              ),
              Text(
                isGstCompany
                    ? 'Tip: Press Enter on GST % to add a new row automatically.'
                    : 'Tip: Press Enter on Rate to add a new row automatically.',
                style: Theme.of(context).textTheme.bodySmall,
              ),
            ],
          ),
        ],
      ),
    );
    return expand ? Expanded(child: content) : content;
  }

  Widget _buildFooterTotalsBar(
    BuildContext context, {
    required bool zeroWarehouses,
  }) {
    final isGstCompany = ref.watch(isGstCompanyProvider);
    return Container(
      padding: const EdgeInsets.symmetric(horizontal: 16, vertical: 4),
      decoration: BoxDecoration(
        color: Theme.of(context).colorScheme.surface,
        border: Border(
          top: BorderSide(
            color: Theme.of(context).brightness == Brightness.dark
                ? AppTheme.darkBorder
                : AppTheme.borderColor,
          ),
        ),
      ),
      child: Column(
        mainAxisSize: MainAxisSize.min,
        children: [
          Wrap(
            spacing: 16,
            runSpacing: 10,
            crossAxisAlignment: WrapCrossAlignment.center,
            children: [
              SizedBox(
                width: 260,
                child: TextFormField(
                  controller: _remarksCtrl,
                  decoration: const InputDecoration(
                    isDense: true,
                    labelText: 'Narration / Remarks',
                  ),
                ),
              ),
              SizedBox(
                width: 150,
                child: TextFormField(
                  controller: _discountCtrl,
                  keyboardType: const TextInputType.numberWithOptions(
                    decimal: true,
                  ),
                  decoration: InputDecoration(
                    isDense: true,
                    labelText: _discountIsPercent
                        ? 'Discount (%)'
                        : 'Discount (₹)',
                  ),
                  onChanged: (_) => _updateState(() {}),
                ),
              ),
              SegmentedButton<bool>(
                segments: const [
                  ButtonSegment(value: false, label: Text('₹')),
                  ButtonSegment(value: true, label: Text('%')),
                ],
                selected: {_discountIsPercent},
                onSelectionChanged: (v) {
                  _updateState(() => _discountIsPercent = v.first);
                  _markDirty();
                },
              ),
              Row(
                mainAxisSize: MainAxisSize.min,
                children: [
                  Checkbox(
                    value: _autoRoundOff,
                    onChanged: (v) {
                      _updateState(() => _autoRoundOff = v ?? true);
                      _markDirty();
                    },
                  ),
                  const Text('Auto Round-Off', style: TextStyle(fontSize: 13)),
                ],
              ),
              OutlinedButton.icon(
                onPressed: () {
                  _updateState(() {
                    _charges.add(_DraftChargeItem());
                  });
                  _markDirty();
                },
                icon: const Icon(Icons.add, size: 16),
                label: const Text('Add Charge'),
              ),
            ],
          ),
          if (_charges.isNotEmpty) ...[
            const SizedBox(height: 8),
            Column(
              children: List.generate(_charges.length, (ci) {
                final ch = _charges[ci];
                return Padding(
                  padding: const EdgeInsets.only(bottom: 6),
                  child: Wrap(
                    spacing: 10,
                    runSpacing: 6,
                    crossAxisAlignment: WrapCrossAlignment.center,
                    children: [
                      SizedBox(
                        width: 120,
                        child: DropdownButtonFormField<String>(
                          isDense: true,
                          initialValue: ch.chargeType,
                          decoration: const InputDecoration(
                            isDense: true,
                            labelText: 'Type',
                          ),
                          items: const [
                            DropdownMenuItem(
                              value: 'Freight',
                              child: Text('Freight'),
                            ),
                            DropdownMenuItem(
                              value: 'Packing',
                              child: Text('Packing'),
                            ),
                            DropdownMenuItem(
                              value: 'Hamali',
                              child: Text('Hamali'),
                            ),
                            DropdownMenuItem(value: 'TCS', child: Text('TCS')),
                            DropdownMenuItem(
                              value: 'Other',
                              child: Text('Other'),
                            ),
                          ],
                          onChanged: (val) {
                            if (val == null) return;
                            _updateState(() {
                              ch.chargeType = val;
                              ch.chargeNameCtrl.text = switch (val) {
                                'Freight' => 'Freight & Forwarding',
                                'Packing' => 'Packing Charges',
                                'Hamali' => 'Hamali Charges',
                                'TCS' => 'TCS',
                                _ => 'Other Charges',
                              };
                            });
                          },
                        ),
                      ),
                      SizedBox(
                        width: 170,
                        child: TextFormField(
                          controller: ch.chargeNameCtrl,
                          decoration: const InputDecoration(
                            isDense: true,
                            labelText: 'Charge Name',
                          ),
                        ),
                      ),
                      SizedBox(
                        width: 110,
                        child: TextFormField(
                          controller: ch.amountCtrl,
                          keyboardType: const TextInputType.numberWithOptions(
                            decimal: true,
                          ),
                          decoration: const InputDecoration(
                            isDense: true,
                            labelText: 'Amount (₹)',
                          ),
                          onChanged: (_) => _updateState(() {}),
                        ),
                      ),
                      if (isGstCompany)
                        SizedBox(
                          width: 85,
                          child: TextFormField(
                            controller: ch.gstCtrl,
                            enabled: _isGstBill,
                            keyboardType: const TextInputType.numberWithOptions(
                              decimal: true,
                            ),
                            decoration: const InputDecoration(
                              isDense: true,
                              labelText: 'GST %',
                            ),
                            onChanged: (_) => _updateState(() {}),
                          ),
                        ),
                      IconButton(
                        tooltip: 'Remove Charge',
                        icon: const Icon(
                          Icons.delete_outline,
                          size: 18,
                          color: AppTheme.statusError,
                        ),
                        onPressed: () {
                          _updateState(() {
                            final rem = _charges.removeAt(ci);
                            rem.dispose();
                          });
                        },
                      ),
                    ],
                  ),
                );
              }),
            ),
          ],
          const SizedBox(height: 10),
          Wrap(
            spacing: 24,
            runSpacing: 10,
            alignment: WrapAlignment.spaceBetween,
            crossAxisAlignment: WrapCrossAlignment.center,
            children: [
              Wrap(
                spacing: 20,
                runSpacing: 6,
                children: [
                  Text(
                    'Qty: ${_totalQty.toStringAsFixed(2)}',
                    style: AppTheme.tabularNumber,
                  ),
                  Text(
                    '${isGstCompany ? 'Subtotal' : 'Sub Total'}: ${formatInr(_subtotal)}',
                    style: AppTheme.tabularNumber,
                  ),
                  if (_discountAmount > 0)
                    Text(
                      'Disc: -${formatInr(_discountAmount)}',
                      style: AppTheme.tabularNumber,
                    ),
                  if (_additionalChargesTotal != 0)
                    Text(
                      'Charges: ${formatInr(_additionalChargesTotal)}',
                      style: AppTheme.tabularNumber,
                    ),
                  if (isGstCompany && widget.isPurchase && _isReverseCharge)
                    Text(
                      'RCM Tax (Govt): ${formatInr(_totalGst)}',
                      style: AppTheme.tabularNumber.copyWith(
                        color: AppTheme.primaryBlue,
                        fontWeight: FontWeight.w600,
                      ),
                    )
                  else if (isGstCompany)
                    Text(
                      'GST: ${formatInr((_totalGst - _totalCess).clamp(0.0, double.infinity))}',
                      style: AppTheme.tabularNumber,
                    ),
                  if (isGstCompany && _totalCess > 0)
                    Text(
                      'Cess: ${formatInr(_totalCess)}',
                      style: AppTheme.tabularNumber,
                    ),
                  if (_autoRoundOff)
                    Text(
                      'Round-Off: ${_roundOffDelta >= 0 ? '+${formatInr(_roundOffDelta)}' : formatInr(_roundOffDelta)}',
                      style: AppTheme.tabularNumber,
                    ),
                  Text(
                    'Grand Total: ${formatInr(_grandTotal)}',
                    style:
                        (Theme.of(context).textTheme.titleMedium ??
                                const TextStyle())
                            .merge(AppTheme.tabularNumber)
                            .copyWith(
                              fontWeight: FontWeight.w700,
                              color: AppTheme.primaryBlue,
                            ),
                  ),
                ],
              ),
              ElevatedButton.icon(
                style: ElevatedButton.styleFrom(
                  minimumSize: const Size(150, 42),
                ),
                onPressed: (_saving || zeroWarehouses) ? null : _submit,
                icon: const Icon(Icons.check, size: 18),
                label: Text(widget.isPurchase ? 'Save Purchase' : 'Save Sale'),
              ),
            ],
          ),
        ],
      ),
    );
  }
}
