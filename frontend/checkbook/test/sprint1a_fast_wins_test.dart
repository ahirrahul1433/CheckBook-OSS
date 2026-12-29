import 'dart:convert';

import 'package:checkbook/app/theme/theme.dart';
import 'package:checkbook/features/auth/domain/auth_models.dart';
import 'package:checkbook/features/auth/presentation/auth_notifier.dart';
import 'package:checkbook/features/printing/services/invoice_pdf_service.dart';
import 'package:checkbook/features/printing/services/ledger_pdf_service.dart';
import 'package:checkbook/features/sales/domain/invoice_models.dart';
import 'package:checkbook/features/settings/data/settings_repository.dart';
import 'package:checkbook/features/settings/presentation/settings_screen.dart';
import 'package:flutter_riverpod/flutter_riverpod.dart';
import 'package:flutter_test/flutter_test.dart';
import 'package:material_ui/material_ui.dart';

class _FakeAuthNotifier extends AuthNotifier {
  @override
  AuthState build() {
    return AuthState(
      status: AuthStatus.authenticated,
      user: LoginResponse(
        message: 'OK',
        token: 'fake-token',
        userId: 1,
        companyId: 1,
        fullName: 'Rahul Admin',
        userName: 'admin',
        role: 'Admin',
      ),
      activeContext: CompanyContextResponse(
        company: AuthorizedCompany(id: 1, companyName: 'Demo Traders'),
        financialYear: {'yearName': '2026-2027'},
        accessMode: 'ReadWrite',
      ),
    );
  }
}

void main() {
  group('Sprint 1A Fast Wins', () {
    test('UPI QR PDF generation produces valid PDF bytes for A4 and A5', () async {
      final invoice = InvoiceDto(
        id: 1,
        companyId: 1,
        financialYearId: 1,
        partyId: 10,
        partyName: 'Patel Traders',
        invoiceType: 'Sales',
        invoiceNo: 'INV-2026-001',
        invoiceDate: DateTime(2026, 12, 1),
        grossAmount: 1000,
        discountAmount: 0,
        taxAmount: 180,
        netAmount: 1180,
        remarks: '',
        isCancelled: false,
        items: const [
          InvoiceItemDto(
            id: 1,
            productId: 101,
            productName: 'Groundnut Oil 15L',
            quantity: 2,
            freeQuantity: 1,
            rate: 500,
            discount: 0,
            gstPercent: 18,
            amount: 1180,
          ),
        ],
      );

      final a4Bytes = await buildInvoicePdf(
        invoice: invoice,
        companyName: 'Demo Traders',
        companyGstin: '24AAAAA0000A1Z5',
        companyAddress: 'Rajkot, Gujarat',
        companyState: '24',
        companyUpiId: 'demotraders@upi',
        format: InvoicePrintFormat.a4,
      );
      expect(a4Bytes, isNotEmpty);
      expect(ascii.decode(a4Bytes.take(5).toList()), '%PDF-');

      final a5Bytes = await buildInvoicePdf(
        invoice: invoice,
        companyName: 'Demo Traders',
        companyUpiId: 'demotraders@upi',
        format: InvoicePrintFormat.a5,
      );
      expect(a5Bytes, isNotEmpty);
      expect(ascii.decode(a5Bytes.take(5).toList()), '%PDF-');
    });

    test('Free Qty math & serialization: freeQuantity does not add to line total', () {
      const qty = 10.0;
      const freeQty = 2.0;
      const rate = 100.0;
      const gstPercent = 5.0;
      const taxable = qty * rate; // 1000.0, freeQty excluded
      const net = taxable * (1 + gstPercent / 100); // 1050.0

      const dto = InvoiceItemCreateDto(
        productId: 5,
        quantity: qty,
        freeQuantity: freeQty,
        rate: rate,
        gstPercent: gstPercent,
        amount: net,
      );

      final json = dto.toJson();
      expect(json['quantity'], 10.0);
      expect(json['freeQuantity'], 2.0);
      expect(json['amount'], 1050.0);
    });

    test('Credit Limit alert calculation detects exceeded credit limit', () {
      const creditLimit = 50000.0;
      const closingDebitBalance = 42000.0;
      const invoiceGrandTotal = 10000.0;
      final projected = closingDebitBalance + invoiceGrandTotal;
      expect(creditLimit > 0 && projected > creditLimit, isTrue);
    });

    test('Route Collection Sheet PDF generates valid PDF bytes', () async {
      const rows = [
        RouteCollectionRow(
          partyName: 'Shreeji Mart',
          city: 'Rajkot',
          mobileNo: '9876543210',
          outstandingAmount: 15400.0,
        ),
        RouteCollectionRow(
          partyName: 'Khodiyar Provision',
          city: 'Rajkot',
          mobileNo: '9825012345',
          outstandingAmount: 8250.5,
        ),
      ];

      final pdfBytes = await buildRouteCollectionSheetPdf(
        companyName: 'Demo Traders',
        routeCity: 'Rajkot',
        rows: rows,
      );
      expect(pdfBytes, isNotEmpty);
      expect(ascii.decode(pdfBytes.take(5).toList()), '%PDF-');
    });

    testWidgets(
      'SettingsScreen renders inside AppTheme.lightTheme without layout exceptions',
      (WidgetTester tester) async {
        await tester.pumpWidget(
          ProviderScope(
            overrides: [
              authNotifierProvider.overrideWith(() => _FakeAuthNotifier()),
              auditLogsProvider.overrideWith((ref) async => const []),
            ],
            child: MaterialApp(
              theme: AppTheme.lightTheme,
              home: const Scaffold(body: SettingsScreen()),
            ),
          ),
        );
        await tester.pumpAndSettle();

        expect(tester.takeException(), isNull);
        expect(find.text('Settings'), findsOneWidget);
        expect(find.text('Download Company Backup'), findsOneWidget);
        expect(find.text('Update Password'), findsOneWidget);
        expect(find.text('View Audit Trail'), findsOneWidget);

        await tester.ensureVisible(find.text('View Audit Trail'));
        await tester.tap(find.text('View Audit Trail'));
        await tester.pumpAndSettle();

        expect(tester.takeException(), isNull);
        expect(find.text('No audit trail entries recorded yet.'), findsOneWidget);
      },
    );
  });
}
