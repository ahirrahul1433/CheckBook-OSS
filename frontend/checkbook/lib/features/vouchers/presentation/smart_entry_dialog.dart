import 'package:flutter/services.dart';
import 'package:flutter_riverpod/flutter_riverpod.dart';
import 'package:material_ui/material_ui.dart';
import '../../../app/theme/theme.dart';
import '../../../core/shortcuts/app_shortcuts.dart';
import '../../../core/widgets/confirm_discard_dialog.dart';
import '../../../core/widgets/searchable_entity_dropdown.dart';
import '../../../core/widgets/smart_date_field.dart';
import '../../auth/presentation/auth_notifier.dart';
import '../../dashboard/presentation/dashboard_controller.dart';
import '../../parties/domain/party_models.dart';
import '../../parties/presentation/party_providers.dart';
import '../../parties/presentation/quick_add_account_dialog.dart';
import '../../parties/presentation/widgets/party_closing_balance_chip.dart';
import '../../reports/data/compliance_repository.dart';
import '../../reports/domain/compliance_models.dart';
import '../../reports/presentation/compliance_providers.dart';
import '../data/voucher_repository.dart';
import '../domain/cash_bank_filter.dart';
import '../domain/voucher_models.dart';
import 'voucher_providers.dart';

/// Shared inline warning banner for Income Tax cash transaction guards:
/// - Sec 40A(3): Cash payment > Rs. 10,000
/// - Sec 269ST: Cash receipt >= Rs. 2,00,000
class CashLimitWarningBanner extends StatelessWidget {
  const CashLimitWarningBanner({
    super.key,
    required this.isPayment,
    required this.isReceipt,
    required this.isCashMode,
    required this.amount,
  });

  final bool isPayment;
  final bool isReceipt;
  final bool isCashMode;
  final double amount;

  @override
  Widget build(BuildContext context) {
    if (!isCashMode || amount <= 0) return const SizedBox.shrink();

    String? title;
    String? message;
    if (isPayment && amount > 10000) {
      title = 'Income Tax Sec 40A(3) Cash Limit Warning (> ₹10,000)';
      message =
          'Paying more than ₹10,000 in Cash risks 100% expense disallowance. Prefer Bank/UPI/Cheque.';
    } else if (isReceipt && amount >= 200000) {
      title = 'Income Tax Sec 269ST Cash Limit Warning (≥ ₹2,00,000)';
      message =
          'Receiving ₹2,00,000 or more in Cash triggers a 100% penalty u/s 269ST. Collect via Bank/UPI.';
    }

    if (title == null || message == null) return const SizedBox.shrink();

    return Container(
      margin: const EdgeInsets.only(top: 12),
      padding: const EdgeInsets.all(12),
      decoration: BoxDecoration(
        color: AppTheme.statusError.withAlpha(20),
        borderRadius: BorderRadius.circular(8),
        border: Border.all(color: AppTheme.statusError.withAlpha(110)),
      ),
      child: Row(
        crossAxisAlignment: CrossAxisAlignment.start,
        children: [
          const Icon(Icons.warning_amber_rounded,
              color: AppTheme.statusError, size: 20),
          const SizedBox(width: 10),
          Expanded(
            child: Column(
              crossAxisAlignment: CrossAxisAlignment.start,
              children: [
                Text(
                  title,
                  style: const TextStyle(
                    fontWeight: FontWeight.w700,
                    fontSize: 13,
                    color: AppTheme.statusError,
                  ),
                ),
                const SizedBox(height: 2),
                Text(
                  message,
                  style: const TextStyle(
                    fontSize: 12,
                    color: AppTheme.textPrimary,
                  ),
                ),
              ],
            ),
          ),
        ],
      ),
    );
  }
}

