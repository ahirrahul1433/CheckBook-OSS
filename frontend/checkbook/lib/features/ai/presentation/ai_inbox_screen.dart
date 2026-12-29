import 'dart:convert';
import 'package:file_picker/file_picker.dart';
import 'package:flutter/services.dart';
import 'package:material_ui/material_ui.dart';
import 'package:flutter_riverpod/flutter_riverpod.dart';
import 'package:phosphoricons_flutter/phosphoricons_flutter.dart';
import '../../../app/theme/theme.dart';
import '../../../core/l10n/app_strings.dart';
import '../../../core/shortcuts/app_shortcuts.dart';
import '../../auth/presentation/auth_notifier.dart';
import '../data/ai_repository.dart';
import '../domain/ai_models.dart';
import 'ai_providers.dart';

class AiInboxScreen extends ConsumerStatefulWidget {
  const AiInboxScreen({super.key});

  @override
  ConsumerState<AiInboxScreen> createState() => _AiInboxScreenState();
}

class _AiInboxScreenState extends ConsumerState<AiInboxScreen> {
  // 0 = AI Drafts, 1 = Owner Approvals
  int _selectedQueueTab = 0;
  // 1 = PendingReview, 2 = Approved, 3 = Rejected
  int _selectedStatus = 1;
  int _selectedCardIndex = 0;
  int? _busyDraftId;
  bool _uploadingMedia = false;

  String _approvalStatusFilter = 'Pending';
  int? _busyApprovalId;

  static const int _maxMediaBytes = 15 * 1024 * 1024;

  void _refresh() {
    ref.invalidate(aiDraftsProvider(_selectedStatus));
    ref.invalidate(aiPendingCountProvider);
    ref.invalidate(ownerApprovalsProvider(_approvalStatusFilter));
  }

  Future<void> _approveApproval(ApprovalRequestDto req) async {
    setState(() => _busyApprovalId = req.id);
    try {
      await ref.read(aiRepositoryProvider).approveRequest(req.id);
      if (!mounted) return;
      ScaffoldMessenger.of(context).showSnackBar(
        SnackBar(
          backgroundColor: AppTheme.statusSuccess,
          content: Text('Approved ${req.entityType} #${req.entityId}.'),
        ),
      );
      _refresh();
    } catch (e) {
      if (!mounted) return;
      ScaffoldMessenger.of(context).showSnackBar(
        SnackBar(
          backgroundColor: AppTheme.statusError,
          content: Text('Approve failed: $e'),
        ),
      );
    } finally {
      if (mounted) setState(() => _busyApprovalId = null);
    }
  }

  Future<void> _rejectApproval(ApprovalRequestDto req) async {
    setState(() => _busyApprovalId = req.id);
    try {
      await ref.read(aiRepositoryProvider).rejectRequest(req.id);
      if (!mounted) return;
      ScaffoldMessenger.of(context).showSnackBar(
        SnackBar(content: Text('Rejected ${req.entityType} #${req.entityId}.')),
      );
      _refresh();
    } catch (e) {
      if (!mounted) return;
      ScaffoldMessenger.of(context).showSnackBar(
        SnackBar(
          backgroundColor: AppTheme.statusError,
          content: Text('Reject failed: $e'),
        ),
      );
    } finally {
      if (mounted) setState(() => _busyApprovalId = null);
    }
  }

  Future<void> _uploadBillImage() async {
    final file = await FilePicker.pickFile(
      type: FileType.custom,
      allowedExtensions: const ['jpg', 'jpeg', 'png', 'webp', 'pdf'],
    );
    if (file == null) return;
    final bytes = await file.readAsBytes();
    if (bytes.isEmpty) return;
    if (bytes.length > _maxMediaBytes) {
      if (!mounted) return;
      ScaffoldMessenger.of(context).showSnackBar(
        const SnackBar(
          backgroundColor: AppTheme.statusError,
          content: Text('Bill file exceeds maximum size of 15 MB.'),
        ),
      );
      return;
    }

    setState(() => _uploadingMedia = true);
    try {
      final draft = await ref
          .read(aiRepositoryProvider)
          .ingestBillImage(bytes, file.name);
      if (!mounted) return;
      setState(() => _selectedStatus = 1);
      _refresh();
      ScaffoldMessenger.of(context).showSnackBar(
        SnackBar(
          backgroundColor: AppTheme.statusSuccess,
          content: Text('Extracted Bill Draft #${draft.id}: ${draft.summary}'),
        ),
      );
    } catch (e) {
      if (!mounted) return;
      ScaffoldMessenger.of(context).showSnackBar(
        SnackBar(
          backgroundColor: AppTheme.statusError,
          content: Text('Bill upload failed: $e'),
        ),
      );
    } finally {
      if (mounted) setState(() => _uploadingMedia = false);
    }
  }

