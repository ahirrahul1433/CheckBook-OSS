import 'dart:io';

import 'package:flutter_riverpod/flutter_riverpod.dart';
import 'package:material_ui/material_ui.dart';
import 'package:url_launcher/url_launcher.dart';

import '../../app/theme/theme.dart';
import '../services/app_update_service.dart';

Future<void> showAppUpdateDialog(
  BuildContext context,
  WidgetRef ref,
  AppUpdateInfo info,
) {
  return showDialog<void>(
    context: context,
    barrierDismissible: true,
    builder: (ctx) => _AppUpdateDialog(info: info, ref: ref),
  );
}

class _AppUpdateDialog extends StatefulWidget {
  const _AppUpdateDialog({required this.info, required this.ref});

  final AppUpdateInfo info;
  final WidgetRef ref;

  @override
  State<_AppUpdateDialog> createState() => _AppUpdateDialogState();
}

class _AppUpdateDialogState extends State<_AppUpdateDialog> {
  bool _downloading = false;
  int _received = 0;
  int _total = 0;
  String? _error;

  bool get _canDirectInstall =>
      AppUpdateService.isWindowsDesktop && widget.info.directDownloadAvailable;

  Future<void> _openBrowserFallback() async {
    final uri = Uri.tryParse(widget.info.windowsDownloadUrl);
    if (uri != null) {
      await launchUrl(uri, mode: LaunchMode.externalApplication);
    }
  }

  Future<void> _startDirectDownload() async {
    setState(() {
      _downloading = true;
      _received = 0;
      _total = 0;
      _error = null;
    });

    try {
      final launched = await widget.ref
          .read(appUpdateServiceProvider)
          .downloadAndLaunchInstaller(
            widget.info,
            onProgress: (received, total) {
              if (!mounted) return;
              setState(() {
                _received = received;
                _total = total;
              });
            },
          );
      if (launched) {
        if (mounted) {
          Navigator.of(context).pop();
        }
        exit(0);
      } else {
        await _openBrowserFallback();
        if (mounted) {
          Navigator.of(context).pop();
        }
      }
    } catch (e) {
      if (!mounted) return;
      setState(() {
        _downloading = false;
        _error = 'Direct download failed: $e';
      });
    }
  }

  @override
  Widget build(BuildContext context) {
    final colorScheme = Theme.of(context).colorScheme;
    final progress = _total > 0 ? (_received / _total).clamp(0.0, 1.0) : null;
    final receivedMb = (_received / (1024 * 1024)).toStringAsFixed(1);
    final totalMb =
        _total > 0 ? (_total / (1024 * 1024)).toStringAsFixed(1) : null;
    final pctText = progress != null ? '${(progress * 100).round()}%' : '';

    return AlertDialog(
      title: Row(
        children: [
          const Icon(
            Icons.system_update_alt_outlined,
            color: AppTheme.primaryBlue,
            size: 22,
          ),
          const SizedBox(width: 8),
          Expanded(
            child: Text('Update Available · v${widget.info.latestVersion}'),
          ),
        ],
      ),
      content: ConstrainedBox(
        constraints: const BoxConstraints(maxWidth: 420),
        child: Column(
          mainAxisSize: MainAxisSize.min,
          crossAxisAlignment: CrossAxisAlignment.start,
          children: [
            Text(
              'Build ${widget.info.buildNumber} is available.',
              style: TextStyle(
                fontSize: 13,
                color: colorScheme.onSurfaceVariant,
              ),
            ),
            if (widget.info.releaseNotes.trim().isNotEmpty) ...[
              const SizedBox(height: 10),
              Text(
                widget.info.releaseNotes,
                style: const TextStyle(fontSize: 13.5, height: 1.4),
              ),
            ],
            if (_downloading) ...[
              const SizedBox(height: 16),
              ClipRRect(
                borderRadius: BorderRadius.circular(999),
                child: LinearProgressIndicator(
                  value: progress,
                  minHeight: 6,
                ),
              ),
              const SizedBox(height: 8),
              Text(
                totalMb != null
                    ? 'Downloading installer... $pctText ($receivedMb / $totalMb MB)'
                    : 'Downloading installer... $receivedMb MB',
                style: TextStyle(
                  fontSize: 12.5,
                  color: colorScheme.onSurfaceVariant,
                ),
              ),
            ],
            if (_error != null) ...[
              const SizedBox(height: 12),
              Text(
                _error!,
                style: TextStyle(
                  fontSize: 12.5,
                  color: colorScheme.error,
                ),
              ),
            ],
          ],
        ),
      ),
      actions: [
        TextButton(
          onPressed: _downloading ? null : () => Navigator.of(context).pop(),
          child: const Text('Later'),
        ),
        if (_error != null)
          OutlinedButton.icon(
            onPressed: () async {
              Navigator.of(context).pop();
              await _openBrowserFallback();
            },
            icon: const Icon(Icons.open_in_new, size: 16),
            label: const Text('Open in Browser'),
          ),
        ElevatedButton.icon(
          onPressed: _downloading
              ? null
              : (_canDirectInstall
                  ? _startDirectDownload
                  : () async {
                      Navigator.of(context).pop();
                      await _openBrowserFallback();
                    }),
          icon: Icon(
            _canDirectInstall
                ? Icons.system_update_alt
                : Icons.download_outlined,
            size: 16,
          ),
          label: Text(
            _canDirectInstall ? 'Download & Install' : 'Download Installer',
          ),
        ),
      ],
    );
  }
}
