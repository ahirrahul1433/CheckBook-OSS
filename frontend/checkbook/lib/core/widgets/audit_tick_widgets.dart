import 'package:material_ui/material_ui.dart';
import '../../app/theme/theme.dart';
import '../utils/inr_format.dart';
import '../../features/sales/domain/invoice_models.dart';
import '../../features/vouchers/domain/voucher_models.dart';

class AuditPermissionHelper {
  AuditPermissionHelper._();

  static bool isAdminOrSuperAdmin(String? role) {
    final r = (role ?? '').trim().toLowerCase();
    return r == 'superadmin' || r == 'admin' || r == 'administrator';
  }

  static bool isAccountant(String? role) {
    return (role ?? '').trim().toLowerCase() == 'accountant';
  }

  static bool canAuditDocument({
    required String? role,
    required String? createdBy,
    required String? currentUsername,
  }) {
    if (isAdminOrSuperAdmin(role)) return true;
    if (!isAccountant(role)) return false;

    final creator = (createdBy ?? '').trim().toLowerCase();
    final actor = (currentUsername ?? '').trim().toLowerCase();
    if (actor.isEmpty) return false;
    if (creator.isNotEmpty && creator == actor) return false;
    return true;
  }

  static String _p2(int n) => n.toString().padLeft(2, '0');

  static String formatIstDateTime(DateTime utcOrLocal) {
    final ist = utcOrLocal.toUtc().add(const Duration(hours: 5, minutes: 30));
    return '${_p2(ist.day)}/${_p2(ist.month)}/${ist.year} ${_p2(ist.hour)}:${_p2(ist.minute)} IST';
  }

  static String buildTooltip({
    required bool isAudited,
    String? auditedBy,
    DateTime? auditedAt,
    String? unlockReason,
    required bool requiresReAudit,
    required String? role,
    String? createdBy,
    String? currentUsername,
  }) {
    if (isAudited) {
      final who = (auditedBy == null || auditedBy.isEmpty) ? 'Auditor' : auditedBy;
      final when = auditedAt != null ? ' at ${formatIstDateTime(auditedAt)}' : '';
      return 'Audited by $who$when. Locked against edit/delete.';
    }
    if (requiresReAudit) {
      final reason = (unlockReason == null || unlockReason.isEmpty)
          ? 'Unlocked & modified'
          : unlockReason;
      return 'Re-Audit Needed (last unlock: "$reason"). Click to re-audit.';
    }
    if (!canAuditDocument(
      role: role,
      createdBy: createdBy,
      currentUsername: currentUsername,
    )) {
      if (isAccountant(role) &&
          (createdBy ?? '').trim().isNotEmpty &&
          (createdBy ?? '').trim().toLowerCase() ==
              (currentUsername ?? '').trim().toLowerCase()) {
        return 'Maker-checker: ask another Accountant or Admin to audit your own entry.';
      }
      return 'Only Admin, SuperAdmin, or peer Accountant can audit.';
    }
    return 'Click to mark as Audited';
  }
}

class AuditTickCell extends StatelessWidget {
  const AuditTickCell({
    super.key,
    required this.isAudited,
    this.auditedBy,
    this.auditedAt,
    this.lastAuditUnlockReason,
    required this.requiresReAudit,
    this.createdBy,
    required this.userRole,
    required this.currentUsername,
    this.disabled = false,
    required this.onAudit,
    required this.onUnlock,
  });

  final bool isAudited;
  final String? auditedBy;
  final DateTime? auditedAt;
  final String? lastAuditUnlockReason;
  final bool requiresReAudit;
  final String? createdBy;
  final String? userRole;
  final String? currentUsername;
  final bool disabled;
  final VoidCallback onAudit;
  final VoidCallback onUnlock;

