import 'dart:math' as math;
import 'package:flutter/services.dart';
import 'package:flutter_riverpod/flutter_riverpod.dart';
import 'package:material_ui/material_ui.dart';
import 'package:printing/printing.dart';
import '../../../app/theme/theme.dart';
import '../../../core/widgets/confirm_discard_dialog.dart';
import '../../../core/widgets/list_action_toolbar.dart';
import '../../../core/widgets/searchable_entity_dropdown.dart';
import '../../../core/widgets/smart_date_field.dart';
import '../../../core/widgets/table_date_range_bar.dart';
import '../../../core/widgets/warehouse_guard_banner.dart';
import '../../../core/shortcuts/app_shortcuts.dart';
import '../../../core/shortcuts/keyboard_list_navigator.dart';
import '../../../core/shortcuts/type_to_find_controller.dart';
import '../../../core/utils/table_sort_helper.dart';
import '../../auth/presentation/auth_notifier.dart';
import '../../company/presentation/company_master_controller.dart';
import '../../dashboard/presentation/dashboard_controller.dart';
import '../../inventory/domain/inventory_models.dart';
import '../../inventory/presentation/inventory_providers.dart';
import '../../parties/domain/party_models.dart';
import '../../parties/presentation/party_providers.dart';
import '../../parties/presentation/quick_add_account_dialog.dart';
import '../../parties/presentation/widgets/party_closing_balance_chip.dart';
import '../../printing/services/order_pdf_service.dart';
import '../../sales/presentation/invoice_providers.dart';
import '../data/order_repository.dart';
import '../domain/order_models.dart';
import 'order_providers.dart';

class TradeOrdersTab extends ConsumerStatefulWidget {
  const TradeOrdersTab({super.key, required this.isPurchase});

  final bool isPurchase;

  @override
  ConsumerState<TradeOrdersTab> createState() => _TradeOrdersTabState();
}

class _TradeOrdersTabState extends ConsumerState<TradeOrdersTab> {
  final _nav = KeyboardListNavigationController();
  final _typeToFind = TypeToFindController();
  String _typeFilter = 'All';
  DateTime? _fromDate;
  bool _mutating = false;
  DateTime? _toDate;
  int _sortColumnIndex = 2;
  bool _sortAscending = false;

  List<TradeOrderDto> _lastFiltered = const [];

  @override
  void initState() {
    super.initState();
    HardwareKeyboard.instance.addHandler(_onHardwareKeyEvent);
  }

  @override
  void dispose() {
    HardwareKeyboard.instance.removeHandler(_onHardwareKeyEvent);
    _typeToFind.dispose();
    _nav.dispose();
    super.dispose();
  }

  bool _onHardwareKeyEvent(KeyEvent event) {
    if (!mounted || event is! KeyDownEvent) return false;
    final route = ModalRoute.of(context);
    if (route != null && !route.isCurrent) return false;

    final key = event.logicalKey;
    final ctrl = isPrimaryModifierPressed();
    final alt = isAltPressed();
    final typing = isTextInputFocused();

    if (key == LogicalKeyboardKey.insert && !ctrl && !alt) {
      _openCreateDialog();
      return true;
    }

    if (_typeToFind.handleKeyEvent<TradeOrderDto>(
      event,
      items: _lastFiltered,
      candidates: (o) => [o.orderNo, o.partyName, o.orderTypeLabel],
      nav: _nav,
      onStateChanged: () {
        if (mounted) setState(() {});
      },
    )) {
      return true;
    }

    if (_nav.handleKeyEvent(
      event,
      itemCount: _lastFiltered.length,
      onStateChanged: () {
        if (mounted) setState(() {});
      },
      onOpenOrSelect: isActionButtonFocused()
          ? null
          : (idx) {
              final sel = _lastFiltered[idx];
              if (!sel.isCancelled && sel.status != 'Converted') {
                _openEditDialog(sel);
              }
            },
      onEdit: (idx) {
        final sel = _lastFiltered[idx];
        if (!sel.isCancelled && sel.status != 'Converted') {
          _openEditDialog(sel);
        }
      },
    )) {
      return true;
    }

    if (!typing && !ctrl && !alt && _lastFiltered.isNotEmpty) {
      final idx = _nav.clampedIndex(_lastFiltered.length);
      final sel = _lastFiltered[idx];
      if (key == LogicalKeyboardKey.delete &&
          !sel.isCancelled &&
          sel.status != 'Converted') {
        _cancelOrder(sel);
        return true;
      }
    }
    return false;
  }

  List<String> get _allowedOrderTypes => widget.isPurchase
      ? const ['PurchaseOrder', 'GRN']
      : const ['Quotation', 'SalesOrder', 'DeliveryChallan'];

  List<(String, String)> get _filterChipOptions => widget.isPurchase
      ? const [
          ('All', 'All'),
          ('PurchaseOrder', 'Purchase Order'),
          ('GRN', 'GRN'),
        ]
      : const [
          ('All', 'All'),
          ('Quotation', 'Quotation'),
          ('SalesOrder', 'Sales Order'),
          ('DeliveryChallan', 'Delivery Challan'),
        ];

  void _refresh() {
    ref.invalidate(tradeOrdersProvider(false));
  }

  Future<void> _openCreateDialog() async {
    final saved = await showDialog<bool>(
      context: context,
      useSafeArea: false,
      builder: (ctx) => _TradeOrderFormDialog(isPurchase: widget.isPurchase),
    );
    if (saved == true && mounted) {
      _refresh();
    }
  }

