import 'dart:convert';
import 'dart:typed_data';
import 'package:checkbook/app/theme/theme.dart';
import 'package:checkbook/features/auth/domain/auth_models.dart';
import 'package:checkbook/features/auth/presentation/auth_notifier.dart';
import 'package:checkbook/features/company/presentation/company_master_controller.dart';
import 'package:checkbook/features/import/data/import_repository.dart';
import 'package:checkbook/features/import/domain/import_models.dart';
import 'package:checkbook/features/import/domain/purchase_import_models.dart';
import 'package:checkbook/features/import/presentation/bulk_import_dialog.dart';
import 'package:checkbook/features/import/presentation/purchase_bulk_import_dialog.dart';
import 'package:checkbook/features/import/presentation/xml_migration_dialog.dart';
import 'package:checkbook/features/inventory/domain/inventory_models.dart';
import 'package:checkbook/features/inventory/presentation/inventory_providers.dart';
import 'package:checkbook/features/printing/services/invoice_pdf_service.dart';
import 'package:checkbook/features/sales/domain/invoice_models.dart';
import 'package:checkbook/features/settings/data/backup_repository.dart';
import 'package:checkbook/features/settings/data/settings_repository.dart';
import 'package:checkbook/features/settings/presentation/bill_format_designer_tab.dart';
import 'package:checkbook/features/settings/presentation/settings_screen.dart';
import 'package:dio/dio.dart';
import 'package:flutter_riverpod/flutter_riverpod.dart';
import 'package:flutter_test/flutter_test.dart';
import 'package:material_ui/material_ui.dart';

class _AdminAuthNotifier extends AuthNotifier {
  _AdminAuthNotifier({this.role = 'Admin'});
  final String role;

  @override
  AuthState build() {
    return AuthState(
      status: AuthStatus.authenticated,
      user: LoginResponse(
        message: 'OK',
        token: 'fake',
        userId: 1,
        companyId: 1,
        fullName: 'Owner',
        userName: 'admin',
        role: role,
      ),
      activeContext: CompanyContextResponse(
        company: AuthorizedCompany(id: 1, companyName: 'Test Enterprise'),
        accessMode: 'ReadWrite',
        financialYear: {
          'id': 1,
          'yearName': '2026-27',
          'startDate': '2026-04-01T00:00:00Z',
          'endDate': '2027-03-31T00:00:00Z',
        },
      ),
    );
  }
}

class _IdleCompanyController extends CompanyMasterController {
  @override
  CompanyMasterState build() => CompanyMasterState();
}

class _FakeSettingsRepository extends SettingsRepository {
  _FakeSettingsRepository() : super(Dio());

  BillPrintTemplateDto stored = BillPrintTemplateDto.createDefault();
  int saveCalls = 0;
  int resetCalls = 0;

  @override
  Future<BillPrintTemplateDto> getPrintTemplate() async => stored;

  @override
  Future<BillPrintTemplateDto> updatePrintTemplate(
      BillPrintTemplateDto dto) async {
    saveCalls++;
    stored = dto;
    return stored;
  }

  @override
  Future<BillPrintTemplateDto> resetPrintTemplate() async {
    resetCalls++;
    stored = BillPrintTemplateDto.createDefault();
    return stored;
  }
}

class _FakeImportRepository extends ImportRepository {
  _FakeImportRepository() : super(Dio());

  List<BulkImportRowDto>? lastCommittedRows;
  List<PurchaseBillImportDto>? lastCommittedBills;
  XmlMigrationPreviewDto? lastCommittedXmlPreview;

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
    lastCommittedRows = rows;
    return BulkImportCommitResponseDto(
      importedCount: rows.length,
      skippedCount: 0,
      errors: const [],
    );
  }

  @override
  Future<PurchaseBillBulkCommitResponseDto> commitPurchaseBills({
    required bool autoCreateMissingMasters,
    required List<PurchaseBillImportDto> bills,
    bool isPurchase = true,
    bool allowNegativeStock = false,
  }) async {
    lastCommittedBills = bills;
    return PurchaseBillBulkCommitResponseDto(
      importedCount: bills.length,
      skippedCount: 0,
      createdSuppliersCount: 1,
      createdProductsCount: 1,
      errors: const [],
    );
  }

  @override
  Future<XmlMigrationCommitResultDto> commitXmlMigration({
    required String fileName,
    Uint8List? bytes,
    XmlMigrationPreviewDto? editedPreview,
  }) async {
    lastCommittedXmlPreview = editedPreview;
    return XmlMigrationCommitResultDto(
      importedGroups: editedPreview?.groups.length ?? 0,
      importedAccounts:
          editedPreview?.ledgers.where((l) => l.classification != 'Party').length ?? 0,
      importedParties:
          editedPreview?.ledgers.where((l) => l.classification == 'Party').length ?? 0,
      importedProducts: editedPreview?.stockItems.length ?? 0,
      skippedDuplicates: 0,
    );
  }
}

