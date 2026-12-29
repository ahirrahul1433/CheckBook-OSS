import 'package:flutter_riverpod/flutter_riverpod.dart';
import 'package:material_ui/material_ui.dart';
import '../../../app/theme/theme.dart';
import '../../../core/utils/whatsapp_share.dart';
import '../../auth/presentation/auth_notifier.dart';
import '../../company/presentation/company_master_controller.dart';
import '../../inventory/domain/inventory_models.dart';
import '../../inventory/presentation/inventory_providers.dart';
import '../../orders/data/order_repository.dart';
import '../../orders/domain/order_models.dart';
import '../../orders/presentation/order_providers.dart';
import '../../parties/domain/party_models.dart';
import '../../parties/presentation/party_providers.dart';
import '../domain/report_models.dart';
import 'report_providers.dart';

class ForecastAnalyticsTab extends ConsumerStatefulWidget {
  const ForecastAnalyticsTab({super.key});

  @override
  ConsumerState<ForecastAnalyticsTab> createState() =>
      _ForecastAnalyticsTabState();
}

class _ForecastAnalyticsTabState extends ConsumerState<ForecastAnalyticsTab> {
  String _stockFilter = 'All';

  void _refreshAll() {
    ref.invalidate(cashFlowForecastProvider);
    ref.invalidate(demandForecastProvider);
  }

  Future<void> _sendWhatsAppReminder(LatePaymentRiskCustomerDto risk) async {
    final compMaster = ref.read(companyMasterControllerProvider).company;
    final compCtx = ref.read(authNotifierProvider).activeContext?.company;
    final companyName =
        compMaster?.companyName ?? compCtx?.companyName ?? 'Our Company';
    final msg = buildPaymentReminderWhatsAppMessage(
      companyName: companyName,
      partyName: risk.partyName,
      outstandingAmount:
          risk.overdueAmount > 0 ? risk.overdueAmount : risk.openBalance,
      companyUpiId: compMaster?.upiId,
    );
    await launchWhatsAppShare(context, phone: risk.mobileNo, message: msg);
  }

  Future<void> _openCreateDraftPoDialog(DemandForecastItemDto item) async {
    final allParties = ref.read(partiesListProvider).asData?.value ??
        await ref.read(partiesListProvider.future) ??
        const [];
    final suppliers = allParties.where((p) {
      final t = p.partyType.toLowerCase();
      return t.contains('supplier') || t.contains('both');
    }).toList();

    if (!mounted) return;
    if (suppliers.isEmpty) {
      ScaffoldMessenger.of(context).showSnackBar(
        const SnackBar(
          backgroundColor: AppTheme.statusWarning,
          content: Text('Please create at least one Supplier before raising a Draft PO.'),
        ),
      );
      return;
    }

    final warehouses = ref.read(warehousesListProvider).asData?.value ??
        await ref.read(warehousesListProvider.future) ??
        const [];
    final activeWarehouses =
        warehouses.where((w) => w.isActive).toList(growable: false);
    if (!mounted) return;
    if (activeWarehouses.isEmpty) {
      ScaffoldMessenger.of(context).showSnackBar(
        const SnackBar(
          backgroundColor: AppTheme.statusWarning,
          content: Text(
              'No active warehouse found. Create or activate a warehouse in Inventory before raising a Draft PO.'),
        ),
      );
      return;
    }
    final products = ref.read(productsListProvider).asData?.value ??
        await ref.read(productsListProvider.future) ??
        const [];
    if (!mounted) return;
    final matchedProd = products.where((p) => p.id == item.productId).firstOrNull;
    final gstPercent = matchedProd?.gstPercent ?? 0;

    final created = await showDialog<TradeOrderDto>(
      context: context,
      builder: (_) => _CreateDraftPoDialog(
        item: item,
        suppliers: suppliers,
        warehouses: activeWarehouses,
        gstPercent: gstPercent,
      ),
    );

    if (created != null && mounted) {
      ref.invalidate(tradeOrdersProvider(false));
      ScaffoldMessenger.of(context).showSnackBar(
        SnackBar(
          backgroundColor: AppTheme.statusSuccess,
          content: Text(
              'Created Draft PO ${created.orderNo} for ${item.productName}.'),
        ),
      );
    }
  }

