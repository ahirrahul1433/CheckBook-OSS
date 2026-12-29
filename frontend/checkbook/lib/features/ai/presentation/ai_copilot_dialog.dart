import 'package:material_ui/material_ui.dart';
import 'package:flutter_riverpod/flutter_riverpod.dart';
import 'package:phosphoricons_flutter/phosphoricons_flutter.dart';
import '../../../app/theme/theme.dart';
import '../data/ai_repository.dart';
import '../domain/ai_models.dart';
import 'ai_providers.dart';

Future<void> showAiCopilotDialog(
  BuildContext context, {
  void Function(String routeKey)? onNavigate,
}) {
  return showDialog<void>(
    context: context,
    builder: (ctx) => AiCopilotDialog(onNavigate: onNavigate),
  );
}

class AiCopilotDialog extends ConsumerStatefulWidget {
  const AiCopilotDialog({super.key, this.onNavigate});

  final void Function(String routeKey)? onNavigate;

  @override
  ConsumerState<AiCopilotDialog> createState() => _AiCopilotDialogState();
}

class _AiCopilotDialogState extends ConsumerState<AiCopilotDialog> {
  final TextEditingController _questionController = TextEditingController();
  bool _isAsking = false;
  String? _error;
  AiAskResponseDto? _response;

  @override
  void dispose() {
    _questionController.dispose();
    super.dispose();
  }

  Future<void> _submitQuestion([String? preset]) async {
    final q = (preset ?? _questionController.text).trim();
    if (q.isEmpty || _isAsking) return;

    if (preset != null) {
      _questionController.text = preset;
    }

    setState(() {
      _isAsking = true;
      _error = null;
    });

    try {
      final repo = ref.read(aiRepositoryProvider);
      final res = await repo.askCopilot(q);
      if (!mounted) return;
      setState(() {
        _response = res;
        _isAsking = false;
      });
    } catch (e) {
      if (!mounted) return;
      setState(() {
        _error = e.toString();
        _isAsking = false;
      });
    }
  }

  Color _severityColor(String severity) {
    switch (severity.toLowerCase()) {
      case 'high':
        return AppTheme.statusError;
      case 'medium':
      case 'warning':
        return AppTheme.statusWarning;
      default:
        return AppTheme.statusInfo;
    }
  }

  @override
  Widget build(BuildContext context) {
    final insightsAsync = ref.watch(aiInsightsProvider);

    return Dialog(
      shape: RoundedRectangleBorder(
        borderRadius: BorderRadius.circular(AppTheme.radiusCard),
        side: const BorderSide(color: AppTheme.borderColor),
      ),
      backgroundColor: AppTheme.bgCard,
      child: ConstrainedBox(
        constraints: const BoxConstraints(maxWidth: 720, maxHeight: 680),
        child: Padding(
          padding: const EdgeInsets.all(20),
          child: Column(
            crossAxisAlignment: CrossAxisAlignment.stretch,
            mainAxisSize: MainAxisSize.min,
            children: [
              // Header
              Row(
                children: [
                  Container(
                    width: 34,
                    height: 34,
                    decoration: BoxDecoration(
                      color: AppTheme.primaryNavy,
                      borderRadius: BorderRadius.circular(8),
                    ),
                    alignment: Alignment.center,
                    child: const Icon(
                      PhosphorIconsRegular.sparkle,
                      color: Colors.white,
                      size: 18,
                    ),
                  ),
                  const SizedBox(width: 12),
                  Expanded(
                    child: Column(
                      crossAxisAlignment: CrossAxisAlignment.start,
                      children: [
                        Text('CFO Copilot',
                            style: Theme.of(context).textTheme.titleLarge),
                        Text(
                          'Ask in English, Hinglish, or Gujarati — grounded in live ERP data',
                          style: Theme.of(context).textTheme.bodySmall,
                        ),
                      ],
                    ),
                  ),
                  IconButton(
                    icon: const Icon(Icons.close, size: 20),
                    tooltip: 'Close',
                    onPressed: () => Navigator.of(context).pop(),
                  ),
                ],
              ),
              const Divider(height: 24),

              // Question input
              Row(
                children: [
                  Expanded(
                    child: TextField(
                      controller: _questionController,
                      autofocus: true,
                      textInputAction: TextInputAction.send,
                      onSubmitted: (_) => _submitQuestion(),
                      decoration: const InputDecoration(
                        hintText:
                            'e.g. Aaj nu sales ane receivable ketlu che? / Top overdue parties?',
                        prefixIcon: Icon(Icons.search, size: 20),
                      ),
                    ),
                  ),
                  const SizedBox(width: 12),
                  SizedBox(
                    height: 48,
                    child: ElevatedButton.icon(
                      style: ElevatedButton.styleFrom(
                        minimumSize: const Size(110, 48),
                      ),
                      onPressed: _isAsking ? null : () => _submitQuestion(),
                      icon: _isAsking
                          ? const SizedBox(
                              width: 16,
                              height: 16,
                              child: CircularProgressIndicator(
                                strokeWidth: 2,
                                color: Colors.white,
                              ),
                            )
                          : const Icon(Icons.send, size: 16),
                      label: Text(_isAsking ? 'Asking…' : 'Ask'),
                    ),
                  ),
                ],
              ),
              const SizedBox(height: 12),

              // Proactive insights chips
              insightsAsync.when(
                data: (insightsRes) {
                  if (insightsRes.insights.isEmpty) {
                    return const SizedBox.shrink();
                  }
                  return Column(
                    crossAxisAlignment: CrossAxisAlignment.start,
                    children: [
                      Text('Proactive Insights',
                          style: Theme.of(context)
                              .textTheme
                              .bodySmall
                              ?.copyWith(fontWeight: FontWeight.w700)),
                      const SizedBox(height: 8),
                      Wrap(
                        spacing: 8,
                        runSpacing: 8,
                        children: insightsRes.insights.map((item) {
                          final color = _severityColor(item.severity);
                          return ActionChip(
                            avatar: Icon(Icons.bolt, size: 14, color: color),
                            label: Text(
                              item.title,
                              style: const TextStyle(fontSize: 12),
                            ),
                            side: BorderSide(color: color.withAlpha(80)),
                            backgroundColor: color.withAlpha(15),
                            onPressed: () => _submitQuestion(
                                'Explain ${item.title}: ${item.detail}'),
                          );
                        }).toList(),
                      ),
                      const SizedBox(height: 12),
                    ],
                  );
                },
                loading: () => const Padding(
                  padding: EdgeInsets.symmetric(vertical: 6),
                  child: LinearProgressIndicator(minHeight: 2),
                ),
                error: (err, _) => Padding(
                  padding: const EdgeInsets.only(bottom: 8),
                  child: Text(
                    'Unable to load proactive insights: $err',
                    style: const TextStyle(
                        fontSize: 12, color: AppTheme.textSecondary),
                  ),
                ),
              ),

              // Answer area
              Expanded(
                child: Container(
                  padding: const EdgeInsets.all(16),
                  decoration: BoxDecoration(
                    color: AppTheme.bgPage,
                    borderRadius: BorderRadius.circular(AppTheme.radiusButton),
                    border: Border.all(color: AppTheme.borderColor),
                  ),
                  child: _buildResultBody(context),
                ),
              ),
            ],
          ),
        ),
      ),
    );
  }

