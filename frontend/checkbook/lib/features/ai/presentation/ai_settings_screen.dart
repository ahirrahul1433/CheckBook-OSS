import 'package:material_ui/material_ui.dart';
import 'package:flutter_riverpod/flutter_riverpod.dart';
import 'package:phosphoricons_flutter/phosphoricons_flutter.dart';
import '../../../app/theme/theme.dart';
import '../data/ai_repository.dart';
import '../domain/ai_models.dart';
import 'ai_providers.dart';

class AiSettingsScreen extends ConsumerStatefulWidget {
  const AiSettingsScreen({super.key});

  @override
  ConsumerState<AiSettingsScreen> createState() => _AiSettingsScreenState();
}

class _AiSettingsScreenState extends ConsumerState<AiSettingsScreen> {
  final _modelController = TextEditingController();
  final _endpointController = TextEditingController();
  final _apiKeyController = TextEditingController();

  AiProviderType _provider = AiProviderType.deterministic;
  bool _allowExternal = false;
  bool _clearApiKey = false;
  bool _initialized = false;
  bool _saving = false;
  String? _saveError;

  @override
  void dispose() {
    _modelController.dispose();
    _endpointController.dispose();
    _apiKeyController.dispose();
    super.dispose();
  }

  String _defaultModelFor(AiProviderType provider) {
    switch (provider) {
      case AiProviderType.deterministic:
        return '';
      case AiProviderType.ollama:
        return 'llama3.2';
      case AiProviderType.gemini:
        return 'gemini-3.5-flash-lite';
      case AiProviderType.openAiCompatible:
        return 'gpt-4o-mini';
      case AiProviderType.anthropic:
        return 'claude-3-5-haiku-latest';
    }
  }

  void _onProviderChanged(AiProviderType val) {
    final prevDefault = _defaultModelFor(_provider);
    final currentText = _modelController.text.trim();
    setState(() {
      _provider = val;
      if (currentText.isEmpty || currentText == prevDefault) {
        _modelController.text = _defaultModelFor(val);
      }
    });
  }

  void _syncFromDto(CompanyAiSettingsDto dto) {
    if (_initialized) return;
    _provider = dto.primaryProvider;
    _allowExternal = dto.allowExternalProvider;
    _modelController.text = (dto.modelName != null && dto.modelName!.isNotEmpty)
        ? dto.modelName!
        : _defaultModelFor(dto.primaryProvider);
    _endpointController.text = dto.customEndpointUrl ?? '';
    _clearApiKey = false;
    _initialized = true;
  }

  Future<void> _save() async {
    setState(() {
      _saving = true;
      _saveError = null;
    });

    try {
      final dto = UpdateCompanyAiSettingsDto(
        primaryProvider: _provider,
        allowExternalProvider: _allowExternal,
        apiKey: _apiKeyController.text.trim().isEmpty
            ? null
            : _apiKeyController.text.trim(),
        clearApiKey: _clearApiKey,
        modelName: _modelController.text.trim().isEmpty
            ? null
            : _modelController.text.trim(),
        customEndpointUrl: _endpointController.text.trim().isEmpty
            ? null
            : _endpointController.text.trim(),
      );

      final updated =
          await ref.read(aiRepositoryProvider).updateAiSettings(dto);
      if (!mounted) return;
      _apiKeyController.clear();
      _clearApiKey = false;
      _initialized = false;
      _syncFromDto(updated);
      ref.invalidate(aiSettingsProvider);

      ScaffoldMessenger.of(context).showSnackBar(
        const SnackBar(content: Text('AI provider settings saved.')),
      );
    } catch (e) {
      if (!mounted) return;
      setState(() => _saveError = e.toString());
    } finally {
      if (mounted) setState(() => _saving = false);
    }
  }

