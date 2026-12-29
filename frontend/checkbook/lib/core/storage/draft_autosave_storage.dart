import 'dart:convert';
import 'package:flutter/foundation.dart';
import 'package:flutter_riverpod/flutter_riverpod.dart';
import 'package:flutter_secure_storage/flutter_secure_storage.dart';

@immutable
class DraftAutosaveEntry {
  const DraftAutosaveEntry({
    required this.savedAt,
    required this.payload,
  });

  final DateTime savedAt;
  final Map<String, dynamic> payload;
}

class DraftAutosaveStorage {
  const DraftAutosaveStorage({FlutterSecureStorage? storage})
      : _storage = storage ?? const FlutterSecureStorage();

  final FlutterSecureStorage _storage;

  static String buildKey({
    required int companyId,
    required int fyId,
    required String formKey,
  }) {
    return 'checkbook_draft_c${companyId}_fy${fyId}_$formKey';
  }

  Future<void> saveDraft({
    required int companyId,
    required int fyId,
    required String formKey,
    required Map<String, dynamic> payload,
  }) async {
    final key = buildKey(companyId: companyId, fyId: fyId, formKey: formKey);
    try {
      final encoded = jsonEncode({
        'savedAt': DateTime.now().toIso8601String(),
        'payload': payload,
      });
      await _storage.write(key: key, value: encoded);
    } catch (e) {
      debugPrint('[CheckBook] DraftAutosaveStorage.saveDraft($key) failed: $e');
    }
  }

  Future<DraftAutosaveEntry?> loadDraft({
    required int companyId,
    required int fyId,
    required String formKey,
  }) async {
    final key = buildKey(companyId: companyId, fyId: fyId, formKey: formKey);
    try {
      final raw = await _storage.read(key: key);
      if (raw == null || raw.isEmpty) return null;
      final decoded = jsonDecode(raw);
      if (decoded is! Map<String, dynamic>) return null;
      final savedAtRaw = decoded['savedAt']?.toString();
      final payloadRaw = decoded['payload'];
      if (savedAtRaw == null || payloadRaw is! Map) return null;
      final savedAt = DateTime.tryParse(savedAtRaw);
      if (savedAt == null) return null;
      return DraftAutosaveEntry(
        savedAt: savedAt,
        payload: Map<String, dynamic>.from(payloadRaw),
      );
    } catch (e) {
      debugPrint('[CheckBook] DraftAutosaveStorage.loadDraft($key) failed: $e');
      return null;
    }
  }

  Future<void> clearDraft({
    required int companyId,
    required int fyId,
    required String formKey,
  }) async {
    final key = buildKey(companyId: companyId, fyId: fyId, formKey: formKey);
    try {
      await _storage.delete(key: key);
    } catch (e) {
      debugPrint('[CheckBook] DraftAutosaveStorage.clearDraft($key) failed: $e');
    }
  }
}

final draftAutosaveStorageProvider = Provider<DraftAutosaveStorage>((ref) {
  return const DraftAutosaveStorage();
});
