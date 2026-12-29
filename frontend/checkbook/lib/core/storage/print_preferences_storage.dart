import 'package:flutter/foundation.dart';
import 'package:flutter_secure_storage/flutter_secure_storage.dart';

class PrintPreferencesData {
  const PrintPreferencesData({
    this.lastFormat,
    this.defaultPrinter,
    this.lastOutputMode,
    this.lastCopies = 1,
    this.lastOrientation = 'portrait',
  });

  final String? lastFormat;
  final String? defaultPrinter;
  final String? lastOutputMode;
  final int lastCopies;
  final String lastOrientation;
}

class PrintPreferencesStorage {
  const PrintPreferencesStorage({FlutterSecureStorage? storage})
    : _storage = storage ?? const FlutterSecureStorage();

  static const keyLastFormat = 'checkbook_print_last_format';
  static const keyDefaultPrinter = 'checkbook_print_default_printer';
  static const keyLastOutputMode = 'checkbook_print_last_output_mode';
  static const keyLastCopies = 'checkbook_print_last_copies';
  static const keyLastOrientation = 'checkbook_print_last_orientation';

  final FlutterSecureStorage _storage;

  Future<PrintPreferencesData> load() async {
    String? lastFormat;
    String? defaultPrinter;
    String? lastOutputMode;
    int lastCopies = 1;
    String lastOrientation = 'portrait';

    try {
      lastFormat = await _storage.read(key: keyLastFormat);
      defaultPrinter = await _storage.read(key: keyDefaultPrinter);
      lastOutputMode = await _storage.read(key: keyLastOutputMode);
      final rawCopies = await _storage.read(key: keyLastCopies);
      final parsedCopies = int.tryParse(rawCopies ?? '');
      if (parsedCopies != null && parsedCopies >= 1 && parsedCopies <= 99) {
        lastCopies = parsedCopies;
      }
      final rawOrientation = await _storage.read(key: keyLastOrientation);
      if (rawOrientation == 'landscape' || rawOrientation == 'portrait') {
        lastOrientation = rawOrientation!;
      }
    } catch (e) {
      debugPrint('[CheckBook] PrintPreferencesStorage.load skipped: $e');
    }

    return PrintPreferencesData(
      lastFormat: lastFormat,
      defaultPrinter: defaultPrinter,
      lastOutputMode: lastOutputMode,
      lastCopies: lastCopies,
      lastOrientation: lastOrientation,
    );
  }

  Future<void> save({
    String? lastFormat,
    String? defaultPrinter,
    String? lastOutputMode,
    int? lastCopies,
    String? lastOrientation,
  }) async {
    try {
      if (lastFormat != null) {
        await _storage.write(key: keyLastFormat, value: lastFormat);
      }
      if (defaultPrinter != null) {
        await _storage.write(key: keyDefaultPrinter, value: defaultPrinter);
      }
      if (lastOutputMode != null) {
        await _storage.write(key: keyLastOutputMode, value: lastOutputMode);
      }
      if (lastCopies != null) {
        await _storage.write(
          key: keyLastCopies,
          value: lastCopies.clamp(1, 99).toString(),
        );
      }
      if (lastOrientation != null) {
        await _storage.write(key: keyLastOrientation, value: lastOrientation);
      }
    } catch (e) {
      debugPrint('[CheckBook] PrintPreferencesStorage.save skipped: $e');
    }
  }
}
