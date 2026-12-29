import 'dart:convert';
import 'package:flutter/services.dart';
import 'package:flutter_riverpod/flutter_riverpod.dart';
import 'package:material_ui/material_ui.dart';
import 'package:printing/printing.dart';
import '../../../app/theme/theme.dart';
import '../../../core/shortcuts/app_shortcuts.dart';
import '../../../core/widgets/confirm_discard_dialog.dart';
import '../../parties/domain/party_models.dart';
import '../../sales/domain/invoice_models.dart';
import '../../settings/data/settings_repository.dart';
import '../../vouchers/domain/voucher_models.dart';
import 'canvas_designer_controller.dart';
import 'canvas_layout_models.dart';
import 'canvas_pdf_renderer.dart';
import 'canvas_starter_templates.dart';

/// Interactive 3-pane Free-Canvas X/Y Millimeter Print Designer workspace.
class CanvasDesignerWorkspace extends ConsumerStatefulWidget {
  const CanvasDesignerWorkspace({
    super.key,
    required this.template,
    required this.isAdmin,
    required this.saving,
    required this.companyName,
    this.companyGstin,
    this.companyAddress,
    this.companyState,
    this.companyPhone,
    this.companyEmail,
    this.companyUpiId,
    this.useLightweightPreview = false,
    required this.onSaveTemplate,
    required this.onResetDefault,
  });

  final BillPrintTemplateDto template;
  final bool isAdmin;
  final bool saving;
  final String companyName;
  final String? companyGstin;
  final String? companyAddress;
  final String? companyState;
  final String? companyPhone;
  final String? companyEmail;
  final String? companyUpiId;
  final bool useLightweightPreview;
  final Future<void> Function(BillPrintTemplateDto nextTemplate) onSaveTemplate;
  final Future<void> Function() onResetDefault;

  @override
  ConsumerState<CanvasDesignerWorkspace> createState() =>
      _CanvasDesignerWorkspaceState();
}

