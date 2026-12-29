import 'package:flutter/services.dart';
import 'package:flutter_riverpod/flutter_riverpod.dart';
import 'package:material_ui/material_ui.dart';
import 'package:phosphoricons_flutter/phosphoricons_flutter.dart';
import 'package:url_launcher/url_launcher.dart';
import '../../../../app/theme/theme.dart';
import '../../../../core/network/api_error.dart';
import '../../../auth/presentation/auth_notifier.dart';
import '../../data/backup_repository.dart';
import '../../data/cloud_backup_repository.dart';
import '../../domain/cloud_backup_models.dart';

class GoogleDriveBackupCard extends ConsumerStatefulWidget {
  const GoogleDriveBackupCard({
    super.key,
    this.onLaunchUrl,
  });

  final Future<bool> Function(Uri uri)? onLaunchUrl;

  @override
  ConsumerState<GoogleDriveBackupCard> createState() =>
      _GoogleDriveBackupCardState();
}

class _GoogleDriveBackupCardState extends ConsumerState<GoogleDriveBackupCard> {
  bool _connecting = false;
  bool _runningBackup = false;
  bool _disconnecting = false;
  int? _restoringRecordId;

  static String _formatStorageSize(int bytes) {
    if (bytes < 1024) return '$bytes B';
    final kb = bytes / 1024;
    if (kb < 1024) return '${kb.toStringAsFixed(1)} KB';
    final mb = kb / 1024;
    if (mb < 1024) return '${mb.toStringAsFixed(2)} MB';
    final gb = mb / 1024;
    return '${gb.toStringAsFixed(2)} GB';
  }

  static String _formatIstDateTime(DateTime utc) {
    final ist = utc.toUtc().add(const Duration(hours: 5, minutes: 30));
    final dd = ist.day.toString().padLeft(2, '0');
    final mm = ist.month.toString().padLeft(2, '0');
    final hh = ist.hour.toString().padLeft(2, '0');
    final min = ist.minute.toString().padLeft(2, '0');
    return '$dd/$mm/${ist.year} $hh:$min IST';
  }

  void _refreshAll() {
    ref.invalidate(cloudBackupStatusProvider);
    ref.invalidate(cloudBackupHistoryProvider);
  }

