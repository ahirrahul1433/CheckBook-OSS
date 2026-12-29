import 'package:flutter/services.dart';
import 'package:flutter_riverpod/flutter_riverpod.dart';
import 'package:material_ui/material_ui.dart';
import 'package:phosphoricons_flutter/phosphoricons_flutter.dart';
import 'package:printing/printing.dart';

import '../../../app/theme/theme.dart';
import '../../../core/network/api_error.dart';
import '../../../core/shortcuts/app_shortcuts.dart';
import '../../../core/shortcuts/keyboard_list_navigator.dart';
import '../../../core/shortcuts/type_to_find_controller.dart';
import '../../../core/storage/ui_preferences_storage.dart';
import '../../../core/utils/inr_format.dart';
import '../../../core/utils/list_pdf_helper.dart';
import '../../../core/utils/table_sort_helper.dart';
import '../../../core/utils/tabular_export_helper.dart';
import '../../../core/widgets/checkbook_loading.dart';
import '../../../core/widgets/compact_screen_header.dart';
import '../../../core/widgets/confirm_discard_dialog.dart';
import '../../../core/widgets/list_action_toolbar.dart';
import '../../../core/widgets/smart_date_field.dart';
import '../../../core/widgets/virtualized_data_table.dart';
import '../../auth/presentation/auth_notifier.dart';
import '../../company/presentation/company_master_controller.dart';
import '../../import/presentation/bulk_import_dialog.dart';
import '../../printing/services/barcode_label_pdf_service.dart';
import '../../reports/presentation/report_providers.dart';
import '../data/inventory_repository.dart';
import '../domain/inventory_models.dart';
import 'inventory_providers.dart';

part 'parts/product_form_dialog.dart';
part 'parts/inventory_dialogs.dart';

class InventoryScreen extends ConsumerStatefulWidget {
  const InventoryScreen({super.key, this.initialTab = 0});

  final int initialTab;

  @override
  ConsumerState<InventoryScreen> createState() => _InventoryScreenState();
}

class _InventoryScreenState extends ConsumerState<InventoryScreen> {
  late int _selectedTab;
  final _productsNav = KeyboardListNavigationController();
  final _categoriesNav = KeyboardListNavigationController();
  final _groupsNav = KeyboardListNavigationController();
  final _warehousesNav = KeyboardListNavigationController();
  final _typeToFind = TypeToFindController();

  int _productsSortCol = 1;
  bool _productsSortAsc = true;
  int _catsSortCol = 0;
  bool _catsSortAsc = true;
  int _groupsSortCol = 0;
  bool _groupsSortAsc = true;
  int _whSortCol = 1;
  bool _whSortAsc = true;

  List<ProductDto> _lastFilteredProducts = const [];
  List<ProductCategoryDto> _lastCategories = const [];
  List<ProductGroupDto> _lastGroups = const [];
  List<WarehouseDto> _lastWarehouses = const [];
  final Set<int> _selectedIds = {};
  int? _activeId;

  KeyboardListNavigationController get _activeNav {
    if (_selectedTab == 0) return _productsNav;
    if (_selectedTab == 1) return _categoriesNav;
    if (_selectedTab == 2) return _groupsNav;
    return _warehousesNav;
  }

  @override
  void initState() {
    super.initState();
    _selectedTab = widget.initialTab.clamp(0, 3);
    HardwareKeyboard.instance.addHandler(_onHardwareKeyEvent);
  }

  @override
  void didUpdateWidget(covariant InventoryScreen oldWidget) {
    super.didUpdateWidget(oldWidget);
    if (oldWidget.initialTab != widget.initialTab) {
      _selectedTab = widget.initialTab.clamp(0, 3);
    }
  }

  @override
  void dispose() {
    HardwareKeyboard.instance.removeHandler(_onHardwareKeyEvent);
    _typeToFind.dispose();
    _productsNav.dispose();
    _categoriesNav.dispose();
    _groupsNav.dispose();
    _warehousesNav.dispose();
    super.dispose();
  }

  void _openSelectedForCurrentTab(int idx) {
    if (_selectedTab == 0) {
      _openProductDialog(existing: _lastFilteredProducts[idx]);
    } else if (_selectedTab == 1) {
      _openMasterNameDialog(
        isCategory: true,
        existingId: _lastCategories[idx].id,
        existingName: _lastCategories[idx].name,
        existingDesc: _lastCategories[idx].description,
      );
    } else if (_selectedTab == 2) {
      _openMasterNameDialog(
        isCategory: false,
        existingId: _lastGroups[idx].id,
        existingName: _lastGroups[idx].name,
        existingDesc: _lastGroups[idx].description,
      );
    } else if (_selectedTab == 3) {
      _openWarehouseDialog(existing: _lastWarehouses[idx]);
    }
  }

