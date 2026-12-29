import 'dart:convert';
import 'package:dio/dio.dart';
import 'package:file_picker/file_picker.dart';
import 'package:flutter_riverpod/flutter_riverpod.dart';
import 'package:material_ui/material_ui.dart';
import '../../app/theme/theme.dart';
import '../network/api_error.dart';
import '../network/dio_client.dart';
import '../utils/file_save.dart';

class AttachmentDto {
  final int id;
  final int? companyId;
  final String entityType;
  final int entityId;
  final String fileName;
  final String contentType;
  final int sizeBytes;
  final String uploadedBy;
  final DateTime uploadedAtUtc;

  const AttachmentDto({
    required this.id,
    this.companyId,
    required this.entityType,
    required this.entityId,
    required this.fileName,
    required this.contentType,
    required this.sizeBytes,
    required this.uploadedBy,
    required this.uploadedAtUtc,
  });

  factory AttachmentDto.fromJson(Map<String, dynamic> json) {
    return AttachmentDto(
      id: (json['id'] as num?)?.toInt() ?? 0,
      companyId: (json['companyId'] as num?)?.toInt(),
      entityType: json['entityType'] as String? ?? '',
      entityId: (json['entityId'] as num?)?.toInt() ?? 0,
      fileName: json['fileName'] as String? ?? '',
      contentType: json['contentType'] as String? ?? 'application/octet-stream',
      sizeBytes: (json['sizeBytes'] as num?)?.toInt() ?? 0,
      uploadedBy: json['uploadedBy'] as String? ?? '',
      uploadedAtUtc:
          DateTime.tryParse(json['uploadedAtUtc'] as String? ?? '') ??
              DateTime.now(),
    );
  }
}

final attachmentRepositoryProvider = Provider<AttachmentRepository>((ref) {
  return AttachmentRepository(ref.watch(dioProvider));
});

class AttachmentRepository {
  AttachmentRepository(this._dio);

  final Dio _dio;

  Future<T> _guard<T>(Future<T> Function() action) async {
    try {
      return await action();
    } on DioException catch (e) {
      throw toApiException(e);
    }
  }

  Future<List<AttachmentDto>> list({
    required String entityType,
    required int entityId,
  }) {
    return _guard(() async {
      final response = await _dio.get(
        'attachments',
        queryParameters: {
          'entityType': entityType,
          'entityId': entityId,
        },
      );
      return (response.data as List<dynamic>)
          .map((e) => AttachmentDto.fromJson(e as Map<String, dynamic>))
          .toList();
    });
  }

  Future<AttachmentDto> uploadBase64({
    required String entityType,
    required int entityId,
    required String fileName,
    required String contentType,
    required List<int> bytes,
  }) {
    return _guard(() async {
      final response = await _dio.post(
        'attachments/upload',
        data: {
          'entityType': entityType,
          'entityId': entityId,
          'fileName': fileName,
          'contentType': contentType,
          'contentBase64': base64Encode(bytes),
        },
      );
      return AttachmentDto.fromJson(response.data as Map<String, dynamic>);
    });
  }

  Future<List<int>> downloadBytes(int id) {
    return _guard(() async {
      final response = await _dio.get<List<int>>(
        'attachments/$id/download',
        options: Options(responseType: ResponseType.bytes),
      );
      return response.data ?? const <int>[];
    });
  }

  Future<void> delete(int id) {
    return _guard(() async {
      await _dio.delete('attachments/$id');
    });
  }
}

Future<void> showAttachmentsDialog(
  BuildContext context, {
  required String entityType,
  required int entityId,
  required String title,
}) {
  return showDialog<void>(
    context: context,
    builder: (ctx) => AttachmentsDialog(
      entityType: entityType,
      entityId: entityId,
      title: title,
    ),
  );
}

class AttachmentsDialog extends ConsumerStatefulWidget {
  const AttachmentsDialog({
    super.key,
    required this.entityType,
    required this.entityId,
    required this.title,
  });

  final String entityType;
  final int entityId;
  final String title;

  @override
  ConsumerState<AttachmentsDialog> createState() => _AttachmentsDialogState();
}