  Future<void> _openWorkspaceKeyDialog() async {
    final repo = ref.read(cloudBackupRepositoryProvider);
    WorkspaceKeyStatusDto? current;
    try {
      current = await repo.getWorkspaceKeyStatus();
    } catch (e) {
      if (!mounted) return;
      ScaffoldMessenger.of(context).showSnackBar(
        SnackBar(
          backgroundColor: AppTheme.statusError,
          content: Text(
            toApiException(e, fallback: 'Unable to load workspace key status.')
                .message,
          ),
        ),
      );
      return;
    }
    if (!mounted) return;

    final keyController = TextEditingController();
    String? generatedKey;
    bool working = false;

    await showDialog<void>(
      context: context,
      builder: (dialogCtx) => StatefulBuilder(
        builder: (ctx, setDialogState) => AlertDialog(
          title: const Row(
            children: [
              Icon(Icons.vpn_key_outlined, color: AppTheme.primaryBlue),
              SizedBox(width: 8),
              Expanded(child: Text('Workspace Recovery Key (Multi-PC Sync)')),
            ],
          ),
          content: SizedBox(
            width: 460,
            child: Column(
              mainAxisSize: MainAxisSize.min,
              crossAxisAlignment: CrossAxisAlignment.start,
              children: [
                Text(
                  'Status: ${current!.isConfigured ? 'Configured' : 'Not Configured'} | Workspace: ${current.workspaceId} | PC: ${current.deviceId}',
                  style: const TextStyle(fontSize: 12.5, fontWeight: FontWeight.w600),
                ),
                const SizedBox(height: 10),
                const Text(
                  'Generate a Recovery Key on your first PC, then paste the same key on your second PC so both PCs can decrypt shared Google Drive backups.',
                  style: TextStyle(fontSize: 12.5, color: AppTheme.textSecondary),
                ),
                const SizedBox(height: 12),
                if (generatedKey != null) ...[
                  Container(
                    padding: const EdgeInsets.all(10),
                    decoration: BoxDecoration(
                      color: AppTheme.statusSuccess.withValues(alpha: 0.08),
                      borderRadius: BorderRadius.circular(8),
                      border: Border.all(
                        color: AppTheme.statusSuccess.withValues(alpha: 0.35),
                      ),
                    ),
                    child: Column(
                      crossAxisAlignment: CrossAxisAlignment.start,
                      children: [
                        const Text(
                          'Save this key securely for your second PC:',
                          style: TextStyle(fontWeight: FontWeight.w600, fontSize: 12),
                        ),
                        const SizedBox(height: 6),
                        SelectableText(
                          generatedKey!,
                          style: const TextStyle(fontFamily: 'monospace', fontSize: 12),
                        ),
                        const SizedBox(height: 6),
                        TextButton.icon(
                          onPressed: () {
                            Clipboard.setData(ClipboardData(text: generatedKey!));
                            ScaffoldMessenger.of(context).showSnackBar(
                              const SnackBar(content: Text('Recovery key copied to clipboard.')),
                            );
                          },
                          icon: const Icon(Icons.copy, size: 16),
                          label: const Text('Copy Recovery Key'),
                        ),
                      ],
                    ),
                  ),
                  const SizedBox(height: 12),
                ],
                TextField(
                  controller: keyController,
                  decoration: const InputDecoration(
                    labelText: 'Import Existing Workspace Recovery Key (Base64)',
                    border: OutlineInputBorder(),
                  ),
                ),
              ],
            ),
          ),
          actions: [
            TextButton(
              onPressed: working ? null : () => Navigator.of(dialogCtx).pop(),
              child: const Text('Close'),
            ),
            OutlinedButton.icon(
              onPressed: working
                  ? null
                  : () async {
                      setDialogState(() => working = true);
                      try {
                        final res = await repo.provisionWorkspaceKey(generateNew: true);
                        _refreshAll();
                        setDialogState(() {
                          generatedKey = res.generatedRecoveryKeyBase64;
                          working = false;
                        });
                      } catch (e) {
                        setDialogState(() => working = false);
                        if (mounted) {
                          ScaffoldMessenger.of(context).showSnackBar(
                            SnackBar(
                              backgroundColor: AppTheme.statusError,
                              content: Text(toApiException(e).message),
                            ),
                          );
                        }
                      }
                    },
              icon: const Icon(Icons.auto_fix_high, size: 16),
              label: const Text('Generate New Key'),
            ),
            FilledButton.icon(
              onPressed: working
                  ? null
                  : () async {
                      final entered = keyController.text.trim();
                      if (entered.isEmpty) return;
                      setDialogState(() => working = true);
                      try {
                        await repo.provisionWorkspaceKey(recoveryKeyBase64: entered);
                        _refreshAll();
                        if (dialogCtx.mounted) Navigator.of(dialogCtx).pop();
                        if (mounted) {
                          ScaffoldMessenger.of(context).showSnackBar(
                            const SnackBar(
                              backgroundColor: AppTheme.statusSuccess,
                              content: Text('Workspace Recovery Key imported and secured locally.'),
                            ),
                          );
                        }
                      } catch (e) {
                        setDialogState(() => working = false);
                        if (mounted) {
                          ScaffoldMessenger.of(context).showSnackBar(
                            SnackBar(
                              backgroundColor: AppTheme.statusError,
                              content: Text(toApiException(e).message),
                            ),
                          );
                        }
                      }
                    },
              icon: const Icon(Icons.key, size: 16),
              label: const Text('Import Key'),
            ),
          ],
        ),
      ),
    );
    keyController.dispose();
  }