  bool _onHardwareKeyEvent(KeyEvent event) {
    if (!mounted || event is! KeyDownEvent) return false;
    final route = ModalRoute.of(context);
    if (route != null && !route.isCurrent) return false;

    final key = event.logicalKey;
    final ctrl = isPrimaryModifierPressed();
    final alt = isAltPressed();
    final shift = isShiftPressed();
    final typing = isTextInputFocused();

    if (key == LogicalKeyboardKey.insert && !ctrl && !alt) {
      if (_selectedTab == 0) {
        _openProductDialog();
        return true;
      } else if (_selectedTab == 1) {
        _openMasterNameDialog(isCategory: true);
        return true;
      } else if (_selectedTab == 2) {
        _openMasterNameDialog(isCategory: false);
        return true;
      } else if (_selectedTab == 3) {
        _openWarehouseDialog();
        return true;
      }
    }
    if (alt &&
        shift &&
        !ctrl &&
        key == LogicalKeyboardKey.keyI &&
        _selectedTab == 0) {
      _openBulkImport();
      return true;
    }
    if (alt && !shift && !ctrl && key == LogicalKeyboardKey.keyU) {
      _refreshCurrentTab();
      return true;
    }
    if (!typing && !ctrl && !alt) {
      if (key == LogicalKeyboardKey.digit1 ||
          key == LogicalKeyboardKey.numpad1) {
        setState(() {
          _selectedTab = 0;
          _productsNav.reset();
          _typeToFind.clear();
        });
        return true;
      }
      if (key == LogicalKeyboardKey.digit2 ||
          key == LogicalKeyboardKey.numpad2) {
        setState(() {
          _selectedTab = 1;
          _categoriesNav.reset();
          _typeToFind.clear();
        });
        return true;
      }
      if (key == LogicalKeyboardKey.digit3 ||
          key == LogicalKeyboardKey.numpad3) {
        setState(() {
          _selectedTab = 2;
          _groupsNav.reset();
          _typeToFind.clear();
        });
        return true;
      }
      if (key == LogicalKeyboardKey.digit4 ||
          key == LogicalKeyboardKey.numpad4) {
        setState(() {
          _selectedTab = 3;
          _warehousesNav.reset();
          _typeToFind.clear();
        });
        return true;
      }
    }

    if (_selectedTab == 0) {
      if (_typeToFind.handleKeyEvent<ProductDto>(
        event,
        items: _lastFilteredProducts,
        candidates: (p) => [p.productName, p.productCode, p.hsnCode],
        nav: _productsNav,
        onStateChanged: () {
          if (mounted) setState(() {});
        },
      )) {
        return true;
      }
    } else if (_selectedTab == 1) {
      if (_typeToFind.handleKeyEvent<ProductCategoryDto>(
        event,
        items: _lastCategories,
        candidates: (c) => [c.name, c.description],
        nav: _categoriesNav,
        onStateChanged: () {
          if (mounted) setState(() {});
        },
      )) {
        return true;
      }
    } else if (_selectedTab == 2) {
      if (_typeToFind.handleKeyEvent<ProductGroupDto>(
        event,
        items: _lastGroups,
        candidates: (g) => [g.name, g.description],
        nav: _groupsNav,
        onStateChanged: () {
          if (mounted) setState(() {});
        },
      )) {
        return true;
      }
    } else if (_selectedTab == 3) {
      if (_typeToFind.handleKeyEvent<WarehouseDto>(
        event,
        items: _lastWarehouses,
        candidates: (w) => [w.warehouseName, w.warehouseCode],
        nav: _warehousesNav,
        onStateChanged: () {
          if (mounted) setState(() {});
        },
      )) {
        return true;
      }
    }

    final maxLen = _selectedTab == 0
        ? _lastFilteredProducts.length
        : (_selectedTab == 1
              ? _lastCategories.length
              : (_selectedTab == 2
                    ? _lastGroups.length
                    : _lastWarehouses.length));

    if (_activeNav.handleKeyEvent(
      event,
      itemCount: maxLen,
      onStateChanged: () {
        if (mounted) setState(() {});
      },
      onOpenOrSelect: isActionButtonFocused()
          ? null
          : _openSelectedForCurrentTab,
      onEdit: _openSelectedForCurrentTab,
    )) {
      return true;
    }

    if (!typing && !ctrl && !alt && maxLen > 0) {
      final idx = _activeNav.clampedIndex(maxLen);
      if (key == LogicalKeyboardKey.delete && !shift) {
        if (_selectedTab == 0) _deleteProduct(_lastFilteredProducts[idx]);
        if (_selectedTab == 1) {
          _deleteMasterName(
            isCategory: true,
            id: _lastCategories[idx].id,
            name: _lastCategories[idx].name,
          );
        }
        if (_selectedTab == 2) {
          _deleteMasterName(
            isCategory: false,
            id: _lastGroups[idx].id,
            name: _lastGroups[idx].name,
          );
        }
        if (_selectedTab == 3) _deleteWarehouse(_lastWarehouses[idx]);
        return true;
      }
    }
    return false;
  }

  void _refreshCurrentTab() {
    switch (_selectedTab) {
      case 0:
        ref.invalidate(productsListProvider);
        break;
      case 1:
        ref.invalidate(productCategoriesProvider);
        break;
      case 2:
        ref.invalidate(productGroupsProvider);
        break;
      case 3:
        ref.invalidate(warehousesListProvider);
        break;
    }
  }

  Future<void> _openProductDialog({ProductDto? existing}) async {
    final saved = await showDialog<bool>(
      context: context,
      builder: (ctx) => _ProductFormDialog(existing: existing),
    );
    if (!mounted) return;
    if (saved == true) {
      ref.invalidate(productsListProvider);
      invalidateAllReportProviders(ref);
    }
  }

  Future<void> _openBarcodePrintDialog(ProductDto product) async {
    final chosenCount = await showDialog<int>(
      context: context,
      builder: (_) => _BarcodePrintDialog(product: product),
    );

    if (chosenCount == null || !mounted) return;
    final companyName = ref
        .read(authNotifierProvider)
        .activeContext
        ?.company
        .companyName;
    await Printing.layoutPdf(
      name: 'BarcodeLabels_${product.productCode}.pdf',
      onLayout: (_) => buildBarcodeLabelsPdf(
        product: product,
        labelCount: chosenCount,
        companyName: companyName,
      ),
    );
  }

  Future<void> _deleteProduct(ProductDto product) async {
    final confirmed = await showDialog<bool>(
      context: context,
      builder: (ctx) => AlertDialog(
        title: const Text('Delete Product'),
        content: Text('Delete "${product.productName}"?'),
        actions: [
          TextButton(
            onPressed: () => Navigator.of(ctx).pop(false),
            child: const Text('Cancel'),
          ),
          ElevatedButton(
            style: ElevatedButton.styleFrom(
              backgroundColor: AppTheme.statusError,
              minimumSize: const Size(90, 40),
            ),
            onPressed: () => Navigator.of(ctx).pop(true),
            child: const Text('Delete'),
          ),
        ],
      ),
    );
    if (confirmed != true) return;

    try {
      await ref.read(inventoryRepositoryProvider).deleteProduct(product.id);
      if (!mounted) return;
      ScaffoldMessenger.of(context).showSnackBar(
        SnackBar(content: Text('${product.productName} deleted.')),
      );
      ref.invalidate(productsListProvider);
      invalidateAllReportProviders(ref);
    } catch (e) {
      if (!mounted) return;
      ScaffoldMessenger.of(context).showSnackBar(
        SnackBar(
          backgroundColor: AppTheme.statusError,
          content: Text(toApiException(e, fallback: 'Delete failed.').message),
        ),
      );
    }
  }

