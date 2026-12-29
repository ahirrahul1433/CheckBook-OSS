import 'dart:typed_data';
import 'package:checkbook/app/theme/theme.dart';
import 'package:checkbook/features/import/data/import_repository.dart';
import 'package:checkbook/features/import/domain/import_models.dart';
import 'package:checkbook/features/import/domain/purchase_import_models.dart';
import 'package:checkbook/features/import/domain/voucher_import_models.dart';
import 'package:checkbook/features/import/presentation/bulk_import_dialog.dart';
import 'package:checkbook/features/inventory/presentation/inventory_providers.dart';
import 'package:checkbook/features/inventory/presentation/inventory_screen.dart';
import 'package:checkbook/features/parties/presentation/party_master_screen.dart';
import 'package:checkbook/features/parties/presentation/party_providers.dart';
import 'package:flutter_riverpod/flutter_riverpod.dart';
import 'package:flutter_test/flutter_test.dart';
import 'package:material_ui/material_ui.dart';

class _CommitCall {
  _CommitCall(this.entityType, this.rows, this.openingAsOnDate);
  final String entityType;
  final List<BulkImportRowDto> rows;
  final DateTime? openingAsOnDate;
}

class _FakeImportRepository implements ImportRepository {
  final List<_CommitCall> calls = [];

  @override
  Future<BulkImportCommitResponseDto> commitRows({
    required String entityType,
    required List<BulkImportRowDto> rows,
    DateTime? openingAsOnDate,
    DateTime? openingDate,
    bool atomicAllOrNothing = false,
    bool migrationMode = false,
    String? fileName,
    String? fileHash,
    String? idempotencyKey,
  }) async {
    calls.add(_CommitCall(entityType, List<BulkImportRowDto>.from(rows), openingAsOnDate));
    return BulkImportCommitResponseDto(
      importedCount: rows.length,
      skippedCount: 0,
      errors: const [],
    );
  }

  @override
  Future<BulkImportParseResponseDto> parseFile({
    required String entityType,
    required Uint8List bytes,
    required String fileName,
  }) =>
      throw UnimplementedError();

  @override
  Future<PurchaseBillBulkParseResponseDto> parsePurchaseBills({
    required Uint8List bytes,
    required String fileName,
    bool isPurchase = true,
  }) =>
      throw UnimplementedError();

  @override
  Future<PurchaseBillBulkCommitResponseDto> commitPurchaseBills({
    required bool autoCreateMissingMasters,
    required List<PurchaseBillImportDto> bills,
    bool isPurchase = true,
    bool allowNegativeStock = false,
  }) =>
      throw UnimplementedError();

  @override
  Future<XmlMigrationPreviewDto> parseXmlMigration({
    required String fileName,
    required Uint8List bytes,
  }) =>
      throw UnimplementedError();

  @override
  Future<XmlMigrationCommitResultDto> commitXmlMigration({
    required String fileName,
    Uint8List? bytes,
    XmlMigrationPreviewDto? editedPreview,
  }) =>
      throw UnimplementedError();

  @override
  Future<VoucherBulkParseResponseDto> parseVouchers({
    required Uint8List bytes,
    required String fileName,
    int? financialYearId,
  }) =>
      throw UnimplementedError();

  @override
  Future<VoucherBulkCommitResponseDto> commitVouchers({
    required List<VoucherBulkImportRowDto> rows,
    bool autoPost = true,
    bool skipDuplicates = true,
    int? financialYearId,
    String? fileName,
    String? fileHash,
  }) =>
      throw UnimplementedError();
}