enum SmartEntryTemplate {
  shopExpense(
    'Paid Shop Rent / Expense',
    'Record rent, electricity, freight or general business expense',
    Icons.storefront_outlined,
  ),
  boughtFixedAsset(
    'Bought Fixed Asset',
    'Add machinery, computer or furniture with automatic WDV block + ledger entry',
    Icons.precision_manufacturing_outlined,
  ),
  ownerDrawings(
    'Owner Personal Drawings',
    'Record money withdrawn by owner / proprietor for personal use',
    Icons.person_remove_outlined,
  ),
  ownerCapital(
    'Owner Capital Introduced',
    'Record personal funds invested into the business by proprietor / partner',
    Icons.savings_outlined,
  ),
  partnerRemuneration(
    'Partner Remuneration / Salary',
    'Record partner salary or staff remuneration payment',
    Icons.badge_outlined,
  ),
  bankCashTransfer(
    'Bank Cash Deposit / Withdrawal',
    'Move money between Cash drawer and Bank account cleanly',
    Icons.swap_horiz_rounded,
  );

  const SmartEntryTemplate(this.title, this.subtitle, this.icon);
  final String title;
  final String subtitle;
  final IconData icon;
}

Future<bool?> showSmartEntryDialog(
  BuildContext context, {
  SmartEntryTemplate? initialTemplate,
}) {
  return showDialog<bool>(
    context: context,
    useSafeArea: false,
    builder: (ctx) => SmartEntryDialog(initialTemplate: initialTemplate),
  );
}

class SmartEntryDialog extends ConsumerStatefulWidget {
  const SmartEntryDialog({super.key, this.initialTemplate});

  final SmartEntryTemplate? initialTemplate;

  @override
  ConsumerState<SmartEntryDialog> createState() => _SmartEntryDialogState();
}

class _SmartEntryDialogState extends ConsumerState<SmartEntryDialog> {
  final _formKey = GlobalKey<FormState>();
  final _amountCtrl = TextEditingController();
  final _notesCtrl = TextEditingController();
  final _assetNameCtrl = TextEditingController();

  late SmartEntryTemplate _template;
  String _paymentMode = 'Bank'; // Cash | Bank | UPI
  String _assetBlock = 'PlantMachinery15';
  bool _contraDepositToBank = true; // true = Cash -> Bank, false = Bank -> Cash
  int? _targetAccountId;
  int? _cashOrBankAccountId;
  DateTime _entryDate = DateTime.now();
  bool _saving = false;
  bool _isDirty = false;
  bool _allowPop = false;
  bool _confirmingDiscard = false;
  final List<AccountDto> _quickAddedAccounts = [];

  Future<void> _quickAddAccount({required bool cashBankOnly}) async {
    final defaultGroup = cashBankOnly
        ? (_paymentMode == 'Cash' ? 'Cash-in-hand' : 'Bank Accounts')
        : switch (_template) {
            SmartEntryTemplate.shopExpense => 'Indirect Expenses',
            SmartEntryTemplate.ownerDrawings => 'Partner Drawings',
            SmartEntryTemplate.ownerCapital => 'Capital Account',
            SmartEntryTemplate.partnerRemuneration => 'Partner Remuneration',
            _ => 'Indirect Expenses',
          };
    final res = await showQuickAddAccountDialog(
      context,
      defaultAccountGroup: defaultGroup,
      cashBankOnly: cashBankOnly,
      title: cashBankOnly
          ? 'Quick Add Cash / Bank Account'
          : 'Quick Add Account Ledger',
    );
    if (res == null || !mounted) return;
    setState(() {
      _quickAddedAccounts.removeWhere((a) => a.id == res.account.id);
      _quickAddedAccounts.add(res.account);
      if (cashBankOnly) {
        _cashOrBankAccountId = res.account.id;
      } else {
        _targetAccountId = res.account.id;
      }
    });
    _markDirty();
  }

  void _markDirty() {
    if (_isDirty) return;
    _isDirty = true;
    if (mounted) setState(() {});
  }

  Future<void> _requestClose() async {
    if (_saving || _confirmingDiscard) return;
    if (_isDirty) {
      _confirmingDiscard = true;
      try {
        final discard = await confirmDiscardChanges(context);
        if (!discard || !mounted) return;
      } finally {
        _confirmingDiscard = false;
      }
    }
    if (!mounted) return;
    setState(() {
      _isDirty = false;
      _allowPop = true;
    });
    WidgetsBinding.instance.addPostFrameCallback((_) {
      if (mounted) Navigator.of(context).pop(false);
    });
  }

