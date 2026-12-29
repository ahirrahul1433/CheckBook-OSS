import 'package:checkbook/app/theme/theme.dart';
import 'package:checkbook/core/widgets/audit_tick_widgets.dart';
import 'package:checkbook/features/auth/domain/auth_models.dart';
import 'package:checkbook/features/auth/presentation/auth_notifier.dart';
import 'package:checkbook/features/reports/domain/report_models.dart';
import 'package:checkbook/features/reports/presentation/cash_bank_books_tab.dart';
import 'package:checkbook/features/reports/presentation/report_providers.dart';
import 'package:checkbook/features/sales/data/invoice_repository.dart';
import 'package:checkbook/features/sales/domain/invoice_models.dart';
import 'package:checkbook/features/sales/presentation/invoice_providers.dart';
import 'package:checkbook/features/sales/presentation/sales_screen.dart';
import 'package:checkbook/features/settings/data/settings_repository.dart';
import 'package:checkbook/features/settings/presentation/numbering_series_tab.dart';
import 'package:checkbook/features/vouchers/domain/voucher_models.dart';
import 'package:checkbook/features/vouchers/presentation/voucher_providers.dart';
import 'package:dio/dio.dart';
import 'package:flutter_riverpod/flutter_riverpod.dart';
import 'package:flutter_test/flutter_test.dart';
import 'package:material_ui/material_ui.dart';

class _AdminAuthNotifier extends AuthNotifier {
  _AdminAuthNotifier({this.role = 'SuperAdmin', this.userName = 'admin'});

  final String role;
  final String userName;

  @override
  AuthState build() {
    return AuthState(
      status: AuthStatus.authenticated,
      user: LoginResponse(
        message: 'ok',
        token: 'tok',
        userId: 1,
        companyId: 1,
        fullName: userName,
        userName: userName,
        role: role,
      ),
      activeContext: CompanyContextResponse(
        company: AuthorizedCompany(id: 1, companyName: 'Demo Traders'),
        financialYear: {'id': 1, 'yearName': '2026-27'},
        accessMode: 'ReadWrite',
      ),
    );
  }
}

class _FakeInvoiceRepo extends InvoiceRepository {
  _FakeInvoiceRepo(this.sampleInvoice) : super(Dio());

  final InvoiceDto sampleInvoice;
  int? lastFetchedInvoiceId;

  @override
  Future<InvoiceDto> getInvoiceById(int id) async {
    lastFetchedInvoiceId = id;
    return sampleInvoice;
  }
}

