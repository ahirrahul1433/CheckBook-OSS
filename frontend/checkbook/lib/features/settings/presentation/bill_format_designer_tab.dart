import 'dart:convert';
import 'dart:typed_data';

import 'package:file_picker/file_picker.dart';
import 'package:flutter_riverpod/flutter_riverpod.dart';
import 'package:material_ui/material_ui.dart';
import 'package:printing/printing.dart';

import '../../../app/theme/theme.dart';
import '../../../core/widgets/audit_tick_widgets.dart';
import '../../auth/presentation/auth_notifier.dart';
import '../../company/presentation/company_master_controller.dart';
import '../../parties/domain/party_models.dart';
import '../../printing/canvas_designer/canvas_designer_workspace.dart';
import '../../printing/services/invoice_pdf_service.dart';
import '../../sales/domain/invoice_models.dart';
import '../data/settings_repository.dart';

class BillFormatDesignerTab extends ConsumerStatefulWidget {
  const BillFormatDesignerTab({super.key, this.useLightweightPreview = false});

  /// Allows widget tests to verify generated PDF bytes without invoking native PdfPreview plugins.
  final bool useLightweightPreview;

  @override
  ConsumerState<BillFormatDesignerTab> createState() =>
      _BillFormatDesignerTabState();
}

class _BillFormatDesignerTabState extends ConsumerState<BillFormatDesignerTab> {
  static const int _maxLogoBytes = 256 * 1024;
  static const List<String> _accentPresets = [
    '#1E3A8A',
    '#0F766E',
    '#7C2D12',
    '#374151',
    '#4C1D95',
  ];

  BillPrintTemplateDto? _draft;
  BillPrintTemplateDto? _savedBaseline;
  bool _saving = false;
  bool _sampleAsGstInvoice = true;
  int _designerMode = 0; // 0 = Quick Settings, 1 = Free-Canvas Designer (X/Y)

  final _taxTitleCtrl = TextEditingController();
  final _bosTitleCtrl = TextEditingController();
  final _headerNoteCtrl = TextEditingController();
  final _footerNoteCtrl = TextEditingController();
  final _termsCtrl = TextEditingController();
  final _bankNameCtrl = TextEditingController();
  final _bankAcCtrl = TextEditingController();
  final _bankIfscCtrl = TextEditingController();
  final _bankBranchCtrl = TextEditingController();
  final _signatoryCtrl = TextEditingController();
  final _accentHexCtrl = TextEditingController();

  @override
  void dispose() {
    _taxTitleCtrl.dispose();
    _bosTitleCtrl.dispose();
    _headerNoteCtrl.dispose();
    _footerNoteCtrl.dispose();
    _termsCtrl.dispose();
    _bankNameCtrl.dispose();
    _bankAcCtrl.dispose();
    _bankIfscCtrl.dispose();
    _bankBranchCtrl.dispose();
    _signatoryCtrl.dispose();
    _accentHexCtrl.dispose();
    super.dispose();
  }

  void _syncControllersFromTemplate(BillPrintTemplateDto tpl) {
    _taxTitleCtrl.text = tpl.customTaxInvoiceTitle;
    _bosTitleCtrl.text = tpl.customBillOfSupplyTitle;
    _headerNoteCtrl.text = tpl.headerNote ?? '';
    _footerNoteCtrl.text = tpl.footerNote ?? '';
    _termsCtrl.text = tpl.termsAndConditions ?? '';
    _bankNameCtrl.text = tpl.bankName ?? '';
    _bankAcCtrl.text = tpl.bankAccountNo ?? '';
    _bankIfscCtrl.text = tpl.bankIfsc ?? '';
    _bankBranchCtrl.text = tpl.bankBranch ?? '';
    _signatoryCtrl.text = tpl.signatoryLabel;
    _accentHexCtrl.text = tpl.accentColorHex;
  }

  void _ensureInitialized(BillPrintTemplateDto loaded) {
    if (_draft == null) {
      _savedBaseline = loaded;
      _draft = loaded;
      _syncControllersFromTemplate(loaded);
    }
  }

  BillPrintTemplateDto _currentWithControllers() {
    final base = _draft ?? BillPrintTemplateDto.createDefault();
    final current = base.copyWith(
      customTaxInvoiceTitle: _taxTitleCtrl.text,
      customBillOfSupplyTitle: _bosTitleCtrl.text,
      headerNote: _headerNoteCtrl.text,
      footerNote: _footerNoteCtrl.text,
      termsAndConditions: _termsCtrl.text,
      bankName: _bankNameCtrl.text,
      bankAccountNo: _bankAcCtrl.text,
      bankIfsc: _bankIfscCtrl.text,
      bankBranch: _bankBranchCtrl.text,
      signatoryLabel: _signatoryCtrl.text,
      accentColorHex: _accentHexCtrl.text.trim(),
    );
    return ref.read(isGstCompanyProvider)
        ? current
        : current.copyWith(
            showGstColumns: false,
            showGstin: false,
            showHsn: false,
            showCess: false,
          );
  }