  Future<void> _uploadBankStatement() async {
    final file = await FilePicker.pickFile(
      type: FileType.custom,
      allowedExtensions: const ['csv', 'pdf'],
    );
    if (file == null) return;
    final bytes = await file.readAsBytes();
    if (bytes.isEmpty) return;
    if (bytes.length > _maxMediaBytes) {
      if (!mounted) return;
      ScaffoldMessenger.of(context).showSnackBar(
        const SnackBar(
          backgroundColor: AppTheme.statusError,
          content: Text('Bank statement file exceeds maximum size of 15 MB.'),
        ),
      );
      return;
    }

    setState(() => _uploadingMedia = true);
    try {
      final res = await ref
          .read(aiRepositoryProvider)
          .ingestBankStatement(bytes, file.name);
      if (!mounted) return;
      setState(() => _selectedStatus = 1);
      _refresh();
      ScaffoldMessenger.of(context).showSnackBar(
        SnackBar(
          backgroundColor: AppTheme.statusSuccess,
          content: Text(
            'Created ${res.createdCount} drafts, ${res.duplicateCount} duplicates skipped',
          ),
        ),
      );
    } catch (e) {
      if (!mounted) return;
      ScaffoldMessenger.of(context).showSnackBar(
        SnackBar(
          backgroundColor: AppTheme.statusError,
          content: Text('Bank statement upload failed: $e'),
        ),
      );
    } finally {
      if (mounted) setState(() => _uploadingMedia = false);
    }
  }

  Future<void> _uploadCallAudio() async {
    final file = await FilePicker.pickFile(
      type: FileType.custom,
      allowedExtensions: const ['mp3', 'wav', 'm4a', 'ogg', 'webm', 'aac'],
    );
    if (file == null) return;
    final bytes = await file.readAsBytes();
    if (bytes.isEmpty) return;
    if (bytes.length > _maxMediaBytes) {
      if (!mounted) return;
      ScaffoldMessenger.of(context).showSnackBar(
        const SnackBar(
          backgroundColor: AppTheme.statusError,
          content: Text('Audio file exceeds maximum size of 15 MB.'),
        ),
      );
      return;
    }

    if (!mounted) return;
    final phoneCtrl = TextEditingController();
    final callerPhone = await showDialog<String?>(
      context: context,
      builder: (ctx) => AlertDialog(
        title: const Text('Call Audio Upload'),
        content: SizedBox(
          width: 380,
          child: TextField(
            controller: phoneCtrl,
            decoration: const InputDecoration(
              labelText: 'Caller Phone (optional)',
              hintText: 'e.g. 9876543210',
            ),
            keyboardType: TextInputType.phone,
          ),
        ),
        actions: [
          TextButton(
            onPressed: () => Navigator.of(ctx).pop(null),
            child: const Text('Cancel'),
          ),
          ElevatedButton(
            style: ElevatedButton.styleFrom(minimumSize: const Size(120, 40)),
            onPressed: () => Navigator.of(ctx).pop(phoneCtrl.text.trim()),
            child: const Text('Upload Audio'),
          ),
        ],
      ),
    );
    phoneCtrl.dispose();
    if (callerPhone == null) return;

    setState(() => _uploadingMedia = true);
    try {
      final draft = await ref.read(aiRepositoryProvider).ingestCallAudio(
            bytes,
            file.name,
            callerPhone: callerPhone.isEmpty ? null : callerPhone,
          );
      if (!mounted) return;
      setState(() => _selectedStatus = 1);
      _refresh();
      ScaffoldMessenger.of(context).showSnackBar(
        SnackBar(
          backgroundColor: AppTheme.statusSuccess,
          content:
              Text('Extracted Call Order Draft #${draft.id}: ${draft.summary}'),
        ),
      );
    } catch (e) {
      if (!mounted) return;
      ScaffoldMessenger.of(context).showSnackBar(
        SnackBar(
          backgroundColor: AppTheme.statusError,
          content: Text('Audio upload failed: $e'),
        ),
      );
    } finally {
      if (mounted) setState(() => _uploadingMedia = false);
    }
  }

  Future<void> _openIngestDialog() async {
    final created = await showDialog<bool>(
      context: context,
      builder: (ctx) => const _IngestTestModal(),
    );
    if (created == true) {
      setState(() => _selectedStatus = 1);
      _refresh();
    }
  }

