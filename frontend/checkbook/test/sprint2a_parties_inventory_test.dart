import 'package:checkbook/app/theme/theme.dart';
import 'package:checkbook/core/network/api_error.dart';
import 'package:checkbook/features/ai/domain/ai_models.dart';
import 'package:checkbook/features/ai/presentation/ai_inbox_screen.dart';
import 'package:checkbook/features/ai/presentation/ai_providers.dart';
import 'package:checkbook/features/inventory/domain/inventory_models.dart';
import 'package:checkbook/features/inventory/presentation/inventory_providers.dart';
import 'package:checkbook/features/inventory/presentation/inventory_screen.dart';
import 'package:checkbook/features/parties/domain/party_models.dart';
import 'package:checkbook/features/parties/presentation/party_master_screen.dart';
import 'package:checkbook/features/parties/presentation/party_providers.dart';
import 'package:dio/dio.dart';
import 'package:flutter_riverpod/flutter_riverpod.dart';
import 'package:flutter_test/flutter_test.dart';
import 'package:material_ui/material_ui.dart';

void main() {
  group('Sprint 2A Models & Error Helper', () {
    test('PartyDto & PartyCreateDto serialize and deserialize cleanly', () {
      final dto = PartyDto.fromJson({
        'id': 11,
        'companyId': 1,
        'accountId': 22,
        'partyName': 'Patel Agro',
        'partyType': 'Customer',
        'mobileNo': '9876543210',
        'gstin': '24AABCP1234F1Z5',
        'registrationType': 1,
        'creditDays': 30,
        'openingBalance': 12500.5,
      });

      expect(dto.id, 11);
      expect(dto.partyName, 'Patel Agro');
      expect(dto.partyType, 'Customer');
      expect(dto.gstin, '24AABCP1234F1Z5');
      expect(dto.creditDays, 30);
      expect(dto.openingBalance, 12500.5);

      const createDto = PartyCreateDto(
        partyName: 'Patel Agro',
        partyType: 'Customer',
        gstin: '24AABCP1234F1Z5',
        stateCode: '24',
        mobileNo: '9876543210',
        creditDays: 30,
        openingBalance: 12500.5,
      );
      final json = createDto.toJson();
      expect(json['partyName'], 'Patel Agro');
      expect(json['stateCode'], '24');
      expect(json['creditDays'], 30);
    });

    test('ProductDto, WarehouseDto, ExpiringStockDto parse cleanly', () {
      final prod = ProductDto.fromJson({
        'id': 5,
        'productCode': 'OIL-5L',
        'productName': 'Groundnut Oil 5L',
        'unit': 'TIN',
        'purchasePrice': 820.0,
        'salePrice': 950.0,
        'gstPercent': 5.0,
        'currentStock': 40.0,
        'reorderLevel': 10.0,
        'isActive': true,
        'isStockItem': true,
        'hsnCode': '1508',
      });
      expect(prod.productCode, 'OIL-5L');
      expect(prod.gstPercent, 5.0);
      expect(prod.hsnCode, '1508');

      final wh = WarehouseDto.fromJson({
        'id': 2,
        'warehouseCode': 'WH-MAIN',
        'warehouseName': 'Main Godown',
        'isActive': true,
      });
      expect(wh.warehouseCode, 'WH-MAIN');
      expect(wh.warehouseName, 'Main Godown');

      final exp = ExpiringStockDto.fromJson({
        'productId': 5,
        'productName': 'Groundnut Oil 5L',
        'batchNo': 'B-2026',
        'expiryDate': '2026-12-15T00:00:00Z',
        'remainingQty': 12.0,
        'daysLeft': 15,
        'status': 'Expiring Soon',
      });
      expect(exp.batchNo, 'B-2026');
      expect(exp.daysLeft, 15);
      expect(exp.remainingQty, 12.0);
    });

    test('toApiException extracts user-friendly message from DioException', () {
      final dioErr = DioException(
        requestOptions: RequestOptions(path: '/api/ai/drafts/1/approve'),
        response: Response(
          requestOptions: RequestOptions(path: '/api/ai/drafts/1/approve'),
          statusCode: 400,
          data: {'message': 'PartyId is required before posting.'},
        ),
      );
      final apiEx = toApiException(dioErr);
      expect(apiEx.toString(), 'PartyId is required before posting.');
    });
  });

  group('Sprint 2A Widget Tests', () {
    testWidgets('PartyMasterScreen filters Customers vs Suppliers',
        (tester) async {
      final sampleParties = [
        const PartyDto(
          id: 1,
          accountId: 10,
          partyName: 'Alpha Customer',
          partyType: 'Customer',
          mobileNo: '9999900001',
          gstin: '24AAAAA0000A1Z5',
          registrationType: 1,
          creditDays: 15,
          openingBalance: 5000,
        ),
        const PartyDto(
          id: 2,
          accountId: 11,
          partyName: 'Beta Supplier',
          partyType: 'Supplier',
          mobileNo: '9999900002',
          gstin: '24BBBBB0000B1Z5',
          registrationType: 1,
          creditDays: 30,
          openingBalance: 8000,
        ),
      ];

      await tester.pumpWidget(
        ProviderScope(
          overrides: [
            partiesListProvider.overrideWith((ref) async => sampleParties),
          ],
          child: MaterialApp(
            theme: AppTheme.lightTheme,
            home: const Scaffold(
              body: PartyMasterScreen(isSupplier: false),
            ),
          ),
        ),
      );
      await tester.pumpAndSettle();

      expect(find.text('Customers'), findsOneWidget);
      expect(find.text('Alpha Customer'), findsOneWidget);
      expect(find.text('Beta Supplier'), findsNothing);
    });

    testWidgets('InventoryScreen renders Products & Warehouses tabs cleanly',
        (tester) async {
      await tester.pumpWidget(
        ProviderScope(
          overrides: [
            productsListProvider.overrideWith((ref) async => [
                  const ProductDto(
                    id: 1,
                    productCode: 'P-101',
                    productName: 'Cotton Seed Cake',
                    category: 'Feed',
                    unit: 'BAG',
                    purchasePrice: 1100,
                    salePrice: 1250,
                    gstPercent: 5,
                    currentStock: 80,
                    reorderLevel: 20,
                    isActive: true,
                    isStockItem: true,
                    hsnCode: '2306',
                    barcode: '',
                    description: '',
                  ),
                ]),
            warehousesListProvider.overrideWith((ref) async => [
                  const WarehouseDto(
                    id: 1,
                    warehouseCode: 'WH-01',
                    warehouseName: 'Rajkot Depot',
                    isActive: true,
                  ),
                ]),
          ],
          child: MaterialApp(
            theme: AppTheme.lightTheme,
            home: const Scaffold(body: InventoryScreen()),
          ),
        ),
      );
      await tester.pumpAndSettle();

      expect(find.text('Cotton Seed Cake'), findsOneWidget);
      expect(find.text('P-101'), findsOneWidget);
      expect(find.text('Expiring Stock'), findsNothing);

      await tester.ensureVisible(find.text('Warehouses'));
      await tester.tap(find.text('Warehouses'));
      await tester.pumpAndSettle();
      expect(find.text('Rajkot Depot'), findsOneWidget);
    });

    testWidgets('AiInboxScreen shows amber note for AmbiguousReview drafts',
        (tester) async {
      final ambiguousDraft = AiDraftSuggestionDto(
        id: 99,
        sourceType: 1,
        targetType: 5,
        status: 1,
        sourceHash: 'hash99',
        sourcePreview: 'INR 5000 debited',
        summary: 'Ambiguous bank transaction ₹5,000.00',
        payloadJson: '{"amount":5000}',
        confidenceScore: 0.45,
        wasEdited: false,
        createdAt: DateTime(2026, 11, 30),
      );

      await tester.pumpWidget(
        ProviderScope(
          overrides: [
            aiDraftsProvider(1).overrideWith((ref) async => [ambiguousDraft]),
          ],
          child: MaterialApp(
            theme: AppTheme.lightTheme,
            home: const Scaffold(body: AiInboxScreen()),
          ),
        ),
      );
      await tester.pumpAndSettle();

      expect(
        find.text('Assign Party/Account via Edit Payload before posting'),
        findsOneWidget,
      );
    });
  });
}