  Future<void> _openEditDialog(TradeOrderDto order) async {
    if (order.isCancelled || order.status == 'Converted') return;
    final saved = await showDialog<bool>(
      context: context,
      useSafeArea: false,
      builder: (ctx) => _TradeOrderFormDialog(
        isPurchase: widget.isPurchase,
        existingOrder: order,
      ),
    );
    if (saved == true && mounted) {
      _refresh();
    }
  }

  Future<void> _printOrder(TradeOrderDto order) async {
    final comp = ref.read(companyMasterControllerProvider).company;
    final companyName = comp?.companyName ??
        ref.read(authNotifierProvider).activeContext?.company.companyName ??
        'CheckBook ERP';
    final parties = ref.read(partiesListProvider).asData?.value ?? <PartyDto>[];
    final party = parties.where((p) => p.id == order.partyId).firstOrNull;

    await Printing.layoutPdf(
      name: '${order.orderNo}.pdf',
      onLayout: (_) => buildOrderPdf(
        order: order,
        companyName: companyName,
        companyGstin: comp?.gstNo,
        companyAddress: comp?.address,
        party: party,
      ),
    );
  }

  Future<void> _cancelOrder(TradeOrderDto order) async {
    if (_mutating || order.isCancelled || order.status == 'Converted') return;
    final confirmed = await showDialog<bool>(
      context: context,
      builder: (ctx) => AlertDialog(
        title: const Text('Cancel Order'),
        content: Text('Cancel ${order.orderTypeLabel} ${order.orderNo}?'),
        actions: [
          TextButton(
            onPressed: () => Navigator.of(ctx).pop(false),
            child: const Text('No'),
          ),
          ElevatedButton(
            style: ElevatedButton.styleFrom(
              backgroundColor: AppTheme.statusError,
              minimumSize: const Size(0, 42),
            ),
            onPressed: () => Navigator.of(ctx).pop(true),
            child: const Text('Cancel Order'),
          ),
        ],
      ),
    );
    if (!mounted || confirmed != true) return;

    setState(() => _mutating = true);
    try {
      await ref.read(orderRepositoryProvider).cancelOrder(order.id);
      if (!mounted) return;
      ScaffoldMessenger.of(context).showSnackBar(
        SnackBar(content: Text('${order.orderNo} cancelled.')),
      );
      _refresh();
    } catch (e) {
      if (!mounted) return;
      ScaffoldMessenger.of(context).showSnackBar(
        SnackBar(
          backgroundColor: AppTheme.statusError,
          content: Text('Cancel failed: $e'),
        ),
      );
    } finally {
      if (mounted) setState(() => _mutating = false);
    }
  }

  Future<void> _convertOrderToInvoice(TradeOrderDto order) async {
    if (_mutating || order.isCancelled || order.status == 'Converted') return;
    String paymentMode = 'Credit';
    final confirmed = await showDialog<bool>(
      context: context,
      builder: (ctx) => StatefulBuilder(
        builder: (ctx, setDlg) => AlertDialog(
          title: Text(widget.isPurchase
              ? 'Convert to Purchase Bill'
              : 'Convert to Sales Invoice'),
          content: SizedBox(
            width: 420,
            child: Column(
              mainAxisSize: MainAxisSize.min,
              crossAxisAlignment: CrossAxisAlignment.start,
              children: [
                Text(
                  'Convert ${order.orderTypeLabel} ${order.orderNo} (${order.partyName}, ₹${order.netAmount.toStringAsFixed(2)}) into a posted ${widget.isPurchase ? 'Purchase Bill' : 'Sales Invoice'}?',
                ),
                const SizedBox(height: 14),
                DropdownButtonFormField<String>(
                  initialValue: paymentMode,
                  decoration: const InputDecoration(labelText: 'Payment Mode'),
                  items: const [
                    DropdownMenuItem(value: 'Credit', child: Text('Credit')),
                    DropdownMenuItem(value: 'Cash', child: Text('Cash')),
                  ],
                  onChanged: (v) =>
                      setDlg(() => paymentMode = v ?? paymentMode),
                ),
              ],
            ),
          ),
          actions: [
            ExcludeFocus(
              child: TextButton(
                onPressed: () => Navigator.of(ctx).pop(false),
                child: const Text('Cancel'),
              ),
            ),
            ElevatedButton.icon(
              style: ElevatedButton.styleFrom(
                minimumSize: const Size(0, 42),
              ),
              onPressed: () => Navigator.of(ctx).pop(true),
              icon: const Icon(Icons.transform_outlined, size: 18),
              label: Text(widget.isPurchase
                  ? 'Convert to Purchase Bill'
                  : 'Convert to Invoice'),
            ),
          ],
        ),
      ),
    );
    if (confirmed != true || !mounted) return;

    bool allowNeg = false;
    if (!widget.isPurchase) {
      final products =
          ref.read(productsListProvider).asData?.value ?? <ProductDto>[];
      final prodMap = {for (final p in products) p.id: p};
      final shortItems = order.items.where((it) {
        final p = prodMap[it.productId];
        return p != null &&
            p.isStockItem &&
            p.currentStock < (it.quantity + it.freeQuantity);
      }).toList();

      if (shortItems.isNotEmpty) {
        final proceedNeg = await showDialog<bool>(
          context: context,
          builder: (ctx) => AlertDialog(
            title: const Row(
              children: [
                Icon(Icons.warning_amber_rounded, color: AppTheme.statusWarning),
                SizedBox(width: 8),
                Text('Negative Stock Warning'),
              ],
            ),
            content: Text(
              '${shortItems.length} item(s) in ${order.orderNo} do not have enough stock and will go negative if converted.',
            ),
            actions: [
              ExcludeFocus(
                child: TextButton(
                  onPressed: () => Navigator.of(ctx).pop(false),
                  child: const Text('Cancel'),
                ),
              ),
              ElevatedButton(
                style: ElevatedButton.styleFrom(
                  backgroundColor: AppTheme.statusWarning,
                  minimumSize: const Size(0, 42),
                ),
                onPressed: () => Navigator.of(ctx).pop(true),
                child: const Text('Allow & Save Anyway'),
              ),
            ],
          ),
        );
        if (proceedNeg != true || !mounted) return;
        allowNeg = true;
      }
    }

    setState(() => _mutating = true);
    try {
      final res = await ref.read(orderRepositoryProvider).convertToInvoice(
            order.id,
            allowNegativeStock: allowNeg,
            invoiceDate: DateTime.now(),
            paymentMode: paymentMode,
          );
      if (!mounted) return;
      ref.invalidate(tradeOrdersProvider(false));
      invalidateAllInvoiceProviders(ref);
      ref.invalidate(productsListProvider);
      ref.invalidate(dashboardInitProvider);
      ref.invalidate(dashboardWidgetsProvider);
      ScaffoldMessenger.of(context).showSnackBar(
        SnackBar(
          backgroundColor: AppTheme.statusSuccess,
          content: Text(
            'Converted ${order.orderNo} to ${res.invoiceNo.isEmpty ? 'Invoice #${res.invoiceId}' : res.invoiceNo}.',
          ),
        ),
      );
    } catch (e) {
      if (!mounted) return;
      ScaffoldMessenger.of(context).showSnackBar(
        SnackBar(
          backgroundColor: AppTheme.statusError,
          content: Text('Conversion failed: $e'),
        ),
      );
    } finally {
      if (mounted) setState(() => _mutating = false);
    }
  }