  @override
  void initState() {
    super.initState();
    _template = widget.initialTemplate ?? SmartEntryTemplate.shopExpense;
  }

  @override
  void dispose() {
    _amountCtrl.dispose();
    _notesCtrl.dispose();
    _assetNameCtrl.dispose();
    super.dispose();
  }

  double get _amount => double.tryParse(_amountCtrl.text.trim()) ?? 0;

  bool get _isCashPaymentTemplate =>
      _template == SmartEntryTemplate.shopExpense ||
      _template == SmartEntryTemplate.boughtFixedAsset ||
      _template == SmartEntryTemplate.ownerDrawings ||
      _template == SmartEntryTemplate.partnerRemuneration;

  bool get _isCashReceiptTemplate =>
      _template == SmartEntryTemplate.ownerCapital;

  List<AccountDto> _resolveAccounts() {
    final base =
        ref.watch(accountsListProvider).asData?.value ?? const <AccountDto>[];
    if (_quickAddedAccounts.isEmpty) return base;
    return [
      ...base,
      for (final a in _quickAddedAccounts)
        if (!base.any((b) => b.id == a.id)) a,
    ];
  }

  AccountDto? _pickDefaultCashBank(List<AccountDto> accounts, bool wantCash) {
    final cashBankAccounts = accounts.where(isCashOrBankAccount).toList();
    if (cashBankAccounts.isEmpty) return null;
    final preferred = cashBankAccounts
        .where((a) => wantCash ? isCashAccount(a) : isBankAccount(a))
        .toList();
    if (preferred.isNotEmpty) return preferred.first;
    return cashBankAccounts.first;
  }

  AccountDto? _pickDefaultTargetAccount(List<AccountDto> accounts) {
    switch (_template) {
      case SmartEntryTemplate.shopExpense:
        return accounts.where((a) {
          final n = a.accountName.toLowerCase();
          final g = a.accountGroup.toLowerCase();
          return n.contains('rent') ||
              g.contains('indirect expenses') ||
              g.contains('expenses');
        }).firstOrNull;
      case SmartEntryTemplate.ownerDrawings:
        return accounts.where((a) {
          final n = a.accountName.toLowerCase();
          final g = a.accountGroup.toLowerCase();
          return n.contains('drawing') || g.contains('drawing');
        }).firstOrNull;
      case SmartEntryTemplate.ownerCapital:
        return accounts.where((a) {
          final n = a.accountName.toLowerCase();
          final g = a.accountGroup.toLowerCase();
          return n.contains('capital') || g.contains('capital');
        }).firstOrNull;
      case SmartEntryTemplate.partnerRemuneration:
        return accounts.where((a) {
          final n = a.accountName.toLowerCase();
          final g = a.accountGroup.toLowerCase();
          return n.contains('remuneration') ||
              n.contains('salary') ||
              g.contains('remuneration');
        }).firstOrNull;
      case SmartEntryTemplate.boughtFixedAsset:
      case SmartEntryTemplate.bankCashTransfer:
        return null;
    }
  }