class _CanvasDesignerWorkspaceState
    extends ConsumerState<CanvasDesignerWorkspace> {
  static const double _basePxPerMm = 3.0;
  static const List<String> _colorSwatches = [
    '#111827',
    '#1E3A8A',
    '#0F766E',
    '#7C2D12',
    '#475569',
    '#DC2626',
    '#FFFFFF',
    '#EFF6FF',
    '#F8FAFC',
  ];

  late CanvasDocType _docType;
  late CanvasDesignerController _ctrl;
  final _canvasFocusNode = FocusNode();
  bool _dirty = false;
  bool _showPdfPreview = false;
  int _narrowPane = 0; // 0 = Canvas, 1 = Palette, 2 = Inspector
  String _lastSyncedElSig = '';

  final _xCtrl = TextEditingController();
  final _yCtrl = TextEditingController();
  final _wCtrl = TextEditingController();
  final _hCtrl = TextEditingController();
  final _fontSizeCtrl = TextEditingController();
  final _staticTextCtrl = TextEditingController();
  final _labelCtrl = TextEditingController();

  @override
  void initState() {
    super.initState();
    _docType = CanvasDocType.salesInvoice;
    _ctrl = CanvasDesignerController(
      initialLayout: _resolveLayout(_docType, widget.template),
    );
    _ctrl.addListener(_onControllerChanged);
    _syncInspectorControllers();
  }

  @override
  void didUpdateWidget(covariant CanvasDesignerWorkspace oldWidget) {
    super.didUpdateWidget(oldWidget);
    if (oldWidget.template != widget.template && !_dirty) {
      _ctrl.loadLayout(_resolveLayout(_docType, widget.template));
      _syncInspectorControllers(force: true);
    }
  }

  @override
  void dispose() {
    _ctrl.removeListener(_onControllerChanged);
    _ctrl.dispose();
    _canvasFocusNode.dispose();
    _xCtrl.dispose();
    _yCtrl.dispose();
    _wCtrl.dispose();
    _hCtrl.dispose();
    _fontSizeCtrl.dispose();
    _staticTextCtrl.dispose();
    _labelCtrl.dispose();
    super.dispose();
  }

  CanvasPrintLayout _resolveLayout(
    CanvasDocType docType,
    BillPrintTemplateDto tpl,
  ) {
    final existing = tpl.canvasLayouts?[docType.apiKey];
    if (existing != null && existing.elements.isNotEmpty) {
      return existing;
    }
    return CanvasStarterTemplates.buildStarter(
      docType,
      paperSize: docType == CanvasDocType.posBill
          ? 'Thermal80mm'
          : tpl.defaultPaperSize,
      useCustomCanvas: existing?.useCustomCanvas ?? false,
      accentColorHex: tpl.accentColorHex,
    );
  }

  void _onControllerChanged() {
    if (!mounted) return;
    _dirty = true;
    _syncInspectorControllers();
    setState(() {});
  }

  void _syncInspectorControllers({bool force = false}) {
    final el = _ctrl.selectedElement;
    if (el == null) {
      _lastSyncedElSig = '';
      return;
    }
    final sig =
        '${el.id}:${el.xMm}:${el.yMm}:${el.wMm}:${el.hMm}:${el.fontSizePt}:${el.staticText}:${el.label}';
    if (!force && sig == _lastSyncedElSig) return;
    _lastSyncedElSig = sig;
    _xCtrl.text = el.xMm.toStringAsFixed(1);
    _yCtrl.text = el.yMm.toStringAsFixed(1);
    _wCtrl.text = el.wMm.toStringAsFixed(1);
    _hCtrl.text = el.hMm.toStringAsFixed(1);
    _fontSizeCtrl.text = el.fontSizePt.toStringAsFixed(1);
    _staticTextCtrl.text = el.staticText ?? '';
    _labelCtrl.text = el.label;
  }

  Future<void> _switchDocType(CanvasDocType next) async {
    if (next == _docType) return;
    if (_dirty) {
      final discard = await confirmDiscardChanges(
        context,
        title: 'Switch Document Layout?',
        message:
            'You have unsaved X/Y canvas changes on ${_docType.label}. Discard them and switch to ${next.label}?',
      );
      if (!discard || !mounted) return;
    }
    setState(() {
      _docType = next;
      _dirty = false;
      _showPdfPreview = false;
    });
    _ctrl.loadLayout(_resolveLayout(next, widget.template));
    _syncInspectorControllers(force: true);
  }

  Future<void> _saveCurrentLayout() async {
    final currentMap = Map<String, CanvasPrintLayout>.from(
      widget.template.canvasLayouts ?? const {},
    );
    currentMap[_docType.apiKey] = _ctrl.layout;
    final nextTpl = widget.template.copyWith(canvasLayouts: currentMap);
    await widget.onSaveTemplate(nextTpl);
    if (!mounted) return;
    setState(() => _dirty = false);
  }

  void _cancelCanvasChanges() {
    _ctrl.loadLayout(_resolveLayout(_docType, widget.template));
    _syncInspectorControllers(force: true);
    setState(() => _dirty = false);
  }

  Future<void> _confirmResetCanvas() async {
    final ok = await showDialog<bool>(
      context: context,
      builder: (ctx) => AlertDialog(
        title: Text('Reset ${_docType.label} Canvas?'),
        content: const Text(
          'Choose whether to reset only this document layout to its default starter positions or clear saved changes.',
        ),
        actions: [
          TextButton(
            onPressed: () => Navigator.of(ctx).pop(false),
            child: const Text('Cancel'),
          ),
          OutlinedButton(
            onPressed: () {
              Navigator.of(ctx).pop(true);
            },
            child: const Text('Reset Layout to Starter'),
          ),
        ],
      ),
    );
    if (ok == true && mounted) {
      _ctrl.resetToStarter(
        _docType,
        accentColorHex: widget.template.accentColorHex,
      );
      _syncInspectorControllers(force: true);
    }
  }

  void _tryDeleteSelected() {
    final sel = _ctrl.selectedElement;
    if (sel == null) return;
    if (!_ctrl.deleteElement(sel.id)) {
      ScaffoldMessenger.of(context).showSnackBar(
        SnackBar(
          backgroundColor: AppTheme.statusWarning,
          content: Text(
            '"${sel.label}" is required for GST compliance and cannot be deleted.',
          ),
        ),
      );
    }
  }

  KeyEventResult _handleCanvasKey(FocusNode node, KeyEvent event) {
    if (event is! KeyDownEvent || !widget.isAdmin || widget.saving) {
      return KeyEventResult.ignored;
    }
    if (isTextInputFocused()) return KeyEventResult.ignored;

    final ctrl = isPrimaryModifierPressed();
    final shift = isShiftPressed();
    final key = event.logicalKey;

    if (ctrl && key == LogicalKeyboardKey.keyZ) {
      if (_ctrl.undo()) return KeyEventResult.handled;
    }
    if (ctrl && key == LogicalKeyboardKey.keyY) {
      if (_ctrl.redo()) return KeyEventResult.handled;
    }
    if (key == LogicalKeyboardKey.delete || key == LogicalKeyboardKey.backspace) {
      if (_ctrl.selectedElement != null) {
        _tryDeleteSelected();
        return KeyEventResult.handled;
      }
    }
    final step = shift ? 5.0 : 1.0;
    if (key == LogicalKeyboardKey.arrowLeft) {
      _ctrl.nudgeSelected(-step, 0);
      return KeyEventResult.handled;
    }
    if (key == LogicalKeyboardKey.arrowRight) {
      _ctrl.nudgeSelected(step, 0);
      return KeyEventResult.handled;
    }
    if (key == LogicalKeyboardKey.arrowUp) {
      _ctrl.nudgeSelected(0, -step);
      return KeyEventResult.handled;
    }
    if (key == LogicalKeyboardKey.arrowDown) {
      _ctrl.nudgeSelected(0, step);
      return KeyEventResult.handled;
    }
    return KeyEventResult.ignored;
  }

  Future<Uint8List> _buildLivePdfBytes() {
    final layout = _ctrl.layout;
    if (_docType.isVoucher) {
      final vType = switch (_docType) {
        CanvasDocType.paymentVoucher => 'Payment',
        CanvasDocType.contraVoucher => 'Contra',
        CanvasDocType.journalVoucher => 'Journal',
        _ => 'Receipt',
      };
      final sampleVoucher = VoucherResponseDto(
        id: 101,
        financialYearId: 1,
        voucherDate: DateTime(2026, 6, 15),
        voucherType: vType,
        voucherNo: '${vType.substring(0, 3).toUpperCase()}/26-27/0012',
        narration: 'Sample ${vType.toLowerCase()} entry for live layout preview',
        status: 'Posted',
        instrumentType: 'NEFT',
        instrumentNo: 'UTR-88412',
        instrumentDate: DateTime(2026, 6, 15),
        isReconciled: false,
        isAutoGenerated: false,
        createdBy: 'Admin',
        isAudited: false,
        requiresReAudit: false,
        lines: const [
          VoucherLineDto(
            id: 1,
            accountId: 1,
            invoiceId: null,
            debit: 2242,
            credit: 0,
            remarks: 'HDFC Bank A/C',
          ),
          VoucherLineDto(
            id: 2,
            accountId: 2,
            invoiceId: null,
            debit: 0,
            credit: 2242,
            remarks: 'Against Bill SAL/26-27/0108',
          ),
        ],
      );
      return buildVoucherPdf(
        voucher: sampleVoucher,
        companyName: widget.companyName,
        companyGstin: widget.companyGstin,
        companyAddress: widget.companyAddress,
        accountNamesById: const {
          1: 'HDFC Bank Current A/C',
          2: 'Shree Ganesh Traders',
        },
        template: widget.template.copyWith(
          canvasLayouts: {
            ...?widget.template.canvasLayouts,
            _docType.apiKey: layout.copyWith(useCustomCanvas: true),
          },
        ),
      );
    }

    final invType = switch (_docType) {
      CanvasDocType.purchaseInvoice => 'Purchase',
      CanvasDocType.salesReturn => 'SalesReturn',
      CanvasDocType.purchaseReturn => 'PurchaseReturn',
      _ => 'Sales',
    };
    final sampleInvoice = InvoiceDto(
      id: 999,
      financialYearId: 1,
      partyId: 1,
      partyName: 'Shree Ganesh Traders',
      invoiceType: invType,
      invoiceNo: 'SAL/26-27/0108',
      invoiceDate: DateTime(2026, 6, 15),
      dueDate: DateTime(2026, 6, 30),
      grossAmount: 2000,
      discountAmount: 100,
      taxAmount: 342,
      netAmount: 2242,
      remarks: 'Sample preview invoice',
      isCancelled: false,
      items: [
        InvoiceItemDto(
          id: 1,
          productId: 1,
          productName: 'Refined Groundnut Oil 15L Tin',
          quantity: 1,
          rate: 2000,
          discount: 100,
          gstPercent: 18,
          taxableAmount: 1900,
          amount: 2242,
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
    return buildCustomCanvasInvoicePdf(
      layout: layout,
      invoice: sampleInvoice,
      companyName: widget.companyName,
      companyGstin: widget.companyGstin,
      companyAddress: widget.companyAddress,
      companyState: widget.companyState,
      companyPhone: widget.companyPhone,
      companyEmail: widget.companyEmail,
      companyUpiId: widget.companyUpiId,
      party: sampleParty,
      productHsnById: const {1: '15089091'},
      productMrpById: const {1: 2450},
      previousBalance: 1500,
      template: widget.template,
    );
  }

  @override
  Widget build(BuildContext context) {
    final layout = _ctrl.layout;
    final enabled = widget.isAdmin && !widget.saving;

    return Card(
      child: Padding(
        padding: const EdgeInsets.all(14),
        child: Column(
          crossAxisAlignment: CrossAxisAlignment.stretch,
          children: [
            _buildToolbar(layout, enabled),
            const Divider(height: 16),
            LayoutBuilder(
              builder: (context, constraints) {
                final isWide = constraints.maxWidth >= 980;
                if (isWide) {
                  return SizedBox(
                    height: 680,
                    child: Row(
                      crossAxisAlignment: CrossAxisAlignment.stretch,
                      children: [
                        SizedBox(
                          width: 220,
                          child: _buildPalettePane(layout, enabled),
                        ),
                        const SizedBox(width: 12),
                        Expanded(
                          child: _showPdfPreview
                              ? _buildLivePdfPane(layout)
                              : _buildCanvasStage(layout, enabled),
                        ),
                        const SizedBox(width: 12),
                        SizedBox(
                          width: 285,
                          child: _buildInspectorPane(enabled),
                        ),
                      ],
                    ),
                  );
                }

                return Column(
                  crossAxisAlignment: CrossAxisAlignment.stretch,
                  children: [
                    SegmentedButton<int>(
                      segments: const [
                        ButtonSegment(value: 0, label: Text('Canvas')),
                        ButtonSegment(value: 1, label: Text('Elements')),
                        ButtonSegment(value: 2, label: Text('Properties')),
                      ],
                      selected: {_narrowPane},
                      onSelectionChanged: (s) =>
                          setState(() => _narrowPane = s.first),
                    ),
                    const SizedBox(height: 10),
                    SizedBox(
                      height: 540,
                      child: switch (_narrowPane) {
                        1 => _buildPalettePane(layout, enabled),
                        2 => _buildInspectorPane(enabled),
                        _ => _showPdfPreview
                            ? _buildLivePdfPane(layout)
                            : _buildCanvasStage(layout, enabled),
                      },
                    ),
                  ],
                );
              },
            ),
          ],
        ),
      ),
    );
  }

  Widget _buildToolbar(CanvasPrintLayout layout, bool enabled) {
    return Wrap(
      spacing: 10,
      runSpacing: 8,
      crossAxisAlignment: WrapCrossAlignment.center,
      children: [
        DropdownButton<CanvasDocType>(
          value: _docType,
          underline: const SizedBox.shrink(),
          items: CanvasDocType.values
              .map(
                (dt) => DropdownMenuItem(
                  value: dt,
                  child: Text(
                    dt.label,
                    style: const TextStyle(
                      fontSize: 13,
                      fontWeight: FontWeight.w600,
                    ),
                  ),
                ),
              )
              .toList(),
          onChanged: (v) {
            if (v != null) _switchDocType(v);
          },
        ),
        Row(
          mainAxisSize: MainAxisSize.min,
          children: [
            const Text('Use Custom Canvas', style: TextStyle(fontSize: 12.5)),
            const SizedBox(width: 4),
            Switch(
              value: layout.useCustomCanvas,
              onChanged: enabled ? _ctrl.setUseCustomCanvas : null,
            ),
          ],
        ),
        SegmentedButton<String>(
          style: const ButtonStyle(
            visualDensity: VisualDensity.compact,
            tapTargetSize: MaterialTapTargetSize.shrinkWrap,
          ),
          segments: const [
            ButtonSegment(value: 'A4', label: Text('A4')),
            ButtonSegment(value: 'A5', label: Text('A5')),
            ButtonSegment(value: 'Thermal80mm', label: Text('80mm')),
          ],
          selected: {layout.paperSize},
          onSelectionChanged: enabled
              ? (s) => _ctrl.switchPaperSize(
                    _docType,
                    s.first,
                    accentColorHex: widget.template.accentColorHex,
                  )
              : null,
        ),
        PopupMenuButton<CanvasStarterPreset>(
          enabled: enabled,
          tooltip: 'Load Starter Style Preset',
          onSelected: (p) => _ctrl.applyPreset(
            _docType,
            p,
            accentColorHex: widget.template.accentColorHex,
          ),
          itemBuilder: (_) => CanvasStarterPreset.values
              .map((p) => PopupMenuItem(value: p, child: Text(p.label)))
              .toList(),
          child: Container(
            padding: const EdgeInsets.symmetric(horizontal: 10, vertical: 6),
            decoration: BoxDecoration(
              border: Border.all(color: AppTheme.borderColor),
              borderRadius: BorderRadius.circular(6),
            ),
            child: const Row(
              mainAxisSize: MainAxisSize.min,
              children: [
                Icon(Icons.auto_awesome_outlined, size: 15),
                SizedBox(width: 4),
                Text('Preset', style: TextStyle(fontSize: 12.5)),
              ],
            ),
          ),
        ),
        Row(
          mainAxisSize: MainAxisSize.min,
          children: [
            IconButton(
              tooltip: 'Zoom Out',
              icon: const Icon(Icons.zoom_out, size: 18),
              onPressed: () => _ctrl.setZoom(_ctrl.zoom - 0.1),
            ),
            Text('${(_ctrl.zoom * 100).round()}%',
                style: const TextStyle(fontSize: 12)),
            IconButton(
              tooltip: 'Zoom In',
              icon: const Icon(Icons.zoom_in, size: 18),
              onPressed: () => _ctrl.setZoom(_ctrl.zoom + 0.1),
            ),
          ],
        ),
        FilterChip(
          label: const Text('Grid', style: TextStyle(fontSize: 12)),
          selected: _ctrl.showGrid,
          onSelected: _ctrl.setShowGrid,
        ),
        FilterChip(
          label: const Text('Snap', style: TextStyle(fontSize: 12)),
          selected: layout.snapToGrid,
          onSelected: enabled ? _ctrl.setSnapToGrid : null,
        ),
        IconButton(
          tooltip: 'Undo (Ctrl+Z)',
          icon: const Icon(Icons.undo, size: 18),
          onPressed: enabled && _ctrl.canUndo ? _ctrl.undo : null,
        ),
        IconButton(
          tooltip: 'Redo (Ctrl+Y)',
          icon: const Icon(Icons.redo, size: 18),
          onPressed: enabled && _ctrl.canRedo ? _ctrl.redo : null,
        ),
        OutlinedButton.icon(
          onPressed: () => setState(() => _showPdfPreview = !_showPdfPreview),
          icon: Icon(
            _showPdfPreview
                ? Icons.edit_outlined
                : Icons.picture_as_pdf_outlined,
            size: 16,
          ),
          label: Text(_showPdfPreview ? 'Back to Canvas' : 'Live PDF Preview'),
        ),
        if (widget.isAdmin) ...[
          ElevatedButton.icon(
            onPressed: widget.saving ? null : _saveCurrentLayout,
            icon: const Icon(Icons.save_outlined, size: 16),
            label: Text(widget.saving ? 'Saving...' : 'Save Layout'),
          ),
          OutlinedButton(
            onPressed: (!_dirty || widget.saving) ? null : _cancelCanvasChanges,
            child: const Text('Cancel'),
          ),
          TextButton.icon(
            onPressed: widget.saving ? null : _confirmResetCanvas,
            icon: const Icon(Icons.restart_alt, size: 16),
            label: const Text('Reset'),
          ),
        ],
      ],
    );
  }

  Widget _buildPalettePane(CanvasPrintLayout layout, bool enabled) {
    return Container(
      decoration: BoxDecoration(
        color: AppTheme.bgPage,
        borderRadius: BorderRadius.circular(8),
        border: Border.all(color: AppTheme.borderColor),
      ),
      padding: const EdgeInsets.all(10),
      child: Column(
        crossAxisAlignment: CrossAxisAlignment.stretch,
        children: [
          const Text(
            'Add Elements',
            style: TextStyle(fontSize: 12.5, fontWeight: FontWeight.w700),
          ),
          const SizedBox(height: 8),
          Wrap(
            spacing: 6,
            runSpacing: 6,
            children: [
              _paletteBtn(CanvasElementType.field, Icons.data_object, enabled),
              _paletteBtn(CanvasElementType.text, Icons.title, enabled),
              _paletteBtn(CanvasElementType.logo, Icons.image_outlined, enabled),
              if (!_docType.isVoucher)
                _paletteBtn(CanvasElementType.upiQr, Icons.qr_code_2, enabled),
              _paletteBtn(
                  CanvasElementType.table, Icons.table_chart_outlined, enabled),
              _paletteBtn(
                  CanvasElementType.line, Icons.horizontal_rule, enabled),
              _paletteBtn(
                  CanvasElementType.box, Icons.crop_square_outlined, enabled),
            ],
          ),
          const Divider(height: 18),
          Text(
            'Layers (${layout.elements.length})',
            style: const TextStyle(fontSize: 12.5, fontWeight: FontWeight.w700),
          ),
          const SizedBox(height: 6),
          Expanded(
            child: ListView.builder(
              itemCount: layout.elements.length,
              itemBuilder: (context, idx) {
                final el = layout.elements[layout.elements.length - 1 - idx];
                final isSelected = _ctrl.selectedId == el.id;
                return InkWell(
                  onTap: () => _ctrl.selectElement(el.id),
                  child: Container(
                    padding:
                        const EdgeInsets.symmetric(horizontal: 8, vertical: 6),
                    margin: const EdgeInsets.only(bottom: 3),
                    decoration: BoxDecoration(
                      color: isSelected
                          ? AppTheme.primaryBlue.withValues(alpha: 0.12)
                          : AppTheme.bgCard,
                      borderRadius: BorderRadius.circular(6),
                      border: Border.all(
                        color: isSelected
                            ? AppTheme.primaryBlue
                            : AppTheme.borderColor,
                      ),
                    ),
                    child: Row(
                      children: [
                        if (el.lockedMandatoryGst)
                          const Padding(
                            padding: EdgeInsets.only(right: 4),
                            child: Icon(Icons.lock_outline,
                                size: 13, color: AppTheme.statusWarning),
                          ),
                        Expanded(
                          child: Text(
                            el.label.isNotEmpty
                                ? el.label
                                : (el.fieldKey ?? el.type.label),
                            overflow: TextOverflow.ellipsis,
                            style: TextStyle(
                              fontSize: 11.5,
                              fontWeight:
                                  isSelected ? FontWeight.w700 : FontWeight.w500,
                              color: el.visible
                                  ? AppTheme.textPrimary
                                  : AppTheme.textMuted,
                            ),
                          ),
                        ),
                        Icon(
                          el.visible
                              ? Icons.visibility_outlined
                              : Icons.visibility_off_outlined,
                          size: 13,
                          color: AppTheme.textMuted,
                        ),
                      ],
                    ),
                  ),
                );
              },
            ),
          ),
        ],
      ),
    );
  }

  Widget _paletteBtn(CanvasElementType type, IconData icon, bool enabled) {
    return OutlinedButton.icon(
      style: OutlinedButton.styleFrom(
        padding: const EdgeInsets.symmetric(horizontal: 8, vertical: 6),
        minimumSize: const Size(0, 30),
        visualDensity: VisualDensity.compact,
      ),
      onPressed: enabled ? () => _ctrl.addElement(type) : null,
      icon: Icon(icon, size: 14),
      label: Text(type.label, style: const TextStyle(fontSize: 11.5)),
    );
  }

  Widget _buildCanvasStage(CanvasPrintLayout layout, bool enabled) {
    final spec = layout.paperSpec;
    final pxPerMm = _basePxPerMm * _ctrl.zoom;
    final sheetW = spec.widthMm * pxPerMm;
    final sheetH = spec.heightMm * pxPerMm;

    return Focus(
      focusNode: _canvasFocusNode,
      onKeyEvent: _handleCanvasKey,
      child: GestureDetector(
        onTap: () {
          _canvasFocusNode.requestFocus();
          _ctrl.selectElement(null);
        },
        child: Container(
          decoration: BoxDecoration(
            color: const Color(0xFFE2E8F0),
            borderRadius: BorderRadius.circular(8),
            border: Border.all(color: AppTheme.borderColor),
          ),
          child: InteractiveViewer(
            constrained: false,
            boundaryMargin: const EdgeInsets.all(24),
            minScale: 0.5,
            maxScale: 2.0,
            child: Padding(
              padding: const EdgeInsets.all(20),
              child: Container(
                width: sheetW,
                height: sheetH,
                decoration: BoxDecoration(
                  color: Colors.white,
                  boxShadow: [
                    BoxShadow(
                      color: Colors.black.withValues(alpha: 0.15),
                      blurRadius: 12,
                      offset: const Offset(0, 4),
                    ),
                  ],
                ),
                child: Stack(
                  clipBehavior: Clip.none,
                  children: [
                    if (_ctrl.showGrid)
                      CustomPaint(
                        size: Size(sheetW, sheetH),
                        painter: _MillimeterGridPainter(
                          gridMm: layout.gridSizeMm <= 0 ? 2 : layout.gridSizeMm,
                          pxPerMm: pxPerMm,
                        ),
                      ),
                    for (final el in layout.elements)
                      if (el.visible || _ctrl.selectedId == el.id)
                        _buildCanvasElementBox(el, pxPerMm, enabled),
                    if (_ctrl.guideXMm != null)
                      Positioned(
                        left: _ctrl.guideXMm! * pxPerMm,
                        top: 0,
                        bottom: 0,
                        child: Container(width: 1, color: AppTheme.primaryBlue),
                      ),
                    if (_ctrl.guideYMm != null)
                      Positioned(
                        top: _ctrl.guideYMm! * pxPerMm,
                        left: 0,
                        right: 0,
                        child: Container(height: 1, color: AppTheme.primaryBlue),
                      ),
                  ],
                ),
              ),
            ),
          ),
        ),
      ),
    );
  }

  Widget _buildCanvasElementBox(
    CanvasElement el,
    double pxPerMm,
    bool enabled,
  ) {
    final isSelected = _ctrl.selectedId == el.id;
    final fg = _hexColor(el.colorHex, const Color(0xFF111827));
    final bg = el.bgColorHex != null ? _hexColor(el.bgColorHex!, Colors.transparent) : null;
    final borderCol = el.borderColorHex != null
        ? _hexColor(el.borderColorHex!, Colors.grey)
        : Colors.grey.shade400;

    return Positioned(
      left: el.xMm * pxPerMm,
      top: el.yMm * pxPerMm,
      width: el.wMm * pxPerMm,
      height: el.hMm * pxPerMm,
      child: GestureDetector(
        onTap: () {
          _canvasFocusNode.requestFocus();
          _ctrl.selectElement(el.id);
        },
        onPanStart: enabled
            ? (_) {
                _canvasFocusNode.requestFocus();
                _ctrl.selectElement(el.id);
                _ctrl.beginDragSession();
              }
            : null,
        onPanUpdate: enabled
            ? (details) {
                _ctrl.moveElement(
                  el.id,
                  details.delta.dx / pxPerMm,
                  details.delta.dy / pxPerMm,
                  recordUndo: false,
                );
              }
            : null,
        onPanEnd: enabled ? (_) => _ctrl.endDragSession() : null,
        child: Stack(
          clipBehavior: Clip.none,
          children: [
            Opacity(
              opacity: el.visible ? 1.0 : 0.35,
              child: Container(
                width: double.infinity,
                height: double.infinity,
                decoration: BoxDecoration(
                  color: el.type == CanvasElementType.line ? fg : bg,
                  border: isSelected
                      ? Border.all(color: AppTheme.primaryBlue, width: 1.8)
                      : (el.borderWidthPt > 0
                          ? Border.all(
                              color: borderCol,
                              width: el.borderWidthPt,
                            )
                          : Border.all(
                              color: Colors.grey.withValues(alpha: 0.25),
                              width: 0.6,
                            )),
                ),
                padding: el.type == CanvasElementType.line
                    ? EdgeInsets.zero
                    : const EdgeInsets.symmetric(horizontal: 2, vertical: 1),
                child: _buildCanvasElementContent(el, fg, pxPerMm),
              ),
            ),
            if (el.lockedMandatoryGst && isSelected)
              Positioned(
                right: 2,
                top: -10,
                child: Container(
                  padding: const EdgeInsets.symmetric(horizontal: 4, vertical: 1),
                  decoration: BoxDecoration(
                    color: AppTheme.statusWarning,
                    borderRadius: BorderRadius.circular(4),
                  ),
                  child: const Row(
                    mainAxisSize: MainAxisSize.min,
                    children: [
                      Icon(Icons.lock, size: 10, color: Colors.white),
                      SizedBox(width: 2),
                      Text('GST Req',
                          style: TextStyle(fontSize: 8.5, color: Colors.white)),
                    ],
                  ),
                ),
              ),
            if (isSelected && enabled)
              Positioned(
                right: -5,
                bottom: -5,
                child: MouseRegion(
                  cursor: SystemMouseCursors.resizeUpLeftDownRight,
                  child: GestureDetector(
                    onPanStart: (_) => _ctrl.beginDragSession(),
                    onPanUpdate: (details) => _ctrl.resizeElement(
                      el.id,
                      details.delta.dx / pxPerMm,
                      details.delta.dy / pxPerMm,
                      recordUndo: false,
                    ),
                    onPanEnd: (_) => _ctrl.endDragSession(),
                    child: Container(
                      width: 11,
                      height: 11,
                      decoration: BoxDecoration(
                        color: AppTheme.primaryBlue,
                        border: Border.all(color: Colors.white, width: 1.2),
                        borderRadius: BorderRadius.circular(2),
                      ),
                    ),
                  ),
                ),
              ),
          ],
        ),
      ),
    );
  }

  Widget _buildCanvasElementContent(
    CanvasElement el,
    Color fg,
    double pxPerMm,
  ) {
    switch (el.type) {
      case CanvasElementType.line:
      case CanvasElementType.box:
        return const SizedBox.shrink();
      case CanvasElementType.logo:
        if (widget.template.logoBase64?.isNotEmpty == true) {
          try {
            var b64 = widget.template.logoBase64!.trim();
            final idx = b64.indexOf(',');
            if (b64.startsWith('data:') && idx > 0) b64 = b64.substring(idx + 1);
            return Image.memory(base64Decode(b64), fit: BoxFit.contain);
          } catch (_) {}
        }
        return const Center(
          child: Icon(Icons.image_outlined, size: 20, color: AppTheme.textMuted),
        );
      case CanvasElementType.upiQr:
        return const Center(
          child: Column(
            mainAxisSize: MainAxisSize.min,
            children: [
              Icon(Icons.qr_code_2, size: 26, color: AppTheme.textPrimary),
              Text('UPI QR', style: TextStyle(fontSize: 7.5)),
            ],
          ),
        );
      case CanvasElementType.table:
        final cols = (el.tableColumns ?? const [])
            .where((c) => c.visible)
            .toList();
        return Column(
          crossAxisAlignment: CrossAxisAlignment.stretch,
          children: [
            Container(
              color: _hexColor(
                el.borderColorHex ?? '#1E3A8A',
                AppTheme.primaryBlue,
              ),
              padding: const EdgeInsets.symmetric(horizontal: 4, vertical: 3),
              child: Row(
                children: cols
                    .map(
                      (c) => Expanded(
                        flex: (c.widthWeight * 10).round().clamp(1, 100),
                        child: Text(
                          c.label,
                          overflow: TextOverflow.ellipsis,
                          textAlign: _textAlign(c.align),
                          style: const TextStyle(
                            color: Colors.white,
                            fontSize: 8.5,
                            fontWeight: FontWeight.w700,
                          ),
                        ),
                      ),
                    )
                    .toList(),
              ),
            ),
            const Expanded(
              child: Center(
                child: Text(
                  'Sample Line Items Row 1…N',
                  style: TextStyle(fontSize: 9, color: AppTheme.textMuted),
                ),
              ),
            ),
          ],
        );
      case CanvasElementType.text:
      case CanvasElementType.field:
        final sample = el.type == CanvasElementType.field
            ? (_sampleTextFor(el.fieldKey, el.staticText))
            : (el.staticText ?? el.label);
        return Text(
          sample,
          overflow: TextOverflow.ellipsis,
          maxLines: 4,
          textAlign: _textAlign(el.align),
          style: TextStyle(
            fontSize: (el.fontSizePt * (pxPerMm / 2.8346)).clamp(7.0, 42.0),
            fontWeight: el.isBold ? FontWeight.w700 : FontWeight.w400,
            fontStyle: el.isItalic ? FontStyle.italic : FontStyle.normal,
            color: fg,
          ),
        );
    }
  }

  String _sampleTextFor(String? fieldKey, String? fallback) {
    for (final f in fieldsForDocType(_docType)) {
      if (f.key == fieldKey) return f.sampleValue;
    }
    return fallback ?? (fieldKey ?? '');
  }

  Widget _buildLivePdfPane(CanvasPrintLayout layout) {
    return FutureBuilder<Uint8List>(
      future: _buildLivePdfBytes(),
      builder: (context, snap) {
        if (!snap.hasData) {
          return const Center(child: CircularProgressIndicator(strokeWidth: 2));
        }
        final bytes = snap.data!;
        if (widget.useLightweightPreview) {
          return Container(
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
                  '1:1 Vector PDF Ready (${bytes.length} bytes) — ${_docType.label} (${layout.paperSize})',
                  style: const TextStyle(fontWeight: FontWeight.w700),
                ),
                const SizedBox(height: 8),
                Text('Elements: ${layout.elements.length}'),
                Text('Custom Canvas Enabled: ${layout.useCustomCanvas}'),
              ],
            ),
          );
        }
        return PdfPreview(
          useActions: false,
          canChangeOrientation: false,
          canChangePageFormat: false,
          allowPrinting: false,
          allowSharing: false,
          build: (_) async => bytes,
        );
      },
    );
  }

  Widget _buildInspectorPane(bool enabled) {
    final el = _ctrl.selectedElement;
    return Container(
      decoration: BoxDecoration(
        color: AppTheme.bgPage,
        borderRadius: BorderRadius.circular(8),
        border: Border.all(color: AppTheme.borderColor),
      ),
      padding: const EdgeInsets.all(10),
      child: el == null
          ? const Center(
              child: Text(
                'Select any element on the canvas or Layers list to inspect X / Y / W / H (mm), typography, colors & table columns.',
                textAlign: TextAlign.center,
                style: TextStyle(fontSize: 12, color: AppTheme.textMuted),
              ),
            )
          : SingleChildScrollView(
              child: Column(
                crossAxisAlignment: CrossAxisAlignment.stretch,
                children: [
                  Row(
                    children: [
                      Expanded(
                        child: Text(
                          el.label.isNotEmpty ? el.label : el.type.label,
                          style: const TextStyle(
                            fontSize: 13,
                            fontWeight: FontWeight.w700,
                          ),
                          overflow: TextOverflow.ellipsis,
                        ),
                      ),
                      if (el.lockedMandatoryGst)
                        const Tooltip(
                          message: 'Required for GST compliance',
                          child: Icon(Icons.lock_outline,
                              size: 16, color: AppTheme.statusWarning),
                        ),
                    ],
                  ),
                  const Divider(height: 14),
                  TextField(
                    controller: _labelCtrl,
                    enabled: enabled,
                    decoration: const InputDecoration(
                      labelText: 'Element Label',
                      isDense: true,
                      border: OutlineInputBorder(),
                    ),
                    onChanged: (v) => _ctrl.updateElement(
                      el.id,
                      el.copyWith(label: v),
                      recordUndo: false,
                    ),
                  ),
                  const SizedBox(height: 8),
                  Row(
                    children: [
                      Expanded(child: _numField('X (mm)', _xCtrl, enabled, (v) {
                        _ctrl.updateElement(el.id, el.copyWith(xMm: v));
                      })),
                      const SizedBox(width: 6),
                      Expanded(child: _numField('Y (mm)', _yCtrl, enabled, (v) {
                        _ctrl.updateElement(el.id, el.copyWith(yMm: v));
                      })),
                    ],
                  ),
                  const SizedBox(height: 6),
                  Row(
                    children: [
                      Expanded(child: _numField('W (mm)', _wCtrl, enabled, (v) {
                        _ctrl.updateElement(el.id, el.copyWith(wMm: v));
                      })),
                      const SizedBox(width: 6),
                      Expanded(child: _numField('H (mm)', _hCtrl, enabled, (v) {
                        _ctrl.updateElement(el.id, el.copyWith(hMm: v));
                      })),
                    ],
                  ),
                  const SizedBox(height: 8),
                  if (el.type == CanvasElementType.field) ...[
                    DropdownButtonFormField<String>(
                      initialValue: fieldsForDocType(_docType)
                              .any((f) => f.key == el.fieldKey)
                          ? el.fieldKey
                          : null,
                      decoration: const InputDecoration(
                        labelText: 'Dynamic Field Key',
                        isDense: true,
                        border: OutlineInputBorder(),
                      ),
                      items: fieldsForDocType(_docType)
                          .map((f) => DropdownMenuItem(
                                value: f.key,
                                child: Text('${f.label} (${f.key})',
                                    overflow: TextOverflow.ellipsis,
                                    style: const TextStyle(fontSize: 12)),
                              ))
                          .toList(),
                      onChanged: enabled
                          ? (v) => _ctrl.updateElement(
                                el.id,
                                el.copyWith(fieldKey: v),
                              )
                          : null,
                    ),
                    const SizedBox(height: 8),
                  ],
                  if (el.type == CanvasElementType.text ||
                      (el.type == CanvasElementType.field &&
                          el.fieldKey == 'doc.title')) ...[
                    TextField(
                      controller: _staticTextCtrl,
                      enabled: enabled,
                      maxLines: 2,
                      decoration: const InputDecoration(
                        labelText: 'Static Text / Override Title',
                        isDense: true,
                        border: OutlineInputBorder(),
                      ),
                      onChanged: (v) => _ctrl.updateElement(
                        el.id,
                        el.copyWith(staticText: v),
                        recordUndo: false,
                      ),
                    ),
                    const SizedBox(height: 8),
                  ],
                  if (el.type == CanvasElementType.text ||
                      el.type == CanvasElementType.field ||
                      el.type == CanvasElementType.table) ...[
                    Row(
                      children: [
                        Expanded(
                          child: _numField(
                            'Font (pt)',
                            _fontSizeCtrl,
                            enabled,
                            (v) => _ctrl.updateElement(
                              el.id,
                              el.copyWith(fontSizePt: v),
                            ),
                          ),
                        ),
                        const SizedBox(width: 6),
                        IconButton(
                          tooltip: 'Bold',
                          icon: Icon(
                            Icons.format_bold,
                            color: el.isBold
                                ? AppTheme.primaryBlue
                                : AppTheme.textSecondary,
                          ),
                          onPressed: enabled
                              ? () => _ctrl.updateElement(
                                    el.id,
                                    el.copyWith(isBold: !el.isBold),
                                  )
                              : null,
                        ),
                        IconButton(
                          tooltip: 'Italic',
                          icon: Icon(
                            Icons.format_italic,
                            color: el.isItalic
                                ? AppTheme.primaryBlue
                                : AppTheme.textSecondary,
                          ),
                          onPressed: enabled
                              ? () => _ctrl.updateElement(
                                    el.id,
                                    el.copyWith(isItalic: !el.isItalic),
                                  )
                              : null,
                        ),
                      ],
                    ),
                    const SizedBox(height: 6),
                    SegmentedButton<String>(
                      style: const ButtonStyle(
                        visualDensity: VisualDensity.compact,
                      ),
                      segments: const [
                        ButtonSegment(value: 'left', label: Text('Left')),
                        ButtonSegment(value: 'center', label: Text('Center')),
                        ButtonSegment(value: 'right', label: Text('Right')),
                      ],
                      selected: {el.align},
                      onSelectionChanged: enabled
                          ? (s) => _ctrl.updateElement(
                                el.id,
                                el.copyWith(align: s.first),
                              )
                          : null,
                    ),
                    const SizedBox(height: 8),
                  ],
                  const Text('Text / Line Color',
                      style: TextStyle(fontSize: 11.5, fontWeight: FontWeight.w600)),
                  const SizedBox(height: 4),
                  _swatchRow(el.colorHex, enabled, (hex) {
                    _ctrl.updateElement(el.id, el.copyWith(colorHex: hex));
                  }),
                  const SizedBox(height: 8),
                  SwitchListTile(
                    contentPadding: EdgeInsets.zero,
                    dense: true,
                    title: const Text('Visible', style: TextStyle(fontSize: 12.5)),
                    subtitle: el.lockedMandatoryGst
                        ? const Text(
                            'Required for GST',
                            style: TextStyle(
                              fontSize: 11,
                              color: AppTheme.statusWarning,
                            ),
                          )
                        : null,
                    value: el.visible,
                    onChanged: enabled && !el.lockedMandatoryGst
                        ? (v) => _ctrl.updateElement(
                              el.id,
                              el.copyWith(visible: v),
                            )
                        : null,
                  ),
                  if (el.type == CanvasElementType.table &&
                      el.tableColumns != null) ...[
                    const Divider(height: 14),
                    const Text(
                      'Table Columns',
                      style: TextStyle(fontSize: 12, fontWeight: FontWeight.w700),
                    ),
                    const SizedBox(height: 4),
                    for (var i = 0; i < el.tableColumns!.length; i++)
                      _tableColumnRow(el, i, enabled),
                  ],
                  const Divider(height: 16),
                  Wrap(
                    spacing: 6,
                    runSpacing: 6,
                    children: [
                      OutlinedButton.icon(
                        onPressed: enabled ? () => _ctrl.bringForward(el.id) : null,
                        icon: const Icon(Icons.flip_to_front, size: 14),
                        label: const Text('Front', style: TextStyle(fontSize: 11.5)),
                      ),
                      OutlinedButton.icon(
                        onPressed: enabled ? () => _ctrl.sendBackward(el.id) : null,
                        icon: const Icon(Icons.flip_to_back, size: 14),
                        label: const Text('Back', style: TextStyle(fontSize: 11.5)),
                      ),
                      OutlinedButton.icon(
                        onPressed:
                            enabled ? () => _ctrl.duplicateElement(el.id) : null,
                        icon: const Icon(Icons.copy, size: 14),
                        label: const Text('Copy', style: TextStyle(fontSize: 11.5)),
                      ),
                      OutlinedButton.icon(
                        style: OutlinedButton.styleFrom(
                          foregroundColor: AppTheme.statusError,
                        ),
                        onPressed: enabled && !el.lockedMandatoryGst
                            ? _tryDeleteSelected
                            : null,
                        icon: const Icon(Icons.delete_outline, size: 14),
                        label: Text(
                          el.lockedMandatoryGst ? 'Locked' : 'Delete',
                          style: const TextStyle(fontSize: 11.5),
                        ),
                      ),
                    ],
                  ),
                ],
              ),
            ),
    );
  }

  Widget _tableColumnRow(CanvasElement tableEl, int idx, bool enabled) {
    final col = tableEl.tableColumns![idx];
    final lockedHsn = tableEl.lockedMandatoryGst && col.key == 'hsn';
    return Row(
      children: [
        Checkbox(
          value: col.visible,
          visualDensity: VisualDensity.compact,
          onChanged: enabled && !lockedHsn
              ? (v) => _ctrl.toggleTableColumn(tableEl.id, idx, v ?? true)
              : null,
        ),
        Expanded(
          child: Text(
            col.label,
            style: const TextStyle(fontSize: 11.5),
            overflow: TextOverflow.ellipsis,
          ),
        ),
        IconButton(
          icon: const Icon(Icons.arrow_upward, size: 14),
          padding: EdgeInsets.zero,
          constraints: const BoxConstraints(minWidth: 24, minHeight: 24),
          onPressed: enabled && idx > 0
              ? () => _ctrl.reorderTableColumn(tableEl.id, idx, idx - 1)
              : null,
        ),
        IconButton(
          icon: const Icon(Icons.arrow_downward, size: 14),
          padding: EdgeInsets.zero,
          constraints: const BoxConstraints(minWidth: 24, minHeight: 24),
          onPressed: enabled && idx < tableEl.tableColumns!.length - 1
              ? () => _ctrl.reorderTableColumn(tableEl.id, idx, idx + 2)
              : null,
        ),
      ],
    );
  }

  Widget _numField(
    String label,
    TextEditingController ctrl,
    bool enabled,
    ValueChanged<double> onSubmitted,
  ) {
    return TextField(
      controller: ctrl,
      enabled: enabled,
      keyboardType: const TextInputType.numberWithOptions(decimal: true),
      style: const TextStyle(fontSize: 12),
      decoration: InputDecoration(
        labelText: label,
        isDense: true,
        border: const OutlineInputBorder(),
      ),
      onSubmitted: (raw) {
        final v = double.tryParse(raw.trim());
        if (v != null) onSubmitted(v);
      },
      onChanged: (raw) {
        final v = double.tryParse(raw.trim());
        if (v != null) onSubmitted(v);
      },
    );
  }

  Widget _swatchRow(
    String activeHex,
    bool enabled,
    ValueChanged<String> onPick,
  ) {
    return Wrap(
      spacing: 6,
      runSpacing: 6,
      children: _colorSwatches.map((hex) {
        final selected = hex.toUpperCase() == activeHex.toUpperCase();
        return InkWell(
          onTap: enabled ? () => onPick(hex) : null,
          child: Container(
            width: 22,
            height: 22,
            decoration: BoxDecoration(
              color: _hexColor(hex, Colors.black),
              borderRadius: BorderRadius.circular(4),
              border: Border.all(
                color: selected ? AppTheme.primaryBlue : AppTheme.borderColor,
                width: selected ? 2.2 : 1,
              ),
            ),
          ),
        );
      }).toList(),
    );
  }

  TextAlign _textAlign(String align) {
    switch (align.trim().toLowerCase()) {
      case 'center':
        return TextAlign.center;
      case 'right':
        return TextAlign.right;
      default:
        return TextAlign.left;
    }
  }

  Color _hexColor(String hex, Color fallback) {
    final clean = hex.trim().replaceFirst('#', '');
    if (RegExp(r'^[0-9A-Fa-f]{6}$').hasMatch(clean)) {
      return Color(0xFF000000 | int.parse(clean, radix: 16));
    }
    return fallback;
  }
}

class _MillimeterGridPainter extends CustomPainter {
  const _MillimeterGridPainter({
    required this.gridMm,
    required this.pxPerMm,
  });

  final double gridMm;
  final double pxPerMm;

  @override
  void paint(Canvas canvas, Size size) {
    final step = (gridMm < 2 ? 2.0 : gridMm) * pxPerMm;
    if (step <= 2) return;
    final paint = Paint()
      ..color = const Color(0xFFE2E8F0)
      ..strokeWidth = 0.6;
    for (double x = 0; x <= size.width; x += step) {
      canvas.drawLine(Offset(x, 0), Offset(x, size.height), paint);
    }
    for (double y = 0; y <= size.height; y += step) {
      canvas.drawLine(Offset(0, y), Offset(size.width, y), paint);
    }
  }

  @override
  bool shouldRepaint(covariant _MillimeterGridPainter oldDelegate) {
    return oldDelegate.gridMm != gridMm || oldDelegate.pxPerMm != pxPerMm;
  }
}
