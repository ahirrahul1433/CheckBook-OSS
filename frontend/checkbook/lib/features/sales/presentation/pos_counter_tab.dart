import 'dart:math' as math;

import 'package:flutter/services.dart';
import 'package:flutter_riverpod/flutter_riverpod.dart';
import 'package:material_ui/material_ui.dart';
import 'package:phosphoricons_flutter/phosphoricons_flutter.dart';
import 'package:printing/printing.dart';

import '../../../app/theme/theme.dart';
import '../../../core/network/api_error.dart';
import '../../../core/shortcuts/app_shortcuts.dart';
import '../../../core/utils/inr_format.dart';
import '../../../core/widgets/searchable_entity_dropdown.dart';
import '../../../core/widgets/warehouse_guard_banner.dart';
import '../../auth/presentation/auth_notifier.dart';
import '../../company/presentation/company_master_controller.dart';
import '../../dashboard/presentation/dashboard_controller.dart';
import '../../inventory/domain/inventory_models.dart';
import '../../inventory/presentation/inventory_providers.dart';
import '../../parties/domain/party_models.dart';
import '../../parties/presentation/party_providers.dart';
import '../../parties/presentation/quick_add_account_dialog.dart';
import '../../parties/presentation/widgets/party_closing_balance_chip.dart';
import '../../printing/services/invoice_pdf_service.dart';
import '../../settings/data/settings_repository.dart';
import '../data/pos_repository.dart';
import '../domain/invoice_models.dart';
import '../domain/pos_models.dart';
import 'invoice_providers.dart';

class _PosCartLine {
  final ProductDto product;
  double quantity;
  double rate;
  double gstPercent;

  _PosCartLine({
    required this.product,
    this.quantity = 1,
    required this.rate,
    required this.gstPercent,
  });
}

class PosCounterTab extends ConsumerStatefulWidget {
  const PosCounterTab({super.key, this.isActiveTab = true});

  final bool isActiveTab;

  @override
  ConsumerState<PosCounterTab> createState() => _PosCounterTabState();
}

class _PosCounterTabState extends ConsumerState<PosCounterTab> {
  final _openingCashCtrl = TextEditingController(text: '0');
  final _shiftNotesCtrl = TextEditingController();
  final _barcodeCtrl = TextEditingController();
  final _barcodeFocusNode = FocusNode();

  final _cashCtrl = TextEditingController(text: '0.00');
  final _upiCtrl = TextEditingController(text: '0.00');
  final _cardCtrl = TextEditingController(text: '0.00');

  int? _selectedPartyId;
  int? _selectedWarehouseId;
  bool _isTaxInclusive = true;
  bool _allowNegativeStock = false;
  bool _manualSplit = false;
  bool _busy = false;
  String _searchText = '';

  final List<_PosCartLine> _cart = [];
  final List<PartyDto> _quickAddedCustomers = [];

  Future<void> _quickAddCustomer() async {
    final res = await showQuickAddAccountDialog(
      context,
      defaultAccountGroup: 'Sundry Debtors',
      title: 'Quick Add Customer',
    );
    if (res == null || !mounted) return;
    setState(() {
      _quickAddedCustomers.removeWhere((p) => p.id == res.party.id);
      _quickAddedCustomers.add(res.party);
      _selectedPartyId = res.party.id;
    });
  }

  @override
  void initState() {
    super.initState();
    HardwareKeyboard.instance.addHandler(_onKey);
  }

  @override
  void didUpdateWidget(covariant PosCounterTab oldWidget) {
    super.didUpdateWidget(oldWidget);
    if (!oldWidget.isActiveTab && widget.isActiveTab) {
      WidgetsBinding.instance.addPostFrameCallback((_) {
        if (mounted && _barcodeFocusNode.canRequestFocus) {
          _barcodeFocusNode.requestFocus();
        }
      });
    }
  }

  @override
  void dispose() {
    HardwareKeyboard.instance.removeHandler(_onKey);
    _openingCashCtrl.dispose();
    _shiftNotesCtrl.dispose();
    _barcodeCtrl.dispose();
    _barcodeFocusNode.dispose();
    _cashCtrl.dispose();
    _upiCtrl.dispose();
    _cardCtrl.dispose();
    super.dispose();
  }

  bool _onKey(KeyEvent event) {
    if (!widget.isActiveTab || !mounted) return false;
    if (event is! KeyDownEvent) return false;
    final route = ModalRoute.of(context);
    if (route != null && !route.isCurrent) return false;

    final ctrl = isPrimaryModifierPressed();
    final key = event.logicalKey;
    if (ctrl &&
        (key == LogicalKeyboardKey.enter ||
            key == LogicalKeyboardKey.numpadEnter)) {
      _completeCheckout();
      return true;
    }
    return false;
  }

  double _round2(double v) => (v * 100).roundToDouble() / 100.0;

  double get _cartNetTotal {
    double sum = 0;
    for (final line in _cart) {
      final brk = computeInvoiceLineBreakdown(
        qty: line.quantity,
        rate: line.rate,
        gstPercent: line.gstPercent,
        isTaxInclusive: _isTaxInclusive,
      );
      sum += brk.lineTotal;
    }
    return _round2(sum);
  }

  double get _cartTaxTotal {
    double sum = 0;
    for (final line in _cart) {
      final brk = computeInvoiceLineBreakdown(
        qty: line.quantity,
        rate: line.rate,
        gstPercent: line.gstPercent,
        isTaxInclusive: _isTaxInclusive,
      );
      sum += brk.taxAmount;
    }
    return _round2(sum);
  }

