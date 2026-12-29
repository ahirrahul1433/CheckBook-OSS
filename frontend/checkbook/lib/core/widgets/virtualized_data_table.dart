import 'dart:math' as math;

import 'package:material_ui/material_ui.dart';

import '../../app/theme/theme.dart';

/// Column definition for [VirtualizedDataTable].
class VirtualizedColumn {
  const VirtualizedColumn({
    required this.label,
    this.width,
    this.flex = 1,
    this.minWidth = 90,
    this.numeric = false,
    this.sortable = false,
    this.alignment,
  });

  final Widget label;
  final double? width;
  final int flex;
  final double minWidth;
  final bool numeric;
  final bool sortable;
  final AlignmentGeometry? alignment;
}

/// High-performance 60 FPS virtualized table with a pinned sortable header row,
/// synchronized horizontal scrolling, vertical [Scrollbar], optional checkbox
/// column, cursor/selection highlight, and [RepaintBoundary] per row.
class VirtualizedDataTable extends StatefulWidget {
  const VirtualizedDataTable({
    super.key,
    required this.columns,
    required this.itemCount,
    required this.rowBuilder,
    this.rowHeight = 44.0,
    this.headerHeight = 40.0,
    this.maxHeight,
    this.sortColumnIndex,
    this.sortAscending = true,
    this.onSort,
    this.showCheckboxColumn = false,
    this.onSelectAll,
    this.isRowChecked,
    this.onRowCheckChanged,
    this.isRowSelected,
    this.onRowTap,
    this.onRowDoubleTap,
    this.activeIndex,
    this.verticalController,
    this.horizontalMargin = 12.0,
    this.columnSpacing = 12.0,
  });

  final List<VirtualizedColumn> columns;
  final int itemCount;
  final List<Widget> Function(BuildContext context, int index) rowBuilder;
  final double rowHeight;
  final double headerHeight;
  final double? maxHeight;
  final int? sortColumnIndex;
  final bool sortAscending;
  final void Function(int columnIndex, bool ascending)? onSort;
  final bool showCheckboxColumn;
  final ValueChanged<bool?>? onSelectAll;
  final bool Function(int index)? isRowChecked;
  final void Function(int index, bool? checked)? onRowCheckChanged;
  final bool Function(int index)? isRowSelected;
  final void Function(int index)? onRowTap;
  final void Function(int index)? onRowDoubleTap;
  final int? activeIndex;
  final ScrollController? verticalController;
  final double horizontalMargin;
  final double columnSpacing;

  @override
  State<VirtualizedDataTable> createState() => _VirtualizedDataTableState();
}

class _VirtualizedDataTableState extends State<VirtualizedDataTable> {
  static const double _checkboxColWidth = 44.0;

  ScrollController? _ownedVerticalCtrl;
  final ScrollController _horizontalCtrl = ScrollController();
  int? _lastTapIndex;
  DateTime? _lastTapTime;

  ScrollController get _verticalCtrl =>
      widget.verticalController ?? (_ownedVerticalCtrl ??= ScrollController());

  @override
  void didUpdateWidget(covariant VirtualizedDataTable oldWidget) {
    super.didUpdateWidget(oldWidget);
    if (widget.itemCount != oldWidget.itemCount) {
      _lastTapIndex = null;
      _lastTapTime = null;
    }
    if (widget.activeIndex != null &&
        widget.activeIndex != oldWidget.activeIndex &&
        widget.itemCount > 0) {
      _scrollIndexIntoView(widget.activeIndex!);
    }
  }

  void _handleRowTap(int index) {
    widget.onRowTap?.call(index);
    if (widget.onRowDoubleTap == null) return;
    final now = DateTime.now();
    final isDouble = _lastTapIndex == index &&
        _lastTapTime != null &&
        now.difference(_lastTapTime!) <= const Duration(milliseconds: 350);
    if (isDouble) {
      _lastTapIndex = null;
      _lastTapTime = null;
      widget.onRowDoubleTap!(index);
    } else {
      _lastTapIndex = index;
      _lastTapTime = now;
    }
  }

  @override
  void dispose() {
    _ownedVerticalCtrl?.dispose();
    _horizontalCtrl.dispose();
    super.dispose();
  }

  void _scrollIndexIntoView(int index) {
    WidgetsBinding.instance.addPostFrameCallback((_) {
      if (!mounted || !_verticalCtrl.hasClients) return;
      final pos = _verticalCtrl.position;
      final clamped = index.clamp(0, widget.itemCount - 1);
      final rowTop = clamped * widget.rowHeight;
      final rowBottom = rowTop + widget.rowHeight;
      if (rowTop < pos.pixels) {
        _verticalCtrl.jumpTo(rowTop.clamp(0.0, pos.maxScrollExtent));
      } else if (rowBottom > pos.pixels + pos.viewportDimension) {
        final target = rowBottom - pos.viewportDimension;
        _verticalCtrl.jumpTo(target.clamp(0.0, pos.maxScrollExtent));
      }
    });
  }

