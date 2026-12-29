import 'package:material_ui/material_ui.dart';
import 'package:flutter/services.dart';
import 'package:flutter_riverpod/flutter_riverpod.dart';

import '../../../app/theme/theme.dart';
import '../../../core/constants/indian_gst_states.dart';
import '../../../core/l10n/app_strings.dart';
import '../../../core/network/dio_client.dart';
import '../../../core/shortcuts/app_shortcuts.dart';
import '../../../core/shortcuts/keyboard_list_navigator.dart';
import '../../../core/widgets/indian_state_dropdown.dart';
import '../../../core/widgets/server_settings_dialog.dart';
import '../../../core/widgets/smart_date_field.dart';
import '../../auth/domain/auth_models.dart';
import '../../auth/presentation/auth_notifier.dart';
import '../../settings/data/cloud_backup_repository.dart';
import '../../settings/domain/cloud_backup_models.dart';
import '../data/company_repository.dart';
import '../domain/company_models.dart';
import 'widgets/company_restore_dialog.dart';
import 'widgets/company_switching_view.dart';

class CompanySelectionScreen extends ConsumerStatefulWidget {
  const CompanySelectionScreen({super.key});

  @override
  ConsumerState<CompanySelectionScreen> createState() =>
      _CompanySelectionScreenState();
}

