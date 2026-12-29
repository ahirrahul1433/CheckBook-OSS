import 'package:flutter_riverpod/flutter_riverpod.dart';
import '../data/order_repository.dart';
import '../domain/order_models.dart';

final tradeOrdersProvider =
    FutureProvider.family<List<TradeOrderDto>, bool>((ref, includeCancelled) {
  return ref
      .watch(orderRepositoryProvider)
      .getOrders(includeCancelled: includeCancelled);
});
