import 'package:material_ui/material_ui.dart';
import 'package:flutter_riverpod/flutter_riverpod.dart';
import '../../../../app/theme/theme.dart';
import '../../domain/party_models.dart';
import '../party_providers.dart';

int? resolvePartyIdForAccount(List<PartyDto> parties, int? accountId) {
  if (accountId == null || accountId <= 0) return null;
  for (final p in parties) {
    if (p.accountId == accountId) return p.id;
  }
  return null;
}

class PartyClosingBalanceChip extends ConsumerWidget {
  const PartyClosingBalanceChip({
    super.key,
    required this.partyId,
    this.compact = false,
    this.margin,
  });

  final int? partyId;
  final bool compact;
  final EdgeInsetsGeometry? margin;

  @override
  Widget build(BuildContext context, WidgetRef ref) {
    final id = partyId;
    if (id == null || id <= 0) return const SizedBox.shrink();

    final balanceAsync = ref.watch(partyBalanceProvider(id));
    final bal = balanceAsync.asData?.value;
    if (bal == null) return const SizedBox.shrink();

    final isDebit = bal.balanceType.toUpperCase() == 'DB';
    final tint = isDebit ? AppTheme.primaryBlue : const Color(0xFF0F766E);
    final label = compact
        ? 'Bal: ₹${bal.closingBalance.toStringAsFixed(2)} ${bal.balanceType}'
        : 'Closing Bal: ₹${bal.closingBalance.toStringAsFixed(2)} ${bal.balanceType}';

    return Container(
      key: Key('party_closing_balance_$id'),
      margin: margin,
      padding: EdgeInsets.symmetric(
        horizontal: compact ? 8 : 10,
        vertical: compact ? 2 : 4,
      ),
      decoration: BoxDecoration(
        color: tint.withValues(alpha: 0.08),
        borderRadius: BorderRadius.circular(12),
        border: Border.all(color: tint.withValues(alpha: 0.3)),
      ),
      child: Row(
        mainAxisSize: MainAxisSize.min,
        children: [
          Icon(
            Icons.account_balance_wallet_outlined,
            size: compact ? 12 : 14,
            color: tint,
          ),
          const SizedBox(width: 4),
          Text(
            label,
            style: TextStyle(
              fontSize: compact ? 11 : 12,
              fontWeight: FontWeight.w600,
              color: tint,
            ),
          ),
        ],
      ),
    );
  }
}
