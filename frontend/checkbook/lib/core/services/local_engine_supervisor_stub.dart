class LocalEngineSupervisor {
  LocalEngineSupervisor._();

  static final LocalEngineSupervisor instance = LocalEngineSupervisor._();

  static const String localApiBaseUrl = 'http://127.0.0.1:5062/api/';

  bool get hasBundledEngine => false;
  bool get isRunning => false;

  bool isLocalEngineUri(Uri uri) => false;

  Future<void> ensureStarted({void Function(String status)? onStatus}) async {}

  Future<bool> recoverIfNeeded() async => false;

  Future<void> shutdown() async {}
}