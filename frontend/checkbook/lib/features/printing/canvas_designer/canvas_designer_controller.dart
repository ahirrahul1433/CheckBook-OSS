import 'dart:math' as math;
import 'package:flutter/foundation.dart';
import 'canvas_layout_models.dart';
import 'canvas_starter_templates.dart';

/// Immutable Undo/Redo controller for interactive Free-Canvas X/Y editing.
class CanvasDesignerController extends ChangeNotifier {
  CanvasDesignerController({
    required CanvasPrintLayout initialLayout,
    this.maxHistory = 30,
  }) : _layout = initialLayout;

  final int maxHistory;
  final List<CanvasPrintLayout> _undoStack = [];
  final List<CanvasPrintLayout> _redoStack = [];

  CanvasPrintLayout _layout;
  String? _selectedId;
  bool _showGrid = true;
  double _zoom = 1.0;
  double? _guideXMm;
  double? _guideYMm;
  bool _dragSnapshotTaken = false;
  int _nextIdCounter = 1;

  CanvasPrintLayout get layout => _layout;
  String? get selectedId => _selectedId;
  bool get showGrid => _showGrid;
  double get zoom => _zoom;
  double? get guideXMm => _guideXMm;
  double? get guideYMm => _guideYMm;
  bool get canUndo => _undoStack.isNotEmpty;
  bool get canRedo => _redoStack.isNotEmpty;

  CanvasElement? get selectedElement {
    if (_selectedId == null) return null;
    for (final el in _layout.elements) {
      if (el.id == _selectedId) return el;
    }
    return null;
  }

  void loadLayout(CanvasPrintLayout next, {bool clearHistory = true}) {
    _layout = next;
    _guideXMm = null;
    _guideYMm = null;
    _dragSnapshotTaken = false;
    if (clearHistory) {
      _undoStack.clear();
      _redoStack.clear();
    }
    if (_selectedId != null && !next.elements.any((e) => e.id == _selectedId)) {
      _selectedId = null;
    }
    notifyListeners();
  }

  void _pushUndo() {
    _undoStack.add(_layout);
    if (_undoStack.length > maxHistory) {
      _undoStack.removeAt(0);
    }
    _redoStack.clear();
  }

  void _commit(CanvasPrintLayout next, {bool recordUndo = true}) {
    if (recordUndo) {
      _pushUndo();
    }
    _layout = next;
    notifyListeners();
  }

  void selectElement(String? id) {
    if (_selectedId == id) return;
    _selectedId = id;
    notifyListeners();
  }

  void setUseCustomCanvas(bool enabled) {
    if (_layout.useCustomCanvas == enabled) return;
    _commit(_layout.copyWith(useCustomCanvas: enabled));
  }

  void setShowGrid(bool visible) {
    if (_showGrid == visible) return;
    _showGrid = visible;
    notifyListeners();
  }

  void setSnapToGrid(bool snap) {
    if (_layout.snapToGrid == snap) return;
    _commit(_layout.copyWith(snapToGrid: snap));
  }

  void setZoom(double nextZoom) {
    final clamped = nextZoom.clamp(0.6, 1.5);
    if ((_zoom - clamped).abs() < 0.001) return;
    _zoom = clamped;
    notifyListeners();
  }

  void beginDragSession() {
    _dragSnapshotTaken = false;
  }

  void endDragSession() {
    _dragSnapshotTaken = false;
    if (_guideXMm != null || _guideYMm != null) {
      _guideXMm = null;
      _guideYMm = null;
      notifyListeners();
    }
  }

  double _snapValue(double v) {
    if (!_layout.snapToGrid || _layout.gridSizeMm <= 0) {
      return _roundMm(v);
    }
    final step = _layout.gridSizeMm;
    return _roundMm((v / step).round() * step);
  }

  double _roundMm(double v) => (v * 100).round() / 100.0;