  void _updateDraft(BillPrintTemplateDto next) {
    setState(() => _draft = next);
  }

  Future<void> _pickLogo() async {
    final file = await FilePicker.pickFile(
      type: FileType.custom,
      allowedExtensions: const ['png', 'jpg', 'jpeg'],
    );
    if (file == null) return;
    final bytes = await file.readAsBytes();
    if (bytes.isEmpty) return;

    if (bytes.length > _maxLogoBytes) {
      if (!mounted) return;
      ScaffoldMessenger.of(context).showSnackBar(
        const SnackBar(
          backgroundColor: AppTheme.statusError,
          content: Text(
            'Logo image exceeds 256 KB limit. Please choose a smaller PNG/JPG.',
          ),
        ),
      );
      return;
    }

    final b64 = base64Encode(bytes);
    _updateDraft(
      _currentWithControllers().copyWith(showLogo: true, logoBase64: b64),
    );
  }

  Future<void> _save() async {
    await _saveTemplate(_currentWithControllers());
  }

  Future<void> _saveTemplate(BillPrintTemplateDto toSave) async {
    if (!RegExp(r'^#[0-9A-Fa-f]{6}$').hasMatch(toSave.accentColorHex)) {
      ScaffoldMessenger.of(context).showSnackBar(
        const SnackBar(
          backgroundColor: AppTheme.statusError,
          content: Text(
            'Accent color must be a valid 6-digit hex like #1E3A8A.',
          ),
        ),
      );
      return;
    }

    setState(() => _saving = true);
    try {
      final saved = await ref
          .read(settingsRepositoryProvider)
          .updatePrintTemplate(toSave);
      if (!mounted) return;
      ref.invalidate(printTemplateProvider);
      setState(() {
        _savedBaseline = saved;
        _draft = saved;
        _syncControllersFromTemplate(saved);
        _saving = false;
      });
      ScaffoldMessenger.of(context).showSnackBar(
        const SnackBar(
          backgroundColor: AppTheme.statusSuccess,
          content: Text('Bill print format saved for active company.'),
        ),
      );
    } catch (e) {
      if (!mounted) return;
      setState(() => _saving = false);
      ScaffoldMessenger.of(context).showSnackBar(
        SnackBar(
          backgroundColor: AppTheme.statusError,
          content: Text('Failed to save print format: $e'),
        ),
      );
    }
  }

  void _cancelChanges() {
    final baseline = _savedBaseline ?? BillPrintTemplateDto.createDefault();
    setState(() {
      _draft = baseline;
      _syncControllersFromTemplate(baseline);
    });
  }

  Future<void> _resetToDefault() async {
    final confirmed = await showDialog<bool>(
      context: context,
      builder: (ctx) => AlertDialog(
        title: const Text('Reset Bill Format to Default?'),
        content: const Text(
          'This will clear your custom logo, titles, notes, and bank layout back to the standard template.',
        ),
        actions: [
          TextButton(
            onPressed: () => Navigator.of(ctx).pop(false),
            child: const Text('Cancel'),
          ),
          ElevatedButton(
            onPressed: () => Navigator.of(ctx).pop(true),
            child: const Text('Reset'),
          ),
        ],
      ),
    );
    if (confirmed != true || !mounted) return;

    setState(() => _saving = true);
    try {
      final reset = await ref
          .read(settingsRepositoryProvider)
          .resetPrintTemplate();
      if (!mounted) return;
      ref.invalidate(printTemplateProvider);
      setState(() {
        _savedBaseline = reset;
        _draft = reset;
        _syncControllersFromTemplate(reset);
        _saving = false;
      });
      ScaffoldMessenger.of(context).showSnackBar(
        const SnackBar(
          backgroundColor: AppTheme.statusSuccess,
          content: Text('Print template reset to defaults.'),
        ),
      );
    } catch (e) {
      if (!mounted) return;
      setState(() => _saving = false);
      ScaffoldMessenger.of(context).showSnackBar(
        SnackBar(
          backgroundColor: AppTheme.statusError,
          content: Text('Reset failed: $e'),
        ),
      );
    }
  }