  Future<void> _confirmAndApproveDraft(AiDraftSuggestionDto draft) async {
    final preview = _buildDraftPreview(draft);
    final confirmed = await showDialog<bool>(
      context: context,
      builder: (ctx) => AlertDialog(
        title: Text('Confirm ${draft.targetTypeLabel} (#${draft.id})'),
        content: SizedBox(
          width: 480,
          child: SingleChildScrollView(
            child: Column(
              mainAxisSize: MainAxisSize.min,
              crossAxisAlignment: CrossAxisAlignment.start,
              children: [
                Text(
                  'Target: ${draft.targetTypeLabel}',
                  style: const TextStyle(fontWeight: FontWeight.w600),
                ),
                const SizedBox(height: 6),
                Text(draft.summary),
                if (preview.partyOrAccount != null || preview.amount != null) ...[
                  const SizedBox(height: 10),
                  Container(
                    width: double.infinity,
                    padding: const EdgeInsets.all(10),
                    decoration: BoxDecoration(
                      color: Theme.of(context).scaffoldBackgroundColor,
                      borderRadius: BorderRadius.circular(6),
                      border: Border.all(
                        color: Theme.of(context).brightness == Brightness.dark
                            ? AppTheme.darkBorder
                            : AppTheme.borderColor,
                      ),
                    ),
                    child: Column(
                      crossAxisAlignment: CrossAxisAlignment.start,
                      children: [
                        if (preview.partyOrAccount != null)
                          Text(
                            'Party / Account: ${preview.partyOrAccount}',
                            style: const TextStyle(fontWeight: FontWeight.w500),
                          ),
                        if (preview.amount != null)
                          Text(
                            'Amount: ₹${preview.amount}',
                            style: const TextStyle(
                              fontWeight: FontWeight.w700,
                              color: AppTheme.primaryBlue,
                            ),
                          ),
                      ],
                    ),
                  ),
                ],
                if (preview.lines.isNotEmpty) ...[
                  const SizedBox(height: 12),
                  const Text(
                    'Parsed Lines / Accounts:',
                    style: TextStyle(fontWeight: FontWeight.w600, fontSize: 13),
                  ),
                  const SizedBox(height: 6),
                  ...preview.lines.map(
                    (line) => Padding(
                      padding: const EdgeInsets.only(bottom: 4),
                      child: Text('• $line', style: const TextStyle(fontSize: 13)),
                    ),
                  ),
                ],
              ],
            ),
          ),
        ),
        actions: [
          TextButton(
            onPressed: () => Navigator.of(ctx).pop(false),
            child: const Text('Cancel'),
          ),
          ElevatedButton.icon(
            style: ElevatedButton.styleFrom(
              backgroundColor: AppTheme.statusSuccess,
              minimumSize: const Size(140, 40),
            ),
            onPressed: () => Navigator.of(ctx).pop(true),
            icon: const Icon(Icons.check, size: 16),
            label: const Text('Confirm & Post'),
          ),
        ],
      ),
    );
    if (confirmed == true && mounted) {
      await _approveDraft(draft);
    }
  }

  ({String? partyOrAccount, String? amount, List<String> lines}) _buildDraftPreview(
      AiDraftSuggestionDto draft) {
    try {
      final decoded = jsonDecode(draft.payloadJson);
      if (decoded is! Map<String, dynamic>) {
        return (partyOrAccount: null, amount: null, lines: const []);
      }
      final partyOrAccount = (decoded['partyName'] ??
              decoded['customerName'] ??
              decoded['supplierName'] ??
              decoded['accountName'] ??
              decoded['party'] ??
              decoded['account'])
          ?.toString();
      final rawAmount = decoded['netAmount'] ??
          decoded['totalAmount'] ??
          decoded['grandTotal'] ??
          decoded['amount'] ??
          decoded['total'];
      String? amountStr;
      if (rawAmount is num) {
        amountStr = rawAmount.toStringAsFixed(2);
      } else if (rawAmount != null && rawAmount.toString().trim().isNotEmpty) {
        amountStr = rawAmount.toString().trim();
      }

      final lines = <String>[];
      final rawLines = decoded['items'] ?? decoded['lines'] ?? decoded['entries'];
      if (rawLines is List) {
        for (final entry in rawLines.take(8)) {
          if (entry is Map) {
            final name = entry['productName'] ??
                entry['itemName'] ??
                entry['accountName'] ??
                entry['name'] ??
                entry['description'] ??
                (entry['productId'] != null ? 'Product #${entry['productId']}' : null) ??
                (entry['accountId'] != null ? 'Account #${entry['accountId']}' : null);
            final qty = entry['quantity'] ?? entry['qty'];
            final rate = entry['rate'] ?? entry['price'];
            final debit = entry['debit'];
            final credit = entry['credit'];
            final lineAmt = entry['amount'] ?? entry['total'];

            final parts = <String>[];
            if (name != null) parts.add(name.toString());
            if (qty != null && rate != null) {
              parts.add('$qty × ₹$rate');
            } else if (qty != null) {
              parts.add('Qty: $qty');
            }
            if (debit is num && debit > 0) parts.add('Dr ₹${debit.toStringAsFixed(2)}');
            if (credit is num && credit > 0) parts.add('Cr ₹${credit.toStringAsFixed(2)}');
            if (lineAmt != null) parts.add('₹$lineAmt');
            if (parts.isNotEmpty) lines.add(parts.join(' · '));
          } else {
            lines.add(entry.toString());
          }
        }
        if (rawLines.length > 8) {
          lines.add('...and ${rawLines.length - 8} more line(s)');
        }
      } else {
        for (final key in const [
          'debitAccountName',
          'creditAccountName',
          'paymentMode',
          'voucherType',
          'invoiceNo',
          'narration',
          'remarks',
        ]) {
          final v = decoded[key];
          if (v != null && v.toString().trim().isNotEmpty) {
            lines.add('$key: ${v.toString().trim()}');
          }
        }
      }
      return (partyOrAccount: partyOrAccount, amount: amountStr, lines: lines);
    } catch (_) {
      return (partyOrAccount: null, amount: null, lines: const []);
    }
  }