  Future<void> _deleteSelectedProducts(List<ProductDto> items) async {
    if (items.isEmpty) return;
    if (items.length == 1) {
      await _deleteProduct(items.first);
      return;
    }
    final confirmed = await showDialog<bool>(
      context: context,
      builder: (ctx) => AlertDialog(
        title: const Text('Delete Products'),
        content: Text('Delete ${items.length} selected items?'),
        actions: [
          TextButton(
            onPressed: () => Navigator.of(ctx).pop(false),
            child: const Text('Cancel'),
          ),
          ElevatedButton(
            style: ElevatedButton.styleFrom(
              backgroundColor: AppTheme.statusError,
              minimumSize: const Size(90, 40),
            ),
            onPressed: () => Navigator.of(ctx).pop(true),
            child: const Text('Delete'),
          ),
        ],
      ),
    );
    if (confirmed != true || !mounted) return;

    BuildContext? progressCtx;
    bool progressDone = false;
    showDialog<void>(
      context: context,
      barrierDismissible: false,
      builder: (ctx) {
        progressCtx = ctx;
        if (progressDone) {
          WidgetsBinding.instance.addPostFrameCallback((_) {
            if (ctx.mounted) Navigator.of(ctx).pop();
          });
        }
        return PopScope(
          canPop: false,
          child: CheckBookProgressDialog(
            title: 'Bulk Delete',
            message: 'Deleting ${items.length} selected items...',
          ),
        );
      },
    );

    int deleted = 0;
    int failed = items.length;
    String? errorMsg;
    try {
      final result = await ref
          .read(inventoryRepositoryProvider)
          .bulkDeleteProducts(items.map((p) => p.id).toList());
      deleted = result.deletedCount;
      failed = result.failedCount;
      for (final p in items) {
        _selectedIds.remove(p.id);
        if (_activeId == p.id) _activeId = null;
      }
    } catch (e) {
      errorMsg = toApiException(e, fallback: 'Bulk delete failed.').message;
    } finally {
      progressDone = true;
      if (progressCtx != null && progressCtx!.mounted) {
        Navigator.of(progressCtx!).pop();
      }
    }

    ref.invalidate(productsListProvider);
    invalidateAllReportProviders(ref);
    if (!mounted) return;
    setState(() {});
    final msg =
        errorMsg ??
        (failed == 0
            ? 'Deleted $deleted selected items.'
            : 'Deleted $deleted items; $failed could not be deleted (in use).');
    ScaffoldMessenger.of(context).showSnackBar(
      SnackBar(
        content: Text(msg),
        backgroundColor: errorMsg != null
            ? AppTheme.statusError
            : (failed == 0 ? AppTheme.statusSuccess : AppTheme.statusWarning),
      ),
    );
  }

  List<List<String>> _productPdfRows(
    List<ProductDto> items, {
    required bool isGstCompany,
  }) => [
    for (final p in items)
      [
        p.productCode,
        p.productName,
        if (isGstCompany) p.hsnCode.isEmpty ? '-' : p.hsnCode,
        if (isGstCompany) '${p.gstPercent.toStringAsFixed(0)}%',
        'Rs. ${p.purchasePrice.toStringAsFixed(2)}',
        'Rs. ${p.salePrice.toStringAsFixed(2)}',
      ],
  ];

  List<String> _productFooterRow(
    List<ProductDto> items, {
    required bool isGstCompany,
  }) => [
    'Total (${items.length} Products)',
    '',
    if (isGstCompany) '',
    if (isGstCompany) '',
    '',
    '',
  ];

  Future<void> _printSelectedProducts(List<ProductDto> items) async {
    final isGstCompany = ref.read(isGstCompanyProvider);
    final companyName = ref
        .read(authNotifierProvider)
        .activeContext
        ?.company
        .companyName;
    await printSummaryTablePdf(
      fileName: 'Products_Summary.pdf',
      title: 'Inventory Products Summary',
      companyName: companyName,
      headers: [
        'Code',
        'Product Name',
        if (isGstCompany) 'HSN',
        if (isGstCompany) 'GST %',
        'Purchase',
        'Sale',
      ],
      numericColumns: [
        false,
        false,
        if (isGstCompany) false,
        if (isGstCompany) true,
        true,
        true,
      ],
      rows: _productPdfRows(items, isGstCompany: isGstCompany),
      footerRow: _productFooterRow(items, isGstCompany: isGstCompany),
    );
  }

  Future<void> _shareSelectedProducts(List<ProductDto> items) async {
    final isGstCompany = ref.read(isGstCompanyProvider);
    final companyName = ref
        .read(authNotifierProvider)
        .activeContext
        ?.company
        .companyName;
    await shareSummaryTablePdf(
      fileName: 'Products_Summary.pdf',
      title: 'Inventory Products Summary',
      companyName: companyName,
      headers: [
        'Code',
        'Product Name',
        if (isGstCompany) 'HSN',
        if (isGstCompany) 'GST %',
        'Purchase',
        'Sale',
      ],
      numericColumns: [
        false,
        false,
        if (isGstCompany) false,
        if (isGstCompany) true,
        true,
        true,
      ],
      rows: _productPdfRows(items, isGstCompany: isGstCompany),
      footerRow: _productFooterRow(items, isGstCompany: isGstCompany),
    );
  }

  Future<void> _openWarehouseDialog({WarehouseDto? existing}) async {
    final saved = await showDialog<bool>(
      context: context,
      builder: (ctx) => _WarehouseFormDialog(existing: existing),
    );
    if (!mounted) return;
    if (saved == true) {
      ref.invalidate(warehousesListProvider);
    }
  }

  Future<void> _deleteWarehouse(WarehouseDto wh) async {
    final confirmed = await showDialog<bool>(
      context: context,
      builder: (ctx) => AlertDialog(
        title: const Text('Delete Warehouse'),
        content: Text('Delete "${wh.warehouseName}"?'),
        actions: [
          TextButton(
            onPressed: () => Navigator.of(ctx).pop(false),
            child: const Text('Cancel'),
          ),
          ElevatedButton(
            style: ElevatedButton.styleFrom(
              backgroundColor: AppTheme.statusError,
              minimumSize: const Size(90, 40),
            ),
            onPressed: () => Navigator.of(ctx).pop(true),
            child: const Text('Delete'),
          ),
        ],
      ),
    );
    if (confirmed != true) return;

    try {
      await ref.read(inventoryRepositoryProvider).deleteWarehouse(wh.id);
      if (!mounted) return;
      ScaffoldMessenger.of(
        context,
      ).showSnackBar(SnackBar(content: Text('${wh.warehouseName} deleted.')));
      ref.invalidate(warehousesListProvider);
    } catch (e) {
      if (!mounted) return;
      ScaffoldMessenger.of(context).showSnackBar(
        SnackBar(
          backgroundColor: AppTheme.statusError,
          content: Text(toApiException(e, fallback: 'Delete failed.').message),
        ),
      );
    }
  }

  Future<void> _openBulkImport() async {
    final imported = await showBulkImportDialog(context, entityType: 'Product');
    if (!mounted) return;
    if (imported == true) {
      ref.invalidate(productsListProvider);
      invalidateAllReportProviders(ref);
    }
  }