  List<double> _resolveColumnWidths(double availableWidth) {
    final cols = widget.columns;
    final count = cols.length;
    if (count == 0) return const [];

    final checkboxW = widget.showCheckboxColumn ? _checkboxColWidth : 0.0;
    final overhead =
        (widget.horizontalMargin * 2) +
        checkboxW +
        (math.max(0, count - 1) * widget.columnSpacing);

    final baseWidths = <double>[
      for (final c in cols) c.width ?? c.minWidth,
    ];
    final minTotal =
        overhead + baseWidths.fold<double>(0.0, (sum, w) => sum + w);

    if (availableWidth <= minTotal) {
      return baseWidths;
    }

    final extra = availableWidth - minTotal;
    final totalFlex = cols.fold<int>(
      0,
      (sum, c) => sum + (c.width == null ? math.max(1, c.flex) : 0),
    );
    if (totalFlex <= 0) {
      return baseWidths;
    }

    return <double>[
      for (int i = 0; i < count; i++)
        cols[i].width != null
            ? baseWidths[i]
            : baseWidths[i] + (extra * math.max(1, cols[i].flex) / totalFlex),
    ];
  }

  @override
  Widget build(BuildContext context) {
    final theme = Theme.of(context);
    final isDark = theme.brightness == Brightness.dark;
    final headerBg = isDark ? const Color(0xFF1E293B) : AppTheme.bgPage;
    final dividerColor = isDark
        ? AppTheme.darkBorder
        : AppTheme.borderColor.withValues(alpha: 0.7);

    int checkedCount = 0;
    if (widget.showCheckboxColumn && widget.isRowChecked != null) {
      for (int i = 0; i < widget.itemCount; i++) {
        if (widget.isRowChecked!(i)) checkedCount++;
      }
    }
    final bool allChecked =
        widget.itemCount > 0 && checkedCount == widget.itemCount;
    final bool? headerCheckboxValue = allChecked
        ? true
        : (checkedCount > 0 ? null : false);

    return LayoutBuilder(
      builder: (context, constraints) {
        final availWidth = constraints.maxWidth.isFinite
            ? constraints.maxWidth
            : 960.0;
        final colWidths = _resolveColumnWidths(availWidth);
        final checkboxW = widget.showCheckboxColumn ? _checkboxColWidth : 0.0;
        final overhead =
            (widget.horizontalMargin * 2) +
            checkboxW +
            (math.max(0, widget.columns.length - 1) * widget.columnSpacing);
        final totalColsWidth = colWidths.fold<double>(0.0, (s, w) => s + w);
        final contentWidth = math.max(availWidth, overhead + totalColsWidth);

        final double tableHeight;
        if (constraints.maxHeight.isFinite) {
          tableHeight = widget.maxHeight != null
              ? math.min(constraints.maxHeight, widget.maxHeight!)
              : constraints.maxHeight;
        } else {
          final fallbackMax = widget.maxHeight ?? 520.0;
          final natural =
              widget.headerHeight + (widget.itemCount * widget.rowHeight) + 2.0;
          tableHeight = math.min(
            fallbackMax,
            math.max(widget.headerHeight + widget.rowHeight, natural),
          );
        }

        final header = Container(
          height: widget.headerHeight,
          padding: EdgeInsets.symmetric(horizontal: widget.horizontalMargin),
          decoration: BoxDecoration(
            color: headerBg,
            border: Border(bottom: BorderSide(color: dividerColor)),
          ),
          child: Row(
            children: [
              if (widget.showCheckboxColumn)
                SizedBox(
                  width: _checkboxColWidth,
                  child: Center(
                    child: Checkbox(
                      tristate: true,
                      value: headerCheckboxValue,
                      onChanged: widget.onSelectAll == null
                          ? null
                          : (_) => widget.onSelectAll!(!allChecked),
                    ),
                  ),
                ),
              for (int i = 0; i < widget.columns.length; i++) ...[
                if (i > 0) SizedBox(width: widget.columnSpacing),
                _HeaderCell(
                  column: widget.columns[i],
                  width: colWidths[i],
                  isSorted: widget.sortColumnIndex == i,
                  sortAscending: widget.sortAscending,
                  onTap: widget.columns[i].sortable && widget.onSort != null
                      ? () {
                          final nextAsc = widget.sortColumnIndex == i
                              ? !widget.sortAscending
                              : true;
                          widget.onSort!(i, nextAsc);
                        }
                      : null,
                ),
              ],
            ],
          ),
        );

        final body = Expanded(
          child: Scrollbar(
            controller: _verticalCtrl,
            thumbVisibility: true,
            child: ListView.builder(
              controller: _verticalCtrl,
              itemExtent: widget.rowHeight,
              itemCount: widget.itemCount,
              itemBuilder: (context, index) {
                final isChecked = widget.isRowChecked?.call(index) ?? false;
                final isSelected =
                    widget.isRowSelected?.call(index) ?? isChecked;
                final cells = widget.rowBuilder(context, index);
                final rowColor = isSelected
                    ? AppTheme.primaryBlue.withValues(alpha: 0.10)
                    : (index.isOdd
                          ? (isDark
                                ? Colors.white.withValues(alpha: 0.02)
                                : AppTheme.bgPage.withValues(alpha: 0.45))
                          : Colors.transparent);

                return RepaintBoundary(
                  child: Material(
                    color: rowColor,
                    child: InkWell(
                      // Avoid GestureDetector/InkWell onDoubleTap here: an outer
                      // DoubleTapGestureRecognizer holds the gesture arena for 300ms
                      // and blocks/delays single-tap InkWell links inside cells.
                      onTap: (widget.onRowTap == null &&
                              widget.onRowDoubleTap == null)
                          ? null
                          : () => _handleRowTap(index),
                      child: Container(
                        height: widget.rowHeight,
                        padding: EdgeInsets.symmetric(
                          horizontal: widget.horizontalMargin,
                        ),
                        decoration: BoxDecoration(
                          border: Border(
                            bottom: BorderSide(
                              color: dividerColor.withValues(alpha: 0.55),
                            ),
                          ),
                        ),
                        child: Row(
                          children: [
                            if (widget.showCheckboxColumn)
                              SizedBox(
                                width: _checkboxColWidth,
                                child: Center(
                                  child: Checkbox(
                                    value: isChecked,
                                    onChanged: widget.onRowCheckChanged == null
                                        ? null
                                        : (v) => widget.onRowCheckChanged!(
                                            index,
                                            v,
                                          ),
                                  ),
                                ),
                              ),
                            for (
                              int col = 0;
                              col < widget.columns.length;
                              col++
                            ) ...[
                              if (col > 0) SizedBox(width: widget.columnSpacing),
                              SizedBox(
                                width: colWidths[col],
                                child: Align(
                                  alignment:
                                      widget.columns[col].alignment ??
                                      (widget.columns[col].numeric
                                          ? Alignment.centerRight
                                          : Alignment.centerLeft),
                                  child: DefaultTextStyle.merge(
                                    style: theme.textTheme.bodyMedium?.copyWith(
                                      fontSize: 13,
                                    ),
                                    maxLines: 1,
                                    overflow: TextOverflow.ellipsis,
                                    child: col < cells.length
                                        ? cells[col]
                                        : const SizedBox.shrink(),
                                  ),
                                ),
                              ),
                            ],
                          ],
                        ),
                      ),
                    ),
                  ),
                );
              },
            ),
          ),
        );

        final tableContent = SizedBox(
          width: contentWidth,
          height: tableHeight,
          child: Column(
            crossAxisAlignment: CrossAxisAlignment.stretch,
            children: [header, body],
          ),
        );

        if (contentWidth <= availWidth + 0.5) {
          return tableContent;
        }

        return Scrollbar(
          controller: _horizontalCtrl,
          thumbVisibility: true,
          notificationPredicate: (n) => n.depth == 0,
          child: SingleChildScrollView(
            controller: _horizontalCtrl,
            scrollDirection: Axis.horizontal,
            child: tableContent,
          ),
        );
      },
    );
  }
}