  Future<void> _approveDraft(AiDraftSuggestionDto draft,
      {String? editedPayload}) async {
    setState(() => _busyDraftId = draft.id);
    try {
      await ref
          .read(aiRepositoryProvider)
          .approveDraft(draft.id, editedPayloadJson: editedPayload);
      if (!mounted) return;
      ScaffoldMessenger.of(context).showSnackBar(
        SnackBar(content: Text('Draft #${draft.id} approved and posted.')),
      );
      _refresh();
    } catch (e) {
      if (!mounted) return;
      ScaffoldMessenger.of(context).showSnackBar(
        SnackBar(
          backgroundColor: AppTheme.statusError,
          content: Text('Approve failed: $e'),
        ),
      );
    } finally {
      if (mounted) setState(() => _busyDraftId = null);
    }
  }

  Future<void> _openEditPayloadDialog(AiDraftSuggestionDto draft) async {
    final controller = TextEditingController(text: draft.payloadJson);
    final edited = await showDialog<String>(
      context: context,
      builder: (ctx) => AlertDialog(
        title: Text('Edit Draft #${draft.id} Payload'),
        content: SizedBox(
          width: 520,
          child: TextField(
            controller: controller,
            maxLines: 12,
            style: const TextStyle(fontFamily: 'monospace', fontSize: 12),
            decoration: const InputDecoration(
              labelText: 'Payload JSON',
              alignLabelWithHint: true,
            ),
          ),
        ),
        actions: [
          TextButton(
            onPressed: () => Navigator.of(ctx).pop(),
            child: const Text('Cancel'),
          ),
          ElevatedButton(
            style: ElevatedButton.styleFrom(minimumSize: const Size(140, 42)),
            onPressed: () => Navigator.of(ctx).pop(controller.text),
            child: const Text('Approve & Post'),
          ),
        ],
      ),
    );
    controller.dispose();

    if (edited != null && edited.trim().isNotEmpty) {
      await _approveDraft(draft, editedPayload: edited.trim());
    }
  }

  Future<void> _rejectDraft(AiDraftSuggestionDto draft) async {
    final controller = TextEditingController();
    final reason = await showDialog<String>(
      context: context,
      builder: (ctx) => AlertDialog(
        title: Text('Reject Draft #${draft.id}'),
        content: SizedBox(
          width: 400,
          child: TextField(
            controller: controller,
            maxLines: 3,
            decoration: const InputDecoration(
              labelText: 'Rejection Reason (optional)',
              hintText: 'e.g. Duplicate entry or wrong party',
            ),
          ),
        ),
        actions: [
          TextButton(
            onPressed: () => Navigator.of(ctx).pop(),
            child: const Text('Cancel'),
          ),
          ElevatedButton(
            style: ElevatedButton.styleFrom(
              backgroundColor: AppTheme.statusError,
              minimumSize: const Size(100, 42),
            ),
            onPressed: () => Navigator.of(ctx).pop(controller.text.trim()),
            child: const Text('Reject'),
          ),
        ],
      ),
    );
    controller.dispose();

    if (reason == null) return;

    setState(() => _busyDraftId = draft.id);
    try {
      await ref
          .read(aiRepositoryProvider)
          .rejectDraft(draft.id, reason: reason.isEmpty ? null : reason);
      if (!mounted) return;
      ScaffoldMessenger.of(context).showSnackBar(
        SnackBar(content: Text('Draft #${draft.id} rejected.')),
      );
      _refresh();
    } catch (e) {
      if (!mounted) return;
      ScaffoldMessenger.of(context).showSnackBar(
        SnackBar(
          backgroundColor: AppTheme.statusError,
          content: Text('Reject failed: $e'),
        ),
      );
    } finally {
      if (mounted) setState(() => _busyDraftId = null);
    }
  }