  Widget _buildResultBody(BuildContext context) {
    if (_error != null) {
      return Center(
        child: Row(
          mainAxisSize: MainAxisSize.min,
          children: [
            const Icon(Icons.error_outline, color: AppTheme.statusError),
            const SizedBox(width: 10),
            Flexible(
              child: Text(
                'Copilot request failed: $_error',
                style: const TextStyle(color: AppTheme.statusError),
              ),
            ),
          ],
        ),
      );
    }

    if (_response == null) {
      return Center(
        child: Column(
          mainAxisSize: MainAxisSize.min,
          children: [
            const Icon(PhosphorIconsRegular.chatCenteredText,
                size: 36, color: AppTheme.textMuted),
            const SizedBox(height: 10),
            Text(
              'Ask a question above or click an insight chip to analyze live accounting facts.',
              textAlign: TextAlign.center,
              style: Theme.of(context).textTheme.bodyMedium,
            ),
          ],
        ),
      );
    }

    final res = _response!;
    return SingleChildScrollView(
      child: Column(
        crossAxisAlignment: CrossAxisAlignment.start,
        children: [
          Row(
            children: [
              Container(
                padding: const EdgeInsets.symmetric(horizontal: 8, vertical: 3),
                decoration: BoxDecoration(
                  color: AppTheme.primaryBlue.withAlpha(20),
                  borderRadius: BorderRadius.circular(6),
                  border: Border.all(color: AppTheme.primaryBlue.withAlpha(70)),
                ),
                child: Text(
                  'Provider: ${res.providerUsed}',
                  style: const TextStyle(
                    fontSize: 11,
                    fontWeight: FontWeight.w700,
                    color: AppTheme.primaryBlue,
                  ),
                ),
              ),
            ],
          ),
          const SizedBox(height: 12),
          SelectableText(
            res.answer,
            style: Theme.of(context).textTheme.bodyLarge?.copyWith(height: 1.5),
          ),
          if (res.verifiedLinks.isNotEmpty) ...[
            const SizedBox(height: 14),
            Text(
              'CheckBook Assure — Verify in Ledger',
              style: Theme.of(context)
                  .textTheme
                  .bodySmall
                  ?.copyWith(fontWeight: FontWeight.w700),
            ),
            const SizedBox(height: 8),
            Wrap(
              spacing: 8,
              runSpacing: 8,
              children: res.verifiedLinks
                  .map(
                    (link) => ActionChip(
                      avatar: const Icon(
                        Icons.verified_outlined,
                        size: 15,
                        color: AppTheme.primaryBlue,
                      ),
                      label: Text(
                        link.label,
                        style: const TextStyle(
                          fontSize: 12,
                          fontWeight: FontWeight.w600,
                          color: AppTheme.primaryBlue,
                        ),
                      ),
                      side: BorderSide(color: AppTheme.primaryBlue.withAlpha(90)),
                      backgroundColor: AppTheme.primaryBlue.withAlpha(14),
                      onPressed: () {
                        Navigator.of(context).pop();
                        widget.onNavigate?.call(link.routeKey);
                      },
                    ),
                  )
                  .toList(),
            ),
          ],
          if (res.citations.isNotEmpty) ...[
            const Divider(height: 24),
            Text(
              'Grounded Citations',
              style: Theme.of(context)
                  .textTheme
                  .bodySmall
                  ?.copyWith(fontWeight: FontWeight.w700),
            ),
            const SizedBox(height: 8),
            Wrap(
              spacing: 6,
              runSpacing: 6,
              children: res.citations
                  .map(
                    (c) => Container(
                      padding: const EdgeInsets.symmetric(
                          horizontal: 8, vertical: 4),
                      decoration: BoxDecoration(
                        color: AppTheme.bgCard,
                        borderRadius: BorderRadius.circular(6),
                        border: Border.all(color: AppTheme.borderColor),
                      ),
                      child: Text(
                        c,
                        style: const TextStyle(
                          fontSize: 11,
                          color: AppTheme.textSecondary,
                          fontFamily: 'monospace',
                        ),
                      ),
                    ),
                  )
                  .toList(),
            ),
          ],
        ],
      ),
    );
  }
}
