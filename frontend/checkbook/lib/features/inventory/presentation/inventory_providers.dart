import 'package:flutter_riverpod/flutter_riverpod.dart';
import '../../auth/presentation/auth_notifier.dart';
import '../data/inventory_repository.dart';
import '../domain/inventory_models.dart';

final productsListProvider = FutureProvider<List<ProductDto>>((ref) async {
  final companyId = ref.watch(authNotifierProvider.select((s) => s.activeContext?.company.id));
  if (companyId == null || companyId <= 0) return const [];
  return ref.watch(inventoryRepositoryProvider).getProducts();
});

final expiringStockProvider =
    FutureProvider<List<ExpiringStockDto>>((ref) async {
  return ref.watch(inventoryRepositoryProvider).getExpiringStock();
});

final expiringStockByDaysProvider =
    FutureProvider.family<List<ExpiringStockDto>, int>((ref, withinDays) async {
  return ref
      .watch(inventoryRepositoryProvider)
      .getExpiringStock(withinDays: withinDays);
});

final warehousesListProvider = FutureProvider<List<WarehouseDto>>((ref) async {
  return ref.watch(inventoryRepositoryProvider).getWarehouses();
});

/// Active warehouses for the currently selected company.
final activeWarehousesProvider = Provider<List<WarehouseDto>>((ref) {
  final asyncList = ref.watch(warehousesListProvider);
  return asyncList.maybeWhen(
    data: (list) => list.where((w) => w.isActive).toList(growable: false),
    orElse: () => const <WarehouseDto>[],
  );
});

/// True only when more than 1 active warehouse exists (selector/column required).
final shouldShowWarehouseSelectorProvider = Provider<bool>((ref) {
  return ref.watch(activeWarehousesProvider).length > 1;
});

/// Returns the sole active warehouse when exactly 1 exists, otherwise null.
final defaultSingleWarehouseProvider = Provider<WarehouseDto?>((ref) {
  final active = ref.watch(activeWarehousesProvider);
  return active.length == 1 ? active.first : null;
});

/// True when the warehouse list has finished loading and has 0 active warehouses.
final hasZeroActiveWarehousesProvider = Provider<bool>((ref) {
  final asyncList = ref.watch(warehousesListProvider);
  return asyncList.maybeWhen(
    data: (list) => list.every((w) => !w.isActive),
    orElse: () => false,
  );
});

final productCategoriesProvider =
    FutureProvider<List<ProductCategoryDto>>((ref) async {
  final companyId = ref.watch(authNotifierProvider.select((s) => s.activeContext?.company.id));
  if (companyId == null || companyId <= 0) return const [];
  return ref.watch(inventoryRepositoryProvider).getCategories();
});

final productGroupsProvider =
    FutureProvider<List<ProductGroupDto>>((ref) async {
  final companyId = ref.watch(authNotifierProvider.select((s) => s.activeContext?.company.id));
  if (companyId == null || companyId <= 0) return const [];
  return ref.watch(inventoryRepositoryProvider).getGroups();
});