class _AttachmentsDialogState extends ConsumerState<AttachmentsDialog> {
  List<AttachmentDto> _items = const [];
  bool _loading = true;
  bool _uploading = false;
  String? _error;

  @override
  void initState() {
    super.initState();
    _load();
  }

  Future<void> _load() async {
    if (!mounted) return;
    setState(() {
      _loading = true;
      _error = null;
    });
    try {
      final list = await ref.read(attachmentRepositoryProvider).list(
            entityType: widget.entityType,
            entityId: widget.entityId,
          );
      if (!mounted) return;
      setState(() {
        _items = list;
        _loading = false;
      });
    } catch (e) {
      if (!mounted) return;
      setState(() {
        _error = e.toString();
        _loading = false;
      });
    }
  }

  String _inferMime(String fileName) {
    final lower = fileName.toLowerCase();
    if (lower.endsWith('.pdf')) return 'application/pdf';
    if (lower.endsWith('.png')) return 'image/png';
    if (lower.endsWith('.jpg') || lower.endsWith('.jpeg')) return 'image/jpeg';
    if (lower.endsWith('.webp')) return 'image/webp';
    return 'application/octet-stream';
  }

  String _formatSize(int bytes) {
    if (bytes < 1024) return '$bytes B';
    if (bytes < 1024 * 1024) return '${(bytes / 1024).toStringAsFixed(1)} KB';
    return '${(bytes / (1024 * 1024)).toStringAsFixed(2)} MB';
  }

  Future<void> _upload() async {
    if (_uploading) return;
    setState(() => _uploading = true);
    try {
      final file = await FilePicker.pickFile(
        type: FileType.custom,
        allowedExtensions: const ['pdf', 'png', 'jpg', 'jpeg', 'webp'],
      );
      if (!mounted) return;
      if (file == null) return;
      final bytes = await file.readAsBytes();
      if (!mounted) return;
      if (bytes.isEmpty) {
        ScaffoldMessenger.of(context).showSnackBar(
          const SnackBar(
            backgroundColor: AppTheme.statusError,
            content: Text('Could not read file contents.'),
          ),
        );
        return;
      }

      await ref.read(attachmentRepositoryProvider).uploadBase64(
            entityType: widget.entityType,
            entityId: widget.entityId,
            fileName: file.name,
            contentType: _inferMime(file.name),
            bytes: bytes,
          );
      if (!mounted) return;
      ScaffoldMessenger.of(context).showSnackBar(
        SnackBar(
          backgroundColor: AppTheme.statusSuccess,
          content: Text('Uploaded ${file.name}'),
        ),
      );
      await _load();
    } catch (e) {
      if (!mounted) return;
      ScaffoldMessenger.of(context).showSnackBar(
        SnackBar(
          backgroundColor: AppTheme.statusError,
          content: Text('Upload failed: $e'),
        ),
      );
    } finally {
      if (mounted) setState(() => _uploading = false);
    }
  }

  Future<void> _download(AttachmentDto item) async {
    try {
      final bytes =
          await ref.read(attachmentRepositoryProvider).downloadBytes(item.id);
      if (!mounted) return;
      await saveExportedFile(
        bytes: bytes,
        fileName: item.fileName,
        mimeType: item.contentType,
        dialogTitle: 'Save Attachment',
      );
    } catch (e) {
      if (!mounted) return;
      ScaffoldMessenger.of(context).showSnackBar(
        SnackBar(
          backgroundColor: AppTheme.statusError,
          content: Text('Download failed: $e'),
        ),
      );
    }
  }

  Future<void> _delete(AttachmentDto item) async {
    try {
      await ref.read(attachmentRepositoryProvider).delete(item.id);
      if (!mounted) return;
      await _load();
    } catch (e) {
      if (!mounted) return;
      ScaffoldMessenger.of(context).showSnackBar(
        SnackBar(
          backgroundColor: AppTheme.statusError,
          content: Text('Delete failed: $e'),
        ),
      );
    }
  }

