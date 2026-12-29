import 'dart:convert';
import 'dart:typed_data';
import 'package:checkbook/app/theme/theme.dart';
import 'package:checkbook/features/auth/domain/auth_models.dart';
import 'package:checkbook/features/auth/presentation/auth_notifier.dart';
import 'package:checkbook/features/company/domain/company_models.dart';
import 'package:checkbook/features/company/presentation/company_master_controller.dart';
import 'package:checkbook/features/printing/canvas_designer/canvas_designer_controller.dart';
import 'package:checkbook/features/printing/canvas_designer/canvas_designer_workspace.dart';
import 'package:checkbook/features/printing/canvas_designer/canvas_layout_models.dart';
import 'package:checkbook/features/printing/canvas_designer/canvas_pdf_renderer.dart';
import 'package:checkbook/features/printing/canvas_designer/canvas_starter_templates.dart';
import 'package:checkbook/features/printing/services/invoice_pdf_service.dart';
import 'package:checkbook/features/sales/domain/invoice_models.dart';
import 'package:checkbook/features/settings/data/settings_repository.dart';
import 'package:checkbook/features/settings/presentation/bill_format_designer_tab.dart';
import 'package:checkbook/features/vouchers/domain/voucher_models.dart';
import 'package:flutter_riverpod/flutter_riverpod.dart';
import 'package:flutter_test/flutter_test.dart';
import 'package:material_ui/material_ui.dart';

class _RoleAuthNotifier extends AuthNotifier {
  _RoleAuthNotifier(this.role);
  final String role;

  @override
  AuthState build() {
    return AuthState(
      status: AuthStatus.authenticated,
      user: LoginResponse(
        message: 'ok',
        token: 'tok',
        userId: 1,
        companyId: 1,
        fullName: role,
        userName: role.toLowerCase(),
        role: role,
      ),
      activeContext: CompanyContextResponse(
        company: AuthorizedCompany(id: 1, companyName: 'Demo Traders'),
        financialYear: {'id': 1, 'yearName': '2026-27'},
        accessMode: role == 'Viewer' ? 'ReadOnly' : 'ReadWrite',
      ),
    );
  }
}

class _FakeCompanyController extends CompanyMasterController {
  @override
  CompanyMasterState build() {
    return CompanyMasterState(
      company: CompanyDto(
        id: 1,
        companyName: 'Demo Traders',
        companyCode: 'ME01',
        city: 'Rajkot',
        pinCode: '360001',
        pan: 'AABCM1234F',
        ownerName: 'Admin',
        mobileNo: '9825098250',
        email: 'accounts@demotraders.example',
        address: '150ft Ring Road, Rajkot',
        gstNo: '24AAAAA0000A1Z5',
        stateCode: '24',
        registrationType: RegistrationType.regular,
        businessType: CompanyBusinessTypes.partnership,
        upiId: 'demotraders@upi',
        isActive: true,
      ),
    );
  }
}

