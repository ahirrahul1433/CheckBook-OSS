import 'package:flutter/foundation.dart';
import 'package:flutter_riverpod/flutter_riverpod.dart';
import 'package:flutter_secure_storage/flutter_secure_storage.dart';

@immutable
class BillingPreferences {
  const BillingPreferences({
    this.defaultIsGstBill = true,
    this.showInvoiceGstToggle = false,
    this.showBatchExpiryInInvoice = false,
  });

  final bool defaultIsGstBill;
  final bool showInvoiceGstToggle;
  final bool showBatchExpiryInInvoice;

  BillingPreferences copyWith({
    bool? defaultIsGstBill,
    bool? showInvoiceGstToggle,
    bool? showBatchExpiryInInvoice,
  }) {
    return BillingPreferences(
      defaultIsGstBill: defaultIsGstBill ?? this.defaultIsGstBill,
      showInvoiceGstToggle: showInvoiceGstToggle ?? this.showInvoiceGstToggle,
      showBatchExpiryInInvoice:
          showBatchExpiryInInvoice ?? this.showBatchExpiryInInvoice,
    );
  }

  @override
  bool operator ==(Object other) {
    if (identical(this, other)) return true;
    return other is BillingPreferences &&
        other.defaultIsGstBill == defaultIsGstBill &&
        other.showInvoiceGstToggle == showInvoiceGstToggle &&
        other.showBatchExpiryInInvoice == showBatchExpiryInInvoice;
  }

  @override
  int get hashCode => Object.hash(
    defaultIsGstBill,
    showInvoiceGstToggle,
    showBatchExpiryInInvoice,
  );
}

class BillingPreferencesStorage {
  const BillingPreferencesStorage({FlutterSecureStorage? storage})
    : _storage = storage ?? const FlutterSecureStorage();

  static const _defaultGstKey = 'checkbook_default_is_gst_bill';
  static const _showToggleKey = 'checkbook_show_invoice_gst_toggle';
  static const _showBatchExpiryKey = 'checkbook_show_batch_expiry_invoice';

  final FlutterSecureStorage _storage;

  Future<BillingPreferences> load() async {
    var defaultIsGstBill = true;
    var showInvoiceGstToggle = false;
    var showBatchExpiryInInvoice = false;
    try {
      final rawDefault = await _storage.read(key: _defaultGstKey);
      if (rawDefault != null) {
        defaultIsGstBill = rawDefault != 'false';
      }
    } catch (e) {
      debugPrint(
        '[CheckBook] BillingPreferencesStorage.load(defaultGst) failed: $e',
      );
    }
    try {
      final rawShow = await _storage.read(key: _showToggleKey);
      if (rawShow != null) {
        showInvoiceGstToggle = rawShow == 'true';
      }
    } catch (e) {
      debugPrint(
        '[CheckBook] BillingPreferencesStorage.load(showToggle) failed: $e',
      );
    }
    try {
      showBatchExpiryInInvoice =
          await _storage.read(key: _showBatchExpiryKey) == 'true';
    } catch (e) {
      debugPrint(
        '[CheckBook] BillingPreferencesStorage.load(batchExpiry) failed: $e',
      );
    }
    return BillingPreferences(
      defaultIsGstBill: defaultIsGstBill,
      showInvoiceGstToggle: showInvoiceGstToggle,
      showBatchExpiryInInvoice: showBatchExpiryInInvoice,
    );
  }

  Future<void> saveDefaultIsGstBill(bool value) async {
    try {
      await _storage.write(key: _defaultGstKey, value: value.toString());
    } catch (e) {
      debugPrint(
        '[CheckBook] BillingPreferencesStorage.saveDefaultIsGstBill failed: $e',
      );
    }
  }

  Future<void> saveShowInvoiceGstToggle(bool value) async {
    try {
      await _storage.write(key: _showToggleKey, value: value.toString());
    } catch (e) {
      debugPrint(
        '[CheckBook] BillingPreferencesStorage.saveShowInvoiceGstToggle failed: $e',
      );
    }
  }

  Future<void> saveShowBatchExpiryInInvoice(bool value) async {
    try {
      await _storage.write(key: _showBatchExpiryKey, value: value.toString());
    } catch (e) {
      debugPrint(
        '[CheckBook] BillingPreferencesStorage.saveShowBatchExpiryInInvoice failed: $e',
      );
    }
  }
}

final billingPreferencesStorageProvider = Provider<BillingPreferencesStorage>((
  ref,
) {
  return const BillingPreferencesStorage();
});

class BillingPreferencesNotifier extends Notifier<BillingPreferences> {
  @override
  BillingPreferences build() {
    Future.microtask(_load);
    return const BillingPreferences();
  }

  Future<void> _load() async {
    final stored = await ref.read(billingPreferencesStorageProvider).load();
    if (ref.mounted && state != stored) {
      state = stored;
    }
  }

  Future<void> setDefaultIsGstBill(bool value) async {
    state = state.copyWith(defaultIsGstBill: value);
    await ref
        .read(billingPreferencesStorageProvider)
        .saveDefaultIsGstBill(value);
  }

  Future<void> setShowInvoiceGstToggle(bool value) async {
    state = state.copyWith(showInvoiceGstToggle: value);
    await ref
        .read(billingPreferencesStorageProvider)
        .saveShowInvoiceGstToggle(value);
  }

  Future<void> setShowBatchExpiryInInvoice(bool value) async {
    state = state.copyWith(showBatchExpiryInInvoice: value);
    await ref
        .read(billingPreferencesStorageProvider)
        .saveShowBatchExpiryInInvoice(value);
  }
}

final billingPreferencesProvider =
    NotifierProvider<BillingPreferencesNotifier, BillingPreferences>(
      BillingPreferencesNotifier.new,
    );
