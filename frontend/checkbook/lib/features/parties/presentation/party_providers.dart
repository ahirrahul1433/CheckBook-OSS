import 'package:flutter_riverpod/flutter_riverpod.dart';
import '../../auth/presentation/auth_notifier.dart';
import '../data/party_repository.dart';
import '../domain/party_models.dart';

final partiesListProvider = FutureProvider<List<PartyDto>>((ref) async {
  final companyId = ref.watch(authNotifierProvider.select((s) => s.activeContext?.company.id));
  if (companyId == null || companyId <= 0) return const [];
  return ref.watch(partyRepositoryProvider).getParties();
});

final partyBalanceProvider =
    FutureProvider.family<PartyBalanceDto, int>((ref, partyId) async {
  return ref.watch(partyRepositoryProvider).getPartyBalance(partyId);
});

final accountGroupsListProvider =
    FutureProvider<List<AccountGroupDto>>((ref) async {
  final companyId = ref.watch(authNotifierProvider.select((s) => s.activeContext?.company.id));
  if (companyId == null || companyId <= 0) return const [];
  return ref.watch(partyRepositoryProvider).getAccountGroups();
});

final accountGroupsIncludingInactiveProvider =
    FutureProvider<List<AccountGroupDto>>((ref) async {
  final companyId = ref.watch(authNotifierProvider.select((s) => s.activeContext?.company.id));
  if (companyId == null || companyId <= 0) return const [];
  return ref
      .watch(partyRepositoryProvider)
      .getAccountGroups(includeInactive: true);
});
