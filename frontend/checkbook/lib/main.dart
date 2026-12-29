import 'dart:ui' show AppExitResponse;
import 'package:flutter/foundation.dart'
    show TargetPlatform, debugPrint, defaultTargetPlatform, kIsWeb;
import 'package:flutter/services.dart'
    show MethodCall, MethodChannel, MissingPluginException;
import 'package:material_ui/material_ui.dart';
import 'package:flutter_riverpod/flutter_riverpod.dart';
import 'app/router/router.dart';
import 'app/theme/theme.dart';
import 'core/services/local_engine_supervisor.dart';
import 'core/shortcuts/enter_to_next_handler.dart';
import 'core/storage/ui_preferences_storage.dart';
import 'features/auth/presentation/auth_notifier.dart';
import 'features/settings/data/cloud_backup_repository.dart';

void main() {
  runApp(const ProviderScope(child: CheckbookApp()));
}

class CheckbookApp extends ConsumerStatefulWidget {
  const CheckbookApp({super.key});

  @override
  ConsumerState<CheckbookApp> createState() => _CheckbookAppState();
}

class _CheckbookAppState extends ConsumerState<CheckbookApp> {
  static const MethodChannel _windowCloseChannel = MethodChannel(
    'checkbook/window_close',
  );

  AppLifecycleListener? _lifecycleListener;
  bool _isShuttingDown = false;
  bool _showClosingOverlay = false;
  bool _engineReady = !LocalEngineSupervisor.instance.hasBundledEngine;
  String _engineStatus = 'Starting local database...';
  String? _engineError;

  bool get _isWindowsDesktop =>
      !kIsWeb && defaultTargetPlatform == TargetPlatform.windows;

  @override
  void initState() {
    super.initState();
    EnterToNextHandler.instance.install();
    _lifecycleListener = AppLifecycleListener(
      onExitRequested: _handleExitRequested,
    );
    if (_isWindowsDesktop) {
      _windowCloseChannel.setMethodCallHandler(_handleNativeWindowClose);
      _enableWindowsCloseIntercept();
    }
    if (!_engineReady) {
      _bootLocalEngine();
    }
  }

  Future<void> _bootLocalEngine() async {
    if (mounted) {
      setState(() {
        _engineError = null;
        _engineStatus = 'Starting local database...';
      });
    }
    try {
      await LocalEngineSupervisor.instance.ensureStarted(
        onStatus: (status) {
          if (mounted) {
            setState(() => _engineStatus = status);
          }
        },
      );
      if (mounted) {
        setState(() => _engineReady = true);
      }
    } catch (e) {
      debugPrint('CheckBook local engine startup failed: $e');
      if (mounted) {
        setState(() => _engineError = e.toString());
      }
    }
  }

  Future<void> _enableWindowsCloseIntercept() async {
    try {
      await _windowCloseChannel.invokeMethod<void>('enableCloseIntercept');
    } on MissingPluginException {
      // Safe no-op in widget tests or non-native hosts.
    } catch (_) {
      // Ignore channel setup errors so app startup is never blocked.
    }
  }

  Future<void> _handleNativeWindowClose(MethodCall call) async {
    if (call.method != 'onWindowClose') {
      return;
    }
    if (_isShuttingDown) {
      return;
    }

    _isShuttingDown = true;
    final authState = ref.read(authNotifierProvider);
    final isLoggedIn =
        authState.status == AuthStatus.authenticated ||
        authState.status == AuthStatus.authenticatedNoContext;

    try {
      if (isLoggedIn) {
        if (mounted) {
          setState(() => _showClosingOverlay = true);
        }
        await _performShutdownBackup();
      }
    } finally {
      try {
        await LocalEngineSupervisor.instance.shutdown();
      } catch (e) {
        debugPrint('CheckBook local engine shutdown warning: $e');
      }
      try {
        await _windowCloseChannel.invokeMethod<void>('confirmClose');
      } catch (_) {
        // Ignore if window is already tearing down.
      }
      _isShuttingDown = false;
    }
  }

  Future<void> _performShutdownBackup() async {
    try {
      await ref
          .read(cloudBackupRepositoryProvider)
          .runShutdownBackup()
          .timeout(const Duration(seconds: 90));
    } catch (e) {
      debugPrint('CheckBook shutdown backup error: $e');
    }
  }

  Future<AppExitResponse> _handleExitRequested() async {
    if (_isShuttingDown) {
      return AppExitResponse.cancel;
    }

    final authState = ref.read(authNotifierProvider);
    final isLoggedIn =
        authState.status == AuthStatus.authenticated ||
        authState.status == AuthStatus.authenticatedNoContext;

    if (!isLoggedIn) {
      try {
        await LocalEngineSupervisor.instance.shutdown();
      } catch (e) {
        debugPrint('CheckBook local engine shutdown warning: $e');
      }
      return AppExitResponse.exit;
    }

    _isShuttingDown = true;
    try {
      if (mounted) {
        setState(() => _showClosingOverlay = true);
      }
      await _performShutdownBackup();
    } finally {
      try {
        await LocalEngineSupervisor.instance.shutdown();
      } catch (e) {
        debugPrint('CheckBook local engine shutdown warning: $e');
      }
      _isShuttingDown = false;
    }
    return AppExitResponse.exit;
  }

  @override
  void dispose() {
    if (_isWindowsDesktop) {
      _windowCloseChannel.setMethodCallHandler(null);
    }
    _lifecycleListener?.dispose();
    EnterToNextHandler.instance.dispose();
    super.dispose();
  }

