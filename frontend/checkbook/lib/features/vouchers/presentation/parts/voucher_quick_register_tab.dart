part of '../vouchers_screen.dart';

class _QuickRegisterRow {
  DateTime date;
  String mode = 'Cash';
  int? partyId;
  final TextEditingController amountCtrl = TextEditingController();
  final TextEditingController narrationCtrl = TextEditingController();
  final FocusNode partyFocus = FocusNode();
  final FocusNode amountFocus = FocusNode();
  final FocusNode narrationFocus = FocusNode();
  bool isPosted = false;
  bool isSaving = false;
  String? postedNo;

  _QuickRegisterRow({required this.date});

  void dispose() {
    amountCtrl.dispose();
    narrationCtrl.dispose();
    partyFocus.dispose();
    amountFocus.dispose();
    narrationFocus.dispose();
  }
}

class _QuickRegisterTab extends ConsumerStatefulWidget {
  const _QuickRegisterTab({this.onDirtyChanged});

  final ValueChanged<bool>? onDirtyChanged;

  @override
  ConsumerState<_QuickRegisterTab> createState() => _QuickRegisterTabState();
}

class _QuickRegisterTabState extends ConsumerState<_QuickRegisterTab> {
  int? _selectedAccountId;
  bool _isPayment = false;
  DateTime _registerDate = DateTime.now();
  late final List<_QuickRegisterRow> _rows;
  final FocusNode _cashBankFocus = FocusNode();
  bool _didInitialFocus = false;
  bool _lastQuickDirty = false;
  final List<AccountDto> _quickAddedAccounts = [];
  final List<PartyDto> _quickAddedParties = [];

  Future<void> _quickAddCashBank() async {
    final res = await showQuickAddAccountDialog(
      context,
      defaultAccountGroup: 'Bank Accounts',
      cashBankOnly: true,
      title: 'Quick Add Cash / Bank Account',
    );
    if (res == null || !mounted) return;
    setState(() {
      _quickAddedAccounts.removeWhere((a) => a.id == res.account.id);
      _quickAddedAccounts.add(res.account);
      _selectedAccountId = res.account.id;
    });
  }

  Future<void> _quickAddRowParty(_QuickRegisterRow row) async {
    final res = await showQuickAddAccountDialog(
      context,
      defaultAccountGroup: _isPayment ? 'Sundry Creditors' : 'Sundry Debtors',
      title: _isPayment ? 'Quick Add Supplier' : 'Quick Add Customer',
    );
    if (res == null || !mounted) return;
    setState(() {
      _quickAddedParties.removeWhere((p) => p.id == res.party.id);
      _quickAddedParties.add(res.party);
      row.partyId = res.party.id;
    });
    _syncQuickDirty();
  }

  void _syncQuickDirty() {
    final dirty = _rows.any((r) =>
        !r.isPosted &&
        (r.partyId != null ||
            r.amountCtrl.text.trim().isNotEmpty ||
            r.narrationCtrl.text.trim().isNotEmpty));
    if (dirty != _lastQuickDirty) {
      _lastQuickDirty = dirty;
      widget.onDirtyChanged?.call(dirty);
    }
  }

  @override
  void initState() {
    super.initState();
    _rows = [_QuickRegisterRow(date: _registerDate)];
  }

  @override
  void dispose() {
    _cashBankFocus.dispose();
    for (final r in _rows) {
      r.dispose();
    }
    super.dispose();
  }