  Color _statusColor(String status, bool isCancelled) {
    if (isCancelled || status == 'Cancelled') return AppTheme.statusError;
    return switch (status) {
      'Converted' => AppTheme.statusSuccess,
      'Confirmed' => AppTheme.primaryBlue,
      _ => AppTheme.statusWarning,
    };
  }

  @override
  Widget build(BuildContext context) {
    final ordersAsync = ref.watch(tradeOrdersProvider(false));
    final allOrders = ordersAsync.asData?.value ?? const <TradeOrderDto>[];

    final rawFiltered = allOrders.where((o) {
      if (!_allowedOrderTypes.contains(o.orderType)) return false;
      if (_typeFilter != 'All' && o.orderType != _typeFilter) return false;
      if (o.isCancelled) return false;
      return TableDateRangeBar.matchesRange(o.orderDate, _fromDate, _toDate);
    });

    final filtered = TableSortHelper.sortedList<TradeOrderDto>(
      rawFiltered,
      ascending: _sortAscending,
      compare: (a, b) => switch (_sortColumnIndex) {
        0 => TableSortHelper.compareStrings(a.orderNo, b.orderNo),
        1 => TableSortHelper.compareStrings(
            a.orderTypeLabel, b.orderTypeLabel),
        2 => TableSortHelper.compareDates(a.orderDate, b.orderDate),
        3 => TableSortHelper.compareStrings(a.partyName, b.partyName),
        4 => TableSortHelper.compareNums(a.items.length, b.items.length),
        5 => TableSortHelper.compareNums(a.netAmount, b.netAmount),
        6 => TableSortHelper.compareStrings(a.status, b.status),
        _ => TableSortHelper.compareDates(a.orderDate, b.orderDate),
      },
    );
    _lastFiltered = filtered;

    final selectedOrder = filtered.isNotEmpty
        ? filtered[_nav.clampedIndex(filtered.length)]
        : null;
    final selectedCanModify = selectedOrder != null &&
        !selectedOrder.isCancelled &&
        selectedOrder.status != 'Converted';

    void onSort(int col, bool asc) {
      setState(() {
        _sortColumnIndex = col;
        _sortAscending = asc;
        _nav.reset();
      });
    }

    return Column(
        crossAxisAlignment: CrossAxisAlignment.start,
        children: [
          Wrap(
            spacing: 12,
            runSpacing: 8,
            alignment: WrapAlignment.spaceBetween,
            crossAxisAlignment: WrapCrossAlignment.center,
            children: [
              Wrap(
                spacing: 8,
                runSpacing: 6,
                children: _filterChipOptions.map((opt) {
                  return FilterChip(
                    label: Text(opt.$2),
                    selected: _typeFilter == opt.$1,
                    onSelected: (_) => setState(() {
                      _typeFilter = opt.$1;
                      _nav.reset();
                    }),
                  );
                }).toList(),
              ),
              Row(
                mainAxisSize: MainAxisSize.min,
                children: [
                  ShortcutTooltip.fromId(
                    shortcutId: 'list.refresh',
                    fallbackLabel: 'Refresh',
                    child: OutlinedButton.icon(
                      onPressed: _refresh,
                      icon: const Icon(Icons.refresh, size: 16),
                      label: const Text('Refresh'),
                    ),
                  ),
                  const SizedBox(width: 8),
                  ShortcutTooltip.fromId(
                    shortcutId: 'list.new',
                    fallbackLabel: widget.isPurchase
                        ? 'New PO / GRN'
                        : 'New Quote / Order',
                    child: ElevatedButton.icon(
                      style: ElevatedButton.styleFrom(
                        minimumSize: const Size(0, 42),
                      ),
                      onPressed: _openCreateDialog,
                      icon: const Icon(Icons.add, size: 18),
                      label: Text(widget.isPurchase
                          ? 'New PO / GRN'
                          : 'New Quote / Order'),
                    ),
                  ),
                ],
              ),
            ],
          ),
          const SizedBox(height: 12),
          ListActionToolbar(
            selectedSummary: selectedOrder?.orderNo,
            actions: [
              ListToolbarAction(
                icon: Icons.transform_outlined,
                label: widget.isPurchase
                    ? 'Convert to Bill'
                    : 'Convert to Invoice',
                onPressed: selectedCanModify
                    ? () => _convertOrderToInvoice(selectedOrder)
                    : null,
              ),
              ListToolbarAction(
                icon: Icons.edit_outlined,
                label: 'Edit',
                tooltip: 'Edit Order (F2)',
                onPressed: selectedCanModify
                    ? () => _openEditDialog(selectedOrder)
                    : null,
              ),
              ListToolbarAction(
                icon: Icons.print_outlined,
                label: 'Print PDF',
                onPressed: selectedOrder != null
                    ? () => _printOrder(selectedOrder)
                    : null,
              ),
              ListToolbarAction(
                icon: Icons.delete_outline,
                label: 'Cancel Order',
                isDestructive: true,
                tooltip: 'Cancel Order (Del)',
                onPressed: selectedCanModify
                    ? () => _cancelOrder(selectedOrder)
                    : null,
              ),
            ],
            trailingWidgets: [
              TypeToFindChip(
                controller: _typeToFind,
                onClear: () => _typeToFind.clear(
                  onStateChanged: () {
                    if (mounted) setState(() {});
                  },
                ),
              ),
              TableDateRangeBar(
                fromDate: _fromDate,
                toDate: _toDate,
                onFromChanged: (d) => setState(() {
                  _fromDate = d;
                  _nav.reset();
                }),
                onToChanged: (d) => setState(() {
                  _toDate = d;
                  _nav.reset();
                }),
                onClear: () => setState(() {
                  _fromDate = null;
                  _toDate = null;
                  _nav.reset();
                }),
              ),
            ],
          ),
          const SizedBox(height: 14),
          ordersAsync.when(
            data: (_) {
              if (filtered.isEmpty) {
                return Card(
                  child: Padding(
                    padding: const EdgeInsets.all(40),
                    child: Center(
                      child: Text(
                        widget.isPurchase
                            ? 'No purchase orders or GRNs recorded yet.'
                            : 'No quotations, sales orders, or delivery challans yet.',
                        style: Theme.of(context).textTheme.titleMedium,
                      ),
                    ),
                  ),
                );
              }

              return Card(
                child: SingleChildScrollView(
                  scrollDirection: Axis.horizontal,
                  child: DataTable(
                    sortColumnIndex: _sortColumnIndex,
                    sortAscending: _sortAscending,
                    headingRowColor: WidgetStateProperty.all(AppTheme.bgPage),
                    dataRowColor: keyboardDataRowColor(),
                    columns: [
                      DataColumn(
                          label: const Text('Order No'), onSort: onSort),
                      DataColumn(label: const Text('Type'), onSort: onSort),
                      DataColumn(label: const Text('Date'), onSort: onSort),
                      DataColumn(
                        label: Text(widget.isPurchase ? 'Supplier' : 'Customer'),
                        onSort: onSort,
                      ),
                      DataColumn(
                          label: const Text('Items'),
                          numeric: true,
                          onSort: onSort),
                      DataColumn(
                          label: const Text('Net Amount'),
                          numeric: true,
                          onSort: onSort),
                      DataColumn(label: const Text('Status'), onSort: onSort),
                    ],
                    rows: List.generate(filtered.length, (idx) {
                      final o = filtered[idx];
                      final isSelected =
                          idx == _nav.clampedIndex(filtered.length);
                      final dateStr =
                          SmartDateParser.formatDdMmYyyy(o.orderDate);
                      final stColor = _statusColor(o.status, o.isCancelled);

                      return DataRow(
                        selected: isSelected,
                        onSelectChanged: (_) {
                          final isDouble = _nav.registerTap(
                            idx,
                            itemCount: filtered.length,
                            scroll: false,
                          );
                          setState(() {});
                          if (isDouble &&
                              !o.isCancelled &&
                              o.status != 'Converted') {
                            _openEditDialog(o);
                          }
                        },
                        cells: [
                          DataCell(
                            KeyboardRowLeadCell(
                              rowKey: _nav.keyForRow(idx),
                              isSelected: isSelected,
                              child: Text(o.orderNo,
                                  style: const TextStyle(
                                      fontWeight: FontWeight.w700)),
                            ),
                          ),
                          DataCell(Text(o.orderTypeLabel)),
                          DataCell(Text(dateStr)),
                          DataCell(Text(o.partyName)),
                          DataCell(Text('${o.items.length}')),
                          DataCell(Text(
                            '₹${o.netAmount.toStringAsFixed(2)}',
                            style: const TextStyle(fontWeight: FontWeight.w600),
                          )),
                          DataCell(Container(
                            padding: const EdgeInsets.symmetric(
                                horizontal: 8, vertical: 3),
                            decoration: BoxDecoration(
                              color: stColor.withAlpha(22),
                              borderRadius: BorderRadius.circular(12),
                              border: Border.all(color: stColor.withAlpha(90)),
                            ),
                            child: Text(
                              o.status == 'Converted' &&
                                      (o.convertedInvoiceNo ?? '').isNotEmpty
                                  ? 'Converted (${o.convertedInvoiceNo})'
                                  : o.status,
                              style: TextStyle(
                                fontSize: 11.5,
                                fontWeight: FontWeight.w700,
                                color: stColor,
                              ),
                            ),
                          )),
                        ],
                      );
                    }),
                  ),
                ),
              );
            },
            loading: () => const Card(
              child: Padding(
                padding: EdgeInsets.all(32),
                child: Center(child: CircularProgressIndicator(strokeWidth: 2)),
              ),
            ),
            error: (err, _) => Card(
              child: Padding(
                padding: const EdgeInsets.all(20),
                child: Row(
                  children: [
                    const Icon(Icons.error_outline, color: AppTheme.statusError),
                    const SizedBox(width: 12),
                    Expanded(child: Text('Failed to load orders: $err')),
                    TextButton(onPressed: _refresh, child: const Text('Retry')),
                  ],
                ),
              ),
            ),
          ),
        ],
    );
  }
}