  @override
  Widget build(BuildContext context) {
    final uiPrefs = ref.watch(uiPreferencesProvider);
    if (!_engineReady) {
      final splashTheme = AppTheme.buildTheme(
        brightness: Brightness.light,
        compact: uiPrefs.isCompactDensity,
      );
      final splashDarkTheme = AppTheme.buildTheme(
        brightness: Brightness.dark,
        compact: uiPrefs.isCompactDensity,
      );
      return MaterialApp(
        title: 'CheckBook — AI Accounting OS',
        theme: splashTheme,
        darkTheme: splashDarkTheme,
        themeMode: uiPrefs.themeMode,
        debugShowCheckedModeBanner: false,
        home: Builder(
          builder: (ctx) {
            final theme = Theme.of(ctx);
            final cs = theme.colorScheme;
            final isDark = theme.brightness == Brightness.dark;
            return Scaffold(
              backgroundColor: isDark
                  ? cs.surfaceContainerLowest
                  : AppTheme.bgPage,
              body: Center(
                child: ConstrainedBox(
                  constraints: const BoxConstraints(maxWidth: 440),
                  child: Card(
                    elevation: 6,
                    shadowColor: AppTheme.primaryNavy.withValues(alpha: 0.10),
                    shape: RoundedRectangleBorder(
                      borderRadius: BorderRadius.circular(16),
                      side: BorderSide(
                        color: isDark ? AppTheme.darkBorder : cs.outlineVariant,
                      ),
                    ),
                    child: Padding(
                      padding: const EdgeInsets.symmetric(
                        horizontal: 32,
                        vertical: 32,
                      ),
                      child: Column(
                        mainAxisSize: MainAxisSize.min,
                        children: [
                          Image.asset(
                            'assets/branding/checkbook-logo-stacked-light.png',
                            height: 88,
                            fit: BoxFit.contain,
                            filterQuality: FilterQuality.medium,
                            errorBuilder: (_, _, _) => Image.asset(
                              'assets/branding/checkbook-logo-light.png',
                              height: 52,
                              fit: BoxFit.contain,
                              errorBuilder: (_, _, _) => const Icon(
                                Icons.account_balance,
                                size: 56,
                                color: AppTheme.primaryNavy,
                              ),
                            ),
                          ),
                          const SizedBox(height: 12),
                          Text(
                            'AI Accounting & ERP OS',
                            style: theme.textTheme.bodySmall?.copyWith(
                              color: cs.onSurfaceVariant,
                              fontWeight: FontWeight.w500,
                              letterSpacing: 0.3,
                            ),
                          ),
                          const SizedBox(height: 24),
                          if (_engineError == null) ...[
                            ClipRRect(
                              borderRadius: BorderRadius.circular(999),
                              child: SizedBox(
                                width: 220,
                                child: LinearProgressIndicator(
                                  minHeight: 4,
                                  backgroundColor: cs.surfaceContainerHighest,
                                  valueColor: AlwaysStoppedAnimation<Color>(
                                    cs.primary,
                                  ),
                                ),
                              ),
                            ),
                            const SizedBox(height: 14),
                            Text(
                              _engineStatus,
                              textAlign: TextAlign.center,
                              style: theme.textTheme.bodyMedium?.copyWith(
                                fontWeight: FontWeight.w600,
                                color: cs.onSurface,
                              ),
                            ),
                          ] else ...[
                            const Icon(
                              Icons.error_outline,
                              color: AppTheme.statusError,
                              size: 36,
                            ),
                            const SizedBox(height: 12),
                            Text(
                              _engineError!,
                              textAlign: TextAlign.center,
                              style: const TextStyle(fontSize: 13),
                            ),
                            const SizedBox(height: 18),
                            FilledButton.icon(
                              onPressed: _bootLocalEngine,
                              icon: const Icon(Icons.refresh),
                              label: const Text('Retry Startup'),
                            ),
                          ],
                        ],
                      ),
                    ),
                  ),
                ),
              ),
            );
          },
        ),
      );
    }

    final router = ref.watch(routerProvider);

    return MaterialApp.router(
      title: 'CheckBook — AI Accounting OS',
      theme: AppTheme.buildTheme(
        brightness: Brightness.light,
        compact: uiPrefs.isCompactDensity,
      ),
      darkTheme: AppTheme.buildTheme(
        brightness: Brightness.dark,
        compact: uiPrefs.isCompactDensity,
      ),
      themeMode: uiPrefs.themeMode,
      routerConfig: router,
      debugShowCheckedModeBanner: false,
      builder: (context, child) {
        if (!_showClosingOverlay) {
          return child ?? const SizedBox.shrink();
        }
        return Stack(
          children: [
            child ?? const SizedBox.shrink(),
            const Positioned.fill(
              child: ColoredBox(
                color: Colors.black54,
                child: Center(
                  child: Card(
                    elevation: 8,
                    child: Padding(
                      padding: EdgeInsets.symmetric(
                        horizontal: 28,
                        vertical: 22,
                      ),
                      child: Row(
                        mainAxisSize: MainAxisSize.min,
                        children: [
                          SizedBox(
                            width: 22,
                            height: 22,
                            child: CircularProgressIndicator(strokeWidth: 2.5),
                          ),
                          SizedBox(width: 16),
                          Text(
                            'Saving encrypted backup before closing...',
                            style: TextStyle(
                              fontSize: 15,
                              fontWeight: FontWeight.w600,
                            ),
                          ),
                        ],
                      ),
                    ),
                  ),
                ),
              ),
            ),
          ],
        );
      },
    );
  }
}