  @override
  Widget build(BuildContext context) {
    final settingsAsync = ref.watch(aiSettingsProvider);

    return SingleChildScrollView(
      padding: const EdgeInsets.all(AppTheme.pagePadding),
      child: ConstrainedBox(
        constraints: const BoxConstraints(maxWidth: 720),
        child: Column(
          crossAxisAlignment: CrossAxisAlignment.start,
          children: [
            Row(
              children: [
                const Icon(PhosphorIconsRegular.slidersHorizontal,
                    size: 24, color: AppTheme.primaryNavy),
                const SizedBox(width: 10),
                Text('AI Settings (BYOK)',
                    style: Theme.of(context).textTheme.headlineMedium),
              ],
            ),
            const SizedBox(height: 6),
            Text(
              'Configure per-company LLM provider & encrypted Bring-Your-Own-Key credentials.',
              style: Theme.of(context).textTheme.bodyMedium,
            ),
            const SizedBox(height: 24),
            settingsAsync.when(
              data: (dto) {
                _syncFromDto(dto);
                return Card(
                  child: Padding(
                    padding: const EdgeInsets.all(20),
                    child: Column(
                      crossAxisAlignment: CrossAxisAlignment.stretch,
                      children: [
                        DropdownButtonFormField<AiProviderType>(
                          initialValue: _provider,
                          isExpanded: true,
                          decoration: const InputDecoration(
                            labelText: 'Primary AI Provider',
                          ),
                          items: AiProviderType.values
                              .map((p) => DropdownMenuItem(
                                    value: p,
                                    child: Text(
                                      p.label,
                                      overflow: TextOverflow.ellipsis,
                                    ),
                                  ))
                              .toList(),
                          onChanged: (val) {
                            if (val != null) {
                              _onProviderChanged(val);
                            }
                          },
                        ),
                        const SizedBox(height: 16),
                        SwitchListTile(
                          contentPadding: EdgeInsets.zero,
                          title: const Text('Allow External Cloud AI Provider'),
                          subtitle: const Text(
                            'Required for Gemini, OpenAI-Compatible (Grok/OpenAI/Groq), and Anthropic.',
                          ),
                          value: _allowExternal,
                          onChanged: (v) => setState(() => _allowExternal = v),
                        ),
                        const Divider(height: 24),
                        TextField(
                          controller: _modelController,
                          decoration: InputDecoration(
                            labelText: 'Model Name (optional)',
                            hintText: _defaultModelFor(_provider).isEmpty
                                ? 'Not required for Deterministic mode'
                                : _defaultModelFor(_provider),
                            helperText: _defaultModelFor(_provider).isEmpty
                                ? 'Deterministic mode runs offline without an LLM model.'
                                : 'Recommended default for ${_provider.label}: ${_defaultModelFor(_provider)}',
                          ),
                        ),
                        const SizedBox(height: 16),
                        TextField(
                          controller: _endpointController,
                          decoration: const InputDecoration(
                            labelText: 'Custom Endpoint URL (optional)',
                            hintText:
                                'OpenAI/Grok: https://api.x.ai/v1/chat/completions · Ollama: http://127.0.0.1:11434',
                            helperText:
                                'External providers enforce HTTPS and block local/private SSRF targets.',
                          ),
                        ),
                        const SizedBox(height: 16),
                        if (dto.hasApiKey)
                          Container(
                            margin: const EdgeInsets.only(bottom: 12),
                            padding: const EdgeInsets.symmetric(
                                horizontal: 12, vertical: 10),
                            decoration: BoxDecoration(
                              color: AppTheme.bgPage,
                              borderRadius:
                                  BorderRadius.circular(AppTheme.radiusButton),
                              border: Border.all(color: AppTheme.borderColor),
                            ),
                            child: Row(
                              children: [
                                const Icon(Icons.vpn_key_outlined,
                                    size: 16, color: AppTheme.statusSuccess),
                                const SizedBox(width: 8),
                                Expanded(
                                  child: Text(
                                    'Configured API Key: ${dto.apiKeyMask ?? '••••'}',
                                    style: const TextStyle(
                                      fontSize: 13,
                                      fontWeight: FontWeight.w600,
                                    ),
                                  ),
                                ),
                              ],
                            ),
                          ),
                        TextField(
                          controller: _apiKeyController,
                          obscureText: true,
                          decoration: InputDecoration(
                            labelText: dto.hasApiKey
                                ? 'Replace API Key (leave blank to keep existing)'
                                : 'API Key',
                            hintText: 'Enter provider API key...',
                          ),
                        ),
                        const SizedBox(height: 8),
                        CheckboxListTile(
                          contentPadding: EdgeInsets.zero,
                          title: const Text('Clear stored API key'),
                          value: _clearApiKey,
                          onChanged: (v) =>
                              setState(() => _clearApiKey = v ?? false),
                        ),
                        if (_saveError != null) ...[
                          const SizedBox(height: 8),
                          Text(
                            _saveError!,
                            style: const TextStyle(
                                color: AppTheme.statusError, fontSize: 13),
                          ),
                        ],
                        const SizedBox(height: 16),
                        Align(
                          alignment: Alignment.centerRight,
                          child: ElevatedButton.icon(
                            style: ElevatedButton.styleFrom(
                              minimumSize: const Size(160, 44),
                            ),
                            onPressed: _saving ? null : _save,
                            icon: _saving
                                ? const SizedBox(
                                    width: 16,
                                    height: 16,
                                    child: CircularProgressIndicator(
                                      strokeWidth: 2,
                                      color: Colors.white,
                                    ),
                                  )
                                : const Icon(Icons.save_outlined, size: 18),
                            label: Text(_saving ? 'Saving…' : 'Save Settings'),
                          ),
                        ),
                      ],
                    ),
                  ),
                );
              },
              loading: () => const Card(
                child: Padding(
                  padding: EdgeInsets.all(32),
                  child:
                      Center(child: CircularProgressIndicator(strokeWidth: 2)),
                ),
              ),
              error: (err, _) => Card(
                child: Padding(
                  padding: const EdgeInsets.all(20),
                  child: Row(
                    children: [
                      const Icon(Icons.error_outline,
                          color: AppTheme.statusError),
                      const SizedBox(width: 12),
                      Expanded(child: Text('Failed to load AI settings: $err')),
                      TextButton(
                        onPressed: () => ref.invalidate(aiSettingsProvider),
                        child: const Text('Retry'),
                      ),
                    ],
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
