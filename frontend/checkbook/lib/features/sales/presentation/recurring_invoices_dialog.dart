import 'package:flutter_riverpod/flutter_riverpod.dart';
import 'package:material_ui/material_ui.dart';
import 'package:phosphoricons_flutter/phosphoricons_flutter.dart';
import '../../../app/theme/theme.dart';
import '../../../core/widgets/smart_date_field.dart';
import '../../inventory/domain/inventory_models.dart';
import '../../inventory/presentation/inventory_providers.dart';
import '../../parties/domain/party_models.dart';
import '../../parties/presentation/party_providers.dart';
import '../data/recurring_invoice_repository.dart';
import '../domain/invoice_models.dart';
import '../domain/recurring_invoice_models.dart';
import 'invoice_providers.dart';

Future<void> showRecurringInvoicesDialog(BuildContext context) {
  return showDialog<void>(
    context: context,
    builder: (ctx) => const RecurringInvoicesDialog(),
  );
}

class RecurringInvoicesDialog extends ConsumerStatefulWidget {
  const RecurringInvoicesDialog({super.key});

  @override
  ConsumerState<RecurringInvoicesDialog> createState() =>
      _RecurringInvoicesDialogState();
}

class _RecurringInvoicesDialogState
    extends ConsumerState<RecurringInvoicesDialog> {
  bool _showCreateForm = false;
  bool _busy = false;

  final _templateNameCtrl = TextEditingController();
  final _qtyCtrl = TextEditingController(text: '1');
  final _rateCtrl = TextEditingController(text: '0');

  int? _partyId;
  int? _productId;
  String _frequency = 'Monthly';
  DateTime _nextRunDate = DateTime.now().toUtc();
  bool _isTaxInclusive = false;

  @override
  void dispose() {
    _templateNameCtrl.dispose();
    _qtyCtrl.dispose();
    _rateCtrl.dispose();
    super.dispose();
  }

  Future<void> _createTemplate(List<ProductDto> products) async {
    final name = _templateNameCtrl.text.trim();
    if (name.isEmpty || _partyId == null || _productId == null) {
      ScaffoldMessenger.of(context).showSnackBar(
        const SnackBar(
          backgroundColor: AppTheme.statusWarning,
          content:
              Text('Enter Template Name, Customer, and Product to save.'),
        ),
      );
      return;
    }

    final qty = double.tryParse(_qtyCtrl.text.trim()) ?? 0;
    final rate = double.tryParse(_rateCtrl.text.trim()) ?? 0;
    if (qty <= 0 || rate <= 0) {
      ScaffoldMessenger.of(context).showSnackBar(
        const SnackBar(
          backgroundColor: AppTheme.statusWarning,
          content: Text('Quantity and Rate must be greater than zero.'),
        ),
      );
      return;
    }

    final product = products.firstWhere((p) => p.id == _productId);
    final brk = computeInvoiceLineBreakdown(
      qty: qty,
      rate: rate,
      gstPercent: product.gstPercent,
      isTaxInclusive: _isTaxInclusive,
    );

    setState(() => _busy = true);
    try {
      await ref.read(recurringInvoiceRepositoryProvider).create(
            RecurringInvoiceCreateDto(
              templateName: name,
              partyId: _partyId!,
              frequency: _frequency,
              nextRunDate: _nextRunDate,
              isTaxInclusive: _isTaxInclusive,
              items: [
                InvoiceItemCreateDto(
                  productId: product.id,
                  quantity: qty,
                  rate: rate,
                  gstPercent: product.gstPercent,
                  amount: brk.lineTotal,
                ),
              ],
            ),
          );
      if (!mounted) return;
      ref.invalidate(recurringInvoicesProvider);
      setState(() {
        _showCreateForm = false;
        _templateNameCtrl.clear();
      });
      ScaffoldMessenger.of(context).showSnackBar(
        const SnackBar(
          backgroundColor: AppTheme.statusSuccess,
          content: Text('Recurring invoice template created.'),
        ),
      );
    } catch (e) {
      if (!mounted) return;
      ScaffoldMessenger.of(context).showSnackBar(
        SnackBar(
          backgroundColor: AppTheme.statusError,
          content: Text('Failed to create template: $e'),
        ),
      );
    } finally {
      if (mounted) setState(() => _busy = false);
    }
  }

  Future<void> _runNow(RecurringInvoiceDto tpl) async {
    setState(() => _busy = true);
    try {
      final res =
          await ref.read(recurringInvoiceRepositoryProvider).runNow(tpl.id);
      if (!mounted) return;
      ref.invalidate(recurringInvoicesProvider);
      invalidateAllInvoiceProviders(ref);
      final nextDate =
          res.recurring.nextRunDate.toIso8601String().split('T').first;
      ScaffoldMessenger.of(context).showSnackBar(
        SnackBar(
          backgroundColor: AppTheme.statusSuccess,
          content: Text(
            'Generated ${res.invoice.invoiceNo} (₹${res.invoice.netAmount.toStringAsFixed(2)}). Next run: $nextDate',
          ),
        ),
      );
    } catch (e) {
      if (!mounted) return;
      ScaffoldMessenger.of(context).showSnackBar(
        SnackBar(
          backgroundColor: AppTheme.statusError,
          content: Text('Run Now failed: $e'),
        ),
      );
    } finally {
      if (mounted) setState(() => _busy = false);
    }
  }

  Future<void> _deleteTemplate(RecurringInvoiceDto tpl) async {
    setState(() => _busy = true);
    try {
      await ref
          .read(recurringInvoiceRepositoryProvider)
          .deleteTemplate(tpl.id);
      if (!mounted) return;
      ref.invalidate(recurringInvoicesProvider);
      ScaffoldMessenger.of(context).showSnackBar(
        SnackBar(content: Text('Deleted "${tpl.templateName}".')),
      );
    } catch (e) {
      if (!mounted) return;
      ScaffoldMessenger.of(context).showSnackBar(
        SnackBar(
          backgroundColor: AppTheme.statusError,
          content: Text('Delete failed: $e'),
        ),
      );
    } finally {
      if (mounted) setState(() => _busy = false);
    }
  }

  @override
  Widget build(BuildContext context) {
    final templatesAsync = ref.watch(recurringInvoicesProvider);
    final parties =
        ref.watch(partiesListProvider).asData?.value ?? const <PartyDto>[];
    final customers = parties
        .where((p) =>
            p.partyType.toLowerCase() == 'customer' ||
            p.partyType.toLowerCase() == 'both')
        .toList();
    final products =
        ref.watch(productsListProvider).asData?.value ?? const <ProductDto>[];

    return Dialog(
      child: ConstrainedBox(
        constraints: const BoxConstraints(maxWidth: 780, maxHeight: 620),
        child: Padding(
          padding: const EdgeInsets.all(20),
          child: Column(
            crossAxisAlignment: CrossAxisAlignment.stretch,
            children: [
              Row(
                mainAxisAlignment: MainAxisAlignment.spaceBetween,
                children: [
                  const Row(
                    children: [
                      Icon(PhosphorIconsRegular.arrowsClockwise,
                          color: AppTheme.primaryBlue, size: 22),
                      SizedBox(width: 8),
                      Text(
                        'Recurring Invoices',
                        style: TextStyle(
                            fontSize: 18, fontWeight: FontWeight.w700),
                      ),
                    ],
                  ),
                  Row(
                    children: [
                      ExcludeFocus(
                        excluding: !_showCreateForm,
                        child: ElevatedButton.icon(
                          style: ElevatedButton.styleFrom(
                              minimumSize: const Size(150, 38)),
                          onPressed: () =>
                              setState(() => _showCreateForm = !_showCreateForm),
                          icon: Icon(
                              _showCreateForm ? Icons.close : Icons.add,
                              size: 16),
                          label: Text(_showCreateForm
                              ? 'Cancel Form'
                              : 'Create Template'),
                        ),
                      ),
                      const SizedBox(width: 8),
                      ExcludeFocus(
                        child: IconButton(
                          onPressed: () => Navigator.of(context).pop(),
                          icon: const Icon(Icons.close),
                        ),
                      ),
                    ],
                  ),
                ],
              ),
              const SizedBox(height: 12),
              if (_showCreateForm) ...[
                Card(
                  color: AppTheme.bgPage,
                  child: Padding(
                    padding: const EdgeInsets.all(14),
                    child: Column(
                      crossAxisAlignment: CrossAxisAlignment.stretch,
                      children: [
                        Wrap(
                          spacing: 10,
                          runSpacing: 10,
                          children: [
                            SizedBox(
                              width: 220,
                              child: TextField(
                                controller: _templateNameCtrl,
                                autofocus: true,
                                decoration: const InputDecoration(
                                  labelText: 'Template Name',
                                  isDense: true,
                                ),
                              ),
                            ),
                            SizedBox(
                              width: 210,
                              child: DropdownButtonFormField<int>(
                                initialValue: _partyId,
                                isExpanded: true,
                                decoration: const InputDecoration(
                                  labelText: 'Customer',
                                  isDense: true,
                                ),
                                items: [
                                  for (final c in customers)
                                    DropdownMenuItem<int>(
                                      value: c.id,
                                      child: Text(c.partyName,
                                          overflow: TextOverflow.ellipsis),
                                    ),
                                ],
                                onChanged: (v) =>
                                    setState(() => _partyId = v),
                              ),
                            ),
                            SizedBox(
                              width: 185,
                              child: DropdownButtonFormField<String>(
                                initialValue: _frequency,
                                isExpanded: true,
                                decoration: const InputDecoration(
                                  labelText: 'Frequency',
                                  isDense: true,
                                ),
                                items: const [
                                  DropdownMenuItem(
                                      value: 'Monthly', child: Text('Monthly')),
                                  DropdownMenuItem(
                                      value: 'Quarterly',
                                      child: Text('Quarterly')),
                                  DropdownMenuItem(
                                      value: 'Yearly', child: Text('Yearly')),
                                ],
                                onChanged: (v) => setState(
                                    () => _frequency = v ?? 'Monthly'),
                              ),
                            ),
                          ],
                        ),
                        const SizedBox(height: 10),
                        Wrap(
                          spacing: 10,
                          runSpacing: 10,
                          crossAxisAlignment: WrapCrossAlignment.center,
                          children: [
                            SizedBox(
                              width: 220,
                              child: DropdownButtonFormField<int>(
                                initialValue: _productId,
                                isExpanded: true,
                                decoration: const InputDecoration(
                                  labelText: 'Product / Service',
                                  isDense: true,
                                ),
                                items: [
                                  for (final p in products)
                                    DropdownMenuItem<int>(
                                      value: p.id,
                                      child: Text(p.productName,
                                          overflow: TextOverflow.ellipsis),
                                    ),
                                ],
                                onChanged: (v) {
                                  setState(() {
                                    _productId = v;
                                    final prod = products
                                        .where((p) => p.id == v)
                                        .firstOrNull;
                                    if (prod != null) {
                                      _rateCtrl.text =
                                          prod.salePrice.toStringAsFixed(2);
                                    }
                                  });
                                },
                              ),
                            ),
                            SizedBox(
                              width: 90,
                              child: TextField(
                                controller: _qtyCtrl,
                                decoration: const InputDecoration(
                                  labelText: 'Qty',
                                  isDense: true,
                                ),
                                keyboardType: TextInputType.number,
                              ),
                            ),
                            SizedBox(
                              width: 110,
                              child: TextField(
                                controller: _rateCtrl,
                                decoration: const InputDecoration(
                                  labelText: 'Rate (₹)',
                                  isDense: true,
                                ),
                                keyboardType: TextInputType.number,
                              ),
                            ),
                            FilterChip(
                              label: const Text('Tax-Inclusive'),
                              selected: _isTaxInclusive,
                              onSelected: (v) =>
                                  setState(() => _isTaxInclusive = v),
                            ),
                            SizedBox(
                              width: 170,
                              child: SmartDateField(
                                label: 'Next Run Date',
                                value: _nextRunDate,
                                firstDate: DateTime(2020),
                                lastDate: DateTime(2035),
                                onChanged: (d) {
                                  if (d != null) {
                                    setState(() => _nextRunDate = d.toUtc());
                                  }
                                },
                              ),
                            ),
                            ElevatedButton(
                              style: ElevatedButton.styleFrom(
                                  minimumSize: const Size(120, 40)),
                              onPressed:
                                  _busy ? null : () => _createTemplate(products),
                              child: const Text('Save Template'),
                            ),
                          ],
                        ),
                      ],
                    ),
                  ),
                ),
                const SizedBox(height: 12),
              ],
              Expanded(
                child: templatesAsync.when(
                  data: (templates) {
                    if (templates.isEmpty) {
                      return const Center(
                        child: Text(
                          'No recurring invoice templates yet. Click "Create Template" to add one.',
                          style: TextStyle(color: AppTheme.textSecondary),
                        ),
                      );
                    }
                    return ListView.separated(
                      itemCount: templates.length,
                      separatorBuilder: (_, _) => const SizedBox(height: 8),
                      itemBuilder: (_, idx) {
                        final tpl = templates[idx];
                        final nextStr =
                            tpl.nextRunDate.toIso8601String().split('T').first;
                        final lastStr = tpl.lastRunDate != null
                            ? tpl.lastRunDate!
                                .toIso8601String()
                                .split('T')
                                .first
                            : 'Never';
                        return Card(
                          child: ListTile(
                            title: Wrap(
                              spacing: 8,
                              runSpacing: 4,
                              crossAxisAlignment: WrapCrossAlignment.center,
                              children: [
                                Text(tpl.templateName,
                                    style: const TextStyle(
                                        fontWeight: FontWeight.w700)),
                                Chip(
                                  label: Text(tpl.frequency),
                                  visualDensity: VisualDensity.compact,
                                ),
                              ],
                            ),
                            subtitle: Text(
                              'Customer: ${tpl.partyName}  ·  Next Run: $nextStr  ·  Last Run: $lastStr',
                            ),
                            trailing: Wrap(
                              spacing: 8,
                              children: [
                                ElevatedButton.icon(
                                  style: ElevatedButton.styleFrom(
                                      minimumSize: const Size(105, 36)),
                                  onPressed: _busy ? null : () => _runNow(tpl),
                                  icon: const Icon(Icons.play_arrow, size: 16),
                                  label: const Text('Run Now'),
                                ),
                                IconButton(
                                  icon: const Icon(Icons.delete_outline,
                                      color: AppTheme.statusError),
                                  onPressed: _busy
                                      ? null
                                      : () => _deleteTemplate(tpl),
                                ),
                              ],
                            ),
                          ),
                        );
                      },
                    );
                  },
                  loading: () =>
                      const Center(child: CircularProgressIndicator()),
                  error: (err, _) => Center(
                    child: Text('Failed to load recurring templates: $err'),
                  ),
                ),
              ),
            ],
          ),
        ),
      ),
    );
  }
}
