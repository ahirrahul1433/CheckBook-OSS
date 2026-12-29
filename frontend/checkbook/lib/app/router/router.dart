import 'package:flutter/foundation.dart';
import 'package:flutter_riverpod/flutter_riverpod.dart';
import 'package:go_router/go_router.dart';
import '../../features/auth/presentation/auth_notifier.dart';
import '../../features/auth/presentation/login_screen.dart';
import '../../features/company/presentation/company_selection_screen.dart';
import '../../features/dashboard/presentation/dashboard_shell.dart';

class _RouterRefreshNotifier extends ChangeNotifier {
  void refresh() => notifyListeners();
}

final routerProvider = Provider<GoRouter>((ref) {
  final refreshNotifier = _RouterRefreshNotifier();
  ref.listen<AuthStatus>(
    authNotifierProvider.select((s) => s.status),
    (prev, next) {
      if (prev != next) {
        refreshNotifier.refresh();
      }
    },
  );
  ref.onDispose(refreshNotifier.dispose);

  final router = GoRouter(
    initialLocation: '/login',
    refreshListenable: refreshNotifier,
    redirect: (context, state) {
      final authStatus = ref.read(authNotifierProvider).status;
      final isFullyAuth = authStatus == AuthStatus.authenticated;
      final isAuthNoContext = authStatus == AuthStatus.authenticatedNoContext;
      final isLoggingIn = state.matchedLocation == '/login';
      final isCompanySelection = state.matchedLocation == '/company-selection';

      // Still initializing, don't redirect yet
      if (authStatus == AuthStatus.initial) return null;

      if (!isFullyAuth && !isAuthNoContext && !isLoggingIn) {
        return '/login';
      }

      if (isAuthNoContext && !isCompanySelection) {
        return '/company-selection';
      }

      if (isFullyAuth && (isLoggingIn || isCompanySelection)) {
        return '/app';
      }

      return null;
    },
    routes: [
      GoRoute(
        path: '/login',
        builder: (context, state) => const LoginScreen(),
      ),
      GoRoute(
        path: '/company-selection',
        builder: (context, state) => const CompanySelectionScreen(),
      ),
      GoRoute(
        path: '/app',
        builder: (context, state) => const DashboardShell(),
      ),
    ],
  );
  ref.onDispose(router.dispose);
  return router;
});