  void moveElement(
    String id,
    double dxMm,
    double dyMm, {
    bool recordUndo = true,
  }) {
    final idx = _layout.elements.indexWhere((e) => e.id == id);
    if (idx < 0) return;

    final el = _layout.elements[idx];
    final paper = _layout.paperSpec;
    final maxX = math.max(0.0, paper.widthMm - el.wMm);
    final maxY = math.max(0.0, paper.heightMm - el.hMm);

    var nextX = _snapValue(el.xMm + dxMm).clamp(0.0, maxX);
    var nextY = _snapValue(el.yMm + dyMm).clamp(0.0, maxY);

    double? guideX;
    double? guideY;

    // Smart center & sibling alignment guides within 0.8 mm tolerance
    final centerPaperX = paper.widthMm / 2;
    final elCenterX = nextX + el.wMm / 2;
    if ((elCenterX - centerPaperX).abs() <= 0.8) {
      guideX = centerPaperX;
      nextX = _roundMm((centerPaperX - el.wMm / 2).clamp(0.0, maxX));
    } else {
      for (final other in _layout.elements) {
        if (other.id == id) continue;
        if ((nextX - other.xMm).abs() <= 0.8) {
          guideX = other.xMm;
          nextX = other.xMm;
          break;
        }
        if (((nextX + el.wMm) - (other.xMm + other.wMm)).abs() <= 0.8) {
          guideX = other.xMm + other.wMm;
          nextX = _roundMm((guideX - el.wMm).clamp(0.0, maxX));
          break;
        }
      }
    }

    for (final other in _layout.elements) {
      if (other.id == id) continue;
      if ((nextY - other.yMm).abs() <= 0.8) {
        guideY = other.yMm;
        nextY = other.yMm;
        break;
      }
    }

    if (recordUndo) {
      _pushUndo();
    } else if (!_dragSnapshotTaken) {
      _pushUndo();
      _dragSnapshotTaken = true;
    }

    _guideXMm = guideX;
    _guideYMm = guideY;
    final updated = List<CanvasElement>.from(_layout.elements);
    updated[idx] = el.copyWith(xMm: nextX, yMm: nextY);
    _layout = _layout.copyWith(elements: updated);
    notifyListeners();
  }

  void resizeElement(
    String id,
    double dwMm,
    double dhMm, {
    bool recordUndo = true,
  }) {
    final idx = _layout.elements.indexWhere((e) => e.id == id);
    if (idx < 0) return;

    final el = _layout.elements[idx];
    final paper = _layout.paperSpec;
    final minW = el.type == CanvasElementType.line ? 2.0 : 4.0;
    final minH = el.type == CanvasElementType.line ? 0.5 : 3.0;
    final maxW = math.max(minW, paper.widthMm - el.xMm);
    final maxH = math.max(minH, paper.heightMm - el.yMm);

    final nextW = _roundMm(
      (_layout.snapToGrid ? _snapValue(el.wMm + dwMm) : el.wMm + dwMm)
          .clamp(minW, maxW),
    );
    final nextH = _roundMm(
      (el.type == CanvasElementType.line
              ? (el.hMm + dhMm)
              : (_layout.snapToGrid
                  ? _snapValue(el.hMm + dhMm)
                  : (el.hMm + dhMm)))
          .clamp(minH, maxH),
    );

    if (recordUndo) {
      _pushUndo();
    } else if (!_dragSnapshotTaken) {
      _pushUndo();
      _dragSnapshotTaken = true;
    }

    final updated = List<CanvasElement>.from(_layout.elements);
    updated[idx] = el.copyWith(wMm: nextW, hMm: nextH);
    _layout = _layout.copyWith(elements: updated);
    notifyListeners();
  }

  void nudgeSelected(double dxMm, double dyMm) {
    final id = _selectedId;
    if (id == null) return;
    final idx = _layout.elements.indexWhere((e) => e.id == id);
    if (idx < 0) return;
    final el = _layout.elements[idx];
    final paper = _layout.paperSpec;
    final maxX = math.max(0.0, paper.widthMm - el.wMm);
    final maxY = math.max(0.0, paper.heightMm - el.hMm);
    final nextX = _roundMm((el.xMm + dxMm).clamp(0.0, maxX));
    final nextY = _roundMm((el.yMm + dyMm).clamp(0.0, maxY));

    final updated = List<CanvasElement>.from(_layout.elements);
    updated[idx] = el.copyWith(xMm: nextX, yMm: nextY);
    _commit(_layout.copyWith(elements: updated));
  }