  @override
  Widget build(BuildContext context) {
    final isAdmin = AuditPermissionHelper.isAdminOrSuperAdmin(userRole);
    final canAudit = !disabled &&
        AuditPermissionHelper.canAuditDocument(
          role: userRole,
          createdBy: createdBy,
          currentUsername: currentUsername,
        );

    final tooltip = AuditPermissionHelper.buildTooltip(
      isAudited: isAudited,
      auditedBy: auditedBy,
      auditedAt: auditedAt,
      unlockReason: lastAuditUnlockReason,
      requiresReAudit: requiresReAudit,
      role: userRole,
      createdBy: createdBy,
      currentUsername: currentUsername,
    );

    if (isAudited) {
      return FittedBox(
        fit: BoxFit.scaleDown,
        alignment: Alignment.centerLeft,
        child: Row(
          mainAxisSize: MainAxisSize.min,
          children: [
            Tooltip(
              message: tooltip,
              child: Container(
                padding: const EdgeInsets.symmetric(horizontal: 8, vertical: 3),
                decoration: BoxDecoration(
                  color: AppTheme.statusSuccess.withValues(alpha: 0.12),
                  borderRadius: BorderRadius.circular(12),
                  border: Border.all(
                    color: AppTheme.statusSuccess.withValues(alpha: 0.45),
                  ),
                ),
                child: const Row(
                  mainAxisSize: MainAxisSize.min,
                  children: [
                    Icon(Icons.verified_rounded,
                        size: 14, color: AppTheme.statusSuccess),
                    SizedBox(width: 4),
                    Text(
                      'Audited',
                      style: TextStyle(
                        fontSize: 11,
                        fontWeight: FontWeight.w600,
                        color: AppTheme.statusSuccess,
                      ),
                    ),
                  ],
                ),
              ),
            ),
            if (isAdmin && !disabled) ...[
              const SizedBox(width: 4),
              Tooltip(
                message: 'Unlock Audit (Admin/SuperAdmin)',
                child: IconButton(
                  visualDensity: VisualDensity.compact,
                  padding: EdgeInsets.zero,
                  constraints: const BoxConstraints(minWidth: 28, minHeight: 28),
                  icon: const Icon(Icons.lock_open_outlined,
                      size: 16, color: AppTheme.statusWarning),
                  onPressed: onUnlock,
                ),
              ),
            ],
          ],
        ),
      );
    }

    return Tooltip(
      message: tooltip,
      child: InkWell(
        onTap: canAudit ? onAudit : null,
        borderRadius: BorderRadius.circular(12),
        child: Opacity(
          opacity: canAudit ? 1.0 : 0.45,
          child: Container(
            padding: const EdgeInsets.symmetric(horizontal: 8, vertical: 3),
            decoration: BoxDecoration(
              color: requiresReAudit
                  ? AppTheme.statusWarning.withValues(alpha: 0.14)
                  : AppTheme.bgPage,
              borderRadius: BorderRadius.circular(12),
              border: Border.all(
                color: requiresReAudit
                    ? AppTheme.statusWarning
                    : AppTheme.borderColor,
              ),
            ),
            child: FittedBox(
              fit: BoxFit.scaleDown,
              alignment: Alignment.centerLeft,
              child: Row(
                mainAxisSize: MainAxisSize.min,
                children: [
                  Icon(
                    requiresReAudit
                        ? Icons.warning_amber_rounded
                        : Icons.check_circle_outline,
                    size: 14,
                    color: requiresReAudit
                        ? AppTheme.statusWarning
                        : AppTheme.textSecondary,
                  ),
                  const SizedBox(width: 4),
                  Text(
                    requiresReAudit ? 'Re-Audit' : 'Pending',
                    style: TextStyle(
                      fontSize: 11,
                      fontWeight: FontWeight.w600,
                      color: requiresReAudit
                          ? AppTheme.statusWarning
                          : AppTheme.textSecondary,
                    ),
                  ),
                ],
              ),
            ),
          ),
        ),
      ),
    );
  }
}

Future<String?> showUnlockAuditDialog(
  BuildContext context, {
  required String documentLabel,
}) {
  return showDialog<String>(
    context: context,
    builder: (_) => _UnlockAuditDialog(documentLabel: documentLabel),
  );
}

class _UnlockAuditDialog extends StatefulWidget {
  const _UnlockAuditDialog({required this.documentLabel});

  final String documentLabel;