  Future<void> _openMasterNameDialog({
    required bool isCategory,
    int? existingId,
    String existingName = '',
    String existingDesc = '',
  }) async {
    final saved = await showDialog<bool>(
      context: context,
      builder: (ctx) => _MasterNameDialog(
        title: existingId == null
            ? (isCategory ? 'Add Product Category' : 'Add Product Group')
            : (isCategory ? 'Edit Product Category' : 'Edit Product Group'),
        initialName: existingName,
        initialDesc: existingDesc,
        onSave: (dto) async {
          final repo = ref.read(inventoryRepositoryProvider);
          if (isCategory) {
            if (existingId == null) {
              await repo.createCategory(dto);
            } else {
              await repo.updateCategory(existingId, dto);
            }
          } else {
            if (existingId == null) {
              await repo.createGroup(dto);
            } else {
              await repo.updateGroup(existingId, dto);
            }
          }
        },
      ),
    );
    if (!mounted) return;
    if (saved == true) {
      if (isCategory) {
        ref.invalidate(productCategoriesProvider);
      } else {
        ref.invalidate(productGroupsProvider);
      }
    }
  }

  Future<void> _deleteMasterName({
    required bool isCategory,
    required int id,
    required String name,
  }) async {
    final confirmed = await showDialog<bool>(
      context: context,
      builder: (ctx) => AlertDialog(
        title: Text(isCategory ? 'Delete Category' : 'Delete Group'),
        content: Text('Delete "$name"?'),
        actions: [
          TextButton(
            onPressed: () => Navigator.of(ctx).pop(false),
            child: const Text('Cancel'),
          ),
          ElevatedButton(
            style: ElevatedButton.styleFrom(
              backgroundColor: AppTheme.statusError,
              minimumSize: const Size(90, 40),
            ),
            onPressed: () => Navigator.of(ctx).pop(true),
            child: const Text('Delete'),
          ),
        ],
      ),
    );
    if (confirmed != true || !mounted) return;

    try {
      final repo = ref.read(inventoryRepositoryProvider);
      if (isCategory) {
        await repo.deleteCategory(id);
        if (!mounted) return;
        ref.invalidate(productCategoriesProvider);
      } else {
        await repo.deleteGroup(id);
        if (!mounted) return;
        ref.invalidate(productGroupsProvider);
      }
      ScaffoldMessenger.of(context)
          .showSnackBar(SnackBar(content: Text('$name deleted.')));
    } catch (e) {
      if (!mounted) return;
      ScaffoldMessenger.of(context).showSnackBar(
        SnackBar(
          backgroundColor: AppTheme.statusError,
          content: Text(toApiException(e, fallback: 'Delete failed.').message),
        ),
      );
    }
  }

  @override
  Widget build(BuildContext context) {
    final products =
        ref.watch(productsListProvider).asData?.value ?? const <ProductDto>[];
    final sortedProducts = TableSortHelper.sortedList<ProductDto>(
      products,
      ascending: _productsSortAsc,
      compare: (a, b) => switch (_productsSortCol) {
        0 => TableSortHelper.compareStrings(a.productCode, b.productCode),
        1 => TableSortHelper.compareStrings(a.productName, b.productName),
        2 => TableSortHelper.compareStrings(a.hsnCode, b.hsnCode),
        3 => TableSortHelper.compareNums(a.gstPercent, b.gstPercent),
        4 => TableSortHelper.compareNums(a.purchasePrice, b.purchasePrice),
        5 => TableSortHelper.compareNums(a.salePrice, b.salePrice),
        _ => TableSortHelper.compareStrings(a.productName, b.productName),
      },
    );
    final warehouses =
        ref.watch(warehousesListProvider).asData?.value ??
        const <WarehouseDto>[];
    final sortedWarehouses = TableSortHelper.sortedList<WarehouseDto>(
      warehouses,
      ascending: _whSortAsc,
      compare: (a, b) => switch (_whSortCol) {
        0 => TableSortHelper.compareStrings(a.warehouseCode, b.warehouseCode),
        1 => TableSortHelper.compareStrings(a.warehouseName, b.warehouseName),
        2 => TableSortHelper.compareBools(a.isActive, b.isActive),
        _ => TableSortHelper.compareStrings(a.warehouseName, b.warehouseName),
      },
    );
    final categories =
        ref.watch(productCategoriesProvider).asData?.value ??
        const <ProductCategoryDto>[];
    final sortedCategories = TableSortHelper.sortedList<ProductCategoryDto>(
      categories,
      ascending: _catsSortAsc,
      compare: (a, b) => switch (_catsSortCol) {
        0 => TableSortHelper.compareStrings(a.name, b.name),
        1 => TableSortHelper.compareStrings(a.description, b.description),
        _ => TableSortHelper.compareStrings(a.name, b.name),
      },
    );
    final groups =
        ref.watch(productGroupsProvider).asData?.value ??
        const <ProductGroupDto>[];
    final sortedGroups = TableSortHelper.sortedList<ProductGroupDto>(
      groups,
      ascending: _groupsSortAsc,
      compare: (a, b) => switch (_groupsSortCol) {
        0 => TableSortHelper.compareStrings(a.name, b.name),
        1 => TableSortHelper.compareStrings(a.description, b.description),
        _ => TableSortHelper.compareStrings(a.name, b.name),
      },
    );

    _lastFilteredProducts = sortedProducts;
    _lastCategories = sortedCategories;
    _lastGroups = sortedGroups;
    _lastWarehouses = sortedWarehouses;

    return Padding(
      padding: const EdgeInsets.fromLTRB(16, 8, 16, 16),
      child: Column(
        crossAxisAlignment: CrossAxisAlignment.stretch,
        children: [
          CompactScreenHeader(
            title: 'Product Master',
            subtitle: 'Manage products, categories, groups & warehouses.',
            isCompactDensity: ref.watch(uiPreferencesProvider).isCompactDensity,
            actions: [
              ShortcutTooltip.fromId(
                shortcutId: 'list.refresh',
                fallbackLabel: 'Refresh',
                child: OutlinedButton.icon(
                  onPressed: _refreshCurrentTab,
                  icon: const Icon(Icons.refresh, size: 16),
                  label: const Text('Refresh'),
                ),
              ),
              if (_selectedTab == 0) ...[
                ShortcutTooltip.fromId(
                  shortcutId: 'list.bulk_import',
                  fallbackLabel: 'Bulk Import',
                  child: OutlinedButton.icon(
                    onPressed: _openBulkImport,
                    icon: const Icon(Icons.upload_file_outlined, size: 16),
                    label: const Text('Import (Excel / PDF / Photo)'),
                  ),
                ),
                ShortcutTooltip.fromId(
                  shortcutId: 'inventory.new',
                  fallbackLabel: 'Add Product',
                  child: ElevatedButton.icon(
                    onPressed: () => _openProductDialog(),
                    icon: const Icon(Icons.add, size: 17),
                    label: const Text('Add Product'),
                  ),
                ),
              ] else if (_selectedTab == 1) ...[
                ShortcutTooltip.fromId(
                  shortcutId: 'inventory.new',
                  fallbackLabel: 'Add Category',
                  child: ElevatedButton.icon(
                    onPressed: () => _openMasterNameDialog(isCategory: true),
                    icon: const Icon(Icons.add, size: 17),
                    label: const Text('Add Category'),
                  ),
                ),
              ] else if (_selectedTab == 2) ...[
                ShortcutTooltip.fromId(
                  shortcutId: 'inventory.new',
                  fallbackLabel: 'Add Group',
                  child: ElevatedButton.icon(
                    onPressed: () => _openMasterNameDialog(isCategory: false),
                    icon: const Icon(Icons.add, size: 17),
                    label: const Text('Add Group'),
                  ),
                ),
              ] else if (_selectedTab == 3) ...[
                ShortcutTooltip.fromId(
                  shortcutId: 'inventory.new',
                  fallbackLabel: 'Add Warehouse',
                  child: ElevatedButton.icon(
                    onPressed: () => _openWarehouseDialog(),
                    icon: const Icon(Icons.add, size: 17),
                    label: const Text('Add Warehouse'),
                  ),
                ),
              ],
            ],
          ),
          const SizedBox(height: 8),
          SingleChildScrollView(
            scrollDirection: Axis.horizontal,
            child: ShortcutTooltip.fromId(
              shortcutId: 'inventory.tabs',
              fallbackLabel: 'Switch Product Tabs',
              child: SegmentedButton<int>(
                segments: const [
                  ButtonSegment(value: 0, label: Text('Product')),
                  ButtonSegment(value: 1, label: Text('Product Category')),
                  ButtonSegment(value: 2, label: Text('Product Group')),
                  ButtonSegment(value: 3, label: Text('Warehouses')),
                ],
                selected: {_selectedTab},
                onSelectionChanged: (val) {
                  setState(() {
                    _selectedTab = val.first;
                    _typeToFind.clear();
                    _activeNav.reset();
                  });
                },
              ),
            ),
          ),
          const SizedBox(height: 10),
          Expanded(
            child: switch (_selectedTab) {
              0 => _buildProductsTab(sortedProducts),
              1 => _buildCategoriesTab(sortedCategories),
              2 => _buildGroupsTab(sortedGroups),
              _ => _buildWarehousesTab(sortedWarehouses),
            },
          ),
        ],
      ),
    );
  }