void main() {
  group('Bulk Import Models', () {
    test('BulkImportParseResponseDto auto-unchecks duplicates and invalid rows',
        () {
      final parsed = BulkImportParseResponseDto.fromJson({
        'entityType': 'Product',
        'sourceFormat': 'XLSX',
        'rows': [
          {
            'rowNumber': 2,
            'productName': 'Groundnut Oil 5L',
            'productCode': 'OIL-5L',
            'gstPercent': 5,
            'purchasePrice': 800,
            'salePrice': 950,
            'isDuplicate': false,
            'validationErrors': [],
          },
          {
            'rowNumber': 3,
            'productName': 'Existing Oil',
            'productCode': 'EX-1',
            'isDuplicate': true,
            'duplicateReason': 'Duplicate Product Name',
            'validationErrors': [],
          },
          {
            'rowNumber': 4,
            'productName': '',
            'isDuplicate': false,
            'validationErrors': ['Product Name is required.'],
          },
        ],
      });

      expect(parsed.rows.length, 3);
      expect(parsed.rows[0].selected, isTrue);
      expect(parsed.rows[0].statusLabel, 'Ready');
      expect(parsed.rows[1].selected, isFalse);
      expect(parsed.rows[1].statusLabel, 'Duplicate');
      expect(parsed.rows[2].selected, isFalse);
      expect(parsed.rows[2].statusLabel, 'Invalid');

      final commit = BulkImportCommitResponseDto.fromJson({
        'importedCount': 1,
        'skippedCount': 0,
        'errors': [],
      });
      expect(commit.importedCount, 1);
    });
  });

  group('Bulk Import UI', () {
    testWidgets(
        'PartyMasterScreen and InventoryScreen open BulkImportDialog cleanly',
        (tester) async {
      await tester.pumpWidget(
        ProviderScope(
          overrides: [
            partiesListProvider.overrideWith((ref) async => []),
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

      expect(find.text('Import (Excel / PDF / Photo)'), findsOneWidget);
      await tester.tap(find.text('Import (Excel / PDF / Photo)'));
      await tester.pumpAndSettle();

      expect(find.text('Smart Bulk Import — Customers'), findsOneWidget);
      expect(find.byIcon(Icons.close), findsOneWidget);
      await tester.tap(find.byIcon(Icons.close));
      await tester.pumpAndSettle();
    });

    testWidgets('InventoryScreen shows Import (Excel / PDF / Photo) button',
        (tester) async {
      await tester.pumpWidget(
        ProviderScope(
          overrides: [
            productsListProvider.overrideWith((ref) async => []),
          ],
          child: MaterialApp(
            theme: AppTheme.lightTheme,
            home: const Scaffold(body: InventoryScreen()),
          ),
        ),
      );
      await tester.pumpAndSettle();

      expect(find.text('Import (Excel / PDF / Photo)'), findsOneWidget);
    });

    testWidgets(
        'BulkImportDialog commits 60 selected rows in 3 chunks (25, 25, 10) and passes openingAsOnDate',
        (tester) async {
      tester.view.physicalSize = const Size(1400, 900);
      tester.view.devicePixelRatio = 1.0;
      addTearDown(tester.view.resetPhysicalSize);

      final fakeRepo = _FakeImportRepository();
      final rows = List<BulkImportRowDto>.generate(
        60,
        (i) => BulkImportRowDto(
          rowNumber: i + 1,
          partyName: 'Customer ${i + 1}',
          openingBalance: 1000,
          selected: true,
        ),
      );

      await tester.pumpWidget(
        ProviderScope(
          overrides: [
            partiesListProvider.overrideWith((ref) async => []),
            importRepositoryProvider.overrideWithValue(fakeRepo),
          ],
          child: MaterialApp(
            theme: AppTheme.lightTheme,
            home: Scaffold(
              body: BulkImportDialog(
                entityType: 'Customer',
                initialParsed: BulkImportParseResponseDto(
                  entityType: 'Customer',
                  sourceFormat: 'CSV',
                  rows: rows,
                ),
              ),
            ),
          ),
        ),
      );
      await tester.pumpAndSettle();

      // Enter Opening As on Date in the header SmartDateField
      final dateField = find.descendant(
        of: find.byKey(const Key('bulk_import_as_on_date')),
        matching: find.byType(TextFormField),
      );
      await tester.enterText(dateField, '15/06/2026');
      await tester.pump();

      await tester.tap(find.text('Import Selected (60)'));
      await tester.pumpAndSettle();

      expect(fakeRepo.calls.length, 3);
      expect(fakeRepo.calls.map((c) => c.rows.length).toList(), [25, 25, 10]);
      for (final call in fakeRepo.calls) {
        expect(call.entityType, 'Customer');
        expect(call.openingAsOnDate, DateTime(2026, 6, 15));
      }
    });
  });
}