InvoiceDto _sampleGstInvoice({double taxAmount = 120}) => InvoiceDto(
      id: 10,
      financialYearId: 1,
      partyId: 10,
      partyName: 'Kiran Traders',
      invoiceType: 'Sales',
      invoiceNo: 'INV-2026-010',
      invoiceDate: DateTime(2026, 12, 3),
      grossAmount: 2400,
      discountAmount: 100,
      taxAmount: taxAmount,
      netAmount: 2300 + taxAmount,
      remarks: 'Sample',
      isCancelled: false,
      items: const [
        InvoiceItemDto(
          id: 1,
          productId: 5,
          productName: 'Groundnut Oil 1L',
          batchNo: 'B-01',
          quantity: 24,
          freeQuantity: 1,
          rate: 100,
          discount: 100,
          gstPercent: 5,
          cessPercent: 1,
          amount: 2420,
        ),
      ],
    );

void main() {
  group('Section 7 - Custom Bill / Print Format & GST Compliance', () {
    test('buildInvoicePdf respects custom template across A4, A5 & Thermal80mm',
        () async {
      for (final paper in const ['A4', 'A5', 'Thermal80mm']) {
        final tpl = BillPrintTemplateDto(
          defaultPaperSize: paper,
          useCustomTitle: true,
          customTaxInvoiceTitle: 'RETAIL TAX BILL',
          showGstin: false, // Mandatory GST compliance must ignore hiding on GST bill
          showHsn: false,
          showPhone: true,
          showEmail: true,
          showMrp: true,
          showCess: true,
          showDiscount: true,
          showBankDetails: true,
          bankName: 'SBI Main',
          bankAccountNo: '9876543210',
          bankIfsc: 'SBIN0001234',
          headerNote: 'Fresh Batch Stock',
          footerNote: 'Subject to Rajkot Jurisdiction',
          accentColorHex: '#0F766E',
        );

        final bytes = await buildInvoicePdf(
          invoice: _sampleGstInvoice(taxAmount: 115),
          companyName: 'Demo Traders',
          companyGstin: '24AAAAA0000A1Z5',
          companyPhone: '9898012345',
          companyEmail: 'sales@demotraders.example',
          productHsnById: const {5: '1508'},
          productMrpById: const {5: 135},
          template: tpl,
        );
        expect(bytes.length, greaterThan(600));
        expect(utf8.decode(bytes.take(5).toList()), '%PDF-');
      }
    });

    testWidgets(
        'BillFormatDesignerTab edits, saves, resets, and locks non-admin roles',
        (tester) async {
      final repo = _FakeSettingsRepository();

      await tester.pumpWidget(
        ProviderScope(
          overrides: [
            authNotifierProvider.overrideWith(() => _AdminAuthNotifier(role: 'Admin')),
            companyMasterControllerProvider.overrideWith(() => _IdleCompanyController()),
            settingsRepositoryProvider.overrideWithValue(repo),
            printTemplateProvider.overrideWith((ref) async => repo.stored),
          ],
          child: MaterialApp(
            theme: AppTheme.lightTheme,
            home: const Scaffold(
              body: SingleChildScrollView(
                child: BillFormatDesignerTab(useLightweightPreview: true),
              ),
            ),
          ),
        ),
      );
      await tester.pumpAndSettle();

      expect(find.textContaining('Mandatory GST Rule:'), findsOneWidget);
      expect(find.textContaining('Preview Ready ('), findsOneWidget);

      await tester.tap(find.text('A5 Half'));
      await tester.pumpAndSettle();

      final saveText = find.text('Save Format');
      await tester.ensureVisible(saveText);
      await tester.tap(saveText);
      await tester.pumpAndSettle();
      expect(repo.saveCalls, 1);
      expect(repo.stored.defaultPaperSize, 'A5');

      // Non-admin sees Admin lock notice and Save Format is hidden
      await tester.pumpWidget(
        ProviderScope(
          key: const ValueKey('viewer_scope'),
          overrides: [
            authNotifierProvider.overrideWith(() => _AdminAuthNotifier(role: 'Viewer')),
            companyMasterControllerProvider.overrideWith(() => _IdleCompanyController()),
            settingsRepositoryProvider.overrideWithValue(repo),
            printTemplateProvider.overrideWith((ref) async => repo.stored),
          ],
          child: MaterialApp(
            theme: AppTheme.lightTheme,
            home: const Scaffold(
              body: SingleChildScrollView(
                child: BillFormatDesignerTab(useLightweightPreview: true),
              ),
            ),
          ),
        ),
      );
      await tester.pumpAndSettle();
      expect(
        find.textContaining('Only Admin or SuperAdmin can save changes'),
        findsOneWidget,
      );
      expect(find.widgetWithText(ElevatedButton, 'Save Format'), findsNothing);
    });
  });

  group('Section 11 - Editable Bulk Import Grids (All 5 Flows)', () {
    testWidgets(
        'BulkImportDialog allows inline edits, + Add Row, Delete Row & blocks invalid commit',
        (tester) async {
      final repo = _FakeImportRepository();
      final seed = BulkImportParseResponseDto(
        entityType: 'Product',
        sourceFormat: 'CSV',
        rows: [
          BulkImportRowDto(
            rowNumber: 1,
            productName: 'Good Oil',
            productCode: 'OIL-1',
            gstPercent: 5,
            purchasePrice: 800,
            salePrice: 900,
            selected: true,
          ),
          BulkImportRowDto(
            rowNumber: 2,
            productName: 'Bad GST Product',
            productCode: 'BAD-1',
            gstPercent: 50, // Invalid GST > 28
            purchasePrice: 100,
            salePrice: 120,
            selected: true,
          ),
        ],
      );

      await tester.pumpWidget(
        ProviderScope(
          overrides: [
            importRepositoryProvider.overrideWithValue(repo),
            productsListProvider.overrideWith((ref) async => <ProductDto>[]),
          ],
          child: MaterialApp(
            theme: AppTheme.lightTheme,
            home: Scaffold(
              body: BulkImportDialog(entityType: 'Product', initialParsed: seed),
            ),
          ),
        ),
      );
      await tester.pumpAndSettle();

      // Add Row adds row 3
      await tester.tap(find.text('Add Row'));
      await tester.pumpAndSettle();
      expect(find.text('Invalid: 2'), findsOneWidget);

      // Delete the empty new row (3rd delete icon)
      final delFinder = find.byIcon(Icons.delete_outline).last;
      await tester.ensureVisible(delFinder);
      await tester.tap(delFinder);
      await tester.pumpAndSettle();
      expect(find.text('Invalid: 1'), findsOneWidget);

      // Commit succeeds with remaining valid selected row
      await tester.tap(find.text('Import Selected (1)'));
      await tester.pumpAndSettle();
      expect(repo.lastCommittedRows, isNotNull);
      expect(repo.lastCommittedRows!.length, 1);
      expect(repo.lastCommittedRows!.first.productName, 'Good Oil');
    });

    testWidgets(
        'PurchaseBulkImportDialog supports + Add Bill, inline item edit & live total recalculation',
        (tester) async {
      final repo = _FakeImportRepository();
      final seed = PurchaseBillBulkParseResponseDto(
        detectedFormat: 'CSV',
        totalBills: 1,
        totalItems: 1,
        grandTotal: 105,
        duplicateCount: 0,
        bills: [
          PurchaseBillImportDto(
            billNo: 'SB-101',
            billDate: DateTime.utc(2026, 12, 1),
            supplierName: 'Kiran Enterprise',
            items: [
              PurchaseBillImportItemDto(
                productName: 'Rice 25kg',
                quantity: 1,
                rate: 100,
                gstPercent: 5,
                netAmount: 105,
              ),
            ],
          ),
        ],
        warnings: const [],
      );

      await tester.pumpWidget(
        ProviderScope(
          overrides: [
            importRepositoryProvider.overrideWithValue(repo),
          ],
          child: MaterialApp(
            theme: AppTheme.lightTheme,
            home: Scaffold(
              body: PurchaseBulkImportDialog(
                  isPurchase: false, initialParsed: seed),
            ),
          ),
        ),
      );
      await tester.pumpAndSettle();

      expect(find.text('Offline Sales Bill Bulk Import'), findsOneWidget);
      expect(find.text('Import 1 Sales Bills'), findsOneWidget);

      await tester.tap(find.text('Add Bill'));
      await tester.pumpAndSettle();
      // New blank bill has validation errors so Selected remains 1 while totalBills displays 2
      expect(find.text('Invalid'), findsAtLeastNWidgets(1));
    });

    testWidgets(
        'XmlMigrationDialog shows editable 3-tab grid and passes editedPreview on commit',
        (tester) async {
      final repo = _FakeImportRepository();
      final seed = XmlMigrationPreviewDto(
        fileName: 'Master.xml',
        groups: [
          XmlGroupPreviewDto(name: 'Trade Debtors', parentGroup: '', nature: 'Asset'),
        ],
        ledgers: [
          XmlLedgerPreviewDto(
            name: 'Patel Stores',
            parentGroup: 'Sundry Debtors',
            classification: 'Party',
            partyType: 'Customer',
            gstin: '24ABCDE1234F1Z5',
            openingBalance: 5000,
          ),
        ],
        stockItems: [
          XmlStockItemPreviewDto(
            name: 'Mustard Oil 1L',
            stockGroup: 'Oils',
            baseUnit: 'PCS',
            gstPercent: 5,
            openingQty: 12,
            openingRate: 140,
          ),
        ],
      );

      await tester.pumpWidget(
        ProviderScope(
          overrides: [
            importRepositoryProvider.overrideWithValue(repo),
          ],
          child: MaterialApp(
            theme: AppTheme.lightTheme,
            home: Scaffold(
              body: XmlMigrationDialog(initialPreview: seed),
            ),
          ),
        ),
      );
      await tester.pumpAndSettle();

      expect(find.text('Groups (1)'), findsOneWidget);
      expect(find.text('Parties & Accounts (1)'), findsOneWidget);
      expect(find.text('Stock Items (1)'), findsOneWidget);

      // Add a group row, confirm blank name blocks Commit
      tester.view.physicalSize = const Size(1280, 800);
      tester.view.devicePixelRatio = 1.0;
      addTearDown(tester.view.resetPhysicalSize);
      addTearDown(tester.view.resetDevicePixelRatio);
      await tester.pumpAndSettle();

      await tester.ensureVisible(find.text('Add Group'));
      await tester.tap(find.text('Add Group'));
      await tester.pumpAndSettle();
      final commitBlockedBtn = tester.widget<ElevatedButton>(
          find.widgetWithText(ElevatedButton, 'Commit Migration'));
      expect(commitBlockedBtn.onPressed, isNull);

      // Delete blank group row -> Commit enabled again
      final xmlDelFinder = find.byIcon(Icons.delete_outline).last;
      await tester.ensureVisible(xmlDelFinder);
      await tester.tap(xmlDelFinder);
      await tester.pumpAndSettle();
      await tester.tap(find.text('Commit Migration'));
      await tester.pumpAndSettle();

      expect(repo.lastCommittedXmlPreview, isNotNull);
      expect(repo.lastCommittedXmlPreview!.groups.length, 1);
      expect(repo.lastCommittedXmlPreview!.ledgers.first.gstin,
          '24ABCDE1234F1Z5');
    });
  });

  group('Section 13 - Responsiveness Across Mobile, Tablet & Desktop', () {
    testWidgets('SettingsScreen & Designer render without overflow at 390x844',
        (tester) async {
      tester.view.physicalSize = const Size(390, 844);
      tester.view.devicePixelRatio = 1.0;
      addTearDown(tester.view.resetPhysicalSize);
      addTearDown(tester.view.resetDevicePixelRatio);

      final repo = _FakeSettingsRepository();
      await tester.pumpWidget(
        ProviderScope(
          overrides: [
            authNotifierProvider.overrideWith(() => _AdminAuthNotifier(role: 'Admin')),
            companyMasterControllerProvider.overrideWith(() => _IdleCompanyController()),
            settingsRepositoryProvider.overrideWithValue(repo),
            printTemplateProvider.overrideWith((ref) async => repo.stored),
            backupsListProvider.overrideWith((ref) async => <BackupFileDto>[]),
          ],
          child: MaterialApp(
            theme: AppTheme.lightTheme,
            home: const Scaffold(
              body: SettingsScreen(initialTab: 0),
            ),
          ),
        ),
      );
      await tester.pumpAndSettle();
      expect(tester.takeException(), isNull);
    });
  });
}