  @override
  State<_UnlockAuditDialog> createState() => _UnlockAuditDialogState();
}

class _UnlockAuditDialogState extends State<_UnlockAuditDialog> {
  final _ctrl = TextEditingController();
  final _formKey = GlobalKey<FormState>();

  @override
  void dispose() {
    _ctrl.dispose();
    super.dispose();
  }

  @override
  Widget build(BuildContext context) {
    return AlertDialog(
      title: Text('Unlock Audit — ${widget.documentLabel}'),
      content: ConstrainedBox(
        constraints: const BoxConstraints(maxWidth: 420),
        child: SizedBox(
          width: double.maxFinite,
          child: Form(
            key: _formKey,
            child: Column(
              mainAxisSize: MainAxisSize.min,
              crossAxisAlignment: CrossAxisAlignment.start,
              children: [
                const Text(
                  'Unlocking allows authorized editing or cancellation. The unlock reason is recorded permanently in the MCA Audit Trail.',
                ),
                const SizedBox(height: 12),
                TextFormField(
                  controller: _ctrl,
                  autofocus: true,
                  maxLines: 2,
                  decoration: const InputDecoration(
                    labelText: 'Unlock Reason (min 5 characters) *',
                    hintText: 'e.g. Correcting customer GSTIN or rate',
                    border: OutlineInputBorder(),
                  ),
                  validator: (v) {
                    if (v == null || v.trim().length < 5) {
                      return 'Reason must be at least 5 characters.';
                    }
                    return null;
                  },
                ),
              ],
            ),
          ),
        ),
      ),
      actions: [
        TextButton(
          onPressed: () => Navigator.of(context).pop(),
          child: const Text('Cancel'),
        ),
        ElevatedButton.icon(
          onPressed: () {
            if (_formKey.currentState!.validate()) {
              Navigator.of(context).pop(_ctrl.text.trim());
            }
          },
          icon: const Icon(Icons.lock_open, size: 16),
          label: const Text('Confirm Unlock'),
        ),
      ],
    );
  }
}

Future<({String newNumber, String reason})?> showRenumberDocumentDialog(
  BuildContext context, {
  required String currentNumber,
  required String label,
}) {
  return showDialog<({String newNumber, String reason})>(
    context: context,
    builder: (_) => _RenumberDocumentDialog(
      currentNumber: currentNumber,
      label: label,
    ),
  );
}

class _RenumberDocumentDialog extends StatefulWidget {
  const _RenumberDocumentDialog({
    required this.currentNumber,
    required this.label,
  });

  final String currentNumber;
  final String label;

  @override
  State<_RenumberDocumentDialog> createState() =>
      _RenumberDocumentDialogState();
}

class _RenumberDocumentDialogState extends State<_RenumberDocumentDialog> {
  static final _safeRegex = RegExp(r'^[A-Za-z0-9][A-Za-z0-9/_-]{0,49}$');
  late final TextEditingController _numCtrl;
  final _reasonCtrl = TextEditingController();
  final _formKey = GlobalKey<FormState>();

  @override
  void initState() {
    super.initState();
    _numCtrl = TextEditingController(text: widget.currentNumber);
  }

  @override
  void dispose() {
    _numCtrl.dispose();
    _reasonCtrl.dispose();
    super.dispose();
  }

