import 'package:flutter/services.dart';
import 'package:flutter_riverpod/flutter_riverpod.dart';
import 'package:material_ui/material_ui.dart';
import 'package:phosphoricons_flutter/phosphoricons_flutter.dart';
import 'package:printing/printing.dart';
import 'package:url_launcher/url_launcher.dart';

import '../../../app/theme/theme.dart';
import '../../../core/constants/app_version.dart';
import '../../../core/l10n/app_strings.dart';
import '../../../core/network/api_error.dart';
import '../../../core/services/app_update_service.dart';
import '../../../core/widgets/app_update_dialog.dart';
import '../../../core/shortcuts/app_shortcuts.dart';
import '../../../core/storage/ui_preferences_storage.dart';
import '../../../core/utils/file_save.dart';
import '../../ai/presentation/ai_settings_screen.dart';
import '../../auth/presentation/auth_notifier.dart';
import '../../company/presentation/company_master_controller.dart';
import '../../import/domain/import_models.dart';
import '../../import/presentation/xml_migration_dialog.dart';
import '../data/backup_repository.dart';
import '../data/billing_preferences_storage.dart';
import '../data/settings_repository.dart';
import 'bill_format_designer_tab.dart';
import 'numbering_series_tab.dart';
import 'widgets/google_drive_backup_card.dart';

class SettingsScreen extends ConsumerStatefulWidget {
  const SettingsScreen({super.key, this.initialTab = 0});

  final int initialTab;

  @override
  ConsumerState<SettingsScreen> createState() => _SettingsScreenState();
}

class _SettingsScreenState extends ConsumerState<SettingsScreen> {
  final _formKey = GlobalKey<FormState>();
  final _currentPassCtrl = TextEditingController();
  final _newPassCtrl = TextEditingController();
  final _confirmPassCtrl = TextEditingController();
  bool _saving = false;
  bool _backingUp = false;
  bool _obscureCurrent = true;
  bool _obscureNew = true;
  bool _checkingUpdate = false;
  bool _updateCheckAttempted = false;
  late int _selectedTab;

  @override
  void initState() {
    super.initState();
    _selectedTab = widget.initialTab.clamp(0, 3);
  }

  @override
  void didUpdateWidget(covariant SettingsScreen oldWidget) {
    super.didUpdateWidget(oldWidget);
    if (oldWidget.initialTab != widget.initialTab) {
      _selectedTab = widget.initialTab.clamp(0, 3);
    }
  }

  @override
  void dispose() {
    _currentPassCtrl.dispose();
    _newPassCtrl.dispose();
    _confirmPassCtrl.dispose();
    super.dispose();
  }

  Future<void> _submitChangePassword() async {
    if (!_formKey.currentState!.validate()) return;
    setState(() => _saving = true);

    try {
      await ref
          .read(settingsRepositoryProvider)
          .changePassword(
            currentPassword: _currentPassCtrl.text,
            newPassword: _newPassCtrl.text,
          );
      if (!mounted) return;
      _currentPassCtrl.clear();
      _newPassCtrl.clear();
      _confirmPassCtrl.clear();
      ScaffoldMessenger.of(context).showSnackBar(
        const SnackBar(
          backgroundColor: AppTheme.statusSuccess,
          content: Text('Password updated successfully.'),
        ),
      );
    } catch (e) {
      if (!mounted) return;
      ScaffoldMessenger.of(context).showSnackBar(
        SnackBar(
          backgroundColor: AppTheme.statusError,
          content: Text(
            toApiException(e, fallback: 'Failed to update password.').message,
          ),
        ),
      );
    } finally {
      if (mounted) setState(() => _saving = false);
    }
  }

  Widget _buildAppUpdateCard(BuildContext context) {
    final s = ref.watch(appStringsProvider);
    final updateAsync = ref.watch(appUpdateProvider);
    final info = updateAsync.asData?.value;
    final theme = Theme.of(context);
    final secondaryColor = theme.colorScheme.onSurfaceVariant;

    String? statusText;
    Color statusColor = secondaryColor;
    if (info != null) {
      if (info.hasUpdate) {
        statusText = 'Update available: v${info.latestVersion}';
        statusColor = AppTheme.statusSuccess;
      } else {
        statusText = s.youAreOnLatestVersion;
        statusColor = AppTheme.statusSuccess;
      }
    } else if (_updateCheckAttempted && !updateAsync.isLoading) {
      statusText = s.youAreOnLatestVersion;
    }

    return Card(
      key: const ValueKey('settings_app_update_card'),
      child: Padding(
        padding: const EdgeInsets.all(20),
        child: Column(
          crossAxisAlignment: CrossAxisAlignment.start,
          children: [
            Row(
              children: [
                const Icon(
                  Icons.system_update_alt_outlined,
                  size: 20,
                  color: AppTheme.primaryBlue,
                ),
                const SizedBox(width: 8),
                Expanded(
                  child: Text(
                    s.appVersionAndUpdates,
                    style: const TextStyle(
                      fontSize: 16,
                      fontWeight: FontWeight.w600,
                    ),
                  ),
                ),
              ],
            ),
            const SizedBox(height: 10),
            Text(
              'Current Version: v$kAppVersion (Build $kAppBuildNumber)',
              style: TextStyle(
                fontSize: 13.5,
                fontWeight: FontWeight.w500,
                color: theme.colorScheme.onSurface,
              ),
            ),
            if (statusText != null) ...[
              const SizedBox(height: 6),
              Text(
                statusText,
                style: TextStyle(
                  fontSize: 13,
                  fontWeight: FontWeight.w600,
                  color: statusColor,
                ),
              ),
            ],
            if (info != null &&
                info.hasUpdate &&
                info.releaseNotes.trim().isNotEmpty) ...[
              const SizedBox(height: 4),
              Text(
                info.releaseNotes,
                style: TextStyle(fontSize: 12.5, color: secondaryColor),
              ),
            ],
            const SizedBox(height: 14),
            Wrap(
              spacing: 10,
              runSpacing: 8,
              children: [
                OutlinedButton.icon(
                  key: const ValueKey('settings_check_updates_btn'),
                  onPressed: _checkingUpdate
                      ? null
                      : () async {
                          setState(() {
                            _checkingUpdate = true;
                            _updateCheckAttempted = true;
                          });
                          try {
                            await ref
                                .read(appUpdateProvider.notifier)
                                .checkForUpdates();
                          } finally {
                            if (mounted) {
                              setState(() => _checkingUpdate = false);
                            }
                          }
                        },
                  icon: _checkingUpdate
                      ? const SizedBox(
                          width: 14,
                          height: 14,
                          child: CircularProgressIndicator(strokeWidth: 2),
                        )
                      : const Icon(Icons.refresh, size: 16),
                  label: Text(s.checkForUpdates),
                ),
                if (info != null && info.hasUpdate)
                  ElevatedButton.icon(
                    key: const ValueKey('settings_download_update_btn'),
                    onPressed: () async {
                      if (AppUpdateService.isWindowsDesktop &&
                          info.directDownloadAvailable) {
                        await showAppUpdateDialog(context, ref, info);
                        return;
                      }
                      final uri = Uri.tryParse(info.windowsDownloadUrl);
                      if (uri != null) {
                        await launchUrl(
                          uri,
                          mode: LaunchMode.externalApplication,
                        );
                      }
                    },
                    icon: Icon(
                      AppUpdateService.isWindowsDesktop &&
                              info.directDownloadAvailable
                          ? Icons.system_update_alt
                          : Icons.download_outlined,
                      size: 16,
                    ),
                    label: Text(
                      AppUpdateService.isWindowsDesktop &&
                              info.directDownloadAvailable
                          ? 'Download & Install'
                          : s.downloadUpdate,
                    ),
                  ),
              ],
            ),
          ],
        ),
      ),
    );
  }

  Future<void> _downloadBackup() async {
    setState(() => _backingUp = true);
    try {
      final result = await ref
          .read(settingsRepositoryProvider)
          .downloadCompanyBackup();
      await Printing.sharePdf(bytes: result.bytes, filename: result.fileName);
      if (!mounted) return;
      ScaffoldMessenger.of(context).showSnackBar(
        SnackBar(
          backgroundColor: AppTheme.statusSuccess,
          content: Text(
            'Backup ready (${result.bytes.length} bytes): ${result.fileName}',
          ),
        ),
      );
    } catch (e) {
      if (!mounted) return;
      ScaffoldMessenger.of(context).showSnackBar(
        SnackBar(
          backgroundColor: AppTheme.statusError,
          content: Text(toApiException(e, fallback: 'Backup failed.').message),
        ),
      );
    } finally {
      if (mounted) setState(() => _backingUp = false);
    }
  }