  @override
  Widget build(BuildContext context) {
    final draftsAsync = ref.watch(aiDraftsProvider(_selectedStatus));
    final drafts = draftsAsync.asData?.value ?? const <AiDraftSuggestionDto>[];
    final approvalsAsync =
        ref.watch(ownerApprovalsProvider(_approvalStatusFilter));
    final role = (ref.watch(authNotifierProvider).user?.role ?? '').toLowerCase();
    final isAdmin =
        role == 'admin' || role == 'superadmin' || role == 'administrator';

    return Focus(
      onKeyEvent: (node, event) {
        if (event is! KeyDownEvent) return KeyEventResult.ignored;
        final key = event.logicalKey;
        final ctrl = isPrimaryModifierPressed();
        final alt = isAltPressed();
        final shift = isShiftPressed();
        final typing = isTextInputFocused();

        if (alt && !shift && !ctrl && key == LogicalKeyboardKey.keyU) {
          _refresh();
          return KeyEventResult.handled;
        }
        if (!typing && !ctrl && !alt) {
          if (key == LogicalKeyboardKey.digit1) {
            setState(() { _selectedStatus = 1; _selectedCardIndex = 0; });
            return KeyEventResult.handled;
          }
          if (key == LogicalKeyboardKey.digit2) {
            setState(() { _selectedStatus = 2; _selectedCardIndex = 0; });
            return KeyEventResult.handled;
          }
          if (key == LogicalKeyboardKey.digit3) {
            setState(() { _selectedStatus = 3; _selectedCardIndex = 0; });
            return KeyEventResult.handled;
          }
          if (drafts.isNotEmpty) {
            if (key == LogicalKeyboardKey.arrowDown) {
              setState(() => _selectedCardIndex = (_selectedCardIndex + 1).clamp(0, drafts.length - 1));
              return KeyEventResult.handled;
            }
            if (key == LogicalKeyboardKey.arrowUp) {
              setState(() => _selectedCardIndex = (_selectedCardIndex - 1).clamp(0, drafts.length - 1));
              return KeyEventResult.handled;
            }
            if (_selectedStatus == 1 && _busyDraftId == null) {
              final selectedDraft = drafts[_selectedCardIndex.clamp(0, drafts.length - 1)];
              if (key == LogicalKeyboardKey.keyA && !shift) {
                _confirmAndApproveDraft(selectedDraft);
                return KeyEventResult.handled;
              }
              if (key == LogicalKeyboardKey.keyE && !shift) {
                _openEditPayloadDialog(selectedDraft);
                return KeyEventResult.handled;
              }
              if (key == LogicalKeyboardKey.delete && !shift) {
                _rejectDraft(selectedDraft);
                return KeyEventResult.handled;
              }
            }
          }
        }
        return KeyEventResult.ignored;
      },
      child: SingleChildScrollView(
      padding: const EdgeInsets.all(AppTheme.pagePadding),
      child: Column(
        crossAxisAlignment: CrossAxisAlignment.start,
        children: [
          // Header
          Wrap(
            spacing: 16,
            runSpacing: 12,
            alignment: WrapAlignment.spaceBetween,
            crossAxisAlignment: WrapCrossAlignment.center,
            children: [
              Column(
                crossAxisAlignment: CrossAxisAlignment.start,
                children: [
                  Text(ref.watch(appStringsProvider).aiDraftInbox,
                      style: Theme.of(context).textTheme.headlineMedium),
                  const SizedBox(height: 4),
                  Text(
                    'Review AI-extracted vouchers & invoices before posting to the ledger.',
                    style: Theme.of(context).textTheme.bodyMedium,
                  ),
                ],
              ),
              Wrap(
                spacing: 10,
                runSpacing: 8,
                children: [
                  OutlinedButton.icon(
                    onPressed: _refresh,
                    icon: const Icon(Icons.refresh, size: 16),
                    label: const Text('Refresh'),
                  ),
                  OutlinedButton.icon(
                    onPressed: _uploadingMedia ? null : _uploadBillImage,
                    icon: const Icon(Icons.document_scanner_outlined, size: 16),
                    label: const Text('Upload Bill Photo/PDF'),
                  ),
                  OutlinedButton.icon(
                    onPressed: _uploadingMedia ? null : _uploadBankStatement,
                    icon: const Icon(Icons.account_balance_outlined, size: 16),
                    label: const Text('Upload Bank Statement (CSV/PDF)'),
                  ),
                  OutlinedButton.icon(
                    onPressed: _uploadingMedia ? null : _uploadCallAudio,
                    icon: const Icon(Icons.mic_none_outlined, size: 16),
                    label: const Text('Upload Call Audio'),
                  ),
                  ElevatedButton.icon(
                    style: ElevatedButton.styleFrom(
                      minimumSize: const Size(210, 42),
                    ),
                    onPressed: _openIngestDialog,
                    icon: const Icon(PhosphorIconsRegular.paperPlaneTilt,
                        size: 16),
                    label: const Text('Test Bank SMS / Order Text'),
                  ),
                ],
              ),
            ],
          ),
          const SizedBox(height: 16),

          // Top queue switcher: AI Drafts vs Owner Approvals
          Wrap(
            spacing: 12,
            runSpacing: 8,
            crossAxisAlignment: WrapCrossAlignment.center,
            children: [
              SegmentedButton<int>(
                segments: const [
                  ButtonSegment(
                    value: 0,
                    icon: Icon(PhosphorIconsRegular.sparkle, size: 16),
                    label: Text('AI Drafts'),
                  ),
                  ButtonSegment(
                    value: 1,
                    icon: Icon(PhosphorIconsRegular.shieldCheck, size: 16),
                    label: Text('Owner Approvals'),
                  ),
                ],
                selected: {_selectedQueueTab},
                onSelectionChanged: (v) =>
                    setState(() => _selectedQueueTab = v.first),
              ),
            ],
          ),
          const SizedBox(height: 16),

          if (_selectedQueueTab == 1)
            _buildOwnerApprovalsSection(context, approvalsAsync, isAdmin)
          else ...[
            // Filter tabs
            SegmentedButton<int>(
              segments: [
                ButtonSegment(
                    value: 1,
                    label: Text(ref.watch(appStringsProvider).pendingReview)),
                ButtonSegment(
                    value: 2,
                    label: Text(ref.watch(appStringsProvider).approvedHistory)),
                const ButtonSegment(value: 3, label: Text('Rejected')),
              ],
              selected: {_selectedStatus},
              onSelectionChanged: (val) {
                setState(() => _selectedStatus = val.first);
              },
            ),
            const SizedBox(height: 20),

            // Drafts list
            draftsAsync.when(
              data: (drafts) {
                if (drafts.isEmpty) {
                  return Card(
                    child: Padding(
                      padding: const EdgeInsets.all(40),
                      child: Center(
                        child: Column(
                          mainAxisSize: MainAxisSize.min,
                          children: [
                            const Icon(PhosphorIconsRegular.tray,
                                size: 40, color: AppTheme.textMuted),
                            const SizedBox(height: 12),
                            Text(
                              ref.watch(appStringsProvider).noPendingDrafts,
                              style: Theme.of(context).textTheme.titleMedium,
                            ),
                            const SizedBox(height: 4),
                            Text(
                              'Use "Test Bank SMS / Order Text" to ingest a sample message.',
                              style: Theme.of(context).textTheme.bodySmall,
                            ),
                          ],
                        ),
                      ),
                    ),
                  );
                }

                return ListView.separated(
                  shrinkWrap: true,
                  physics: const NeverScrollableScrollPhysics(),
                  itemCount: drafts.length,
                  separatorBuilder: (ctx, idx) => const SizedBox(height: 12),
                  itemBuilder: (ctx, i) => _DraftCard(
                    draft: drafts[i],
                    isBusy: _busyDraftId == drafts[i].id,
                    onApprove: () => _confirmAndApproveDraft(drafts[i]),
                    onEditAndApprove: () => _openEditPayloadDialog(drafts[i]),
                    onReject: () => _rejectDraft(drafts[i]),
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
                      const Icon(Icons.error_outline,
                          color: AppTheme.statusError),
                      const SizedBox(width: 12),
                      Expanded(child: Text('Failed to load AI drafts: $err')),
                      TextButton(onPressed: _refresh, child: const Text('Retry')),
                    ],
                  ),
                ),
              ),
            ),
          ],
        ],
      ),
      ),
    );
  }

  Widget _buildOwnerApprovalsSection(
    BuildContext context,
    AsyncValue<List<ApprovalRequestDto>> approvalsAsync,
    bool isAdmin,
  ) {
    return Column(
      crossAxisAlignment: CrossAxisAlignment.start,
      children: [
        SegmentedButton<String>(
          segments: const [
            ButtonSegment(value: 'Pending', label: Text('Pending')),
            ButtonSegment(value: 'Approved', label: Text('Approved')),
            ButtonSegment(value: 'Rejected', label: Text('Rejected')),
            ButtonSegment(value: 'All', label: Text('All')),
          ],
          selected: {_approvalStatusFilter},
          onSelectionChanged: (v) =>
              setState(() => _approvalStatusFilter = v.first),
        ),
        const SizedBox(height: 16),
        approvalsAsync.when(
          data: (approvals) {
            if (approvals.isEmpty) {
              return Card(
                child: Padding(
                  padding: const EdgeInsets.all(36),
                  child: Center(
                    child: Text(
                      'No approval requests in "$_approvalStatusFilter" status.',
                      style: Theme.of(context).textTheme.bodyMedium,
                    ),
                  ),
                ),
              );
            }
            return ListView.separated(
              shrinkWrap: true,
              physics: const NeverScrollableScrollPhysics(),
              itemCount: approvals.length,
              separatorBuilder: (_, _) => const SizedBox(height: 10),
              itemBuilder: (_, idx) {
                final req = approvals[idx];
                final isPending = req.status.toLowerCase() == 'pending';
                final isBusy = _busyApprovalId == req.id;
                return Card(
                  child: Padding(
                    padding: const EdgeInsets.all(16),
                    child: Wrap(
                      spacing: 16,
                      runSpacing: 12,
                      alignment: WrapAlignment.spaceBetween,
                      crossAxisAlignment: WrapCrossAlignment.center,
                      children: [
                        Column(
                          crossAxisAlignment: CrossAxisAlignment.start,
                          children: [
                            Wrap(
                              spacing: 8,
                              crossAxisAlignment: WrapCrossAlignment.center,
                              children: [
                                Chip(
                                  label: Text(
                                      '${req.entityType} #${req.entityId}'),
                                  visualDensity: VisualDensity.compact,
                                ),
                                Chip(
                                  label: Text(req.status),
                                  visualDensity: VisualDensity.compact,
                                  backgroundColor: req.status == 'Approved'
                                      ? AppTheme.statusSuccess
                                          .withValues(alpha: 0.12)
                                      : req.status == 'Rejected'
                                          ? AppTheme.statusError
                                              .withValues(alpha: 0.12)
                                          : AppTheme.statusWarning
                                              .withValues(alpha: 0.12),
                                ),
                                Text(
                                  '₹${req.amount.toStringAsFixed(2)}',
                                  style: const TextStyle(
                                    fontWeight: FontWeight.w700,
                                    fontSize: 16,
                                    color: AppTheme.primaryBlue,
                                  ),
                                ),
                              ],
                            ),
                            const SizedBox(height: 6),
                            Text(
                              req.reason,
                              style: const TextStyle(
                                fontWeight: FontWeight.w600,
                                fontSize: 14,
                              ),
                            ),
                            const SizedBox(height: 4),
                            Text(
                              'Requested by ${req.requestedBy} · ${req.requestedAtUtc.toLocal().toIso8601String().split('T').first}'
                              '${req.reviewedBy != null ? ' · Reviewed by ${req.reviewedBy}' : ''}',
                              style: Theme.of(context).textTheme.bodySmall,
                            ),
                          ],
                        ),
                        if (isPending && isAdmin)
                          Wrap(
                            spacing: 8,
                            children: [
                              ElevatedButton.icon(
                                style: ElevatedButton.styleFrom(
                                  backgroundColor: AppTheme.statusSuccess,
                                  minimumSize: const Size(110, 38),
                                ),
                                onPressed: isBusy
                                    ? null
                                    : () => _approveApproval(req),
                                icon: const Icon(Icons.check, size: 16),
                                label: const Text('Approve'),
                              ),
                              OutlinedButton.icon(
                                style: OutlinedButton.styleFrom(
                                  foregroundColor: AppTheme.statusError,
                                ),
                                onPressed: isBusy
                                    ? null
                                    : () => _rejectApproval(req),
                                icon: const Icon(Icons.close, size: 16),
                                label: const Text('Reject'),
                              ),
                            ],
                          )
                        else if (isPending)
                          const Chip(
                            label: Text('Admin / Owner approval required'),
                            visualDensity: VisualDensity.compact,
                          ),
                      ],
                    ),
                  ),
                );
              },
            );
          },
          loading: () => const Card(
            child: Padding(
              padding: EdgeInsets.all(28),
              child: Center(child: CircularProgressIndicator(strokeWidth: 2)),
            ),
          ),
          error: (err, _) => Card(
            child: Padding(
              padding: const EdgeInsets.all(20),
              child: Text('Failed to load owner approvals: $err'),
            ),
          ),
        ),
      ],
    );
  }
}