  Widget _buildCategoriesTab(List<ProductCategoryDto> items) {
    final async = ref.watch(productCategoriesProvider);
    return async.when(
      data: (_) {
        final selected = items.isNotEmpty
            ? items[_categoriesNav.clampedIndex(items.length)]
            : null;
        return Column(
          crossAxisAlignment: CrossAxisAlignment.stretch,
          children: [
            ListActionToolbar(
              selectedSummary: selected?.name,
              actions: [
                ListToolbarAction(
                  icon: Icons.edit_outlined,
                  label: 'Edit',
                  tooltip: 'Edit Category (Enter / F2)',
                  onPressed: selected == null
                      ? null
                      : () => _openMasterNameDialog(
                          isCategory: true,
                          existingId: selected.id,
                          existingName: selected.name,
                          existingDesc: selected.description,
                        ),
                ),
                ListToolbarAction(
                  icon: Icons.delete_outline,
                  label: 'Delete',
                  isDestructive: true,
                  tooltip: 'Delete Category (Del)',
                  onPressed: selected == null
                      ? null
                      : () => _deleteMasterName(
                          isCategory: true,
                          id: selected.id,
                          name: selected.name,
                        ),
                ),
              ],
              trailingWidgets: [
                TypeToFindChip(
                  controller: _typeToFind,
                  onClear: () => _typeToFind.clear(
                    onStateChanged: () {
                      if (mounted) setState(() {});
                    },
                  ),
                ),
              ],
            ),
            const SizedBox(height: 12),
            if (items.isEmpty)
              const Expanded(
                child: Align(
                  alignment: Alignment.topCenter,
                  child: _EmptyCard(
                    icon: PhosphorIconsRegular.tag,
                    message: 'No product categories added yet.',
                  ),
                ),
              )
            else
              Expanded(
                child: Card(
                  clipBehavior: Clip.antiAlias,
                  child: VirtualizedDataTable(
                    sortColumnIndex: _catsSortCol,
                    sortAscending: _catsSortAsc,
                    onSort: (c, asc) => setState(() {
                      _catsSortCol = c;
                      _catsSortAsc = asc;
                      _categoriesNav.reset();
                    }),
                    activeIndex: _categoriesNav.clampedIndex(items.length),
                    isRowSelected: (i) =>
                        i == _categoriesNav.clampedIndex(items.length),
                    onRowTap: (i) {
                      final c = items[i];
                      final isDouble = _categoriesNav.registerTap(
                        i,
                        itemCount: items.length,
                        scroll: false,
                      );
                      setState(() {});
                      if (isDouble) {
                        _openMasterNameDialog(
                          isCategory: true,
                          existingId: c.id,
                          existingName: c.name,
                          existingDesc: c.description,
                        );
                      }
                    },
                    columns: const [
                      VirtualizedColumn(
                        label: Text('Category Name'),
                        minWidth: 180,
                        flex: 2,
                        sortable: true,
                      ),
                      VirtualizedColumn(
                        label: Text('Description'),
                        minWidth: 240,
                        flex: 3,
                        sortable: true,
                      ),
                    ],
                    itemCount: items.length,
                    rowBuilder: (context, i) {
                      final c = items[i];
                      final isSelected =
                          i == _categoriesNav.clampedIndex(items.length);
                      return [
                        KeyboardRowLeadCell(
                          rowKey: _categoriesNav.keyForRow(i),
                          isSelected: isSelected,
                          child: Text(
                            c.name,
                            maxLines: 1,
                            overflow: TextOverflow.ellipsis,
                            style: const TextStyle(fontWeight: FontWeight.w600),
                          ),
                        ),
                        Text(
                          c.description.isEmpty ? '—' : c.description,
                          maxLines: 1,
                          overflow: TextOverflow.ellipsis,
                        ),
                      ];
                    },
                  ),
                ),
              ),
          ],
        );
      },
      loading: () => const Card(
        child: CheckBookLoadingView(message: 'Loading categories...'),
      ),
      error: (err, _) => _ErrorCard(
        message: 'Failed to load categories: $err',
        onRetry: _refreshCurrentTab,
      ),
    );
  }

