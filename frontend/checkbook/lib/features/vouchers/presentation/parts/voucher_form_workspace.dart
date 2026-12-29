part of '../vouchers_screen.dart';

class VoucherFormWorkspace extends ConsumerStatefulWidget {
  const VoucherFormWorkspace({
    super.key,
    required this.voucherType,
    this.existingVoucher,
    this.wrapInDialog = true,
    this.isActiveTab = true,
    this.onClose,
    this.onDirtyChanged,
  });

  final String voucherType;
  final VoucherResponseDto? existingVoucher;
  final bool wrapInDialog;
  final bool isActiveTab;
  final ValueChanged<bool>? onClose;
  final ValueChanged<bool>? onDirtyChanged;

  @override
  ConsumerState<VoucherFormWorkspace> createState() =>
      _VoucherFormWorkspaceState();
}

class _VoucherFormWorkspaceState extends ConsumerState<VoucherFormWorkspace> {
  final _formKey = GlobalKey<FormState>();
  final _voucherNoCtrl = TextEditingController();
  final _amountCtrl = TextEditingController();
  final _instrumentNoCtrl = TextEditingController();
  final _narrationCtrl = TextEditingController();
  final _primaryAccountFocusNode = FocusNode();

  late String _voucherType;
  int? _selectedPrimaryAccountId;
  int? _selectedSecondaryAccountId;
  String _instrumentType = 'Cash';
  DateTime _voucherDate = DateTime.now();
  DateTime _instrumentDate = DateTime.now();
  bool _postImmediately = true;
  bool _saving = false;
  bool _prefilledAccounts = false;
  bool _isDirty = false;
  VoucherResponseDto? _editingVoucher;
  final List<AccountDto> _quickAddedAccounts = [];
  Timer? _autosaveTimer;
  DraftAutosaveEntry? _pendingDraft;
  DateTime? _draftSavedAt;
  bool _suppressDirty = false;

  Future<void> _quickAddAccount({
    required bool cashBankOnly,
    required bool isPrimary,
  }) async {
    final defaultGroup = cashBankOnly
        ? (_instrumentType == 'Cash' ? 'Cash-in-hand' : 'Bank Accounts')
        : (_isPayment ? 'Sundry Creditors' : 'Sundry Debtors');
    final res = await showQuickAddAccountDialog(
      context,
      defaultAccountGroup: defaultGroup,
      cashBankOnly: cashBankOnly,
      title: cashBankOnly
          ? 'Quick Add Cash / Bank Account'
          : 'Quick Add Account / Party',
    );
    if (res == null || !mounted) return;
    setState(() {
      _quickAddedAccounts.removeWhere((a) => a.id == res.account.id);
      _quickAddedAccounts.add(res.account);
      if (isPrimary) {
        _selectedPrimaryAccountId = res.account.id;
      } else {
        _selectedSecondaryAccountId = res.account.id;
      }
    });
    _markDirty();
  }

  bool get _isPayment => _voucherType.toLowerCase() == 'payment';
  bool get _isReceipt => _voucherType.toLowerCase() == 'receipt';
  bool get _isContra => _voucherType.toLowerCase() == 'contra';
  bool get _isCashBankMode => _isPayment || _isReceipt;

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

  String get _draftFormKey => 'voucher_$_voucherType';

  ({int companyId, int fyId})? _activeTenantIds() {
    final ctx = ref.read(authNotifierProvider).activeContext;
    final companyId = ctx?.company.id;
    final fyId = (ctx?.financialYear['id'] as num?)?.toInt();
    if (companyId == null || fyId == null) return null;
    return (companyId: companyId, fyId: fyId);
  }

  void _scheduleDraftAutosave() {
    if (_editingVoucher != null || widget.existingVoucher != null) return;
    _autosaveTimer?.cancel();
    _autosaveTimer = Timer(const Duration(seconds: 2), _saveDraftSnapshot);
  }