  Future<Uint8List> _buildSamplePdf(BillPrintTemplateDto tpl) {
    final isGstCompany = ref.read(isGstCompanyProvider);
    final previewTemplate = isGstCompany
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
    final comp = ref.read(companyMasterControllerProvider).company;
    final compName = comp?.companyName.isNotEmpty == true
        ? comp!.companyName
        : (ref.read(authNotifierProvider).activeContext?.company.companyName ??
              'Demo Traders');
    final isGst = isGstCompany && _sampleAsGstInvoice;
    final sampleInvoice = InvoiceDto(
      id: 999,
      financialYearId: 1,
      partyId: 1,
      partyName: 'Shree Ganesh Traders',
      invoiceType: 'Sales',
      invoiceNo: 'SAL/26-27/0108',
      invoiceDate: DateTime(2026, 6, 15),
      dueDate: DateTime(2026, 6, 30),
      grossAmount: 2000,
      discountAmount: 100,
      taxAmount: isGst ? 342 : 0,
      cessAmount: isGst && previewTemplate.showCess ? 20 : 0,
      netAmount: isGst ? (previewTemplate.showCess ? 2262 : 2242) : 1900,
      remarks: 'Sample live preview invoice',
      isCancelled: false,
      items: [
        InvoiceItemDto(
          id: 1,
          productId: 1,
          productName: 'Refined Groundnut Oil 15L Tin',
          quantity: 1,
          freeQuantity: 0,
          rate: 2000,
          discount: 100,
          gstPercent: isGst ? 18 : 0,
          cessPercent: isGst && previewTemplate.showCess ? 1 : 0,
          cessAmount: isGst && previewTemplate.showCess ? 19 : 0,
          taxableAmount: 1900,
          amount: isGst ? 2242 : 1900,
          batchNo: 'B-2606',
          expiryDate: DateTime(2027, 6, 30),
        ),
      ],
    );

    const sampleParty = PartyDto(
      id: 1,
      accountId: 10,
      partyName: 'Shree Ganesh Traders',
      partyType: 'Customer',
      mobileNo: '9876543210',
      gstin: '24AABCS1429B1Z1',
      registrationType: 1,
      creditDays: 15,
      openingBalance: 0,
      city: 'Rajkot',
      stateCode: '24',
    );

    return buildInvoicePdf(
      invoice: sampleInvoice,
      companyName: compName,
      companyGstin: comp?.gstNo.isNotEmpty == true
          ? comp!.gstNo
          : '24AAAAA0000A1Z5',
      companyAddress: comp?.address.isNotEmpty == true
          ? comp!.address
          : '150ft Ring Road, Rajkot, Gujarat',
      companyState: comp?.stateCode.isNotEmpty == true ? comp!.stateCode : '24',
      companyPhone: comp?.mobileNo.isNotEmpty == true
          ? comp!.mobileNo
          : '9825098250',
      companyEmail: comp?.email.isNotEmpty == true
          ? comp!.email
          : 'accounts@demotraders.example',
      companyUpiId: comp?.upiId?.isNotEmpty == true
          ? comp!.upiId
          : 'demotraders@upi',
      party: sampleParty,
      productHsnById: const {1: '15089091'},
      productMrpById: const {1: 2450},
      productUnitsPerBoxById: const {1: 1},
      previousBalance: 1500,
      template: previewTemplate,
    );
  }