  Future<void> _submitRow(int index) async {
    final row = _rows[index];
    if (row.isPosted || row.isSaving) return;

    if (_selectedAccountId == null) {
      ScaffoldMessenger.of(context).showSnackBar(
        const SnackBar(
          backgroundColor: AppTheme.statusError,
          content: Text('Please select a Cash / Bank Account first.'),
        ),
      );
      return;
    }

    final parties = ref.read(partiesListProvider).asData?.value ?? <PartyDto>[];
    final party = parties.where((p) => p.id == row.partyId).firstOrNull;
    if (party == null) {
      ScaffoldMessenger.of(context).showSnackBar(
        const SnackBar(
          backgroundColor: AppTheme.statusError,
          content: Text('Please select a Party for this row.'),
        ),
      );
      return;
    }

    final amount = double.tryParse(row.amountCtrl.text.trim()) ?? 0;
    if (amount <= 0) {
      ScaffoldMessenger.of(context).showSnackBar(
        const SnackBar(
          backgroundColor: AppTheme.statusError,
          content: Text('Enter a valid amount > 0.'),
        ),
      );
      return;
    }

    setState(() => row.isSaving = true);

    final fyRaw = ref.read(authNotifierProvider).activeContext?.financialYear;
    final fyId = (fyRaw?['id'] as num?)?.toInt() ?? 1;

    final lines = _isPayment
        ? [
            VoucherLineDto(
              accountId: party.accountId,
              debit: amount,
              credit: 0,
              remarks: 'Payment to ${party.partyName}',
            ),
            VoucherLineDto(
              accountId: _selectedAccountId!,
              debit: 0,
              credit: amount,
              remarks: 'Paid via ${row.mode}',
            ),
          ]
        : [
            VoucherLineDto(
              accountId: _selectedAccountId!,
              debit: amount,
              credit: 0,
              remarks: 'Received via ${row.mode}',
            ),
            VoucherLineDto(
              accountId: party.accountId,
              debit: 0,
              credit: amount,
              remarks: 'Receipt from ${party.partyName}',
            ),
          ];

    final dto = VoucherCreateUpdateDto(
      financialYearId: fyId,
      voucherDate: row.date,
      voucherType: _isPayment ? 'Payment' : 'Receipt',
      narration: row.narrationCtrl.text.trim(),
      status: 'Draft',
      instrumentType: row.mode,
      lines: lines,
    );

    try {
      final repo = ref.read(voucherRepositoryProvider);
      final created = await repo.createVoucher(dto);
      if (!mounted) return;
      final posted = await repo.postVoucher(created.id);
      if (!mounted) return;
      ref.invalidate(vouchersListProvider);
      ref.invalidate(pendingChequesProvider);
      invalidateAllReportProviders(ref);

      final newRow = _QuickRegisterRow(date: _registerDate);
      setState(() {
        row.isSaving = false;
        row.isPosted = true;
        row.postedNo = posted.voucherNo;
        if (index == _rows.length - 1) {
          _rows.add(newRow);
        }
      });
      WidgetsBinding.instance.addPostFrameCallback((_) {
        if (mounted) {
          _syncQuickDirty();
          newRow.partyFocus.requestFocus();
        }
      });
    } catch (e) {
      if (!mounted) return;
      setState(() => row.isSaving = false);
      ScaffoldMessenger.of(context).showSnackBar(
        SnackBar(
          backgroundColor: AppTheme.statusError,
          content: Text('Post failed: $e'),
        ),
      );
    }
  }