  @override
  Widget build(BuildContext context) {
    final authState = ref.watch(authNotifierProvider);
    final user = authState.user;
    final ctx = authState.activeContext;
    final fy = ctx?.financialYear;
    final fyLabel = fy != null
        ? (fy['yearName'] ?? fy['name'] ?? fy['code'] ?? 'Active')
        : '—';

    return CallbackShortcuts(
      bindings: {
        const SingleActivator(
          LogicalKeyboardKey.keyB,
          alt: true,
          shift: true,
        ): () {
          if (!_backingUp) _downloadBackup();
        },
        const SingleActivator(
          LogicalKeyboardKey.keyM,
          alt: true,
          shift: true,
        ): () => showDialog<void>(
          context: context,
          builder: (_) => const _AuditTrailDialog(),
        ),
      },
      child: _selectedTab == 1
          ? Column(
              crossAxisAlignment: CrossAxisAlignment.start,
              children: [
                Padding(
                  padding: const EdgeInsets.fromLTRB(
                    AppTheme.pagePadding,
                    AppTheme.pagePadding,
                    AppTheme.pagePadding,
                    0,
                  ),
                  child: SingleChildScrollView(
                    scrollDirection: Axis.horizontal,
                    child: SegmentedButton<int>(
                      segments: const [
                        ButtonSegment(
                          value: 0,
                          label: Text('General, Backup & Audit'),
                        ),
                        ButtonSegment(
                          value: 2,
                          label: Text('Numbering Series'),
                        ),
                        ButtonSegment(
                          value: 3,
                          label: Text('Bill / Print Format'),
                        ),
                        ButtonSegment(value: 1, label: Text('AI Settings')),
                      ],
                      selected: {_selectedTab},
                      onSelectionChanged: (v) =>
                          setState(() => _selectedTab = v.first),
                    ),
                  ),
                ),
                const Expanded(child: AiSettingsScreen()),
              ],
            )
          : SingleChildScrollView(
              padding: const EdgeInsets.all(AppTheme.pagePadding),
              child: Column(
                crossAxisAlignment: CrossAxisAlignment.start,
                children: [
                  Text(
                    'Settings',
                    style: Theme.of(context).textTheme.headlineMedium,
                  ),
                  const SizedBox(height: 4),
                  Text(
                    'General settings, Numbering Series, AI Settings (BYOK), Backup & MCA Audit Trail.',
                    style: Theme.of(context).textTheme.bodyMedium,
                  ),
                  const SizedBox(height: 16),
                  SingleChildScrollView(
                    scrollDirection: Axis.horizontal,
                    child: SegmentedButton<int>(
                      segments: const [
                        ButtonSegment(
                          value: 0,
                          label: Text('General, Backup & Audit'),
                        ),
                        ButtonSegment(
                          value: 2,
                          label: Text('Numbering Series'),
                        ),
                        ButtonSegment(
                          value: 3,
                          label: Text('Bill / Print Format'),
                        ),
                        ButtonSegment(value: 1, label: Text('AI Settings')),
                      ],
                      selected: {_selectedTab},
                      onSelectionChanged: (v) =>
                          setState(() => _selectedTab = v.first),
                    ),
                  ),
                  const SizedBox(height: 20),
                  if (_selectedTab == 2)
                    const NumberingSeriesTab()
                  else if (_selectedTab == 3)
                    const BillFormatDesignerTab()
                  else ...[
                    // Appearance & Density Card
                    Card(
                      child: Padding(
                        padding: const EdgeInsets.all(20),
                        child: Builder(
                          builder: (context) {
                            final uiPrefs = ref.watch(uiPreferencesProvider);
                            final s = ref.watch(appStringsProvider);
                            return Column(
                              crossAxisAlignment: CrossAxisAlignment.start,
                              children: [
                                Text(
                                  s.appearanceAndLanguage,
                                  style: const TextStyle(
                                    fontSize: 16,
                                    fontWeight: FontWeight.w600,
                                  ),
                                ),
                                const SizedBox(height: 12),
                                LayoutBuilder(
                                  builder: (context, constraints) {
                                    final selector = SegmentedButton<ThemeMode>(
                                      key: const ValueKey(
                                        'settings_theme_mode_selector',
                                      ),
                                      segments: [
                                        ButtonSegment(
                                          value: ThemeMode.light,
                                          label: Text(s.light),
                                        ),
                                        ButtonSegment(
                                          value: ThemeMode.dark,
                                          label: Text(s.dark),
                                        ),
                                        ButtonSegment(
                                          value: ThemeMode.system,
                                          label: Text(s.system),
                                        ),
                                      ],
                                      selected: {uiPrefs.themeMode},
                                      onSelectionChanged: (sel) async {
                                        await ref
                                            .read(
                                              uiPreferencesProvider.notifier,
                                            )
                                            .setThemeMode(sel.first);
                                      },
                                    );
                                    final labelCol = Column(
                                      crossAxisAlignment:
                                          CrossAxisAlignment.start,
                                      children: [
                                        Text(
                                          s.themeMode,
                                          style: const TextStyle(
                                            fontWeight: FontWeight.w500,
                                          ),
                                        ),
                                        const SizedBox(height: 2),
                                        const Text(
                                          'Switch between Light, True Dark, or System appearance.',
                                          style: TextStyle(
                                            fontSize: 12,
                                            color: Colors.grey,
                                          ),
                                        ),
                                      ],
                                    );
                                    if (constraints.maxWidth < 500) {
                                      return Column(
                                        crossAxisAlignment:
                                            CrossAxisAlignment.start,
                                        children: [
                                          labelCol,
                                          const SizedBox(height: 10),
                                          selector,
                                        ],
                                      );
                                    }
                                    return Row(
                                      children: [
                                        Expanded(child: labelCol),
                                        const SizedBox(width: 12),
                                        selector,
                                      ],
                                    );
                                  },
                                ),
                                const Divider(height: 24),
                                SwitchListTile(
                                  key: const ValueKey(
                                    'settings_compact_density_toggle',
                                  ),
                                  contentPadding: EdgeInsets.zero,
                                  title: Text(s.pcCompactDensityMode),
                                  subtitle: const Text(
                                    'Tighter input fields, buttons, and table rows for high-density desktop entry.',
                                  ),
                                  value: uiPrefs.isCompactDensity,
                                  onChanged: (val) async {
                                    await ref
                                        .read(uiPreferencesProvider.notifier)
                                        .setCompactDensity(val);
                                  },
                                ),
                                const Divider(height: 24),
                                LayoutBuilder(
                                  builder: (context, constraints) {
                                    final langSelector =
                                        SegmentedButton<AppLanguage>(
                                          key: const ValueKey(
                                            'settings_language_selector',
                                          ),
                                          segments: const [
                                            ButtonSegment(
                                              value: AppLanguage.en,
                                              label: Text('English'),
                                            ),
                                            ButtonSegment(
                                              value: AppLanguage.gu,
                                              label: Text('ગુજરાતી'),
                                            ),
                                          ],
                                          selected: {uiPrefs.language},
                                          onSelectionChanged: (sel) async {
                                            await ref
                                                .read(
                                                  uiPreferencesProvider
                                                      .notifier,
                                                )
                                                .setLanguage(sel.first);
                                          },
                                        );
                                    final langLabelCol = Column(
                                      crossAxisAlignment:
                                          CrossAxisAlignment.start,
                                      children: [
                                        Text(
                                          s.languageLabel,
                                          style: const TextStyle(
                                            fontWeight: FontWeight.w500,
                                          ),
                                        ),
                                        const SizedBox(height: 2),
                                        const Text(
                                          'Switch interface labels between English and Gujarati.',
                                          style: TextStyle(
                                            fontSize: 12,
                                            color: Colors.grey,
                                          ),
                                        ),
                                      ],
                                    );
                                    if (constraints.maxWidth < 500) {
                                      return Column(
                                        crossAxisAlignment:
                                            CrossAxisAlignment.start,
                                        children: [
                                          langLabelCol,
                                          const SizedBox(height: 10),
                                          langSelector,
                                        ],
                                      );
                                    }
                                    return Row(
                                      children: [
                                        Expanded(child: langLabelCol),
                                        const SizedBox(width: 12),
                                        langSelector,
                                      ],
                                    );
                                  },
                                ),
                              ],
                            );
                          },
                        ),
                      ),
                    ),
                    const SizedBox(height: 16),

                    // App Version & Updates Card
                    _buildAppUpdateCard(context),
                    const SizedBox(height: 16),

                    // Billing Preferences Card
                    Card(
                      child: Padding(
                        padding: const EdgeInsets.all(20),
                        child: Builder(
                          builder: (context) {
                            final billingPrefs = ref.watch(
                              billingPreferencesProvider,
                            );
                            final isGstCompany = ref.watch(
                              isGstCompanyProvider,
                            );
                            return Column(
                              crossAxisAlignment: CrossAxisAlignment.start,
                              children: [
                                const Text(
                                  'Billing Preferences',
                                  style: TextStyle(
                                    fontSize: 16,
                                    fontWeight: FontWeight.w600,
                                  ),
                                ),
                                const SizedBox(height: 12),
                                if (isGstCompany)
                                  Row(
                                    children: [
                                      const Expanded(
                                        child: Column(
                                          crossAxisAlignment:
                                              CrossAxisAlignment.start,
                                          children: [
                                            Text(
                                              'Default Billing Mode',
                                              style: TextStyle(
                                                fontWeight: FontWeight.w500,
                                              ),
                                            ),
                                            SizedBox(height: 2),
                                            Text(
                                              'New Sales & Purchase bills start in this tax mode.',
                                              style: TextStyle(
                                                fontSize: 12,
                                                color: Colors.grey,
                                              ),
                                            ),
                                          ],
                                        ),
                                      ),
                                      const SizedBox(width: 12),
                                      SegmentedButton<bool>(
                                        key: const ValueKey(
                                          'settings_default_gst_mode',
                                        ),
                                        segments: const [
                                          ButtonSegment(
                                            value: true,
                                            label: Text('GST'),
                                          ),
                                          ButtonSegment(
                                            value: false,
                                            label: Text('Non-GST'),
                                          ),
                                        ],
                                        selected: {
                                          billingPrefs.defaultIsGstBill,
                                        },
                                        onSelectionChanged: (sel) async {
                                          final next = sel.first;
                                          await ref
                                              .read(
                                                billingPreferencesProvider
                                                    .notifier,
                                              )
                                              .setDefaultIsGstBill(next);
                                          if (!context.mounted) return;
                                          ScaffoldMessenger.of(context)
                                            ..hideCurrentSnackBar()
                                            ..showSnackBar(
                                              SnackBar(
                                                content: Text(
                                                  'Default billing mode set to ${next ? 'GST' : 'Non-GST'}.',
                                                ),
                                                duration: const Duration(
                                                  seconds: 2,
                                                ),
                                              ),
                                            );
                                        },
                                      ),
                                    ],
                                  ),
                                if (isGstCompany) const Divider(height: 24),
                                if (isGstCompany)
                                  SwitchListTile(
                                    key: const ValueKey(
                                      'settings_show_invoice_gst_toggle',
                                    ),
                                    contentPadding: EdgeInsets.zero,
                                    title: const Text(
                                      'Show GST / Non-GST toggle on Invoice header',
                                    ),
                                    subtitle: const Text(
                                      'Enable this only if you switch between GST and Non-GST per bill.',
                                    ),
                                    value: billingPrefs.showInvoiceGstToggle,
                                    onChanged: (val) async {
                                      await ref
                                          .read(
                                            billingPreferencesProvider.notifier,
                                          )
                                          .setShowInvoiceGstToggle(val);
                                      if (!context.mounted) return;
                                      ScaffoldMessenger.of(context)
                                        ..hideCurrentSnackBar()
                                        ..showSnackBar(
                                          SnackBar(
                                            content: Text(
                                              val
                                                  ? 'Invoice header GST / Non-GST toggle enabled.'
                                                  : 'Invoice header GST / Non-GST toggle hidden.',
                                            ),
                                            duration: const Duration(
                                              seconds: 2,
                                            ),
                                          ),
                                        );
                                    },
                                  ),
                                SwitchListTile(
                                  key: const ValueKey(
                                    'settings_show_invoice_batch_expiry',
                                  ),
                                  contentPadding: EdgeInsets.zero,
                                  title: const Text(
                                    'Show Batch / Expiry columns on invoices',
                                  ),
                                  subtitle: const Text(
                                    'Keep these columns hidden for fast billing, or enable them for batch tracking.',
                                  ),
                                  value: billingPrefs.showBatchExpiryInInvoice,
                                  onChanged: (value) => ref
                                      .read(billingPreferencesProvider.notifier)
                                      .setShowBatchExpiryInInvoice(value),
                                ),
                              ],
                            );
                          },
                        ),
                      ),
                    ),
                    const SizedBox(height: 20),

                    // User & Company Info Card
                    Card(
                      child: Padding(
                        padding: const EdgeInsets.all(AppTheme.cardPadding),
                        child: Column(
                          crossAxisAlignment: CrossAxisAlignment.start,
                          children: [
                            Row(
                              children: [
                                const Icon(
                                  PhosphorIconsRegular.userCircle,
                                  size: 20,
                                  color: AppTheme.primaryBlue,
                                ),
                                const SizedBox(width: 8),
                                Expanded(
                                  child: Text(
                                    'User & Company Info',
                                    style: Theme.of(context)
                                        .textTheme
                                        .titleMedium,
                                  ),
                                ),
                              ],
                            ),
                            const Divider(height: 24),
                            _InfoRow(
                              label: 'Full Name',
                              value: user?.fullName.isNotEmpty == true
                                  ? user!.fullName
                                  : (user?.userName ?? '—'),
                            ),
                            const SizedBox(height: 10),
                            _InfoRow(
                              label: 'Username',
                              value: user?.userName ?? '—',
                            ),
                            const SizedBox(height: 10),
                            _InfoRow(label: 'Role', value: user?.role ?? '—'),
                            const SizedBox(height: 10),
                            _InfoRow(
                              label: 'Active Company',
                              value: ctx?.company.companyName ?? '—',
                            ),
                            const SizedBox(height: 10),
                            _InfoRow(
                              label: 'Financial Year',
                              value: fyLabel.toString(),
                            ),
                            const SizedBox(height: 10),
                            _InfoRow(
                              label: 'Access Mode',
                              value: ctx?.accessMode ?? '—',
                            ),
                          ],
                        ),
                      ),
                    ),
                    const SizedBox(height: 20),

                    // Change Password Card
                    Card(
                      child: Padding(
                        padding: const EdgeInsets.all(AppTheme.cardPadding),
                        child: ConstrainedBox(
                          constraints: const BoxConstraints(maxWidth: 440),
                          child: Form(
                            key: _formKey,
                            child: Column(
                              crossAxisAlignment: CrossAxisAlignment.start,
                              children: [
                                Row(
                                  children: [
                                    const Icon(
                                      PhosphorIconsRegular.lockKey,
                                      size: 20,
                                      color: AppTheme.primaryBlue,
                                    ),
                                    const SizedBox(width: 8),
                                    Text(
                                      'Change Password',
                                      style: Theme.of(context)
                                          .textTheme
                                          .titleMedium,
                                    ),
                                  ],
                                ),
                                const Divider(height: 24),
                                TextFormField(
                                  controller: _currentPassCtrl,
                                  obscureText: _obscureCurrent,
                                  decoration: InputDecoration(
                                    labelText: 'Current Password *',
                                    suffixIcon: IconButton(
                                      icon: Icon(
                                        _obscureCurrent
                                            ? Icons.visibility_off_outlined
                                            : Icons.visibility_outlined,
                                        size: 18,
                                      ),
                                      onPressed: () => setState(
                                        () =>
                                            _obscureCurrent = !_obscureCurrent,
                                      ),
                                    ),
                                  ),
                                  validator: (v) => (v == null || v.isEmpty)
                                      ? 'Required'
                                      : null,
                                ),
                                const SizedBox(height: 14),
                                TextFormField(
                                  controller: _newPassCtrl,
                                  obscureText: _obscureNew,
                                  decoration: InputDecoration(
                                    labelText: 'New Password *',
                                    helperText: 'Minimum 8 characters',
                                    suffixIcon: IconButton(
                                      icon: Icon(
                                        _obscureNew
                                            ? Icons.visibility_off_outlined
                                            : Icons.visibility_outlined,
                                        size: 18,
                                      ),
                                      onPressed: () => setState(
                                        () => _obscureNew = !_obscureNew,
                                      ),
                                    ),
                                  ),
                                  validator: (v) {
                                    if (v == null || v.isEmpty) {
                                      return 'Required';
                                    }
                                    if (v.length < 8) {
                                      return 'New password must be at least 8 characters';
                                    }
                                    return null;
                                  },
                                ),
                                const SizedBox(height: 14),
                                TextFormField(
                                  controller: _confirmPassCtrl,
                                  obscureText: _obscureNew,
                                  decoration: const InputDecoration(
                                    labelText: 'Confirm New Password *',
                                  ),
                                  validator: (v) {
                                    if (v != _newPassCtrl.text) {
                                      return 'Passwords do not match';
                                    }
                                    return null;
                                  },
                                ),
                                const SizedBox(height: 20),
                                ElevatedButton(
                                  style: ElevatedButton.styleFrom(
                                    minimumSize: const Size(180, 42),
                                  ),
                                  onPressed: _saving
                                      ? null
                                      : _submitChangePassword,
                                  child: _saving
                                      ? const SizedBox(
                                          width: 16,
                                          height: 16,
                                          child: CircularProgressIndicator(
                                            strokeWidth: 2,
                                            color: Colors.white,
                                          ),
                                        )
                                      : const Text('Update Password'),
                                ),
                              ],
                            ),
                          ),
                        ),
                      ),
                    ),
                    const SizedBox(height: 20),

                    // 1-Click Local DB / Company Backup Card
                    Card(
                      child: Padding(
                        padding: const EdgeInsets.all(AppTheme.cardPadding),
                        child: LayoutBuilder(
                          builder: (context, constraints) {
                            return SizedBox(
                              width: double.infinity,
                              child: Wrap(
                                spacing: 16,
                                runSpacing: 12,
                                alignment: WrapAlignment.spaceBetween,
                                crossAxisAlignment: WrapCrossAlignment.center,
                                children: [
                                  ConstrainedBox(
                                    constraints: BoxConstraints(
                                      maxWidth: constraints.maxWidth > 280
                                          ? (constraints.maxWidth - 240).clamp(
                                              220.0,
                                              640.0,
                                            )
                                          : constraints.maxWidth,
                                    ),
                                    child: Column(
                                      crossAxisAlignment:
                                          CrossAxisAlignment.start,
                                      children: [
                                        Row(
                                          mainAxisSize: MainAxisSize.min,
                                          children: [
                                            const Icon(
                                              PhosphorIconsRegular.database,
                                              size: 20,
                                              color: AppTheme.primaryBlue,
                                            ),
                                            const SizedBox(width: 8),
                                            Flexible(
                                              child: Text(
                                                'Local DB & Company Backup',
                                                style: Theme.of(context)
                                                    .textTheme
                                                    .titleMedium,
                                              ),
                                            ),
                                          ],
                                        ),
                                        const SizedBox(height: 6),
                                        Text(
                                          'Download a timestamped snapshot of company masters, vouchers, and invoices.',
                                          style: Theme.of(context)
                                              .textTheme
                                              .bodyMedium,
                                        ),
                                      ],
                                    ),
                                  ),
                                  ShortcutTooltip.fromId(
                                    shortcutId: 'company.backup',
                                    fallbackLabel: 'Download Company Backup',
                                    child: ElevatedButton.icon(
                                      style: ElevatedButton.styleFrom(
                                        minimumSize: const Size(210, 44),
                                      ),
                                      onPressed: _backingUp
                                          ? null
                                          : _downloadBackup,
                                      icon: _backingUp
                                          ? const SizedBox(
                                              width: 16,
                                              height: 16,
                                              child: CircularProgressIndicator(
                                                strokeWidth: 2,
                                                color: Colors.white,
                                              ),
                                            )
                                          : const Icon(
                                              Icons.download_outlined,
                                              size: 18,
                                            ),
                                      label: const Text(
                                        'Download Company Backup',
                                      ),
                                    ),
                                  ),
                                ],
                              ),
                            );
                          },
                        ),
                      ),
                    ),
                    const SizedBox(height: 20),

                    // 1-Click Local PostgreSQL Backup & Safe Restore Card
                    const _DatabaseBackupRestoreCard(),
                    const SizedBox(height: 20),

                    // Google Drive Automatic Encrypted Backup Card (SuperAdmin only)
                    if ((user?.role ?? '').toLowerCase() == 'superadmin') ...[
                      const GoogleDriveBackupCard(),
                      const SizedBox(height: 20),
                    ],

                    // MCA Audit Trail (Rule 11g) On-Demand Viewer
                    const _McaAuditTrailCard(),
                  ],
                ],
              ),
            ),
    );
  }
}

