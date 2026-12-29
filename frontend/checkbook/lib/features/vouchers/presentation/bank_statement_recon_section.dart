import 'dart:convert';
import 'package:file_picker/file_picker.dart';
import 'package:flutter_riverpod/flutter_riverpod.dart';
import 'package:material_ui/material_ui.dart';
import '../../../app/theme/theme.dart';
import '../../dashboard/presentation/dashboard_controller.dart';
import '../data/voucher_repository.dart';
import '../domain/voucher_models.dart';
import 'voucher_providers.dart';

class BankStatementReconSection extends ConsumerStatefulWidget {
  const BankStatementReconSection({super.key});

  @override
  ConsumerState<BankStatementReconSection> createState() =>
      _BankStatementReconSectionState();
}

class _BankStatementReconSectionState
    extends ConsumerState<BankStatementReconSection> {
  int? _selectedBankAccountId;
  bool _committing = false;
  final Map<int, bool> _selectedRows = {};
  final Map<int, int?> _overrideAccountIds = {};

  void _syncSelectionsFromPreview(BankStatementReconPreviewDto preview) {
    if (_selectedRows.length == preview.lines.length &&
        preview.lines.isNotEmpty) {
      return;
    }
    _selectedRows.clear();
    _overrideAccountIds.clear();
    for (final line in preview.lines) {
      _selectedRows[line.lineIndex] = line.matchStatus != 'Unmatched';
      _overrideAccountIds[line.lineIndex] = line.suggestedAccountId;
    }
  }

  Future<void> _pickAndImportStatement(List<AccountDto> bankAccounts) async {
    final bankId = _selectedBankAccountId ??
        (bankAccounts.isNotEmpty ? bankAccounts.first.id : null);
    if (bankId == null) {
      ScaffoldMessenger.of(context).showSnackBar(
        const SnackBar(
          backgroundColor: AppTheme.statusError,
          content: Text('Please select a Bank Account first.'),
        ),
      );
      return;
    }

    final file = await FilePicker.pickFile(
      type: FileType.custom,
      allowedExtensions: const ['csv', 'pdf'],
    );
    if (!mounted || file == null) return;
    final bytes = await file.readAsBytes();
    if (!mounted || bytes.isEmpty) return;

    _selectedRows.clear();
    _overrideAccountIds.clear();
    await ref.read(bankStatementReconProvider.notifier).importStatement(
          bankAccountId: bankId,
          fileName: file.name,
          contentBase64: base64Encode(bytes),
        );
  }

  Future<void> _commitSelected(BankStatementReconPreviewDto preview) async {
    if (_committing) return;
    final items = <BankStatementCommitItemDto>[];
    for (final line in preview.lines) {
      final isChecked = _selectedRows[line.lineIndex] ?? false;
      if (!isChecked) continue;
      final accountId =
          _overrideAccountIds[line.lineIndex] ?? line.suggestedAccountId;
      if (line.matchStatus != 'MatchedVoucher' &&
          (accountId == null || accountId <= 0)) {
        continue;
      }
      items.add(BankStatementCommitItemDto(
        txnDate: line.txnDate,
        narration: line.narration,
        reference: line.reference,
        debit: line.debit,
        credit: line.credit,
        matchStatus: line.matchStatus,
        matchedJournalId: line.matchedJournalId,
        selectedAccountId: accountId,
        selectedInvoiceId: line.suggestedInvoiceId,
      ));
    }

    if (items.isEmpty) {
      ScaffoldMessenger.of(context).showSnackBar(
        const SnackBar(
          backgroundColor: AppTheme.statusWarning,
          content: Text(
              'Select at least one matched row or assign an account to commit.'),
        ),
      );
      return;
    }

    setState(() => _committing = true);
    try {
      final res = await ref
          .read(voucherRepositoryProvider)
          .commitBankStatementMatches(
            bankAccountId: preview.bankAccountId,
            items: items,
          );
      if (!mounted) return;
      _selectedRows.clear();
      _overrideAccountIds.clear();
      ref.read(bankStatementReconProvider.notifier).clear();
      ref.invalidate(vouchersListProvider);
      ref.invalidate(pendingChequesProvider);
      ref.invalidate(dashboardInitProvider);
      ref.invalidate(dashboardWidgetsProvider);
      ScaffoldMessenger.of(context).showSnackBar(
        SnackBar(
          backgroundColor: AppTheme.statusSuccess,
          content: Text(
            'Reconciled ${res.reconciledCount} voucher(s) & created ${res.vouchersCreatedCount} voucher(s).',
          ),
        ),
      );
    } catch (e) {
      if (!mounted) return;
      ScaffoldMessenger.of(context).showSnackBar(
        SnackBar(
          backgroundColor: AppTheme.statusError,
          content: Text('Commit failed: $e'),
        ),
      );
    } finally {
      if (mounted) setState(() => _committing = false);
    }
  }

  Color _statusColor(String status) => switch (status) {
        'MatchedVoucher' => AppTheme.statusSuccess,
        'SuggestedReceipt' => AppTheme.primaryBlue,
        'SuggestedPayment' => AppTheme.statusWarning,
        _ => AppTheme.textSecondary,
      };

  String _statusLabel(String status) => switch (status) {
        'MatchedVoucher' => 'Matched Voucher',
        'SuggestedReceipt' => 'Suggested Receipt',
        'SuggestedPayment' => 'Suggested Payment',
        _ => 'Unmatched',
      };

  @override
  Widget build(BuildContext context) {
    final accounts =
        ref.watch(accountsListProvider).asData?.value ?? const <AccountDto>[];
    final bankAccounts = accounts
        .where((a) =>
            a.isActive &&
            (a.accountGroup.toLowerCase().contains('bank') ||
                a.accountName.toLowerCase().contains('bank')))
        .toList();
    final bankOptions = bankAccounts.isNotEmpty
        ? bankAccounts
        : accounts.where((a) => a.isActive).toList();
    final effectiveBankId = _selectedBankAccountId ??
        (bankOptions.isNotEmpty ? bankOptions.first.id : null);

    final reconAsync = ref.watch(bankStatementReconProvider);

    return Card(
      child: Padding(
        padding: const EdgeInsets.all(AppTheme.cardPadding),
        child: Column(
          crossAxisAlignment: CrossAxisAlignment.start,
          children: [
            Wrap(
              spacing: 12,
              runSpacing: 10,
              alignment: WrapAlignment.spaceBetween,
              crossAxisAlignment: WrapCrossAlignment.center,
              children: [
                Column(
                  crossAxisAlignment: CrossAxisAlignment.start,
                  children: [
                    Text(
                      'Bank Statement Auto-Recon',
                      style: Theme.of(context)
                          .textTheme
                          .titleMedium
                          ?.copyWith(fontWeight: FontWeight.w700),
                    ),
                    const SizedBox(height: 2),
                    const Text(
                      'Upload a CSV or PDF bank statement to auto-match existing vouchers and suggest Receipt/Payment entries.',
                      style: TextStyle(
                        fontSize: 12.5,
                        color: AppTheme.textSecondary,
                      ),
                    ),
                  ],
                ),
                Wrap(
                  spacing: 10,
                  runSpacing: 8,
                  crossAxisAlignment: WrapCrossAlignment.center,
                  children: [
                    SizedBox(
                      width: 240,
                      child: DropdownButtonFormField<int>(
                        isExpanded: true,
                        initialValue: effectiveBankId,
                        decoration:
                            const InputDecoration(labelText: 'Bank Account'),
                        items: bankOptions
                            .map((a) => DropdownMenuItem(
                                  value: a.id,
                                  child: Text(a.accountName,
                                      overflow: TextOverflow.ellipsis),
                                ))
                            .toList(),
                        onChanged: (v) =>
                            setState(() => _selectedBankAccountId = v),
                      ),
                    ),
                    ElevatedButton.icon(
                      style: ElevatedButton.styleFrom(
                        minimumSize: const Size(0, 44),
                      ),
                      onPressed: reconAsync.isLoading
                          ? null
                          : () => _pickAndImportStatement(bankOptions),
                      icon: const Icon(Icons.upload_file_outlined, size: 18),
                      label: const Text('Upload Bank Statement (CSV/PDF)'),
                    ),
                  ],
                ),
              ],
            ),
            const SizedBox(height: 14),
            reconAsync.when(
              data: (preview) {
                if (preview == null) {
                  return const Text(
                    'Select a bank account and upload your CSV/PDF statement to review matches.',
                    style: TextStyle(color: AppTheme.textSecondary),
                  );
                }
                _syncSelectionsFromPreview(preview);

                final activeAccounts =
                    accounts.where((a) => a.isActive).toList();

                return Column(
                  crossAxisAlignment: CrossAxisAlignment.start,
                  children: [
                    Wrap(
                      spacing: 10,
                      runSpacing: 8,
                      crossAxisAlignment: WrapCrossAlignment.center,
                      children: [
                        _KpiChip(
                          label: 'Matched Vouchers (${preview.matchedVouchers})',
                          color: AppTheme.statusSuccess,
                        ),
                        _KpiChip(
                          label:
                              'Suggested Receipts (${preview.suggestedReceipts})',
                          color: AppTheme.primaryBlue,
                        ),
                        _KpiChip(
                          label:
                              'Suggested Payments (${preview.suggestedPayments})',
                          color: AppTheme.statusWarning,
                        ),
                        _KpiChip(
                          label: 'Unmatched (${preview.unmatched})',
                          color: AppTheme.textSecondary,
                        ),
                        const SizedBox(width: 8),
                        ElevatedButton.icon(
                          style: ElevatedButton.styleFrom(
                            minimumSize: const Size(0, 42),
                          ),
                          onPressed: _committing
                              ? null
                              : () => _commitSelected(preview),
                          icon: const Icon(Icons.check_circle_outline, size: 18),
                          label: const Text('Approve & Post Selected'),
                        ),
                      ],
                    ),
                    const SizedBox(height: 12),
                    SingleChildScrollView(
                      scrollDirection: Axis.horizontal,
                      child: DataTable(
                        headingRowColor:
                            WidgetStateProperty.all(AppTheme.bgPage),
                        columns: const [
                          DataColumn(label: Text('Use')),
                          DataColumn(label: Text('Date')),
                          DataColumn(label: Text('Narration')),
                          DataColumn(label: Text('Debit'), numeric: true),
                          DataColumn(label: Text('Credit'), numeric: true),
                          DataColumn(label: Text('Match Status')),
                          DataColumn(label: Text('Assigned Account')),
                        ],
                        rows: preview.lines.map((line) {
                          final checked =
                              _selectedRows[line.lineIndex] ?? false;
                          final color = _statusColor(line.matchStatus);
                          final dateStr =
                              line.txnDate.toIso8601String().split('T').first;
                          final selectedAcc =
                              _overrideAccountIds[line.lineIndex] ??
                                  line.suggestedAccountId;

                          return DataRow(cells: [
                            DataCell(Checkbox(
                              value: checked,
                              onChanged: (v) => setState(() {
                                _selectedRows[line.lineIndex] = v ?? false;
                              }),
                            )),
                            DataCell(Text(dateStr)),
                            DataCell(ConstrainedBox(
                              constraints: const BoxConstraints(maxWidth: 260),
                              child: Column(
                                mainAxisAlignment: MainAxisAlignment.center,
                                crossAxisAlignment: CrossAxisAlignment.start,
                                children: [
                                  Text(
                                    line.narration,
                                    overflow: TextOverflow.ellipsis,
                                    style: const TextStyle(
                                        fontWeight: FontWeight.w600),
                                  ),
                                  if (line.matchReason.isNotEmpty)
                                    Text(
                                      line.matchReason,
                                      overflow: TextOverflow.ellipsis,
                                      style: const TextStyle(
                                          fontSize: 11,
                                          color: AppTheme.textSecondary),
                                    ),
                                ],
                              ),
                            )),
                            DataCell(Text(line.debit > 0
                                ? '₹${line.debit.toStringAsFixed(2)}'
                                : '—')),
                            DataCell(Text(line.credit > 0
                                ? '₹${line.credit.toStringAsFixed(2)}'
                                : '—')),
                            DataCell(Container(
                              padding: const EdgeInsets.symmetric(
                                  horizontal: 8, vertical: 3),
                              decoration: BoxDecoration(
                                color: color.withAlpha(22),
                                borderRadius: BorderRadius.circular(12),
                                border: Border.all(color: color.withAlpha(90)),
                              ),
                              child: Text(
                                line.matchStatus == 'MatchedVoucher' &&
                                        (line.matchedVoucherNo ?? '')
                                            .isNotEmpty
                                    ? '${_statusLabel(line.matchStatus)} (${line.matchedVoucherNo})'
                                    : _statusLabel(line.matchStatus),
                                style: TextStyle(
                                  fontSize: 11.5,
                                  fontWeight: FontWeight.w700,
                                  color: color,
                                ),
                              ),
                            )),
                            DataCell(
                              line.matchStatus == 'MatchedVoucher'
                                  ? Text(line.matchedVoucherNo ?? 'Matched')
                                  : SizedBox(
                                      width: 220,
                                      child: activeAccounts.isEmpty
                                          ? Text(line.suggestedAccountName ??
                                              'Assign account')
                                          : DropdownButton<int?>(
                                              isExpanded: true,
                                              value: activeAccounts.any((a) =>
                                                      a.id == selectedAcc)
                                                  ? selectedAcc
                                                  : null,
                                              hint: Text(
                                                  line.suggestedAccountName ??
                                                      'Select Account'),
                                              items: activeAccounts
                                                  .map((a) =>
                                                      DropdownMenuItem<int?>(
                                                        value: a.id,
                                                        child: Text(
                                                          a.accountName,
                                                          overflow: TextOverflow
                                                              .ellipsis,
                                                        ),
                                                      ))
                                                  .toList(),
                                              onChanged: (v) => setState(() {
                                                _overrideAccountIds[
                                                    line.lineIndex] = v;
                                                if (v != null) {
                                                  _selectedRows[
                                                      line.lineIndex] = true;
                                                }
                                              }),
                                            ),
                                    ),
                            ),
                          ]);
                        }).toList(),
                      ),
                    ),
                  ],
                );
              },
              loading: () => const LinearProgressIndicator(minHeight: 2),
              error: (err, _) => Text(
                'Bank statement import failed: $err',
                style: const TextStyle(color: AppTheme.statusError),
              ),
            ),
          ],
        ),
      ),
    );
  }
}

class _KpiChip extends StatelessWidget {
  const _KpiChip({required this.label, required this.color});
  final String label;
  final Color color;

  @override
  Widget build(BuildContext context) {
    return Container(
      padding: const EdgeInsets.symmetric(horizontal: 10, vertical: 6),
      decoration: BoxDecoration(
        color: color.withAlpha(20),
        borderRadius: BorderRadius.circular(16),
        border: Border.all(color: color.withAlpha(90)),
      ),
      child: Text(
        label,
        style: TextStyle(
          fontSize: 12,
          fontWeight: FontWeight.w700,
          color: color,
        ),
      ),
    );
  }
}