class _DraftCard extends StatelessWidget {
  const _DraftCard({
    required this.draft,
    required this.isBusy,
    required this.onApprove,
    required this.onEditAndApprove,
    required this.onReject,
  });

  final AiDraftSuggestionDto draft;
  final bool isBusy;
  final VoidCallback onApprove;
  final VoidCallback onEditAndApprove;
  final VoidCallback onReject;

  @override
  Widget build(BuildContext context) {
    final confidencePct = (draft.confidenceScore * 100).toStringAsFixed(0);
    final isPending = draft.status == 1;

    return Card(
      child: Padding(
        padding: const EdgeInsets.all(AppTheme.cardPadding),
        child: Column(
          crossAxisAlignment: CrossAxisAlignment.start,
          children: [
            Row(
              children: [
                _Badge(
                    label: draft.sourceTypeLabel, color: AppTheme.primaryBlue),
                const SizedBox(width: 8),
                _Badge(
                    label: draft.targetTypeLabel,
                    color: Theme.of(context).brightness == Brightness.dark
                        ? const Color(0xFF93C5FD)
                        : AppTheme.primaryNavy),
                const SizedBox(width: 8),
                _Badge(
                  label: '$confidencePct% confidence',
                  color: draft.confidenceScore >= 0.8
                      ? AppTheme.statusSuccess
                      : AppTheme.statusWarning,
                ),
                if (draft.externalReference != null &&
                    draft.externalReference!.isNotEmpty) ...[
                  const SizedBox(width: 8),
                  _Badge(
                    label: 'Ref: ${draft.externalReference}',
                    color: AppTheme.textSecondary,
                  ),
                ],
                const Spacer(),
                Text('#${draft.id}',
                    style: Theme.of(context).textTheme.bodySmall),
              ],
            ),
            const SizedBox(height: 12),
            Text(
              draft.summary,
              style: Theme.of(context).textTheme.titleMedium,
            ),
            if (draft.sourcePreview.isNotEmpty) ...[
              const SizedBox(height: 6),
              Text(
                draft.sourcePreview,
                style: Theme.of(context).textTheme.bodySmall,
                maxLines: 2,
                overflow: TextOverflow.ellipsis,
              ),
            ],
            if (draft.rejectionReason != null &&
                draft.rejectionReason!.isNotEmpty) ...[
              const SizedBox(height: 8),
              Text(
                'Rejection reason: ${draft.rejectionReason}',
                style:
                    const TextStyle(fontSize: 12, color: AppTheme.statusError),
              ),
            ],
            if (draft.createdEntityType != null &&
                draft.createdEntityId != null) ...[
              const SizedBox(height: 8),
              Text(
                'Posted: ${draft.createdEntityType} #${draft.createdEntityId}',
                style: const TextStyle(
                  fontSize: 12,
                  fontWeight: FontWeight.w600,
                  color: AppTheme.statusSuccess,
                ),
              ),
            ],
            if (draft.targetType == 5 && isPending) ...[
              const SizedBox(height: 10),
              Container(
                width: double.infinity,
                padding:
                    const EdgeInsets.symmetric(horizontal: 10, vertical: 8),
                decoration: BoxDecoration(
                  color: AppTheme.statusWarning.withAlpha(20),
                  borderRadius: BorderRadius.circular(6),
                  border: Border.all(
                      color: AppTheme.statusWarning.withAlpha(90)),
                ),
                child: const Row(
                  children: [
                    Icon(Icons.info_outline,
                        size: 16, color: AppTheme.statusWarning),
                    SizedBox(width: 8),
                    Expanded(
                      child: Text(
                        'Assign Party/Account via Edit Payload before posting',
                        style: TextStyle(
                          fontSize: 12,
                          fontWeight: FontWeight.w500,
                          color: AppTheme.statusWarning,
                        ),
                      ),
                    ),
                  ],
                ),
              ),
            ],
            if (isPending) ...[
              const Divider(height: 20),
              Wrap(
                spacing: 10,
                runSpacing: 8,
                children: [
                  ElevatedButton.icon(
                    style: ElevatedButton.styleFrom(
                      backgroundColor: AppTheme.statusSuccess,
                      minimumSize: const Size(150, 38),
                    ),
                    onPressed: isBusy ? null : onApprove,
                    icon: const Icon(Icons.check, size: 16),
                    label: const Text('Approve & Post'),
                  ),
                  OutlinedButton.icon(
                    onPressed: isBusy ? null : onEditAndApprove,
                    icon: const Icon(Icons.edit_outlined, size: 16),
                    label: const Text('Edit Payload'),
                  ),
                  OutlinedButton.icon(
                    style: OutlinedButton.styleFrom(
                      foregroundColor: AppTheme.statusError,
                      side: const BorderSide(color: AppTheme.statusError),
                    ),
                    onPressed: isBusy ? null : onReject,
                    icon: const Icon(Icons.close, size: 16),
                    label: const Text('Reject'),
                  ),
                ],
              ),
            ],
          ],
        ),
      ),
    );
  }
}