class _McaAuditTrailCard extends StatelessWidget {
  const _McaAuditTrailCard();

  @override
  Widget build(BuildContext context) {
    return Card(
      child: Padding(
        padding: const EdgeInsets.all(AppTheme.cardPadding),
        child: Column(
          crossAxisAlignment: CrossAxisAlignment.start,
          children: [
            Row(
              children: [
                const Icon(
                  PhosphorIconsRegular.shieldCheck,
                  size: 20,
                  color: AppTheme.primaryBlue,
                ),
                const SizedBox(width: 8),
                Expanded(
                  child: Text(
                    'MCA Audit Trail (Rule 11g)',
                    style: Theme.of(context).textTheme.titleMedium,
                  ),
                ),
              ],
            ),
            const Divider(height: 24),
            Text(
              'Inspect immutable, timestamped audit logs of vouchers, invoices, and master changes as required under MCA Rule 11(g).',
              style: Theme.of(context).textTheme.bodyMedium,
            ),
            const SizedBox(height: 16),
            Align(
              alignment: Alignment.centerLeft,
              child: ShortcutTooltip.fromId(
                shortcutId: 'company.audit',
                fallbackLabel: 'View Audit Trail',
                child: ElevatedButton.icon(
                  style: ElevatedButton.styleFrom(
                    minimumSize: const Size(180, 42),
                  ),
                  onPressed: () => showDialog<void>(
                    context: context,
                    builder: (_) => const _AuditTrailDialog(),
                  ),
                  icon: const Icon(Icons.visibility_outlined, size: 18),
                  label: const Text('View Audit Trail'),
                ),
              ),
            ),
          ],
        ),
      ),
    );
  }
}

