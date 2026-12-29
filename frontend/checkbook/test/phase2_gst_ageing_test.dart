import 'package:checkbook/app/theme/theme.dart';
import 'package:checkbook/features/auth/domain/auth_models.dart';
import 'package:checkbook/features/auth/presentation/auth_notifier.dart';
import 'package:checkbook/features/company/domain/company_models.dart';
import 'package:checkbook/features/company/presentation/company_master_controller.dart';
import 'package:checkbook/features/parties/presentation/party_providers.dart';
import 'package:checkbook/features/printing/services/ageing_pdf_service.dart';
import 'package:checkbook/features/reports/domain/report_models.dart';
import 'package:checkbook/features/reports/presentation/report_providers.dart';
import 'package:checkbook/features/reports/presentation/reports_screen.dart';
import 'package:flutter_riverpod/flutter_riverpod.dart';
import 'package:flutter_test/flutter_test.dart';
import 'package:material_ui/material_ui.dart';

class _FakeAuthNotifier extends AuthNotifier {
  @override
  AuthState build() {
    return AuthState(
      status: AuthStatus.authenticated,
      user: LoginResponse(
        message: 'ok',
        token: 'tok',
        userId: 1,
        companyId: 1,
        fullName: 'Admin',
        userName: 'admin',
        role: 'SuperAdmin',
      ),
      activeContext: CompanyContextResponse(
        company: AuthorizedCompany(id: 1, companyName: 'Demo Traders'),
        financialYear: {'id': 1, 'yearName': '2026-27'},
        accessMode: 'ReadWrite',
      ),
    );
  }
}

class _FakeCompanyMasterNotifier extends CompanyMasterController {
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
        mobileNo: '9876543210',
        email: 'admin@demotraders.example',
        address: '150ft Ring Road',
        gstNo: '24AAAAA0000A1Z5',
        stateCode: '24',
        upiId: 'demotraders@upi',
        registrationType: RegistrationType.regular,
        isActive: true,
      ),
    );
  }
}

OutstandingAgeingReportDto _sampleAgeing() {
  return OutstandingAgeingReportDto.fromJson({
    'asOfDate': '2026-12-03T00:00:00Z',
    'type': 'Customer',
    'totalOutstanding': 6500,
    'total0To30': 1000,
    'total31To60': 1500,
    'total61To90': 1800,
    'total90Plus': 2200,
    'availableAreas': ['West Zone', 'East Zone'],
    'parties': [
      {
        'partyId': 11,
        'partyName': 'West Kirana Mart',
        'area': 'West Zone',
        'mobileNo': '9876543210',
        'bucket0To30': 1000,
        'bucket31To60': 1500,
        'bucket61To90': 1800,
        'bucket90Plus': 2200,
        'totalOutstanding': 6500,
        'oldestBillDays': 105,
        'bills': [
          {
            'invoiceId': 201,
            'invoiceNo': 'INV-201',
            'invoiceDate': '2026-08-20T00:00:00Z',
            'totalAmount': 2200,
            'allocatedAmount': 0,
            'outstandingAmount': 2200,
            'ageDays': 105,
            'bucket': '90+',
          },
          {
            'invoiceId': 202,
            'invoiceNo': 'INV-202',
            'invoiceDate': '2026-11-25T00:00:00Z',
            'totalAmount': 1000,
            'allocatedAmount': 0,
            'outstandingAmount': 1000,
            'ageDays': 8,
            'bucket': '0-30',
          },
        ],
      },
    ],
  });
}