  Color _statusColor(String status) {
    return switch (status) {
      'ReorderNow' => AppTheme.statusError,
      'LowCover' => AppTheme.statusWarning,
      'ExpiringSoon' => const Color(0xFFD97706),
      'DeadStock' => AppTheme.textSecondary,
      _ => AppTheme.statusSuccess,
    };
  }

  String _statusLabel(String status) {
    return switch (status) {
      'ReorderNow' => 'Reorder Now',
      'LowCover' => 'Low Cover',
      'ExpiringSoon' => 'Expiring Soon',
      'DeadStock' => 'Dead Stock',
      _ => 'Healthy',
    };
  }

  @override
  Widget build(BuildContext context) {
    final cashflowAsync = ref.watch(cashFlowForecastProvider);
    final demandAsync = ref.watch(demandForecastProvider);
    ref.watch(partiesListProvider);
    ref.watch(productsListProvider);
    ref.watch(warehousesListProvider);

    return Column(
      crossAxisAlignment: CrossAxisAlignment.start,
      children: [
        // ─── 1. 30 / 60 / 90-Day Cash-Flow Predictor ─────────────────────────
        Card(
          child: Padding(
            padding: const EdgeInsets.all(AppTheme.cardPadding),
            child: Column(
              crossAxisAlignment: CrossAxisAlignment.start,
              children: [
                Wrap(
                  spacing: 12,
                  runSpacing: 8,
                  alignment: WrapAlignment.spaceBetween,
                  crossAxisAlignment: WrapCrossAlignment.center,
                  children: [
                    Column(
                      crossAxisAlignment: CrossAxisAlignment.start,
                      children: [
                        Text(
                          '30 / 60 / 90-Day Cash-Flow Predictor',
                          style: Theme.of(context)
                              .textTheme
                              .titleMedium
                              ?.copyWith(fontWeight: FontWeight.w700),
                        ),
                        const SizedBox(height: 2),
                        const Text(
                          'Projected cash & bank position using open receivables (delay-weighted), payables, and operating run-rate.',
                          style: TextStyle(
                              fontSize: 12.5, color: AppTheme.textSecondary),
                        ),
                      ],
                    ),
                    OutlinedButton.icon(
                      onPressed: _refreshAll,
                      icon: const Icon(Icons.refresh, size: 16),
                      label: const Text('Recalculate'),
                    ),
                  ],
                ),
                const SizedBox(height: 14),
                cashflowAsync.when(
                  data: (cf) => Column(
                    crossAxisAlignment: CrossAxisAlignment.start,
                    children: [
                      Wrap(
                        spacing: 12,
                        runSpacing: 12,
                        children: [
                          _ForecastKpiCard(
                            label: 'Cash + Bank Balance',
                            value:
                                '₹${cf.currentLiquidBalance.toStringAsFixed(2)}',
                            subtitle:
                                'Cash: ₹${cf.currentCashBalance.toStringAsFixed(0)}  •  Bank: ₹${cf.currentBankBalance.toStringAsFixed(0)}',
                            color: AppTheme.primaryBlue,
                          ),
                          ...cf.buckets.map((b) => _HorizonCard(bucket: b)),
                        ],
                      ),
                      const SizedBox(height: 16),
                      Text(
                        'Late-Payment Risk Customers',
                        style: Theme.of(context)
                            .textTheme
                            .titleSmall
                            ?.copyWith(fontWeight: FontWeight.w700),
                      ),
                      const SizedBox(height: 8),
                      if (cf.latePaymentRisks.isEmpty)
                        const Text(
                          'No high-delay or overdue receivable risks detected.',
                          style: TextStyle(color: AppTheme.textSecondary),
                        )
                      else
                        SingleChildScrollView(
                          scrollDirection: Axis.horizontal,
                          child: DataTable(
                            headingRowColor:
                                WidgetStateProperty.all(AppTheme.bgPage),
                            columns: const [
                              DataColumn(label: Text('Customer')),
                              DataColumn(
                                  label: Text('Open Balance'), numeric: true),
                              DataColumn(
                                  label: Text('Overdue Amount'), numeric: true),
                              DataColumn(
                                  label: Text('Avg Delay'), numeric: true),
                              DataColumn(label: Text('Risk')),
                              DataColumn(label: Text('Action')),
                            ],
                            rows: cf.latePaymentRisks.map((r) {
                              final isHigh = r.riskLevel == 'High';
                              final riskColor = isHigh
                                  ? AppTheme.statusError
                                  : AppTheme.statusWarning;
                              return DataRow(cells: [
                                DataCell(Text(r.partyName,
                                    style: const TextStyle(
                                        fontWeight: FontWeight.w600))),
                                DataCell(Text(
                                    '₹${r.openBalance.toStringAsFixed(2)}')),
                                DataCell(Text(
                                    '₹${r.overdueAmount.toStringAsFixed(2)}',
                                    style: TextStyle(
                                        color: r.overdueAmount > 0
                                            ? AppTheme.statusError
                                            : AppTheme.textPrimary,
                                        fontWeight: FontWeight.w600))),
                                DataCell(Text('${r.averageDelayDays}d')),
                                DataCell(Container(
                                  padding: const EdgeInsets.symmetric(
                                      horizontal: 8, vertical: 3),
                                  decoration: BoxDecoration(
                                    color: riskColor.withAlpha(22),
                                    borderRadius: BorderRadius.circular(6),
                                  ),
                                  child: Text(
                                    r.riskLevel,
                                    style: TextStyle(
                                        color: riskColor,
                                        fontWeight: FontWeight.w700,
                                        fontSize: 12),
                                  ),
                                )),
                                DataCell(
                                  TextButton.icon(
                                    onPressed: () => _sendWhatsAppReminder(r),
                                    icon: const Icon(Icons.chat_outlined,
                                        size: 16,
                                        color: AppTheme.statusSuccess),
                                    label: const Text('WhatsApp Reminder'),
                                  ),
                                ),
                              ]);
                            }).toList(),
                          ),
                        ),
                    ],
                  ),
                  loading: () => const Center(
                    child: Padding(
                      padding: EdgeInsets.all(24),
                      child: CircularProgressIndicator(),
                    ),
                  ),
                  error: (err, _) => Text(
                    'Unable to load cash-flow forecast: $err',
                    style: const TextStyle(color: AppTheme.statusError),
                  ),
                ),
              ],
            ),
          ),
        ),

        const SizedBox(height: 16),

        // ─── 2. Demand Forecast & Dead / Expiring Stock Advisor ──────────────
        Card(
          child: Padding(
            padding: const EdgeInsets.all(AppTheme.cardPadding),
            child: Column(
              crossAxisAlignment: CrossAxisAlignment.start,
              children: [
                Text(
                  'AI Demand Forecast & Dead / Expiring Stock Advisor',
                  style: Theme.of(context)
                      .textTheme
                      .titleMedium
                      ?.copyWith(fontWeight: FontWeight.w700),
                ),
                const SizedBox(height: 2),
                const Text(
                  'Sales velocity, stock days-of-cover, box-rounded reorder recommendations, dead stock, and 45-day batch expiry alerts.',
                  style:
                      TextStyle(fontSize: 12.5, color: AppTheme.textSecondary),
                ),
                const SizedBox(height: 14),
                demandAsync.when(
                  data: (df) {
                    final filtered = df.items.where((it) {
                      return switch (_stockFilter) {
                        'ReorderNow' =>
                          it.status == 'ReorderNow' || it.status == 'LowCover',
                        'DeadStock' => it.status == 'DeadStock',
                        'ExpiringSoon' =>
                          it.status == 'ExpiringSoon' ||
                              it.expiringQtyNext45Days > 0,
                        _ => true,
                      };
                    }).toList();

                    return Column(
                      crossAxisAlignment: CrossAxisAlignment.start,
                      children: [
                        Wrap(
                          spacing: 12,
                          runSpacing: 12,
                          children: [
                            _ForecastKpiCard(
                              label: 'Reorder Now',
                              value: '${df.reorderNowCount}',
                              subtitle: '${df.lowCoverCount} low cover (<30d)',
                              color: AppTheme.statusError,
                            ),
                            _ForecastKpiCard(
                              label: 'Dead Stock',
                              value: '${df.deadStockCount}',
                              subtitle:
                                  'Value: ₹${df.deadStockValue.toStringAsFixed(0)}',
                              color: AppTheme.textSecondary,
                            ),
                            _ForecastKpiCard(
                              label: 'Expiring Soon (45d)',
                              value: '${df.expiringSoonCount}',
                              subtitle: 'Batches nearing expiry',
                              color: AppTheme.statusWarning,
                            ),
                          ],
                        ),
                        const SizedBox(height: 14),
                        Wrap(
                          spacing: 8,
                          runSpacing: 6,
                          children: [
                            ('All', 'All (${df.items.length})'),
                            (
                              'ReorderNow',
                              'Reorder Now (${df.reorderNowCount + df.lowCoverCount})'
                            ),
                            (
                              'DeadStock',
                              'Dead Stock (${df.deadStockCount})'
                            ),
                            (
                              'ExpiringSoon',
                              'Expiring Soon (${df.expiringSoonCount})'
                            ),
                          ].map((opt) {
                            return FilterChip(
                              label: Text(opt.$2),
                              selected: _stockFilter == opt.$1,
                              onSelected: (_) =>
                                  setState(() => _stockFilter = opt.$1),
                            );
                          }).toList(),
                        ),
                        const SizedBox(height: 12),
                        if (filtered.isEmpty)
                          const Padding(
                            padding: EdgeInsets.symmetric(vertical: 12),
                            child: Text(
                              'No stock items match this filter.',
                              style: TextStyle(color: AppTheme.textSecondary),
                            ),
                          )
                        else
                          SingleChildScrollView(
                            scrollDirection: Axis.horizontal,
                            child: DataTable(
                              headingRowColor:
                                  WidgetStateProperty.all(AppTheme.bgPage),
                              columns: const [
                                DataColumn(label: Text('Product')),
                                DataColumn(
                                    label: Text('Current Stock'),
                                    numeric: true),
                                DataColumn(
                                    label: Text('Daily Velocity'),
                                    numeric: true),
                                DataColumn(
                                    label: Text('Days Cover'), numeric: true),
                                DataColumn(
                                    label: Text('Suggested Reorder'),
                                    numeric: true),
                                DataColumn(
                                    label: Text('Expiring (45d)'),
                                    numeric: true),
                                DataColumn(label: Text('Status')),
                                DataColumn(label: Text('Action')),
                              ],
                              rows: filtered.map((it) {
                                final sColor = _statusColor(it.status);
                                final reorderText = it.suggestedReorderQty > 0
                                    ? (it.unitsPerBox > 1 &&
                                            it.suggestedBoxes > 0
                                        ? '${it.suggestedBoxes} Box (${it.suggestedReorderQty.toStringAsFixed(0)} ${it.unit})'
                                        : '${it.suggestedReorderQty.toStringAsFixed(0)} ${it.unit}')
                                    : '—';

                                return DataRow(cells: [
                                  DataCell(Column(
                                    mainAxisAlignment: MainAxisAlignment.center,
                                    crossAxisAlignment:
                                        CrossAxisAlignment.start,
                                    children: [
                                      Text(it.productName,
                                          style: const TextStyle(
                                              fontWeight: FontWeight.w600)),
                                      if (it.productCode.isNotEmpty)
                                        Text(it.productCode,
                                            style: const TextStyle(
                                                fontSize: 11.5,
                                                color: AppTheme.textSecondary)),
                                    ],
                                  )),
                                  DataCell(Text(
                                      '${it.currentStock.toStringAsFixed(0)} ${it.unit}')),
                                  DataCell(Text(
                                      '${it.dailyVelocity.toStringAsFixed(2)}/day')),
                                  DataCell(Text(it.daysOfCover >= 999
                                      ? '∞'
                                      : '${it.daysOfCover.toStringAsFixed(1)}d')),
                                  DataCell(Text(reorderText,
                                      style: TextStyle(
                                          fontWeight:
                                              it.suggestedReorderQty > 0
                                                  ? FontWeight.w700
                                                  : FontWeight.normal))),
                                  DataCell(Text(
                                    it.expiringQtyNext45Days > 0
                                        ? '${it.expiringQtyNext45Days.toStringAsFixed(0)} ${it.unit}'
                                        : '—',
                                    style: TextStyle(
                                        color: it.expiringQtyNext45Days > 0
                                            ? AppTheme.statusWarning
                                            : AppTheme.textSecondary,
                                        fontWeight: it.expiringQtyNext45Days > 0
                                            ? FontWeight.w700
                                            : FontWeight.normal),
                                  )),
                                  DataCell(Container(
                                    padding: const EdgeInsets.symmetric(
                                        horizontal: 8, vertical: 3),
                                    decoration: BoxDecoration(
                                      color: sColor.withAlpha(22),
                                      borderRadius: BorderRadius.circular(6),
                                    ),
                                    child: Text(
                                      _statusLabel(it.status),
                                      style: TextStyle(
                                          color: sColor,
                                          fontWeight: FontWeight.w700,
                                          fontSize: 12),
                                    ),
                                  )),
                                  DataCell(
                                    ElevatedButton.icon(
                                      style: ElevatedButton.styleFrom(
                                        minimumSize: const Size(0, 36),
                                        padding: const EdgeInsets.symmetric(
                                            horizontal: 10, vertical: 6),
                                      ),
                                      onPressed: () =>
                                          _openCreateDraftPoDialog(it),
                                      icon: const Icon(
                                          Icons.add_shopping_cart_outlined,
                                          size: 15),
                                      label: const Text('Create Draft PO'),
                                    ),
                                  ),
                                ]);
                              }).toList(),
                            ),
                          ),
                      ],
                    );
                  },
                  loading: () => const Center(
                    child: Padding(
                      padding: EdgeInsets.all(24),
                      child: CircularProgressIndicator(),
                    ),
                  ),
                  error: (err, _) => Text(
                    'Unable to load demand forecast: $err',
                    style: const TextStyle(color: AppTheme.statusError),
                  ),
                ),
              ],
            ),
          ),
        ),
      ],
    );
  }
}

