import 'package:checkbook/features/auth/domain/auth_models.dart';
import 'package:checkbook/features/auth/presentation/auth_notifier.dart';
import 'package:checkbook/features/reports/domain/compliance_models.dart';
import 'package:checkbook/features/reports/presentation/ai_ca_hub_tab.dart';
import 'package:checkbook/features/reports/presentation/compliance_providers.dart';
import 'package:checkbook/features/vouchers/domain/voucher_models.dart';
import 'package:checkbook/features/vouchers/presentation/smart_entry_dialog.dart';
import 'package:checkbook/features/vouchers/presentation/voucher_providers.dart';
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
        financialYear: {'id': 1, 'yearName': '2026-27'},
        accessMode: 'ReadWrite',
      ),
    );
  }
}

void main() {
  group('Phase 8 AI-CA-in-a-Box UI Tests', () {
    testWidgets(
        'AiCaHubTab renders Tax Calendar, Rule 88A GST Wizard, Notice Shield, Fixed Assets & Tax Optimizer',
        (tester) async {
      tester.view.physicalSize = const Size(1600, 1200);
      tester.view.devicePixelRatio = 1.0;
      addTearDown(() {
        tester.view.resetPhysicalSize();
        tester.view.resetDevicePixelRatio();
      });

      final now = DateTime(2026, 6, 8);
      final fakeCalendar = TaxCalendarResponseDto(
        companyId: 1,
        registrationType: 'Regular',
        asOfDate: now,
        items: [
          TaxCalendarItemDto(
            id: 'gstr1-2026-05',
            title: 'GSTR-1 (May 2026)',
            category: 'GST',
            frequency: 'Monthly',
            dueDate: DateTime(2026, 6, 11),
            daysRemaining: 3,
            status: 'DueSoon',
            estimatedAmount: 0,
            penaltyNote: '₹50/day late fee + 18% p.a. interest',
            description: 'Upload all outward B2B invoices.',
          ),
        ],
      );

      final fakeWizard = GstWizardResponseDto(
        companyId: 1,
        year: 2026,
        month: 5,
        registrationType: 'Regular',
        preFilingChecks: const [
          GstPreFilingCheckDto(
            checkType: 'InvalidGSTIN',
            severity: 'Pass',
            title: 'Party GSTIN Format Check',
            message: 'All registered party GSTINs match 15 characters.',
            affectedCount: 0,
            references: [],
          ),
        ],
        blockedItcFlags: [
          GstBlockedItcFlagDto(
            sourceType: 'PurchaseInvoice',
            sourceId: 10,
            documentNo: 'PINV-10',
            documentDate: now,
            description: 'Hotel Stay',
            matchedKeyword: 'hotel',
            flaggedTaxAmount: 180,
          ),
        ],
        rule88aSetOff: const Rule88aSetOffSummaryDto(
          outputIgst: 1000,
          outputCgst: 800,
          outputSgst: 800,
          inputIgst: 1500,
          inputCgst: 900,
          inputSgst: 200,
          blockedItc175Total: 180,
          pmt06CashIgst: 0,
          pmt06CashCgst: 0,
          pmt06CashSgst: 600,
          totalPmt06CashPayable: 600,
          closingItcCarryForward: 600,
          rows: [
            Rule88aAllocationRowDto(
              taxHead: 'IGST',
              outwardLiability: 1000,
              paidByIgst: 1000,
              paidByCgst: 0,
              paidBySgst: 0,
              cashPayablePmt06: 0,
              closingItcCarryForward: 0,
            ),
            Rule88aAllocationRowDto(
              taxHead: 'CGST',
              outwardLiability: 800,
              paidByIgst: 500,
              paidByCgst: 300,
              paidBySgst: 0,
              cashPayablePmt06: 0,
              closingItcCarryForward: 600,
            ),
            Rule88aAllocationRowDto(
              taxHead: 'SGST',
              outwardLiability: 800,
              paidByIgst: 0,
              paidByCgst: 0,
              paidBySgst: 200,
              cashPayablePmt06: 600,
              closingItcCarryForward: 0,
            ),
          ],
        ),
      );

      final fakeShield = NoticeShieldResponseDto(
        companyId: 1,
        fromDate: DateTime(2026, 4, 1),
        toDate: now,
        criticalCount: 1,
        warningCount: 0,
        alerts: [
          NoticeAlertItemDto(
            section: 'Sec 40A(3)',
            severity: 'Critical',
            title: 'Cash Payment Exceeds ₹10,000 Limit (Rent Expense)',
            date: now,
            partyOrAccountName: 'Rent Expense',
            amount: 15000,
            threshold: 10000,
            documentNo: 'PMT-001',
            message: 'Cash paid exceeds Rs 10,000.',
          ),
        ],
        threeWayGstCheck: const ThreeWayGstCheckDto(
          year: 2026,
          month: 6,
          salesBooksGst: 1800,
          gstr1OutwardTax: 1800,
          gstr3bOutwardTax: 1800,
          variance: 0,
          status: 'Safe',
          message: 'All 3 outward GST records match.',
        ),
      );

      final fakeAssets = [
        FixedAssetDto(
          id: 1,
          companyId: 1,
          assetName: 'Packaging Machine',
          assetBlock: 'PlantMachinery15',
          depreciationRate: 15,
          purchaseDate: DateTime(2026, 5, 10),
          purchaseCost: 100000,
          accumulatedDepreciation: 15000,
          writtenDownValue: 85000,
        ),
      ];

      final fakeOpt = IncomeTaxOptimizerResponseDto(
        companyId: 1,
        financialYearId: 1,
        financialYearName: '2026-27',
        totalTurnover: 10000000,
        digitalBankTurnover: 9000000,
        cashTurnover: 1000000,
        cashSharePercent: 10,
        bookNetProfit: 2200000,
        presumptive44AdProfit: 620000,
        is44AdEligible: true,
        deductions80C: 0,
        deductions80D: 0,
        taxRegularOldRegime: 472500,
        taxRegularNewRegime: 249600,
        tax44AdOldRegime: 37440,
        tax44AdNewRegime: 0,
        recommendedStrategy: 'Section 44AD + New Regime',
        lowestTaxPayable: 0,
        taxSavings: 472500,
        advanceTaxSchedule: [
          AdvanceTaxInstallmentDto(
            quarter: 'Q1',
            dueDate: DateTime(2026, 6, 15),
            cumulativePercent: 15,
            cumulativeTaxDue: 0,
            installmentAmount: 0,
          ),
        ],
      );

      await tester.pumpWidget(
        ProviderScope(
          overrides: [
            authNotifierProvider.overrideWith(() => _FakeAuthNotifier()),
            taxCalendarProvider.overrideWith((ref) async => fakeCalendar),
            gstWizardProvider.overrideWith((ref, p) async => fakeWizard),
            noticeShieldProvider.overrideWith((ref) async => fakeShield),
            fixedAssetsProvider.overrideWith((ref) async => fakeAssets),
            incomeTaxOptimizerProvider
                .overrideWith((ref, f) async => fakeOpt),
            accountsListProvider.overrideWith((ref) async => const <AccountDto>[]),
          ],
          child: const MaterialApp(
            home: Scaffold(
              body: SingleChildScrollView(
                padding: EdgeInsets.all(16),
                child: AiCaHubTab(),
              ),
            ),
          ),
        ),
      );
      await tester.pumpAndSettle();

      // 1. Tax Calendar sub-view
      expect(find.text('GSTR-1 (May 2026)'), findsOneWidget);
      expect(find.text('DueSoon'), findsOneWidget);

      // 2. GST Filing Wizard sub-view
      await tester.tap(find.text('GST Filing Wizard'));
      await tester.pumpAndSettle();
      expect(find.textContaining('PMT-06 Cash Challan Payable'), findsOneWidget);
      expect(find.text('₹600.00'), findsWidgets);
      expect(find.textContaining('matched "hotel"'), findsOneWidget);

      // 3. Notice Shield sub-view
      await tester.tap(find.text('Notice Shield'));
      await tester.pumpAndSettle();
      expect(find.text('Sec 40A(3)'), findsOneWidget);
      expect(find.textContaining('₹15000.00'), findsOneWidget);
      expect(find.text('Safe'), findsOneWidget);

      // 4. Fixed Assets sub-view
      await tester.tap(find.text('Fixed Assets'));
      await tester.pumpAndSettle();
      expect(find.text('Packaging Machine'), findsOneWidget);
      expect(find.text('₹85000.00'), findsOneWidget);
      expect(find.text('Post FY WDV Depreciation'), findsOneWidget);

      // 5. Tax & 44AD Optimizer sub-view
      await tester.tap(find.text('Tax & 44AD Optimizer'));
      await tester.pumpAndSettle();
      expect(find.text('Section 44AD + New Regime'), findsWidgets);
      expect(find.text('BEST'), findsOneWidget);
      expect(find.textContaining('Advance Tax Challan 280'), findsOneWidget);
    });

    testWidgets(
        'SmartEntryDialog renders 6 templates and shows live Sec 40A(3) & Sec 269ST cash warnings',
        (tester) async {
      tester.view.physicalSize = const Size(1400, 1000);
      tester.view.devicePixelRatio = 1.0;
      addTearDown(() {
        tester.view.resetPhysicalSize();
        tester.view.resetDevicePixelRatio();
      });

      final fakeAccounts = [
        const AccountDto(
          id: 1,
          accountCode: 'AST001',
          accountName: 'Cash',
          accountGroup: 'Cash-in-hand',
          isActive: true,
        ),
        const AccountDto(
          id: 2,
          accountCode: 'AST002',
          accountName: 'HDFC Bank',
          accountGroup: 'Bank Accounts',
          isActive: true,
        ),
        const AccountDto(
          id: 3,
          accountCode: 'EXP003',
          accountName: 'Rent Expense',
          accountGroup: 'Indirect Expenses',
          isActive: true,
        ),
        const AccountDto(
          id: 4,
          accountCode: 'EQT001',
          accountName: 'Capital Account',
          accountGroup: 'Capital Account',
          isActive: true,
        ),
      ];

      await tester.pumpWidget(
        ProviderScope(
          overrides: [
            authNotifierProvider.overrideWith(() => _FakeAuthNotifier()),
            accountsListProvider.overrideWith((ref) async => fakeAccounts),
          ],
          child: const MaterialApp(
            home: Scaffold(body: SmartEntryDialog()),
          ),
        ),
      );
      await tester.pumpAndSettle();

      // Verify templates exist
      expect(find.text('Paid Shop Rent / Expense'), findsOneWidget);
      expect(find.text('Bought Fixed Asset'), findsOneWidget);
      expect(find.text('Owner Personal Drawings'), findsOneWidget);
      expect(find.text('Owner Capital Introduced'), findsOneWidget);

      // Select Cash mode & enter 15,000 -> Sec 40A(3) warning appears live
      await tester.tap(find.text('Bank / NEFT'));
      await tester.pumpAndSettle();
      await tester.tap(find.text('Cash').last);
      await tester.pumpAndSettle();

      await tester.enterText(
          find.widgetWithText(TextFormField, 'Amount (₹) *'), '15000');
      await tester.pumpAndSettle();

      expect(
          find.textContaining('Sec 40A(3) Cash Limit Warning'), findsOneWidget);

      // Switch to Owner Capital Introduced & enter 2,50,000 -> Sec 269ST warning appears
      await tester.tap(find.text('Owner Capital Introduced'));
      await tester.pumpAndSettle();
      await tester.enterText(
          find.widgetWithText(TextFormField, 'Amount (₹) *'), '250000');
      await tester.pumpAndSettle();

      expect(
          find.textContaining('Sec 269ST Cash Limit Warning'), findsOneWidget);

      // Switch to Bought Fixed Asset -> WDV Block field appears
      await tester.tap(find.text('Bought Fixed Asset'));
      await tester.pumpAndSettle();
      expect(find.text('Tax WDV Block'), findsOneWidget);
    });
  });
}
