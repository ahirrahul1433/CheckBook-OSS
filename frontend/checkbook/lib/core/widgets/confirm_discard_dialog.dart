import 'package:material_ui/material_ui.dart';
import '../../app/theme/theme.dart';

/// Prompts the user before discarding unsaved form changes.
///
/// Defaults focus to [Stay] so pressing Enter safely keeps the editor open,
/// and returns `true` only if the user clicks [Discard & Close].
Future<bool> confirmDiscardChanges(
  BuildContext context, {
  String title = 'Discard unsaved changes?',
  String message =
      'You have unsaved changes. Are you sure you want to close without saving?',
}) async {
  final result = await showDialog<bool>(
    context: context,
    builder: (ctx) => AlertDialog(
      title: Text(title),
      content: Text(message),
      actions: [
        FilledButton(
          autofocus: true,
          onPressed: () => Navigator.of(ctx).pop(false),
          child: const Text('Stay'),
        ),
        TextButton(
          style: TextButton.styleFrom(foregroundColor: AppTheme.statusError),
          onPressed: () => Navigator.of(ctx).pop(true),
          child: const Text('Discard & Close'),
        ),
      ],
    ),
  );
  return result == true;
}