  Future<void> _connectGoogleDrive() async {
    if (_connecting) return;
    setState(() => _connecting = true);
    try {
      final start = await ref.read(cloudBackupRepositoryProvider).startOAuth();
      final uri = Uri.tryParse(start.authorizationUrl);
      if (uri == null || !uri.hasScheme) {
        throw const ApiException('Received invalid authorization URL.');
      }

      final launcher = widget.onLaunchUrl ??
          (target) => launchUrl(target, mode: LaunchMode.externalApplication);
      final launched = await launcher(uri);
      if (!mounted) return;

      if (!launched) {
        ScaffoldMessenger.of(context).showSnackBar(
          const SnackBar(
            backgroundColor: AppTheme.statusError,
            content: Text('Could not open Google authorization in browser.'),
          ),
        );
        return;
      }

      ScaffoldMessenger.of(context).showSnackBar(
        const SnackBar(
          backgroundColor: AppTheme.statusInfo,
          content: Text(
            'Complete Google authorization in your browser, then click "Refresh Status".',
          ),
        ),
      );
    } catch (e) {
      if (!mounted) return;
      ScaffoldMessenger.of(context).showSnackBar(
        SnackBar(
          backgroundColor: AppTheme.statusError,
          content: Text(
            toApiException(e, fallback: 'Failed to start Google Drive setup.')
                .message,
          ),
        ),
      );
    } finally {
      if (mounted) setState(() => _connecting = false);
    }
  }

  Future<void> _runBackupNow() async {
    if (_runningBackup) return;
    setState(() => _runningBackup = true);
    try {
      final record = await ref.read(cloudBackupRepositoryProvider).runBackup();
      _refreshAll();
      ref.invalidate(backupsListProvider);
      if (!mounted) return;
      ScaffoldMessenger.of(context).showSnackBar(
        SnackBar(
          backgroundColor: AppTheme.statusSuccess,
          content: Text(
            'Uploaded encrypted backup ${record.fileName} (${_formatStorageSize(record.encryptedSizeBytes)}).',
          ),
        ),
      );
    } catch (e) {
      _refreshAll();
      if (!mounted) return;
      ScaffoldMessenger.of(context).showSnackBar(
        SnackBar(
          backgroundColor: AppTheme.statusError,
          content: Text(
            toApiException(e, fallback: 'Google Drive backup failed.').message,
          ),
        ),
      );
    } finally {
      if (mounted) setState(() => _runningBackup = false);
    }
  }