class _ForecastKpiCard extends StatelessWidget {
  const _ForecastKpiCard({
    required this.label,
    required this.value,
    required this.subtitle,
    required this.color,
  });

  final String label;
  final String value;
  final String subtitle;
  final Color color;

  @override
  Widget build(BuildContext context) {
    return Container(
      width: 230,
      padding: const EdgeInsets.all(14),
      decoration: BoxDecoration(
        color: color.withAlpha(14),
        borderRadius: BorderRadius.circular(10),
        border: Border.all(color: color.withAlpha(65)),
      ),
      child: Column(
        crossAxisAlignment: CrossAxisAlignment.start,
        children: [
          Text(label,
              style: TextStyle(
                  fontSize: 12, color: color, fontWeight: FontWeight.w700)),
          const SizedBox(height: 4),
          Text(value,
              style: TextStyle(
                  fontSize: 20, color: color, fontWeight: FontWeight.w800)),
          const SizedBox(height: 2),
          Text(subtitle,
              style: const TextStyle(
                  fontSize: 11.5, color: AppTheme.textSecondary)),
        ],
      ),
    );
  }
}

class _HorizonCard extends StatelessWidget {
  const _HorizonCard({required this.bucket});

  final CashFlowBucketDto bucket;

  @override
  Widget build(BuildContext context) {
    final closingColor = bucket.projectedClosingBalance >= 0
        ? AppTheme.statusSuccess
        : AppTheme.statusError;
    return Container(
      width: 240,
      padding: const EdgeInsets.all(14),
      decoration: BoxDecoration(
        color: AppTheme.bgPage,
        borderRadius: BorderRadius.circular(10),
        border: Border.all(color: AppTheme.borderColor),
      ),
      child: Column(
        crossAxisAlignment: CrossAxisAlignment.start,
        children: [
          Text(bucket.bucketLabel,
              style:
                  const TextStyle(fontSize: 13, fontWeight: FontWeight.w700)),
          const SizedBox(height: 6),
          Text('Inflow: ₹${bucket.projectedInflow.toStringAsFixed(2)}',
              style: const TextStyle(
                  fontSize: 12,
                  color: AppTheme.statusSuccess,
                  fontWeight: FontWeight.w600)),
          Text('Outflow: ₹${bucket.projectedOutflow.toStringAsFixed(2)}',
              style: const TextStyle(
                  fontSize: 12,
                  color: AppTheme.statusError,
                  fontWeight: FontWeight.w600)),
          const Divider(height: 12),
          Text(
            'Closing: ₹${bucket.projectedClosingBalance.toStringAsFixed(2)}',
            style: TextStyle(
                fontSize: 14, color: closingColor, fontWeight: FontWeight.w800),
          ),
        ],
      ),
    );
  }
}