  @override
  Widget build(BuildContext context) {
    return AlertDialog(
      title: Text('Renumber ${widget.label}'),
      content: ConstrainedBox(
        constraints: const BoxConstraints(maxWidth: 420),
        child: SizedBox(
          width: double.maxFinite,
          child: Form(
            key: _formKey,
            child: Column(
              mainAxisSize: MainAxisSize.min,
              children: [
                TextFormField(
                  controller: _numCtrl,
                  autofocus: true,
                  decoration: const InputDecoration(
                    labelText: 'New Document Number *',
                    hintText: 'Letters, digits, /, -, _ only',
                    border: OutlineInputBorder(),
                  ),
                  validator: (v) {
                    final val = (v ?? '').trim();
                    if (val.isEmpty) return 'Document number is required.';
                    if (!_safeRegex.hasMatch(val)) {
                      return 'Only letters, digits, /, -, _ allowed (max 50).';
                    }
                    return null;
                  },
                ),
                const SizedBox(height: 12),
                TextFormField(
                  controller: _reasonCtrl,
                  decoration: const InputDecoration(
                    labelText: 'Renumber Reason',
                    hintText: 'Recorded in Audit Trail',
                    border: OutlineInputBorder(),
                  ),
                ),
              ],
            ),
          ),
        ),
      ),
      actions: [
        TextButton(
          onPressed: () => Navigator.of(context).pop(),
          child: const Text('Cancel'),
        ),
        ElevatedButton(
          onPressed: () {
            if (_formKey.currentState!.validate()) {
              Navigator.of(context).pop((
                newNumber: _numCtrl.text.trim(),
                reason: _reasonCtrl.text.trim(),
              ));
            }
          },
          child: const Text('Save Number'),
        ),
      ],
    );
  }
}

Future<void> showInvoiceReadOnlyDialog(
  BuildContext context, {
  required InvoiceDto invoice,
  VoidCallback? onEdit,
  VoidCallback? onPrint,
}) {
  final dLocal = invoice.invoiceDate.toLocal();
  final dateStr =
      '${AuditPermissionHelper._p2(dLocal.day)}/${AuditPermissionHelper._p2(dLocal.month)}/${dLocal.year}';
  return showDialog<void>(
    context: context,
    builder: (ctx) => AlertDialog(
      title: Row(
        children: [
          Expanded(
            child: Text('${invoice.invoiceType} — ${invoice.invoiceNo}'),
          ),
          if (invoice.isAudited)
            Container(
              padding: const EdgeInsets.symmetric(horizontal: 10, vertical: 4),
              decoration: BoxDecoration(
                color: AppTheme.statusSuccess.withValues(alpha: 0.12),
                borderRadius: BorderRadius.circular(12),
              ),
              child: const Row(
                mainAxisSize: MainAxisSize.min,
                children: [
                  Icon(Icons.verified_rounded,
                      size: 16, color: AppTheme.statusSuccess),
                  SizedBox(width: 4),
                  Text('Audited & Locked',
                      style: TextStyle(
                          fontSize: 12,
                          color: AppTheme.statusSuccess,
                          fontWeight: FontWeight.w600)),
                ],
              ),
            ),
        ],
      ),
      content: ConstrainedBox(
        constraints: const BoxConstraints(maxWidth: 680),
        child: SizedBox(
          width: double.maxFinite,
          child: SingleChildScrollView(
          child: Column(
            crossAxisAlignment: CrossAxisAlignment.start,
            mainAxisSize: MainAxisSize.min,
            children: [
              if (invoice.isAudited)
                Container(
                  width: double.infinity,
                  margin: const EdgeInsets.only(bottom: 12),
                  padding: const EdgeInsets.all(10),
                  decoration: BoxDecoration(
                    color: AppTheme.statusSuccess.withValues(alpha: 0.08),
                    borderRadius: BorderRadius.circular(8),
                    border: Border.all(
                        color: AppTheme.statusSuccess.withValues(alpha: 0.3)),
                  ),
                  child: Text(
                    'Audited by ${invoice.auditedBy ?? 'Auditor'}${invoice.auditedAt != null ? ' at ${AuditPermissionHelper.formatIstDateTime(invoice.auditedAt!)}' : ''}. Editing and cancellation are disabled until unlocked by an Admin/SuperAdmin.',
                    style: const TextStyle(fontSize: 12),
                  ),
                ),
              Wrap(
                spacing: 24,
                runSpacing: 8,
                children: [
                  Text('Date: $dateStr',
                      style: const TextStyle(fontWeight: FontWeight.w600)),
                  Text('Party: ${invoice.partyName.isEmpty ? '—' : invoice.partyName}',
                      style: const TextStyle(fontWeight: FontWeight.w600)),
                  if (invoice.isCancelled)
                    const Text('Status: CANCELLED',
                        style: TextStyle(
                            color: AppTheme.statusError,
                            fontWeight: FontWeight.bold)),
                ],
              ),
              if (invoice.remarks.isNotEmpty) ...[
                const SizedBox(height: 6),
                Text('Remarks: ${invoice.remarks}',
                    style: const TextStyle(color: AppTheme.textSecondary)),
              ],
              const Divider(height: 20),
              if (invoice.items.isNotEmpty)
                SingleChildScrollView(
                  scrollDirection: Axis.horizontal,
                  child: DataTable(
                    headingRowHeight: 36,
                    dataRowMinHeight: 34,
                    dataRowMaxHeight: 42,
                    columns: const [
                      DataColumn(label: Text('Product')),
                      DataColumn(label: Text('Qty'), numeric: true),
                      DataColumn(label: Text('Rate'), numeric: true),
                      DataColumn(label: Text('GST %'), numeric: true),
                      DataColumn(label: Text('Amount'), numeric: true),
                    ],
                    rows: invoice.items
                        .map((it) => DataRow(cells: [
                              DataCell(Text(it.productName)),
                              DataCell(Text(it.freeQuantity > 0
                                  ? '${it.quantity} + ${it.freeQuantity}F'
                                  : it.quantity.toString())),
                              DataCell(Text(
                                formatInr(it.rate),
                                style: AppTheme.tabularNumber,
                              )),
                              DataCell(
                                  Text('${it.gstPercent.toStringAsFixed(1)}%')),
                              DataCell(Text(
                                formatInr(it.amount),
                                style: AppTheme.tabularNumber.copyWith(
                                    fontWeight: FontWeight.w600),
                              )),
                            ]))
                        .toList(),
                  ),
                ),
              const SizedBox(height: 12),
              Align(
                alignment: Alignment.centerRight,
                child: Text(
                  'Taxable: ${formatInr(invoice.grossAmount - invoice.discountAmount)}   |   Tax: ${formatInr(invoice.taxAmount)}   |   Net Total: ${formatInr(invoice.netAmount)}',
                  style: AppTheme.tabularNumber.copyWith(
                      fontWeight: FontWeight.w700),
                ),
              ),
            ],
          ),
        ),
        ),
      ),
      actions: [
        if (onPrint != null)
          OutlinedButton.icon(
            onPressed: onPrint,
            icon: const Icon(Icons.print_outlined, size: 16),
            label: const Text('Print'),
          ),
        if (onEdit != null && !invoice.isCancelled && !invoice.isAudited)
          ElevatedButton.icon(
            onPressed: () {
              Navigator.of(ctx).pop();
              onEdit();
            },
            icon: const Icon(Icons.edit_outlined, size: 16),
            label: const Text('Edit Bill'),
          ),
        TextButton(
          onPressed: () => Navigator.of(ctx).pop(),
          child: const Text('Close'),
        ),
      ],
    ),
  );
}