  Future<void> _submit() async {
    if (_saving || !_formKey.currentState!.validate()) return;
    setState(() => _saving = true);

    try {
      final auth = ref.read(authNotifierProvider);
      final companyId =
          auth.activeContext?.company.id ?? auth.user?.companyId ?? 1;
      final fyId =
          (auth.activeContext?.financialYear['id'] as num?)?.toInt() ?? 1;
      final asyncAccounts = ref.read(accountsListProvider);
      final List<AccountDto> baseAccounts =
          asyncAccounts is AsyncData<List<AccountDto>>
              ? asyncAccounts.value
              : await ref.read(accountsListProvider.future);
      if (!mounted) return;

      final accounts = _quickAddedAccounts.isEmpty
          ? baseAccounts
          : [
              ...baseAccounts,
              for (final a in _quickAddedAccounts)
                if (!baseAccounts.any((b) => b.id == a.id)) a,
            ];

      final cashAcc = _pickDefaultCashBank(accounts, true);
      final bankAcc = _pickDefaultCashBank(accounts, false);
      final selectedCashOrBank = accounts
              .where((a) => a.id == _cashOrBankAccountId)
              .firstOrNull ??
          (_paymentMode == 'Cash' ? (cashAcc ?? bankAcc) : (bankAcc ?? cashAcc));

      if (_template == SmartEntryTemplate.boughtFixedAsset) {
        final dto = FixedAssetCreateDto(
          assetName: _assetNameCtrl.text.trim(),
          assetBlock: _assetBlock,
          purchaseDate: _entryDate,
          purchaseCost: _amount,
          postAccountingEntry: true,
          paidFromAccountId: selectedCashOrBank?.id,
          financialYearId: fyId,
        );
        await ref
            .read(complianceRepositoryProvider)
            .createFixedAsset(companyId, dto);
        if (!mounted) return;
        ref.invalidate(fixedAssetsProvider);
        ref.invalidate(vouchersListProvider);
        ref.invalidate(dashboardInitProvider);
        _allowPop = true;
        _isDirty = false;
        Navigator.of(context).pop(true);
        return;
      }

      late final VoucherCreateUpdateDto voucherDto;
      if (_template == SmartEntryTemplate.bankCashTransfer) {
        if (cashAcc == null || bankAcc == null) {
          throw Exception(
              'Both a Cash account and a Bank account are required for transfer.');
        }
        final drAcc = _contraDepositToBank ? bankAcc : cashAcc;
        final crAcc = _contraDepositToBank ? cashAcc : bankAcc;
        final defaultNarration = _contraDepositToBank
            ? 'Cash deposited into Bank'
            : 'Cash withdrawn from Bank';
        voucherDto = VoucherCreateUpdateDto(
          financialYearId: fyId,
          voucherDate: _entryDate,
          voucherType: 'Contra',
          narration: _notesCtrl.text.trim().isEmpty
              ? defaultNarration
              : _notesCtrl.text.trim(),
          status: 'Draft',
          instrumentType: 'Cash',
          lines: [
            VoucherLineDto(
              accountId: drAcc.id,
              debit: _amount,
              credit: 0,
              remarks: 'Contra Dr ${drAcc.accountName}',
            ),
            VoucherLineDto(
              accountId: crAcc.id,
              debit: 0,
              credit: _amount,
              remarks: 'Contra Cr ${crAcc.accountName}',
            ),
          ],
        );
      } else {
        final target = accounts
                .where((a) => a.id == _targetAccountId)
                .firstOrNull ??
            _pickDefaultTargetAccount(accounts);
        if (target == null || selectedCashOrBank == null) {
          throw Exception(
              'Please select valid Accounts before saving this entry.');
        }

        final isReceipt = _template == SmartEntryTemplate.ownerCapital;
        final voucherType = isReceipt ? 'Receipt' : 'Payment';
        final drAccount = isReceipt ? selectedCashOrBank : target;
        final crAccount = isReceipt ? target : selectedCashOrBank;
        voucherDto = VoucherCreateUpdateDto(
          financialYearId: fyId,
          voucherDate: _entryDate,
          voucherType: voucherType,
          narration: _notesCtrl.text.trim().isEmpty
              ? '${_template.title} - ${target.accountName}'
              : _notesCtrl.text.trim(),
          status: 'Draft',
          instrumentType: _paymentMode,
          lines: [
            VoucherLineDto(
              accountId: drAccount.id,
              debit: _amount,
              credit: 0,
              remarks: '$voucherType Dr ${drAccount.accountName}',
            ),
            VoucherLineDto(
              accountId: crAccount.id,
              debit: 0,
              credit: _amount,
              remarks: '$voucherType Cr ${crAccount.accountName}',
            ),
          ],
        );
      }

      final repo = ref.read(voucherRepositoryProvider);
      final created = await repo.createVoucher(voucherDto);
      if (!mounted) return;
      await repo.postVoucher(created.id);
      if (!mounted) return;

      ref.invalidate(vouchersListProvider);
      ref.invalidate(noticeShieldProvider);
      ref.invalidate(dashboardInitProvider);
      _allowPop = true;
      _isDirty = false;
      Navigator.of(context).pop(true);
    } catch (e) {
      if (!mounted) return;
      setState(() => _saving = false);
      ScaffoldMessenger.of(context).showSnackBar(
        SnackBar(
          backgroundColor: AppTheme.statusError,
          content: Text('Smart Entry failed: $e'),
        ),
      );
    }
  }

