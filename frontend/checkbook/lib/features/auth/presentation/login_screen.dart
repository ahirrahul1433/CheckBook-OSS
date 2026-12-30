import 'package:material_ui/material_ui.dart';
import 'package:flutter/services.dart';
import 'package:flutter_riverpod/flutter_riverpod.dart';
import '../../../app/theme/theme.dart';
import '../../../core/constants/app_version.dart';
import '../../../core/network/api_url_resolver.dart';
import '../../../core/network/dio_client.dart';
import '../../../core/widgets/server_settings_dialog.dart';
import '../data/auth_repository.dart';
import '../domain/auth_models.dart';
import 'auth_notifier.dart';

class LoginScreen extends ConsumerStatefulWidget {
  const LoginScreen({super.key});

  @override
  ConsumerState<LoginScreen> createState() => _LoginScreenState();
}

class _LoginScreenState extends ConsumerState<LoginScreen> {
  final _formKey = GlobalKey<FormState>();
  final _usernameController = TextEditingController();
  final _passwordController = TextEditingController();
  final _usernameFocus = FocusNode();
  final _passwordFocus = FocusNode();
  bool _obscurePassword = true;
  bool _rememberMe = false; // UI toggle, persistent securely implemented later if backed by token design
  bool _isLoading = false;

  @override
  void dispose() {
    _usernameController.dispose();
    _passwordController.dispose();
    _usernameFocus.dispose();
    _passwordFocus.dispose();
    super.dispose();
  }

  Future<void> _submit() async {
    if (!_formKey.currentState!.validate()) return;

    setState(() => _isLoading = true);
    try {
      await ref.read(authNotifierProvider.notifier).login(
        _usernameController.text.trim(),
        _passwordController.text,
      );
    } finally {
      if (mounted) {
        setState(() => _isLoading = false);
      }
    }
  }

  Future<void> _openServerSettingsDialog() async {
    await showServerSettingsDialog(context, ref);
  }

  void _fillDemoCredentials(DemoInfo demoInfo) {
    _usernameController.text = demoInfo.username!.trim();
    _passwordController.text = demoInfo.password!;
    ref.read(authNotifierProvider.notifier).clearLoginError();
  }

  @override
  Widget build(BuildContext context) {
    final authState = ref.watch(authNotifierProvider);
    final urlResolution = ref.watch(apiUrlResolutionProvider);
    final visibleLoginError = authState.loginError ?? authState.sessionError;

    return CallbackShortcuts(
      bindings: {
        const SingleActivator(LogicalKeyboardKey.arrowDown): () {
          if (_usernameFocus.hasFocus) {
            _passwordFocus.requestFocus();
          } else {
            FocusScope.of(context).nextFocus();
          }
        },
        const SingleActivator(LogicalKeyboardKey.arrowUp): () {
          if (_passwordFocus.hasFocus) {
            _usernameFocus.requestFocus();
          } else {
            FocusScope.of(context).previousFocus();
          }
        },
      },
      child: Scaffold(
        backgroundColor: Theme.of(context).colorScheme.surfaceContainerLowest,
        body: LayoutBuilder(
          builder: (context, constraints) {
            final isWide = constraints.maxWidth >= 900;
            final formCard = _buildLoginCard(
              context,
              urlResolution,
              visibleLoginError,
            );

            if (isWide) {
              return Row(
                children: [
                  Expanded(
                    flex: 44,
                    child: _buildBrandPanel(),
                  ),
                  Expanded(
                    flex: 56,
                    child: Container(
                      color:
                          Theme.of(context).colorScheme.surfaceContainerLowest,
                      child: Center(
                        child: SingleChildScrollView(
                          padding: const EdgeInsets.all(32),
                          child: formCard,
                        ),
                      ),
                    ),
                  ),
                ],
              );
            }

            return Container(
              width: double.infinity,
              height: double.infinity,
              color: Theme.of(context).colorScheme.surfaceContainerLowest,
              child: Center(
                child: SingleChildScrollView(
                  padding: const EdgeInsets.symmetric(
                    horizontal: 16,
                    vertical: 24,
                  ),
                  child: formCard,
                ),
              ),
            );
          },
        ),
      ),
    );
  }