  @override
  Widget build(BuildContext context) {
    final isGstCompany = ref.watch(isGstCompanyProvider);
    final tplAsync = ref.watch(printTemplateProvider);
    final role = ref.watch(authNotifierProvider).user?.role;
    final isAdmin = AuditPermissionHelper.isAdminOrSuperAdmin(role);

    return tplAsync.when(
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
              Expanded(
                child: Text('Failed to load bill format settings: $err'),
              ),
              OutlinedButton(
                onPressed: () => ref.invalidate(printTemplateProvider),
                child: const Text('Retry'),
              ),
            ],
          ),
        ),
      ),
      data: (loaded) {
        _ensureInitialized(loaded);
        final current = _currentWithControllers();
        final comp = ref.read(companyMasterControllerProvider).company;
        final compName = comp?.companyName.isNotEmpty == true
            ? comp!.companyName
            : (ref
                      .read(authNotifierProvider)
                      .activeContext
                      ?.company
                      .companyName ??
                  'Demo Traders');

        return Column(
          crossAxisAlignment: CrossAxisAlignment.start,
          children: [
            Wrap(
              spacing: 12,
              runSpacing: 8,
              alignment: WrapAlignment.spaceBetween,
              crossAxisAlignment: WrapCrossAlignment.center,
              children: [
                SegmentedButton<int>(
                  segments: const [
                    ButtonSegment(
                      value: 0,
                      icon: Icon(Icons.tune, size: 16),
                      label: Text('Quick Settings'),
                    ),
                    ButtonSegment(
                      value: 1,
                      icon: Icon(Icons.design_services_outlined, size: 16),
                      label: Text('Free-Canvas Designer (X/Y)'),
                    ),
                  ],
                  selected: {_designerMode},
                  onSelectionChanged: (s) =>
                      setState(() => _designerMode = s.first),
                ),
              ],
            ),
            const SizedBox(height: 12),
            if (!isAdmin)
              Container(
                width: double.infinity,
                margin: const EdgeInsets.only(bottom: 12),
                padding: const EdgeInsets.all(12),
                decoration: BoxDecoration(
                  color: AppTheme.statusWarning.withValues(alpha: 0.1),
                  borderRadius: BorderRadius.circular(8),
                  border: Border.all(
                    color: AppTheme.statusWarning.withValues(alpha: 0.4),
                  ),
                ),
                child: const Row(
                  children: [
                    Icon(
                      Icons.lock_outline,
                      size: 18,
                      color: AppTheme.statusWarning,
                    ),
                    SizedBox(width: 8),
                    Expanded(
                      child: Text(
                        'Only Admin or SuperAdmin can save changes to Bill / Print Format.',
                      ),
                    ),
                  ],
                ),
              ),
            if (_designerMode == 1)
              CanvasDesignerWorkspace(
                template: current,
                isAdmin: isAdmin,
                saving: _saving,
                companyName: compName,
                companyGstin: comp?.gstNo.isNotEmpty == true
                    ? comp!.gstNo
                    : '24AAAAA0000A1Z5',
                companyAddress: comp?.address.isNotEmpty == true
                    ? comp!.address
                    : '150ft Ring Road, Rajkot, Gujarat',
                companyState: comp?.stateCode.isNotEmpty == true
                    ? comp!.stateCode
                    : '24',
                companyPhone: comp?.mobileNo.isNotEmpty == true
                    ? comp!.mobileNo
                    : '9825098250',
                companyEmail: comp?.email.isNotEmpty == true
                    ? comp!.email
                    : 'accounts@demotraders.example',
                companyUpiId: comp?.upiId?.isNotEmpty == true
                    ? comp!.upiId
                    : 'demotraders@upi',
                useLightweightPreview: widget.useLightweightPreview,
                onSaveTemplate: _saveTemplate,
                onResetDefault: _resetToDefault,
              )
            else
              LayoutBuilder(
                builder: (context, constraints) {
                  final isWide = constraints.maxWidth >= 920;
                  final controlsCard = _buildControlsCard(
                    current,
                    isAdmin: isAdmin,
                    isGstCompany: isGstCompany,
                  );
                  final previewCard = _buildPreviewCard(current);

                  if (isWide) {
                    return Row(
                      crossAxisAlignment: CrossAxisAlignment.start,
                      children: [
                        Expanded(flex: 5, child: controlsCard),
                        const SizedBox(width: 16),
                        Expanded(flex: 6, child: previewCard),
                      ],
                    );
                  }
                  return Column(
                    crossAxisAlignment: CrossAxisAlignment.stretch,
                    children: [
                      controlsCard,
                      const SizedBox(height: 16),
                      previewCard,
                    ],
                  );
                },
              ),
          ],
        );
      },
    );
  }

  Widget _buildControlsCard(
    BillPrintTemplateDto current, {
    required bool isAdmin,
    required bool isGstCompany,
  }) {
    final enabled = isAdmin && !_saving;
    return Card(
      child: Padding(
        padding: const EdgeInsets.all(AppTheme.cardPadding),
        child: Column(
          crossAxisAlignment: CrossAxisAlignment.start,
          children: [
            Row(
              children: [
                const Icon(Icons.tune, size: 20, color: AppTheme.primaryBlue),
                const SizedBox(width: 8),
                Text(
                  'Bill / Print Format Designer',
                  style: Theme.of(context).textTheme.titleMedium,
                ),
              ],
            ),
            const Divider(height: 20),

            // 1. Paper Size
            Text(
              'Default Paper Size',
              style: Theme.of(context).textTheme.labelLarge,
            ),
            const SizedBox(height: 8),
            SingleChildScrollView(
              scrollDirection: Axis.horizontal,
              child: SegmentedButton<String>(
                segments: const [
                  ButtonSegment(value: 'A4', label: Text('A4')),
                  ButtonSegment(value: 'A5', label: Text('A5 Half')),
                  ButtonSegment(value: 'Thermal80mm', label: Text('80mm')),
                ],
                selected: {current.defaultPaperSize},
                onSelectionChanged: enabled
                    ? (v) => _updateDraft(
                        current.copyWith(defaultPaperSize: v.first),
                      )
                    : null,
              ),
            ),
            const SizedBox(height: 14),

            // 2. Company Logo (PNG/JPG <= 256 KB)
            Row(
              children: [
                Expanded(
                  child: SwitchListTile(
                    contentPadding: EdgeInsets.zero,
                    title: const Text('Show Company Logo'),
                    subtitle: Text(
                      current.logoBase64 != null
                          ? 'Logo attached (PNG/JPEG)'
                          : 'Upload PNG or JPEG (max 256 KB)',
                    ),
                    value: current.showLogo,
                    onChanged: enabled && current.logoBase64 != null
                        ? (v) => _updateDraft(current.copyWith(showLogo: v))
                        : null,
                  ),
                ),
                if (enabled) ...[
                  OutlinedButton.icon(
                    onPressed: _pickLogo,
                    icon: const Icon(Icons.upload_file, size: 16),
                    label: Text(
                      current.logoBase64 == null ? 'Upload Logo' : 'Replace',
                    ),
                  ),
                  if (current.logoBase64 != null) ...[
                    const SizedBox(width: 6),
                    IconButton(
                      tooltip: 'Remove Logo',
                      icon: const Icon(
                        Icons.delete_outline,
                        size: 18,
                        color: AppTheme.statusError,
                      ),
                      onPressed: () => _updateDraft(
                        current.copyWith(showLogo: false, clearLogo: true),
                      ),
                    ),
                  ],
                ],
              ],
            ),
            const Divider(height: 20),

            // 3. Header & Custom Titles
            SwitchListTile(
              contentPadding: EdgeInsets.zero,
              title: const Text('Customize Document Titles'),
              value: current.useCustomTitle,
              onChanged: enabled
                  ? (v) => _updateDraft(current.copyWith(useCustomTitle: v))
                  : null,
            ),
            if (current.useCustomTitle) ...[
              Row(
                children: [
                  if (isGstCompany)
                    Expanded(
                      child: TextField(
                        controller: _taxTitleCtrl,
                        enabled: enabled,
                        decoration: const InputDecoration(
                          labelText: 'GST Invoice Title',
                          isDense: true,
                          border: OutlineInputBorder(),
                        ),
                        onChanged: (_) => setState(() {}),
                      ),
                    ),
                  const SizedBox(width: 10),
                  Expanded(
                    child: TextField(
                      controller: _bosTitleCtrl,
                      enabled: enabled,
                      decoration: const InputDecoration(
                        labelText: 'Non-GST Title',
                        isDense: true,
                        border: OutlineInputBorder(),
                      ),
                      onChanged: (_) => setState(() {}),
                    ),
                  ),
                ],
              ),
              const SizedBox(height: 10),
            ],

            Container(
              padding: const EdgeInsets.all(10),
              decoration: BoxDecoration(
                color: AppTheme.primaryBlue.withValues(alpha: 0.06),
                borderRadius: BorderRadius.circular(8),
                border: Border.all(
                  color: AppTheme.primaryBlue.withValues(alpha: 0.25),
                ),
              ),
              child: isGstCompany
                  ? const Row(
                      children: [
                        Icon(
                          Icons.verified_user_outlined,
                          size: 16,
                          color: AppTheme.primaryBlue,
                        ),
                        SizedBox(width: 8),
                        Expanded(
                          child: Text(
                            'Mandatory GST Rule: Company GSTIN, Invoice No/Date (dd/MM/yyyy), Taxable Value, Tax Breakup, HSN, and Grand Total always stay visible on GST Tax Invoices.',
                            style: TextStyle(fontSize: 11.5),
                          ),
                        ),
                      ],
                    )
                  : const SizedBox.shrink(),
            ),
            const SizedBox(height: 10),

            Wrap(
              spacing: 10,
              runSpacing: 6,
              children: [
                if (isGstCompany)
                  FilterChip(
                    label: const Text('Show GST (Tax / GST%)'),
                    selected: current.showGstColumns,
                    onSelected: enabled
                        ? (v) => _updateDraft(
                            current.copyWith(
                              showGstColumns: v,
                              showGstin: v ? current.showGstin : false,
                              showHsn: v ? current.showHsn : false,
                              showCess: v ? current.showCess : false,
                            ),
                          )
                        : null,
                  ),
                if (isGstCompany)
                  ActionChip(
                    avatar: const Icon(
                      Icons.cleaning_services_outlined,
                      size: 15,
                    ),
                    label: const Text('Non-GST Clean Bill'),
                    onPressed: enabled
                        ? () => _updateDraft(
                            current.copyWith(
                              showGstColumns: false,
                              showGstin: false,
                              showHsn: false,
                              showCess: false,
                            ),
                          )
                        : null,
                  ),
                if (isGstCompany)
                  FilterChip(
                    label: const Text('GSTIN'),
                    selected: current.showGstin,
                    onSelected: enabled
                        ? (v) => _updateDraft(current.copyWith(showGstin: v))
                        : null,
                  ),
                if (isGstCompany)
                  FilterChip(
                    label: const Text('Phone'),
                    selected: current.showPhone,
                    onSelected: enabled
                        ? (v) => _updateDraft(current.copyWith(showPhone: v))
                        : null,
                  ),
                FilterChip(
                  label: const Text('Email'),
                  selected: current.showEmail,
                  onSelected: enabled
                      ? (v) => _updateDraft(current.copyWith(showEmail: v))
                      : null,
                ),
              ],
            ),
            const Divider(height: 20),

            // 4. Item Table Columns
            Text(
              'Item Line Columns',
              style: Theme.of(context).textTheme.labelLarge,
            ),
            const SizedBox(height: 6),
            Wrap(
              spacing: 8,
              runSpacing: 6,
              children: [
                if (isGstCompany)
                  FilterChip(
                    label: const Text('HSN'),
                    selected: current.showHsn,
                    onSelected: enabled
                        ? (v) => _updateDraft(current.copyWith(showHsn: v))
                        : null,
                  ),
                FilterChip(
                  label: const Text('Batch No'),
                  selected: current.showBatchNo,
                  onSelected: enabled
                      ? (v) => _updateDraft(current.copyWith(showBatchNo: v))
                      : null,
                ),
                FilterChip(
                  label: const Text('Expiry'),
                  selected: current.showExpiry,
                  onSelected: enabled
                      ? (v) => _updateDraft(current.copyWith(showExpiry: v))
                      : null,
                ),
                FilterChip(
                  label: const Text('Free Qty'),
                  selected: current.showFreeQty,
                  onSelected: enabled
                      ? (v) => _updateDraft(current.copyWith(showFreeQty: v))
                      : null,
                ),
                FilterChip(
                  label: const Text('Discount'),
                  selected: current.showDiscount,
                  onSelected: enabled
                      ? (v) => _updateDraft(current.copyWith(showDiscount: v))
                      : null,
                ),
                FilterChip(
                  label: const Text('MRP'),
                  selected: current.showMrp,
                  onSelected: enabled
                      ? (v) => _updateDraft(current.copyWith(showMrp: v))
                      : null,
                ),
                if (isGstCompany)
                  FilterChip(
                    label: const Text('Cess'),
                    selected: current.showCess,
                    onSelected: enabled
                        ? (v) => _updateDraft(current.copyWith(showCess: v))
                        : null,
                  ),
              ],
            ),
            const Divider(height: 20),

            // 5. Footer & Bank Details
            Text(
              'Footer & Payment Block',
              style: Theme.of(context).textTheme.labelLarge,
            ),
            const SizedBox(height: 6),
            Wrap(
              spacing: 8,
              runSpacing: 6,
              children: [
                FilterChip(
                  label: const Text('Previous Balance'),
                  selected: current.showPreviousBalance,
                  onSelected: enabled
                      ? (v) => _updateDraft(
                          current.copyWith(showPreviousBalance: v),
                        )
                      : null,
                ),
                FilterChip(
                  label: const Text('UPI QR Code'),
                  selected: current.showUpiQr,
                  onSelected: enabled
                      ? (v) => _updateDraft(current.copyWith(showUpiQr: v))
                      : null,
                ),
                FilterChip(
                  label: const Text('Amount in Words'),
                  selected: current.showAmountInWords,
                  onSelected: enabled
                      ? (v) =>
                            _updateDraft(current.copyWith(showAmountInWords: v))
                      : null,
                ),
                FilterChip(
                  label: const Text('Signatory Block'),
                  selected: current.showAuthorizedSignatory,
                  onSelected: enabled
                      ? (v) => _updateDraft(
                          current.copyWith(showAuthorizedSignatory: v),
                        )
                      : null,
                ),
                FilterChip(
                  label: const Text('Bank Details'),
                  selected: current.showBankDetails,
                  onSelected: enabled
                      ? (v) =>
                            _updateDraft(current.copyWith(showBankDetails: v))
                      : null,
                ),
              ],
            ),
            if (current.showBankDetails) ...[
              const SizedBox(height: 10),
              Row(
                children: [
                  Expanded(
                    child: TextField(
                      controller: _bankNameCtrl,
                      enabled: enabled,
                      decoration: const InputDecoration(
                        labelText: 'Bank Name',
                        isDense: true,
                        border: OutlineInputBorder(),
                      ),
                      onChanged: (_) => setState(() {}),
                    ),
                  ),
                  const SizedBox(width: 8),
                  Expanded(
                    child: TextField(
                      controller: _bankAcCtrl,
                      enabled: enabled,
                      decoration: const InputDecoration(
                        labelText: 'Account No',
                        isDense: true,
                        border: OutlineInputBorder(),
                      ),
                      onChanged: (_) => setState(() {}),
                    ),
                  ),
                ],
              ),
              const SizedBox(height: 8),
              Row(
                children: [
                  Expanded(
                    child: TextField(
                      controller: _bankIfscCtrl,
                      enabled: enabled,
                      decoration: const InputDecoration(
                        labelText: 'IFSC Code',
                        isDense: true,
                        border: OutlineInputBorder(),
                      ),
                      onChanged: (_) => setState(() {}),
                    ),
                  ),
                  const SizedBox(width: 8),
                  Expanded(
                    child: TextField(
                      controller: _bankBranchCtrl,
                      enabled: enabled,
                      decoration: const InputDecoration(
                        labelText: 'Branch',
                        isDense: true,
                        border: OutlineInputBorder(),
                      ),
                      onChanged: (_) => setState(() {}),
                    ),
                  ),
                ],
              ),
            ],
            const SizedBox(height: 10),
            TextField(
              controller: _signatoryCtrl,
              enabled: enabled && current.showAuthorizedSignatory,
              decoration: const InputDecoration(
                labelText: 'Signatory Label',
                isDense: true,
                border: OutlineInputBorder(),
              ),
              onChanged: (_) => setState(() {}),
            ),
            const SizedBox(height: 8),
            TextField(
              controller: _headerNoteCtrl,
              enabled: enabled,
              decoration: const InputDecoration(
                labelText: 'Header Note (Optional)',
                isDense: true,
                border: OutlineInputBorder(),
              ),
              onChanged: (_) => setState(() {}),
            ),
            const SizedBox(height: 8),
            TextField(
              controller: _footerNoteCtrl,
              enabled: enabled,
              decoration: const InputDecoration(
                labelText: 'Footer Note (Optional)',
                isDense: true,
                border: OutlineInputBorder(),
              ),
              onChanged: (_) => setState(() {}),
            ),
            const SizedBox(height: 8),
            TextField(
              controller: _termsCtrl,
              enabled: enabled,
              maxLines: 2,
              decoration: const InputDecoration(
                labelText: 'Terms & Conditions',
                isDense: true,
                border: OutlineInputBorder(),
              ),
              onChanged: (_) => setState(() {}),
            ),
            const SizedBox(height: 12),

            // Accent Color
            Row(
              children: [
                Text('Accent:', style: Theme.of(context).textTheme.labelLarge),
                const SizedBox(width: 8),
                ..._accentPresets.map((hex) {
                  final val = int.parse(hex.replaceFirst('#', ''), radix: 16);
                  final selected =
                      current.accentColorHex.toUpperCase() == hex.toUpperCase();
                  return Padding(
                    padding: const EdgeInsets.only(right: 6),
                    child: InkWell(
                      onTap: enabled
                          ? () {
                              _accentHexCtrl.text = hex;
                              _updateDraft(
                                current.copyWith(accentColorHex: hex),
                              );
                            }
                          : null,
                      child: Container(
                        width: 24,
                        height: 24,
                        decoration: BoxDecoration(
                          color: Color(0xFF000000 | val),
                          shape: BoxShape.circle,
                          border: Border.all(
                            color: selected ? Colors.black : Colors.white,
                            width: selected ? 2.5 : 1,
                          ),
                        ),
                      ),
                    ),
                  );
                }),
                const SizedBox(width: 8),
                SizedBox(
                  width: 100,
                  child: TextField(
                    controller: _accentHexCtrl,
                    enabled: enabled,
                    decoration: const InputDecoration(
                      labelText: '#RRGGBB',
                      isDense: true,
                      border: OutlineInputBorder(),
                    ),
                    onChanged: (_) => setState(() {}),
                  ),
                ),
              ],
            ),
            const Divider(height: 24),

            // Save / Cancel / Reset
            if (isAdmin)
              Wrap(
                spacing: 10,
                runSpacing: 8,
                children: [
                  ElevatedButton.icon(
                    onPressed: _saving ? null : _save,
                    icon: _saving
                        ? const SizedBox(
                            width: 14,
                            height: 14,
                            child: CircularProgressIndicator(
                              strokeWidth: 2,
                              color: Colors.white,
                            ),
                          )
                        : const Icon(Icons.save_outlined, size: 16),
                    label: const Text('Save Format'),
                  ),
                  OutlinedButton(
                    onPressed: _saving ? null : _cancelChanges,
                    child: const Text('Cancel'),
                  ),
                  TextButton.icon(
                    onPressed: _saving ? null : _resetToDefault,
                    icon: const Icon(Icons.restart_alt, size: 16),
                    label: const Text('Reset to Default'),
                  ),
                ],
              ),
          ],
        ),
      ),
    );
  }

  Widget _buildPreviewCard(BillPrintTemplateDto current) {
    final isGstCompany = ref.watch(isGstCompanyProvider);
    return Card(
      child: Padding(
        padding: const EdgeInsets.all(AppTheme.cardPadding),
        child: Column(
          crossAxisAlignment: CrossAxisAlignment.start,
          children: [
            Wrap(
              spacing: 10,
              runSpacing: 6,
              alignment: WrapAlignment.spaceBetween,
              crossAxisAlignment: WrapCrossAlignment.center,
              children: [
                Row(
                  mainAxisSize: MainAxisSize.min,
                  children: [
                    const Icon(
                      Icons.picture_as_pdf_outlined,
                      size: 20,
                      color: AppTheme.primaryBlue,
                    ),
                    const SizedBox(width: 8),
                    Text(
                      'Live Print Preview',
                      style: Theme.of(context).textTheme.titleMedium,
                    ),
                  ],
                ),
                if (isGstCompany)
                  SingleChildScrollView(
                    scrollDirection: Axis.horizontal,
                    child: SegmentedButton<bool>(
                      segments: const [
                        ButtonSegment(value: true, label: Text('GST Invoice')),
                        ButtonSegment(value: false, label: Text('Non-GST')),
                      ],
                      selected: {_sampleAsGstInvoice},
                      onSelectionChanged: (v) =>
                          setState(() => _sampleAsGstInvoice = v.first),
                    ),
                  ),
              ],
            ),
            const Divider(height: 18),
            FutureBuilder<Uint8List>(
              future: _buildSamplePdf(current),
              builder: (context, snapshot) {
                if (!snapshot.hasData) {
                  return const SizedBox(
                    height: 480,
                    child: Center(
                      child: CircularProgressIndicator(strokeWidth: 2),
                    ),
                  );
                }
                final bytes = snapshot.data!;
                if (widget.useLightweightPreview) {
                  return Container(
                    height: 320,
                    padding: const EdgeInsets.all(16),
                    decoration: BoxDecoration(
                      color: AppTheme.bgPage,
                      borderRadius: BorderRadius.circular(8),
                      border: Border.all(color: AppTheme.borderColor),
                    ),
                    child: Column(
                      crossAxisAlignment: CrossAxisAlignment.start,
                      children: [
                        Text(
                          'Preview Ready (${bytes.length} bytes) — ${current.defaultPaperSize}',
                          style: const TextStyle(fontWeight: FontWeight.w600),
                        ),
                        const SizedBox(height: 8),
                        Text(
                          'Title: ${current.useCustomTitle ? ((isGstCompany && _sampleAsGstInvoice) ? current.customTaxInvoiceTitle : current.customBillOfSupplyTitle) : ((isGstCompany && _sampleAsGstInvoice) ? 'TAX INVOICE' : 'BILL OF SUPPLY')}',
                        ),
                        Text('Accent: ${current.accentColorHex}'),
                        if (current.footerNote?.isNotEmpty ?? false)
                          Text('Footer: ${current.footerNote}'),
                      ],
                    ),
                  );
                }
                return SizedBox(
                  height: 620,
                  child: PdfPreview(
                    useActions: false,
                    canChangeOrientation: false,
                    canChangePageFormat: false,
                    allowPrinting: false,
                    allowSharing: false,
                    build: (_) async => bytes,
                  ),
                );
              },
            ),
          ],
        ),
      ),
    );
  }
}