  void addElement(
    CanvasElementType type, {
    String? fieldKey,
    String? label,
  }) {
    if (_layout.elements.length >= 80) return;
    final docType = CanvasDocType.tryParse(_layout.docType) ??
        CanvasDocType.salesInvoice;
    final spec = _layout.paperSpec;
    final id = 'custom_${type.apiValue}_${_nextIdCounter++}_${DateTime.now().microsecondsSinceEpoch % 10000}';

    final defaultW = switch (type) {
      CanvasElementType.logo => 20.0,
      CanvasElementType.upiQr => 20.0,
      CanvasElementType.line => math.min(120.0, spec.widthMm - 16),
      CanvasElementType.table => math.min(180.0, spec.widthMm - 12),
      CanvasElementType.box => 60.0,
      _ => math.min(60.0, spec.widthMm - 12),
    };
    final defaultH = switch (type) {
      CanvasElementType.logo => 16.0,
      CanvasElementType.upiQr => 20.0,
      CanvasElementType.line => 0.6,
      CanvasElementType.table => 50.0,
      CanvasElementType.box => 22.0,
      _ => 6.0,
    };

    final x = ((spec.widthMm - defaultW) / 2).clamp(2.0, spec.widthMm - defaultW);
    final y = (spec.heightMm * 0.25).clamp(4.0, spec.heightMm - defaultH);

    final effectiveFieldKey =
        type == CanvasElementType.field ? (fieldKey ?? 'doc.title') : null;

    final el = CanvasElement(
      id: id,
      type: type,
      label: label ??
          (effectiveFieldKey ?? type.label),
      fieldKey: effectiveFieldKey,
      staticText: type == CanvasElementType.text ? 'Custom Label' : null,
      xMm: _roundMm(x),
      yMm: _roundMm(y),
      wMm: _roundMm(defaultW),
      hMm: _roundMm(defaultH),
      fontSizePt: spec.apiValue == 'Thermal80mm' ? 8.0 : 9.5,
      colorHex: type == CanvasElementType.line ? '#64748B' : '#111827',
      borderWidthPt: type == CanvasElementType.box ? 0.6 : 0.0,
      borderColorHex: type == CanvasElementType.box || type == CanvasElementType.table
          ? '#64748B'
          : null,
      tableColumns: type == CanvasElementType.table
          ? (docType.isVoucher
              ? CanvasStarterTemplates.defaultVoucherColumns()
              : CanvasStarterTemplates.defaultBillColumns(
                  compact: spec.apiValue == 'Thermal80mm',
                ))
          : null,
    );

    final updated = [..._layout.elements, el];
    _selectedId = el.id;
    _commit(_layout.copyWith(elements: updated));
  }

  void updateElement(
    String id,
    CanvasElement updatedEl, {
    bool recordUndo = true,
  }) {
    final idx = _layout.elements.indexWhere((e) => e.id == id);
    if (idx < 0) return;
    final paper = _layout.paperSpec;
    final safeW = updatedEl.wMm.clamp(
      updatedEl.type == CanvasElementType.line ? 2.0 : 4.0,
      paper.widthMm,
    );
    final safeH = updatedEl.hMm.clamp(0.5, paper.heightMm);
    final safeX = updatedEl.xMm
        .clamp(0.0, math.max(0.0, paper.widthMm - safeW))
        .toDouble();
    final safeY = updatedEl.yMm
        .clamp(0.0, math.max(0.0, paper.heightMm - safeH))
        .toDouble();

    final normalized = updatedEl.copyWith(
      xMm: _roundMm(safeX),
      yMm: _roundMm(safeY),
      wMm: _roundMm(safeW),
      hMm: _roundMm(safeH),
      fontSizePt: updatedEl.fontSizePt.clamp(5.0, 48.0),
      borderWidthPt: updatedEl.borderWidthPt.clamp(0.0, 12.0),
      visible: updatedEl.lockedMandatoryGst ? true : updatedEl.visible,
    );

    final list = List<CanvasElement>.from(_layout.elements);
    list[idx] = normalized;
    _commit(_layout.copyWith(elements: list), recordUndo: recordUndo);
  }

  String? duplicateElement(String id) {
    if (_layout.elements.length >= 80) return null;
    final src = _layout.elements.where((e) => e.id == id).firstOrNull;
    if (src == null) return null;
    final paper = _layout.paperSpec;
    final nextId =
        '${src.id}_copy_${_nextIdCounter++}_${DateTime.now().microsecondsSinceEpoch % 1000}';
    final copy = src.copyWith(
      id: nextId,
      label: '${src.label} Copy',
      lockedMandatoryGst: false,
      xMm: _roundMm(
        (src.xMm + 4).clamp(0.0, math.max(0.0, paper.widthMm - src.wMm)).toDouble(),
      ),
      yMm: _roundMm(
        (src.yMm + 4).clamp(0.0, math.max(0.0, paper.heightMm - src.hMm)).toDouble(),
      ),
    );
    _selectedId = copy.id;
    _commit(_layout.copyWith(elements: [..._layout.elements, copy]));
    return copy.id;
  }

  /// Deletes an element unless it is protected by [lockedMandatoryGst].
  bool deleteElement(String id) {
    final idx = _layout.elements.indexWhere((e) => e.id == id);
    if (idx < 0) return false;
    final el = _layout.elements[idx];
    if (el.lockedMandatoryGst) {
      return false;
    }
    final list = List<CanvasElement>.from(_layout.elements)..removeAt(idx);
    if (_selectedId == id) _selectedId = null;
    _commit(_layout.copyWith(elements: list));
    return true;
  }

