import 'package:material_ui/material_ui.dart';
import '../../../../app/theme/theme.dart';

/// Full-screen error widget for dashboard init failure.
/// Distinguishes between auth errors (401/403) and transient errors (5xx/network).
class DashboardError extends StatelessWidget {
  const DashboardError({
    super.key,
    required this.error,
    required this.onRetry,
  });

  final Object    error;
  final VoidCallback onRetry;

  @override
  Widget build(BuildContext context) {
    final info = _classify(error.toString());

    return Center(
      child: ConstrainedBox(
        constraints: const BoxConstraints(maxWidth: 420),
        child: Padding(
          padding: const EdgeInsets.all(32),
          child: Column(
            mainAxisSize: MainAxisSize.min,
            children: [
              Icon(info.icon, size: 52, color: info.color),
              const SizedBox(height: 20),
              Text(
                info.title,
                style: Theme.of(context)
                    .textTheme
                    .titleLarge
                    ?.copyWith(color: AppTheme.textPrimary),
                textAlign: TextAlign.center,
              ),
              const SizedBox(height: 10),
              Text(
                info.message,
                style: Theme.of(context).textTheme.bodyMedium,
                textAlign: TextAlign.center,
              ),
              const SizedBox(height: 28),
              if (info.canRetry)
                FilledButton.icon(
                  onPressed: onRetry,
                  icon: const Icon(Icons.refresh, size: 18),
                  label: const Text('Retry'),
                  style: FilledButton.styleFrom(
                    backgroundColor: AppTheme.primaryBlue,
                    padding: const EdgeInsets.symmetric(
                        horizontal: 28, vertical: 14),
                  ),
                ),
            ],
          ),
        ),
      ),
    );
  }

  _ErrorInfo _classify(String errStr) {
    final lower = errStr.toLowerCase();
    if (lower.contains('401')) {
      return const _ErrorInfo(
        icon: Icons.sync_problem_outlined,
        color: AppTheme.statusWarning,
        title: 'Reconnecting Session',
        message:
            'Your session is refreshing. Click Retry to reload the dashboard.',
        canRetry: true,
      );
    }
    if (lower.contains('403')) {
      return const _ErrorInfo(
        icon: Icons.no_accounts_outlined,
        color: AppTheme.statusError,
        title: 'Access Denied',
        message:
            'You do not have permission to view the dashboard. '
            'Contact your administrator.',
        canRetry: false,
      );
    }
    if (lower.contains('500') || lower.contains('server')) {
      return const _ErrorInfo(
        icon: Icons.dns_outlined,
        color: AppTheme.statusWarning,
        title: 'Server Error',
        message:
            'The server encountered an error while loading dashboard data. '
            'Please try again.',
        canRetry: true,
      );
    }
    // Network / connection failure
    return const _ErrorInfo(
      icon: Icons.wifi_off_outlined,
      color: AppTheme.statusWarning,
      title: 'No Connection',
      message:
          'Could not reach the server. Check your network and try again.',
      canRetry: true,
    );
  }
}

class _ErrorInfo {
  const _ErrorInfo({
    required this.icon,
    required this.color,
    required this.title,
    required this.message,
    required this.canRetry,
  });

  final IconData icon;
  final Color    color;
  final String   title;
  final String   message;
  final bool     canRetry;
}