  Widget _buildBrandPanel() {
    return Container(
      decoration: const BoxDecoration(
        gradient: LinearGradient(
          begin: Alignment.topLeft,
          end: Alignment.bottomRight,
          colors: [AppTheme.cobaltDeep, AppTheme.primaryBlue],
        ),
      ),
      child: LayoutBuilder(
        builder: (context, panelConstraints) {
          return SingleChildScrollView(
            padding: const EdgeInsets.fromLTRB(44, 40, 44, 32),
            child: ConstrainedBox(
              constraints: BoxConstraints(
                minHeight: (panelConstraints.maxHeight - 72).clamp(0.0, double.infinity),
              ),
              child: IntrinsicHeight(
                child: Column(
                  crossAxisAlignment: CrossAxisAlignment.start,
                  children: [
                    Image.asset(
                      'assets/branding/checkbook-logo-on-cobalt.png',
                      height: 38,
                      fit: BoxFit.contain,
                      alignment: Alignment.centerLeft,
                      filterQuality: FilterQuality.medium,
                      errorBuilder: (_, _, _) => const Text(
                        'CheckBook',
                        style: TextStyle(
                          color: Colors.white,
                          fontSize: 22,
                          fontWeight: FontWeight.w800,
                        ),
                      ),
                    ),
                    const Spacer(),
                    const SizedBox(height: 32),
                    const Text(
                      'Smart Accounting.\nVerified Every Entry.',
                      style: TextStyle(
                        color: Colors.white,
                        fontSize: 34,
                        fontWeight: FontWeight.w800,
                        height: 1.18,
                        letterSpacing: -0.5,
                      ),
                    ),
                    const SizedBox(height: 16),
                    Text(
                      'Unified ledger, GST billing, inventory & real-time business reports in one fast OS.',
                      style: TextStyle(
                        color: Colors.white.withValues(alpha: 0.86),
                        fontSize: 15,
                        height: 1.5,
                      ),
                    ),
                    const SizedBox(height: 24),
                    Wrap(
                      spacing: 10,
                      runSpacing: 10,
                      children: [
                        for (final pill in const [
                          'Accounting',
                          'Inventory',
                          'GST Reports',
                        ])
                          Container(
                            padding: const EdgeInsets.symmetric(
                              horizontal: 14,
                              vertical: 7,
                            ),
                            decoration: BoxDecoration(
                              color: Colors.white.withValues(alpha: 0.14),
                              borderRadius: BorderRadius.circular(20),
                              border: Border.all(
                                color: Colors.white.withValues(alpha: 0.24),
                              ),
                            ),
                            child: Text(
                              pill,
                              style: const TextStyle(
                                color: Colors.white,
                                fontSize: 12.5,
                                fontWeight: FontWeight.w600,
                              ),
                            ),
                          ),
                      ],
                    ),
                    const SizedBox(height: 32),
                    const Spacer(),
                    ClipRRect(
                      borderRadius: BorderRadius.circular(999),
                      child: Container(
                        height: 5,
                        decoration: BoxDecoration(
                          border: Border.all(
                            color: Colors.white.withValues(alpha: 0.2),
                            width: 0.5,
                          ),
                          borderRadius: BorderRadius.circular(999),
                        ),
                        child: Row(
                          children: [
                            Expanded(
                              flex: 60,
                              child: Container(color: AppTheme.primaryBlue),
                            ),
                            Expanded(
                              flex: 30,
                              child: Container(color: AppTheme.emeraldVerified),
                            ),
                            Expanded(
                              flex: 10,
                              child: Container(color: AppTheme.coralAccent),
                            ),
                          ],
                        ),
                      ),
                    ),
                  ],
                ),
              ),
            ),
          );
        },
      ),
    );
  }