void main() {
  testWidgets(
      'NumberingSeriesTab renders all 10 series and updates Next preview live',
      (tester) async {
    final series = [
      const NumberingSeriesDto(
        documentType: 'Sales',
        displayLabel: 'Sales Invoice',
        defaultPrefix: 'SAL',
        prefix: 'SAL',
        separator: '/',
        includeFinancialYear: true,
        paddingLength: 4,
        startingNumber: 1,
        lastNumber: 4,
        previewNextNumber: 'SAL/26-27/0005',
        isMasterCode: false,
      ),
      const NumberingSeriesDto(
        documentType: 'Product',
        displayLabel: 'Product Code',
        defaultPrefix: 'PRD',
        prefix: 'PRD',
        separator: '/',
        includeFinancialYear: false,
        paddingLength: 4,
        startingNumber: 1,
        lastNumber: 2,
        previewNextNumber: 'PRD/0003',
        isMasterCode: true,
      ),
    ];

    await tester.pumpWidget(
      ProviderScope(
        key: const ValueKey('cashbook-scope'),
        overrides: [
          authNotifierProvider.overrideWith(() => _AdminAuthNotifier()),
          numberingSeriesProvider.overrideWith((ref) async => series),
          numberingHistoryProvider.overrideWith((ref) async => const []),
        ],
        child: MaterialApp(
          theme: AppTheme.lightTheme,
          home: const Scaffold(
            body: SingleChildScrollView(child: NumberingSeriesTab()),
          ),
        ),
      ),
    );
    await tester.pumpAndSettle();

    expect(find.text('Transaction Document Numbering Series (8)'), findsOneWidget);
    expect(find.text('Master Code Numbering Series (2)'), findsOneWidget);
    expect(find.text('Next: SAL/26-27/0005'), findsOneWidget);
    expect(find.text('Next: PRD/0003'), findsOneWidget);

    // Edit Sales Prefix to "ME" -> preview updates live without saving
    final prefixFields = find.widgetWithText(TextField, 'SAL');
    await tester.enterText(prefixFields.first, 'ME');
    await tester.pump();
    expect(find.text('Next: ME/26-27/0005'), findsOneWidget);

    // Non-admin viewer sees read-only lock banner and no Save buttons
    await tester.pumpWidget(
      ProviderScope(
        key: const ValueKey('viewer-scope'),
        overrides: [
          authNotifierProvider.overrideWith(
              () => _AdminAuthNotifier(role: 'Viewer', userName: 'bob_view')),
          numberingSeriesProvider.overrideWith((ref) async => series),
          numberingHistoryProvider.overrideWith((ref) async => const []),
        ],
        child: MaterialApp(
          theme: AppTheme.lightTheme,
          home: const Scaffold(
            body: SingleChildScrollView(child: NumberingSeriesTab()),
          ),
        ),
      ),
    );
    await tester.pumpAndSettle();
    expect(
      find.textContaining('Only Admin or SuperAdmin can modify numbering'),
      findsOneWidget,
    );
    expect(find.widgetWithText(ElevatedButton, 'Save'), findsNothing);
  });

  testWidgets(
      'AuditTickCell enforces Maker-Checker for Accountant and requires unlock reason for Admin',
      (tester) async {
    var auditClicked = 0;
    var unlockReason = '';

    await tester.pumpWidget(
      MaterialApp(
        theme: AppTheme.lightTheme,
        home: Scaffold(
          body: Column(
            children: [
              // Own document for Accountant -> disabled
              AuditTickCell(
                isAudited: false,
                requiresReAudit: false,
                createdBy: 'alice',
                userRole: 'Accountant',
                currentUsername: 'ALICE',
                onAudit: () => auditClicked++,
                onUnlock: () {},
              ),
              // Peer document for Accountant -> clickable
              AuditTickCell(
                isAudited: false,
                requiresReAudit: false,
                createdBy: 'bob',
                userRole: 'Accountant',
                currentUsername: 'alice',
                onAudit: () => auditClicked++,
                onUnlock: () {},
              ),
              // Audited document for Admin -> shows Audited + Unlock icon
              Builder(
                builder: (ctx) => AuditTickCell(
                  isAudited: true,
                  auditedBy: 'charlie',
                  auditedAt: DateTime.utc(2026, 6, 15, 10, 0),
                  requiresReAudit: false,
                  createdBy: 'bob',
                  userRole: 'Admin',
                  currentUsername: 'admin1',
                  onAudit: () {},
                  onUnlock: () async {
                    final r = await showUnlockAuditDialog(ctx,
                        documentLabel: 'SAL/26-27/0001');
                    if (r != null) unlockReason = r;
                  },
                ),
              ),
            ],
          ),
        ),
      ),
    );
    await tester.pumpAndSettle();

    expect(find.text('Pending'), findsNWidgets(2));
    expect(find.text('Audited'), findsOneWidget);

    // Clicking own entry should NOT fire onAudit
    await tester.tap(find.text('Pending').first);
    await tester.pump();
    expect(auditClicked, 0);

    // Clicking peer entry SHOULD fire onAudit
    await tester.tap(find.text('Pending').last);
    await tester.pump();
    expect(auditClicked, 1);

    // Clicking Admin Unlock opens mandatory reason dialog
    await tester.tap(find.byIcon(Icons.lock_open_outlined));
    await tester.pumpAndSettle();
    expect(find.text('Unlock Audit — SAL/26-27/0001'), findsOneWidget);

    // Too short reason blocked
    await tester.enterText(find.byType(TextFormField).first, 'fix');
    await tester.tap(find.text('Confirm Unlock'));
    await tester.pump();
    expect(find.text('Reason must be at least 5 characters.'), findsOneWidget);

    // Valid reason succeeds
    await tester.enterText(
        find.byType(TextFormField).first, 'Correct GSTIN on invoice');
    await tester.tap(find.text('Confirm Unlock'));
    await tester.pumpAndSettle();
    expect(unlockReason, 'Correct GSTIN on invoice');
  });

  testWidgets(
      'SalesScreen disables Edit & Cancel for Audited invoice while keeping View enabled, and CashBook drill-down opens source Invoice',
      (tester) async {
    final auditedInv = InvoiceDto(
      id: 42,
      financialYearId: 1,
      partyId: 7,
      partyName: 'Patel Traders',
      invoiceType: 'Sales',
      invoiceNo: 'SAL/26-27/0042',
      invoiceDate: DateTime.utc(2026, 6, 15),
      grossAmount: 1000,
      discountAmount: 0,
      taxAmount: 180,
      netAmount: 1180,
      remarks: 'Audited bill',
      isCancelled: false,
      createdBy: 'operator1',
      isAudited: true,
      auditedBy: 'admin',
      auditedAt: DateTime.utc(2026, 6, 15, 11, 30),
      items: const [
        InvoiceItemDto(
          id: 1,
          productId: 10,
          productName: 'Refined Oil 1L',
          quantity: 10,
          rate: 100,
          discount: 0,
          gstPercent: 18,
          taxableAmount: 1000,
          amount: 1180,
        ),
      ],
    );

    await tester.binding.setSurfaceSize(const Size(2000, 900));
    addTearDown(() => tester.binding.setSurfaceSize(null));

    await tester.pumpWidget(
      ProviderScope(
        overrides: [
          authNotifierProvider.overrideWith(() => _AdminAuthNotifier()),
          invoicesListProvider.overrideWith((ref) async => [auditedInv]),
        ],
        child: MaterialApp(
          theme: AppTheme.lightTheme,
          home: const Scaffold(body: SalesScreen()),
        ),
      ),
    );
    await tester.pumpAndSettle();

    expect(find.text('SAL/26-27/0042'), findsOneWidget);
    expect(find.text('Audited'), findsOneWidget);

    // Edit & Cancel/Delete toolbar buttons disabled when isAudited == true
    final editBtn = tester.widget<ButtonStyleButton>(
      find.ancestor(
        of: find.byIcon(Icons.edit_outlined),
        matching: find.bySubtype<ButtonStyleButton>(),
      ),
    );
    final deleteBtn = tester.widget<ButtonStyleButton>(
      find.ancestor(
        of: find.byIcon(Icons.delete_outline),
        matching: find.bySubtype<ButtonStyleButton>(),
      ),
    );
    expect(editBtn.onPressed, isNull);
    expect(deleteBtn.onPressed, isNull);

    // Toolbar View button opens Read-Only detail dialog with Audited & Locked banner
    await tester.ensureVisible(
        find.byIcon(Icons.visibility_outlined));
    await tester.tap(find.byIcon(Icons.visibility_outlined));
    await tester.pumpAndSettle();
    expect(find.text('Audited & Locked'), findsOneWidget);
    await tester.tap(find.text('Close'));
    await tester.pumpAndSettle();
  });

  testWidgets('CashBook drill-down opens exact source Invoice Read-Only Dialog',
      (tester) async {
    final auditedInv = InvoiceDto(
      id: 42,
      financialYearId: 1,
      partyId: 7,
      partyName: 'Patel Traders',
      invoiceType: 'Sales',
      invoiceNo: 'SAL/26-27/0042',
      invoiceDate: DateTime.utc(2026, 6, 15),
      grossAmount: 1000,
      discountAmount: 0,
      taxAmount: 180,
      netAmount: 1180,
      remarks: 'Audited bill',
      isCancelled: false,
      createdBy: 'operator1',
      isAudited: true,
      auditedBy: 'admin',
      auditedAt: DateTime.utc(2026, 6, 15, 11, 30),
      items: const [],
    );
    final fakeRepo = _FakeInvoiceRepo(auditedInv);

    await tester.binding.setSurfaceSize(const Size(1400, 900));
    addTearDown(() => tester.binding.setSurfaceSize(null));

    // CashBook drill-down to sourceInvoiceId opens exact Invoice Read-Only Dialog
    final sampleEntry = CashBankEntryDto(
      date: DateTime(2026, 6, 15),
      voucherNo: 'SAL/26-27/0042',
      voucherType: 'Sales',
      particulars: 'Patel Traders',
      narration: 'Cash Sale',
      receiptAmount: 1180,
      paymentAmount: 0,
      runningBalance: 1180,
      journalId: 99,
      sourceInvoiceId: 42,
      isAutoGenerated: true,
    );
    final bookFilter = (
      isBank: false,
      from: DateTime(2026, 6, 1),
      to: DateTime(2026, 6, 30),
      financialYearId: 1,
      accountId: 1,
    );

    await tester.pumpWidget(
      ProviderScope(
        overrides: [
          authNotifierProvider.overrideWith(() => _AdminAuthNotifier()),
          invoiceRepositoryProvider.overrideWithValue(fakeRepo),
          accountsListProvider.overrideWith((ref) async => const [
                AccountDto(
                  id: 1,
                  accountCode: 'AST001',
                  accountName: 'Cash',
                  accountGroup: 'Cash-in-hand',
                  isActive: true,
                ),
              ]),
          cashBankBookProvider(bookFilter).overrideWith(
            (ref) async => CashBankBookDto(
              accountName: 'Cash',
              openingBalance: 0,
              entries: [sampleEntry],
              closingBalance: 1180,
            ),
          ),
        ],
        child: MaterialApp(
          theme: AppTheme.lightTheme,
          home: Scaffold(
            body: CashBankBooksTab(
              fromDate: DateTime(2026, 6, 1),
              toDate: DateTime(2026, 6, 30),
              onFromChanged: (_) {},
              onToChanged: (_) {},
            ),
          ),
        ),
      ),
    );
    await tester.pumpAndSettle();

    await tester.tap(find.text('SAL/26-27/0042'));
    await tester.pumpAndSettle();
    expect(fakeRepo.lastFetchedInvoiceId, 42);
    expect(find.text('Sales — SAL/26-27/0042'), findsOneWidget);
    expect(find.text('Audited & Locked'), findsOneWidget);
  });
}