class _CompanySelectionScreenState
    extends ConsumerState<CompanySelectionScreen> {
  final TextEditingController _searchController = TextEditingController();
  final FocusNode _searchFocusNode = FocusNode();
  final FocusNode _rootFocusNode = FocusNode();
  final KeyboardListNavigationController _nav =
      KeyboardListNavigationController();
  bool _isLoading = false;
  bool _syncCheckStarted = false;
  final Set<int> _selectedForDeleteIds = {};

  List<dynamic> _lastCompanies = const [];
  bool _lastCanCreateCompany = false;
  bool _lastCanDeleteCompany = false;
  final Set<LogicalKeyboardKey> _handledDownKeys = {};

  @override
  void initState() {
    super.initState();
    _rootFocusNode.requestFocus();
    HardwareKeyboard.instance.addHandler(_onHardwareKeyEvent);
    _searchController.addListener(() {
      setState(() {
        _nav.reset();
      });
    });
  }

  @override
  void dispose() {
    HardwareKeyboard.instance.removeHandler(_onHardwareKeyEvent);
    _searchController.dispose();
    _searchFocusNode.dispose();
    _rootFocusNode.dispose();
    _nav.dispose();
    super.dispose();
  }

  bool _onHardwareKeyEvent(KeyEvent event) {
    if (!mounted) return false;
    if (event is KeyUpEvent) {
      return _handledDownKeys.remove(event.logicalKey);
    }
    if (event is! KeyDownEvent) return false;
    final route = ModalRoute.of(context);
    if (route != null && !route.isCurrent) return false;
    final handled = _handleKeyEvent(
      event,
      _lastCompanies,
      canCreateCompany: _lastCanCreateCompany,
      canDeleteCompany: _lastCanDeleteCompany,
    );
    if (handled) {
      _handledDownKeys.add(event.logicalKey);
    }
    return handled;
  }

  bool _handleKeyEvent(
    KeyEvent event,
    List<dynamic> companies, {
    required bool canCreateCompany,
    required bool canDeleteCompany,
  }) {
    if (event is! KeyDownEvent) return false;
    final itemCount = companies.length;
    final typing = isTextInputFocused();

    if (event.logicalKey == LogicalKeyboardKey.slash && !typing) {
      _searchFocusNode.requestFocus();
      return true;
    } else if (event.logicalKey == LogicalKeyboardKey.insert &&
        canCreateCompany &&
        !_isLoading) {
      _openCreateCompanyDialog();
      return true;
    } else if (event.logicalKey == LogicalKeyboardKey.space &&
        !typing &&
        canDeleteCompany &&
        itemCount > 0 &&
        !_isLoading) {
      final selected = companies[_nav.clampedIndex(itemCount)];
      _toggleDeleteSelection(selected.id as int);
      return true;
    } else if (event.logicalKey == LogicalKeyboardKey.delete &&
        !typing &&
        canDeleteCompany &&
        itemCount > 0 &&
        !_isLoading) {
      if (_selectedForDeleteIds.isNotEmpty) {
        final allCompanies =
            ref.read(authNotifierProvider).authorizedCompanies ?? companies;
        _confirmAndBulkDeleteCompanies(allCompanies);
      } else {
        final selected = companies[_nav.clampedIndex(itemCount)];
        _confirmAndDeleteCompany(
          selected.id as int,
          selected.companyName as String,
        );
      }
      return true;
    }

    if (_nav.handleKeyEvent(
      event,
      itemCount: itemCount,
      searchFocusNode: _searchFocusNode,
      onStateChanged: () {
        if (mounted) setState(() {});
      },
      onOpenOrSelect: isActionButtonFocused()
          ? null
          : (_) {
              if (!_isLoading) _submitSelection();
            },
      onEscape: () {
        if (_searchFocusNode.hasFocus) {
          _searchFocusNode.unfocus();
          _rootFocusNode.requestFocus();
        } else {
          ref.read(authNotifierProvider.notifier).logout();
        }
      },
    )) {
      return true;
    }
    return false;
  }

  void _toggleDeleteSelection(int companyId) {
    setState(() {
      if (_selectedForDeleteIds.contains(companyId)) {
        _selectedForDeleteIds.remove(companyId);
      } else {
        _selectedForDeleteIds.add(companyId);
      }
    });
  }

  Future<void> _confirmAndDeleteCompany(
    int companyId,
    String companyName,
  ) async {
    final confirmed = await showDialog<bool>(
      context: context,
      builder: (ctx) => AlertDialog(
        title: const Text('Delete Company'),
        content: Text(
          'Are you sure you want to delete "$companyName"?\n\n'
          'This will deactivate the company and remove it from active workspaces.',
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
            onPressed: () => Navigator.of(ctx).pop(true),
            child: const Text('Delete'),
          ),
        ],
      ),
    );
    if (confirmed != true || !mounted) return;

    setState(() => _isLoading = true);
    try {
      await ref.read(companyRepositoryProvider).deleteCompany(companyId);
      await ref.read(authNotifierProvider.notifier).fetchAuthorizedCompanies();
      if (!mounted) return;
      setState(() {
        _selectedForDeleteIds.remove(companyId);
        _nav.reset();
        _isLoading = false;
      });
      ScaffoldMessenger.of(context).showSnackBar(
        SnackBar(
          backgroundColor: AppTheme.statusSuccess,
          content: Text('Company "$companyName" deleted.'),
        ),
      );
    } catch (e) {
      if (!mounted) return;
      setState(() => _isLoading = false);
      ScaffoldMessenger.of(context).showSnackBar(
        SnackBar(
          backgroundColor: AppTheme.statusError,
          content: Text(e.toString()),
        ),
      );
    }
  }

  Future<void> _confirmAndBulkDeleteCompanies(
    List<dynamic> allCompanies,
  ) async {
    if (_selectedForDeleteIds.isEmpty) return;

    final Map<int, String> nameById = {
      for (final c in allCompanies) c.id as int: c.companyName as String,
    };
    final selectedEntries = _selectedForDeleteIds
        .map((id) => (id: id, name: nameById[id] ?? 'Company #$id'))
        .toList();
    final count = selectedEntries.length;
    final buttonLabel = 'Delete $count ${count == 1 ? 'Company' : 'Companies'}';

    final confirmed = await showDialog<bool>(
      context: context,
      builder: (ctx) => AlertDialog(
        title: Text('Delete $count ${count == 1 ? 'Company' : 'Companies'}'),
        content: ConstrainedBox(
          constraints: const BoxConstraints(maxWidth: 440),
          child: SizedBox(
            width: double.maxFinite,
            child: Column(
              mainAxisSize: MainAxisSize.min,
              crossAxisAlignment: CrossAxisAlignment.start,
              children: [
                Text(
                  'Are you sure you want to delete $count selected '
                  '${count == 1 ? 'company' : 'companies'}?\n\n'
                  'This will deactivate them and remove them from active workspaces.',
                ),
                const SizedBox(height: 12),
                ConstrainedBox(
                  constraints: const BoxConstraints(maxHeight: 200),
                  child: Builder(
                    builder: (ctx) {
                      final dTheme = Theme.of(ctx);
                      final dDark = dTheme.brightness == Brightness.dark;
                      return Container(
                        width: double.infinity,
                        padding: const EdgeInsets.all(10),
                        decoration: BoxDecoration(
                          color: dTheme.scaffoldBackgroundColor,
                          borderRadius: BorderRadius.circular(8),
                          border: Border.all(
                            color: dDark
                                ? AppTheme.darkBorder
                                : dTheme.dividerColor,
                          ),
                        ),
                        child: SingleChildScrollView(
                          child: Column(
                            crossAxisAlignment: CrossAxisAlignment.start,
                            mainAxisSize: MainAxisSize.min,
                            children: [
                              for (final entry in selectedEntries)
                                Padding(
                                  padding: const EdgeInsets.symmetric(
                                    vertical: 3,
                                  ),
                                  child: Row(
                                    children: [
                                      const Icon(
                                        Icons.business_outlined,
                                        size: 15,
                                        color: AppTheme.statusError,
                                      ),
                                      const SizedBox(width: 8),
                                      Expanded(
                                        child: Text(
                                          entry.name,
                                          style: const TextStyle(
                                            fontWeight: FontWeight.w600,
                                            fontSize: 13,
                                          ),
                                        ),
                                      ),
                                    ],
                                  ),
                                ),
                            ],
                          ),
                        ),
                      );
                    },
                  ),
                ),
              ],
            ),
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
            onPressed: () => Navigator.of(ctx).pop(true),
            child: Text(buttonLabel),
          ),
        ],
      ),
    );
    if (confirmed != true || !mounted) return;

    setState(() => _isLoading = true);
    int deletedCount = 0;
    final List<String> failedNames = [];
    final repo = ref.read(companyRepositoryProvider);

    for (final entry in selectedEntries) {
      try {
        await repo.deleteCompany(entry.id);
        deletedCount++;
      } catch (_) {
        failedNames.add(entry.name);
      }
    }

    await ref.read(authNotifierProvider.notifier).fetchAuthorizedCompanies();
    if (!mounted) return;
    setState(() {
      _selectedForDeleteIds.clear();
      _nav.reset();
      _isLoading = false;
    });

    final String summary;
    final Color bgColor;
    if (failedNames.isEmpty) {
      summary =
          'Deleted $deletedCount ${deletedCount == 1 ? 'company' : 'companies'}.';
      bgColor = AppTheme.statusSuccess;
    } else if (deletedCount > 0) {
      summary =
          'Deleted $deletedCount ${deletedCount == 1 ? 'company' : 'companies'}; '
          '${failedNames.length} failed (${failedNames.join(', ')}).';
      bgColor = AppTheme.statusError;
    } else {
      summary =
          'Failed to delete selected ${count == 1 ? 'company' : 'companies'}.';
      bgColor = AppTheme.statusError;
    }

    ScaffoldMessenger.of(context).clearSnackBars();
    ScaffoldMessenger.of(
      context,
    ).showSnackBar(SnackBar(backgroundColor: bgColor, content: Text(summary)));
  }

  Future<void> _submitSelection() async {
    final authState = ref.read(authNotifierProvider);
    final companies = _getFilteredCompanies(authState);
    if (companies.isEmpty) return;

    final safeIndex = _nav.clampedIndex(companies.length);
    final selected = companies[safeIndex];
    final selectedId = selected.id as int;
    final selectedName = selected.companyName as String?;
    setState(() {
      _isLoading = true;
    });

    await ref
        .read(authNotifierProvider.notifier)
        .selectCompany(selectedId, companyName: selectedName);

    if (mounted) {
      setState(() {
        _isLoading = false;
      });
    }
  }

  List<dynamic> _getFilteredCompanies(AuthState authState) {
    final query = _searchController.text.toLowerCase();
    final all = authState.authorizedCompanies ?? [];
    return all
        .where((c) => c.companyName.toLowerCase().contains(query))
        .toList();
  }

  Future<void> _openServerSettingsDialog() async {
    final saved = await showServerSettingsDialog(context, ref);
    if (saved == true && mounted) {
      await ref.read(authNotifierProvider.notifier).fetchAuthorizedCompanies();
    }
  }

  Future<void> _openCreateCompanyDialog() async {
    final created = await showDialog<bool>(
      context: context,
      builder: (ctx) => const _CreateCompanyDialog(),
    );
    if (created == true && mounted) {
      await ref.read(authNotifierProvider.notifier).fetchAuthorizedCompanies();
      if (!mounted) return;
      ScaffoldMessenger.of(context).showSnackBar(
        const SnackBar(
          backgroundColor: AppTheme.statusSuccess,
          content: Text(
            'Company created & provisioned with Chart of Accounts, FY & Main Warehouse.',
          ),
        ),
      );
    }
  }

  String _formatSyncSize(int? bytes) {
    if (bytes == null || bytes <= 0) return 'Unknown size';
    if (bytes < 1024) return '$bytes B';
    if (bytes < 1024 * 1024) {
      return '${(bytes / 1024).toStringAsFixed(1)} KB';
    }
    return '${(bytes / (1024 * 1024)).toStringAsFixed(2)} MB';
  }

  String _formatSyncDateIst(DateTime? utc) {
    if (utc == null) return 'Unknown date';
    final ist = utc.toUtc().add(const Duration(hours: 5, minutes: 30));
    String two(int n) => n.toString().padLeft(2, '0');
    final hour12 = ist.hour % 12 == 0 ? 12 : ist.hour % 12;
    final amPm = ist.hour >= 12 ? 'PM' : 'AM';
    return '${two(ist.day)}-${two(ist.month)}-${ist.year} ${two(hour12)}:${two(ist.minute)} $amPm IST';
  }

  void _showSyncStatusSnackBar(
    String message, {
    required Color backgroundColor,
    bool showRetry = false,
  }) {
    if (!mounted) return;
    ScaffoldMessenger.of(context).showSnackBar(
      SnackBar(
        backgroundColor: backgroundColor,
        duration: const Duration(seconds: 6),
        content: Text(message),
        action: showRetry
            ? SnackBarAction(
                label: 'Retry',
                textColor: Colors.white,
                onPressed: _checkGoogleDriveSyncOnStartup,
              )
            : null,
      ),
    );
  }

  Future<void> _checkGoogleDriveSyncOnStartup() async {
    try {
      final repo = ref.read(cloudBackupRepositoryProvider);
      final syncInfo = await repo.checkSync();
      if (!mounted) return;

      if (syncInfo.status == 'NotConnected') {
        return;
      }

      if (syncInfo.status == 'Offline') {
        _showSyncStatusSnackBar(
          syncInfo.message ??
              'Google Drive offline. Continuing with local database.',
          backgroundColor: AppTheme.statusWarning,
          showRetry: true,
        );
        return;
      }

      if (syncInfo.status == 'WorkspaceMismatch') {
        _showSyncStatusSnackBar(
          syncInfo.conflictReason ?? 'Google Drive backup belongs to a different workspace. Import the matching Workspace Recovery Key in Settings.',
          backgroundColor: AppTheme.statusError,
        );
        return;
      }

      if (syncInfo.status == 'AuthExpired') {
        _showSyncStatusSnackBar(
          syncInfo.message ??
              'Google Drive authorization expired. Reconnect in Settings.',
          backgroundColor: AppTheme.statusError,
        );
        return;
      }

      if (syncInfo.status == 'Error') {
        _showSyncStatusSnackBar(
          'Google Drive sync check failed: ${syncInfo.message ?? 'Unknown error'}',
          backgroundColor: AppTheme.statusError,
          showRetry: true,
        );
        return;
      }

      if (syncInfo.pendingUploadCount > 0 && !syncInfo.updateAvailable) {
        try {
          final uploaded = await repo.processPendingUploads();
          if (mounted && uploaded > 0) {
            _showSyncStatusSnackBar(
              'Uploaded $uploaded pending offline backup(s) to Google Drive.',
              backgroundColor: AppTheme.statusSuccess,
            );
          }
        } catch (e) {
          _showSyncStatusSnackBar(
            'Pending backup upload deferred: $e',
            backgroundColor: AppTheme.statusWarning,
            showRetry: true,
          );
        }
        return;
      }

      if (!syncInfo.updateAvailable ||
          syncInfo.driveFileId == null ||
          syncInfo.driveFileId!.isEmpty) {
        return;
      }

      final isConflict = syncInfo.hasConflict;
      final confirmed = await showDialog<bool>(
        context: context,
        barrierDismissible: false,
        builder: (dialogContext) => AlertDialog(
          title: Row(
            children: [
              Icon(
                isConflict
                    ? Icons.warning_amber_rounded
                    : Icons.cloud_download_outlined,
                color: isConflict ? AppTheme.statusError : AppTheme.primaryBlue,
              ),
              const SizedBox(width: 10),
              Expanded(
                child: Text(
                  isConflict
                      ? 'Sync Conflict Detected'
                      : 'Google Drive Backup Update',
                ),
              ),
            ],
          ),
          content: Column(
            mainAxisSize: MainAxisSize.min,
            crossAxisAlignment: CrossAxisAlignment.start,
            children: [
              Text(
                isConflict
                    ? (syncInfo.conflictReason ??
                          'Both this PC and Google Drive have separate changes. Restoring will replace local changes after a safety backup.')
                    : 'A newer encrypted backup was found on Google Drive. Do you want to download and restore it now?',
              ),
              const SizedBox(height: 12),
              Container(
                width: double.infinity,
                padding: const EdgeInsets.all(12),
                decoration: BoxDecoration(
                  color:
                      (isConflict ? AppTheme.statusError : AppTheme.primaryBlue)
                          .withValues(alpha: 0.06),
                  borderRadius: BorderRadius.circular(8),
                  border: Border.all(
                    color:
                        (isConflict
                                ? AppTheme.statusError
                                : AppTheme.primaryBlue)
                            .withValues(alpha: 0.25),
                  ),
                ),
                child: Column(
                  crossAxisAlignment: CrossAxisAlignment.start,
                  children: [
                    Text(
                      'File: ${syncInfo.fileName ?? 'CheckBook Backup'}',
                      style: const TextStyle(fontWeight: FontWeight.w600),
                    ),
                    const SizedBox(height: 4),
                    Text(
                      'Date: ${_formatSyncDateIst(syncInfo.backupCreatedAtUtc)}',
                    ),
                    const SizedBox(height: 4),
                    Text('Size: ${_formatSyncSize(syncInfo.sizeBytes)}'),
                    if (syncInfo.sourceDeviceId != null &&
                        syncInfo.sourceDeviceId!.isNotEmpty) ...[
                      const SizedBox(height: 4),
                      Text('Source PC: ${syncInfo.sourceDeviceId}'),
                    ],
                  ],
                ),
              ),
              const SizedBox(height: 10),
              const Text(
                'A local safety backup is created automatically before replacing local companies. This PC keeps its own Google Drive connection.',
                style: TextStyle(fontSize: 12, color: Colors.black54),
              ),
            ],
          ),
          actions: [
            TextButton(
              onPressed: () => Navigator.of(dialogContext).pop(false),
              child: Text(isConflict ? 'Keep Local Work' : 'Skip'),
            ),
            FilledButton.icon(
              style: isConflict
                  ? FilledButton.styleFrom(
                      backgroundColor: AppTheme.statusError,
                    )
                  : null,
              onPressed: () => Navigator.of(dialogContext).pop(true),
              icon: const Icon(Icons.sync),
              label: Text(
                isConflict ? 'Overwrite Local & Sync' : 'Restore & Sync Now',
              ),
            ),
          ],
        ),
      );

      if (confirmed == true && mounted) {
        await _performStartupCloudRestore(
          syncInfo,
          forceOverwriteConflict: isConflict,
        );
      }
    } catch (e) {
      _showSyncStatusSnackBar(
        'Google Drive startup sync unavailable: $e',
        backgroundColor: AppTheme.statusWarning,
        showRetry: true,
      );
    }
  }

  Future<void> _performStartupCloudRestore(
    CloudBackupSyncCheckDto syncInfo, {
    bool forceOverwriteConflict = false,
  }) async {
    showDialog<void>(
      context: context,
      barrierDismissible: false,
      builder: (_) => const AlertDialog(
        content: Row(
          children: [
            CircularProgressIndicator(),
            SizedBox(width: 16),
            Expanded(
              child: Text(
                'Downloading, verifying & restoring companies from Google Drive...',
              ),
            ),
          ],
        ),
      ),
    );

    try {
      final result = await ref
          .read(cloudBackupRepositoryProvider)
          .restoreRemote(
            syncInfo.driveFileId!,
            confirmOverwrite: true,
            forceOverwriteConflict: forceOverwriteConflict,
          );
      if (mounted) {
        Navigator.of(context, rootNavigator: true).pop();
      }
      await ref.read(authNotifierProvider.notifier).fetchAuthorizedCompanies();
      if (!mounted) return;
      _showSyncStatusSnackBar(
        'Synced "${result.restoredFile}" (safety backup: ${result.safetyBackupFile})',
        backgroundColor: AppTheme.statusSuccess,
      );
    } catch (e) {
      if (mounted) {
        Navigator.of(context, rootNavigator: true).pop();
        _showSyncStatusSnackBar(
          'Google Drive sync failed: $e',
          backgroundColor: AppTheme.statusError,
          showRetry: true,
        );
      }
    }
  }

  Future<void> _openRestoreCompanyDialog(AuthState authState) async {
    final companies =
        authState.authorizedCompanies ?? const <AuthorizedCompany>[];
    final result = await showCompanyRestoreDialog(
      context,
      companies: companies,
    );
    if (result == null || !mounted) return;

    await ref.read(authNotifierProvider.notifier).fetchAuthorizedCompanies();
    if (!mounted) return;
    ScaffoldMessenger.of(context).showSnackBar(
      SnackBar(
        backgroundColor: AppTheme.statusSuccess,
        content: Text(
          'Restored "${result.companyName}" (${result.totalRecordsRestored} records)',
        ),
      ),
    );
  }

  @override
  Widget build(BuildContext context) {
    final authState = ref.watch(authNotifierProvider);
    final urlResolution = ref.watch(apiUrlResolutionProvider);
    final theme = Theme.of(context);
    final colorScheme = theme.colorScheme;
    final isDark = theme.brightness == Brightness.dark;
    final scaffoldBg = theme.scaffoldBackgroundColor;
    final surfaceBg = colorScheme.surface;
    final onSurface = colorScheme.onSurface;
    final secondaryText =
        theme.textTheme.bodyMedium?.color ?? AppTheme.textSecondary;
    final mutedText = theme.textTheme.bodySmall?.color ?? AppTheme.textMuted;
    final borderCol = isDark ? AppTheme.darkBorder : theme.dividerColor;

    if (authState.isSwitchingCompany) {
      return Scaffold(
        backgroundColor: scaffoldBg,
        body: CompanySwitchingView(
          targetName: authState.switchingCompanyName ?? 'workspace',
          isInitialOpen: true,
        ),
      );
    }

    if (authState.authorizedCompanies == null &&
        authState.companySelectionError == null) {
      return const Scaffold(body: Center(child: CircularProgressIndicator()));
    }

    final user = authState.user;
    final role = user?.role ?? '';
    final isSuperAdmin = role.toLowerCase() == 'superadmin';
    if (isSuperAdmin && !_syncCheckStarted) {
      _syncCheckStarted = true;
      WidgetsBinding.instance.addPostFrameCallback((_) {
        if (mounted) _checkGoogleDriveSyncOnStartup();
      });
    }
    final canCreateCompany = isSuperAdmin || role.toLowerCase() == 'admin';
    final canDeleteCompany = isSuperAdmin;
    final displayName = (user?.fullName.isNotEmpty == true)
        ? user!.fullName
        : (user?.userName ?? '');

    if (authState.authorizedCompanies != null &&
        authState.authorizedCompanies!.isEmpty) {
      _lastCompanies = const [];
      _lastCanCreateCompany = canCreateCompany;
      _lastCanDeleteCompany = false;
      return Focus(
        focusNode: _rootFocusNode,
        autofocus: true,
        child: Scaffold(
          backgroundColor: scaffoldBg,
          body: Center(
            child: ConstrainedBox(
              constraints: const BoxConstraints(maxWidth: 460),
              child: Padding(
                padding: const EdgeInsets.all(24),
                child: Card(
                  color: surfaceBg,
                  shape: RoundedRectangleBorder(
                    borderRadius: BorderRadius.circular(14),
                    side: BorderSide(color: borderCol),
                  ),
                  child: Padding(
                    padding: const EdgeInsets.all(28),
                    child: Column(
                      mainAxisSize: MainAxisSize.min,
                      children: [
                        Image.asset(
                          isDark
                              ? 'assets/branding/sidebar-logo-dark-2x.png'
                              : 'assets/branding/checkbook-logo-light.png',
                          height: 30,
                          fit: BoxFit.contain,
                          filterQuality: FilterQuality.medium,
                          errorBuilder: (_, _, _) => const SizedBox.shrink(),
                        ),
                        const SizedBox(height: 18),
                        Icon(
                          canCreateCompany
                              ? Icons.add_business_outlined
                              : Icons.business_outlined,
                          size: 48,
                          color: canCreateCompany
                              ? colorScheme.primary
                              : AppTheme.statusError,
                        ),
                        const SizedBox(height: 16),
                        Text(
                          canCreateCompany
                              ? 'No active companies found. Create a new company to get started.'
                              : 'No companies are assigned to your account.',
                          textAlign: TextAlign.center,
                          style: TextStyle(
                            fontSize: 17,
                            fontWeight: FontWeight.w600,
                            color: onSurface,
                          ),
                        ),
                        const SizedBox(height: 24),
                        Wrap(
                          spacing: 12,
                          runSpacing: 12,
                          alignment: WrapAlignment.center,
                          crossAxisAlignment: WrapCrossAlignment.center,
                          children: [
                            if (canCreateCompany)
                              ShortcutTooltip.fromId(
                                shortcutId: 'company_select.new',
                                fallbackLabel: 'Create New Company',
                                child: ElevatedButton.icon(
                                  style: ElevatedButton.styleFrom(
                                    backgroundColor: AppTheme.primaryBlue,
                                    foregroundColor: Colors.white,
                                    minimumSize: const Size(0, 44),
                                    padding: const EdgeInsets.symmetric(
                                      horizontal: 18,
                                      vertical: 12,
                                    ),
                                  ),
                                  onPressed: _isLoading
                                      ? null
                                      : _openCreateCompanyDialog,
                                  icon: const Icon(
                                    Icons.business_outlined,
                                    size: 18,
                                  ),
                                  label: const Text('+ Create New Company'),
                                ),
                              ),
                            if (isSuperAdmin)
                              OutlinedButton.icon(
                                key: const Key('company_select_restore_btn'),
                                style: OutlinedButton.styleFrom(
                                  minimumSize: const Size(0, 44),
                                  padding: const EdgeInsets.symmetric(
                                    horizontal: 18,
                                    vertical: 12,
                                  ),
                                ),
                                onPressed: _isLoading
                                    ? null
                                    : () =>
                                          _openRestoreCompanyDialog(authState),
                                icon: const Icon(
                                  Icons.restore_page_outlined,
                                  size: 18,
                                ),
                                label: const Text('Restore Company (.zip)'),
                              ),
                            if (!urlResolution.isSameOriginWeb)
                              IconButton(
                                key: const Key(
                                  'company_server_settings_button',
                                ),
                                icon: const Icon(
                                  Icons.settings_outlined,
                                  size: 20,
                                ),
                                tooltip: 'Server URL Settings',
                                onPressed: _openServerSettingsDialog,
                              ),
                            ShortcutTooltip.fromId(
                              shortcutId: 'company_select.logout',
                              fallbackLabel: 'Logout',
                              child: OutlinedButton.icon(
                                style: OutlinedButton.styleFrom(
                                  minimumSize: const Size(0, 44),
                                  padding: const EdgeInsets.symmetric(
                                    horizontal: 18,
                                    vertical: 12,
                                  ),
                                ),
                                onPressed: _isLoading
                                    ? null
                                    : () => ref
                                          .read(authNotifierProvider.notifier)
                                          .logout(),
                                icon: const Icon(Icons.logout, size: 18),
                                label: const Text('Logout'),
                              ),
                            ),
                          ],
                        ),
                      ],
                    ),
                  ),
                ),
              ),
            ),
          ),
        ),
      );
    }

    final filteredCompanies = _getFilteredCompanies(authState);
    _lastCompanies = filteredCompanies;
    _lastCanCreateCompany = canCreateCompany;
    _lastCanDeleteCompany = canDeleteCompany;

    return Focus(
      focusNode: _rootFocusNode,
      autofocus: true,
      child: Scaffold(
        backgroundColor: scaffoldBg,
        body: Column(
          children: [
            // Sleek 60px Brand Header Bar
            Container(
              constraints: const BoxConstraints(minHeight: 60),
              decoration: BoxDecoration(
                color: surfaceBg,
                border: Border(bottom: BorderSide(color: borderCol)),
              ),
              padding: const EdgeInsets.symmetric(horizontal: 24, vertical: 10),
              child: SafeArea(
                bottom: false,
                child: Row(
                  children: [
                    Flexible(
                      child: Wrap(
                        spacing: 12,
                        runSpacing: 4,
                        crossAxisAlignment: WrapCrossAlignment.center,
                        children: [
                          Image.asset(
                            isDark
                                ? 'assets/branding/sidebar-logo-dark-2x.png'
                                : 'assets/branding/checkbook-logo-light.png',
                            height: 28,
                            fit: BoxFit.contain,
                            filterQuality: FilterQuality.medium,
                            errorBuilder: (_, _, _) => Text(
                              'CheckBook',
                              style: TextStyle(
                                color: onSurface,
                                fontWeight: FontWeight.w800,
                                fontSize: 16,
                              ),
                            ),
                          ),
                          Container(width: 1, height: 20, color: borderCol),
                          Text(
                            ref.watch(appStringsProvider).selectCompany,
                            style: TextStyle(
                              color: secondaryText,
                              fontSize: 13,
                              fontWeight: FontWeight.w600,
                            ),
                          ),
                        ],
                      ),
                    ),
                    const SizedBox(width: 16),
                    Expanded(
                      child: Align(
                        alignment: Alignment.centerRight,
                        child: Wrap(
                          spacing: 10,
                          runSpacing: 8,
                          alignment: WrapAlignment.end,
                          crossAxisAlignment: WrapCrossAlignment.center,
                          children: [
                            if (displayName.isNotEmpty)
                              Container(
                                padding: const EdgeInsets.symmetric(
                                  horizontal: 12,
                                  vertical: 6,
                                ),
                                decoration: BoxDecoration(
                                  color: scaffoldBg,
                                  borderRadius: BorderRadius.circular(20),
                                  border: Border.all(color: borderCol),
                                ),
                                child: Row(
                                  mainAxisSize: MainAxisSize.min,
                                  children: [
                                    Icon(
                                      Icons.person_outline,
                                      size: 15,
                                      color: secondaryText,
                                    ),
                                    const SizedBox(width: 6),
                                    Text(
                                      role.isNotEmpty
                                          ? '$displayName · $role'
                                          : displayName,
                                      style: TextStyle(
                                        color: onSurface,
                                        fontSize: 12,
                                        fontWeight: FontWeight.w500,
                                      ),
                                    ),
                                  ],
                                ),
                              ),
                            if (!urlResolution.isSameOriginWeb)
                              IconButton(
                                key: const Key(
                                  'company_server_settings_button',
                                ),
                                icon: const Icon(
                                  Icons.settings_outlined,
                                  size: 20,
                                ),
                                tooltip: 'Server URL Settings',
                                onPressed: _openServerSettingsDialog,
                              ),
                            ShortcutTooltip.fromId(
                              shortcutId: 'company_select.logout',
                              fallbackLabel: 'Logout',
                              child: OutlinedButton.icon(
                                style: OutlinedButton.styleFrom(
                                  foregroundColor: onSurface,
                                  minimumSize: const Size(0, 36),
                                  padding: const EdgeInsets.symmetric(
                                    horizontal: 12,
                                    vertical: 8,
                                  ),
                                  side: BorderSide(color: borderCol),
                                  shape: RoundedRectangleBorder(
                                    borderRadius: BorderRadius.circular(8),
                                  ),
                                ),
                                onPressed: () => ref
                                    .read(authNotifierProvider.notifier)
                                    .logout(),
                                icon: const Icon(Icons.logout, size: 16),
                                label: const Text('Logout'),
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

            // Main Workspace Selector Canvas
            Expanded(
              child: Center(
                child: ConstrainedBox(
                  constraints: const BoxConstraints(maxWidth: 1120),
                  child: Padding(
                    padding: const EdgeInsets.fromLTRB(24, 24, 24, 16),
                    child: Column(
                      crossAxisAlignment: CrossAxisAlignment.stretch,
                      children: [
                        // Unified Workspace Toolbar
                        Row(
                          mainAxisAlignment: MainAxisAlignment.spaceBetween,
                          crossAxisAlignment: CrossAxisAlignment.center,
                          children: [
                            Expanded(
                              child: Wrap(
                                spacing: 12,
                                runSpacing: 8,
                                crossAxisAlignment: WrapCrossAlignment.center,
                                children: [
                                  Text(
                                    ref
                                        .watch(appStringsProvider)
                                        .chooseYourWorkspace,
                                    style: Theme.of(context)
                                        .textTheme
                                        .headlineMedium
                                        ?.copyWith(
                                          color: onSurface,
                                          fontWeight: FontWeight.w700,
                                        ),
                                  ),
                                  Container(
                                    padding: const EdgeInsets.symmetric(
                                      horizontal: 10,
                                      vertical: 4,
                                    ),
                                    decoration: BoxDecoration(
                                      color: isDark
                                          ? AppTheme.primaryBlue.withValues(
                                              alpha: 0.18,
                                            )
                                          : AppTheme.cobaltSoft,
                                      borderRadius: BorderRadius.circular(20),
                                      border: Border.all(
                                        color: AppTheme.primaryBlue.withValues(
                                          alpha: 0.30,
                                        ),
                                      ),
                                    ),
                                    child: Text(
                                      '${filteredCompanies.length} ${filteredCompanies.length == 1 ? 'Company' : 'Companies'}',
                                      style: TextStyle(
                                        color: isDark
                                            ? const Color(0xFF93C5FD)
                                            : AppTheme.primaryBlue,
                                        fontSize: 12,
                                        fontWeight: FontWeight.w600,
                                      ),
                                    ),
                                  ),
                                ],
                              ),
                            ),
                            if (isSuperAdmin || canCreateCompany) ...[
                              const SizedBox(width: 12),
                              Wrap(
                                spacing: 10,
                                runSpacing: 8,
                                crossAxisAlignment: WrapCrossAlignment.center,
                                children: [
                                  if (isSuperAdmin)
                                    OutlinedButton.icon(
                                      key: const Key(
                                        'company_select_restore_btn',
                                      ),
                                      style: OutlinedButton.styleFrom(
                                        backgroundColor: surfaceBg,
                                        foregroundColor: onSurface,
                                        minimumSize: const Size(0, 42),
                                        padding: const EdgeInsets.symmetric(
                                          horizontal: 14,
                                          vertical: 10,
                                        ),
                                        side: BorderSide(color: borderCol),
                                        shape: RoundedRectangleBorder(
                                          borderRadius: BorderRadius.circular(
                                            8,
                                          ),
                                        ),
                                      ),
                                      onPressed: _isLoading
                                          ? null
                                          : () => _openRestoreCompanyDialog(
                                              authState,
                                            ),
                                      icon: const Icon(
                                        Icons.restore_page_outlined,
                                        size: 18,
                                      ),
                                      label: const Text(
                                        'Restore Company (.zip)',
                                      ),
                                    ),
                                  if (canCreateCompany)
                                    ShortcutTooltip.fromId(
                                      shortcutId: 'company_select.new',
                                      fallbackLabel: 'Create New Company',
                                      child: ElevatedButton.icon(
                                        style: ElevatedButton.styleFrom(
                                          backgroundColor: AppTheme.primaryBlue,
                                          foregroundColor: Colors.white,
                                          minimumSize: const Size(0, 42),
                                          padding: const EdgeInsets.symmetric(
                                            horizontal: 16,
                                            vertical: 10,
                                          ),
                                          shape: RoundedRectangleBorder(
                                            borderRadius: BorderRadius.circular(
                                              8,
                                            ),
                                          ),
                                        ),
                                        onPressed: _isLoading
                                            ? null
                                            : _openCreateCompanyDialog,
                                        icon: const Icon(
                                          Icons.business_outlined,
                                          size: 18,
                                        ),
                                        label: const Text(
                                          '+ Create New Company',
                                        ),
                                      ),
                                    ),
                                ],
                              ),
                            ],
                          ],
                        ),
                        const SizedBox(height: 6),
                        Text(
                          'Select an authorized company workspace to launch CheckBook AI OS.',
                          style: Theme.of(context).textTheme.bodyMedium,
                        ),
                        const SizedBox(height: 18),

                        if (authState.companySelectionError != null)
                          Container(
                            padding: const EdgeInsets.symmetric(
                              horizontal: 14,
                              vertical: 12,
                            ),
                            margin: const EdgeInsets.only(bottom: 16),
                            decoration: BoxDecoration(
                              color: Colors.red.shade50,
                              borderRadius: BorderRadius.circular(8),
                              border: Border.all(color: Colors.red.shade200),
                            ),
                            child: Row(
                              children: [
                                Icon(
                                  Icons.error_outline,
                                  size: 18,
                                  color: Colors.red.shade700,
                                ),
                                const SizedBox(width: 10),
                                Expanded(
                                  child: Text(
                                    authState.companySelectionError!,
                                    style: TextStyle(
                                      color: Colors.red.shade700,
                                    ),
                                  ),
                                ),
                                const SizedBox(width: 8),
                                OutlinedButton.icon(
                                  key: const Key(
                                    'company_selection_retry_button',
                                  ),
                                  style: OutlinedButton.styleFrom(
                                    foregroundColor: Colors.red.shade800,
                                    side: BorderSide(
                                      color: Colors.red.shade300,
                                    ),
                                    minimumSize: const Size(0, 34),
                                    padding: const EdgeInsets.symmetric(
                                      horizontal: 12,
                                      vertical: 6,
                                    ),
                                  ),
                                  onPressed: () => ref
                                      .read(authNotifierProvider.notifier)
                                      .fetchAuthorizedCompanies(),
                                  icon: const Icon(Icons.refresh, size: 16),
                                  label: const Text('Retry'),
                                ),
                              ],
                            ),
                          ),

                        // Sleek Search Bar with '/' keyboard hint badge
                        TextField(
                          controller: _searchController,
                          focusNode: _searchFocusNode,
                          textInputAction: TextInputAction.search,
                          decoration: InputDecoration(
                            labelText: ref
                                .watch(appStringsProvider)
                                .searchCompanies,
                            hintText: 'Type company name to filter...',
                            prefixIcon: Icon(
                              Icons.search,
                              color: secondaryText,
                            ),
                            suffixIcon: Padding(
                              padding: const EdgeInsets.only(right: 10),
                              child: UnconstrainedBox(
                                child: Container(
                                  padding: const EdgeInsets.symmetric(
                                    horizontal: 8,
                                    vertical: 3,
                                  ),
                                  decoration: BoxDecoration(
                                    color: scaffoldBg,
                                    borderRadius: BorderRadius.circular(5),
                                    border: Border.all(color: borderCol),
                                  ),
                                  child: Text(
                                    '/',
                                    style: TextStyle(
                                      color: mutedText,
                                      fontSize: 12,
                                      fontWeight: FontWeight.w700,
                                    ),
                                  ),
                                ),
                              ),
                            ),
                          ),
                          enabled: !_isLoading,
                        ),
                        const SizedBox(height: 14),

                        if (canDeleteCompany &&
                            _selectedForDeleteIds.isNotEmpty) ...[
                          Container(
                            padding: const EdgeInsets.symmetric(
                              horizontal: 14,
                              vertical: 8,
                            ),
                            margin: const EdgeInsets.only(bottom: 10),
                            decoration: BoxDecoration(
                              color: AppTheme.statusError.withValues(
                                alpha: 0.06,
                              ),
                              borderRadius: BorderRadius.circular(10),
                              border: Border.all(
                                color: AppTheme.statusError.withValues(
                                  alpha: 0.25,
                                ),
                              ),
                            ),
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
                                      Icons.checklist_rounded,
                                      size: 18,
                                      color: AppTheme.statusError,
                                    ),
                                    const SizedBox(width: 8),
                                    Text(
                                      '${_selectedForDeleteIds.length} selected',
                                      style: TextStyle(
                                        color: onSurface,
                                        fontWeight: FontWeight.w700,
                                        fontSize: 13,
                                      ),
                                    ),
                                  ],
                                ),
                                Wrap(
                                  spacing: 8,
                                  runSpacing: 8,
                                  crossAxisAlignment: WrapCrossAlignment.center,
                                  children: [
                                    TextButton(
                                      onPressed:
                                          _isLoading ||
                                              filteredCompanies.isEmpty
                                          ? null
                                          : () {
                                              setState(() {
                                                _selectedForDeleteIds.addAll(
                                                  filteredCompanies.map(
                                                    (c) => c.id as int,
                                                  ),
                                                );
                                              });
                                            },
                                      child: const Text(
                                        'Select All (filtered)',
                                      ),
                                    ),
                                    TextButton(
                                      onPressed: _isLoading
                                          ? null
                                          : () {
                                              setState(() {
                                                _selectedForDeleteIds.clear();
                                              });
                                            },
                                      child: const Text('Clear'),
                                    ),
                                    Tooltip(
                                      message:
                                          'Delete Selected Companies • Delete',
                                      child: ElevatedButton.icon(
                                        style: ElevatedButton.styleFrom(
                                          backgroundColor: AppTheme.statusError,
                                          foregroundColor: Colors.white,
                                          minimumSize: const Size(0, 38),
                                          padding: const EdgeInsets.symmetric(
                                            horizontal: 14,
                                            vertical: 8,
                                          ),
                                          shape: RoundedRectangleBorder(
                                            borderRadius: BorderRadius.circular(
                                              8,
                                            ),
                                          ),
                                        ),
                                        onPressed: _isLoading
                                            ? null
                                            : () => _confirmAndBulkDeleteCompanies(
                                                authState.authorizedCompanies ??
                                                    filteredCompanies,
                                              ),
                                        icon: const Icon(
                                          Icons.delete_sweep_outlined,
                                          size: 18,
                                        ),
                                        label: Text(
                                          'Delete Selected (${_selectedForDeleteIds.length})',
                                        ),
                                      ),
                                    ),
                                  ],
                                ),
                              ],
                            ),
                          ),
                        ],

                        // Responsive Grid of Modern Company Cards
                        Expanded(
                          child: filteredCompanies.isEmpty
                              ? Center(
                                  child: Column(
                                    mainAxisSize: MainAxisSize.min,
                                    children: [
                                      Icon(
                                        authState.authorizedCompanies == null &&
                                                authState
                                                        .companySelectionError !=
                                                    null
                                            ? Icons.cloud_off_outlined
                                            : Icons.search_off_rounded,
                                        size: 40,
                                        color: mutedText,
                                      ),
                                      const SizedBox(height: 10),
                                      Text(
                                        authState.authorizedCompanies == null &&
                                                authState
                                                        .companySelectionError !=
                                                    null
                                            ? 'Unable to load companies. Check Server URL settings or tap Retry.'
                                            : 'No companies match "${_searchController.text}".',
                                        style: Theme.of(context)
                                            .textTheme
                                            .bodyMedium,
                                      ),
                                    ],
                                  ),
                                )
                              : LayoutBuilder(
                                  builder: (context, gridConstraints) {
                                    final w = gridConstraints.maxWidth;
                                    final crossAxisCount = w >= 1020
                                        ? 3
                                        : (w >= 680 ? 2 : 1);
                                    return GridView.builder(
                                      itemCount: filteredCompanies.length,
                                      gridDelegate:
                                          SliverGridDelegateWithFixedCrossAxisCount(
                                            crossAxisCount: crossAxisCount,
                                            mainAxisSpacing: 16,
                                            crossAxisSpacing: 16,
                                            mainAxisExtent: 132,
                                          ),
                                      itemBuilder: (context, index) {
                                        final company =
                                            filteredCompanies[index];
                                        final companyId = company.id as int;
                                        final isSelected =
                                            index ==
                                            _nav.clampedIndex(
                                              filteredCompanies.length,
                                            );
                                        return KeyedSubtree(
                                          key: _nav.keyForRow(index),
                                          child: _CompanyWorkspaceCard(
                                            companyId: companyId,
                                            companyName: company.companyName,
                                            isSelected: isSelected,
                                            isLoading: _isLoading,
                                            isCheckedForDelete: canDeleteCompany
                                                ? _selectedForDeleteIds
                                                      .contains(companyId)
                                                : null,
                                            onToggleDeleteSelection:
                                                canDeleteCompany
                                                ? () => _toggleDeleteSelection(
                                                    companyId,
                                                  )
                                                : null,
                                            onTap: () {
                                              setState(() {
                                                _nav.setSelectedIndex(
                                                  index,
                                                  itemCount:
                                                      filteredCompanies.length,
                                                  scroll: false,
                                                );
                                              });
                                            },
                                            onDoubleTap: () {
                                              setState(() {
                                                _nav.setSelectedIndex(
                                                  index,
                                                  itemCount:
                                                      filteredCompanies.length,
                                                  scroll: false,
                                                );
                                              });
                                              _submitSelection();
                                            },
                                            onOpen: () {
                                              setState(() {
                                                _nav.setSelectedIndex(
                                                  index,
                                                  itemCount:
                                                      filteredCompanies.length,
                                                  scroll: false,
                                                );
                                              });
                                              _submitSelection();
                                            },
                                            onDelete: canDeleteCompany
                                                ? () =>
                                                      _confirmAndDeleteCompany(
                                                        companyId,
                                                        company.companyName
                                                            as String,
                                                      )
                                                : null,
                                          ),
                                        );
                                      },
                                    );
                                  },
                                ),
                        ),
                        const SizedBox(height: 16),

                        // Bottom Action Bar
                        Container(
                          padding: const EdgeInsets.only(top: 14),
                          decoration: BoxDecoration(
                            border: Border(top: BorderSide(color: borderCol)),
                          ),
                          child: Wrap(
                            spacing: 16,
                            runSpacing: 12,
                            alignment: WrapAlignment.spaceBetween,
                            crossAxisAlignment: WrapCrossAlignment.center,
                            children: [
                              Wrap(
                                spacing: 12,
                                runSpacing: 6,
                                children: [
                                  const _KeyHint(
                                    keys: '↑ ↓',
                                    label: 'Navigate',
                                  ),
                                  const _KeyHint(keys: 'Enter', label: 'Open'),
                                  if (canDeleteCompany) ...[
                                    const _KeyHint(
                                      keys: 'Space',
                                      label: 'Select',
                                    ),
                                    const _KeyHint(
                                      keys: 'Del',
                                      label: 'Delete',
                                    ),
                                  ],
                                  const _KeyHint(keys: 'Esc', label: 'Logout'),
                                ],
                              ),
                              ElevatedButton(
                                style: ElevatedButton.styleFrom(
                                  minimumSize: const Size(140, 40),
                                  padding: const EdgeInsets.symmetric(
                                    horizontal: 20,
                                    vertical: 10,
                                  ),
                                ),
                                onPressed:
                                    _isLoading || filteredCompanies.isEmpty
                                    ? null
                                    : _submitSelection,
                                child: _isLoading
                                    ? const SizedBox(
                                        width: 18,
                                        height: 18,
                                        child: CircularProgressIndicator(
                                          strokeWidth: 2,
                                          color: Colors.white,
                                        ),
                                      )
                                    : const Text('Continue'),
                              ),
                            ],
                          ),
                        ),
                      ],
                    ),
                  ),
                ),
              ),
            ),
          ],
        ),
      ),
    );
  }
}

class _CompanyWorkspaceCard extends StatefulWidget {
  const _CompanyWorkspaceCard({
    required this.companyId,
    required this.companyName,
    required this.isSelected,
    required this.isLoading,
    required this.onTap,
    required this.onDoubleTap,
    required this.onOpen,
    this.isCheckedForDelete,
    this.onToggleDeleteSelection,
    this.onDelete,
  });

  final int companyId;
  final String companyName;
  final bool isSelected;
  final bool isLoading;
  final VoidCallback onTap;
  final VoidCallback onDoubleTap;
  final VoidCallback onOpen;
  final bool? isCheckedForDelete;
  final VoidCallback? onToggleDeleteSelection;
  final VoidCallback? onDelete;

  @override
  State<_CompanyWorkspaceCard> createState() => _CompanyWorkspaceCardState();
}

class _CompanyWorkspaceCardState extends State<_CompanyWorkspaceCard> {
  bool _hovered = false;
  bool _deleteHovered = false;

  String _initials(String name) {
    final parts = name
        .trim()
        .split(RegExp(r'\s+'))
        .where((p) => p.isNotEmpty)
        .toList();
    if (parts.isEmpty) return 'CB';
    if (parts.length == 1) {
      return parts.first
          .substring(0, parts.first.length >= 2 ? 2 : 1)
          .toUpperCase();
    }
    return '${parts[0][0]}${parts[1][0]}'.toUpperCase();
  }

  @override
  Widget build(BuildContext context) {
    final theme = Theme.of(context);
    final colorScheme = theme.colorScheme;
    final isDark = theme.brightness == Brightness.dark;
    final surfaceBg = colorScheme.surface;
    final onSurface = colorScheme.onSurface;
    final secondaryText =
        theme.textTheme.bodyMedium?.color ?? AppTheme.textSecondary;
    final mutedText = theme.textTheme.bodySmall?.color ?? AppTheme.textMuted;
    final defaultBorder = isDark ? AppTheme.darkBorder : theme.dividerColor;

    final isChecked = widget.isCheckedForDelete == true;
    final isSelected = widget.isSelected;
    final isLoading = widget.isLoading;

    final Color borderColor;
    final double borderWidth;
    if (isChecked) {
      borderColor = AppTheme.statusError;
      borderWidth = 2;
    } else if (isSelected) {
      borderColor = AppTheme.primaryBlue;
      borderWidth = 2;
    } else if (_hovered) {
      borderColor = AppTheme.primaryBlue.withValues(alpha: 0.45);
      borderWidth = 1.5;
    } else {
      borderColor = defaultBorder;
      borderWidth = 1;
    }

    return MouseRegion(
      onEnter: (_) => setState(() => _hovered = true),
      onExit: (_) => setState(() => _hovered = false),
      child: Material(
        color: isChecked
            ? AppTheme.statusError.withValues(alpha: isDark ? 0.14 : 0.04)
            : (isSelected
                  ? AppTheme.primaryBlue.withValues(alpha: isDark ? 0.14 : 0.04)
                  : surfaceBg),
        borderRadius: BorderRadius.circular(12),
        child: AnimatedContainer(
          duration: const Duration(milliseconds: 150),
          decoration: BoxDecoration(
            borderRadius: BorderRadius.circular(12),
            border: Border.all(color: borderColor, width: borderWidth),
            boxShadow: isSelected
                ? [
                    BoxShadow(
                      color: AppTheme.primaryBlue.withValues(alpha: 0.10),
                      blurRadius: 12,
                      offset: const Offset(0, 4),
                    ),
                  ]
                : (_hovered
                      ? [
                          BoxShadow(
                            color: Colors.black.withValues(alpha: 0.04),
                            blurRadius: 8,
                            offset: const Offset(0, 2),
                          ),
                        ]
                      : null),
          ),
          child: ClipRRect(
            borderRadius: BorderRadius.circular(11),
            child: Stack(
              children: [
                Positioned.fill(
                  child: InkWell(
                    onTap: isLoading ? null : widget.onTap,
                    onDoubleTap: isLoading ? null : widget.onDoubleTap,
                    borderRadius: BorderRadius.circular(11),
                  ),
                ),
                Padding(
                  padding: const EdgeInsets.fromLTRB(14, 12, 14, 10),
                  child: Column(
                    crossAxisAlignment: CrossAxisAlignment.stretch,
                    children: [
                      // Top Tier: Avatar + Company Name + Optional Delete & Checkbox
                      Expanded(
                        child: Row(
                          crossAxisAlignment: CrossAxisAlignment.start,
                          children: [
                            if (widget.isCheckedForDelete != null &&
                                widget.onToggleDeleteSelection != null) ...[
                              Padding(
                                padding: const EdgeInsets.only(top: 2),
                                child: SizedBox(
                                  width: 24,
                                  height: 24,
                                  child: Checkbox(
                                    value: isChecked,
                                    activeColor: AppTheme.statusError,
                                    visualDensity: VisualDensity.compact,
                                    onChanged: isLoading
                                        ? null
                                        : (_) =>
                                              widget.onToggleDeleteSelection!(),
                                  ),
                                ),
                              ),
                              const SizedBox(width: 8),
                            ],
                            Expanded(
                              child: IgnorePointer(
                                child: Row(
                                  crossAxisAlignment: CrossAxisAlignment.center,
                                  children: [
                                    Container(
                                      width: 42,
                                      height: 42,
                                      decoration: BoxDecoration(
                                        color: isSelected
                                            ? AppTheme.primaryBlue
                                            : (isDark
                                                  ? Colors.white.withValues(
                                                      alpha: 0.08,
                                                    )
                                                  : AppTheme.primaryNavy
                                                        .withValues(
                                                          alpha: 0.08,
                                                        )),
                                        borderRadius: BorderRadius.circular(10),
                                      ),
                                      alignment: Alignment.center,
                                      child: Text(
                                        _initials(widget.companyName),
                                        style: TextStyle(
                                          color: isSelected
                                              ? Colors.white
                                              : (isDark
                                                    ? Colors.white
                                                    : AppTheme.primaryNavy),
                                          fontWeight: FontWeight.w700,
                                          fontSize: 15,
                                        ),
                                      ),
                                    ),
                                    const SizedBox(width: 12),
                                    Expanded(
                                      child: Text(
                                        widget.companyName,
                                        maxLines: 2,
                                        overflow: TextOverflow.ellipsis,
                                        style: TextStyle(
                                          color: onSurface,
                                          fontWeight: FontWeight.w700,
                                          fontSize: 15,
                                          height: 1.25,
                                        ),
                                      ),
                                    ),
                                  ],
                                ),
                              ),
                            ),
                            if (widget.onDelete != null)
                              MouseRegion(
                                onEnter: (_) =>
                                    setState(() => _deleteHovered = true),
                                onExit: (_) =>
                                    setState(() => _deleteHovered = false),
                                child: Tooltip(
                                  message: 'Delete Company (Delete)',
                                  child: IconButton(
                                    icon: Icon(
                                      Icons.delete_outline,
                                      size: 18,
                                      color: _deleteHovered
                                          ? AppTheme.statusError
                                          : mutedText,
                                    ),
                                    onPressed: isLoading
                                        ? null
                                        : widget.onDelete,
                                    splashRadius: 16,
                                    padding: EdgeInsets.zero,
                                    constraints: const BoxConstraints(
                                      minWidth: 28,
                                      minHeight: 28,
                                    ),
                                  ),
                                ),
                              ),
                          ],
                        ),
                      ),
                      IgnorePointer(
                        child: Divider(
                          height: 12,
                          thickness: 1,
                          color: defaultBorder,
                        ),
                      ),
                      // Bottom Tier: Authentic Metadata Chip + Open CTA
                      Row(
                        mainAxisAlignment: MainAxisAlignment.spaceBetween,
                        crossAxisAlignment: CrossAxisAlignment.center,
                        children: [
                          Flexible(
                            child: IgnorePointer(
                              child: Container(
                                padding: const EdgeInsets.symmetric(
                                  horizontal: 8,
                                  vertical: 3,
                                ),
                                decoration: BoxDecoration(
                                  color: theme.scaffoldBackgroundColor,
                                  borderRadius: BorderRadius.circular(6),
                                  border: Border.all(color: defaultBorder),
                                ),
                                child: Text(
                                  'Workspace #${widget.companyId} · Ready',
                                  maxLines: 1,
                                  overflow: TextOverflow.ellipsis,
                                  style: TextStyle(
                                    color: secondaryText,
                                    fontSize: 11,
                                    fontWeight: FontWeight.w600,
                                  ),
                                ),
                              ),
                            ),
                          ),
                          const SizedBox(width: 8),
                          isSelected
                              ? TextButton(
                                  style: TextButton.styleFrom(
                                    backgroundColor: isDark
                                        ? AppTheme.primaryBlue.withValues(
                                            alpha: 0.22,
                                          )
                                        : AppTheme.cobaltSoft,
                                    foregroundColor: isDark
                                        ? const Color(0xFF93C5FD)
                                        : AppTheme.primaryBlue,
                                    minimumSize: Size.zero,
                                    padding: const EdgeInsets.symmetric(
                                      horizontal: 10,
                                      vertical: 5,
                                    ),
                                    tapTargetSize:
                                        MaterialTapTargetSize.shrinkWrap,
                                    shape: RoundedRectangleBorder(
                                      borderRadius: BorderRadius.circular(6),
                                    ),
                                  ),
                                  onPressed: isLoading ? null : widget.onOpen,
                                  child: const Text(
                                    'Open →',
                                    style: TextStyle(
                                      fontWeight: FontWeight.w700,
                                      fontSize: 12,
                                    ),
                                  ),
                                )
                              : TextButton(
                                  style: TextButton.styleFrom(
                                    foregroundColor: secondaryText,
                                    minimumSize: Size.zero,
                                    padding: const EdgeInsets.symmetric(
                                      horizontal: 8,
                                      vertical: 5,
                                    ),
                                    tapTargetSize:
                                        MaterialTapTargetSize.shrinkWrap,
                                    shape: RoundedRectangleBorder(
                                      borderRadius: BorderRadius.circular(6),
                                    ),
                                  ),
                                  onPressed: isLoading ? null : widget.onOpen,
                                  child: const Text(
                                    'Open →',
                                    style: TextStyle(
                                      fontWeight: FontWeight.w600,
                                      fontSize: 12,
                                    ),
                                  ),
                                ),
                        ],
                      ),
                    ],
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

class _KeyHint extends StatelessWidget {
  const _KeyHint({required this.keys, required this.label});

  final String keys;
  final String label;

  @override
  Widget build(BuildContext context) {
    final theme = Theme.of(context);
    final isDark = theme.brightness == Brightness.dark;
    final borderCol = isDark ? AppTheme.darkBorder : theme.dividerColor;
    final secondaryText =
        theme.textTheme.bodyMedium?.color ?? AppTheme.textSecondary;

    return Row(
      mainAxisSize: MainAxisSize.min,
      children: [
        Container(
          padding: const EdgeInsets.symmetric(horizontal: 7, vertical: 3),
          decoration: BoxDecoration(
            color: theme.colorScheme.surface,
            borderRadius: BorderRadius.circular(5),
            border: Border.all(color: borderCol),
          ),
          child: Text(
            keys,
            style: TextStyle(
              color: theme.colorScheme.onSurface,
              fontSize: 11,
              fontWeight: FontWeight.w600,
            ),
          ),
        ),
        const SizedBox(width: 5),
        Text(label, style: TextStyle(color: secondaryText, fontSize: 12)),
      ],
    );
  }
}

class _UpperCaseTextFormatter extends TextInputFormatter {
  @override
  TextEditingValue formatEditUpdate(
    TextEditingValue oldValue,
    TextEditingValue newValue,
  ) {
    return newValue.copyWith(text: newValue.text.toUpperCase());
  }
}

class _CreateCompanyDialog extends ConsumerStatefulWidget {
  const _CreateCompanyDialog();

  @override
  ConsumerState<_CreateCompanyDialog> createState() =>
      _CreateCompanyDialogState();
}

class _CreateCompanyDialogState extends ConsumerState<_CreateCompanyDialog> {
  final _formKey = GlobalKey<FormState>();
  final _nameCtrl = TextEditingController();
  final _codeCtrl = TextEditingController();
  final _ownerNameCtrl = TextEditingController();
  final _mobileCtrl = TextEditingController();
  final _addressCtrl = TextEditingController();
  final _cityCtrl = TextEditingController();
  final _gstinCtrl = TextEditingController();
  late final TextEditingController _fyCtrl;

  IndianGstState? _selectedState;
  String _pan = '';
  int _registrationType = RegistrationType.regular.value;
  String _businessType = CompanyBusinessTypes.proprietorship;
  late DateTime _fyStartDate;
  late DateTime _fyEndDate;
  bool _fyNameManuallyEdited = false;
  String? _fyDateError;
  bool _saving = false;

  @override
  void initState() {
    super.initState();
    final now = DateTime.now();
    final startYear = now.month >= 4 ? now.year : now.year - 1;
    _fyStartDate = DateTime(startYear, 4, 1);
    _fyEndDate = DateTime(startYear + 1, 3, 31);
    _fyCtrl = TextEditingController(text: _formatDefaultFyName());
  }

  String _formatDefaultFyName() {
    final endYy = (_fyEndDate.year % 100).toString().padLeft(2, '0');
    return '${_fyStartDate.year}-$endYy';
  }

  @override
  void dispose() {
    _nameCtrl.dispose();
    _codeCtrl.dispose();
    _ownerNameCtrl.dispose();
    _mobileCtrl.dispose();
    _addressCtrl.dispose();
    _cityCtrl.dispose();
    _gstinCtrl.dispose();
    _fyCtrl.dispose();
    super.dispose();
  }

  void _onGstinChanged(String value) {
    final gst = value.trim().toUpperCase();
    final matched = resolveIndianGstState(gstin: gst);
    if (matched != null && matched.code != _selectedState?.code) {
      setState(() => _selectedState = matched);
    }
    if (gst.length == 15) {
      if (_pan.isEmpty) {
        _pan = gst.substring(2, 12);
      }
    }
  }

  Future<void> _submit() async {
    final formValid = _formKey.currentState!.validate();
    final datesValid = _fyEndDate.isAfter(_fyStartDate);
    setState(() {
      _fyDateError = datesValid ? null : 'End date must be after start date';
    });
    if (!formValid || !datesValid) return;

    setState(() => _saving = true);

    final gst = _gstinCtrl.text.trim().toUpperCase();
    final derivedPan = (_pan.isEmpty && gst.length == 15)
        ? gst.substring(2, 12)
        : _pan;

    final dto = CompanyCreateDto(
      companyName: _nameCtrl.text.trim(),
      companyCode: _codeCtrl.text.trim().toUpperCase(),
      city: _cityCtrl.text.trim(),
      pinCode: '',
      pan: derivedPan,
      ownerName: _ownerNameCtrl.text.trim(),
      mobileNo: _mobileCtrl.text.trim(),
      email: '',
      address: _addressCtrl.text.trim(),
      gstNo: _registrationType == RegistrationType.unregistered.value
          ? ''
          : gst,
      stateCode:
          _selectedState?.code ?? (gst.length >= 2 ? gst.substring(0, 2) : ''),
      registrationType: _registrationType,
      businessType: _businessType,
      financialYearName: _fyCtrl.text.trim(),
      financialYearStartDate: _fyStartDate,
      financialYearEndDate: _fyEndDate,
    );

    try {
      await ref.read(companyRepositoryProvider).createCompany(dto);
      if (!mounted) return;
      Navigator.of(context).pop(true);
    } catch (e) {
      if (!mounted) return;
      setState(() => _saving = false);
      ScaffoldMessenger.of(context).showSnackBar(
        SnackBar(
          backgroundColor: AppTheme.statusError,
          content: Text('Create company failed: $e'),
        ),
      );
    }
  }

  @override
  Widget build(BuildContext context) {
    return CallbackShortcuts(
      bindings: {
        const SingleActivator(LogicalKeyboardKey.enter, control: true): () {
          if (!_saving) _submit();
        },
        const SingleActivator(LogicalKeyboardKey.enter, meta: true): () {
          if (!_saving) _submit();
        },
        const SingleActivator(LogicalKeyboardKey.keyS, control: true): () {
          if (!_saving) _submit();
        },
        const SingleActivator(LogicalKeyboardKey.keyS, meta: true): () {
          if (!_saving) _submit();
        },
        const SingleActivator(LogicalKeyboardKey.escape): () {
          if (!_saving) Navigator.of(context).pop(false);
        },
      },
      child: AlertDialog(
        titlePadding: const EdgeInsets.fromLTRB(24, 18, 16, 8),
        title: Row(
          children: [
            const Expanded(child: Text('Create New Company')),
            ExcludeFocus(
              child: IconButton(
                tooltip: 'Close',
                onPressed: _saving
                    ? null
                    : () => Navigator.of(context).pop(false),
                icon: const Icon(Icons.close, size: 20),
              ),
            ),
          ],
        ),
        content: ConstrainedBox(
          constraints: const BoxConstraints(maxWidth: 520),
          child: SizedBox(
            width: double.maxFinite,
            child: FocusTraversalGroup(
              policy: WidgetOrderTraversalPolicy(),
              child: Form(
                key: _formKey,
                child: SingleChildScrollView(
                  child: Column(
                    mainAxisSize: MainAxisSize.min,
                    crossAxisAlignment: CrossAxisAlignment.stretch,
                    children: [
                      TextFormField(
                        controller: _nameCtrl,
                        autofocus: true,
                        decoration: const InputDecoration(
                          labelText: 'Company Name *',
                        ),
                        validator: (v) =>
                            (v == null || v.trim().isEmpty) ? 'Required' : null,
                      ),
                      const SizedBox(height: 12),
                      TextFormField(
                        controller: _codeCtrl,
                        inputFormatters: [_UpperCaseTextFormatter()],
                        decoration: const InputDecoration(
                          labelText: 'Company Code *',
                        ),
                        validator: (v) =>
                            (v == null || v.trim().isEmpty) ? 'Required' : null,
                      ),
                      const SizedBox(height: 12),
                      Row(
                        children: [
                          Expanded(
                            child: TextFormField(
                              controller: _ownerNameCtrl,
                              decoration: const InputDecoration(
                                labelText: 'Proprietor Name',
                              ),
                            ),
                          ),
                          const SizedBox(width: 12),
                          Expanded(
                            child: TextFormField(
                              controller: _mobileCtrl,
                              keyboardType: TextInputType.phone,
                              decoration: const InputDecoration(
                                labelText: 'Proprietor Mobile No.',
                              ),
                            ),
                          ),
                        ],
                      ),
                      const SizedBox(height: 12),
                      TextFormField(
                        controller: _addressCtrl,
                        maxLines: 2,
                        decoration: const InputDecoration(
                          labelText: 'Full Address',
                        ),
                      ),
                      const SizedBox(height: 12),
                      Row(
                        children: [
                          Expanded(
                            flex: 2,
                            child: TextFormField(
                              controller: _cityCtrl,
                              decoration: const InputDecoration(
                                labelText: 'City',
                              ),
                            ),
                          ),
                          const SizedBox(width: 12),
                          Expanded(
                            flex: 2,
                            child: IndianStateDropdown(
                              value: _selectedState,
                              label: 'State Code',
                              onChanged: (s) =>
                                  setState(() => _selectedState = s),
                            ),
                          ),
                        ],
                      ),
                      const SizedBox(height: 12),
                      if (_registrationType !=
                          RegistrationType.unregistered.value)
                        Row(
                          children: [
                            Expanded(
                              flex: 3,
                              child: TextFormField(
                                controller: _gstinCtrl,
                                inputFormatters: [_UpperCaseTextFormatter()],
                                onChanged: _onGstinChanged,
                                decoration: const InputDecoration(
                                  labelText: 'GSTIN',
                                ),
                              ),
                            ),
                            const SizedBox(width: 12),
                            Expanded(
                              flex: 2,
                              child: DropdownButtonFormField<int>(
                                isExpanded: true,
                                initialValue: _registrationType,
                                decoration: const InputDecoration(
                                  labelText: 'Registration Type',
                                ),
                                items: RegistrationType.values
                                    .map(
                                      (rt) => DropdownMenuItem<int>(
                                        value: rt.value,
                                        child: Text(rt.label),
                                      ),
                                    )
                                    .toList(),
                                onChanged: (v) {
                                  if (v != null) {
                                    setState(() => _registrationType = v);
                                  }
                                },
                              ),
                            ),
                          ],
                        ),
                      if (_registrationType ==
                          RegistrationType.unregistered.value)
                        Container(
                          width: double.infinity,
                          margin: const EdgeInsets.only(top: 12),
                          padding: const EdgeInsets.all(12),
                          decoration: BoxDecoration(
                            color: Theme.of(context).colorScheme.primary
                                .withValues(alpha: 0.08),
                            borderRadius: BorderRadius.circular(8),
                          ),
                          child: const Text(
                            'Non-GST mode active - all GST & tax fields are hidden across the app. Switch to GST Registered anytime in Company Settings when you obtain a GSTIN.',
                          ),
                        ),
                      const SizedBox(height: 12),
                      DropdownButtonFormField<String>(
                        isExpanded: true,
                        initialValue: _businessType,
                        decoration: const InputDecoration(
                          labelText: 'Business Type',
                          helperText: 'Partnership & LLP include Partner Drawings and Partner Remuneration.',
                        ),
                        items: CompanyBusinessTypes.options
                            .map(
                              (opt) => DropdownMenuItem<String>(
                                value: opt.key,
                                child: Text(opt.value),
                              ),
                            )
                            .toList(),
                        onChanged: (v) {
                          if (v != null) {
                            setState(() => _businessType = v);
                          }
                        },
                      ),
                      const SizedBox(height: 16),
                      const Divider(height: 1),
                      const SizedBox(height: 12),
                      Text(
                        'Financial Year & Dates',
                        style: TextStyle(
                          fontWeight: FontWeight.w700,
                          fontSize: 13.5,
                          color: Theme.of(context).colorScheme.onSurface,
                        ),
                      ),
                      const SizedBox(height: 10),
                      TextFormField(
                        controller: _fyCtrl,
                        onChanged: (_) => _fyNameManuallyEdited = true,
                        decoration: const InputDecoration(
                          labelText: 'FY Name *',
                          helperText: 'Seeds Chart of Accounts, Financial Year & Main Warehouse.',
                        ),
                        validator: (v) =>
                            (v == null || v.trim().isEmpty) ? 'Required' : null,
                      ),
                      const SizedBox(height: 12),
                      Row(
                        children: [
                          Expanded(
                            child: SmartDateField(
                              label: 'FY Start Date',
                              value: _fyStartDate,
                              enabled: !_saving,
                              firstDate: DateTime(2000),
                              lastDate: DateTime(2100),
                              onChanged: (d) {
                                if (d == null) return;
                                setState(() {
                                  _fyStartDate = DateTime(
                                    d.year,
                                    d.month,
                                    d.day,
                                  );
                                  _fyDateError =
                                      _fyEndDate.isAfter(_fyStartDate)
                                      ? null
                                      : 'End date must be after start date';
                                  if (!_fyNameManuallyEdited) {
                                    _fyCtrl.text = _formatDefaultFyName();
                                  }
                                });
                              },
                            ),
                          ),
                          const SizedBox(width: 12),
                          Expanded(
                            child: SmartDateField(
                              label: 'FY End Date',
                              value: _fyEndDate,
                              enabled: !_saving,
                              firstDate: DateTime(2000),
                              lastDate: DateTime(2100),
                              onChanged: (d) {
                                if (d == null) return;
                                setState(() {
                                  _fyEndDate = DateTime(d.year, d.month, d.day);
                                  _fyDateError =
                                      _fyEndDate.isAfter(_fyStartDate)
                                      ? null
                                      : 'End date must be after start date';
                                  if (!_fyNameManuallyEdited) {
                                    _fyCtrl.text = _formatDefaultFyName();
                                  }
                                });
                              },
                            ),
                          ),
                        ],
                      ),
                      if (_fyDateError != null) ...[
                        const SizedBox(height: 6),
                        Text(
                          _fyDateError!,
                          style: const TextStyle(
                            color: AppTheme.statusError,
                            fontSize: 12,
                            fontWeight: FontWeight.w500,
                          ),
                        ),
                      ],
                    ],
                  ),
                ),
              ),
            ),
          ),
        ),
        actions: [
          ExcludeFocus(
            child: TextButton(
              onPressed: _saving
                  ? null
                  : () => Navigator.of(context).pop(false),
              child: const Text('Cancel'),
            ),
          ),
          ElevatedButton(
            style: ElevatedButton.styleFrom(minimumSize: const Size(140, 42)),
            onPressed: _saving ? null : _submit,
            child: _saving
                ? const SizedBox(
                    width: 16,
                    height: 16,
                    child: CircularProgressIndicator(
                      strokeWidth: 2,
                      color: Colors.white,
                    ),
                  )
                : const Text('Create Company'),
          ),
        ],
      ),
    );
  }
}