  Future<void> _saveDraftSnapshot() async {
    if (!mounted || _editingVoucher != null || widget.existingVoucher != null) {
      return;
    }
    final tenant = _activeTenantIds();
    if (tenant == null) return;

    final payload = <String, dynamic>{
      'voucherDate': _voucherDate.toIso8601String(),
      'primaryAccountId': _selectedPrimaryAccountId,
      'secondaryAccountId': _selectedSecondaryAccountId,
      'instrumentType': _instrumentType,
      'instrumentNo': _instrumentNoCtrl.text,
      'instrumentDate': _instrumentDate.toIso8601String(),
      'amount': _amountCtrl.text,
      'narration': _narrationCtrl.text,
      'postImmediately': _postImmediately,
    };

    await ref.read(draftAutosaveStorageProvider).saveDraft(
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
    if (_editingVoucher != null || widget.existingVoucher != null) return;
    final tenant = _activeTenantIds();
    if (tenant == null) return;
    final entry = await ref.read(draftAutosaveStorageProvider).loadDraft(
          companyId: tenant.companyId,
          fyId: tenant.fyId,
          formKey: _draftFormKey,
        );
    if (!mounted || entry == null) return;
    final p = entry.payload;
    final hasMeaningfulData = p['primaryAccountId'] != null ||
        p['secondaryAccountId'] != null ||
        (p['amount']?.toString().trim().isNotEmpty ?? false) ||
        (p['narration']?.toString().trim().isNotEmpty ?? false);
    if (hasMeaningfulData) {
      setState(() => _pendingDraft = entry);
    }
  }

  Future<void> _clearSavedDraft() async {
    _autosaveTimer?.cancel();
    final tenant = _activeTenantIds();
    if (tenant != null) {
      unawaited(ref.read(draftAutosaveStorageProvider).clearDraft(
            companyId: tenant.companyId,
            fyId: tenant.fyId,
            formKey: _draftFormKey,
          ));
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

    _suppressDirty = true;
    setState(() {
      final parsedDate = DateTime.tryParse(p['voucherDate']?.toString() ?? '');
      if (parsedDate != null) _voucherDate = parsedDate;
      _selectedPrimaryAccountId = (p['primaryAccountId'] as num?)?.toInt();
      _selectedSecondaryAccountId = (p['secondaryAccountId'] as num?)?.toInt();
      _instrumentType = p['instrumentType']?.toString() ?? _instrumentType;
      _instrumentNoCtrl.text = p['instrumentNo']?.toString() ?? '';
      final parsedInstDate =
          DateTime.tryParse(p['instrumentDate']?.toString() ?? '');
      if (parsedInstDate != null) _instrumentDate = parsedInstDate;
      _amountCtrl.text = p['amount']?.toString() ?? '';
      _narrationCtrl.text = p['narration']?.toString() ?? '';
      _postImmediately = p['postImmediately'] is bool
          ? p['postImmediately'] as bool
          : _postImmediately;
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
    _voucherType = widget.voucherType;
    final existing = widget.existingVoucher;
    if (existing != null) {
      _voucherType = existing.voucherType;
      _voucherNoCtrl.text =
          existing.voucherNo == 'DRAFT' ? '' : existing.voucherNo;
      _voucherDate = existing.voucherDate;
      _instrumentType = (existing.instrumentType != null &&
              existing.instrumentType!.isNotEmpty)
          ? existing.instrumentType!
          : 'Cash';
      _instrumentNoCtrl.text = existing.instrumentNo ?? '';
      _instrumentDate = existing.instrumentDate ?? existing.voucherDate;
      _narrationCtrl.text = existing.narration;
      _amountCtrl.text = existing.totalAmount.toStringAsFixed(2);
      _postImmediately = existing.status.toLowerCase() != 'draft';
    } else {
      Future.microtask(_checkPendingDraft);
    }
  }

  @override
  void didUpdateWidget(covariant VoucherFormWorkspace oldWidget) {
    super.didUpdateWidget(oldWidget);
    if (!oldWidget.isActiveTab && widget.isActiveTab) {
      WidgetsBinding.instance.addPostFrameCallback((_) {
        if (!mounted || !widget.isActiveTab) return;
        if (!FocusScope.of(context).hasFocus) {
          _primaryAccountFocusNode.requestFocus();
        }
      });
    }
  }

  @override
  void dispose() {
    _autosaveTimer?.cancel();
    _voucherNoCtrl.dispose();
    _amountCtrl.dispose();
    _instrumentNoCtrl.dispose();
    _narrationCtrl.dispose();
    _primaryAccountFocusNode.dispose();
    super.dispose();
  }

  List<AccountDto> _resolveAllAccounts({bool watch = false}) {
    final accountsAsync = watch
        ? ref.watch(accountsListProvider)
        : ref.read(accountsListProvider);
    final baseAccounts = accountsAsync.asData?.value ?? <AccountDto>[];
    if (baseAccounts.isNotEmpty) {
      return [
        ...baseAccounts,
        for (final a in _quickAddedAccounts)
          if (!baseAccounts.any((b) => b.id == a.id)) a,
      ];
    }
    final partiesAsync = watch
        ? ref.watch(partiesListProvider)
        : ref.read(partiesListProvider);
    final parties = partiesAsync.asData?.value ?? <PartyDto>[];
    final fromParties = parties
        .map((p) => AccountDto(
              id: p.accountId,
              accountCode: '',
              accountName: p.partyName,
              accountGroup: p.accountGroup.isNotEmpty
                  ? p.accountGroup
                  : (p.partyType == 'Supplier'
                      ? 'Sundry Creditors'
                      : 'Sundry Debtors'),
              isActive: true,
            ))
        .toList();
    return [
      ...fromParties,
      for (final a in _quickAddedAccounts)
        if (!fromParties.any((b) => b.id == a.id)) a,
    ];
  }

  Future<void> _submit() async {
    if (!_formKey.currentState!.validate()) return;
    final allAccounts = _resolveAllAccounts();
    final primary =
        allAccounts.where((a) => a.id == _selectedPrimaryAccountId).firstOrNull;
    final secondary = allAccounts
        .where((a) => a.id == _selectedSecondaryAccountId)
        .firstOrNull;

    if (primary == null) {
      ScaffoldMessenger.of(context).showSnackBar(
        SnackBar(
          backgroundColor: AppTheme.statusError,
          content: Text(_isCashBankMode
              ? 'Please select an Account.'
              : 'Please select a Debit Account.'),
        ),
      );
      return;
    }
    if (secondary == null) {
      ScaffoldMessenger.of(context).showSnackBar(
        SnackBar(
          backgroundColor: AppTheme.statusError,
          content: Text(_isCashBankMode
              ? 'Please select a Cash / Bank Account.'
              : 'Please select a Credit Account.'),
        ),
      );
      return;
    }
    if (primary.id == secondary.id) {
      ScaffoldMessenger.of(context).showSnackBar(
        const SnackBar(
          backgroundColor: AppTheme.statusError,
          content: Text('Debit and Credit accounts cannot be the same.'),
        ),
      );
      return;
    }

    final amount = double.tryParse(_amountCtrl.text.trim()) ?? 0;
    if (amount <= 0) {
      ScaffoldMessenger.of(context).showSnackBar(
        const SnackBar(
          backgroundColor: AppTheme.statusError,
          content: Text('Amount must be greater than 0.'),
        ),
      );
      return;
    }

    setState(() => _saving = true);

    final fyRaw = ref.read(authNotifierProvider).activeContext?.financialYear;
    final fyId = (fyRaw?['id'] as num?)?.toInt() ?? 1;

    final lines = _isPayment
        ? [
            VoucherLineDto(
              accountId: primary.id,
              debit: amount,
              credit: 0,
              remarks: 'Payment to ${primary.accountName}',
            ),
            VoucherLineDto(
              accountId: secondary.id,
              debit: 0,
              credit: amount,
              remarks: 'Paid via $_instrumentType',
            ),
          ]
        : (_isReceipt
            ? [
                VoucherLineDto(
                  accountId: secondary.id,
                  debit: amount,
                  credit: 0,
                  remarks: 'Received via $_instrumentType',
                ),
                VoucherLineDto(
                  accountId: primary.id,
                  debit: 0,
                  credit: amount,
                  remarks: 'Receipt from ${primary.accountName}',
                ),
              ]
            : [
                VoucherLineDto(
                  accountId: primary.id,
                  debit: amount,
                  credit: 0,
                  remarks: '$_voucherType Dr ${primary.accountName}',
                ),
                VoucherLineDto(
                  accountId: secondary.id,
                  debit: 0,
                  credit: amount,
                  remarks: '$_voucherType Cr ${secondary.accountName}',
                ),
              ]);

    final dto = VoucherCreateUpdateDto(
      financialYearId: fyId,
      voucherDate: _voucherDate,
      voucherType: _voucherType,
      voucherNo: _voucherNoCtrl.text.trim().isEmpty
          ? null
          : _voucherNoCtrl.text.trim(),
      narration: _narrationCtrl.text.trim(),
      status: 'Draft',
      instrumentType: _instrumentType,
      instrumentNo: _instrumentNoCtrl.text.trim().isEmpty
          ? null
          : _instrumentNoCtrl.text.trim(),
      instrumentDate: _instrumentType == 'Cash' ? null : _instrumentDate,
      lines: lines,
    );

    try {
      final repo = ref.read(voucherRepositoryProvider);
      final existing = _editingVoucher ?? widget.existingVoucher;
      if (existing != null) {
        if (existing.status.toLowerCase() == 'draft') {
          final updated = await repo.updateVoucher(existing.id, dto);
          _editingVoucher = updated;
          if (_postImmediately) {
            await repo.postVoucher(updated.id);
          }
        } else {
          await repo.amendVoucher(existing.id, dto);
        }
      } else {
        final created = await repo.createVoucher(dto);
        _editingVoucher = created;
        if (_postImmediately) {
          await repo.postVoucher(created.id);
        }
      }
      ref.invalidate(vouchersListProvider);
      ref.invalidate(pendingChequesProvider);
      invalidateAllReportProviders(ref);
      if (!mounted) return;
      await _clearSavedDraft();
      _clearDirty();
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

  @override
  Widget build(BuildContext context) {
    final allAccounts = _resolveAllAccounts(watch: true);
    final parties = ref.watch(partiesListProvider).asData?.value ?? <PartyDto>[];
    final primaryPartyId =
        resolvePartyIdForAccount(parties, _selectedPrimaryAccountId);
    final secondaryPartyId =
        resolvePartyIdForAccount(parties, _selectedSecondaryAccountId);
    final cashBankAccounts = allAccounts.where(isCashOrBankAccount).toList();
    final primaryChoices = _isContra ? cashBankAccounts : allAccounts;
    final secondaryChoices =
        (_isCashBankMode || _isContra) ? cashBankAccounts : allAccounts;
    final missingCashBank =
        (_isCashBankMode || _isContra) && cashBankAccounts.isEmpty;

    if (!_prefilledAccounts &&
        widget.existingVoucher != null &&
        allAccounts.isNotEmpty) {
      _prefilledAccounts = true;
      final existing = widget.existingVoucher!;
      int? foundPrimaryId;
      int? foundSecondaryId;
      if (_isPayment) {
        final drLine = existing.lines.where((l) => l.debit > 0).firstOrNull;
        final crLine = existing.lines.where((l) => l.credit > 0).firstOrNull;
        foundPrimaryId = drLine?.accountId;
        foundSecondaryId = crLine?.accountId;
      } else if (_isReceipt) {
        final drLine = existing.lines.where((l) => l.debit > 0).firstOrNull;
        final crLine = existing.lines.where((l) => l.credit > 0).firstOrNull;
        foundPrimaryId = crLine?.accountId;
        foundSecondaryId = drLine?.accountId;
      } else {
        final drLine = existing.lines.where((l) => l.debit > 0).firstOrNull;
        final crLine = existing.lines.where((l) => l.credit > 0).firstOrNull;
        foundPrimaryId = drLine?.accountId;
        foundSecondaryId = crLine?.accountId;
      }
      WidgetsBinding.instance.addPostFrameCallback((_) {
        if (mounted) {
          setState(() {
            _selectedPrimaryAccountId ??= foundPrimaryId;
            _selectedSecondaryAccountId ??= foundSecondaryId;
          });
        }
      });
    }

    final scaffold = CallbackShortcuts(
      bindings: <ShortcutActivator, VoidCallback>{
        if (widget.isActiveTab)
          const SingleActivator(LogicalKeyboardKey.escape): _requestClose,
        if (widget.isActiveTab)
          const SingleActivator(LogicalKeyboardKey.enter, control: true):
              _submit,
        if (widget.isActiveTab)
          const SingleActivator(LogicalKeyboardKey.enter, meta: true): _submit,
        if (widget.isActiveTab)
          const SingleActivator(LogicalKeyboardKey.keyS, control: true): _submit,
        if (widget.isActiveTab)
          const SingleActivator(LogicalKeyboardKey.keyS, meta: true): _submit,
      },
      child: Scaffold(
        backgroundColor: Theme.of(context).scaffoldBackgroundColor,
        body: FocusTraversalGroup(
          policy: WidgetOrderTraversalPolicy(),
          child: Form(
            key: _formKey,
            onChanged: _markDirty,
            child: Column(
              children: [
                // ── Crisp Header Bar ────────────────────────────────────────
                Container(
                  height: 60,
                  padding: const EdgeInsets.symmetric(horizontal: 20),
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
                  child: Row(
                    children: [
                      Builder(
                        builder: (ctx) {
                          final s = ref.watch(appStringsProvider);
                          final typeLabel = switch (_voucherType) {
                            'Payment' => s.newPayment,
                            'Receipt' => s.newReceipt,
                            'Contra' => s.newContra,
                            'Journal' => s.newJournal,
                            _ => 'New $_voucherType',
                          };
                          return Text(
                            widget.existingVoucher != null
                                ? 'Edit $_voucherType (${widget.existingVoucher!.voucherNo})'
                                : typeLabel,
                            style: Theme.of(ctx).textTheme.titleLarge,
                          );
                        },
                      ),
                      if (_draftSavedAt != null) ...[
                        const SizedBox(width: 10),
                        const DraftSavedPill(),
                      ],
                      const Spacer(),
                      ShortcutTooltip.fromId(
                        shortcutId: 'vouchers.save',
                        fallbackLabel: 'Save Voucher',
                        child: ElevatedButton.icon(
                          style: ElevatedButton.styleFrom(
                              minimumSize: const Size(125, 40)),
                          onPressed: _saving ? null : _submit,
                          icon: _saving
                              ? const SizedBox(
                                  width: 16,
                                  height: 16,
                                  child: CircularProgressIndicator(
                                      strokeWidth: 2, color: Colors.white),
                                )
                              : const Icon(Icons.save_outlined, size: 18),
                          label: Text(ref.watch(appStringsProvider).save),
                        ),
                      ),
                      const SizedBox(width: 8),
                      ExcludeFocus(
                        child: Tooltip(
                          message: 'Close  •  Esc',
                          child: IconButton(
                            icon: const Icon(Icons.close),
                            onPressed: _saving ? null : _requestClose,
                          ),
                        ),
                      ),
                    ],
                  ),
                ),
                if (_pendingDraft != null)
                  DraftRecoveryBanner(
                    savedAt: _pendingDraft!.savedAt,
                    onRestore: _restorePendingDraft,
                    onDiscard: _clearSavedDraft,
                  ),

                // ── Body ────────────────────────────────────────────────────
                Expanded(
                  child: SingleChildScrollView(
                    padding: const EdgeInsets.all(24),
                    child: Center(
                      child: ConstrainedBox(
                        constraints: const BoxConstraints(maxWidth: 720),
                        child: Card(
                          child: Padding(
                            padding: const EdgeInsets.all(24),
                            child: Column(
                              mainAxisSize: MainAxisSize.min,
                              children: [
                                if (_voucherType.toLowerCase() == 'journal' ||
                                    _voucherType.toLowerCase() == 'contra') ...[
                                  Align(
                                    alignment: Alignment.centerLeft,
                                    child: SegmentedButton<String>(
                                      segments: const [
                                        ButtonSegment(
                                            value: 'Journal',
                                            label: Text('Journal')),
                                        ButtonSegment(
                                            value: 'Contra',
                                            label: Text('Contra')),
                                      ],
                                      selected: {
                                        _voucherType.toLowerCase() == 'contra'
                                            ? 'Contra'
                                            : 'Journal'
                                      },
                                      onSelectionChanged: (v) {
                                        setState(() {
                                          _voucherType = v.first;
                                          if (_isContra) {
                                            final allowedIds = cashBankAccounts
                                                .map((a) => a.id)
                                                .toSet();
                                            if (_selectedPrimaryAccountId !=
                                                    null &&
                                                !allowedIds.contains(
                                                    _selectedPrimaryAccountId)) {
                                              _selectedPrimaryAccountId = null;
                                            }
                                            if (_selectedSecondaryAccountId !=
                                                    null &&
                                                !allowedIds.contains(
                                                    _selectedSecondaryAccountId)) {
                                              _selectedSecondaryAccountId =
                                                  null;
                                            }
                                          }
                                        });
                                        _markDirty();
                                      },
                                    ),
                                  ),
                                  const SizedBox(height: 16),
                                ],
                                if (missingCashBank) ...[
                                  Container(
                                    width: double.infinity,
                                    padding: const EdgeInsets.all(12),
                                    decoration: BoxDecoration(
                                      color: AppTheme.statusWarning
                                          .withAlpha(24),
                                      borderRadius: BorderRadius.circular(8),
                                      border: Border.all(
                                        color: AppTheme.statusWarning
                                            .withAlpha(120),
                                      ),
                                    ),
                                    child: const Row(
                                      children: [
                                        Icon(
                                          Icons.warning_amber_rounded,
                                          color: AppTheme.statusWarning,
                                          size: 20,
                                        ),
                                        SizedBox(width: 10),
                                        Expanded(
                                          child: Text(
                                            'No Cash-in-hand or Bank Accounts ledger found. Please create a Cash or Bank ledger in Account Master first.',
                                            style: TextStyle(fontSize: 12.5),
                                          ),
                                        ),
                                      ],
                                    ),
                                  ),
                                  const SizedBox(height: 16),
                                ],
                                SearchableDropdownField<AccountDto>(
                                  autofocus: true,
                                  focusNode: _primaryAccountFocusNode,
                                  items: primaryChoices,
                                  value: primaryChoices
                                      .where((a) =>
                                          a.id == _selectedPrimaryAccountId)
                                      .firstOrNull,
                                  label: _isPayment
                                      ? 'Paid To (Dr Account) *'
                                      : (_isReceipt
                                          ? 'Received From (Cr Account) *'
                                          : 'Debit Account (Dr) *'),
                                  hintText: _isContra
                                      ? 'Search cash / bank account...'
                                      : 'Search account or party...',
                                  labelBuilder: (a) =>
                                      '${a.accountName} (${a.accountGroup})',
                                  onAddNew: () => _quickAddAccount(
                                    cashBankOnly: _isContra,
                                    isPrimary: true,
                                  ),
                                  addNewLabel: '+ Quick Add Account (Alt+C)',
                                  quickAddTooltip: 'Quick Add Account (Alt+C)',
                                  onChanged: (a) {
                                    setState(() =>
                                        _selectedPrimaryAccountId = a?.id);
                                    _markDirty();
                                  },
                                  validator: (a) => a == null
                                      ? (_isCashBankMode
                                          ? 'Please select an Account.'
                                          : 'Please select a Debit Account.')
                                      : null,
                                ),
                                if (primaryPartyId != null) ...[
                                  const SizedBox(height: 6),
                                  Align(
                                    alignment: Alignment.centerLeft,
                                    child: PartyClosingBalanceChip(
                                      partyId: primaryPartyId,
                                    ),
                                  ),
                                ],
                                const SizedBox(height: 16),
                                SearchableDropdownField<AccountDto>(
                                  items: secondaryChoices,
                                  value: secondaryChoices
                                      .where((a) =>
                                          a.id == _selectedSecondaryAccountId)
                                      .firstOrNull,
                                  label: _isCashBankMode
                                      ? 'Cash / Bank Account *'
                                      : 'Credit Account (Cr) *',
                                  hintText: (_isCashBankMode || _isContra)
                                      ? 'Search cash / bank account...'
                                      : 'Search account...',
                                  labelBuilder: (a) =>
                                      '${a.accountName} (${a.accountGroup})',
                                  onAddNew: () => _quickAddAccount(
                                    cashBankOnly: _isCashBankMode || _isContra,
                                    isPrimary: false,
                                  ),
                                  addNewLabel: (_isCashBankMode || _isContra)
                                      ? '+ Quick Add Cash / Bank (Alt+C)'
                                      : '+ Quick Add Account (Alt+C)',
                                  quickAddTooltip:
                                      'Quick Add Account (Alt+C)',
                                  onChanged: (a) {
                                    setState(() =>
                                        _selectedSecondaryAccountId = a?.id);
                                    _markDirty();
                                  },
                                  validator: (a) => a == null
                                      ? (_isCashBankMode
                                          ? 'Please select a Cash / Bank Account.'
                                          : 'Please select a Credit Account.')
                                      : null,
                                ),
                                if (secondaryPartyId != null) ...[
                                  const SizedBox(height: 6),
                                  Align(
                                    alignment: Alignment.centerLeft,
                                    child: PartyClosingBalanceChip(
                                      partyId: secondaryPartyId,
                                    ),
                                  ),
                                ],
                                const SizedBox(height: 16),
                                Row(
                                  children: [
                                    Expanded(
                                      child: TextFormField(
                                        controller: _amountCtrl,
                                        decoration: const InputDecoration(
                                            labelText: 'Amount (₹) *'),
                                        keyboardType: const TextInputType
                                            .numberWithOptions(decimal: true),
                                        onChanged: (_) => setState(() {}),
                                        validator: (v) => (v == null ||
                                                (double.tryParse(v.trim()) ??
                                                        0) <=
                                                    0)
                                            ? 'Enter valid amount'
                                            : null,
                                      ),
                                    ),
                                    const SizedBox(width: 16),
                                    Expanded(
                                      child: DropdownButtonFormField<String>(
                                        initialValue: _instrumentType,
                                        decoration: const InputDecoration(
                                            labelText: 'Instrument Type'),
                                        items: const [
                                          DropdownMenuItem(
                                              value: 'Cash',
                                              child: Text('Cash')),
                                          DropdownMenuItem(
                                              value: 'UPI', child: Text('UPI')),
                                          DropdownMenuItem(
                                              value: 'Cheque',
                                              child: Text('Cheque')),
                                          DropdownMenuItem(
                                              value: 'NEFT',
                                              child: Text('NEFT')),
                                        ],
                                        onChanged: (v) => setState(() =>
                                            _instrumentType = v ?? 'Cash'),
                                      ),
                                    ),
                                  ],
                                ),
                                Builder(builder: (context) {
                                  final selectedSec = secondaryChoices
                                      .where((a) =>
                                          a.id == _selectedSecondaryAccountId)
                                      .firstOrNull;
                                  final secIsCash = selectedSec != null &&
                                      (selectedSec.accountGroup
                                              .toLowerCase()
                                              .contains('cash') ||
                                          selectedSec.accountName
                                                  .toLowerCase() ==
                                              'cash');
                                  return CashLimitWarningBanner(
                                    isPayment: _isPayment,
                                    isReceipt: _isReceipt,
                                    isCashMode:
                                        _instrumentType == 'Cash' || secIsCash,
                                    amount: double.tryParse(
                                            _amountCtrl.text.trim()) ??
                                        0,
                                  );
                                }),
                                if (_instrumentType != 'Cash') ...[
                                  const SizedBox(height: 16),
                                  Row(
                                    children: [
                                      Expanded(
                                        child: TextFormField(
                                          controller: _instrumentNoCtrl,
                                          decoration: const InputDecoration(
                                              labelText:
                                                  'Instrument / Ref No'),
                                        ),
                                      ),
                                      const SizedBox(width: 16),
                                      Expanded(
                                        child: SmartDateField(
                                          label: 'Instrument Date',
                                          value: _instrumentDate,
                                          firstDate: DateTime(2020),
                                          lastDate: DateTime(2035),
                                          onChanged: (d) {
                                            if (d != null) {
                                              setState(
                                                  () => _instrumentDate = d);
                                              _markDirty();
                                            }
                                          },
                                        ),
                                      ),
                                    ],
                                  ),
                                ],
                                const SizedBox(height: 16),
                                Row(
                                  children: [
                                    Expanded(
                                      child: SmartDateField(
                                        label: 'Voucher Date',
                                        value: _voucherDate,
                                        firstDate: DateTime(2020),
                                        lastDate: DateTime(2035),
                                        onChanged: (d) {
                                          if (d != null) {
                                            setState(() => _voucherDate = d);
                                            _markDirty();
                                          }
                                        },
                                      ),
                                    ),
                                    const SizedBox(width: 12),
                                    Expanded(
                                      child: TextFormField(
                                        controller: _voucherNoCtrl,
                                        enabled: widget.existingVoucher == null ||
                                            widget.existingVoucher!.status
                                                    .toLowerCase() ==
                                                'draft',
                                        decoration: const InputDecoration(
                                          labelText: 'Voucher No (Optional)',
                                          hintText: 'Auto if blank',
                                        ),
                                      ),
                                    ),
                                    const SizedBox(width: 12),
                                    Expanded(
                                      child: CheckboxListTile(
                                        contentPadding: EdgeInsets.zero,
                                        title: const Text('Post immediately',
                                            style: TextStyle(fontSize: 13)),
                                        value: _postImmediately,
                                        onChanged: (v) {
                                          setState(() =>
                                              _postImmediately = v ?? true);
                                          _markDirty();
                                        },
                                      ),
                                    ),
                                  ],
                                ),
                                const SizedBox(height: 16),
                                TextFormField(
                                  controller: _narrationCtrl,
                                  decoration: const InputDecoration(
                                      labelText: 'Narration'),
                                  maxLines: 3,
                                ),
                              ],
                            ),
                          ),
                        ),
                      ),
                    ),
                  ),
                ),
              ],
            ),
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