class _AuditTrailDialog extends ConsumerStatefulWidget {
  const _AuditTrailDialog();

  @override
  ConsumerState<_AuditTrailDialog> createState() => _AuditTrailDialogState();
}

class _AuditTrailDialogState extends ConsumerState<_AuditTrailDialog> {
  String _entityFilter = '';
  bool _exporting = false;

  Future<void> _exportExcel() async {
    setState(() => _exporting = true);
    try {
      final result = await ref
          .read(settingsRepositoryProvider)
          .exportMcaEditLogExcel(
            entityType: _entityFilter.isEmpty ? null : _entityFilter,
          );
      await saveExportedFile(
        bytes: result.bytes,
        fileName: result.fileName,
        mimeType:
            'application/vnd.openxmlformats-officedocument.spreadsheetml.sheet',
        dialogTitle: 'Save MCA Edit Log Excel',
      );
      if (!mounted) return;
      ScaffoldMessenger.of(context)
          .showSnackBar(SnackBar(content: Text('Exported ${result.fileName}')));
    } catch (e) {
      if (!mounted) return;
      ScaffoldMessenger.of(context).showSnackBar(
        SnackBar(
          backgroundColor: AppTheme.statusError,
          content: Text(toApiException(e, fallback: 'Export failed.').message),
        ),
      );
    } finally {
      if (mounted) setState(() => _exporting = false);
    }
  }