class _CreateDraftPoDialog extends ConsumerStatefulWidget {
  const _CreateDraftPoDialog({
    required this.item,
    required this.suppliers,
    required this.warehouses,
    required this.gstPercent,
  });

  final DemandForecastItemDto item;
  final List<PartyDto> suppliers;
  final List<WarehouseDto> warehouses;
  final double gstPercent;

  @override
  ConsumerState<_CreateDraftPoDialog> createState() =>
      _CreateDraftPoDialogState();
}

class _CreateDraftPoDialogState extends ConsumerState<_CreateDraftPoDialog> {
  late int? _selectedSupplierId;
  late int? _selectedWarehouseId;
  late final TextEditingController _qtyCtrl;
  late final TextEditingController _rateCtrl;
  bool _submitting = false;

  @override
  void initState() {
    super.initState();
    _selectedSupplierId = widget.suppliers.first.id;
    _selectedWarehouseId =
        widget.warehouses.isNotEmpty ? widget.warehouses.first.id : null;
    final defaultQty = widget.item.suggestedReorderQty > 0
        ? widget.item.suggestedReorderQty
        : (widget.item.unitsPerBox > 1 ? widget.item.unitsPerBox : 10.0);
    _qtyCtrl = TextEditingController(text: defaultQty.toStringAsFixed(0));
    _rateCtrl = TextEditingController(
        text: widget.item.purchasePrice.toStringAsFixed(2));
  }

