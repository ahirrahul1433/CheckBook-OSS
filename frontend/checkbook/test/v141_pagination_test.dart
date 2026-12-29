import 'package:dio/dio.dart';
import 'package:flutter_riverpod/flutter_riverpod.dart';
import 'package:flutter_test/flutter_test.dart';
import 'package:material_ui/material_ui.dart';
import 'package:checkbook/features/sales/data/invoice_repository.dart';
import 'package:checkbook/features/sales/domain/invoice_models.dart';
import 'package:checkbook/features/sales/presentation/invoice_providers.dart';

class _MockPageAdapter implements HttpClientAdapter {
  final List<RequestOptions> requests = [];

  @override
  void close({bool force = false}) {}

  @override
  Future<ResponseBody> fetch(
    RequestOptions options,
    Stream<List<int>>? requestStream,
    Future<void>? cancelFuture,
  ) async {
    requests.add(options);
    final page = int.tryParse('${options.queryParameters['page'] ?? 1}') ?? 1;
    final itemsJson = page == 1
        ? '[{"id":1,"invoiceNo":"INV-001","invoiceDate":"2026-07-01T00:00:00Z","partyId":1,"partyName":"Alpha","invoiceType":"Sales","grossAmount":100,"discountAmount":0,"taxAmount":18,"netAmount":118,"isCancelled":false,"isAudited":false,"items":[]}]'
        : '[{"id":2,"invoiceNo":"INV-002","invoiceDate":"2026-07-02T00:00:00Z","partyId":1,"partyName":"Alpha","invoiceType":"Sales","grossAmount":200,"discountAmount":0,"taxAmount":36,"netAmount":236,"isCancelled":false,"isAudited":false,"items":[]}]';

    return ResponseBody.fromString(
      itemsJson,
      200,
      headers: {
        Headers.contentTypeHeader: [Headers.jsonContentType],
        'x-total-count': ['2'],
        'x-page': ['$page'],
        'x-page-size': ['100'],
        'x-has-more': [page == 1 ? 'true' : 'false'],
      },
    );
  }
}

void main() {
  test('F06: InvoiceRepository parses pagination headers and InvoicePaginationController loads next page',
      () async {
    final dio = Dio(BaseOptions(baseUrl: 'https://test.local/api/'));
    final adapter = _MockPageAdapter();
    dio.httpClientAdapter = adapter;

    final container = ProviderContainer(
      overrides: [
        invoiceRepositoryProvider.overrideWithValue(InvoiceRepository(dio)),
      ],
    );
    addTearDown(container.dispose);

    final page1Items = await container.read(invoicesListProvider.future);
    expect(page1Items.length, 1);
    expect(page1Items.first.invoiceNo, 'INV-001');
    expect(adapter.requests.first.queryParameters['page'], 1);
    expect(adapter.requests.first.queryParameters['pageSize'], 100);

    var meta = container.read(invoicePaginationProvider);
    expect(meta.totalCount, 2);
    expect(meta.hasMore, isTrue);
    expect(meta.extraItems, isEmpty);

    await container.read(invoicePaginationProvider.notifier).loadNextPage();
    meta = container.read(invoicePaginationProvider);
    expect(meta.currentPage, 2);
    expect(meta.extraItems.length, 1);
    expect(meta.extraItems.first.invoiceNo, 'INV-002');
    expect(meta.hasMore, isFalse);
  });

  testWidgets('InvoicePaginationController exposes Load More state cleanly',
      (tester) async {
    final notifier = InvoicePaginationController();
    final container = ProviderContainer(
      overrides: [
        invoicePaginationProvider.overrideWith(() => notifier),
      ],
    );
    addTearDown(container.dispose);

    container.read(invoicePaginationProvider);
    notifier.recordFirstPage(
      InvoicePageResult(
        items: [
          InvoiceDto.fromJson({
            'id': 10,
            'partyId': 1,
            'partyName': 'Acme',
            'invoiceType': 'Sales',
            'invoiceNo': 'S-010',
            'invoiceDate': '2026-07-01T00:00:00Z',
            'grossAmount': 100,
            'discountAmount': 0,
            'taxAmount': 18,
            'netAmount': 118,
            'isCancelled': false,
          }),
        ],
        totalCount: 150,
        page: 1,
        pageSize: 100,
        hasMore: true,
      ),
    );

    final meta = container.read(invoicePaginationProvider);
    await tester.pumpWidget(
      MaterialApp(
        home: Scaffold(
          body: Text('Showing 1 of ${meta.totalCount} (${meta.hasMore})'),
        ),
      ),
    );
    expect(find.text('Showing 1 of 150 (true)'), findsOneWidget);
  });
}