class _Badge extends StatelessWidget {
  const _Badge({required this.label, required this.color});
  final String label;
  final Color color;

  @override
  Widget build(BuildContext context) {
    return Container(
      padding: const EdgeInsets.symmetric(horizontal: 8, vertical: 3),
      decoration: BoxDecoration(
        color: color.withAlpha(18),
        borderRadius: BorderRadius.circular(6),
        border: Border.all(color: color.withAlpha(65)),
      ),
      child: Text(
        label,
        style: TextStyle(
          fontSize: 11,
          fontWeight: FontWeight.w600,
          color: color,
        ),
      ),
    );
  }
}

class _IngestTestModal extends ConsumerStatefulWidget {
  const _IngestTestModal();

  @override
  ConsumerState<_IngestTestModal> createState() => _IngestTestModalState();
}

class _IngestTestModalState extends ConsumerState<_IngestTestModal> {
  final TextEditingController _textController = TextEditingController();
  final TextEditingController _phoneController = TextEditingController();
  String _mode = 'sms';
  bool _submitting = false;
  String? _error;

  @override
  void dispose() {
    _textController.dispose();
    _phoneController.dispose();
    super.dispose();
  }

  Future<void> _submit() async {
    final text = _textController.text.trim();
    if (text.isEmpty || _submitting) return;

    setState(() {
      _submitting = true;
      _error = null;
    });

    try {
      final repo = ref.read(aiRepositoryProvider);
      if (_mode == 'sms') {
        await repo.ingestBankSms(text);
      } else {
        await repo.ingestOrderText(
          text,
          callerPhone: _phoneController.text.trim(),
        );
      }
      if (!mounted) return;
      Navigator.of(context).pop(true);
    } catch (e) {
      if (!mounted) return;
      setState(() {
        _error = e.toString();
        _submitting = false;
      });
    }
  }

