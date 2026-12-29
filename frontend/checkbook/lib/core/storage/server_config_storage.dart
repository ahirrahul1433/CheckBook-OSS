import 'package:flutter_riverpod/flutter_riverpod.dart';
import 'package:flutter_secure_storage/flutter_secure_storage.dart';

final serverConfigStorageProvider = Provider<ServerConfigStorage>(
  (ref) => ServerConfigStorage(),
);

/// Persists the user-configured central API base URL across app restarts
/// without altering the credential-only SecureStorage interface.
class ServerConfigStorage {
  final FlutterSecureStorage _storage;
  static const String _serverUrlKey = 'api_server_base_url';

  ServerConfigStorage({FlutterSecureStorage? storage})
      : _storage = storage ?? const FlutterSecureStorage();

  Future<String?> getServerUrl() async {
    try {
      return await _storage.read(key: _serverUrlKey);
    } catch (_) {
      return null;
    }
  }

  Future<void> saveServerUrl(String url) async {
    await _storage.write(key: _serverUrlKey, value: url);
  }

  Future<void> clearServerUrl() async {
    try {
      await _storage.delete(key: _serverUrlKey);
    } catch (_) {
      // Ignore missing platform plugin in headless widget tests
    }
  }
}