  Widget _buildGroupsTab(List<ProductGroupDto> items) {
    final async = ref.watch(productGroupsProvider);
    return async.when(
      data: (_) {
        final selected = items.isNotEmpty
            ? items[_groupsNav.clampedIndex(items.length)]
            : null;
        return Column(
          crossAxisAlignment: CrossAxisAlignment.stretch,
          children: [
            ListActionToolbar(
              selectedSummary: selected?.name,
              actions: [
                ListToolbarAction(
                  icon: Icons.edit_outlined,
                  label: 'Edit',
                  tooltip: 'Edit Group (Enter / F2)',
                  onPressed: selected == null
                      ? null
                      : () => _openMasterNameDialog(
                          isCategory: false,
                          existingId: selected.id,
                          existingName: selected.name,
                          existingDesc: selected.description,
                        ),
                ),
                ListToolbarAction(
                  icon: Icons.delete_outline,
                  label: 'Delete',
                  isDestructive: true,
                  tooltip: 'Delete Group (Del)',
                  onPressed: selected == null
                      ? null
                      : () => _deleteMasterName(
                          isCategory: false,
                          id: selected.id,
                          name: selected.name,
                        ),
                ),
              ],
              trailingWidgets: [
                TypeToFindChip(
                  controller: _typeToFind,
                  onClear: () => _typeToFind.clear(
                    onStateChanged: () {
                      if (mounted) setState(() {});
                    },
                  ),
                ),
              ],
            ),
            const SizedBox(height: 12),
            if (items.isEmpty)
              const Expanded(
                child: Align(
                  alignment: Alignment.topCenter,
                  child: _EmptyCard(
                    icon: PhosphorIconsRegular.folders,
                    message: 'No product groups added yet.',
                  ),
                ),
              )
            else
              Expanded(
                child: Card(
                  clipBehavior: Clip.antiAlias,
                  child: VirtualizedDataTable(
                    sortColumnIndex: _groupsSortCol,
                    sortAscending: _groupsSortAsc,
                    onSort: (c, asc) => setState(() {
                      _groupsSortCol = c;
                      _groupsSortAsc = asc;
                      _groupsNav.reset();
                    }),
                    activeIndex: _groupsNav.clampedIndex(items.length),
                    isRowSelected: (i) =>
                        i == _groupsNav.clampedIndex(items.length),
                    onRowTap: (i) {
                      final g = items[i];
                      final isDouble = _groupsNav.registerTap(
                        i,
                        itemCount: items.length,
                        scroll: false,
                      );
                      setState(() {});
                      if (isDouble) {
                        _openMasterNameDialog(
                          isCategory: false,
                          existingId: g.id,
                          existingName: g.name,
                          existingDesc: g.description,
                        );
                      }
                    },
                    columns: const [
                      VirtualizedColumn(
                        label: Text('Group Name'),
                        minWidth: 180,
                        flex: 2,
                        sortable: true,
                      ),
                      VirtualizedColumn(
                        label: Text('Description'),
                        minWidth: 240,
                        flex: 3,
                        sortable: true,
                      ),
                    ],
                    itemCount: items.length,
                    rowBuilder: (context, i) {
                      final g = items[i];
                      final isSelected =
                          i == _groupsNav.clampedIndex(items.length);
                      return [
                        KeyboardRowLeadCell(
                          rowKey: _groupsNav.keyForRow(i),
                          isSelected: isSelected,
                          child: Text(
                            g.name,
                            maxLines: 1,
                            overflow: TextOverflow.ellipsis,
                            style: const TextStyle(fontWeight: FontWeight.w600),
                          ),
                        ),
                        Text(
                          g.description.isEmpty ? '—' : g.description,
                          maxLines: 1,
                          overflow: TextOverflow.ellipsis,
                        ),
                      ];
                    },
                  ),
                ),
              ),
          ],
        );
      },
      loading: () => const Card(
        child: CheckBookLoadingView(message: 'Loading product groups...'),
      ),
      error: (err, _) => _ErrorCard(
        message: 'Failed to load product groups: $err',
        onRetry: _refreshCurrentTab,
      ),
    );
  }