  @override
  Widget build(BuildContext context) {
    final editLogsAsync = _entityFilter.isEmpty
        ? ref
              .watch(auditLogsProvider)
              .whenData((items) => items.map((e) => e.toEditLogDto()).toList())
        : ref.watch(auditEditLogsProvider(_entityFilter));
    return Dialog(
      insetPadding: const EdgeInsets.all(24),
      child: ConstrainedBox(
        constraints: const BoxConstraints(maxWidth: 1080, maxHeight: 660),
        child: Padding(
          padding: const EdgeInsets.all(AppTheme.cardPadding),
          child: Column(
            crossAxisAlignment: CrossAxisAlignment.start,
            children: [
              SizedBox(
                width: double.infinity,
                child: Wrap(
                  spacing: 12,
                  runSpacing: 8,
                  alignment: WrapAlignment.spaceBetween,
                  crossAxisAlignment: WrapCrossAlignment.center,
                  children: [
                    Row(
                      mainAxisSize: MainAxisSize.min,
                      children: [
                        const Icon(
                          PhosphorIconsRegular.shieldCheck,
                          size: 20,
                          color: AppTheme.primaryBlue,
                        ),
                        const SizedBox(width: 8),
                        Text(
                          'MCA Audit Trail (Rule 11g)',
                          style: Theme.of(context).textTheme.titleMedium,
                        ),
                      ],
                    ),
                    Wrap(
                      spacing: 8,
                      runSpacing: 8,
                      crossAxisAlignment: WrapCrossAlignment.center,
                      children: [
                        SizedBox(
                          width: 170,
                          child: DropdownButtonFormField<String>(
                            isDense: true,
                            isExpanded: true,
                            initialValue: _entityFilter,
                            decoration: const InputDecoration(
                              isDense: true,
                              labelText: 'Entity Filter',
                            ),
                            items: const [
                              DropdownMenuItem(
                                value: '',
                                child: Text('All Entities'),
                              ),
                              DropdownMenuItem(
                                value: 'Invoice',
                                child: Text('Invoice'),
                              ),
                              DropdownMenuItem(
                                value: 'Journal',
                                child: Text('Journal'),
                              ),
                              DropdownMenuItem(
                                value: 'Party',
                                child: Text('Party'),
                              ),
                              DropdownMenuItem(
                                value: 'Product',
                                child: Text('Product'),
                              ),
                              DropdownMenuItem(
                                value: 'Account',
                                child: Text('Account'),
                              ),
                            ],
                            onChanged: (v) =>
                                setState(() => _entityFilter = v ?? ''),
                          ),
                        ),
                        OutlinedButton.icon(
                          onPressed: _exporting ? null : _exportExcel,
                          icon: const Icon(Icons.table_view_outlined, size: 16),
                          label: const Text('Export MCA Edit Log Excel'),
                        ),
                        IconButton(
                          tooltip: 'Refresh Audit Logs',
                          onPressed: () {
                            if (_entityFilter.isEmpty) {
                              ref.invalidate(auditLogsProvider);
                            } else {
                              ref.invalidate(
                                auditEditLogsProvider(_entityFilter),
                              );
                            }
                          },
                          icon: const Icon(Icons.refresh, size: 18),
                        ),
                        IconButton(
                          tooltip: 'Close',
                          onPressed: () => Navigator.of(context).pop(),
                          icon: const Icon(Icons.close, size: 18),
                        ),
                      ],
                    ),
                  ],
                ),
              ),
              const Divider(height: 20),
              Expanded(
                child: editLogsAsync.when(
                  data: (logs) => McaEditLogDiffList(logs: logs),
                  loading: () =>
                      const Center(child: CircularProgressIndicator()),
                  error: (err, _) => Center(
                    child: Text(
                      'Unable to load audit trail: $err',
                      style: const TextStyle(color: AppTheme.statusError),
                    ),
                  ),
                ),
              ),
            ],
          ),
        ),
      ),
    );
  }
}

class McaEditLogDiffList extends StatelessWidget {
  const McaEditLogDiffList({super.key, required this.logs});

  final List<AuditEditLogDto> logs;

  @override
  Widget build(BuildContext context) {
    if (logs.isEmpty) {
      return const Center(child: Text('No audit trail entries recorded yet.'));
    }
    return SingleChildScrollView(
      child: SingleChildScrollView(
        scrollDirection: Axis.horizontal,
        child: DataTable(
          dataRowMaxHeight: double.infinity,
          headingRowColor: WidgetStateProperty.all(
            Theme.of(context).brightness == Brightness.dark
                ? const Color(0xFF1E293B)
                : Theme.of(context).scaffoldBackgroundColor,
          ),
          columns: const [
            DataColumn(label: Text('Timestamp')),
            DataColumn(label: Text('User')),
            DataColumn(label: Text('Action')),
            DataColumn(label: Text('Entity')),
            DataColumn(label: Text('Field Diffs (Old → New)')),
          ],
          rows: logs.map((l) {
            final ts = l.timestamp
                .toLocal()
                .toIso8601String()
                .replaceFirst('T', ' ')
                .split('.')
                .first;
            return DataRow(
              cells: [
                DataCell(Text(ts)),
                DataCell(Text(l.username)),
                DataCell(
                  Text(
                    l.action,
                    style: const TextStyle(fontWeight: FontWeight.w600),
                  ),
                ),
                DataCell(Text('${l.entityType} #${l.entityId}')),
                DataCell(
                  Padding(
                    padding: const EdgeInsets.symmetric(vertical: 6),
                    child: l.fieldDiffs.isEmpty
                        ? Text(
                            l.newValues ?? '—',
                            style: TextStyle(
                              color:
                                  Theme.of(context)
                                      .textTheme
                                      .bodyMedium
                                      ?.color ??
                                  AppTheme.textSecondary,
                            ),
                          )
                        : ConstrainedBox(
                            constraints: const BoxConstraints(maxWidth: 460),
                            child: Wrap(
                              spacing: 6,
                              runSpacing: 6,
                              children: l.fieldDiffs.map((d) {
                                final isDark =
                                    Theme.of(context).brightness ==
                                    Brightness.dark;
                                return Container(
                                  padding: const EdgeInsets.symmetric(
                                    horizontal: 8,
                                    vertical: 3,
                                  ),
                                  decoration: BoxDecoration(
                                    color: Theme.of(context)
                                        .scaffoldBackgroundColor,
                                    borderRadius: BorderRadius.circular(6),
                                    border: Border.all(
                                      color: isDark
                                          ? AppTheme.darkBorder
                                          : Theme.of(context).dividerColor,
                                    ),
                                  ),
                                  child: Text(
                                    '${d.fieldName}: ${d.oldValue ?? '—'} → ${d.newValue ?? '—'}',
                                    style: const TextStyle(
                                      fontSize: 11.5,
                                      fontWeight: FontWeight.w600,
                                    ),
                                  ),
                                );
                              }).toList(),
                            ),
                          ),
                  ),
                ),
              ],
            );
          }).toList(),
        ),
      ),
    );
  }
}

class _InfoRow extends StatelessWidget {
  const _InfoRow({required this.label, required this.value});
  final String label;
  final String value;

  @override
  Widget build(BuildContext context) {
    return Row(
      children: [
        SizedBox(
          width: 150,
          child: Text(
            label,
            style: TextStyle(
              color:
                  Theme.of(context).textTheme.bodyMedium?.color ??
                  AppTheme.textSecondary,
              fontWeight: FontWeight.w500,
            ),
          ),
        ),
        Expanded(
          child: Text(
            value,
            style: const TextStyle(fontWeight: FontWeight.w600),
          ),
        ),
      ],
    );
  }
}

class _DatabaseBackupRestoreCard extends ConsumerStatefulWidget {
  const _DatabaseBackupRestoreCard();

  @override
  ConsumerState<_DatabaseBackupRestoreCard> createState() =>
      _DatabaseBackupRestoreCardState();
}

