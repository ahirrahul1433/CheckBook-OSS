import 'package:flutter_riverpod/flutter_riverpod.dart';
import 'package:material_ui/material_ui.dart';
import '../../app/theme/theme.dart';
import '../l10n/app_strings.dart';

class DraftRecoveryBanner extends ConsumerWidget {
  const DraftRecoveryBanner({
    super.key,
    required this.savedAt,
    required this.onRestore,
    required this.onDiscard,
  });

  final DateTime savedAt;
  final VoidCallback onRestore;
  final VoidCallback onDiscard;

  @override
  Widget build(BuildContext context, WidgetRef ref) {
    final s = ref.watch(appStringsProvider);
    final local = savedAt.toLocal();
    final hh = local.hour.toString().padLeft(2, '0');
    final mm = local.minute.toString().padLeft(2, '0');
    final isDark = Theme.of(context).brightness == Brightness.dark;

    return Container(
      key: const Key('draft_recovery_banner'),
      width: double.infinity,
      padding: const EdgeInsets.symmetric(horizontal: 16, vertical: 8),
      decoration: BoxDecoration(
        color: isDark ? const Color(0xFF1E293B) : AppTheme.cobaltSoft,
        border: Border(
          bottom: BorderSide(
            color: isDark ? AppTheme.darkBorder : AppTheme.borderColor,
          ),
        ),
      ),
      child: Row(
        children: [
          Icon(
            Icons.restore_outlined,
            size: 18,
            color: isDark ? AppTheme.darkPrimaryBlue : AppTheme.primaryBlue,
          ),
          const SizedBox(width: 8),
          Expanded(
            child: Text(
              '${s.unsavedDraftSavedAt} $hh:$mm',
              style: Theme.of(context).textTheme.bodyMedium?.copyWith(
                    fontWeight: FontWeight.w500,
                    color: isDark ? AppTheme.darkTextPrimary : AppTheme.textPrimary,
                  ),
            ),
          ),
          TextButton(
            key: const Key('draft_discard_button'),
            onPressed: onDiscard,
            child: Text(s.discard),
          ),
          const SizedBox(width: 6),
          ElevatedButton(
            key: const Key('draft_restore_button'),
            style: ElevatedButton.styleFrom(
              minimumSize: const Size(0, 32),
              padding: const EdgeInsets.symmetric(horizontal: 12),
            ),
            onPressed: onRestore,
            child: Text(s.restoreDraft),
          ),
        ],
      ),
    );
  }
}

class DraftSavedPill extends ConsumerWidget {
  const DraftSavedPill({super.key});

  @override
  Widget build(BuildContext context, WidgetRef ref) {
    final s = ref.watch(appStringsProvider);
    final isDark = Theme.of(context).brightness == Brightness.dark;
    return Container(
      key: const Key('draft_saved_pill'),
      padding: const EdgeInsets.symmetric(horizontal: 8, vertical: 3),
      decoration: BoxDecoration(
        color: isDark ? const Color(0xFF064E3B) : AppTheme.emeraldSoft,
        borderRadius: BorderRadius.circular(12),
      ),
      child: Row(
        mainAxisSize: MainAxisSize.min,
        children: [
          Icon(
            Icons.cloud_done_outlined,
            size: 13,
            color: isDark ? const Color(0xFF6EE7B7) : AppTheme.emeraldVerified,
          ),
          const SizedBox(width: 4),
          Text(
            s.draftSaved,
            style: TextStyle(
              fontSize: 11,
              fontWeight: FontWeight.w600,
              color: isDark ? const Color(0xFF6EE7B7) : AppTheme.statusSuccess,
            ),
          ),
        ],
      ),
    );
  }
}