  Widget _buildProductsTab(List<ProductDto> items) {
    final isGstCompany = ref.watch(isGstCompanyProvider);
    final productsAsync = ref.watch(productsListProvider);
    final selectedIdx = _productsNav.clampedIndex(items.length);
    final checkedItems = items
        .where((p) => _selectedIds.contains(p.id))
        .toList();
    final cursorItem = _activeId != null
        ? items.where((p) => p.id == _activeId).firstOrNull
        : (items.isNotEmpty ? items[selectedIdx] : null);
    final editTarget =
        cursorItem ?? (checkedItems.isNotEmpty ? checkedItems.first : null);
    final actionItems = checkedItems.isNotEmpty
        ? checkedItems
        : (editTarget != null ? [editTarget] : <ProductDto>[]);

    void onSort(int col, bool asc) {
      setState(() {
        _productsSortCol = col;
        _productsSortAsc = asc;
        _productsNav.reset();
      });
    }

    return Column(
      crossAxisAlignment: CrossAxisAlignment.start,
      children: [
        ListActionToolbar(
          selectedCount: checkedItems.length,
          selectedSummary: checkedItems.length == 1
              ? checkedItems.first.productName
              : (checkedItems.isEmpty ? editTarget?.productName : null),
          actions: [
            ListToolbarAction(
              icon: Icons.qr_code_2_outlined,
              label: 'QR Label',
              color: AppTheme.primaryBlue,
              tooltip: 'Print Barcode / QR Labels',
              onPressed: editTarget == null
                  ? null
                  : () => _openBarcodePrintDialog(editTarget),
            ),
            ListToolbarAction(
              icon: Icons.edit_outlined,
              label: 'Edit',
              tooltip: 'Edit Product (Enter / F2)',
              onPressed: editTarget == null
                  ? null
                  : () => _openProductDialog(existing: editTarget),
            ),
            ListToolbarAction(
              icon: Icons.print_outlined,
              label: 'Print',
              tooltip: 'Print Selected Products PDF',
              onPressed: actionItems.isEmpty
                  ? null
                  : () => _printSelectedProducts(actionItems),
            ),
            ListToolbarAction(
              icon: Icons.share_outlined,
              label: 'Share',
              tooltip: 'Share Selected Products PDF',
              onPressed: actionItems.isEmpty
                  ? null
                  : () => _shareSelectedProducts(actionItems),
            ),
            ListToolbarAction(
              icon: Icons.delete_outline,
              label: 'Delete',
              isDestructive: true,
              tooltip: 'Delete Product (Del)',
              onPressed: actionItems.isEmpty
                  ? null
                  : () => _deleteSelectedProducts(actionItems),
            ),
          ],
          trailingWidgets: [
            ReportExportMenu(
              enabled: items.isNotEmpty,
              onBuildData: () {
                final exportItems =
                    checkedItems.isNotEmpty ? checkedItems : items;
                final comp =
                    ref.read(companyMasterControllerProvider).company;
                final companyName =
                    comp?.companyName ??
                    ref
                        .read(authNotifierProvider)
                        .activeContext
                        ?.company
                        .companyName;
                return TabularExportData(
                  fileBaseName: 'Products_Master',
                  title: 'Product Master',
                  companyName: companyName,
                  headers: [
                    'Code',
                    'Product Name',
                    if (isGstCompany) 'HSN',
                    if (isGstCompany) 'GST %',
                    'Purchase',
                    'Sale',
                  ],
                  numericColumns: [
                    false,
                    false,
                    if (isGstCompany) false,
                    if (isGstCompany) true,
                    true,
                    true,
                  ],
                  rows: _productPdfRows(
                    exportItems,
                    isGstCompany: isGstCompany,
                  ),
                  footerRow: _productFooterRow(
                    exportItems,
                    isGstCompany: isGstCompany,
                  ),
                );
              },
            ),
            TypeToFindChip(
              controller: _typeToFind,
              onClear: () => _typeToFind.clear(
                onStateChanged: () {
                  if (mounted) setState(() {});
                },
              ),
            ),
          ],
        ),
        const SizedBox(height: 10),
        Expanded(
          child: productsAsync.when(
            data: (_) {
              if (items.isEmpty) {
                return const Align(
                  alignment: Alignment.topCenter,
                  child: _EmptyCard(
                    icon: PhosphorIconsRegular.package,
                    message: 'No products added yet.',
                  ),
                );
              }

              final selectedIdx = _productsNav.clampedIndex(items.length);
              return Card(
                clipBehavior: Clip.antiAlias,
                child: Column(
                  crossAxisAlignment: CrossAxisAlignment.stretch,
                  children: [
                    Expanded(
                      child: VirtualizedDataTable(
                        sortColumnIndex: _productsSortCol,
                        sortAscending: _productsSortAsc,
                        onSort: onSort,
                        showCheckboxColumn: true,
                        activeIndex: selectedIdx,
                        onSelectAll: (selectAll) {
                          setState(() {
                            if (selectAll == true) {
                              _selectedIds.addAll(items.map((p) => p.id));
                              if (_activeId == null && items.isNotEmpty) {
                                _activeId = items.first.id;
                              }
                            } else {
                              _selectedIds.removeAll(items.map((p) => p.id));
                            }
                          });
                        },
                        isRowChecked: (i) => _selectedIds.contains(items[i].id),
                        onRowCheckChanged: (i, checked) {
                          final p = items[i];
                          setState(() {
                            _activeId = p.id;
                            _productsNav.setSelectedIndex(
                              i,
                              itemCount: items.length,
                              scroll: false,
                            );
                            if (checked == true) {
                              _selectedIds.add(p.id);
                            } else {
                              _selectedIds.remove(p.id);
                            }
                          });
                        },
                        isRowSelected: (i) {
                          final p = items[i];
                          final isChecked = _selectedIds.contains(p.id);
                          final isCursor = _activeId != null
                              ? p.id == _activeId
                              : i == selectedIdx;
                          return isChecked || isCursor;
                        },
                        onRowTap: (i) {
                          final p = items[i];
                          final isDouble = _productsNav.registerTap(
                            i,
                            itemCount: items.length,
                            scroll: false,
                          );
                          final willCheck = !_selectedIds.contains(p.id);
                          setState(() {
                            _activeId = p.id;
                            if (willCheck) {
                              _selectedIds.add(p.id);
                            } else {
                              _selectedIds.remove(p.id);
                            }
                          });
                          if (isDouble) {
                            _openProductDialog(existing: p);
                          }
                        },
                        columns: [
                          const VirtualizedColumn(
                            label: Text('Code'),
                            width: 110,
                            sortable: true,
                          ),
                          const VirtualizedColumn(
                            label: Text('Product Name'),
                            minWidth: 200,
                            flex: 3,
                            sortable: true,
                          ),
                          if (isGstCompany)
                            const VirtualizedColumn(
                              label: Text('HSN'),
                              width: 100,
                              sortable: true,
                            ),
                          if (isGstCompany)
                            const VirtualizedColumn(
                              label: Text('GST %'),
                              width: 80,
                              numeric: true,
                              sortable: true,
                            ),
                          const VirtualizedColumn(
                            label: Text('Purchase'),
                            width: 110,
                            numeric: true,
                            sortable: true,
                          ),
                          const VirtualizedColumn(
                            label: Text('Sale'),
                            width: 110,
                            numeric: true,
                            sortable: true,
                          ),
                        ],
                        itemCount: items.length,
                        rowBuilder: (context, i) {
                          final p = items[i];
                          final isChecked = _selectedIds.contains(p.id);
                          final isCursor = _activeId != null
                              ? p.id == _activeId
                              : i == selectedIdx;
                          return [
                            KeyboardRowLeadCell(
                              rowKey: _productsNav.keyForRow(i),
                              isSelected: isCursor || isChecked,
                              child: Text(
                                p.productCode,
                                maxLines: 1,
                                overflow: TextOverflow.ellipsis,
                              ),
                            ),
                            Text(
                              p.productName,
                              maxLines: 1,
                              overflow: TextOverflow.ellipsis,
                              style: const TextStyle(
                                fontWeight: FontWeight.w600,
                              ),
                            ),
                            if (isGstCompany)
                              Text(p.hsnCode.isEmpty ? '—' : p.hsnCode),
                            if (isGstCompany)
                              Text('${p.gstPercent.toStringAsFixed(0)}%'),
                            Text('₹${p.purchasePrice.toStringAsFixed(2)}'),
                            Text('₹${p.salePrice.toStringAsFixed(2)}'),
                          ];
                        },
                      ),
                    ),
                    ReportGrandTotalBar(
                      title: 'Total (${items.length} Products)',
                      metrics: [
                        ReportTotalMetric(
                          label: 'Avg Sale Price',
                          value: formatInr(
                            items.isEmpty
                                ? 0
                                : items.fold<double>(
                                        0,
                                        (s, p) => s + p.salePrice,
                                      ) /
                                      items.length,
                          ),
                          emphasized: true,
                        ),
                      ],
                    ),
                  ],
                ),
              );
            },
            loading: () => const _LoadingCard(),
            error: (err, _) => _ErrorCard(
              message: 'Failed to load products: $err',
              onRetry: _refreshCurrentTab,
            ),
          ),
        ),
      ],
    );
  }