  void bringForward(String id) {
    final idx = _layout.elements.indexWhere((e) => e.id == id);
    if (idx < 0 || idx >= _layout.elements.length - 1) return;
    final list = List<CanvasElement>.from(_layout.elements);
    final el = list.removeAt(idx);
    list.insert(idx + 1, el);
    _commit(_layout.copyWith(elements: list));
  }

  void sendBackward(String id) {
    final idx = _layout.elements.indexWhere((e) => e.id == id);
    if (idx <= 0) return;
    final list = List<CanvasElement>.from(_layout.elements);
    final el = list.removeAt(idx);
    list.insert(idx - 1, el);
    _commit(_layout.copyWith(elements: list));
  }

  void reorderTableColumn(String tableId, int oldIndex, int newIndex) {
    final el = _layout.elements.where((e) => e.id == tableId).firstOrNull;
    if (el == null || el.tableColumns == null) return;
    final cols = List<CanvasTableColumn>.from(el.tableColumns!);
    if (oldIndex < 0 || oldIndex >= cols.length) return;
    var target = newIndex;
    if (target > oldIndex) target -= 1;
    target = target.clamp(0, cols.length - 1);
    final moved = cols.removeAt(oldIndex);
    cols.insert(target, moved);
    updateElement(tableId, el.copyWith(tableColumns: cols));
  }

  void toggleTableColumn(String tableId, int colIndex, bool visible) {
    final el = _layout.elements.where((e) => e.id == tableId).firstOrNull;
    if (el == null || el.tableColumns == null) return;
    final cols = List<CanvasTableColumn>.from(el.tableColumns!);
    if (colIndex < 0 || colIndex >= cols.length) return;
    // Do not allow hiding HSN on GST mandatory tables
    if (el.lockedMandatoryGst && cols[colIndex].key == 'hsn' && !visible) {
      return;
    }
    cols[colIndex] = cols[colIndex].copyWith(visible: visible);
    updateElement(tableId, el.copyWith(tableColumns: cols));
  }

  void updateTableColumn(
    String tableId,
    int colIndex,
    CanvasTableColumn updatedCol,
  ) {
    final el = _layout.elements.where((e) => e.id == tableId).firstOrNull;
    if (el == null || el.tableColumns == null) return;
    final cols = List<CanvasTableColumn>.from(el.tableColumns!);
    if (colIndex < 0 || colIndex >= cols.length) return;
    cols[colIndex] = updatedCol;
    updateElement(tableId, el.copyWith(tableColumns: cols));
  }

  void applyPreset(
    CanvasDocType docType,
    CanvasStarterPreset preset, {
    String accentColorHex = '#1E3A8A',
  }) {
    final starter = CanvasStarterTemplates.buildStarter(
      docType,
      paperSize: _layout.paperSize,
      preset: preset,
      useCustomCanvas: _layout.useCustomCanvas,
      accentColorHex: accentColorHex,
    );
    _selectedId = null;
    _commit(starter);
  }

  void resetToStarter(
    CanvasDocType docType, {
    String accentColorHex = '#1E3A8A',
  }) {
    final starter = CanvasStarterTemplates.buildStarter(
      docType,
      paperSize: _layout.paperSize,
      useCustomCanvas: _layout.useCustomCanvas,
      accentColorHex: accentColorHex,
    );
    _selectedId = null;
    _commit(starter);
  }

  void switchPaperSize(
    CanvasDocType docType,
    String nextPaperSize, {
    String accentColorHex = '#1E3A8A',
  }) {
    if (_layout.paperSize == nextPaperSize) return;
    final nextStarter = CanvasStarterTemplates.buildStarter(
      docType,
      paperSize: nextPaperSize,
      useCustomCanvas: _layout.useCustomCanvas,
      accentColorHex: accentColorHex,
    );
    _selectedId = null;
    _commit(nextStarter);
  }

  bool undo() {
    if (_undoStack.isEmpty) return false;
    _redoStack.add(_layout);
    _layout = _undoStack.removeLast();
    if (_selectedId != null && !_layout.elements.any((e) => e.id == _selectedId)) {
      _selectedId = null;
    }
    notifyListeners();
    return true;
  }

  bool redo() {
    if (_redoStack.isEmpty) return false;
    _undoStack.add(_layout);
    _layout = _redoStack.removeLast();
    if (_selectedId != null && !_layout.elements.any((e) => e.id == _selectedId)) {
      _selectedId = null;
    }
    notifyListeners();
    return true;
  }
}