  @override
  Widget build(BuildContext context) {
    final accountsAsync = ref.watch(accountsListProvider);
    final baseAccounts = accountsAsync.asData?.value ?? <AccountDto>[];
    final allAccounts = [
      ...baseAccounts,
      for (final a in _quickAddedAccounts)
        if (!baseAccounts.any((b) => b.id == a.id)) a,
    ];
    final accountChoices = allAccounts.where(isCashOrBankAccount).toList();

    if (_selectedAccountId == null && accountChoices.isNotEmpty) {
      WidgetsBinding.instance.addPostFrameCallback((_) {
        if (mounted && _selectedAccountId == null) {
          setState(() => _selectedAccountId = accountChoices.first.id);
        }
      });
    }
    if (!_didInitialFocus && !accountsAsync.isLoading) {
      _didInitialFocus = true;
      WidgetsBinding.instance.addPostFrameCallback((_) {
        if (!mounted || !FocusScope.of(context).canRequestFocus) return;
        if (_selectedAccountId != null || accountChoices.isNotEmpty) {
          _rows.first.partyFocus.requestFocus();
        } else {
          _cashBankFocus.requestFocus();
        }
      });
    }

    final allParties =
        ref.watch(partiesListProvider).asData?.value ?? <PartyDto>[];
    final headerPartyId =
        resolvePartyIdForAccount(allParties, _selectedAccountId);
    final baseParties = allParties
        .where((p) => p.id != headerPartyId)
        .toList();
    final parties = [
      ...baseParties,
      for (final p in _quickAddedParties)
        if (!baseParties.any((b) => b.id == p.id)) p,
    ];

    final dashInit = ref.watch(dashboardInitProvider).asData?.value;
    final selectedAccount =
        accountChoices.where((a) => a.id == _selectedAccountId).firstOrNull;
    String liveBalText = '';
    if (dashInit != null && selectedAccount != null) {
      final isBank =
          selectedAccount.accountGroup.toLowerCase().contains('bank');
      final bal =
          isBank ? dashInit.kpis.bankBalance : dashInit.kpis.cashBalance;
      liveBalText = 'Live Balance: ₹${bal.toStringAsFixed(2)}';
    }

    return Column(
      crossAxisAlignment: CrossAxisAlignment.start,
      children: [
        if (accountChoices.isEmpty) ...[
          Container(
            width: double.infinity,
            padding: const EdgeInsets.all(12),
            decoration: BoxDecoration(
              color: AppTheme.statusWarning.withAlpha(24),
              borderRadius: BorderRadius.circular(8),
              border: Border.all(
                color: AppTheme.statusWarning.withAlpha(120),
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
          const SizedBox(height: 12),
        ],
        Card(
          child: Padding(
            padding: const EdgeInsets.all(14),
            child: Wrap(
              spacing: 16,
              runSpacing: 12,
              crossAxisAlignment: WrapCrossAlignment.center,
              children: [
                SizedBox(
                  width: 300,
                  child: SearchableDropdownField<AccountDto>(
                    focusNode: _cashBankFocus,
                    items: accountChoices,
                    value: accountChoices
                        .where((a) => a.id == _selectedAccountId)
                        .firstOrNull,
                    label: 'Cash / Bank Account *',
                    hintText: 'Search cash / bank account...',
                    labelBuilder: (a) =>
                        '${a.accountName} (${a.accountGroup})',
                    onAddNew: _quickAddCashBank,
                    addNewLabel: '+ Quick Add Cash / Bank (Alt+C)',
                    quickAddTooltip: 'Quick Add Cash / Bank Account (Alt+C)',
                    onChanged: (a) =>
                        setState(() => _selectedAccountId = a?.id),
                  ),
                ),
                if (liveBalText.isNotEmpty)
                  Container(
                    padding:
                        const EdgeInsets.symmetric(horizontal: 10, vertical: 6),
                    decoration: BoxDecoration(
                      color: AppTheme.primaryBlue.withAlpha(20),
                      borderRadius: BorderRadius.circular(6),
                    ),
                    child: Text(
                      liveBalText,
                      style: const TextStyle(
                        fontWeight: FontWeight.w700,
                        color: AppTheme.primaryBlue,
                      ),
                    ),
                  ),
                if (headerPartyId != null)
                  PartyClosingBalanceChip(
                    partyId: headerPartyId,
                    compact: true,
                  ),
                SegmentedButton<bool>(
                  segments: const [
                    ButtonSegment(value: false, label: Text('Receipt')),
                    ButtonSegment(value: true, label: Text('Payment')),
                  ],
                  selected: {_isPayment},
                  onSelectionChanged: (v) =>
                      setState(() => _isPayment = v.first),
                ),
                SizedBox(
                  width: 155,
                  child: SmartDateField(
                    label: 'Date',
                    value: _registerDate,
                    firstDate: DateTime(2020),
                    lastDate: DateTime(2035),
                    onChanged: (d) {
                      if (d != null) {
                        setState(() {
                          _registerDate = d;
                          for (final r in _rows) {
                            if (!r.isPosted) r.date = d;
                          }
                        });
                      }
                    },
                  ),
                ),
              ],
            ),
          ),
        ),
        const SizedBox(height: 16),
        Card(
          child: SingleChildScrollView(
            scrollDirection: Axis.horizontal,
            child: SizedBox(
              width: math.max(920, MediaQuery.of(context).size.width - 280),
              child: Table(
                border: TableBorder.all(color: AppTheme.borderColor),
                defaultVerticalAlignment: TableCellVerticalAlignment.middle,
                columnWidths: const {
                  0: FixedColumnWidth(105),
                  1: FixedColumnWidth(115),
                  2: FlexColumnWidth(2),
                  3: FixedColumnWidth(120),
                  4: FlexColumnWidth(2),
                  5: FixedColumnWidth(150),
                },
                children: [
                  const TableRow(
                    decoration: BoxDecoration(color: AppTheme.bgPage),
                    children: [
                      _RegHeader('Date'),
                      _RegHeader('Mode'),
                      _RegHeader('Party *'),
                      _RegHeader('Amount (₹) *'),
                      _RegHeader('Narration (Enter to Post)'),
                      _RegHeader('Status'),
                    ],
                  ),
                  ...List.generate(_rows.length, (i) {
                    final r = _rows[i];
                    return TableRow(
                      children: [
                        Padding(
                          padding: const EdgeInsets.all(8),
                          child: Text(SmartDateParser.formatDdMmYyyy(r.date)),
                        ),
                        Padding(
                          padding: const EdgeInsets.all(6),
                          child: DropdownButtonFormField<String>(
                            initialValue: r.mode,
                            isExpanded: true,
                            decoration: const InputDecoration(
                                isDense: true, border: InputBorder.none),
                            items: const [
                              DropdownMenuItem(
                                  value: 'Cash', child: Text('Cash')),
                              DropdownMenuItem(
                                  value: 'UPI', child: Text('UPI')),
                              DropdownMenuItem(
                                  value: 'Cheque', child: Text('Cheque')),
                            ],
                            onChanged: r.isPosted
                                ? null
                                : (v) =>
                                    setState(() => r.mode = v ?? 'Cash'),
                          ),
                        ),
                        Padding(
                          padding: const EdgeInsets.all(6),
                          child: Column(
                            crossAxisAlignment: CrossAxisAlignment.start,
                            mainAxisSize: MainAxisSize.min,
                            children: [
                              SearchableDropdownField<PartyDto>(
                                focusNode: r.partyFocus,
                                items: parties,
                                value: parties
                                    .where((p) => p.id == r.partyId)
                                    .firstOrNull,
                                label: 'Party',
                                hintText: 'Select party',
                                enabled: !r.isPosted,
                                labelBuilder: (p) => p.partyName,
                                subtitleBuilder: (p) =>
                                    p.mobileNo.isNotEmpty ? p.mobileNo : p.area,
                                onAddNew: r.isPosted
                                    ? null
                                    : () => _quickAddRowParty(r),
                                addNewLabel: '+ Quick Add Party (Alt+C)',
                                quickAddTooltip: 'Quick Add Party (Alt+C)',
                                onChanged: r.isPosted
                                    ? (_) {}
                                    : (p) {
                                        final v = p?.id;
                                        setState(() => r.partyId = v);
                                        _syncQuickDirty();
                                        if (v != null) {
                                          WidgetsBinding.instance
                                              .addPostFrameCallback((_) {
                                            if (mounted) {
                                              r.amountFocus.requestFocus();
                                            }
                                          });
                                        }
                                      },
                              ),
                              if (r.partyId != null)
                                PartyClosingBalanceChip(
                                  partyId: r.partyId,
                                  compact: true,
                                  margin: const EdgeInsets.only(top: 4),
                                ),
                            ],
                          ),
                        ),
                        Padding(
                          padding: const EdgeInsets.all(6),
                          child: TextFormField(
                            controller: r.amountCtrl,
                            focusNode: r.amountFocus,
                            enabled: !r.isPosted,
                            textInputAction: TextInputAction.next,
                            keyboardType: const TextInputType.numberWithOptions(
                                decimal: true),
                            decoration: const InputDecoration(
                              isDense: true,
                              border: InputBorder.none,
                              hintText: '0.00',
                            ),
                            onChanged: (_) => _syncQuickDirty(),
                            onFieldSubmitted: (_) =>
                                r.narrationFocus.requestFocus(),
                          ),
                        ),
                        Padding(
                          padding: const EdgeInsets.all(6),
                          child: TextFormField(
                            controller: r.narrationCtrl,
                            focusNode: r.narrationFocus,
                            enabled: !r.isPosted,
                            textInputAction: TextInputAction.done,
                            decoration: const InputDecoration(
                              isDense: true,
                              border: InputBorder.none,
                              hintText: 'Narration + Enter',
                            ),
                            onChanged: (_) => _syncQuickDirty(),
                            onFieldSubmitted: (_) => _submitRow(i),
                          ),
                        ),
                        Padding(
                          padding: const EdgeInsets.all(8),
                          child: r.isSaving
                              ? const SizedBox(
                                  width: 16,
                                  height: 16,
                                  child: CircularProgressIndicator(
                                      strokeWidth: 2),
                                )
                              : r.isPosted
                                  ? Text(
                                      'Posted (${r.postedNo ?? ''})',
                                      style: const TextStyle(
                                        fontSize: 12,
                                        fontWeight: FontWeight.w700,
                                        color: AppTheme.statusSuccess,
                                      ),
                                    )
                                  : TextButton(
                                      onPressed: () => _submitRow(i),
                                      child: const Text('Post (Enter)'),
                                    ),
                        ),
                      ],
                    );
                  }),
                ],
              ),
            ),
          ),
        ),
      ],
    );
  }
}

class _RegHeader extends StatelessWidget {
  const _RegHeader(this.label);
  final String label;

  @override
  Widget build(BuildContext context) {
    return Padding(
      padding: const EdgeInsets.symmetric(horizontal: 8, vertical: 10),
      child: Text(
        label,
        style: const TextStyle(
          fontSize: 12,
          fontWeight: FontWeight.w700,
          color: AppTheme.textSecondary,
        ),
      ),
    );
  }
}
