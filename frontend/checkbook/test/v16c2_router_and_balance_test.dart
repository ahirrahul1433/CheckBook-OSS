import 'dart:convert';
import 'dart:typed_data';

import 'package:checkbook/app/router/router.dart';
import 'package:checkbook/core/widgets/audit_tick_widgets.dart';
import 'package:checkbook/features/auth/domain/auth_models.dart';
import 'package:checkbook/features/auth/presentation/auth_notifier.dart';
import 'package:checkbook/features/parties/data/party_repository.dart';
import 'package:checkbook/features/sales/domain/invoice_models.dart';
import 'package:checkbook/features/sales/presentation/sales_screen.dart';
import 'package:dio/dio.dart';
import 'package:flutter_riverpod/flutter_riverpod.dart';
import 'package:flutter_test/flutter_test.dart';
import 'package:go_router/go_router.dart';
import 'package:material_ui/material_ui.dart';

class _TestAuthNotifier extends AuthNotifier {
  @override
  AuthState build() => AuthState(status: AuthStatus.initial);

  void setTestState(AuthState next) {
    state = next;
  }
}

class _StubHttpClientAdapter implements HttpClientAdapter {
  String? lastPath;
  String? lastMethod;

  @override
  void close({bool force = false}) {}

  @override
  Future<ResponseBody> fetch(
    RequestOptions options,
    Stream<Uint8List>? requestStream,
    Future<void>? cancelFuture,
  ) async {
    lastPath = options.path;
    lastMethod = options.method;
    return ResponseBody.fromString(
      jsonEncode({
        'partyId': 20,
        'accountId': 10,
        'closingBalance': 1100.5,
        'balanceType': 'DB',
        'city': 'Rajkot',
      }),
      200,
      headers: {
        Headers.contentTypeHeader: [Headers.jsonContentType],
      },
    );
  }
}

void main() {
  test(
      'routerProvider creates a single GoRouter instance and keeps it identical across auth status transitions',
      () {
    final container = ProviderContainer(
      overrides: [
        authNotifierProvider.overrideWith(_TestAuthNotifier.new),
      ],
    );
    addTearDown(container.dispose);

    final GoRouter routerInitial = container.read(routerProvider);
    final notifier =
        container.read(authNotifierProvider.notifier) as _TestAuthNotifier;

    notifier.setTestState(
      AuthState(
        status: AuthStatus.authenticatedNoContext,
        user: LoginResponse(
          message: 'ok',
          token: 'tok',
          userId: 1,
          companyId: 1,
          fullName: 'Admin',
          userName: 'admin',
          role: 'SuperAdmin',
        ),
        authorizedCompanies: [
          AuthorizedCompany(id: 1, companyName: 'Demo Traders'),
        ],
      ),
    );
    final GoRouter routerAfterLogin = container.read(routerProvider);
    expect(identical(routerInitial, routerAfterLogin), isTrue);

    notifier.setTestState(
      AuthState(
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
      ),
    );
    final GoRouter routerAfterContext = container.read(routerProvider);
    expect(identical(routerInitial, routerAfterContext), isTrue);
  });

  testWidgets(
      'Responsive ConstrainedBox dialogs render cleanly at 360px width without RenderFlex overflow',
      (tester) async {
    tester.view.physicalSize = const Size(360, 800);
    tester.view.devicePixelRatio = 1.0;
    addTearDown(tester.view.resetPhysicalSize);
    addTearDown(tester.view.resetDevicePixelRatio);

    final inv = InvoiceDto(
      id: 1,
      financialYearId: 1,
      partyId: 7,
      partyName: 'Patel Traders',
      invoiceType: 'Sales',
      invoiceNo: 'SAL/26-27/0001',
      invoiceDate: DateTime.utc(2026, 6, 15),
      grossAmount: 1000,
      discountAmount: 0,
      taxAmount: 180,
      netAmount: 1180,
      remarks: 'Test',
      isCancelled: false,
      createdBy: 'admin',
      items: const [
        InvoiceItemDto(
          id: 1,
          productId: 10,
          productName: 'Refined Groundnut Oil 15L Tin',
          quantity: 1,
          rate: 1000,
          discount: 0,
          gstPercent: 18,
          taxableAmount: 1000,
          amount: 1180,
        ),
      ],
    );

    await tester.pumpWidget(
      MaterialApp(
        home: Scaffold(
          body: Builder(
            builder: (ctx) => Column(
              children: [
                ElevatedButton(
                  onPressed: () => showCreditBalanceVerificationWarningDialog(
                    ctx,
                    partyName: 'Patel Traders',
                    creditLimit: 50000,
                    billAmount: 12000,
                  ),
                  child: const Text('Credit'),
                ),
                ElevatedButton(
                  onPressed: () => showUnlockAuditDialog(
                    ctx,
                    documentLabel: 'SAL/26-27/0001',
                  ),
                  child: const Text('Unlock'),
                ),
                ElevatedButton(
                  onPressed: () => showInvoiceReadOnlyDialog(ctx, invoice: inv),
                  child: const Text('Invoice'),
                ),
              ],
            ),
          ),
        ),
      ),
    );

    await tester.tap(find.text('Credit'));
    await tester.pumpAndSettle();
    expect(find.text('Credit Balance Unverified'), findsOneWidget);
    expect(tester.takeException(), isNull);
    await tester.tap(find.text('Cancel'));
    await tester.pumpAndSettle();

    await tester.tap(find.text('Unlock'));
    await tester.pumpAndSettle();
    expect(find.text('Unlock Audit — SAL/26-27/0001'), findsOneWidget);
    expect(tester.takeException(), isNull);
    await tester.tap(find.text('Cancel'));
    await tester.pumpAndSettle();

    await tester.tap(find.text('Invoice'));
    await tester.pumpAndSettle();
    expect(find.byType(DataTable), findsOneWidget);
    expect(tester.takeException(), isNull);
  });

  test(
      'PartyRepository.getPartyBalanceBeforeInvoice calls expected endpoint and parses PartyBalanceDto',
      () async {
    final dio = Dio();
    final adapter = _StubHttpClientAdapter();
    dio.httpClientAdapter = adapter;
    final repo = PartyRepository(dio);

    final bal = await repo.getPartyBalanceBeforeInvoice(20, 201);

    expect(adapter.lastMethod, 'GET');
    expect(adapter.lastPath, 'Party/20/balance-before-invoice/201');
    expect(bal.partyId, 20);
    expect(bal.accountId, 10);
    expect(bal.closingBalance, 1100.5);
    expect(bal.balanceType, 'DB');
    expect(bal.city, 'Rajkot');
  });
}