class _HeaderCell extends StatelessWidget {
  const _HeaderCell({
    required this.column,
    required this.width,
    required this.isSorted,
    required this.sortAscending,
    this.onTap,
  });

  final VirtualizedColumn column;
  final double width;
  final bool isSorted;
  final bool sortAscending;
  final VoidCallback? onTap;

  @override
  Widget build(BuildContext context) {
    final theme = Theme.of(context);
    final alignment =
        column.alignment ??
        (column.numeric ? Alignment.centerRight : Alignment.centerLeft);
    final labelStyle = theme.textTheme.labelLarge?.copyWith(
      fontWeight: FontWeight.w700,
      fontSize: 12.5,
      color: isSorted ? AppTheme.primaryBlue : null,
    );

    final content = Row(
      mainAxisSize: MainAxisSize.min,
      mainAxisAlignment: column.numeric
          ? MainAxisAlignment.end
          : MainAxisAlignment.start,
      children: [
        if (column.numeric && isSorted) ...[
          Icon(
            sortAscending ? Icons.arrow_upward : Icons.arrow_downward,
            size: 14,
            color: AppTheme.primaryBlue,
          ),
          const SizedBox(width: 4),
        ],
        Flexible(
          child: DefaultTextStyle.merge(
            style: labelStyle,
            maxLines: 1,
            overflow: TextOverflow.ellipsis,
            child: column.label,
          ),
        ),
        if (!column.numeric && isSorted) ...[
          const SizedBox(width: 4),
          Icon(
            sortAscending ? Icons.arrow_upward : Icons.arrow_downward,
            size: 14,
            color: AppTheme.primaryBlue,
          ),
        ],
      ],
    );

    final cell = SizedBox(
      width: width,
      height: double.infinity,
      child: Align(alignment: alignment, child: content),
    );

    if (onTap == null) return cell;
    return InkWell(
      onTap: onTap,
      borderRadius: BorderRadius.circular(4),
      child: cell,
    );
  }
}
