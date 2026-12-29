import 'package:flutter_riverpod/flutter_riverpod.dart';
import 'package:flutter_secure_storage/flutter_secure_storage.dart';
import 'package:material_ui/material_ui.dart';

enum AppLanguage { en, gu }

@immutable
class UiPreferences {
  const UiPreferences({
    this.themeMode = ThemeMode.light,
    this.isCompactDensity = false,
    this.language = AppLanguage.en,
  });

  final ThemeMode themeMode;
  final bool isCompactDensity;
  final AppLanguage language;

  bool get isDarkMode => themeMode == ThemeMode.dark;

  UiPreferences copyWith({
    ThemeMode? themeMode,
    bool? isCompactDensity,
    AppLanguage? language,
  }) {
    return UiPreferences(
      themeMode: themeMode ?? this.themeMode,
      isCompactDensity: isCompactDensity ?? this.isCompactDensity,
      language: language ?? this.language,
    );
  }

  @override
  bool operator ==(Object other) {
    if (identical(this, other)) return true;
    return other is UiPreferences &&
        other.themeMode == themeMode &&
        other.isCompactDensity == isCompactDensity &&
        other.language == language;
  }

  @override
  int get hashCode => Object.hash(themeMode, isCompactDensity, language);
}

class UiPreferencesStorage {
  const UiPreferencesStorage({FlutterSecureStorage? storage})
      : _storage = storage ?? const FlutterSecureStorage();

  static const _themeModeKey = 'checkbook_ui_theme_mode';
  static const _compactDensityKey = 'checkbook_ui_compact_density';
  static const _languageKey = 'checkbook_app_language';

  final FlutterSecureStorage _storage;

  Future<UiPreferences> load() async {
    var themeMode = ThemeMode.light;
    var isCompactDensity = false;
    var language = AppLanguage.en;

    try {
      final rawTheme = await _storage.read(key: _themeModeKey);
      if (rawTheme != null) {
        themeMode = _parseThemeMode(rawTheme);
      }
    } catch (e) {
      debugPrint('[CheckBook] UiPreferencesStorage.load(themeMode) failed: $e');
    }

    try {
      final rawCompact = await _storage.read(key: _compactDensityKey);
      if (rawCompact != null) {
        isCompactDensity = rawCompact == 'true';
      }
    } catch (e) {
      debugPrint('[CheckBook] UiPreferencesStorage.load(compact) failed: $e');
    }

    try {
      final rawLang = await _storage.read(key: _languageKey);
      if (rawLang != null) {
        language = _parseLanguage(rawLang);
      }
    } catch (e) {
      debugPrint('[CheckBook] UiPreferencesStorage.load(language) failed: $e');
    }

    return UiPreferences(
      themeMode: themeMode,
      isCompactDensity: isCompactDensity,
      language: language,
    );
  }

  Future<void> saveThemeMode(ThemeMode mode) async {
    try {
      await _storage.write(key: _themeModeKey, value: mode.name);
    } catch (e) {
      debugPrint('[CheckBook] UiPreferencesStorage.saveThemeMode failed: $e');
    }
  }

  Future<void> saveCompactDensity(bool value) async {
    try {
      await _storage.write(
        key: _compactDensityKey,
        value: value.toString(),
      );
    } catch (e) {
      debugPrint('[CheckBook] UiPreferencesStorage.saveCompactDensity failed: $e');
    }
  }

  Future<void> saveLanguage(AppLanguage lang) async {
    try {
      await _storage.write(
        key: _languageKey,
        value: lang.name,
      );
    } catch (e) {
      debugPrint('[CheckBook] UiPreferencesStorage.saveLanguage failed: $e');
    }
  }

  static ThemeMode _parseThemeMode(String raw) {
    return switch (raw.trim().toLowerCase()) {
      'dark' => ThemeMode.dark,
      'system' => ThemeMode.system,
      _ => ThemeMode.light,
    };
  }

  static AppLanguage _parseLanguage(String raw) {
    return switch (raw.trim().toLowerCase()) {
      'gu' => AppLanguage.gu,
      _ => AppLanguage.en,
    };
  }
}

final uiPreferencesStorageProvider = Provider<UiPreferencesStorage>((ref) {
  return const UiPreferencesStorage();
});

class UiPreferencesNotifier extends Notifier<UiPreferences> {
  @override
  UiPreferences build() {
    Future.microtask(_load);
    return const UiPreferences();
  }

  Future<void> _load() async {
    final stored = await ref.read(uiPreferencesStorageProvider).load();
    if (ref.mounted && state != stored) {
      state = stored;
    }
  }

  Future<void> setThemeMode(ThemeMode mode) async {
    state = state.copyWith(themeMode: mode);
    await ref.read(uiPreferencesStorageProvider).saveThemeMode(mode);
  }

  Future<void> toggleDarkMode() async {
    final next =
        state.themeMode == ThemeMode.dark ? ThemeMode.light : ThemeMode.dark;
    await setThemeMode(next);
  }

  Future<void> setCompactDensity(bool value) async {
    state = state.copyWith(isCompactDensity: value);
    await ref.read(uiPreferencesStorageProvider).saveCompactDensity(value);
  }

  Future<void> toggleCompactDensity() async {
    await setCompactDensity(!state.isCompactDensity);
  }

  Future<void> setLanguage(AppLanguage lang) async {
    state = state.copyWith(language: lang);
    await ref.read(uiPreferencesStorageProvider).saveLanguage(lang);
  }

  Future<void> toggleLanguage() async {
    final next =
        state.language == AppLanguage.en ? AppLanguage.gu : AppLanguage.en;
    await setLanguage(next);
  }
}

final uiPreferencesProvider =
    NotifierProvider<UiPreferencesNotifier, UiPreferences>(
  UiPreferencesNotifier.new,
);
