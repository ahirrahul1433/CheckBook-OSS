import 'package:flutter_riverpod/flutter_riverpod.dart';
import 'package:material_ui/material_ui.dart';
import '../network/api_url_resolver.dart';
import '../network/dio_client.dart';

/// Opens the shared Server URL Settings dialog and returns `true` when the
/// user saved or reset the URL, or `false`/`null` if cancelled.
Future<bool?> showServerSettingsDialog(BuildContext context, WidgetRef ref) {
  final currentConfig = ref.read(serverConfigProvider);
  final currentResolution = ref.read(apiUrlResolutionProvider);
  final initialText = currentConfig.storedUrl ?? currentResolution.baseUrl ?? '';

  return showDialog<bool>(
    context: context,
    builder: (dialogContext) => ServerSettingsDialog(initialUrl: initialText),
  );
}

class ServerSettingsDialog extends ConsumerStatefulWidget {
  final String initialUrl;

  const ServerSettingsDialog({super.key, required this.initialUrl});

  @override
  ConsumerState<ServerSettingsDialog> createState() =>
      _ServerSettingsDialogState();
}

class _ServerSettingsDialogState extends ConsumerState<ServerSettingsDialog> {
  final _dialogFormKey = GlobalKey<FormState>();
  late final TextEditingController _urlController;
  bool _testing = false;
  bool _saving = false;
  String? _statusMessage;
  bool _statusIsSuccess = false;

  @override
  void initState() {
    super.initState();
    _urlController = TextEditingController(text: widget.initialUrl);
  }

  @override
  void dispose() {
    _urlController.dispose();
    super.dispose();
  }

  String _prepareEnteredUrl(String raw) {
    final trimmed = raw.trim();
    final uri = Uri.tryParse(trimmed);
    if (uri != null &&
        uri.hasScheme &&
        uri.host.isNotEmpty &&
        (uri.path.isEmpty || uri.path == '/')) {
      return '${uri.scheme}://${uri.authority}/api/';
    }
    return trimmed;
  }

  Future<void> _testConnection() async {
    if (!_dialogFormKey.currentState!.validate()) return;
    setState(() {
      _testing = true;
      _statusMessage = null;
    });

    try {
      final candidate = _prepareEnteredUrl(_urlController.text);
      final msg = await ref
          .read(serverConfigProvider.notifier)
          .testConnection(candidate);
      if (!mounted) return;
      setState(() {
        _urlController.text = ApiUrlResolver.normalizeAndValidate(candidate);
        _statusIsSuccess = true;
        _statusMessage = msg;
      });
    } catch (e) {
      if (!mounted) return;
      setState(() {
        _statusIsSuccess = false;
        _statusMessage = 'Connection failed: $e';
      });
    } finally {
      if (mounted) setState(() => _testing = false);
    }
  }

  Future<void> _save() async {
    if (!_dialogFormKey.currentState!.validate()) return;
    setState(() => _saving = true);

    try {
      final candidate = _prepareEnteredUrl(_urlController.text);
      await ref.read(serverConfigProvider.notifier).setServerUrl(candidate);
      if (!mounted) return;
      Navigator.of(context).pop(true);
    } on FormatException catch (e) {
      if (!mounted) return;
      setState(() {
        _statusIsSuccess = false;
        _statusMessage = e.message;
      });
    } finally {
      if (mounted) setState(() => _saving = false);
    }
  }

  Future<void> _reset() async {
    setState(() => _saving = true);
    await ref.read(serverConfigProvider.notifier).resetToDefault();
    if (!mounted) return;
    Navigator.of(context).pop(true);
  }

  @override
  Widget build(BuildContext context) {
    return AlertDialog(
      title: const Text('Server URL Settings'),
      content: SizedBox(
        width: 420,
        child: Form(
          key: _dialogFormKey,
          child: Column(
            mainAxisSize: MainAxisSize.min,
            crossAxisAlignment: CrossAxisAlignment.stretch,
            children: [
              TextFormField(
                key: const Key('server_url_field'),
                controller: _urlController,
                decoration: const InputDecoration(
                  labelText: 'ERP API Base URL',
                  hintText: 'https://your-app.onrender.com/api/',
                  helperText: 'Example: https://checkbook.onrender.com/api/',
                ),
                keyboardType: TextInputType.url,
                validator: (value) {
                  try {
                    ApiUrlResolver.normalizeAndValidate(
                        _prepareEnteredUrl(value ?? ''));
                    return null;
                  } on FormatException catch (e) {
                    return e.message;
                  }
                },
              ),
              if (_statusMessage != null) ...[
                const SizedBox(height: 12),
                Container(
                  padding: const EdgeInsets.all(10),
                  decoration: BoxDecoration(
                    color: _statusIsSuccess
                        ? Colors.green.shade50
                        : Colors.red.shade50,
                    border: Border.all(
                      color: _statusIsSuccess
                          ? Colors.green.shade300
                          : Colors.red.shade300,
                    ),
                    borderRadius: BorderRadius.circular(8),
                  ),
                  child: Text(
                    _statusMessage!,
                    style: TextStyle(
                      color: _statusIsSuccess
                          ? Colors.green.shade900
                          : Colors.red.shade900,
                      fontSize: 12,
                    ),
                  ),
                ),
              ],
            ],
          ),
        ),
      ),
      actions: [
        TextButton(
          onPressed: _saving || _testing ? null : _reset,
          child: const Text('Reset Default'),
        ),
        TextButton(
          onPressed: _saving || _testing ? null : _testConnection,
          child: _testing
              ? const SizedBox(
                  height: 16,
                  width: 16,
                  child: CircularProgressIndicator(strokeWidth: 2),
                )
              : const Text('Test Connection'),
        ),
        TextButton(
          onPressed: _saving ? null : () => Navigator.of(context).pop(false),
          child: const Text('Cancel'),
        ),
        ElevatedButton(
          key: const Key('save_server_url_button'),
          onPressed: _saving ? null : _save,
          child: const Text('Save'),
        ),
      ],
    );
  }
}