  @override
  Widget build(BuildContext context) {
    return AlertDialog(
      title: Row(
        children: [
          const Icon(Icons.attach_file, size: 20, color: AppTheme.primaryBlue),
          const SizedBox(width: 8),
          Expanded(
            child: Text(
              widget.title,
              overflow: TextOverflow.ellipsis,
            ),
          ),
        ],
      ),
      content: ConstrainedBox(
        constraints: const BoxConstraints(maxWidth: 560),
        child: SizedBox(
          width: double.maxFinite,
          child: Column(
          mainAxisSize: MainAxisSize.min,
          crossAxisAlignment: CrossAxisAlignment.stretch,
          children: [
            Row(
              mainAxisAlignment: MainAxisAlignment.spaceBetween,
              children: [
                const Expanded(
                  child: Text(
                    'Supported: PDF, PNG, JPG, WEBP (Max 10 MB)',
                    style:
                        TextStyle(fontSize: 12, color: AppTheme.textSecondary),
                  ),
                ),
                const SizedBox(width: 8),
                ElevatedButton.icon(
                  style: ElevatedButton.styleFrom(
                      minimumSize: const Size(130, 38)),
                  onPressed: _uploading ? null : _upload,
                  icon: _uploading
                      ? const SizedBox(
                          width: 14,
                          height: 14,
                          child: CircularProgressIndicator(
                              strokeWidth: 2, color: Colors.white),
                        )
                      : const Icon(Icons.upload_file, size: 16),
                  label: Text(_uploading ? 'Uploading...' : 'Upload File'),
                ),
              ],
            ),
            const SizedBox(height: 12),
            if (_loading)
              const Padding(
                padding: EdgeInsets.all(24),
                child: Center(child: CircularProgressIndicator(strokeWidth: 2)),
              )
            else if (_error != null)
              Padding(
                padding: const EdgeInsets.all(12),
                child: Text(
                  _error!,
                  style: const TextStyle(color: AppTheme.statusError),
                ),
              )
            else if (_items.isEmpty)
              Container(
                padding: const EdgeInsets.all(24),
                decoration: BoxDecoration(
                  color: AppTheme.bgPage,
                  borderRadius: BorderRadius.circular(8),
                  border: Border.all(color: AppTheme.borderColor),
                ),
                child: const Center(
                  child: Text(
                    'No attachments uploaded yet.',
                    style: TextStyle(color: AppTheme.textSecondary),
                  ),
                ),
              )
            else
              ConstrainedBox(
                constraints: const BoxConstraints(maxHeight: 280),
                child: SingleChildScrollView(
                  child: Column(
                    mainAxisSize: MainAxisSize.min,
                    children: [
                      for (int i = 0; i < _items.length; i++) ...[
                        if (i > 0) const Divider(height: 1),
                        ListTile(
                          dense: true,
                          leading: Icon(
                            _items[i].fileName.toLowerCase().endsWith('.pdf')
                                ? Icons.picture_as_pdf_outlined
                                : Icons.image_outlined,
                            color: AppTheme.primaryBlue,
                          ),
                          title: Text(
                            _items[i].fileName,
                            overflow: TextOverflow.ellipsis,
                            style: const TextStyle(fontWeight: FontWeight.w600),
                          ),
                          subtitle: Text(
                            '${_formatSize(_items[i].sizeBytes)} · ${_items[i].uploadedAtUtc.toLocal().toIso8601String().split('T').first} · ${_items[i].uploadedBy}',
                            style: const TextStyle(fontSize: 11.5),
                          ),
                          trailing: Row(
                            mainAxisSize: MainAxisSize.min,
                            children: [
                              IconButton(
                                tooltip: 'Download',
                                icon: const Icon(Icons.download_outlined,
                                    size: 18, color: AppTheme.primaryBlue),
                                onPressed: () => _download(_items[i]),
                              ),
                              IconButton(
                                tooltip: 'Delete',
                                icon: const Icon(Icons.delete_outline,
                                    size: 18, color: AppTheme.statusError),
                                onPressed: () => _delete(_items[i]),
                              ),
                            ],
                          ),
                        ),
                      ],
                    ],
                  ),
                ),
              ),
          ],
        ),
        ),
      ),
      actions: [
        TextButton(
          onPressed: () => Navigator.of(context).pop(),
          child: const Text('Close'),
        ),
      ],
    );
  }
}