  @override
  Widget build(BuildContext context) {
    final accounts = _resolveAccounts();
    final cashBankAccounts = accounts.where(isCashOrBankAccount).toList();
    final nonCashBankAccounts =
        accounts.where((a) => !isCashOrBankAccount(a)).toList();

    final effectiveTarget =
        accounts.where((a) => a.id == _targetAccountId).firstOrNull ??
            _pickDefaultTargetAccount(accounts);
    final effectiveCashBank =
        cashBankAccounts.where((a) => a.id == _cashOrBankAccountId).firstOrNull ??
            _pickDefaultCashBank(accounts, _paymentMode == 'Cash');
    final parties = ref.watch(partiesListProvider).asData?.value ?? <PartyDto>[];
    final targetPartyId =
        resolvePartyIdForAccount(parties, effectiveTarget?.id);
    final cashBankPartyId =
        resolvePartyIdForAccount(parties, effectiveCashBank?.id);

    return PopScope(
      canPop: _allowPop || (!_isDirty && !_saving),
      onPopInvokedWithResult: (didPop, _) {
        if (!didPop) {
          _requestClose();
        }
      },
      child: CallbackShortcuts(
      bindings: <ShortcutActivator, VoidCallback>{
        const SingleActivator(LogicalKeyboardKey.escape): _requestClose,
        const SingleActivator(LogicalKeyboardKey.enter, control: true):
            _submit,
        const SingleActivator(LogicalKeyboardKey.enter, meta: true): _submit,
        const SingleActivator(LogicalKeyboardKey.keyS, control: true): _submit,
        const SingleActivator(LogicalKeyboardKey.keyS, meta: true): _submit,
      },
      child: AlertDialog(
        titlePadding: const EdgeInsets.fromLTRB(24, 18, 16, 8),
        title: Row(
          children: [
            const Icon(Icons.auto_awesome, color: AppTheme.primaryBlue, size: 22),
            const SizedBox(width: 8),
            const Expanded(
              child: Text('Smart Entry — Plain-English Guided Accounting'),
            ),
            ExcludeFocus(
              child: IconButton(
                tooltip: 'Close',
                onPressed: _saving ? null : _requestClose,
                icon: const Icon(Icons.close, size: 20),
              ),
            ),
          ],
        ),
        content: ConstrainedBox(
          constraints: const BoxConstraints(maxWidth: 680),
          child: SizedBox(
            width: double.maxFinite,
            child: FocusTraversalGroup(
            policy: WidgetOrderTraversalPolicy(),
            child: Form(
              key: _formKey,
              onChanged: _markDirty,
              child: SingleChildScrollView(
                child: Column(
                  mainAxisSize: MainAxisSize.min,
                  crossAxisAlignment: CrossAxisAlignment.stretch,
                  children: [
                    Text(
                      'Choose what happened — CheckBook automatically prepares balanced entries and checks tax rules.',
                      style: Theme.of(context).textTheme.bodySmall,
                    ),
                    const SizedBox(height: 12),
                    Wrap(
                      spacing: 8,
                      runSpacing: 8,
                      children: SmartEntryTemplate.values.map((t) {
                        final selected = _template == t;
                        return ChoiceChip(
                          avatar: Icon(
                            t.icon,
                            size: 16,
                            color: selected
                                ? AppTheme.primaryBlue
                                : AppTheme.textSecondary,
                          ),
                          label: Text(t.title),
                          selected: selected,
                          onSelected: (_) {
                            setState(() {
                              _template = t;
                              _targetAccountId = null;
                            });
                            _markDirty();
                          },
                        );
                      }).toList(),
                    ),
                    const SizedBox(height: 10),
                    Container(
                      padding: const EdgeInsets.symmetric(
                          horizontal: 12, vertical: 8),
                      decoration: BoxDecoration(
                        color: AppTheme.bgPage,
                        borderRadius: BorderRadius.circular(8),
                        border: Border.all(color: AppTheme.borderColor),
                      ),
                      child: Text(
                        _template.subtitle,
                        style: const TextStyle(
                            fontSize: 12.5, color: AppTheme.textSecondary),
                      ),
                    ),
                    const SizedBox(height: 14),
                    if (_template == SmartEntryTemplate.boughtFixedAsset) ...[
                      Row(
                        children: [
                          Expanded(
                            flex: 2,
                            child: TextFormField(
                              controller: _assetNameCtrl,
                              autofocus: true,
                              decoration: const InputDecoration(
                                labelText: 'Asset Name (e.g., Delivery Van / Billing PC) *',
                              ),
                              validator: (v) =>
                                  (v == null || v.trim().isEmpty)
                                      ? 'Required'
                                      : null,
                            ),
                          ),
                          const SizedBox(width: 12),
                          Expanded(
                            child: DropdownButtonFormField<String>(
                              isExpanded: true,
                              initialValue: _assetBlock,
                              decoration: const InputDecoration(
                                labelText: 'Tax WDV Block',
                              ),
                              items: const [
                                DropdownMenuItem(
                                    value: 'PlantMachinery15',
                                    child: Text('Plant & Machinery (15%)')),
                                DropdownMenuItem(
                                    value: 'Computers40',
                                    child: Text('Computers & IT (40%)')),
                                DropdownMenuItem(
                                    value: 'Furniture10',
                                    child: Text('Furniture & Fixtures (10%)')),
                                DropdownMenuItem(
                                    value: 'Buildings10',
                                    child: Text('Buildings (10%)')),
                              ],
                              onChanged: (v) => setState(
                                  () => _assetBlock = v ?? 'PlantMachinery15'),
                            ),
                          ),
                        ],
                      ),
                      const SizedBox(height: 12),
                    ] else if (_template ==
                        SmartEntryTemplate.bankCashTransfer) ...[
                      SegmentedButton<bool>(
                        segments: const [
                          ButtonSegment(
                              value: true, label: Text('Cash Deposited to Bank')),
                          ButtonSegment(
                              value: false,
                              label: Text('Cash Withdrawn from Bank')),
                        ],
                        selected: {_contraDepositToBank},
                        onSelectionChanged: (s) {
                          setState(() => _contraDepositToBank = s.first);
                          _markDirty();
                        },
                      ),
                      const SizedBox(height: 12),
                    ] else ...[
                      SearchableDropdownField<AccountDto>(
                        items: nonCashBankAccounts.isNotEmpty
                            ? nonCashBankAccounts
                            : accounts,
                        value: effectiveTarget,
                        label: switch (_template) {
                          SmartEntryTemplate.shopExpense =>
                            'Which Expense Category? *',
                          SmartEntryTemplate.ownerDrawings =>
                            'Owner Drawings Account *',
                          SmartEntryTemplate.ownerCapital =>
                            'Owner Capital Account *',
                          SmartEntryTemplate.partnerRemuneration =>
                            'Remuneration / Salary Account *',
                          _ => 'Account *',
                        },
                        hintText: 'Search account...',
                        labelBuilder: (a) =>
                            '${a.accountName} (${a.accountGroup})',
                        onAddNew: () => _quickAddAccount(cashBankOnly: false),
                        addNewLabel: '+ Quick Add Account (Alt+C)',
                        quickAddTooltip: 'Quick Add Account (Alt+C)',
                        onChanged: (a) {
                          setState(() => _targetAccountId = a?.id);
                          _markDirty();
                        },
                      ),
                      if (targetPartyId != null) ...[
                        const SizedBox(height: 6),
                        Align(
                          alignment: Alignment.centerLeft,
                          child: PartyClosingBalanceChip(partyId: targetPartyId),
                        ),
                      ],
                      const SizedBox(height: 12),
                    ],
                    Row(
                      children: [
                        Expanded(
                          child: TextFormField(
                            controller: _amountCtrl,
                            autofocus:
                                _template != SmartEntryTemplate.boughtFixedAsset,
                            decoration: const InputDecoration(
                                labelText: 'Amount (₹) *'),
                            keyboardType: const TextInputType.numberWithOptions(
                                decimal: true),
                            onChanged: (_) => setState(() {}),
                            validator: (v) {
                              final n = double.tryParse((v ?? '').trim()) ?? 0;
                              return n <= 0 ? 'Enter amount > 0' : null;
                            },
                          ),
                        ),
                        const SizedBox(width: 12),
                        if (_template != SmartEntryTemplate.bankCashTransfer) ...[
                          Expanded(
                            child: DropdownButtonFormField<String>(
                              initialValue: _paymentMode,
                              decoration: const InputDecoration(
                                  labelText: 'Paid / Received Via'),
                              items: const [
                                DropdownMenuItem(
                                    value: 'Bank', child: Text('Bank / NEFT')),
                                DropdownMenuItem(
                                    value: 'UPI', child: Text('UPI')),
                                DropdownMenuItem(
                                    value: 'Cash', child: Text('Cash')),
                              ],
                              onChanged: (v) {
                                setState(() {
                                  _paymentMode = v ?? 'Bank';
                                  _cashOrBankAccountId = null;
                                });
                                _markDirty();
                              },
                            ),
                          ),
                          const SizedBox(width: 12),
                          Expanded(
                            child: SearchableDropdownField<AccountDto>(
                              items: cashBankAccounts,
                              value: effectiveCashBank,
                              label: 'Cash / Bank Account',
                              hintText: cashBankAccounts.isEmpty
                                  ? 'No Cash / Bank ledger'
                                  : 'Search cash / bank...',
                              labelBuilder: (a) => a.accountName,
                              subtitleBuilder: (a) => a.accountGroup,
                              onAddNew: () =>
                                  _quickAddAccount(cashBankOnly: true),
                              addNewLabel: '+ Quick Add Cash / Bank (Alt+C)',
                              quickAddTooltip:
                                  'Quick Add Cash / Bank Account (Alt+C)',
                              onChanged: (a) {
                                setState(
                                    () => _cashOrBankAccountId = a?.id);
                                _markDirty();
                              },
                            ),
                          ),
                        ],
                      ],
                    ),
                    if (_template != SmartEntryTemplate.bankCashTransfer &&
                        cashBankPartyId != null) ...[
                      const SizedBox(height: 6),
                      Align(
                        alignment: Alignment.centerLeft,
                        child: PartyClosingBalanceChip(partyId: cashBankPartyId),
                      ),
                    ],
                    const SizedBox(height: 12),
                    Row(
                      children: [
                        Expanded(
                          child: SmartDateField(
                            label: 'Entry Date',
                            value: _entryDate,
                            firstDate: DateTime(2020),
                            lastDate: DateTime(2035),
                            onChanged: (d) {
                              if (d != null) {
                                setState(() => _entryDate = d);
                                _markDirty();
                              }
                            },
                          ),
                        ),
                        const SizedBox(width: 12),
                        Expanded(
                          flex: 2,
                          child: TextFormField(
                            controller: _notesCtrl,
                            decoration: const InputDecoration(
                                labelText: 'Simple Note / Reference'),
                          ),
                        ),
                      ],
                    ),
                    CashLimitWarningBanner(
                      isPayment: _isCashPaymentTemplate,
                      isReceipt: _isCashReceiptTemplate,
                      isCashMode: _paymentMode == 'Cash',
                      amount: _amount,
                    ),
                  ],
                ),
              ),
            ),
          ),
          ),
        ),
        actions: [
          ExcludeFocus(
            child: TextButton(
              onPressed: _saving ? null : _requestClose,
              child: const Text('Cancel'),
            ),
          ),
          ShortcutTooltip.fromId(
            shortcutId: 'vouchers.save',
            fallbackLabel: 'Save & Post Entry',
            child: ElevatedButton.icon(
              onPressed: _saving ? null : _submit,
              icon: _saving
                  ? const SizedBox(
                      width: 16,
                      height: 16,
                      child: CircularProgressIndicator(
                          strokeWidth: 2, color: Colors.white),
                    )
                  : const Icon(Icons.check, size: 18),
              label: const Text('Save & Post'),
            ),
          ),
        ],
      ),
      ),
    );
  }
}