  Widget _buildLoginCard(
    BuildContext context,
    ApiUrlResolution urlResolution,
    String? visibleLoginError,
  ) {
    final theme = Theme.of(context);
    final colorScheme = theme.colorScheme;
    final isDark = theme.brightness == Brightness.dark;
    final demoInfo = ref.watch(demoInfoProvider).asData?.value;

    return ConstrainedBox(
      constraints: const BoxConstraints(maxWidth: 420),
      child: Card(
        color: colorScheme.surface,
        elevation: isDark ? 0 : 2,
        shadowColor: AppTheme.primaryNavy.withValues(alpha: 0.08),
        shape: RoundedRectangleBorder(
          borderRadius: BorderRadius.circular(16),
          side: BorderSide(
            color: isDark ? AppTheme.darkBorder : colorScheme.outlineVariant,
          ),
        ),
        child: Padding(
          padding: const EdgeInsets.all(28.0),
          child: Form(
            key: _formKey,
            child: Column(
              mainAxisSize: MainAxisSize.min,
              crossAxisAlignment: CrossAxisAlignment.stretch,
              children: [
                Stack(
                  alignment: Alignment.center,
                  children: [
                    Center(
                      child: Image.asset(
                        'assets/branding/checkbook-logo-stacked-light.png',
                        height: 84,
                        fit: BoxFit.contain,
                        filterQuality: FilterQuality.medium,
                        errorBuilder: (_, _, _) => const Icon(
                          Icons.account_balance,
                          size: 64,
                          color: AppTheme.primaryNavy,
                        ),
                      ),
                    ),
                    if (!urlResolution.isSameOriginWeb)
                      Positioned(
                        top: 0,
                        right: 0,
                        child: IconButton(
                          key: const Key('server_settings_button'),
                          icon: const Icon(Icons.settings_outlined, size: 20),
                          tooltip: 'Server URL Settings',
                          onPressed: _openServerSettingsDialog,
                        ),
                      ),
                  ],
                ),
                const SizedBox(height: 10),
                Text(
                  'CHECKBOOK ERP',
                  textAlign: TextAlign.center,
                  style: TextStyle(
                    color: colorScheme.onSurfaceVariant,
                    fontSize: 11.5,
                    fontWeight: FontWeight.w700,
                    letterSpacing: 1.8,
                  ),
                ),
                const SizedBox(height: 24),
                if (urlResolution.requiresConfiguration)
                  Container(
                    padding: const EdgeInsets.all(12),
                    margin: const EdgeInsets.only(bottom: 16),
                    decoration: BoxDecoration(
                      color: Colors.amber.shade50,
                      border: Border.all(color: Colors.amber.shade300),
                      borderRadius: BorderRadius.circular(8),
                    ),
                    child: Text(
                      'Server URL is not configured. Tap the gear icon above to set your ERP server URL (e.g. https://your-app.onrender.com/api/).',
                      style: TextStyle(color: Colors.amber.shade900, fontSize: 13),
                      textAlign: TextAlign.center,
                    ),
                  ),
                if (visibleLoginError != null)
                  Container(
                    padding: const EdgeInsets.all(12),
                    margin: const EdgeInsets.only(bottom: 16),
                    decoration: BoxDecoration(
                      color: AppTheme.coralSoft,
                      border: Border.all(
                        color: AppTheme.coralAccent.withValues(alpha: 0.4),
                      ),
                      borderRadius: BorderRadius.circular(8),
                    ),
                    child: Text(
                      visibleLoginError,
                      style: const TextStyle(color: AppTheme.coralDeep),
                      textAlign: TextAlign.center,
                    ),
                  ),
                TextFormField(
                  controller: _usernameController,
                  focusNode: _usernameFocus,
                  autofocus: true,
                  autocorrect: false,
                  enableSuggestions: false,
                  textCapitalization: TextCapitalization.none,
                  onChanged: (_) =>
                      ref.read(authNotifierProvider.notifier).clearLoginError(),
                  decoration: const InputDecoration(
                    labelText: 'Username',
                    prefixIcon: Icon(Icons.person_outline),
                  ),
                  textInputAction: TextInputAction.next,
                  onFieldSubmitted: (_) => _passwordFocus.requestFocus(),
                  validator: (value) {
                    if (value == null || value.trim().isEmpty) {
                      return 'Please enter username';
                    }
                    return null;
                  },
                ),
                const SizedBox(height: 16),
                TextFormField(
                  controller: _passwordController,
                  focusNode: _passwordFocus,
                  autocorrect: false,
                  enableSuggestions: false,
                  textCapitalization: TextCapitalization.none,
                  onChanged: (_) =>
                      ref.read(authNotifierProvider.notifier).clearLoginError(),
                  decoration: InputDecoration(
                    labelText: 'Password',
                    prefixIcon: const Icon(Icons.lock_outline),
                    suffixIcon: IconButton(
                      icon: Icon(
                        _obscurePassword
                            ? Icons.visibility_off
                            : Icons.visibility,
                      ),
                      onPressed: () {
                        setState(() => _obscurePassword = !_obscurePassword);
                      },
                    ),
                  ),
                  obscureText: _obscurePassword,
                  textInputAction: TextInputAction.done,
                  onFieldSubmitted: (_) => _submit(),
                  validator: (value) {
                    if (value == null || value.isEmpty) {
                      return 'Please enter password';
                    }
                    return null;
                  },
                ),
                const SizedBox(height: 12),
                Row(
                  children: [
                    Checkbox(
                      value: _rememberMe,
                      onChanged: (value) {
                        setState(() => _rememberMe = value ?? false);
                      },
                    ),
                    const Text('Remember Me'),
                  ],
                ),
                const SizedBox(height: 20),
                SizedBox(
                  width: double.infinity,
                  height: 48,
                  child: ElevatedButton(
                    onPressed: _isLoading ? null : _submit,
                    child: _isLoading
                        ? const SizedBox(
                            height: 20,
                            width: 20,
                            child: CircularProgressIndicator(
                              strokeWidth: 2,
                              color: Colors.white,
                            ),
                          )
                        : const Text('LOGIN'),
                  ),
                ),
                if (demoInfo != null && demoInfo.isUsable) ...[
                  const SizedBox(height: 10),
                  SizedBox(
                    width: double.infinity,
                    height: 42,
                    child: OutlinedButton.icon(
                      key: const Key('demo_fill_button'),
                      onPressed: _isLoading
                          ? null
                          : () => _fillDemoCredentials(demoInfo),
                      icon: const Icon(Icons.play_circle_outline, size: 18),
                      label: Text(
                        'Try ${demoInfo.companyName?.trim().isNotEmpty == true ? demoInfo.companyName!.trim() : 'Demo Traders'} (1-Click Fill)',
                        overflow: TextOverflow.ellipsis,
                      ),
                      style: OutlinedButton.styleFrom(
                        foregroundColor: colorScheme.primary,
                        side: BorderSide(
                          color: colorScheme.primary.withValues(alpha: 0.38),
                        ),
                        shape: RoundedRectangleBorder(
                          borderRadius: BorderRadius.circular(10),
                        ),
                      ),
                    ),
                  ),
                ],
                const SizedBox(height: 18),
                Center(
                  child: Container(
                    padding: const EdgeInsets.symmetric(
                      horizontal: 10,
                      vertical: 5,
                    ),
                    decoration: BoxDecoration(
                      color: AppTheme.emeraldSoft.withValues(alpha: 0.55),
                      borderRadius: BorderRadius.circular(20),
                      border: Border.all(
                        color: AppTheme.emeraldVerified.withValues(alpha: 0.35),
                      ),
                    ),
                    child: Row(
                      mainAxisSize: MainAxisSize.min,
                      children: [
                        const Icon(
                          Icons.verified_outlined,
                          size: 14,
                          color: AppTheme.statusSuccess,
                        ),
                        const SizedBox(width: 6),
                        Flexible(
                          child: Text(
                            'Cloud Verified · v$kAppVersion',
                            overflow: TextOverflow.ellipsis,
                            style: TextStyle(
                              color: colorScheme.onSurface,
                              fontSize: 11.5,
                              fontWeight: FontWeight.w600,
                            ),
                          ),
                        ),
                      ],
                    ),
                  ),
                ),
              ],
            ),
          ),
        ),
      ),
    );
  }
}
