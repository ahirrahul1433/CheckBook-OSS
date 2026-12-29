import 'package:file_picker/file_picker.dart';
import 'package:flutter/services.dart';
import 'package:flutter_riverpod/flutter_riverpod.dart';
import 'package:material_ui/material_ui.dart';
import '../../../../app/theme/theme.dart';
import '../../../../core/network/api_error.dart';
import '../../../auth/domain/auth_models.dart';
import '../../data/company_backup_repository.dart';
import '../../domain/company_backup_models.dart';

typedef PickZipFileFn = Future<({String name, Uint8List bytes})?> Function();

Future<CompanyRestoreResultDto?> showCompanyRestoreDialog(
  BuildContext context, {
  required List<AuthorizedCompany> companies,
  int? initialActiveCompanyId,
  PickZipFileFn? onPickZipFile,
}) {
  return showDialog<CompanyRestoreResultDto>(
    context: context,
    barrierDismissible: false,
    builder: (_) => CompanyRestoreDialog(
      companies: companies,
      initialActiveCompanyId: initialActiveCompanyId,
      onPickZipFile: onPickZipFile,
    ),
  );
}

class CompanyRestoreDialog extends ConsumerStatefulWidget {
  const CompanyRestoreDialog({
    super.key,
    required this.companies,
    this.initialActiveCompanyId,
    this.onPickZipFile,
  });

  final List<AuthorizedCompany> companies;
  final int? initialActiveCompanyId;
  final PickZipFileFn? onPickZipFile;

  @override
  ConsumerState<CompanyRestoreDialog> createState() =>
      _CompanyRestoreDialogState();
}

class _CompanyRestoreDialogState extends ConsumerState<CompanyRestoreDialog> {
  static const int _maxUploadBytes = 52428800; // 50 MB

  final TextEditingController _overrideNameCtrl = TextEditingController();

  String? _fileName;
  Uint8List? _fileBytes;
  CompanyRestoreMode _mode = CompanyRestoreMode.restoreAsNew;
  int? _targetCompanyId;
  bool _confirmOverwrite = false;
  bool _restoring = false;
  bool _picking = false;
  String? _error;

  @override
  void initState() {
    super.initState();
    if (widget.initialActiveCompanyId != null &&
        widget.companies.any((c) => c.id == widget.initialActiveCompanyId)) {
      _targetCompanyId = widget.initialActiveCompanyId;
    } else if (widget.companies.length == 1) {
      _targetCompanyId = widget.companies.first.id;
    }
  }

  @override
  void dispose() {
    _overrideNameCtrl.dispose();
    super.dispose();
  }

  bool get _hasValidFile => _fileBytes != null && _fileBytes!.isNotEmpty;

  bool get _canSubmit {
    if (_restoring || _picking || !_hasValidFile) return false;
    if (_mode == CompanyRestoreMode.overwriteExisting) {
      return _targetCompanyId != null && _confirmOverwrite;
    }
    return true;
  }

  String _formatSize(int bytes) {
    if (bytes >= 1024 * 1024) {
      return '${(bytes / (1024 * 1024)).toStringAsFixed(2)} MB';
    }
    if (bytes >= 1024) {
      return '${(bytes / 1024).toStringAsFixed(1)} KB';
    }
    return '$bytes B';
  }

  Future<void> _pickFile() async {
    if (_restoring || _picking) return;
    setState(() {
      _picking = true;
      _error = null;
    });
    try {
      ({String name, Uint8List bytes})? picked;
      if (widget.onPickZipFile != null) {
        picked = await widget.onPickZipFile!();
      } else {
        final file = await FilePicker.pickFile(
          type: FileType.custom,
          allowedExtensions: const ['zip'],
        );
        if (file != null) {
          final bytes = await file.readAsBytes();
          picked = (name: file.name, bytes: bytes);
        }
      }

      if (!mounted) return;
      if (picked == null) {
        setState(() => _picking = false);
        return;
      }

      if (picked.bytes.isEmpty) {
        setState(() {
          _picking = false;
          _error = 'Selected ZIP file is empty or could not be read.';
        });
        return;
      }

      if (picked.bytes.length > _maxUploadBytes) {
        setState(() {
          _picking = false;
          _error = 'Selected ZIP file exceeds maximum allowed size of 50 MB.';
        });
        return;
      }

      setState(() {
        _picking = false;
        _fileName = picked!.name;
        _fileBytes = picked.bytes;
      });
    } catch (e) {
      if (!mounted) return;
      setState(() {
        _picking = false;
        _error = toApiException(e, fallback: 'Unable to read selected ZIP file.')
            .message;
      });
    }
  }