class _DatabaseBackupRestoreCardState
    extends ConsumerState<_DatabaseBackupRestoreCard> {
  bool _creating = false;
  bool _creatingAndDownloading = false;
  String? _busyFile;

  static String _formatSize(int bytes) {
    if (bytes < 1024) return '$bytes B';
    final kb = bytes / 1024;
    if (kb < 1024) return '${kb.toStringAsFixed(1)} KB';
    final mb = kb / 1024;
    return '${mb.toStringAsFixed(2)} MB';
  }

  static String _formatDateTime(DateTime utc) {
    final d = utc.toLocal();
    final dd = d.day.toString().padLeft(2, '0');
    final mm = d.month.toString().padLeft(2, '0');
    final hh = d.hour.toString().padLeft(2, '0');
    final min = d.minute.toString().padLeft(2, '0');
    return '$dd/$mm/${d.year} $hh:$min';
  }

  Future<void> _createBackup() async {
    if (_creating || _creatingAndDownloading) return;
    setState(() => _creating = true);
    try {
      final created = await ref.read(backupRepositoryProvider).createBackup();
      ref.invalidate(backupsListProvider);
      if (!mounted) return;
      ScaffoldMessenger.of(context).showSnackBar(
        SnackBar(
          backgroundColor: AppTheme.statusSuccess,
          content: Text(
            'Created backup ${created.effectiveDisplayName} (${_formatSize(created.sizeBytes)}).',
          ),
        ),
      );
    } catch (e) {
      if (!mounted) return;
      ScaffoldMessenger.of(context).showSnackBar(
        SnackBar(
          backgroundColor: AppTheme.statusError,
          content: Text(
            toApiException(e, fallback: 'Database backup failed.').message,
          ),
        ),
      );
    } finally {
      if (mounted) setState(() => _creating = false);
    }
  }

  Future<void> _createAndDownloadZipBackup() async {
    if (_creating || _creatingAndDownloading) return;
    setState(() => _creatingAndDownloading = true);
    try {
      final result = await ref
          .read(backupRepositoryProvider)
          .createAndDownloadZipBackup();
      ref.invalidate(backupsListProvider);
      await saveExportedFile(
        bytes: result.bytes,
        fileName: result.fileName,
        mimeType: 'application/zip',
        dialogTitle: 'Save Verified ZIP Backup',
      );
      if (!mounted) return;
      ScaffoldMessenger.of(context).showSnackBar(
        SnackBar(
          backgroundColor: AppTheme.statusSuccess,
          content: Text(
            'Verified ZIP backup downloaded: ${result.fileName} (${_formatSize(result.bytes.length)}).',
          ),
        ),
      );
    } catch (e) {
      if (!mounted) return;
      ScaffoldMessenger.of(context).showSnackBar(
        SnackBar(
          backgroundColor: AppTheme.statusError,
          content: Text(
            toApiException(e, fallback: 'ZIP backup download failed.').message,
          ),
        ),
      );
    } finally {
      if (mounted) setState(() => _creatingAndDownloading = false);
    }
  }

  Future<void> _verifyBackup(BackupFileDto item) async {
    setState(() => _busyFile = item.fileName);
    try {
      final result = await ref
          .read(backupRepositoryProvider)
          .verifyBackup(item.fileName);
      if (!mounted) return;
      await showDialog<void>(
        context: context,
        builder: (ctx) => AlertDialog(
          title: Row(
            children: [
              Icon(
                result.isValid
                    ? Icons.verified_user_outlined
                    : Icons.gpp_bad_outlined,
                color: result.isValid
                    ? AppTheme.statusSuccess
                    : AppTheme.statusError,
              ),
              const SizedBox(width: 8),
              Expanded(
                child: Text(
                  result.isValid
                      ? 'Backup Integrity Verified (SHA-256)'
                      : 'Backup Integrity Check Failed',
                ),
              ),
            ],
          ),
          content: SizedBox(
            width: 460,
            child: Column(
              mainAxisSize: MainAxisSize.min,
              crossAxisAlignment: CrossAxisAlignment.start,
              children: [
                Text(
                  result.message,
                  style: TextStyle(
                    fontWeight: FontWeight.w600,
                    color: result.isValid
                        ? AppTheme.statusSuccess
                        : AppTheme.statusError,
                  ),
                ),
                const SizedBox(height: 10),
                Text(
                  'Archive: ${item.fileName}',
                  style: const TextStyle(fontSize: 13),
                ),
                if (result.hasChecksums)
                  Text(
                    'Verified entries: ${result.verifiedFilesCount}',
                    style: const TextStyle(fontSize: 13),
                  ),
                if (result.manifest != null) ...[
                  const Divider(height: 20),
                  Text(
                    'Scope: ${result.manifest!.scope}',
                    style: const TextStyle(fontSize: 12.5),
                  ),
                  Text(
                    'Company: ${result.manifest!.companyCode}',
                    style: const TextStyle(fontSize: 12.5),
                  ),
                  Text(
                    'Database: ${result.manifest!.databaseName}',
                    style: const TextStyle(fontSize: 12.5),
                  ),
                  Text(
                    'pg_dump: ${result.manifest!.pgDumpVersion}',
                    style: const TextStyle(fontSize: 12.5),
                  ),
                  Text(
                    'Attachments: ${result.manifest!.attachmentCount}',
                    style: const TextStyle(fontSize: 12.5),
                  ),
                  Text(
                    'Migration: ${result.manifest!.latestMigration}',
                    style: const TextStyle(fontSize: 12.5),
                  ),
                  Text(
                    'Created By: ${result.manifest!.createdBy}',
                    style: const TextStyle(fontSize: 12.5),
                  ),
                ],
                if (result.errors.isNotEmpty) ...[
                  const SizedBox(height: 10),
                  for (final err in result.errors)
                    Text(
                      '• $err',
                      style: const TextStyle(
                        fontSize: 12.5,
                        color: AppTheme.statusError,
                      ),
                    ),
                ],
              ],
            ),
          ),
          actions: [
            ElevatedButton(
              onPressed: () => Navigator.of(ctx).pop(),
              child: const Text('Close'),
            ),
          ],
        ),
      );
    } catch (e) {
      if (!mounted) return;
      ScaffoldMessenger.of(context).showSnackBar(
        SnackBar(
          backgroundColor: AppTheme.statusError,
          content: Text(
            toApiException(e, fallback: 'Verification failed.').message,
          ),
        ),
      );
    } finally {
      if (mounted) setState(() => _busyFile = null);
    }
  }

  Future<void> _downloadBackup(BackupFileDto item) async {
    setState(() => _busyFile = item.fileName);
    try {
      final bytes = await ref
          .read(backupRepositoryProvider)
          .downloadBackup(item.fileName);
      final fmt = item.effectiveFormat;
      final mimeType = switch (fmt) {
        'zip' => 'application/zip',
        'sql' => 'application/sql',
        _ => 'application/octet-stream',
      };
      await saveExportedFile(
        bytes: bytes,
        fileName: item.effectiveDisplayName,
        mimeType: mimeType,
        dialogTitle: 'Save Database Backup',
      );
      if (!mounted) return;
      ScaffoldMessenger.of(context).showSnackBar(
        SnackBar(
          backgroundColor: AppTheme.statusSuccess,
          content: Text('Downloaded ${item.effectiveDisplayName}.'),
        ),
      );
    } catch (e) {
      if (!mounted) return;
      ScaffoldMessenger.of(context).showSnackBar(
        SnackBar(
          backgroundColor: AppTheme.statusError,
          content: Text(
            toApiException(e, fallback: 'Download failed.').message,
          ),
        ),
      );
    } finally {
      if (mounted) setState(() => _busyFile = null);
    }
  }

  Future<void> _confirmAndRestore(BackupFileDto item) async {
    final confirmed = await showDialog<bool>(
      context: context,
      builder: (ctx) {
        var understood = false;
        return StatefulBuilder(
          builder: (ctx, setDialogState) => AlertDialog(
            title: const Row(
              children: [
                Icon(Icons.warning_amber_rounded, color: AppTheme.statusError),
                SizedBox(width: 8),
                Expanded(child: Text('Confirm Database Restore')),
              ],
            ),
            content: SizedBox(
              width: 460,
              child: Column(
                mainAxisSize: MainAxisSize.min,
                crossAxisAlignment: CrossAxisAlignment.start,
                children: [
                  Text(
                    'Restore file: ${item.fileName}',
                    style: const TextStyle(fontWeight: FontWeight.w700),
                  ),
                  const SizedBox(height: 10),
                  Container(
                    padding: const EdgeInsets.all(10),
                    decoration: BoxDecoration(
                      color: AppTheme.primaryBlue.withValues(alpha: 0.08),
                      borderRadius: BorderRadius.circular(8),
                    ),
                    child: const Text(
                      'SHA-256 integrity will be verified first, and a Pre-Restore Safety Backup will be created automatically before restoring so you can recover if needed.',
                      style: TextStyle(fontSize: 13),
                    ),
                  ),
                  const SizedBox(height: 12),
                  CheckboxListTile(
                    contentPadding: EdgeInsets.zero,
                    controlAffinity: ListTileControlAffinity.leading,
                    value: understood,
                    onChanged: (v) =>
                        setDialogState(() => understood = v ?? false),
                    title: const Text(
                      'I understand this will overwrite current database data',
                      style: TextStyle(
                        fontSize: 13,
                        fontWeight: FontWeight.w600,
                      ),
                    ),
                  ),
                ],
              ),
            ),
            actions: [
              TextButton(
                onPressed: () => Navigator.of(ctx).pop(false),
                child: const Text('Cancel'),
              ),
              ElevatedButton(
                style: ElevatedButton.styleFrom(
                  backgroundColor: AppTheme.statusError,
                  foregroundColor: Colors.white,
                ),
                onPressed: understood
                    ? () => Navigator.of(ctx).pop(true)
                    : null,
                child: const Text('Restore Database'),
              ),
            ],
          ),
        );
      },
    );

    if (confirmed != true || !mounted) return;

    setState(() => _busyFile = item.fileName);
    try {
      final result = await ref
          .read(backupRepositoryProvider)
          .restoreBackup(item.fileName, confirmOverwrite: true);
      ref.invalidate(backupsListProvider);
      if (!mounted) return;
      ScaffoldMessenger.of(context).showSnackBar(
        SnackBar(
          backgroundColor: AppTheme.statusSuccess,
          content: Text(
            'Restored ${result.restoredFile}. Safety backup: ${result.safetyBackupFile}',
          ),
        ),
      );
    } catch (e) {
      if (!mounted) return;
      ScaffoldMessenger.of(context).showSnackBar(
        SnackBar(
          backgroundColor: AppTheme.statusError,
          content: Text(toApiException(e, fallback: 'Restore failed.').message),
        ),
      );
    } finally {
      if (mounted) setState(() => _busyFile = null);
    }
  }

  @override
  Widget build(BuildContext context) {
    final userRole = ref.watch(authNotifierProvider).user?.role ?? '';
    final isSuperAdmin = userRole.toLowerCase() == 'superadmin';

    if (!isSuperAdmin) {
      return Card(
        child: Padding(
          padding: const EdgeInsets.all(AppTheme.cardPadding),
          child: Column(
            crossAxisAlignment: CrossAxisAlignment.start,
            children: [
              Wrap(
                spacing: 12,
                runSpacing: 10,
                alignment: WrapAlignment.spaceBetween,
                crossAxisAlignment: WrapCrossAlignment.center,
                children: [
                  Row(
                    mainAxisSize: MainAxisSize.min,
                    children: [
                      const Icon(
                        PhosphorIconsRegular.hardDrive,
                        size: 20,
                        color: AppTheme.primaryBlue,
                      ),
                      const SizedBox(width: 8),
                      Flexible(
                        child: Text(
                          'Database Backup & Restore',
                          style: Theme.of(context).textTheme.titleMedium,
                        ),
                      ),
                    ],
                  ),
                  ShortcutTooltip(
                    label: 'Import Groups, Parties, Ledgers & Products from Accounting XML',
                    keysDisplay: '',
                    child: OutlinedButton.icon(
                      onPressed: () async {
                        final result =
                            await showDialog<XmlMigrationCommitResultDto>(
                              context: context,
                              builder: (_) => const XmlMigrationDialog(),
                            );
                        if (result != null && context.mounted) {
                          ScaffoldMessenger.of(context).showSnackBar(
                            SnackBar(
                              content: Text(
                                'XML migration complete: ${result.importedGroups} groups, ${result.importedParties} parties, ${result.importedAccounts} accounts, ${result.importedProducts} products imported (${result.skippedDuplicates} duplicates skipped).',
                              ),
                            ),
                          );
                        }
                      },
                      icon: const Icon(
                        PhosphorIconsRegular.fileArrowUp,
                        size: 18,
                      ),
                      label: const Text('Import from Accounting XML'),
                    ),
                  ),
                ],
              ),
              const SizedBox(height: 12),
              Builder(
                builder: (ctx) {
                  final theme = Theme.of(ctx);
                  final isDark = theme.brightness == Brightness.dark;
                  final secondaryTxt =
                      theme.textTheme.bodyMedium?.color ??
                      AppTheme.textSecondary;
                  return Container(
                    width: double.infinity,
                    padding: const EdgeInsets.symmetric(
                      horizontal: 12,
                      vertical: 10,
                    ),
                    decoration: BoxDecoration(
                      color: theme.scaffoldBackgroundColor,
                      borderRadius: BorderRadius.circular(8),
                      border: Border.all(
                        color: isDark
                            ? AppTheme.darkBorder
                            : theme.dividerColor,
                      ),
                    ),
                    child: Row(
                      crossAxisAlignment: CrossAxisAlignment.start,
                      children: [
                        Icon(Icons.lock_outline, size: 18, color: secondaryTxt),
                        const SizedBox(width: 8),
                        Expanded(
                          child: Text(
                            'Full PostgreSQL database backups and restores require SuperAdmin privileges to protect multi-tenant isolation. Use "Download Company Backup" above for a single-company JSON export.',
                            style: TextStyle(
                              fontSize: 12.5,
                              color: secondaryTxt,
                            ),
                          ),
                        ),
                      ],
                    ),
                  );
                },
              ),
            ],
          ),
        ),
      );
    }

    final backupsAsync = ref.watch(backupsListProvider);
    final backupBeforeLogout = ref.watch(backupBeforeLogoutProvider);
    final isBusyCreating = _creating || _creatingAndDownloading;

    return Card(
      child: Padding(
        padding: const EdgeInsets.all(AppTheme.cardPadding),
        child: Column(
          crossAxisAlignment: CrossAxisAlignment.start,
          children: [
            Wrap(
              spacing: 12,
              runSpacing: 10,
              alignment: WrapAlignment.spaceBetween,
              crossAxisAlignment: WrapCrossAlignment.center,
              children: [
                Row(
                  mainAxisSize: MainAxisSize.min,
                  children: [
                    const Icon(
                      PhosphorIconsRegular.hardDrive,
                      size: 20,
                      color: AppTheme.primaryBlue,
                    ),
                    const SizedBox(width: 8),
                    Flexible(
                      child: Text(
                        'Database Backup & Restore',
                        style: Theme.of(context).textTheme.titleMedium,
                      ),
                    ),
                    const SizedBox(width: 8),
                    Container(
                      padding: const EdgeInsets.symmetric(
                        horizontal: 8,
                        vertical: 2,
                      ),
                      decoration: BoxDecoration(
                        color: AppTheme.primaryBlue.withValues(alpha: 0.1),
                        borderRadius: BorderRadius.circular(12),
                      ),
                      child: const Text(
                        'Full Database Backup (All Companies)',
                        style: TextStyle(
                          fontSize: 11,
                          fontWeight: FontWeight.w600,
                          color: AppTheme.primaryBlue,
                        ),
                      ),
                    ),
                  ],
                ),
                Wrap(
                  spacing: 8,
                  runSpacing: 8,
                  crossAxisAlignment: WrapCrossAlignment.center,
                  children: [
                    ShortcutTooltip(
                      label: 'Refresh backup list',
                      keysDisplay: '',
                      child: IconButton(
                        onPressed: () => ref.invalidate(backupsListProvider),
                        icon: const Icon(Icons.refresh, size: 18),
                      ),
                    ),
                    ShortcutTooltip(
                      label: 'Import Groups, Parties, Ledgers & Products from Accounting XML',
                      keysDisplay: '',
                      child: OutlinedButton.icon(
                        onPressed: () async {
                          final result =
                              await showDialog<XmlMigrationCommitResultDto>(
                                context: context,
                                builder: (_) => const XmlMigrationDialog(),
                              );
                          if (result != null && context.mounted) {
                            ScaffoldMessenger.of(context).showSnackBar(
                              SnackBar(
                                content: Text(
                                  'XML migration complete: ${result.importedGroups} groups, ${result.importedParties} parties, ${result.importedAccounts} accounts, ${result.importedProducts} products imported (${result.skippedDuplicates} duplicates skipped).',
                                ),
                              ),
                            );
                          }
                        },
                        icon: const Icon(
                          PhosphorIconsRegular.fileArrowUp,
                          size: 18,
                        ),
                        label: const Text('Import from Accounting XML'),
                      ),
                    ),
                    ShortcutTooltip(
                      label:
                          'Create rolling 30-day verified ZIP backup on server',
                      keysDisplay: '',
                      child: OutlinedButton.icon(
                        onPressed: isBusyCreating ? null : _createBackup,
                        icon: _creating
                            ? const SizedBox(
                                width: 16,
                                height: 16,
                                child: CircularProgressIndicator(
                                  strokeWidth: 2,
                                ),
                              )
                            : const Icon(Icons.backup_outlined, size: 18),
                        label: const Text('Create Backup Now'),
                      ),
                    ),
                    ShortcutTooltip(
                      label: 'Create and immediately download verified ZIP backup to your device',
                      keysDisplay: '',
                      child: ElevatedButton.icon(
                        onPressed: isBusyCreating
                            ? null
                            : _createAndDownloadZipBackup,
                        icon: _creatingAndDownloading
                            ? const SizedBox(
                                width: 16,
                                height: 16,
                                child: CircularProgressIndicator(
                                  strokeWidth: 2,
                                  color: Colors.white,
                                ),
                              )
                            : const Icon(Icons.archive_outlined, size: 18),
                        label: const Text('Create & Download ZIP Backup'),
                      ),
                    ),
                  ],
                ),
              ],
            ),
            const SizedBox(height: 12),
            Container(
              width: double.infinity,
              padding: const EdgeInsets.symmetric(horizontal: 12, vertical: 10),
              decoration: BoxDecoration(
                color: AppTheme.primaryBlue.withValues(alpha: 0.06),
                borderRadius: BorderRadius.circular(8),
                border: Border.all(
                  color: AppTheme.primaryBlue.withValues(alpha: 0.2),
                ),
              ),
              child: Row(
                crossAxisAlignment: CrossAxisAlignment.start,
                children: [
                  const Icon(
                    Icons.cloud_download_outlined,
                    size: 18,
                    color: AppTheme.primaryBlue,
                  ),
                  const SizedBox(width: 8),
                  Expanded(
                    child: Text(
                      'Cloud Hosting Tip: On cloud servers (e.g. Render), local container storage is ephemeral and resets on redeploy/spin-down. Use "Create & Download ZIP Backup" periodically to keep an offline SHA-256 verified copy safe on your PC or phone.',
                      style: TextStyle(
                        fontSize: 12.5,
                        color:
                            Theme.of(context).textTheme.bodyMedium?.color ??
                            AppTheme.textSecondary,
                      ),
                    ),
                  ),
                ],
              ),
            ),
            const SizedBox(height: 8),
            SwitchListTile(
              contentPadding: EdgeInsets.zero,
              title: const Text(
                'Backup before logout',
                style: TextStyle(fontSize: 14, fontWeight: FontWeight.w600),
              ),
              subtitle: Text(
                'Optional: automatically create a rolling ZIP backup when signing out (off by default on cloud to keep logout fast).',
                style: TextStyle(
                  fontSize: 12.5,
                  color:
                      Theme.of(context).textTheme.bodyMedium?.color ??
                      AppTheme.textSecondary,
                ),
              ),
              value: backupBeforeLogout,
              onChanged: (enabled) => ref
                  .read(backupBeforeLogoutProvider.notifier)
                  .setEnabled(enabled),
            ),
            const Divider(height: 20),
            backupsAsync.when(
              loading: () => Padding(
                padding: const EdgeInsets.symmetric(vertical: 12),
                child: Text(
                  'Loading database backups...',
                  style: TextStyle(
                    color:
                        Theme.of(context).textTheme.bodyMedium?.color ??
                        AppTheme.textSecondary,
                  ),
                ),
              ),
              error: (err, _) => Row(
                children: [
                  Expanded(
                    child: Text(
                      toApiException(
                        err,
                        fallback: 'Unable to load database backups.',
                      ).message,
                      style: const TextStyle(color: AppTheme.statusError),
                    ),
                  ),
                  TextButton.icon(
                    onPressed: () => ref.invalidate(backupsListProvider),
                    icon: const Icon(Icons.refresh, size: 16),
                    label: const Text('Retry'),
                  ),
                ],
              ),
              data: (files) {
                if (files.isEmpty) {
                  return Text(
                    'No PostgreSQL backup archives found yet. Click "Create & Download ZIP Backup" to generate and save a verified restore point.',
                    style: TextStyle(
                      color:
                          Theme.of(context).textTheme.bodyMedium?.color ??
                          AppTheme.textSecondary,
                    ),
                  );
                }
                return Column(
                  children: files.map((file) {
                    final busy = _busyFile == file.fileName;
                    final fmt = file.effectiveFormat.toUpperCase();
                    final company = file.effectiveCompanyCode;
                    final theme = Theme.of(context);
                    final isDark = theme.brightness == Brightness.dark;
                    final borderCol = isDark
                        ? AppTheme.darkBorder
                        : theme.dividerColor;
                    final secondaryTxt =
                        theme.textTheme.bodyMedium?.color ??
                        AppTheme.textSecondary;
                    return Container(
                      margin: const EdgeInsets.only(bottom: 8),
                      padding: const EdgeInsets.symmetric(
                        horizontal: 12,
                        vertical: 10,
                      ),
                      decoration: BoxDecoration(
                        color: theme.scaffoldBackgroundColor,
                        borderRadius: BorderRadius.circular(8),
                        border: Border.all(
                          color: borderCol.withValues(alpha: 0.7),
                        ),
                      ),
                      child: Wrap(
                        spacing: 12,
                        runSpacing: 8,
                        alignment: WrapAlignment.spaceBetween,
                        crossAxisAlignment: WrapCrossAlignment.center,
                        children: [
                          Column(
                            crossAxisAlignment: CrossAxisAlignment.start,
                            children: [
                              Wrap(
                                spacing: 6,
                                runSpacing: 4,
                                crossAxisAlignment: WrapCrossAlignment.center,
                                children: [
                                  Container(
                                    padding: const EdgeInsets.symmetric(
                                      horizontal: 7,
                                      vertical: 2,
                                    ),
                                    decoration: BoxDecoration(
                                      color: AppTheme.primaryBlue.withValues(
                                        alpha: 0.12,
                                      ),
                                      borderRadius: BorderRadius.circular(4),
                                    ),
                                    child: Text(
                                      company,
                                      style: const TextStyle(
                                        fontSize: 11,
                                        fontWeight: FontWeight.w700,
                                        color: AppTheme.primaryBlue,
                                      ),
                                    ),
                                  ),
                                  Container(
                                    padding: const EdgeInsets.symmetric(
                                      horizontal: 7,
                                      vertical: 2,
                                    ),
                                    decoration: BoxDecoration(
                                      color: fmt == 'ZIP'
                                          ? AppTheme.statusSuccess.withValues(
                                              alpha: 0.12,
                                            )
                                          : secondaryTxt.withValues(
                                              alpha: 0.12,
                                            ),
                                      borderRadius: BorderRadius.circular(4),
                                    ),
                                    child: Text(
                                      '.$fmt',
                                      style: TextStyle(
                                        fontSize: 11,
                                        fontWeight: FontWeight.w700,
                                        color: fmt == 'ZIP'
                                            ? AppTheme.statusSuccess
                                            : secondaryTxt,
                                      ),
                                    ),
                                  ),
                                  Text(
                                    file.fileName,
                                    style: const TextStyle(
                                      fontWeight: FontWeight.w600,
                                    ),
                                  ),
                                ],
                              ),
                              const SizedBox(height: 4),
                              Text(
                                'Company: $company  •  ${_formatDateTime(file.createdAtUtc)}  •  ${_formatSize(file.sizeBytes)}',
                                style: TextStyle(
                                  fontSize: 12,
                                  color: secondaryTxt,
                                ),
                              ),
                            ],
                          ),
                          Wrap(
                            spacing: 8,
                            runSpacing: 6,
                            children: [
                              ShortcutTooltip(
                                label: 'Verify SHA-256 archive integrity',
                                keysDisplay: '',
                                child: OutlinedButton.icon(
                                  onPressed: busy
                                      ? null
                                      : () => _verifyBackup(file),
                                  icon: const Icon(
                                    Icons.verified_outlined,
                                    size: 16,
                                  ),
                                  label: const Text(
                                    'Verify Integrity (SHA-256)',
                                  ),
                                ),
                              ),
                              ShortcutTooltip(
                                label: 'Download backup file',
                                keysDisplay: '',
                                child: OutlinedButton.icon(
                                  onPressed: busy
                                      ? null
                                      : () => _downloadBackup(file),
                                  icon: const Icon(
                                    Icons.download_outlined,
                                    size: 16,
                                  ),
                                  label: const Text('Download'),
                                ),
                              ),
                              if (isSuperAdmin)
                                ShortcutTooltip(
                                  label: 'Restore database from this backup (verifies SHA-256 and creates safety backup first)',
                                  keysDisplay: '',
                                  child: OutlinedButton.icon(
                                    style: OutlinedButton.styleFrom(
                                      foregroundColor: AppTheme.statusError,
                                      side: const BorderSide(
                                        color: AppTheme.statusError,
                                      ),
                                    ),
                                    onPressed: busy
                                        ? null
                                        : () => _confirmAndRestore(file),
                                    icon: const Icon(
                                      Icons.settings_backup_restore,
                                      size: 16,
                                    ),
                                    label: const Text('Restore'),
                                  ),
                                ),
                            ],
                          ),
                        ],
                      ),
                    );
                  }).toList(),
                );
              },
            ),
          ],
        ),
      ),
    );
  }
}