Future<void> showVoucherReadOnlyDialog(
  BuildContext context, {
  required VoucherResponseDto voucher,
  Map<int, String> accountNamesById = const {},
  VoidCallback? onEdit,
  VoidCallback? onPrint,
}) {
  final dLocal = voucher.voucherDate.toLocal();
  final dateStr =
      '${AuditPermissionHelper._p2(dLocal.day)}/${AuditPermissionHelper._p2(dLocal.month)}/${dLocal.year}';
  return showDialog<void>(
    context: context,
    builder: (ctx) => AlertDialog(
      title: Row(
        children: [
          Expanded(
            child: Text('${voucher.voucherType} — ${voucher.voucherNo}'),
          ),
          if (voucher.isAudited)
            Container(
              padding: const EdgeInsets.symmetric(horizontal: 10, vertical: 4),
              decoration: BoxDecoration(
                color: AppTheme.statusSuccess.withValues(alpha: 0.12),
                borderRadius: BorderRadius.circular(12),
              ),
              child: const Row(
                mainAxisSize: MainAxisSize.min,
                children: [
                  Icon(Icons.verified_rounded,
                      size: 16, color: AppTheme.statusSuccess),
                  SizedBox(width: 4),
                  Text('Audited & Locked',
                      style: TextStyle(
                          fontSize: 12,
                          color: AppTheme.statusSuccess,
                          fontWeight: FontWeight.w600)),
                ],
              ),
            ),
        ],
      ),
      content: ConstrainedBox(
        constraints: const BoxConstraints(maxWidth: 620),
        child: SizedBox(
          width: double.maxFinite,
          child: SingleChildScrollView(
          child: Column(
            crossAxisAlignment: CrossAxisAlignment.start,
            mainAxisSize: MainAxisSize.min,
            children: [
              if (voucher.isAudited)
                Container(
                  width: double.infinity,
                  margin: const EdgeInsets.only(bottom: 12),
                  padding: const EdgeInsets.all(10),
                  decoration: BoxDecoration(
                    color: AppTheme.statusSuccess.withValues(alpha: 0.08),
                    borderRadius: BorderRadius.circular(8),
                    border: Border.all(
                        color: AppTheme.statusSuccess.withValues(alpha: 0.3)),
                  ),
                  child: Text(
                    'Audited by ${voucher.auditedBy ?? 'Auditor'}${voucher.auditedAt != null ? ' at ${AuditPermissionHelper.formatIstDateTime(voucher.auditedAt!)}' : ''}. Locked against edit or reversal until unlocked by Admin.',
                    style: const TextStyle(fontSize: 12),
                  ),
                ),
              Wrap(
                spacing: 24,
                runSpacing: 6,
                children: [
                  Text('Date: $dateStr',
                      style: const TextStyle(fontWeight: FontWeight.w600)),
                  Text('Status: ${voucher.status}',
                      style: const TextStyle(fontWeight: FontWeight.w600)),
                  if (voucher.instrumentType != null &&
                      voucher.instrumentType!.isNotEmpty)
                    Text('Mode: ${voucher.instrumentType} ${voucher.instrumentNo ?? ''}'),
                ],
              ),
              if (voucher.narration.isNotEmpty) ...[
                const SizedBox(height: 6),
                Text('Narration: ${voucher.narration}',
                    style: const TextStyle(color: AppTheme.textSecondary)),
              ],
              const Divider(height: 20),
              SingleChildScrollView(
                scrollDirection: Axis.horizontal,
                child: DataTable(
                  headingRowHeight: 36,
                  dataRowMinHeight: 34,
                  dataRowMaxHeight: 42,
                  columns: const [
                    DataColumn(label: Text('Account')),
                    DataColumn(label: Text('Remarks')),
                    DataColumn(label: Text('Debit'), numeric: true),
                    DataColumn(label: Text('Credit'), numeric: true),
                  ],
                  rows: voucher.lines
                      .map((l) => DataRow(cells: [
                            DataCell(Text(
                              accountNamesById[l.accountId] ??
                                  'Account #${l.accountId}',
                            )),
                            DataCell(Text(l.remarks.isEmpty ? '—' : l.remarks)),
                            DataCell(Text(
                              l.debit > 0 ? formatInr(l.debit) : '—',
                              style: AppTheme.tabularNumber,
                            )),
                            DataCell(Text(
                              l.credit > 0 ? formatInr(l.credit) : '—',
                              style: AppTheme.tabularNumber,
                            )),
                          ]))
                      .toList(),
                ),
              ),
            ],
          ),
        ),
        ),
      ),
      actions: [
        if (onPrint != null)
          OutlinedButton.icon(
            onPressed: onPrint,
            icon: const Icon(Icons.print_outlined, size: 16),
            label: const Text('Print'),
          ),
        if (onEdit != null &&
            voucher.status.toLowerCase() != 'reversed' &&
            !voucher.isAudited &&
            !voucher.isAutoGenerated)
          ElevatedButton.icon(
            onPressed: () {
              Navigator.of(ctx).pop();
              onEdit();
            },
            icon: const Icon(Icons.edit_outlined, size: 16),
            label: const Text('Edit Voucher'),
          ),
        TextButton(
          onPressed: () => Navigator.of(ctx).pop(),
          child: const Text('Close'),
        ),
      ],
    ),
  );
}