  @override
  void dispose() {
    _qtyCtrl.dispose();
    _rateCtrl.dispose();
    super.dispose();
  }

  Future<void> _submit() async {
    final qty = double.tryParse(_qtyCtrl.text.trim()) ?? 0;
    final rate = double.tryParse(_rateCtrl.text.trim()) ?? 0;
    if (_selectedSupplierId == null || qty <= 0) return;

    setState(() => _submitting = true);
    try {
      final fyRaw =
          ref.read(authNotifierProvider).activeContext?.financialYear;
      final fyId = (fyRaw?['id'] as num?)?.toInt() ?? 1;
      final dto = TradeOrderCreateUpdateDto(
        financialYearId: fyId,
        orderType: 'PurchaseOrder',
        orderDate: DateTime.now(),
        partyId: _selectedSupplierId!,
        warehouseId: _selectedWarehouseId,
        status: 'Draft',
        notes: 'Auto-generated from AI Demand Forecast',
        items: [
          TradeOrderItemCreateDto(
            productId: widget.item.productId,
            quantity: qty,
            rate: rate,
            gstPercent: widget.gstPercent,
          ),
        ],
      );
      final order = await ref.read(orderRepositoryProvider).createOrder(dto);
      if (!mounted) return;
      Navigator.of(context).pop(order);
    } catch (e) {
      if (!mounted) return;
      setState(() => _submitting = false);
      ScaffoldMessenger.of(context).showSnackBar(
        SnackBar(
          backgroundColor: AppTheme.statusError,
          content: Text('Failed to create Draft PO: $e'),
        ),
      );
    }
  }

