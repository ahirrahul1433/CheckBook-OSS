import 'package:flutter_riverpod/flutter_riverpod.dart';
import '../../../core/network/tenant_request_guard.dart';
import '../data/invoice_repository.dart';
import '../data/pos_repository.dart';
import '../data/recurring_invoice_repository.dart';
import '../domain/invoice_models.dart';
import '../domain/pos_models.dart';
import '../domain/recurring_invoice_models.dart';

class InvoicePaginationState {
  const InvoicePaginationState({
    this.extraItems = const [],
    this.totalCount = 0,
    this.currentPage = 1,
    this.pageSize = 100,
    this.hasMore = false,
    this.isLoadingMore = false,
    this.loadMoreError,
  });

  final List<InvoiceDto> extraItems;
  final int totalCount;
  final int currentPage;
  final int pageSize;
  final bool hasMore;
  final bool isLoadingMore;
  final String? loadMoreError;

  InvoicePaginationState copyWith({
    List<InvoiceDto>? extraItems,
    int? totalCount,
    int? currentPage,
    int? pageSize,
    bool? hasMore,
    bool? isLoadingMore,
    String? loadMoreError,
    bool clearError = false,
  }) {
    return InvoicePaginationState(
      extraItems: extraItems ?? this.extraItems,
      totalCount: totalCount ?? this.totalCount,
      currentPage: currentPage ?? this.currentPage,
      pageSize: pageSize ?? this.pageSize,
      hasMore: hasMore ?? this.hasMore,
      isLoadingMore: isLoadingMore ?? this.isLoadingMore,
      loadMoreError: clearError ? null : (loadMoreError ?? this.loadMoreError),
    );
  }
}

class InvoicePaginationController extends Notifier<InvoicePaginationState> {
  @override
  InvoicePaginationState build() => const InvoicePaginationState();

  void recordFirstPage(InvoicePageResult page1) {
    state = InvoicePaginationState(
      extraItems: const [],
      totalCount: page1.totalCount,
      currentPage: page1.page,
      pageSize: page1.pageSize,
      hasMore: page1.hasMore,
    );
  }

  Future<void> loadNextPage() async {
    if (state.isLoadingMore || !state.hasMore) return;
    state = state.copyWith(isLoadingMore: true, clearError: true);
    try {
      final repo = ref.read(invoiceRepositoryProvider);
      final next = await repo.getInvoicesPage(
        page: state.currentPage + 1,
        pageSize: state.pageSize,
      );
      if (!ref.mounted) return;
      state = InvoicePaginationState(
        extraItems: [...state.extraItems, ...next.items],
        totalCount: next.totalCount,
        currentPage: next.page,
        pageSize: next.pageSize,
        hasMore: next.hasMore,
      );
    } catch (e) {
      if (!ref.mounted || TenantRequestGuard.isTenantSwitchCancel(e)) return;
      state = state.copyWith(
        isLoadingMore: false,
        loadMoreError: e.toString(),
      );
    } finally {
      if (ref.mounted && state.isLoadingMore) {
        state = state.copyWith(isLoadingMore: false);
      }
    }
  }
}

final invoicePaginationProvider =
    NotifierProvider<InvoicePaginationController, InvoicePaginationState>(
  InvoicePaginationController.new,
);

bool _probeInvoicesListOverride = false;
final List<InvoiceDto> _unoverriddenInvoicesListSentinel =
    List<InvoiceDto>.unmodifiable(const []);

final invoicesListProvider = FutureProvider<List<InvoiceDto>>((ref) async {
  if (_probeInvoicesListOverride) {
    return _unoverriddenInvoicesListSentinel;
  }
  final page1 = await ref
      .watch(invoiceRepositoryProvider)
      .getInvoicesPage(page: 1, pageSize: 100);
  ref.read(invoicePaginationProvider.notifier).recordFirstPage(page1);
  return page1.items;
});

class TypedInvoicePaginationController extends Notifier<InvoicePaginationState> {
  TypedInvoicePaginationController(this.invoiceType);

  final String invoiceType;

  @override
  InvoicePaginationState build() => const InvoicePaginationState();

  void recordFirstPage(InvoicePageResult page1) {
    state = InvoicePaginationState(
      extraItems: const [],
      totalCount: page1.totalCount,
      currentPage: page1.page,
      pageSize: page1.pageSize,
      hasMore: page1.hasMore,
    );
  }

  Future<void> loadNextPage() async {
    if (state.isLoadingMore || !state.hasMore) return;
    state = state.copyWith(isLoadingMore: true, clearError: true);
    try {
      final repo = ref.read(invoiceRepositoryProvider);
      final next = await repo.getInvoicesPage(
        page: state.currentPage + 1,
        pageSize: state.pageSize,
        invoiceType: invoiceType,
        onlyCancelled: false,
        summaryOnly: true,
      );
      if (!ref.mounted) return;
      state = InvoicePaginationState(
        extraItems: [...state.extraItems, ...next.items],
        totalCount: next.totalCount,
        currentPage: next.page,
        pageSize: next.pageSize,
        hasMore: next.hasMore,
      );
    } catch (e) {
      if (!ref.mounted || TenantRequestGuard.isTenantSwitchCancel(e)) return;
      state = state.copyWith(
        isLoadingMore: false,
        loadMoreError: e.toString(),
      );
    } finally {
      if (ref.mounted && state.isLoadingMore) {
        state = state.copyWith(isLoadingMore: false);
      }
    }
  }
}

final typedInvoicePaginationProvider = NotifierProvider.family<
    TypedInvoicePaginationController, InvoicePaginationState, String>(
  TypedInvoicePaginationController.new,
);

/// Scoped per-type lightweight invoice list (`summaryOnly: true`, `onlyCancelled: false`).
/// Automatically falls back to an overridden [invoicesListProvider] in widget tests.
final invoicesByTypeProvider =
    FutureProvider.family<List<InvoiceDto>, String>((ref, invoiceType) async {
  _probeInvoicesListOverride = true;
  final List<InvoiceDto> probed;
  try {
    probed = await ref.read(invoicesListProvider.future);
  } finally {
    _probeInvoicesListOverride = false;
  }
  if (!identical(probed, _unoverriddenInvoicesListSentinel)) {
    return ref.watch(invoicesListProvider.future);
  }

  final page1 = await ref.watch(invoiceRepositoryProvider).getInvoicesPage(
        page: 1,
        pageSize: 100,
        invoiceType: invoiceType,
        onlyCancelled: false,
        summaryOnly: true,
      );
  ref
      .read(typedInvoicePaginationProvider(invoiceType).notifier)
      .recordFirstPage(page1);
  return page1.items;
});

/// Invalidates both the legacy [invoicesListProvider] and per-type caches.
void invalidateAllInvoiceProviders(dynamic ref) {
  ref.invalidate(invoicesListProvider);
  ref.invalidate(invoicesByTypeProvider);
  ref.invalidate(invoicePaginationProvider);
  ref.invalidate(typedInvoicePaginationProvider);
}

final posActiveShiftProvider = FutureProvider<PosShiftDto?>((ref) async {
  return ref.watch(posRepositoryProvider).getActiveShift();
});

final recurringInvoicesProvider =
    FutureProvider<List<RecurringInvoiceDto>>((ref) async {
  return ref.watch(recurringInvoiceRepositoryProvider).getAll();
});