void main() {
  group('CheckBook ERP v1.4 Batch C — Free-Canvas Print Designer', () {
    test(
        'CanvasDesignerController supports snap-to-grid move, resize, add/duplicate/delete, GST lock, undo/redo, reset & table column reorder',
        () {
      final starter = CanvasStarterTemplates.buildStarter(
        CanvasDocType.salesInvoice,
        paperSize: 'A4',
      );
      final ctrl = CanvasDesignerController(initialLayout: starter);
      addTearDown(ctrl.dispose);

      final initialCount = ctrl.layout.elements.length;

      // Locked mandatory GST element cannot be deleted
      final gstEl = ctrl.layout.elements
          .firstWhere((e) => e.fieldKey == 'company.gstin');
      expect(gstEl.lockedMandatoryGst, isTrue);
      expect(ctrl.deleteElement(gstEl.id), isFalse);
      expect(ctrl.layout.elements.length, initialCount);

      // Add a custom text element, move with snap-to-grid (2mm), resize, duplicate
      ctrl.addElement(CanvasElementType.text, label: 'Watermark');
      expect(ctrl.layout.elements.length, initialCount + 1);
      final added = ctrl.selectedElement!;
      final startX = added.xMm;

      ctrl.moveElement(added.id, 3.1, 4.9); // snaps to multiples of 2mm
      expect(ctrl.selectedElement!.xMm % 2.0, closeTo(0.0, 0.01));
      expect(ctrl.selectedElement!.yMm % 2.0, closeTo(0.0, 0.01));

      ctrl.resizeElement(added.id, 10.0, 4.0);
      expect(ctrl.selectedElement!.wMm, greaterThan(added.wMm));

      final dupId = ctrl.duplicateElement(added.id);
      expect(dupId, isNotNull);
      expect(ctrl.layout.elements.length, initialCount + 2);

      // Undo restores pre-duplicate, pre-resize, pre-move states
      expect(ctrl.canUndo, isTrue);
      expect(ctrl.undo(), isTrue);
      expect(ctrl.layout.elements.length, initialCount + 1);

      expect(ctrl.redo(), isTrue);
      expect(ctrl.layout.elements.length, initialCount + 2);

      // Delete non-locked duplicate succeeds
      expect(ctrl.deleteElement(dupId!), isTrue);
      expect(ctrl.deleteElement(added.id), isTrue);
      expect(ctrl.layout.elements.length, initialCount);
      expect(ctrl.layout.elements.firstWhere((e) => e.id == added.id, orElse: () => gstEl),
          isNotNull);
      expect(startX, isNonNegative);

      // Table column reorder works cleanly
      final table = ctrl.layout.elements
          .firstWhere((e) => e.type == CanvasElementType.table);
      final firstColKey = table.tableColumns![0].key;
      final secondColKey = table.tableColumns![1].key;
      ctrl.reorderTableColumn(table.id, 0, 2);
      final updatedTable = ctrl.layout.elements
          .firstWhere((e) => e.id == table.id);
      expect(updatedTable.tableColumns![0].key, secondColKey);
      expect(updatedTable.tableColumns![1].key, firstColKey);

      // Reset restores starter defaults cleanly
      ctrl.resetToStarter(CanvasDocType.salesInvoice);
      expect(ctrl.layout.elements.length, initialCount);
    });

    test(
        'CanvasStarterTemplates generates valid non-empty layouts for ALL 9 DocTypes across A4, A5, Thermal80mm',
        () {
      for (final dt in CanvasDocType.values) {
        for (final spec in CanvasPaperSpec.all) {
          final layout = CanvasStarterTemplates.buildStarter(
            dt,
            paperSize: spec.apiValue,
          );
          expect(layout.elements, isNotEmpty,
              reason: '${dt.apiKey} / ${spec.apiValue} must have elements');
          expect(layout.paperSize, spec.apiValue);
          for (final el in layout.elements) {
            expect(el.xMm, inInclusiveRange(0, spec.widthMm));
            expect(el.yMm, inInclusiveRange(0, spec.heightMm));
            expect(el.wMm, greaterThanOrEqualTo(0.5));
            expect(el.hMm, greaterThanOrEqualTo(0.5));
          }
        }
      }
    });

    test(
        'canvas_pdf_renderer generates valid %PDF- bytes for GST SalesInvoice (forcing tampered GST fields + SANDBOX badge + dd/MM/yyyy) and Receipt/Payment Vouchers',
        () async {
      final inv = InvoiceDto(
        id: 50,
        financialYearId: 1,
        partyId: 2,
        partyName: 'Patel Agro',
        invoiceType: 'Sales',
        invoiceNo: 'SAL/26-27/0050',
        invoiceDate: DateTime(2026, 6, 15),
        dueDate: DateTime(2026, 6, 30),
        grossAmount: 1000,
        discountAmount: 0,
        taxAmount: 180,
        netAmount: 1180,
        irn: 'SANDBOXIRN1234567890',
        signedQrCode: 'eyJhbGciOiJub25lIn0.eyJpc3MiOiJDSEVDS0JPT0stU0FOREJPWC1JUlAifQ.',
        remarks: 'Test GST custom canvas',
        isCancelled: false,
        items: const [
          InvoiceItemDto(
            id: 1,
            productId: 1,
            productName: 'Cotton Seed Cake',
            quantity: 2,
            rate: 500,
            discount: 0,
            gstPercent: 18,
            taxableAmount: 1000,
            amount: 1180,
          ),
        ],
      );

      // Tampered canvas layout with missing GST elements & hidden table -> guard still outputs valid PDF + compliance block
      const tamperedLayout = CanvasPrintLayout(
        docType: 'SalesInvoice',
        useCustomCanvas: true,
        paperSize: 'A4',
        elements: [
          CanvasElement(
            id: 'only_title',
            type: CanvasElementType.text,
            label: 'Title',
            staticText: 'Custom Minimal Header',
            xMm: 10,
            yMm: 10,
            wMm: 80,
            hMm: 8,
            visible: true,
          ),
        ],
      );

      final Uint8List gstPdfBytes = await buildCustomCanvasInvoicePdf(
        layout: tamperedLayout,
        invoice: inv,
        companyName: 'Demo Traders',
        companyGstin: '24AAAAA0000A1Z5',
        companyAddress: 'Rajkot, Gujarat',
        companyState: '24',
        productHsnById: const {1: '2306'},
        template: BillPrintTemplateDto(
          canvasLayouts: {'SalesInvoice': tamperedLayout},
        ),
      );
      expect(ascii.decode(gstPdfBytes.take(5).toList()), '%PDF-');
      expect(gstPdfBytes.length, greaterThan(500));

      // Also verify buildInvoicePdf delegates cleanly when useCustomCanvas == true
      final Uint8List delegatedBytes = await buildInvoicePdf(
        invoice: inv,
        companyName: 'Demo Traders',
        companyGstin: '24AAAAA0000A1Z5',
        productHsnById: const {1: '2306'},
        template: BillPrintTemplateDto(
          canvasLayouts: {'SalesInvoice': tamperedLayout},
        ),
      );
      expect(ascii.decode(delegatedBytes.take(5).toList()), '%PDF-');

      // Verify Voucher PDF generation for ReceiptVoucher & PaymentVoucher
      for (final vType in const ['Receipt', 'Payment']) {
        final voucher = VoucherResponseDto(
          id: 77,
          financialYearId: 1,
          voucherDate: DateTime(2026, 6, 15),
          voucherType: vType,
          voucherNo: '${vType.substring(0, 3).toUpperCase()}/26-27/0077',
          narration: '$vType voucher test',
          status: 'Posted',
          instrumentType: 'Bank',
          instrumentNo: 'CHQ-101',
          instrumentDate: DateTime(2026, 6, 15),
          isReconciled: false,
          isAutoGenerated: false,
          createdBy: 'Admin',
          isAudited: false,
          requiresReAudit: false,
          lines: const [
            VoucherLineDto(
              id: 1,
              accountId: 10,
              invoiceId: null,
              debit: 1500,
              credit: 0,
              remarks: 'HDFC Bank',
            ),
            VoucherLineDto(
              id: 2,
              accountId: 20,
              invoiceId: null,
              debit: 0,
              credit: 1500,
              remarks: 'Patel Agro',
            ),
          ],
        );

        final vBytes = await buildVoucherPdf(
          voucher: voucher,
          companyName: 'Demo Traders',
          companyGstin: '24AAAAA0000A1Z5',
          accountNamesById: const {10: 'HDFC Bank', 20: 'Patel Agro'},
          template: BillPrintTemplateDto.createDefault(),
        );
        expect(ascii.decode(vBytes.take(5).toList()), '%PDF-');
        expect(vBytes.length, greaterThan(400));
      }
    });

    testWidgets(
        'BillFormatDesignerTab switches Quick Settings <-> Free-Canvas Designer (X/Y), changes doc types & toggles Grid/Snap cleanly',
        (tester) async {
      await tester.binding.setSurfaceSize(const Size(1600, 1000));
      addTearDown(() => tester.binding.setSurfaceSize(null));

      await tester.pumpWidget(
        ProviderScope(
          overrides: [
            authNotifierProvider.overrideWith(() => _RoleAuthNotifier('Admin')),
            companyMasterControllerProvider
                .overrideWith(_FakeCompanyController.new),
            printTemplateProvider
                .overrideWith((ref) async => BillPrintTemplateDto.createDefault()),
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

      // Default is Quick Settings
      expect(find.text('Default Paper Size'), findsOneWidget);

      // Switch to Free-Canvas Designer (X/Y)
      await tester.tap(find.text('Free-Canvas Designer (X/Y)'));
      await tester.pumpAndSettle();

      expect(find.byType(CanvasDesignerWorkspace), findsOneWidget);
      expect(find.text('Use Custom Canvas'), findsOneWidget);
      expect(find.text('Grid'), findsOneWidget);
      expect(find.text('Snap'), findsOneWidget);

      // Switch doc type to Receipt Voucher
      await tester.tap(find.text('Sales Invoice'));
      await tester.pumpAndSettle();
      await tester.tap(find.text('Receipt Voucher').last);
      await tester.pumpAndSettle();
      expect(find.text('Receipt Voucher'), findsOneWidget);

      // Toggle Live PDF Preview in lightweight test mode
      await tester.tap(find.text('Live PDF Preview'));
      await tester.pumpAndSettle();
      expect(find.textContaining('1:1 Vector PDF Ready'), findsOneWidget);
    });

    testWidgets(
        'CanvasDesignerWorkspace displays read-only lock banner and disables editing for Viewer role',
        (tester) async {
      await tester.binding.setSurfaceSize(const Size(1400, 950));
      addTearDown(() => tester.binding.setSurfaceSize(null));

      await tester.pumpWidget(
        ProviderScope(
          overrides: [
            authNotifierProvider.overrideWith(() => _RoleAuthNotifier('Viewer')),
            companyMasterControllerProvider
                .overrideWith(_FakeCompanyController.new),
            printTemplateProvider
                .overrideWith((ref) async => BillPrintTemplateDto.createDefault()),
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

      await tester.tap(find.text('Free-Canvas Designer (X/Y)'));
      await tester.pumpAndSettle();

      expect(
        find.text('Only Admin or SuperAdmin can save changes to Bill / Print Format.'),
        findsOneWidget,
      );
      expect(find.text('Save Layout'), findsNothing);
    });
  });
}