  void _syncAutoCash() {
    if (!_manualSplit) {
      _cashCtrl.text = _cartNetTotal.toStringAsFixed(2);
      _upiCtrl.text = '0.00';
      _cardCtrl.text = '0.00';
    }
  }

  void _applyFullMode(String mode) {
    final total = _cartNetTotal.toStringAsFixed(2);
    setState(() {
      _manualSplit = true;
      _cashCtrl.text = mode == 'cash' ? total : '0.00';
      _upiCtrl.text = mode == 'upi' ? total : '0.00';
      _cardCtrl.text = mode == 'card' ? total : '0.00';
    });
  }

  void _addProductToCart(ProductDto product) {
    final isGstCompany = ref.read(isGstCompanyProvider);
    setState(() {
      final existingIdx = _cart.indexWhere((c) => c.product.id == product.id);
      if (existingIdx >= 0) {
        _cart[existingIdx].quantity += 1;
      } else {
        final effectiveRate = isGstCompany && _isTaxInclusive && product.mrp > 0
            ? product.mrp
            : product.salePrice;
        _cart.add(
          _PosCartLine(
            product: product,
            quantity: 1,
            rate: effectiveRate,
            gstPercent: ref.read(isGstCompanyProvider) ? product.gstPercent : 0,
          ),
        );
      }
      _syncAutoCash();
    });
  }

  void _addFromBarcodeSearch(List<ProductDto> products) {
    final q = _barcodeCtrl.text.trim().toLowerCase();
    if (q.isEmpty) return;

    final exactMatch = products
        .where(
          (p) =>
              p.isActive &&
              (p.barcode.toLowerCase() == q ||
                  p.productCode.toLowerCase() == q),
        )
        .firstOrNull;

    if (exactMatch != null) {
      _addProductToCart(exactMatch);
      _barcodeCtrl.clear();
      setState(() => _searchText = '');
      _barcodeFocusNode.requestFocus();
      return;
    }

    final partialMatches = products
        .where((p) => p.isActive && p.productName.toLowerCase().contains(q))
        .toList();

    if (partialMatches.length == 1) {
      _addProductToCart(partialMatches.first);
      _barcodeCtrl.clear();
      setState(() => _searchText = '');
      _barcodeFocusNode.requestFocus();
      return;
    }

    if (partialMatches.length > 1) {
      setState(() => _searchText = q);
      ScaffoldMessenger.of(context).showSnackBar(
        SnackBar(
          duration: const Duration(seconds: 2),
          content: Text(
            '${partialMatches.length} products match "$q" — select one below.',
          ),
        ),
      );
      return;
    }

    ScaffoldMessenger.of(context).showSnackBar(
      SnackBar(
        backgroundColor: AppTheme.statusWarning,
        content: Text('No product found matching "$q".'),
      ),
    );
  }

  Future<void> _openShift() async {
    final openingCash = double.tryParse(_openingCashCtrl.text.trim()) ?? -1;
    if (openingCash < 0) {
      ScaffoldMessenger.of(context).showSnackBar(
        const SnackBar(
          backgroundColor: AppTheme.statusError,
          content: Text('Enter a valid non-negative Opening Cash amount.'),
        ),
      );
      return;
    }

    setState(() => _busy = true);
    try {
      await ref
          .read(posRepositoryProvider)
          .openShift(
            openingCash: openingCash,
            notes: _shiftNotesCtrl.text.trim(),
          );
      _shiftNotesCtrl.clear();
      ref.invalidate(posActiveShiftProvider);
      if (!mounted) return;
      ScaffoldMessenger.of(context).showSnackBar(
        const SnackBar(
          backgroundColor: AppTheme.statusSuccess,
          content: Text('POS Shift opened successfully.'),
        ),
      );
    } catch (e) {
      if (!mounted) return;
      ScaffoldMessenger.of(context).showSnackBar(
        SnackBar(
          backgroundColor: AppTheme.statusError,
          content: Text(
            toApiException(e, fallback: 'Failed to open shift.').message,
          ),
        ),
      );
    } finally {
      if (mounted) setState(() => _busy = false);
    }
  }

  Future<void> _showCloseShiftDialog(PosShiftDto activeShift) async {
    final closedShift = await showDialog<PosShiftDto>(
      context: context,
      builder: (_) => _CloseShiftDialog(
        activeShift: activeShift,
        onCloseShift: ({required double actualCash, required String notes}) =>
            ref
                .read(posRepositoryProvider)
                .closeShift(actualCash: actualCash, notes: notes),
      ),
    );

    if (closedShift != null && mounted) {
      ref.invalidate(posActiveShiftProvider);
      await _showZReportSummaryDialog(closedShift);
    }
  }

  Future<void> _showZReportSummaryDialog(PosShiftDto z) async {
    final variance = z.variance ?? 0;
    await showDialog<void>(
      context: context,
      builder: (ctx) => AlertDialog(
        title: const Text('Shift Closed — Z-Report'),
        content: SizedBox(
          width: 400,
          child: Column(
            mainAxisSize: MainAxisSize.min,
            children: [
              _zRow('Shift ID', '#${z.id}'),
              _zRow('Cashier', z.cashierUserName),
              _zRow('Total Bills', '${z.totalSalesCount}'),
              _zRow('Opening Cash', formatInr(z.openingCash)),
              _zRow('Cash Sales', formatInr(z.cashSalesTotal)),
              _zRow('UPI Sales', formatInr(z.upiSalesTotal)),
              _zRow('Card Sales', formatInr(z.cardSalesTotal)),
              const Divider(),
              _zRow('Expected Cash', formatInr(z.expectedCash), bold: true),
              _zRow('Actual Cash', formatInr(z.actualCash ?? 0), bold: true),
              _zRow(
                'Variance',
                variance >= 0 ? '+${formatInr(variance)}' : formatInr(variance),
                bold: true,
              ),
            ],
          ),
        ),
        actions: [
          ElevatedButton(
            style: ElevatedButton.styleFrom(minimumSize: const Size(100, 40)),
            onPressed: () => Navigator.of(ctx).pop(),
            child: const Text('Done'),
          ),
        ],
      ),
    );
  }