class _DraftOrderLine {
  ProductDto? product;
  final FocusNode productFocusNode = FocusNode();
  final FocusNode qtyFocusNode = FocusNode();
  final TextEditingController searchCtrl = TextEditingController();
  final TextEditingController qtyCtrl = TextEditingController(text: '1');
  final TextEditingController freeQtyCtrl = TextEditingController(text: '0');
  final TextEditingController rateCtrl = TextEditingController(text: '0.00');
  final TextEditingController discCtrl = TextEditingController(text: '0.00');
  int? fallbackProductId;
  final TextEditingController gstCtrl = TextEditingController(text: '18');

  double get qty => double.tryParse(qtyCtrl.text.trim()) ?? 0;
  double get freeQty => double.tryParse(freeQtyCtrl.text.trim()) ?? 0;
  double get rate => double.tryParse(rateCtrl.text.trim()) ?? 0;
  double get discount => double.tryParse(discCtrl.text.trim()) ?? 0;
  double get gst => double.tryParse(gstCtrl.text.trim()) ?? 0;
  double get taxable => math.max(0.0, (qty * rate) - discount);
  double get taxAmount => taxable * (gst / 100);
  double get lineTotal => taxable + taxAmount;

  void dispose() {
    productFocusNode.dispose();
    qtyFocusNode.dispose();
    searchCtrl.dispose();
    qtyCtrl.dispose();
    freeQtyCtrl.dispose();
    rateCtrl.dispose();
    discCtrl.dispose();
    gstCtrl.dispose();
  }
}