  @override
  Widget build(BuildContext context) {
    return AlertDialog(
      title: const Text('Test Bank SMS / Order Text'),
      content: SizedBox(
        width: 500,
        child: Column(
          mainAxisSize: MainAxisSize.min,
          crossAxisAlignment: CrossAxisAlignment.stretch,
          children: [
            SegmentedButton<String>(
              segments: const [
                ButtonSegment(value: 'sms', label: Text('Bank SMS')),
                ButtonSegment(value: 'order', label: Text('WhatsApp Order')),
              ],
              selected: {_mode},
              onSelectionChanged: (v) => setState(() => _mode = v.first),
            ),
            const SizedBox(height: 14),
            TextField(
              controller: _textController,
              maxLines: 4,
              decoration: InputDecoration(
                labelText: _mode == 'sms' ? 'Bank SMS Text' : 'Order Text',
                hintText: _mode == 'sms'
                    ? 'INR 15,000.00 credited to A/c XX1234 via UTR 456789012345 from Patel Traders'
                    : 'Send 10 tins Groundnut Oil 5L to Patel Kirana',
                alignLabelWithHint: true,
              ),
            ),
            if (_mode == 'order') ...[
              const SizedBox(height: 12),
              TextField(
                controller: _phoneController,
                decoration: const InputDecoration(
                  labelText: 'Caller Phone (optional)',
                  hintText: '+919876543210',
                ),
              ),
            ],
            if (_error != null) ...[
              const SizedBox(height: 10),
              Text(_error!,
                  style: const TextStyle(
                      color: AppTheme.statusError, fontSize: 12)),
            ],
          ],
        ),
      ),
      actions: [
        TextButton(
          onPressed: _submitting ? null : () => Navigator.of(context).pop(false),
          child: const Text('Cancel'),
        ),
        ElevatedButton(
          style: ElevatedButton.styleFrom(minimumSize: const Size(120, 42)),
          onPressed: _submitting ? null : _submit,
          child: Text(_submitting ? 'Ingesting…' : 'Ingest Draft'),
        ),
      ],
    );
  }
}