  Future<void> _confirmAndDisconnect() async {
    final confirmed = await showDialog<bool>(
      context: context,
      builder: (ctx) => AlertDialog(
        title: const Text('Disconnect Google Drive?'),
        content: const Text(
          'Automatic encrypted uploads to Google Drive will stop until you reconnect. Existing backup files in your Google Drive folder will not be deleted.',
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
              minimumSize: const Size(0, 40),
            ),
            onPressed: () => Navigator.of(ctx).pop(true),
            child: const Text('Disconnect'),
          ),
        ],
      ),
    );

    if (confirmed != true || !mounted) return;

    setState(() => _disconnecting = true);
    try {
      await ref.read(cloudBackupRepositoryProvider).disconnect();
      _refreshAll();
      if (!mounted) return;
      ScaffoldMessenger.of(context).showSnackBar(
        const SnackBar(
          backgroundColor: AppTheme.statusSuccess,
          content: Text('Google Drive cloud backup disconnected.'),
        ),
      );
    } catch (e) {
      if (!mounted) return;
      ScaffoldMessenger.of(context).showSnackBar(
        SnackBar(
          backgroundColor: AppTheme.statusError,
          content: Text(
            toApiException(e, fallback: 'Failed to disconnect Google Drive.')
                .message,
          ),
        ),
      );
    } finally {
      if (mounted) setState(() => _disconnecting = false);
    }
  }

  Future<void> _confirmAndRestore(CloudBackupRecordDto record) async {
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
                Expanded(child: Text('Restore from Google Drive')),
              ],
            ),
            content: SizedBox(
              width: 460,
              child: Column(
                mainAxisSize: MainAxisSize.min,
                crossAxisAlignment: CrossAxisAlignment.start,
                children: [
                  Text(
                    'Backup file: ${record.fileName}',
                    style: const TextStyle(fontWeight: FontWeight.w700),
                  ),
                  const SizedBox(height: 6),
                  Text(
                    'SHA-256: ${record.sha256Hash}',
                    style: const TextStyle(
                      fontSize: 12,
                      color: AppTheme.textSecondary,
                    ),
                  ),
                  const SizedBox(height: 10),
                  Container(
                    padding: const EdgeInsets.all(10),
                    decoration: BoxDecoration(
                      color: AppTheme.primaryBlue.withValues(alpha: 0.08),
                      borderRadius: BorderRadius.circular(8),
                    ),
                    child: const Text(
                      'This will download the encrypted archive from Google Drive, decrypt it with AES-256-GCM, verify its SHA-256 checksum, create a pre-restore safety backup, and restore PostgreSQL atomically.',
                      style: TextStyle(fontSize: 12.5),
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
                      'I understand this will overwrite the current database after taking a pre-restore safety backup',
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
                  minimumSize: const Size(0, 40),
                ),
                onPressed:
                    understood ? () => Navigator.of(ctx).pop(true) : null,
                child: const Text('Restore Database'),
              ),
            ],
          ),
        );
      },
    );

    if (confirmed != true || !mounted) return;

    setState(() => _restoringRecordId = record.id);
    try {
      final result = await ref
          .read(cloudBackupRepositoryProvider)
          .restoreBackup(record.id, confirmOverwrite: true);
      _refreshAll();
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
          content: Text(
            toApiException(e, fallback: 'Cloud backup restore failed.').message,
          ),
        ),
      );
    } finally {
      if (mounted) setState(() => _restoringRecordId = null);
    }
  }

  @override
  Widget build(BuildContext context) {
    final userRole = ref.watch(authNotifierProvider).user?.role ?? '';
    if (userRole.toLowerCase() != 'superadmin') {
      return const SizedBox.shrink();
    }

    final statusAsync = ref.watch(cloudBackupStatusProvider);

    return Card(
      key: const ValueKey('google_drive_backup_card'),
      child: Padding(
        padding: const EdgeInsets.all(AppTheme.cardPadding),
        child: Column(
          crossAxisAlignment: CrossAxisAlignment.start,
          children: [
            Wrap(
              spacing: 10,
              runSpacing: 8,
              alignment: WrapAlignment.spaceBetween,
              crossAxisAlignment: WrapCrossAlignment.center,
              children: [
                Row(
                  mainAxisSize: MainAxisSize.min,
                  children: [
                    const Icon(
                      PhosphorIconsRegular.cloudArrowUp,
                      size: 20,
                      color: AppTheme.primaryBlue,
                    ),
                    const SizedBox(width: 8),
                    Flexible(
                      child: Text(
                        'Google Drive Automatic Backup',
                        style: Theme.of(context).textTheme.titleMedium,
                      ),
                    ),
                    const SizedBox(width: 8),
                    Container(
                      padding: const EdgeInsets.symmetric(
                          horizontal: 8, vertical: 2),
                      decoration: BoxDecoration(
                        color: AppTheme.primaryBlue.withValues(alpha: 0.1),
                        borderRadius: BorderRadius.circular(12),
                      ),
                      child: const Text(
                        'AES-256-GCM Encrypted',
                        style: TextStyle(
                          fontSize: 11,
                          fontWeight: FontWeight.w600,
                          color: AppTheme.primaryBlue,
                        ),
                      ),
                    ),
                  ],
                ),
                IconButton(
                  tooltip: 'Refresh cloud backup status',
                  onPressed: _refreshAll,
                  icon: const Icon(Icons.refresh, size: 18),
                ),
              ],
            ),
            const Divider(height: 24),
            statusAsync.when(
              loading: () => const Padding(
                padding: EdgeInsets.symmetric(vertical: 12),
                child: Text(
                  'Loading Google Drive backup status...',
                  style: TextStyle(color: AppTheme.textSecondary),
                ),
              ),
              error: (err, _) => Row(
                children: [
                  Expanded(
                    child: Text(
                      toApiException(
                        err,
                        fallback: 'Unable to load Google Drive backup status.',
                      ).message,
                      style: const TextStyle(color: AppTheme.statusError),
                    ),
                  ),
                  TextButton.icon(
                    onPressed: _refreshAll,
                    icon: const Icon(Icons.refresh, size: 16),
                    label: const Text('Retry'),
                  ),
                ],
              ),
              data: (status) => _buildConnectedOrDisconnectedContent(
                context,
                status,
              ),
            ),
          ],
        ),
      ),
    );
  }

  Widget _buildConnectedOrDisconnectedContent(
    BuildContext context,
    CloudBackupStatusDto status,
  ) {
    if (!status.isConnected) {
      return Column(
        crossAxisAlignment: CrossAxisAlignment.start,
        children: [
          Text(
            'Connect your Google Drive account to store automated AES-256-GCM encrypted nightly database backups off-site with 7d / 4w / 12m GFS retention.',
            style: Theme.of(context).textTheme.bodyMedium,
          ),
          if (!status.encryptionKeyConfigured) ...[
            const SizedBox(height: 10),
            _InfoNotice(
              icon: Icons.vpn_key_outlined,
              color: AppTheme.statusWarning,
              text:
                  'Server encryption key (CHECKBOOK_BACKUP_ENCRYPTION_KEY) is not configured yet. Set a 32-byte Base64 key before running uploads.',
            ),
          ],
          const SizedBox(height: 14),
          Wrap(
            spacing: 10,
            runSpacing: 8,
            children: [
              ElevatedButton.icon(
                style: ElevatedButton.styleFrom(minimumSize: const Size(0, 42)),
                onPressed: _connecting ? null : _connectGoogleDrive,
                icon: _connecting
                    ? const SizedBox(
                        width: 16,
                        height: 16,
                        child: CircularProgressIndicator(
                          strokeWidth: 2,
                          color: Colors.white,
                        ),
                      )
                    : const Icon(Icons.add_to_drive, size: 18),
                label: const Text('Connect Google Drive'),
              ),
              OutlinedButton.icon(
                style: OutlinedButton.styleFrom(minimumSize: const Size(0, 42)),
                onPressed: _refreshAll,
                icon: const Icon(Icons.refresh, size: 18),
                label: const Text('Refresh Status'),
              ),
              OutlinedButton.icon(
                style: OutlinedButton.styleFrom(minimumSize: const Size(0, 42)),
                onPressed: _openWorkspaceKeyDialog,
                icon: const Icon(Icons.vpn_key_outlined, size: 18),
                label: const Text('Workspace Key'),
              ),
            ],
          ),
          if (status.lastRunStatus == 'Failed' || status.consecutiveFailures > 0) ...[
            const SizedBox(height: 14),
            _buildFailureBanner(status),
          ],
        ],
      );
    }

    final historyAsync = ref.watch(cloudBackupHistoryProvider);
    final gfsLabel =
        'Daily Auto-Backup (${status.dailyRetention}d / ${status.weeklyRetention}w / ${status.monthlyRetention}m GFS)';

    return Column(
      crossAxisAlignment: CrossAxisAlignment.start,
      children: [
        Wrap(
          spacing: 10,
          runSpacing: 10,
          alignment: WrapAlignment.spaceBetween,
          crossAxisAlignment: WrapCrossAlignment.center,
          children: [
            Wrap(
              spacing: 8,
              runSpacing: 6,
              crossAxisAlignment: WrapCrossAlignment.center,
              children: [
                Container(
                  padding:
                      const EdgeInsets.symmetric(horizontal: 10, vertical: 4),
                  decoration: BoxDecoration(
                    color: AppTheme.emeraldSoft,
                    borderRadius: BorderRadius.circular(14),
                  ),
                  child: Row(
                    mainAxisSize: MainAxisSize.min,
                    children: [
                      const Icon(
                        Icons.check_circle_outline,
                        size: 15,
                        color: AppTheme.statusSuccess,
                      ),
                      const SizedBox(width: 6),
                      Text(
                        status.googleAccountEmail?.isNotEmpty == true
                            ? status.googleAccountEmail!
                            : 'Google Drive Connected',
                        style: const TextStyle(
                          fontSize: 12.5,
                          fontWeight: FontWeight.w700,
                          color: AppTheme.statusSuccess,
                        ),
                      ),
                    ],
                  ),
                ),
                Container(
                  padding:
                      const EdgeInsets.symmetric(horizontal: 10, vertical: 4),
                  decoration: BoxDecoration(
                    color: AppTheme.cobaltSoft,
                    borderRadius: BorderRadius.circular(14),
                  ),
                  child: Text(
                    gfsLabel,
                    style: const TextStyle(
                      fontSize: 12,
                      fontWeight: FontWeight.w600,
                      color: AppTheme.cobaltDark,
                    ),
                  ),
                ),
              ],
            ),
            Wrap(
              spacing: 8,
              runSpacing: 8,
              children: [
                ElevatedButton.icon(
                  style: ElevatedButton.styleFrom(
                    minimumSize: const Size(0, 40),
                  ),
                  onPressed: (_runningBackup || _disconnecting)
                      ? null
                      : _runBackupNow,
                  icon: _runningBackup
                      ? const SizedBox(
                          width: 16,
                          height: 16,
                          child: CircularProgressIndicator(
                            strokeWidth: 2,
                            color: Colors.white,
                          ),
                        )
                      : const Icon(Icons.cloud_upload_outlined, size: 18),
                  label: const Text('Backup to Drive Now'),
                ),
                OutlinedButton.icon(
                  style: OutlinedButton.styleFrom(
                    minimumSize: const Size(0, 40),
                  ),
                  onPressed: (_runningBackup || _disconnecting)
                      ? null
                      : _openWorkspaceKeyDialog,
                  icon: const Icon(Icons.vpn_key_outlined, size: 17),
                  label: const Text('Workspace Key'),
                ),
                OutlinedButton.icon(
                  style: OutlinedButton.styleFrom(
                    minimumSize: const Size(0, 40),
                    foregroundColor: AppTheme.statusError,
                    side: const BorderSide(color: AppTheme.statusError),
                  ),
                  onPressed: (_runningBackup || _disconnecting)
                      ? null
                      : _confirmAndDisconnect,
                  icon: _disconnecting
                      ? const SizedBox(
                          width: 14,
                          height: 14,
                          child: CircularProgressIndicator(strokeWidth: 2),
                        )
                      : const Icon(Icons.link_off, size: 17),
                  label: const Text('Disconnect'),
                ),
              ],
            ),
          ],
        ),
        if (!status.encryptionKeyConfigured) ...[
          const SizedBox(height: 12),
          _InfoNotice(
            icon: Icons.vpn_key_outlined,
            color: AppTheme.statusWarning,
            text:
                'Server encryption key (CHECKBOOK_BACKUP_ENCRYPTION_KEY) is not configured yet.',
          ),
        ],
        if (status.storageQuota != null &&
            status.storageQuota!.limitBytes != null &&
            status.storageQuota!.limitBytes! > 0) ...[
          const SizedBox(height: 14),
          _buildStorageMonitor(status.storageQuota!),
        ],
        if (status.quotaWarning != null && status.quotaWarning!.isNotEmpty) ...[
          const SizedBox(height: 10),
          _InfoNotice(
            icon: Icons.info_outline,
            color: AppTheme.statusWarning,
            text: 'Storage quota check warning: ${status.quotaWarning}',
          ),
        ],
        if (status.lastRunStatus == 'Failed' || status.consecutiveFailures > 0) ...[
          const SizedBox(height: 14),
          _buildFailureBanner(status),
        ],
        const Divider(height: 24),
        Text(
          'Cloud Backup History',
          style: Theme.of(context).textTheme.titleSmall?.copyWith(
                fontWeight: FontWeight.w700,
              ),
        ),
        const SizedBox(height: 10),
        historyAsync.when(
          loading: () => const Text(
            'Loading cloud backup history...',
            style: TextStyle(color: AppTheme.textSecondary),
          ),
          error: (err, _) => Text(
            toApiException(err, fallback: 'Unable to load cloud backup history.')
                .message,
            style: const TextStyle(color: AppTheme.statusError),
          ),
          data: (records) {
            if (records.isEmpty) {
              return const Text(
                'No encrypted cloud backups uploaded yet. Click "Backup to Drive Now" to run your first backup.',
                style: TextStyle(color: AppTheme.textSecondary),
              );
            }
            return Column(
              children: records.map(_buildHistoryRow).toList(),
            );
          },
        ),
      ],
    );
  }

  Widget _buildStorageMonitor(CloudStorageQuotaDto quota) {
    final used = quota.usageBytes ?? 0;
    final limit = quota.limitBytes ?? 0;
    final ratio = quota.usageRatio ?? 0.0;
    final barColor = ratio >= 0.95
        ? AppTheme.statusError
        : (ratio >= 0.80 ? AppTheme.statusWarning : AppTheme.primaryBlue);

    return Container(
      padding: const EdgeInsets.all(12),
      decoration: BoxDecoration(
        color: AppTheme.bgPage,
        borderRadius: BorderRadius.circular(8),
        border: Border.all(color: AppTheme.borderColor),
      ),
      child: Column(
        crossAxisAlignment: CrossAxisAlignment.start,
        children: [
          Row(
            mainAxisAlignment: MainAxisAlignment.spaceBetween,
            children: [
              const Text(
                'Google Drive Storage',
                style: TextStyle(fontSize: 12.5, fontWeight: FontWeight.w600),
              ),
              Text(
                '${_formatStorageSize(used)} / ${_formatStorageSize(limit)} used',
                style: TextStyle(
                  fontSize: 12.5,
                  fontWeight: FontWeight.w600,
                  color: ratio >= 0.80 ? barColor : AppTheme.textSecondary,
                ),
              ),
            ],
          ),
          const SizedBox(height: 8),
          ClipRRect(
            borderRadius: BorderRadius.circular(4),
            child: LinearProgressIndicator(
              value: ratio,
              minHeight: 7,
              color: barColor,
              backgroundColor: AppTheme.borderColor.withValues(alpha: 0.5),
            ),
          ),
        ],
      ),
    );
  }

  Widget _buildFailureBanner(CloudBackupStatusDto status) {
    final errMsg = status.lastErrorMessage?.trim();
    return Container(
      key: const ValueKey('cloud_backup_failure_banner'),
      width: double.infinity,
      padding: const EdgeInsets.all(12),
      decoration: BoxDecoration(
        color: AppTheme.statusError.withValues(alpha: 0.08),
        borderRadius: BorderRadius.circular(8),
        border: Border.all(color: AppTheme.statusError.withValues(alpha: 0.4)),
      ),
      child: Wrap(
        spacing: 12,
        runSpacing: 8,
        alignment: WrapAlignment.spaceBetween,
        crossAxisAlignment: WrapCrossAlignment.center,
        children: [
          Row(
            mainAxisSize: MainAxisSize.min,
            crossAxisAlignment: CrossAxisAlignment.start,
            children: [
              const Icon(
                Icons.error_outline,
                size: 18,
                color: AppTheme.statusError,
              ),
              const SizedBox(width: 8),
              Flexible(
                child: Column(
                  crossAxisAlignment: CrossAxisAlignment.start,
                  children: [
                    Text(
                      'Last Google Drive backup failed${status.consecutiveFailures > 0 ? ' (${status.consecutiveFailures} consecutive failure${status.consecutiveFailures == 1 ? '' : 's'})' : ''}',
                      style: const TextStyle(
                        fontSize: 13,
                        fontWeight: FontWeight.w700,
                        color: AppTheme.statusError,
                      ),
                    ),
                    if (errMsg != null && errMsg.isNotEmpty) ...[
                      const SizedBox(height: 3),
                      Text(
                        errMsg,
                        style: const TextStyle(
                          fontSize: 12.5,
                          color: AppTheme.textPrimary,
                        ),
                      ),
                    ],
                  ],
                ),
              ),
            ],
          ),
          if (status.isConnected)
            ElevatedButton.icon(
              style: ElevatedButton.styleFrom(
                backgroundColor: AppTheme.statusError,
                foregroundColor: Colors.white,
                minimumSize: const Size(0, 36),
              ),
              onPressed: _runningBackup ? null : _runBackupNow,
              icon: const Icon(Icons.refresh, size: 16),
              label: const Text('Retry Now'),
            ),
        ],
      ),
    );
  }

  Widget _buildHistoryRow(CloudBackupRecordDto record) {
    final busy = _restoringRecordId == record.id;
    final statusColor = switch (record.status.toLowerCase()) {
      'success' => AppTheme.statusSuccess,
      'failed' => AppTheme.statusError,
      _ => AppTheme.textSecondary,
    };
    final canRestore = record.status == 'Success' &&
        record.driveFileId != null &&
        record.driveFileId!.isNotEmpty;

    return Container(
      margin: const EdgeInsets.only(bottom: 8),
      padding: const EdgeInsets.symmetric(horizontal: 12, vertical: 10),
      decoration: BoxDecoration(
        color: AppTheme.bgPage,
        borderRadius: BorderRadius.circular(8),
        border: Border.all(
          color: AppTheme.borderColor.withValues(alpha: 0.7),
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
                    padding:
                        const EdgeInsets.symmetric(horizontal: 7, vertical: 2),
                    decoration: BoxDecoration(
                      color: AppTheme.primaryBlue.withValues(alpha: 0.12),
                      borderRadius: BorderRadius.circular(4),
                    ),
                    child: Text(
                      record.retentionTier,
                      style: const TextStyle(
                        fontSize: 11,
                        fontWeight: FontWeight.w700,
                        color: AppTheme.primaryBlue,
                      ),
                    ),
                  ),
                  Container(
                    padding:
                        const EdgeInsets.symmetric(horizontal: 7, vertical: 2),
                    decoration: BoxDecoration(
                      color: statusColor.withValues(alpha: 0.12),
                      borderRadius: BorderRadius.circular(4),
                    ),
                    child: Text(
                      record.status,
                      style: TextStyle(
                        fontSize: 11,
                        fontWeight: FontWeight.w700,
                        color: statusColor,
                      ),
                    ),
                  ),
                  Text(
                    record.fileName,
                    style: const TextStyle(fontWeight: FontWeight.w600),
                  ),
                ],
              ),
              const SizedBox(height: 4),
              Text(
                '${_formatIstDateTime(record.createdAtUtc)}  •  ${_formatStorageSize(record.encryptedSizeBytes)}  •  ${record.triggeredBy}${record.sha256Hash.isNotEmpty ? '  •  SHA-256: ${record.shortSha256}' : ''}',
                style: const TextStyle(
                  fontSize: 12,
                  color: AppTheme.textSecondary,
                ),
              ),
              if (record.errorMessage != null &&
                  record.errorMessage!.isNotEmpty) ...[
                const SizedBox(height: 3),
                Text(
                  record.errorMessage!,
                  style: const TextStyle(
                    fontSize: 12,
                    color: AppTheme.statusError,
                  ),
                ),
              ],
            ],
          ),
          if (canRestore)
            OutlinedButton.icon(
              style: OutlinedButton.styleFrom(
                minimumSize: const Size(0, 36),
                foregroundColor: AppTheme.statusError,
                side: const BorderSide(color: AppTheme.statusError),
              ),
              onPressed: busy ? null : () => _confirmAndRestore(record),
              icon: busy
                  ? const SizedBox(
                      width: 14,
                      height: 14,
                      child: CircularProgressIndicator(strokeWidth: 2),
                    )
                  : const Icon(Icons.settings_backup_restore, size: 16),
              label: const Text('Restore'),
            ),
        ],
      ),
    );
  }
}

class _InfoNotice extends StatelessWidget {
  const _InfoNotice({
    required this.icon,
    required this.color,
    required this.text,
  });

  final IconData icon;
  final Color color;
  final String text;

  @override
  Widget build(BuildContext context) {
    return Container(
      width: double.infinity,
      padding: const EdgeInsets.symmetric(horizontal: 12, vertical: 10),
      decoration: BoxDecoration(
        color: color.withValues(alpha: 0.08),
        borderRadius: BorderRadius.circular(8),
        border: Border.all(color: color.withValues(alpha: 0.3)),
      ),
      child: Row(
        crossAxisAlignment: CrossAxisAlignment.start,
        children: [
          Icon(icon, size: 18, color: color),
          const SizedBox(width: 8),
          Expanded(
            child: Text(
              text,
              style: const TextStyle(
                fontSize: 12.5,
                color: AppTheme.textSecondary,
              ),
            ),
          ),
        ],
      ),
    );
  }
}