class _TradeOrderFormDialog extends ConsumerStatefulWidget {
  const _TradeOrderFormDialog({
    required this.isPurchase,
    this.existingOrder,
  });

  final bool isPurchase;
  final TradeOrderDto? existingOrder;

  @override
  ConsumerState<_TradeOrderFormDialog> createState() =>
      _TradeOrderFormDialogState();
}

class _TradeOrderFormDialogState extends ConsumerState<_TradeOrderFormDialog> {
  final _formKey = GlobalKey<FormState>();
  final _notesCtrl = TextEditingController();
  late String _orderType;
  String _status = 'Draft';
  DateTime _orderDate = DateTime.now();
  DateTime? _validUntilDate;
  int? _partyId;
  int? _warehouseId;
  final List<_DraftOrderLine> _lines = [_DraftOrderLine()];
  final List<PartyDto> _quickAddedParties = [];
  bool _saving = false;
  bool _isDirty = false;

  Future<void> _quickAddParty() async {
    final res = await showQuickAddAccountDialog(
      context,
      defaultAccountGroup:
          widget.isPurchase ? 'Sundry Creditors' : 'Sundry Debtors',
      title: widget.isPurchase ? 'Quick Add Supplier' : 'Quick Add Customer',
    );
    if (res == null || !mounted) return;
    setState(() {
      _quickAddedParties.removeWhere((p) => p.id == res.party.id);
      _quickAddedParties.add(res.party);
      _partyId = res.party.id;
    });
    _markDirty();
  }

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
    final e = widget.existingOrder;
    if (e != null) {
      _orderType = e.orderType;
      _status = e.status == 'Confirmed' ? 'Confirmed' : 'Draft';
      _orderDate = e.orderDate;
      _validUntilDate = e.validUntilDate;
      _partyId = e.partyId;
      _warehouseId = e.warehouseId;
      _notesCtrl.text = e.notes;
      _lines.clear();
      final products =
          ref.read(productsListProvider).asData?.value ?? <ProductDto>[];
      for (final it in e.items) {
        final l = _DraftOrderLine();
        l.product = products.where((p) => p.id == it.productId).firstOrNull;
        l.fallbackProductId = it.productId;
        l.searchCtrl.text = it.productName;
        l.qtyCtrl.text = it.quantity.toString();
        l.freeQtyCtrl.text = it.freeQuantity.toString();
        l.rateCtrl.text = it.rate.toStringAsFixed(2);
        l.discCtrl.text = it.discount.toStringAsFixed(2);
        l.gstCtrl.text = it.gstPercent.toStringAsFixed(0);
        _lines.add(l);
      }
      if (_lines.isEmpty) _lines.add(_DraftOrderLine());
    } else {
      _orderType = widget.isPurchase ? 'PurchaseOrder' : 'Quotation';
      _validUntilDate = DateTime.now().add(const Duration(days: 15));
    }
  }

  @override
  void dispose() {
    _notesCtrl.dispose();
    for (final l in _lines) {
      l.dispose();
    }
    super.dispose();
  }

  double get _netTotal => _lines.fold(0, (s, l) => s + l.lineTotal);

  Future<void> _save() async {
    if (_saving || !_formKey.currentState!.validate()) return;
    if (_partyId == null) {
      ScaffoldMessenger.of(context).showSnackBar(
        SnackBar(
          backgroundColor: AppTheme.statusError,
          content: Text(
              'Please select a ${widget.isPurchase ? 'Supplier' : 'Customer'}.'),
        ),
      );
      return;
    }
    final missingProduct = _lines.any((l) =>
        (l.product == null && l.fallbackProductId == null) &&
        (l.qty > 0 || l.searchCtrl.text.trim().isNotEmpty));
    if (missingProduct) {
      ScaffoldMessenger.of(context).showSnackBar(
        const SnackBar(
          backgroundColor: AppTheme.statusError,
          content: Text('Please select a valid product for every line item.'),
        ),
      );
      return;
    }
    final validLines = _lines
        .where((l) => (l.product != null || l.fallbackProductId != null) && l.qty > 0)
        .toList();
    if (validLines.isEmpty) {
      ScaffoldMessenger.of(context).showSnackBar(
        const SnackBar(
          backgroundColor: AppTheme.statusError,
          content: Text('Add at least one product line item.'),
        ),
      );
      return;
    }

    if (ref.read(hasZeroActiveWarehousesProvider)) {
      ScaffoldMessenger.of(context).showSnackBar(
        const SnackBar(
          backgroundColor: AppTheme.statusError,
          content: Text(
              'No active warehouse found. Create or activate at least one warehouse first.'),
        ),
      );
      return;
    }

    setState(() => _saving = true);
    final fyRaw = ref.read(authNotifierProvider).activeContext?.financialYear;
    final fyId = (fyRaw?['id'] as num?)?.toInt() ?? 1;

    final dto = TradeOrderCreateUpdateDto(
      financialYearId: fyId,
      orderType: _orderType,
      orderDate: _orderDate,
      validUntilDate: _validUntilDate,
      partyId: _partyId!,
      warehouseId: _warehouseId,
      status: _status,
      notes: _notesCtrl.text.trim(),
      items: validLines
          .map((l) => TradeOrderItemCreateDto(
                productId: (l.product?.id ?? l.fallbackProductId)!,
                quantity: l.qty,
                freeQuantity: l.freeQty,
                rate: l.rate,
                discount: l.discount,
                gstPercent: l.gst,
              ))
          .toList(),
    );

    try {
      final repo = ref.read(orderRepositoryProvider);
      if (widget.existingOrder != null) {
        await repo.updateOrder(widget.existingOrder!.id, dto);
      } else {
        await repo.createOrder(dto);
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

  void _handleEscape() {
    final focusedQtyLine =
        _lines.where((l) => l.qtyFocusNode.hasFocus).firstOrNull;
    if (focusedQtyLine != null) {
      focusedQtyLine.productFocusNode.requestFocus();
      WidgetsBinding.instance.addPostFrameCallback((_) {
        if (!mounted) return;
        final len = focusedQtyLine.searchCtrl.text.length;
        if (len > 0) {
          focusedQtyLine.searchCtrl.selection = TextSelection(
            baseOffset: 0,
            extentOffset: len,
          );
        }
      });
      return;
    }
    final focusedProductLine = _lines
        .where((l) => l.productFocusNode.hasFocus && l.product != null)
        .firstOrNull;
    if (focusedProductLine != null) {
      setState(() {
        focusedProductLine.product = null;
        focusedProductLine.searchCtrl.clear();
        focusedProductLine.rateCtrl.text = '0.00';
      });
      focusedProductLine.productFocusNode.requestFocus();
      _markDirty();
      return;
    }
    _requestClose();
  }

  @override
  Widget build(BuildContext context) {
    final allParties =
        ref.watch(partiesListProvider).asData?.value ?? <PartyDto>[];
    final baseParties = allParties.where((p) {
      final t = p.partyType.toLowerCase();
      return widget.isPurchase
          ? (t == 'supplier' || t == 'both')
          : (t == 'customer' || t == 'both');
    }).toList();
    final parties = [
      ...baseParties,
      for (final p in _quickAddedParties)
        if (!baseParties.any((b) => b.id == p.id)) p,
    ];
    final products =
        ref.watch(productsListProvider).asData?.value ?? <ProductDto>[];
    final warehouses =
        ref.watch(warehousesListProvider).asData?.value ?? <WarehouseDto>[];
    final showWarehouseSelector =
        ref.watch(shouldShowWarehouseSelectorProvider);
    final singleWarehouse = ref.watch(defaultSingleWarehouseProvider);
    final zeroWarehouses = ref.watch(hasZeroActiveWarehousesProvider);
    if (singleWarehouse != null && _warehouseId != singleWarehouse.id) {
      WidgetsBinding.instance.addPostFrameCallback((_) {
        if (mounted) {
          setState(() => _warehouseId = singleWarehouse.id);
        }
      });
    } else if (_warehouseId == null && warehouses.isNotEmpty) {
      final firstActive =
          warehouses.where((w) => w.isActive).firstOrNull ?? warehouses.first;
      WidgetsBinding.instance.addPostFrameCallback((_) {
        if (mounted && _warehouseId == null) {
          setState(() => _warehouseId = firstActive.id);
        }
      });
    }

    final typeItems = widget.isPurchase
        ? const [
            DropdownMenuItem(
                value: 'PurchaseOrder', child: Text('Purchase Order (PO)')),
            DropdownMenuItem(value: 'GRN', child: Text('Goods Receipt (GRN)')),
          ]
        : const [
            DropdownMenuItem(value: 'Quotation', child: Text('Quotation')),
            DropdownMenuItem(value: 'SalesOrder', child: Text('Sales Order')),
            DropdownMenuItem(
                value: 'DeliveryChallan', child: Text('Delivery Challan')),
          ];

    return PopScope(
      canPop: !_isDirty && !_saving,
      onPopInvokedWithResult: (didPop, _) {
        if (!didPop) {
          _requestClose();
        }
      },
      child: Dialog.fullscreen(
      child: CallbackShortcuts(
        bindings: <ShortcutActivator, VoidCallback>{
          const SingleActivator(LogicalKeyboardKey.escape): _handleEscape,
          const SingleActivator(LogicalKeyboardKey.enter, control: true):
              _save,
          const SingleActivator(LogicalKeyboardKey.enter, meta: true): _save,
          const SingleActivator(LogicalKeyboardKey.keyS, control: true): _save,
          const SingleActivator(LogicalKeyboardKey.keyS, meta: true): _save,
        },
        child: Scaffold(
          backgroundColor: AppTheme.bgPage,
          appBar: AppBar(
            leading: ExcludeFocus(
              child: CloseButton(
                onPressed: _saving ? null : _requestClose,
              ),
            ),
            title: Text(widget.existingOrder != null
                ? 'Edit ${widget.existingOrder!.orderNo}'
                : (widget.isPurchase
                    ? 'New Purchase Order / GRN'
                    : 'New Quotation / Order / Challan')),
            actions: [
              ElevatedButton.icon(
                style: ElevatedButton.styleFrom(
                  minimumSize: const Size(0, 40),
                ),
                onPressed: (_saving || zeroWarehouses) ? null : _save,
                icon: const Icon(Icons.save_outlined, size: 18),
                label: const Text('Save Order'),
              ),
              const SizedBox(width: 12),
            ],
          ),
          body: FocusTraversalGroup(
            policy: WidgetOrderTraversalPolicy(),
            child: Form(
              key: _formKey,
              onChanged: _markDirty,
              child: SingleChildScrollView(
                padding: const EdgeInsets.all(20),
                child: Column(
                  crossAxisAlignment: CrossAxisAlignment.start,
                  children: [
                    if (zeroWarehouses) ...[
                      const WarehouseMissingWarningBanner(),
                      const SizedBox(height: 12),
                    ],
                    Card(
                      child: Padding(
                        padding: const EdgeInsets.all(16),
                        child: Wrap(
                          spacing: 12,
                          runSpacing: 12,
                          children: [
                            SizedBox(
                              width: 220,
                              child: DropdownButtonFormField<String>(
                                isExpanded: true,
                                autofocus: true,
                                initialValue: _orderType,
                            decoration:
                                const InputDecoration(labelText: 'Order Type'),
                            items: typeItems,
                            onChanged: (v) =>
                                setState(() => _orderType = v ?? _orderType),
                          ),
                        ),
                        SizedBox(
                          width: 280,
                          child: Column(
                            crossAxisAlignment: CrossAxisAlignment.start,
                            mainAxisSize: MainAxisSize.min,
                            children: [
                              SearchableDropdownField<PartyDto>(
                                items: parties,
                                value: parties
                                    .where((p) => p.id == _partyId)
                                    .firstOrNull,
                                label: widget.isPurchase
                                    ? 'Supplier *'
                                    : 'Customer *',
                                hintText: 'Search party...',
                                labelBuilder: (p) => p.partyName,
                                subtitleBuilder: (p) =>
                                    p.mobileNo.isNotEmpty ? p.mobileNo : p.area,
                                onAddNew: _quickAddParty,
                                addNewLabel: widget.isPurchase
                                    ? '+ Quick Add Supplier (Alt+C)'
                                    : '+ Quick Add Customer (Alt+C)',
                                quickAddTooltip: widget.isPurchase
                                    ? 'Quick Add Supplier (Alt+C)'
                                    : 'Quick Add Customer (Alt+C)',
                                onChanged: (p) {
                                  setState(() => _partyId = p?.id);
                                  _markDirty();
                                },
                              ),
                              if (_partyId != null)
                                PartyClosingBalanceChip(
                                  partyId: _partyId,
                                  compact: true,
                                  margin: const EdgeInsets.only(top: 6),
                                ),
                            ],
                          ),
                        ),
                        if (showWarehouseSelector)
                          SizedBox(
                            width: 190,
                            child: DropdownButtonFormField<int>(
                              isExpanded: true,
                              initialValue: _warehouseId,
                              decoration:
                                  const InputDecoration(labelText: 'Warehouse'),
                              items: warehouses
                                  .where((w) => w.isActive || w.id == _warehouseId)
                                  .map((w) => DropdownMenuItem(
                                      value: w.id, child: Text(w.warehouseName)))
                                  .toList(),
                              onChanged: (v) =>
                                  setState(() => _warehouseId = v),
                            ),
                          ),
                        SizedBox(
                          width: 170,
                          child: SmartDateField(
                            label: 'Order Date',
                            value: _orderDate,
                            firstDate: DateTime(2020),
                            lastDate: DateTime(2035),
                            onChanged: (d) {
                              if (d != null) {
                                setState(() => _orderDate = d);
                                _markDirty();
                              }
                            },
                          ),
                        ),
                        SizedBox(
                          width: 170,
                          child: SmartDateField(
                            label: 'Valid Until',
                            allowEmpty: true,
                            value: _validUntilDate,
                            firstDate: DateTime(2020),
                            lastDate: DateTime(2035),
                            onChanged: (d) {
                              setState(() => _validUntilDate = d);
                              _markDirty();
                            },
                          ),
                        ),
                        SizedBox(
                          width: 160,
                          child: DropdownButtonFormField<String>(
                            isExpanded: true,
                            initialValue: _status,
                            decoration:
                                const InputDecoration(labelText: 'Status'),
                            items: const [
                              DropdownMenuItem(
                                  value: 'Draft', child: Text('Draft')),
                              DropdownMenuItem(
                                  value: 'Confirmed', child: Text('Confirmed')),
                            ],
                            onChanged: (v) =>
                                setState(() => _status = v ?? _status),
                          ),
                        ),
                        SizedBox(
                          width: 260,
                          child: TextFormField(
                            controller: _notesCtrl,
                            decoration:
                                const InputDecoration(labelText: 'Notes'),
                          ),
                        ),
                      ],
                    ),
                  ),
                ),
                const SizedBox(height: 16),
                Card(
                  child: Padding(
                    padding: const EdgeInsets.all(16),
                    child: Column(
                      crossAxisAlignment: CrossAxisAlignment.start,
                      children: [
                        Row(
                          mainAxisAlignment: MainAxisAlignment.spaceBetween,
                          children: [
                            Text('Line Items',
                                style: Theme.of(context).textTheme.titleMedium),
                            Text(
                              'Net Total: ₹${_netTotal.toStringAsFixed(2)}',
                              style: const TextStyle(
                                fontSize: 16,
                                fontWeight: FontWeight.w800,
                                color: AppTheme.primaryBlue,
                              ),
                            ),
                          ],
                        ),
                        const SizedBox(height: 12),
                        ...List.generate(_lines.length, (i) {
                          final line = _lines[i];
                          return Padding(
                            padding: const EdgeInsets.only(bottom: 10),
                            child: Row(
                              children: [
                                Expanded(
                                  flex: 3,
                                  child: SearchableDropdownField<ProductDto>(
                                    items: products,
                                    value: line.product,
                                    controller: line.searchCtrl,
                                    focusNode: line.productFocusNode,
                                    label: 'Product *',
                                    hintText: 'Type product name or code...',
                                    labelBuilder: (p) => p.productName,
                                    subtitleBuilder: (p) =>
                                        '${p.productCode} · ₹${(widget.isPurchase ? p.purchasePrice : p.salePrice).toStringAsFixed(2)}',
                                    onChanged: (p) {
                                      if (p == null) return;
                                      setState(() {
                                        line.product = p;
                                        line.searchCtrl.text = p.productName;
                                        line.rateCtrl.text = (widget.isPurchase
                                                ? p.purchasePrice
                                                : p.salePrice)
                                            .toStringAsFixed(2);
                                        line.gstCtrl.text =
                                            p.gstPercent.toStringAsFixed(0);
                                      });
                                      _markDirty();
                                      WidgetsBinding.instance
                                          .addPostFrameCallback((_) {
                                        if (mounted) {
                                          line.qtyFocusNode.requestFocus();
                                        }
                                      });
                                    },
                                  ),
                                ),
                                const SizedBox(width: 8),
                                SizedBox(
                                  width: 80,
                                  child: TextFormField(
                                    controller: line.qtyCtrl,
                                    focusNode: line.qtyFocusNode,
                                    decoration:
                                        const InputDecoration(labelText: 'Qty'),
                                    keyboardType: TextInputType.number,
                                    onChanged: (_) => setState(() {}),
                                  ),
                                ),
                                const SizedBox(width: 8),
                                SizedBox(
                                  width: 100,
                                  child: TextFormField(
                                    controller: line.rateCtrl,
                                    decoration: const InputDecoration(
                                        labelText: 'Rate'),
                                    keyboardType: TextInputType.number,
                                    onChanged: (_) => setState(() {}),
                                  ),
                                ),
                                const SizedBox(width: 8),
                                SizedBox(
                                  width: 80,
                                  child: TextFormField(
                                    controller: line.discCtrl,
                                    decoration: const InputDecoration(
                                        labelText: 'Disc'),
                                    keyboardType: TextInputType.number,
                                    onChanged: (_) => setState(() {}),
                                  ),
                                ),
                                const SizedBox(width: 8),
                                SizedBox(
                                  width: 75,
                                  child: TextFormField(
                                    controller: line.gstCtrl,
                                    decoration: const InputDecoration(
                                        labelText: 'GST %'),
                                    keyboardType: TextInputType.number,
                                    onChanged: (_) => setState(() {}),
                                  ),
                                ),
                                const SizedBox(width: 8),
                                SizedBox(
                                  width: 100,
                                  child: Text(
                                    '₹${line.lineTotal.toStringAsFixed(2)}',
                                    textAlign: TextAlign.right,
                                    style: const TextStyle(
                                        fontWeight: FontWeight.w700),
                                  ),
                                ),
                                if (_lines.length > 1)
                                  IconButton(
                                    icon: const Icon(Icons.delete_outline,
                                        color: AppTheme.statusError),
                                    onPressed: () {
                                      setState(() {
                                        final rem = _lines.removeAt(i);
                                        rem.dispose();
                                      });
                                      _markDirty();
                                    },
                                  ),
                              ],
                            ),
                          );
                        }),
                        const SizedBox(height: 8),
                        OutlinedButton.icon(
                          onPressed: () {
                            setState(() => _lines.add(_DraftOrderLine()));
                            _markDirty();
                          },
                          icon: const Icon(Icons.add, size: 16),
                          label: const Text('Add Line'),
                        ),
                      ],
                    ),
                  ),
                ),
              ],
            ),
          ),
          ),
        ),
      ),
      ),
      ),
    );
  }
}