  Future<void> _submit() async {
    if (!_canSubmit) return;
    setState(() {
      _restoring = true;
      _error = null;
    });
    try {
      final result =
          await ref.read(companyBackupRepositoryProvider).restoreCompanyZip(
                fileBytes: _fileBytes!,
                fileName: _fileName ?? 'company_backup.zip',
                mode: _mode,
                targetCompanyId: _mode == CompanyRestoreMode.overwriteExisting
                    ? _targetCompanyId
                    : null,
                overrideCompanyName: _mode == CompanyRestoreMode.restoreAsNew
                    ? _overrideNameCtrl.text.trim()
                    : null,
              );
      if (!mounted) return;
      Navigator.of(context).pop(result);
    } catch (e) {
      if (!mounted) return;
      setState(() {
        _restoring = false;
        _error = toApiException(
          e,
          fallback: 'Failed to restore company from ZIP backup.',
        ).message;
      });
    }
  }

  @override
  Widget build(BuildContext context) {
    return CallbackShortcuts(
      bindings: {
        const SingleActivator(LogicalKeyboardKey.escape): () {
          if (!_restoring) Navigator.of(context).pop(null);
        },
      },
      child: AlertDialog(
        titlePadding: const EdgeInsets.fromLTRB(24, 18, 16, 8),
        title: Row(
          children: [
            const Icon(Icons.restore_page_outlined,
                size: 22, color: AppTheme.primaryBlue),
            const SizedBox(width: 10),
            const Expanded(
              child: Text(
                'Restore Company from ZIP',
                style: TextStyle(fontSize: 18, fontWeight: FontWeight.w700),
              ),
            ),
            ExcludeFocus(
              child: IconButton(
                tooltip: 'Close',
                onPressed:
                    _restoring ? null : () => Navigator.of(context).pop(null),
                icon: const Icon(Icons.close, size: 20),
              ),
            ),
          ],
        ),
        content: ConstrainedBox(
          constraints: const BoxConstraints(maxWidth: 520),
          child: SizedBox(
            width: double.maxFinite,
            child: SingleChildScrollView(
            child: Column(
              mainAxisSize: MainAxisSize.min,
              crossAxisAlignment: CrossAxisAlignment.stretch,
              children: [
                const Text(
                  'Upload a portable CheckBook company backup (.zip) to create a new company workspace or replace an existing one.',
                  style: TextStyle(fontSize: 13, color: AppTheme.textSecondary),
                ),
                const SizedBox(height: 16),

                // ZIP File Picker Row
                Container(
                  padding: const EdgeInsets.all(12),
                  decoration: BoxDecoration(
                    color: AppTheme.bgPage,
                    borderRadius: BorderRadius.circular(8),
                    border: Border.all(
                      color: _hasValidFile
                          ? AppTheme.primaryBlue.withValues(alpha: 0.45)
                          : AppTheme.borderColor,
                    ),
                  ),
                  child: Row(
                    children: [
                      Icon(
                        _hasValidFile
                            ? Icons.folder_zip_outlined
                            : Icons.upload_file_outlined,
                        size: 24,
                        color: _hasValidFile
                            ? AppTheme.primaryBlue
                            : AppTheme.textSecondary,
                      ),
                      const SizedBox(width: 12),
                      Expanded(
                        child: Column(
                          crossAxisAlignment: CrossAxisAlignment.start,
                          mainAxisSize: MainAxisSize.min,
                          children: [
                            Text(
                              _hasValidFile
                                  ? (_fileName ?? 'backup.zip')
                                  : 'No .zip backup file selected',
                              maxLines: 1,
                              overflow: TextOverflow.ellipsis,
                              style: TextStyle(
                                fontSize: 13,
                                fontWeight: _hasValidFile
                                    ? FontWeight.w600
                                    : FontWeight.w500,
                                color: _hasValidFile
                                    ? AppTheme.textPrimary
                                    : AppTheme.textSecondary,
                              ),
                            ),
                            if (_hasValidFile) ...[
                              const SizedBox(height: 2),
                              Text(
                                'Size: ${_formatSize(_fileBytes!.length)}',
                                style: const TextStyle(
                                  fontSize: 11.5,
                                  color: AppTheme.textSecondary,
                                ),
                              ),
                            ],
                          ],
                        ),
                      ),
                      const SizedBox(width: 10),
                      OutlinedButton.icon(
                        key: const Key('company_restore_pick_file_btn'),
                        onPressed: (_restoring || _picking) ? null : _pickFile,
                        icon: _picking
                            ? const SizedBox(
                                width: 14,
                                height: 14,
                                child:
                                    CircularProgressIndicator(strokeWidth: 2),
                              )
                            : const Icon(Icons.attach_file, size: 16),
                        label: Text(_hasValidFile ? 'Change' : 'Choose ZIP'),
                      ),
                    ],
                  ),
                ),
                const SizedBox(height: 16),

                // Restore Mode Selector
                const Text(
                  'Restore Mode',
                  style: TextStyle(
                    fontSize: 13,
                    fontWeight: FontWeight.w600,
                    color: AppTheme.textPrimary,
                  ),
                ),
                const SizedBox(height: 8),
                SegmentedButton<CompanyRestoreMode>(
                  segments: const [
                    ButtonSegment<CompanyRestoreMode>(
                      value: CompanyRestoreMode.restoreAsNew,
                      label: Text('Restore as New Company'),
                      icon: Icon(Icons.add_business_outlined, size: 16),
                    ),
                    ButtonSegment<CompanyRestoreMode>(
                      value: CompanyRestoreMode.overwriteExisting,
                      label: Text('Replace Existing Company'),
                      icon: Icon(Icons.sync_problem_outlined, size: 16),
                    ),
                  ],
                  selected: {_mode},
                  onSelectionChanged: _restoring
                      ? null
                      : (selection) {
                          setState(() {
                            _mode = selection.first;
                            _error = null;
                            if (_mode == CompanyRestoreMode.restoreAsNew) {
                              _confirmOverwrite = false;
                            }
                          });
                        },
                ),
                const SizedBox(height: 14),

                if (_mode == CompanyRestoreMode.restoreAsNew) ...[
                  Container(
                    padding: const EdgeInsets.symmetric(
                        horizontal: 12, vertical: 8),
                    decoration: BoxDecoration(
                      color: AppTheme.primaryBlue.withValues(alpha: 0.06),
                      borderRadius: BorderRadius.circular(8),
                      border: Border.all(
                        color: AppTheme.primaryBlue.withValues(alpha: 0.25),
                      ),
                    ),
                    child: const Row(
                      children: [
                        Icon(Icons.verified_outlined,
                            size: 16, color: AppTheme.primaryBlue),
                        SizedBox(width: 8),
                        Expanded(
                          child: Text(
                            'Recommended: Creates a brand-new company with remapped IDs without touching any existing companies.',
                            style: TextStyle(
                              fontSize: 12,
                              color: AppTheme.textPrimary,
                            ),
                          ),
                        ),
                      ],
                    ),
                  ),
                  const SizedBox(height: 12),
                  TextField(
                    key: const Key('company_restore_new_name_field'),
                    controller: _overrideNameCtrl,
                    enabled: !_restoring,
                    decoration: const InputDecoration(
                      labelText: 'New Company Name (Optional)',
                      hintText:
                          'Leave blank to use archive name (auto-suffixed if needed)',
                    ),
                  ),
                ] else ...[
                  DropdownButtonFormField<int>(
                    key: const Key('company_restore_target_dropdown'),
                    initialValue: _targetCompanyId,
                    isExpanded: true,
                    decoration: const InputDecoration(
                      labelText: 'Target Company *',
                    ),
                    items: widget.companies
                        .map(
                          (c) => DropdownMenuItem<int>(
                            value: c.id,
                            child: Text(
                              c.companyName,
                              overflow: TextOverflow.ellipsis,
                            ),
                          ),
                        )
                        .toList(),
                    onChanged: _restoring
                        ? null
                        : (val) => setState(() => _targetCompanyId = val),
                  ),
                  const SizedBox(height: 12),
                  Container(
                    padding: const EdgeInsets.all(12),
                    decoration: BoxDecoration(
                      color: AppTheme.statusWarning.withValues(alpha: 0.10),
                      borderRadius: BorderRadius.circular(8),
                      border: Border.all(
                        color: AppTheme.statusWarning.withValues(alpha: 0.45),
                      ),
                    ),
                    child: const Row(
                      crossAxisAlignment: CrossAxisAlignment.start,
                      children: [
                        Icon(Icons.warning_amber_rounded,
                            size: 18, color: AppTheme.statusWarning),
                        SizedBox(width: 10),
                        Expanded(
                          child: Text(
                            'Warning: Replacing an existing company will delete all current accounting, inventory, invoice, and GST data for that company inside a single transaction and replace it from the ZIP backup.',
                            style: TextStyle(
                              fontSize: 12,
                              color: AppTheme.textPrimary,
                            ),
                          ),
                        ),
                      ],
                    ),
                  ),
                  const SizedBox(height: 8),
                  CheckboxListTile(
                    key: const Key('company_restore_confirm_checkbox'),
                    contentPadding: EdgeInsets.zero,
                    controlAffinity: ListTileControlAffinity.leading,
                    value: _confirmOverwrite,
                    onChanged: _restoring
                        ? null
                        : (val) =>
                            setState(() => _confirmOverwrite = val ?? false),
                    title: const Text(
                      'I understand this will replace all data in the selected company',
                      style: TextStyle(fontSize: 13),
                    ),
                  ),
                ],

                if (_error != null) ...[
                  const SizedBox(height: 12),
                  Container(
                    padding: const EdgeInsets.all(10),
                    decoration: BoxDecoration(
                      color: AppTheme.statusError.withValues(alpha: 0.08),
                      borderRadius: BorderRadius.circular(8),
                      border: Border.all(
                          color: AppTheme.statusError.withValues(alpha: 0.4)),
                    ),
                    child: Row(
                      crossAxisAlignment: CrossAxisAlignment.start,
                      children: [
                        const Icon(Icons.error_outline,
                            size: 18, color: AppTheme.statusError),
                        const SizedBox(width: 8),
                        Expanded(
                          child: Text(
                            _error!,
                            style: const TextStyle(
                              fontSize: 12.5,
                              color: AppTheme.statusError,
                            ),
                          ),
                        ),
                      ],
                    ),
                  ),
                ],
              ],
            ),
          ),
          ),
        ),
        actions: [
          TextButton(
            onPressed: _restoring ? null : () => Navigator.of(context).pop(null),
            child: const Text('Cancel'),
          ),
          ElevatedButton.icon(
            key: const Key('company_restore_submit_btn'),
            style: ElevatedButton.styleFrom(
              backgroundColor: _mode == CompanyRestoreMode.overwriteExisting
                  ? AppTheme.statusWarning
                  : AppTheme.primaryBlue,
              foregroundColor: Colors.white,
              minimumSize: const Size(156, 40),
            ),
            onPressed: _canSubmit ? _submit : null,
            icon: _restoring
                ? const SizedBox(
                    width: 16,
                    height: 16,
                    child: CircularProgressIndicator(
                      strokeWidth: 2,
                      color: Colors.white,
                    ),
                  )
                : const Icon(Icons.restore, size: 18),
            label: Text(_restoring ? 'Restoring...' : 'Restore Company'),
          ),
        ],
      ),
    );
  }
}