  @override
  Widget build(BuildContext context) {
    final item = widget.item;
    return AlertDialog(
      title: const Text('Create Draft Purchase Order'),
      content: SizedBox(
        width: 440,
        child: Column(
          mainAxisSize: MainAxisSize.min,
          crossAxisAlignment: CrossAxisAlignment.start,
          children: [
            Text(
              '${item.productName} (${item.productCode})',
              style: const TextStyle(fontWeight: FontWeight.w700),
            ),
            const SizedBox(height: 4),
            Text(
              'Current Stock: ${item.currentStock.toStringAsFixed(0)} ${item.unit}  •  Cover: ${item.daysOfCover >= 999 ? '∞' : '${item.daysOfCover.toStringAsFixed(1)}d'}',
              style: const TextStyle(
                  fontSize: 12.5, color: AppTheme.textSecondary),
            ),
            const SizedBox(height: 14),
            DropdownButtonFormField<int>(
              isExpanded: true,
              initialValue: _selectedSupplierId,
              decoration: const InputDecoration(labelText: 'Supplier *'),
              items: widget.suppliers
                  .map((s) => DropdownMenuItem(
                        value: s.id,
                        child: Text(s.partyName),
                      ))
                  .toList(),
              onChanged: (v) => setState(() => _selectedSupplierId = v),
            ),
            if (widget.warehouses.where((w) => w.isActive).length > 1) ...[
              const SizedBox(height: 12),
              DropdownButtonFormField<int>(
                isExpanded: true,
                initialValue: _selectedWarehouseId,
                decoration: const InputDecoration(labelText: 'Warehouse'),
                items: widget.warehouses
                    .map((w) => DropdownMenuItem(
                          value: w.id,
                          child: Text(w.warehouseName),
                        ))
                    .toList(),
                onChanged: (v) => setState(() => _selectedWarehouseId = v),
              ),
            ],
            const SizedBox(height: 12),
            Row(
              children: [
                Expanded(
                  child: TextField(
                    controller: _qtyCtrl,
                    keyboardType:
                        const TextInputType.numberWithOptions(decimal: true),
                    decoration: InputDecoration(
                      labelText: 'Order Qty (${item.unit})',
                    ),
                  ),
                ),
                const SizedBox(width: 12),
                Expanded(
                  child: TextField(
                    controller: _rateCtrl,
                    keyboardType:
                        const TextInputType.numberWithOptions(decimal: true),
                    decoration:
                        const InputDecoration(labelText: 'Purchase Rate (₹)'),
                  ),
                ),
              ],
            ),
          ],
        ),
      ),
      actions: [
        TextButton(
          onPressed: _submitting ? null : () => Navigator.of(context).pop(),
          child: const Text('Cancel'),
        ),
        ElevatedButton.icon(
          style: ElevatedButton.styleFrom(
            minimumSize: const Size(0, 42),
          ),
          onPressed: _submitting ? null : _submit,
          icon: const Icon(Icons.add_shopping_cart_outlined, size: 18),
          label: const Text('Create Draft PO'),
        ),
      ],
    );
  }
}