  Widget _zRow(String label, String value, {bool bold = false}) =>
      _buildZRow(label, value, bold: bold);

  Future<void> _completeCheckout() async {
    if (_busy) return;
    final shift = ref.read(posActiveShiftProvider).asData?.value;
    if (shift == null) {
      ScaffoldMessenger.of(context).showSnackBar(
        const SnackBar(
          backgroundColor: AppTheme.statusWarning,
          content: Text('Please open a POS shift before checkout.'),
        ),
      );
      return;
    }
    if (_cart.isEmpty) {
      ScaffoldMessenger.of(context).showSnackBar(
        const SnackBar(
          backgroundColor: AppTheme.statusWarning,
          content: Text('Add at least one product to the POS cart.'),
        ),
      );
      return;
    }

    final cashAmt = double.tryParse(_cashCtrl.text.trim()) ?? 0;
    final upiAmt = double.tryParse(_upiCtrl.text.trim()) ?? 0;
    final cardAmt = double.tryParse(_cardCtrl.text.trim()) ?? 0;
    final totalPaid = _round2(cashAmt + upiAmt + cardAmt);
    final netTotal = _cartNetTotal;

    if ((totalPaid - netTotal).abs() > 1.00) {
      ScaffoldMessenger.of(context).showSnackBar(
        SnackBar(
          backgroundColor: AppTheme.statusError,
          content: Text(
            'Split payment ${formatInr(totalPaid)} must match Net Payable ${formatInr(netTotal)} (within ₹1.00).',
          ),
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

    setState(() => _busy = true);
    try {
      final warehouses = ref.read(activeWarehousesProvider);
      final singleWarehouse = ref.read(defaultSingleWarehouseProvider);
      final warehouseId =
          singleWarehouse?.id ??
          _selectedWarehouseId ??
          (warehouses.isNotEmpty ? warehouses.first.id : null);

      final req = PosCheckoutRequestDto(
        partyId: _selectedPartyId,
        warehouseId: warehouseId,
        items: _cart.map((c) {
          final brk = computeInvoiceLineBreakdown(
            qty: c.quantity,
            rate: c.rate,
            gstPercent: c.gstPercent,
            isTaxInclusive: _isTaxInclusive,
          );
          return InvoiceItemCreateDto(
            productId: c.product.id,
            quantity: c.quantity,
            rate: c.rate,
            discount: 0,
            gstPercent: c.gstPercent,
            amount: brk.lineTotal,
          );
        }).toList(),
        isTaxInclusive: _isTaxInclusive,
        cashAmount: cashAmt,
        upiAmount: upiAmt,
        cardAmount: cardAmt,
        allowNegativeStock: _allowNegativeStock,
      );

      final result = await ref.read(posRepositoryProvider).checkout(req);

      ref.invalidate(posActiveShiftProvider);
      invalidateAllInvoiceProviders(ref);
      ref.invalidate(productsListProvider);
      ref.invalidate(dashboardInitProvider);

      if (!mounted) return;
      setState(() {
        _cart.clear();
        _manualSplit = false;
        _cashCtrl.text = '0.00';
        _upiCtrl.text = '0.00';
        _cardCtrl.text = '0.00';
      });

      ScaffoldMessenger.of(context).showSnackBar(
        SnackBar(
          backgroundColor: AppTheme.statusSuccess,
          content: Text(
            'Bill ${result.invoice.invoiceNo} completed (${formatInr(result.invoice.netAmount)}).',
          ),
        ),
      );

      await _printThermalReceipt(result.invoice);
    } catch (e) {
      if (!mounted) return;
      ScaffoldMessenger.of(context).showSnackBar(
        SnackBar(
          backgroundColor: AppTheme.statusError,
          content: Text(
            toApiException(e, fallback: 'POS Checkout failed.').message,
          ),
        ),
      );
    } finally {
      if (mounted) setState(() => _busy = false);
    }
  }

  Future<void> _printThermalReceipt(InvoiceDto invoice) async {
    try {
      final comp = ref.read(companyMasterControllerProvider).company;
      final companyName =
          comp?.companyName ??
          ref.read(authNotifierProvider).activeContext?.company.companyName ??
          'CheckBook ERP';
      final products =
          ref.read(productsListProvider).asData?.value ?? <ProductDto>[];
      final hsnMap = {for (final p in products) p.id: p.hsnCode};
      final unitsMap = {for (final p in products) p.id: p.unitsPerBox};
      final mrpMap = {for (final p in products) p.id: p.mrp};
      final tpl = await readCompanyPrintTemplateSafe(ref);
      final isGstCompany = ref.read(isGstCompanyProvider);
      final printTemplate = isGstCompany
          ? tpl
          : tpl.copyWith(
              showGstColumns: false,
              showGstin: false,
              showHsn: false,
              showCess: false,
              showBatchNo: false,
              showExpiry: false,
              showMrp: false,
              clearCanvasLayouts: true,
            );

      await Printing.layoutPdf(
        name: '${invoice.invoiceNo}_80mm.pdf',
        onLayout: (_) => buildInvoicePdf(
          invoice: invoice,
          companyName: companyName,
          companyGstin: comp?.gstNo,
          companyAddress: comp?.address,
          companyState: comp?.stateCode,
          companyPhone: comp?.mobileNo,
          companyEmail: comp?.email,
          companyUpiId: comp?.upiId,
          productHsnById: hsnMap,
          productUnitsPerBoxById: unitsMap,
          productMrpById: mrpMap,
          format: InvoicePrintFormat.thermal80mm,
          template: printTemplate,
        ),
      );
    } catch (e) {
      // Printing plugin may be unavailable in headless/widget test environments.
      debugPrint('[CheckBook] Thermal receipt print skipped: $e');
    }
  }

  @override
  Widget build(BuildContext context) {
    final isGstCompany = ref.watch(isGstCompanyProvider);
    if (!isGstCompany &&
        (_isTaxInclusive || _cart.any((line) => line.gstPercent != 0))) {
      WidgetsBinding.instance.addPostFrameCallback((_) {
        if (mounted && !ref.read(isGstCompanyProvider)) {
          setState(() {
            _isTaxInclusive = false;
            for (final line in _cart) {
              line.gstPercent = 0;
            }
          });
        }
      });
    }
    final shiftAsync = ref.watch(posActiveShiftProvider);
    final products =
        ref.watch(productsListProvider).asData?.value ?? const <ProductDto>[];
    final parties =
        ref.watch(partiesListProvider).asData?.value ?? const <PartyDto>[];
    final customers = parties
        .where(
          (p) =>
              p.partyType.toLowerCase() == 'customer' ||
              p.partyType.toLowerCase() == 'both',
        )
        .toList();
    final activeWarehouses = ref.watch(activeWarehousesProvider);
    final showWarehouseSelector = ref.watch(
      shouldShowWarehouseSelectorProvider,
    );
    final singleWarehouse = ref.watch(defaultSingleWarehouseProvider);
    final zeroWarehouses = ref.watch(hasZeroActiveWarehousesProvider);
    if (singleWarehouse != null && _selectedWarehouseId != singleWarehouse.id) {
      WidgetsBinding.instance.addPostFrameCallback((_) {
        if (mounted) {
          setState(() => _selectedWarehouseId = singleWarehouse.id);
        }
      });
    } else if (_selectedWarehouseId == null && activeWarehouses.isNotEmpty) {
      WidgetsBinding.instance.addPostFrameCallback((_) {
        if (mounted && _selectedWarehouseId == null) {
          setState(() => _selectedWarehouseId = activeWarehouses.first.id);
        }
      });
    }

    final activeShift = shiftAsync.asData?.value;
    final cashAmt = double.tryParse(_cashCtrl.text.trim()) ?? 0;
    final upiAmt = double.tryParse(_upiCtrl.text.trim()) ?? 0;
    final cardAmt = double.tryParse(_cardCtrl.text.trim()) ?? 0;
    final paidTotal = _round2(cashAmt + upiAmt + cardAmt);
    final netTotal = _cartNetTotal;
    final diff = _round2(netTotal - paidTotal);

    final matchingProducts = _searchText.isEmpty
        ? const <ProductDto>[]
        : products
              .where(
                (p) =>
                    p.isActive &&
                    (p.productName.toLowerCase().contains(_searchText) ||
                        p.productCode.toLowerCase().contains(_searchText) ||
                        p.barcode.toLowerCase().contains(_searchText)),
              )
              .take(6)
              .toList();

    return Column(
      crossAxisAlignment: CrossAxisAlignment.stretch,
      children: [
        // 1. Shift Bar
        shiftAsync.when(
          data: (shift) {
            if (shift == null) {
              return Card(
                child: Padding(
                  padding: const EdgeInsets.all(16),
                  child: Wrap(
                    spacing: 12,
                    runSpacing: 12,
                    crossAxisAlignment: WrapCrossAlignment.center,
                    children: [
                      const Icon(
                        PhosphorIconsRegular.cashRegister,
                        color: AppTheme.primaryBlue,
                        size: 22,
                      ),
                      const Text(
                        'Counter Shift Closed — Open a shift to start billing',
                        style: TextStyle(fontWeight: FontWeight.w600),
                      ),
                      SizedBox(
                        width: 170,
                        child: TextField(
                          controller: _openingCashCtrl,
                          decoration: const InputDecoration(
                            labelText: 'Opening Cash (₹)',
                            isDense: true,
                          ),
                          keyboardType: const TextInputType.numberWithOptions(
                            decimal: true,
                          ),
                        ),
                      ),
                      SizedBox(
                        width: 220,
                        child: TextField(
                          controller: _shiftNotesCtrl,
                          decoration: const InputDecoration(
                            labelText: 'Shift Notes (optional)',
                            isDense: true,
                          ),
                        ),
                      ),
                      ElevatedButton.icon(
                        style: ElevatedButton.styleFrom(
                          minimumSize: const Size(140, 42),
                        ),
                        onPressed: _busy ? null : _openShift,
                        icon: const Icon(Icons.lock_open, size: 16),
                        label: const Text('Open Shift'),
                      ),
                    ],
                  ),
                ),
              );
            }

            return Card(
              child: Padding(
                padding: const EdgeInsets.symmetric(
                  horizontal: 16,
                  vertical: 12,
                ),
                child: Wrap(
                  spacing: 16,
                  runSpacing: 8,
                  alignment: WrapAlignment.spaceBetween,
                  crossAxisAlignment: WrapCrossAlignment.center,
                  children: [
                    Wrap(
                      spacing: 16,
                      runSpacing: 8,
                      crossAxisAlignment: WrapCrossAlignment.center,
                      children: [
                        Chip(
                          avatar: const Icon(
                            Icons.circle,
                            size: 10,
                            color: AppTheme.statusSuccess,
                          ),
                          label: Text(
                            'Shift #${shift.id} • ${shift.cashierUserName}',
                          ),
                        ),
                        _shiftMetric('Opening', shift.openingCash),
                        _shiftMetric('Cash Sales', shift.cashSalesTotal),
                        _shiftMetric('UPI', shift.upiSalesTotal),
                        _shiftMetric('Card', shift.cardSalesTotal),
                        _shiftMetric(
                          'Expected Drawer',
                          shift.expectedCash,
                          highlight: true,
                        ),
                        Text(
                          'Bills: ${shift.totalSalesCount}',
                          style: const TextStyle(fontWeight: FontWeight.w600),
                        ),
                      ],
                    ),
                    OutlinedButton.icon(
                      style: OutlinedButton.styleFrom(
                        foregroundColor: AppTheme.statusWarning,
                      ),
                      onPressed: _busy
                          ? null
                          : () => _showCloseShiftDialog(shift),
                      icon: const Icon(Icons.summarize_outlined, size: 16),
                      label: const Text('Close Shift & Z-Report'),
                    ),
                  ],
                ),
              ),
            );
          },
          loading: () => const Card(
            child: Padding(
              padding: EdgeInsets.all(16),
              child: LinearProgressIndicator(),
            ),
          ),
          error: (err, _) => Card(
            child: Padding(
              padding: const EdgeInsets.all(16),
              child: Text(
                'Failed to load POS shift: $err',
                style: const TextStyle(color: AppTheme.statusError),
              ),
            ),
          ),
        ),
        const SizedBox(height: 16),

        // 2. Main POS Workspace (Cart + Split Payment)
        LayoutBuilder(
          builder: (context, constraints) {
            final wide = constraints.maxWidth >= 900;
            final leftPanel = Card(
              child: Padding(
                padding: const EdgeInsets.all(16),
                child: Column(
                  crossAxisAlignment: CrossAxisAlignment.stretch,
                  children: [
                    if (zeroWarehouses) ...[
                      const WarehouseMissingWarningBanner(),
                      const SizedBox(height: 10),
                    ],
                    LayoutBuilder(
                      builder: (context, fieldConstraints) {
                        final avail = fieldConstraints.maxWidth;
                        final barcodeWidth = math.min(340.0, avail);
                        final customerWidth = math.min(295.0, avail);
                        final warehouseWidth = math.min(170.0, avail);
                        return Wrap(
                          spacing: 12,
                          runSpacing: 10,
                          crossAxisAlignment: WrapCrossAlignment.center,
                          children: [
                            ConstrainedBox(
                              constraints: BoxConstraints(maxWidth: avail),
                              child: SizedBox(
                                width: barcodeWidth,
                                child: TextField(
                                  controller: _barcodeCtrl,
                                  focusNode: _barcodeFocusNode,
                                  autofocus: activeShift != null,
                                  decoration: InputDecoration(
                                    labelText: 'Barcode / Product Search',
                                    hintText:
                                        'Scan barcode or type name + Enter',
                                    prefixIcon: const Icon(
                                      PhosphorIconsRegular.barcode,
                                      size: 18,
                                    ),
                                    suffixIcon: IconButton(
                                      icon: const Icon(
                                        Icons.add_circle_outline,
                                      ),
                                      onPressed: () =>
                                          _addFromBarcodeSearch(products),
                                    ),
                                    isDense: true,
                                  ),
                                  onChanged: (v) => setState(
                                    () => _searchText = v.trim().toLowerCase(),
                                  ),
                                  onSubmitted: (_) =>
                                      _addFromBarcodeSearch(products),
                                ),
                              ),
                            ),
                            ConstrainedBox(
                              constraints: BoxConstraints(maxWidth: avail),
                              child: SizedBox(
                                width: customerWidth,
                                child: SearchableDropdownField<PartyDto>(
                                  items: [
                                    ...customers,
                                    for (final p in _quickAddedCustomers)
                                      if (!customers.any((e) => e.id == p.id))
                                        p,
                                  ],
                                  value: [...customers, ..._quickAddedCustomers]
                                      .where((c) => c.id == _selectedPartyId)
                                      .firstOrNull,
                                  label: 'Customer',
                                  hintText: 'Walk-in or search customer...',
                                  allowClear: true,
                                  emptySelectionLabel: 'Walk-in Cash Customer',
                                  labelBuilder: (c) => c.partyName,
                                  subtitleBuilder: (c) => c.mobileNo.isNotEmpty
                                      ? c.mobileNo
                                      : c.area,
                                  onAddNew: _quickAddCustomer,
                                  addNewLabel: '+ Quick Add Customer (Alt+C)',
                                  quickAddTooltip: 'Quick Add Customer (Alt+C)',
                                  onChanged: (c) =>
                                      setState(() => _selectedPartyId = c?.id),
                                ),
                              ),
                            ),
                            if (_selectedPartyId != null)
                              PartyClosingBalanceChip(
                                partyId: _selectedPartyId,
                                compact: true,
                              ),
                            if (showWarehouseSelector)
                              ConstrainedBox(
                                constraints: BoxConstraints(maxWidth: avail),
                                child: SizedBox(
                                  width: warehouseWidth,
                                  child: DropdownButtonFormField<int?>(
                                    initialValue:
                                        _selectedWarehouseId ??
                                        activeWarehouses.first.id,
                                    isExpanded: true,
                                    decoration: const InputDecoration(
                                      labelText: 'Warehouse',
                                      isDense: true,
                                    ),
                                    items: [
                                      for (final w in activeWarehouses)
                                        DropdownMenuItem<int?>(
                                          value: w.id,
                                          child: Text(
                                            w.warehouseName,
                                            overflow: TextOverflow.ellipsis,
                                          ),
                                        ),
                                    ],
                                    onChanged: (v) => setState(
                                      () => _selectedWarehouseId = v,
                                    ),
                                  ),
                                ),
                              ),
                            if (isGstCompany)
                              FilterChip(
                                label: const Text('Tax-Incl (MRP)'),
                                selected: _isTaxInclusive,
                                onSelected: (v) => setState(() {
                                  _isTaxInclusive = v;
                                  _syncAutoCash();
                                }),
                              ),
                            FilterChip(
                              label: const Text('Allow Neg Stock'),
                              selected: _allowNegativeStock,
                              onSelected: (v) =>
                                  setState(() => _allowNegativeStock = v),
                            ),
                          ],
                        );
                      },
                    ),
                    if (matchingProducts.isNotEmpty) ...[
                      const SizedBox(height: 10),
                      Wrap(
                        spacing: 8,
                        runSpacing: 6,
                        children: [
                          for (final p in matchingProducts)
                            ActionChip(
                              avatar: const Icon(Icons.add, size: 14),
                              label: Text(
                                '${p.productName} (${formatInr(_isTaxInclusive && p.mrp > 0 ? p.mrp : p.salePrice, decimals: 0)})',
                              ),
                              onPressed: () {
                                _addProductToCart(p);
                                _barcodeCtrl.clear();
                                setState(() => _searchText = '');
                                _barcodeFocusNode.requestFocus();
                              },
                            ),
                        ],
                      ),
                    ],
                    const SizedBox(height: 16),
                    if (_cart.isEmpty)
                      Container(
                        padding: const EdgeInsets.symmetric(vertical: 36),
                        alignment: Alignment.center,
                        child: const Column(
                          children: [
                            Icon(
                              PhosphorIconsRegular.shoppingBagOpen,
                              size: 40,
                              color: AppTheme.textMuted,
                            ),
                            SizedBox(height: 8),
                            Text(
                              'POS Cart is empty. Scan a barcode or search a product above.',
                              style: TextStyle(color: AppTheme.textSecondary),
                            ),
                          ],
                        ),
                      )
                    else
                      SingleChildScrollView(
                        scrollDirection: Axis.horizontal,
                        child: DataTable(
                          headingRowColor: WidgetStateProperty.all(
                            AppTheme.bgPage,
                          ),
                          columns: [
                            DataColumn(label: Text('#')),
                            DataColumn(label: Text('Product')),
                            DataColumn(label: Text('Qty')),
                            DataColumn(label: Text('Rate'), numeric: true),
                            if (isGstCompany)
                              const DataColumn(
                                label: Text('GST %'),
                                numeric: true,
                              ),
                            DataColumn(label: Text('Total'), numeric: true),
                            DataColumn(label: Text('')),
                          ],
                          rows: List.generate(_cart.length, (i) {
                            final line = _cart[i];
                            final brk = computeInvoiceLineBreakdown(
                              qty: line.quantity,
                              rate: line.rate,
                              gstPercent: line.gstPercent,
                              isTaxInclusive: _isTaxInclusive,
                            );
                            return DataRow(
                              cells: [
                                DataCell(Text('${i + 1}')),
                                DataCell(
                                  Text(
                                    line.product.productName,
                                    style: const TextStyle(
                                      fontWeight: FontWeight.w600,
                                    ),
                                  ),
                                ),
                                DataCell(
                                  Row(
                                    mainAxisSize: MainAxisSize.min,
                                    children: [
                                      IconButton(
                                        icon: const Icon(
                                          Icons.remove_circle_outline,
                                          size: 18,
                                        ),
                                        onPressed: () => setState(() {
                                          if (line.quantity > 1) {
                                            line.quantity -= 1;
                                          } else {
                                            _cart.removeAt(i);
                                          }
                                          _syncAutoCash();
                                        }),
                                      ),
                                      Text(line.quantity.toStringAsFixed(0)),
                                      IconButton(
                                        icon: const Icon(
                                          Icons.add_circle_outline,
                                          size: 18,
                                        ),
                                        onPressed: () => setState(() {
                                          line.quantity += 1;
                                          _syncAutoCash();
                                        }),
                                      ),
                                    ],
                                  ),
                                ),
                                DataCell(
                                  Text(
                                    formatInr(line.rate),
                                    style: AppTheme.tabularNumber,
                                  ),
                                ),
                                if (isGstCompany)
                                  DataCell(
                                    Text(
                                      '${line.gstPercent.toStringAsFixed(0)}%',
                                    ),
                                  ),
                                DataCell(
                                  Text(
                                    formatInr(brk.lineTotal),
                                    style: AppTheme.tabularNumber.copyWith(
                                      fontWeight: FontWeight.w700,
                                    ),
                                  ),
                                ),
                                DataCell(
                                  IconButton(
                                    icon: const Icon(
                                      Icons.delete_outline,
                                      color: AppTheme.statusError,
                                      size: 18,
                                    ),
                                    onPressed: () => setState(() {
                                      _cart.removeAt(i);
                                      _syncAutoCash();
                                    }),
                                  ),
                                ),
                              ],
                            );
                          }),
                        ),
                      ),
                  ],
                ),
              ),
            );

            final paymentPanel = Card(
              child: Padding(
                padding: const EdgeInsets.all(16),
                child: Column(
                  crossAxisAlignment: CrossAxisAlignment.stretch,
                  children: [
                    Text(
                      'Split Payment & Checkout',
                      style: Theme.of(context).textTheme.titleMedium,
                    ),
                    const SizedBox(height: 12),
                    _zRow('Items', '${_cart.length}'),
                    if (isGstCompany)
                      _zRow('GST Included/Tax', formatInr(_cartTaxTotal)),
                    const Divider(),
                    Row(
                      mainAxisAlignment: MainAxisAlignment.spaceBetween,
                      children: [
                        const Text(
                          'Net Payable',
                          style: TextStyle(
                            fontSize: 16,
                            fontWeight: FontWeight.w700,
                          ),
                        ),
                        Text(
                          formatInr(netTotal),
                          style: AppTheme.tabularNumber.copyWith(
                            fontSize: 22,
                            fontWeight: FontWeight.w800,
                            color: AppTheme.primaryBlue,
                          ),
                        ),
                      ],
                    ),
                    const SizedBox(height: 14),
                    Wrap(
                      spacing: 8,
                      runSpacing: 8,
                      children: [
                        ActionChip(
                          label: const Text('Full Cash'),
                          onPressed: () => _applyFullMode('cash'),
                        ),
                        ActionChip(
                          label: const Text('Full UPI'),
                          onPressed: () => _applyFullMode('upi'),
                        ),
                        ActionChip(
                          label: const Text('Full Card'),
                          onPressed: () => _applyFullMode('card'),
                        ),
                      ],
                    ),
                    const SizedBox(height: 12),
                    TextField(
                      controller: _cashCtrl,
                      decoration: const InputDecoration(
                        labelText: 'Cash ₹',
                        isDense: true,
                      ),
                      keyboardType: const TextInputType.numberWithOptions(
                        decimal: true,
                      ),
                      onChanged: (_) => setState(() => _manualSplit = true),
                    ),
                    const SizedBox(height: 10),
                    TextField(
                      controller: _upiCtrl,
                      decoration: const InputDecoration(
                        labelText: 'UPI ₹',
                        isDense: true,
                      ),
                      keyboardType: const TextInputType.numberWithOptions(
                        decimal: true,
                      ),
                      onChanged: (_) => setState(() => _manualSplit = true),
                    ),
                    const SizedBox(height: 10),
                    TextField(
                      controller: _cardCtrl,
                      decoration: const InputDecoration(
                        labelText: 'Card ₹',
                        isDense: true,
                      ),
                      keyboardType: const TextInputType.numberWithOptions(
                        decimal: true,
                      ),
                      onChanged: (_) => setState(() => _manualSplit = true),
                    ),
                    const SizedBox(height: 12),
                    Container(
                      padding: const EdgeInsets.all(10),
                      decoration: BoxDecoration(
                        color: diff.abs() <= 1.00
                            ? AppTheme.statusSuccess.withValues(alpha: 0.08)
                            : AppTheme.statusWarning.withValues(alpha: 0.10),
                        borderRadius: BorderRadius.circular(8),
                      ),
                      child: Row(
                        mainAxisAlignment: MainAxisAlignment.spaceBetween,
                        children: [
                          Text(
                            'Paid: ${formatInr(paidTotal)}',
                            style: AppTheme.tabularNumber,
                          ),
                          Text(
                            'Diff: ${formatInr(diff)}',
                            style: AppTheme.tabularNumber.copyWith(
                              fontWeight: FontWeight.w700,
                              color: diff.abs() <= 1.00
                                  ? AppTheme.statusSuccess
                                  : AppTheme.statusWarning,
                            ),
                          ),
                        ],
                      ),
                    ),
                    const SizedBox(height: 14),
                    ShortcutTooltip.fromId(
                      shortcutId: 'pos.checkout',
                      fallbackLabel: 'Complete & Print 80mm Receipt',
                      child: ElevatedButton.icon(
                        onPressed:
                            (_busy ||
                                activeShift == null ||
                                _cart.isEmpty ||
                                zeroWarehouses)
                            ? null
                            : _completeCheckout,
                        icon: const Icon(
                          PhosphorIconsRegular.printer,
                          size: 18,
                        ),
                        label: const Text('Complete & Print 80mm Receipt'),
                      ),
                    ),
                  ],
                ),
              ),
            );

            if (wide) {
              return Row(
                crossAxisAlignment: CrossAxisAlignment.start,
                children: [
                  Expanded(flex: 7, child: leftPanel),
                  const SizedBox(width: 16),
                  Expanded(flex: 4, child: paymentPanel),
                ],
              );
            }
            return Column(
              crossAxisAlignment: CrossAxisAlignment.stretch,
              children: [leftPanel, const SizedBox(height: 16), paymentPanel],
            );
          },
        ),
      ],
    );
  }

  Widget _shiftMetric(String label, double value, {bool highlight = false}) {
    return Column(
      crossAxisAlignment: CrossAxisAlignment.start,
      mainAxisSize: MainAxisSize.min,
      children: [
        Text(
          label,
          style: const TextStyle(fontSize: 11, color: AppTheme.textMuted),
        ),
        Text(
          formatInr(value),
          style: AppTheme.tabularNumber.copyWith(
            fontWeight: FontWeight.w700,
            color: highlight ? AppTheme.primaryBlue : AppTheme.textPrimary,
          ),
        ),
      ],
    );
  }
}

Widget _buildZRow(String label, String value, {bool bold = false}) {
  return Padding(
    padding: const EdgeInsets.symmetric(vertical: 3),
    child: Row(
      mainAxisAlignment: MainAxisAlignment.spaceBetween,
      children: [
        Text(label, style: const TextStyle(color: AppTheme.textSecondary)),
        Text(
          value,
          style: AppTheme.tabularNumber.copyWith(
            fontWeight: bold ? FontWeight.w700 : FontWeight.w500,
            color: AppTheme.textPrimary,
          ),
        ),
      ],
    ),
  );
}

class _CloseShiftDialog extends StatefulWidget {
  const _CloseShiftDialog({
    required this.activeShift,
    required this.onCloseShift,
  });

  final PosShiftDto activeShift;
  final Future<PosShiftDto> Function({
    required double actualCash,
    required String notes,
  })
  onCloseShift;

  @override
  State<_CloseShiftDialog> createState() => _CloseShiftDialogState();
}

class _CloseShiftDialogState extends State<_CloseShiftDialog> {
  final _formKey = GlobalKey<FormState>();
  late final TextEditingController _actualCtrl;
  final _notesCtrl = TextEditingController();

  @override
  void initState() {
    super.initState();
    _actualCtrl = TextEditingController(
      text: widget.activeShift.expectedCash.toStringAsFixed(2),
    );
  }

  @override
  void dispose() {
    _actualCtrl.dispose();
    _notesCtrl.dispose();
    super.dispose();
  }

  @override
  Widget build(BuildContext context) {
    final activeShift = widget.activeShift;
    final actual = double.tryParse(_actualCtrl.text.trim()) ?? 0;
    final variance = ((actual - activeShift.expectedCash) * 100).round() / 100;
    return AlertDialog(
      title: const Row(
        children: [
          Icon(
            PhosphorIconsRegular.cashRegister,
            color: AppTheme.primaryBlue,
            size: 22,
          ),
          SizedBox(width: 8),
          Text('Close Shift & Z-Report'),
        ],
      ),
      content: SizedBox(
        width: 440,
        child: Form(
          key: _formKey,
          child: Column(
            mainAxisSize: MainAxisSize.min,
            crossAxisAlignment: CrossAxisAlignment.stretch,
            children: [
              _buildZRow('Cashier', activeShift.cashierUserName),
              _buildZRow('Bills Processed', '${activeShift.totalSalesCount}'),
              _buildZRow('Opening Cash', formatInr(activeShift.openingCash)),
              _buildZRow('Cash Sales', formatInr(activeShift.cashSalesTotal)),
              _buildZRow('UPI Sales', formatInr(activeShift.upiSalesTotal)),
              _buildZRow('Card Sales', formatInr(activeShift.cardSalesTotal)),
              const Divider(),
              _buildZRow(
                'Expected Drawer Cash',
                formatInr(activeShift.expectedCash),
                bold: true,
              ),
              const SizedBox(height: 12),
              TextFormField(
                controller: _actualCtrl,
                decoration: const InputDecoration(
                  labelText: 'Actual Cash in Drawer (₹)',
                ),
                keyboardType: const TextInputType.numberWithOptions(
                  decimal: true,
                ),
                validator: (value) {
                  final parsed = double.tryParse((value ?? '').trim());
                  if (parsed == null || parsed < 0) {
                    return 'Enter a valid non-negative cash amount';
                  }
                  return null;
                },
                onChanged: (_) => setState(() {}),
              ),
              const SizedBox(height: 10),
              Container(
                padding: const EdgeInsets.all(10),
                decoration: BoxDecoration(
                  color: variance == 0
                      ? AppTheme.statusSuccess.withValues(alpha: 0.08)
                      : AppTheme.statusWarning.withValues(alpha: 0.10),
                  borderRadius: BorderRadius.circular(8),
                ),
                child: Text(
                  'Cash Variance: ${variance >= 0 ? '+${formatInr(variance)}' : formatInr(variance)}'
                  '${variance == 0
                      ? ' (Matched)'
                      : variance < 0
                      ? ' (Short)'
                      : ' (Excess)'}',
                  style: AppTheme.tabularNumber.copyWith(
                    fontWeight: FontWeight.w600,
                    color: variance == 0
                        ? AppTheme.statusSuccess
                        : AppTheme.statusWarning,
                  ),
                ),
              ),
              const SizedBox(height: 10),
              TextField(
                controller: _notesCtrl,
                decoration: const InputDecoration(
                  labelText: 'Closing Notes (optional)',
                ),
              ),
            ],
          ),
        ),
      ),
      actions: [
        TextButton(
          onPressed: () => Navigator.of(context).pop(),
          child: const Text('Cancel'),
        ),
        ElevatedButton(
          style: ElevatedButton.styleFrom(minimumSize: const Size(150, 42)),
          onPressed: () async {
            if (!(_formKey.currentState?.validate() ?? false)) return;
            final val = double.tryParse(_actualCtrl.text.trim());
            if (val == null || val < 0) return;
            try {
              final res = await widget.onCloseShift(
                actualCash: val,
                notes: _notesCtrl.text.trim(),
              );
              if (context.mounted) Navigator.of(context).pop(res);
            } catch (e) {
              if (context.mounted) {
                ScaffoldMessenger.of(context).showSnackBar(
                  SnackBar(
                    backgroundColor: AppTheme.statusError,
                    content: Text(
                      toApiException(
                        e,
                        fallback: 'Close shift failed.',
                      ).message,
                    ),
                  ),
                );
              }
            }
          },
          child: const Text('Confirm Close Shift'),
        ),
      ],
    );
  }
}