  Widget _buildWarehousesTab(List<WarehouseDto> warehouses) {
    final warehousesAsync = ref.watch(warehousesListProvider);
    return warehousesAsync.when(
      data: (_) {
        final selected = warehouses.isNotEmpty
            ? warehouses[_warehousesNav.clampedIndex(warehouses.length)]
            : null;
        return Column(
          crossAxisAlignment: CrossAxisAlignment.stretch,
          children: [
            ListActionToolbar(
              selectedSummary: selected?.warehouseName,
              actions: [
                ListToolbarAction(
                  icon: Icons.edit_outlined,
                  label: 'Edit',
                  tooltip: 'Edit Warehouse (Enter / F2)',
                  onPressed: selected == null
                      ? null
                      : () => _openWarehouseDialog(existing: selected),
                ),
                ListToolbarAction(
                  icon: Icons.delete_outline,
                  label: 'Delete',
                  isDestructive: true,
                  tooltip: 'Delete Warehouse (Del)',
                  onPressed: selected == null
                      ? null
                      : () => _deleteWarehouse(selected),
                ),
              ],
              trailingWidgets: [
                TypeToFindChip(
                  controller: _typeToFind,
                  onClear: () => _typeToFind.clear(
                    onStateChanged: () {
                      if (mounted) setState(() {});
                    },
                  ),
                ),
              ],
            ),
            const SizedBox(height: 12),
            if (warehouses.isEmpty)
              const Expanded(
                child: Align(
                  alignment: Alignment.topCenter,
                  child: _EmptyCard(
                    icon: PhosphorIconsRegular.warehouse,
                    message: 'No warehouses configured yet.',
                  ),
                ),
              )
            else
              Expanded(
                child: Card(
                  clipBehavior: Clip.antiAlias,
                  child: VirtualizedDataTable(
                    sortColumnIndex: _whSortCol,
                    sortAscending: _whSortAsc,
                    onSort: (c, asc) => setState(() {
                      _whSortCol = c;
                      _whSortAsc = asc;
                      _warehousesNav.reset();
                    }),
                    activeIndex: _warehousesNav.clampedIndex(warehouses.length),
                    isRowSelected: (i) =>
                        i == _warehousesNav.clampedIndex(warehouses.length),
                    onRowTap: (i) {
                      final wh = warehouses[i];
                      final isDouble = _warehousesNav.registerTap(
                        i,
                        itemCount: warehouses.length,
                        scroll: false,
                      );
                      setState(() {});
                      if (isDouble) {
                        _openWarehouseDialog(existing: wh);
                      }
                    },
                    columns: const [
                      VirtualizedColumn(
                        label: Text('Code'),
                        width: 120,
                        sortable: true,
                      ),
                      VirtualizedColumn(
                        label: Text('Warehouse Name'),
                        minWidth: 220,
                        flex: 3,
                        sortable: true,
                      ),
                      VirtualizedColumn(
                        label: Text('Status'),
                        width: 110,
                        sortable: true,
                      ),
                    ],
                    itemCount: warehouses.length,
                    rowBuilder: (context, i) {
                      final wh = warehouses[i];
                      final isSelected =
                          i == _warehousesNav.clampedIndex(warehouses.length);
                      return [
                        KeyboardRowLeadCell(
                          rowKey: _warehousesNav.keyForRow(i),
                          isSelected: isSelected,
                          child: Text(wh.warehouseCode),
                        ),
                        Text(
                          wh.warehouseName,
                          maxLines: 1,
                          overflow: TextOverflow.ellipsis,
                          style: const TextStyle(fontWeight: FontWeight.w600),
                        ),
                        Text(wh.isActive ? 'Active' : 'Inactive'),
                      ];
                    },
                  ),
                ),
              ),
          ],
        );
      },
      loading: () => const _LoadingCard(),
      error: (err, _) => _ErrorCard(
        message: 'Failed to load warehouses: $err',
        onRetry: _refreshCurrentTab,
      ),
    );
  }
}

class _BarcodePrintDialog extends StatefulWidget {
  const _BarcodePrintDialog({required this.product});

  final ProductDto product;

  @override
  State<_BarcodePrintDialog> createState() => _BarcodePrintDialogState();
}

class _BarcodePrintDialogState extends State<_BarcodePrintDialog> {
  final _countCtrl = TextEditingController(text: '24');
  final _formKey = GlobalKey<FormState>();

  @override
  void dispose() {
    _countCtrl.dispose();
    super.dispose();
  }

  @override
  Widget build(BuildContext context) {
    final product = widget.product;
    return AlertDialog(
      title: const Row(
        children: [
          Icon(Icons.qr_code_2_outlined, color: AppTheme.primaryBlue),
          SizedBox(width: 8),
          Text('Print Barcode Labels'),
        ],
      ),
      content: SizedBox(
        width: 380,
        child: Form(
          key: _formKey,
          child: Column(
            mainAxisSize: MainAxisSize.min,
            crossAxisAlignment: CrossAxisAlignment.start,
            children: [
              Text(
                product.productName,
                style: const TextStyle(
                  fontWeight: FontWeight.w700,
                  fontSize: 14,
                ),
              ),
              const SizedBox(height: 4),
              Text(
                'Code: ${product.productCode} · Barcode: ${product.barcode.isEmpty ? product.productCode : product.barcode}',
                style: const TextStyle(
                  fontSize: 12,
                  color: AppTheme.textSecondary,
                ),
              ),
              const SizedBox(height: 14),
              TextFormField(
                controller: _countCtrl,
                keyboardType: TextInputType.number,
                decoration: const InputDecoration(
                  labelText: 'Number of Labels (A4 Sheet: 24/page)',
                ),
                validator: (v) {
                  final n = int.tryParse((v ?? '').trim());
                  if (n == null || n < 1 || n > 240) {
                    return 'Enter a label count between 1 and 240';
                  }
                  return null;
                },
              ),
              const SizedBox(height: 10),
              Wrap(
                spacing: 8,
                children: [8, 12, 24, 48].map((preset) {
                  return ActionChip(
                    label: Text('$preset labels'),
                    onPressed: () {
                      setState(() {
                        _countCtrl.text = '$preset';
                      });
                    },
                  );
                }).toList(),
              ),
            ],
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
            if (!_formKey.currentState!.validate()) return;
            Navigator.of(context).pop(int.parse(_countCtrl.text.trim()));
          },
          icon: const Icon(Icons.print_outlined, size: 18),
          label: const Text('Print Labels'),
        ),
      ],
    );
  }
}
