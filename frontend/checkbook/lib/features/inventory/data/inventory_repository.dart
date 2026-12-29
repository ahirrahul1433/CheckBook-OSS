import 'package:dio/dio.dart';
import 'package:flutter_riverpod/flutter_riverpod.dart';
import '../../../core/network/api_error.dart';
import '../../../core/network/dio_client.dart';
import '../../../core/utils/api_date.dart';
import '../domain/inventory_models.dart';

final inventoryRepositoryProvider = Provider<InventoryRepository>((ref) {
  return InventoryRepository(ref.watch(dioProvider));
});

class InventoryRepository {
  InventoryRepository(this._dio);

  final Dio _dio;

  Future<T> _guard<T>(Future<T> Function() action) async {
    try {
      return await action();
    } on DioException catch (e) {
      throw toApiException(e);
    }
  }

  // Products
  Future<List<ProductDto>> getProducts() {
    return _guard(() async {
      final response = await _dio.get('Product');
      return (response.data as List<dynamic>)
          .map((e) => ProductDto.fromJson(e as Map<String, dynamic>))
          .toList();
    });
  }

  Future<void> createProduct(ProductCreateDto dto) {
    return _guard(() async {
      await _dio.post('Product', data: dto.toJson());
    });
  }

  Future<void> updateProduct(int id, ProductCreateDto dto) {
    return _guard(() async {
      await _dio.put('Product/$id', data: dto.toJson());
    });
  }

  Future<void> deleteProduct(int id) {
    return _guard(() async {
      await _dio.delete('Product/$id');
    });
  }

  Future<({int deletedCount, int failedCount})> bulkDeleteProducts(
    List<int> ids,
  ) {
    return _guard(() async {
      final response = await _dio.post(
        'Product/bulk-delete',
        data: {'ids': ids},
      );
      final data = response.data as Map<String, dynamic>;
      return (
        deletedCount: (data['deletedCount'] as num?)?.toInt() ?? 0,
        failedCount: (data['failedCount'] as num?)?.toInt() ?? 0,
      );
    });
  }

  // Expiring Stock
  Future<List<ExpiringStockDto>> getExpiringStock({int withinDays = 30}) {
    return _guard(() async {
      final response = await _dio.get(
        'reports/inventory/ExpiringStock',
        queryParameters: {'withinDays': withinDays},
      );
      return (response.data as List<dynamic>)
          .map((e) => ExpiringStockDto.fromJson(e as Map<String, dynamic>))
          .toList();
    });
  }

  // Warehouses
  Future<List<WarehouseDto>> getWarehouses() {
    return _guard(() async {
      final response = await _dio.get('Warehouse');
      return (response.data as List<dynamic>)
          .map((e) => WarehouseDto.fromJson(e as Map<String, dynamic>))
          .toList();
    });
  }

  Future<void> createWarehouse(WarehouseCreateDto dto) {
    return _guard(() async {
      await _dio.post('Warehouse', data: dto.toJson());
    });
  }

  Future<void> updateWarehouse(int id, WarehouseCreateDto dto) {
    return _guard(() async {
      await _dio.put('Warehouse/$id', data: dto.toJson());
    });
  }

  Future<void> deleteWarehouse(int id) {
    return _guard(() async {
      await _dio.delete('Warehouse/$id');
    });
  }

  // Categories
  Future<List<ProductCategoryDto>> getCategories() {
    return _guard(() async {
      final response = await _dio.get('Product/categories');
      return (response.data as List<dynamic>)
          .map((e) => ProductCategoryDto.fromJson(e as Map<String, dynamic>))
          .toList();
    });
  }

  Future<ProductCategoryDto> createCategory(ProductMasterNameDto dto) {
    return _guard(() async {
      final response =
          await _dio.post('Product/categories', data: dto.toJson());
      return ProductCategoryDto.fromJson(
          response.data as Map<String, dynamic>);
    });
  }

  Future<ProductCategoryDto> updateCategory(
      int id, ProductMasterNameDto dto) {
    return _guard(() async {
      final response =
          await _dio.put('Product/categories/$id', data: dto.toJson());
      return ProductCategoryDto.fromJson(
          response.data as Map<String, dynamic>);
    });
  }

  Future<void> deleteCategory(int id) {
    return _guard(() async {
      await _dio.delete('Product/categories/$id');
    });
  }

  // Product Groups
  Future<List<ProductGroupDto>> getGroups() {
    return _guard(() async {
      final response = await _dio.get('Product/groups');
      return (response.data as List<dynamic>)
          .map((e) => ProductGroupDto.fromJson(e as Map<String, dynamic>))
          .toList();
    });
  }

  Future<ProductGroupDto> createGroup(ProductMasterNameDto dto) {
    return _guard(() async {
      final response = await _dio.post('Product/groups', data: dto.toJson());
      return ProductGroupDto.fromJson(response.data as Map<String, dynamic>);
    });
  }

  Future<ProductGroupDto> updateGroup(int id, ProductMasterNameDto dto) {
    return _guard(() async {
      final response =
          await _dio.put('Product/groups/$id', data: dto.toJson());
      return ProductGroupDto.fromJson(response.data as Map<String, dynamic>);
    });
  }

  Future<void> deleteGroup(int id) {
    return _guard(() async {
      await _dio.delete('Product/groups/$id');
    });
  }

  // Product Ledger
  Future<List<ProductLedgerEntryDto>> getProductLedger(
    int productId, {
    int? warehouseId,
    required DateTime fromDate,
    required DateTime toDate,
  }) {
    return _guard(() async {
      final response = await _dio.get(
        'ProductLedger/$productId',
        queryParameters: {
          'warehouseId': ?warehouseId,
          'fromDate': formatApiDate(fromDate),
          'toDate': formatApiDate(toDate),
        },
      );
      return (response.data as List<dynamic>)
          .map((e) =>
              ProductLedgerEntryDto.fromJson(e as Map<String, dynamic>))
          .toList();
    });
  }
}