void main() {
  test('OutstandingAgeingReportDto parses buckets, areas, and bill rows cleanly',
      () {
    final report = _sampleAgeing();
    expect(report.type, 'Customer');
    expect(report.totalOutstanding, 6500);
    expect(report.total0To30, 1000);
    expect(report.total31To60, 1500);
    expect(report.total61To90, 1800);
    expect(report.total90Plus, 2200);
    expect(report.availableAreas, ['West Zone', 'East Zone']);
    expect(report.parties, hasLength(1));
    expect(report.parties.first.bills, hasLength(2));
    expect(report.parties.first.bills.first.bucket, '90+');
    expect(report.parties.first.bills.first.ageDays, 105);
  });

  test('buildAgeingPdf generates valid non-empty A4 landscape PDF', () async {
    final bytes = await buildAgeingPdf(
      companyName: 'Demo Traders',
      report: _sampleAgeing(),
      areaLabel: 'West Zone',
    );
    expect(bytes.length, greaterThan(1000));
    expect(String.fromCharCodes(bytes.take(4)), '%PDF');
  });

  testWidgets('GST tab displays Export JSON, Export Excel, GSTR-1, GSTR-3B & CDNR',
      (tester) async {
    tester.view.physicalSize = const Size(1440, 960);
    tester.view.devicePixelRatio = 1.0;
    addTearDown(tester.view.reset);

    await tester.pumpWidget(
      ProviderScope(
        overrides: [
          authNotifierProvider.overrideWith(() => _FakeAuthNotifier()),
          companyMasterControllerProvider
              .overrideWith(() => _FakeCompanyMasterNotifier()),
          gstr1SummaryProvider.overrideWith(
            (ref, period) async => const Gstr1SummaryDto(
              invoiceCount: 3,
              totalTaxableValue: 10000,
              totalCGST: 900,
              totalSGST: 900,
              totalIGST: 0,
            ),
          ),
          gstr3bSummaryProvider.overrideWith(
            (ref, period) async => const Gstr3bSummaryDto(
              outwardTaxableValue: 9500,
              outwardCGST: 855,
              outwardSGST: 855,
              outwardIGST: 0,
              eligibleItcCGST: 300,
              eligibleItcSGST: 300,
              eligibleItcIGST: 0,
            ),
          ),
          cdnrReportProvider.overrideWith(
            (ref, period) async => const [
              CdnrReportDto(
                noteNo: 'CN-001',
                originalInvoiceNo: 'INV-001',
                noteType: 'Credit Note',
                noteReason: 'Damaged items',
                taxableValue: 500,
                cgstAmount: 45,
                sgstAmount: 45,
                igstAmount: 0,
              ),
            ],
          ),
        ],
        child: MaterialApp(
          theme: AppTheme.lightTheme,
          home: const Scaffold(body: ReportsScreen(initialTab: 3)),
        ),
      ),
    );
    await tester.pumpAndSettle();

    expect(find.text('Export GSTR-1 JSON'), findsOneWidget);
    expect(find.text('Export GST Excel'), findsOneWidget);
    expect(find.text('GSTR-1 Summary (Outward Supplies)'), findsOneWidget);
    expect(
        find.text('GSTR-3B Summary (Outward & Eligible ITC)'), findsOneWidget);
    expect(find.text('CDNR Summary (Credit / Debit Notes)'), findsOneWidget);
    expect(find.text('CN-001'), findsOneWidget);
  });

  testWidgets(
      'Outstanding Bill-by-Bill Ageing renders 4 bucket KPI cards and expands bill rows',
      (tester) async {
    tester.view.physicalSize = const Size(1440, 960);
    tester.view.devicePixelRatio = 1.0;
    addTearDown(tester.view.reset);

    final sample = _sampleAgeing();
    await tester.pumpWidget(
      ProviderScope(
        overrides: [
          authNotifierProvider.overrideWith(() => _FakeAuthNotifier()),
          companyMasterControllerProvider
              .overrideWith(() => _FakeCompanyMasterNotifier()),
          customerOutstandingProvider.overrideWith((ref) async => const []),
          supplierOutstandingProvider.overrideWith((ref) async => const []),
          partiesListProvider.overrideWith((ref) async => const []),
          outstandingAgeingProvider.overrideWith((ref, filter) async => sample),
        ],
        child: MaterialApp(
          theme: AppTheme.lightTheme,
          home: const Scaffold(body: ReportsScreen(initialTab: 2)),
        ),
      ),
    );
    await tester.pumpAndSettle();

    await tester.tap(find.text('Bill-by-Bill Ageing'));
    await tester.pumpAndSettle();

    expect(find.text('0–30 Days'), findsOneWidget);
    expect(find.text('31–60 Days'), findsOneWidget);
    expect(find.text('61–90 Days'), findsOneWidget);
    expect(find.text('90+ Days Overdue'), findsOneWidget);
    expect(find.text('Print Ageing PDF'), findsOneWidget);
    expect(find.text('West Kirana Mart'), findsOneWidget);

    // Expand the party row to inspect individual bill rows
    await tester.tap(find.text('West Kirana Mart'));
    await tester.pumpAndSettle();

    expect(find.text('INV-201'), findsOneWidget);
    expect(find.text('INV-202'), findsOneWidget);
    expect(find.text('90+ Days'), findsOneWidget);
  });
}
