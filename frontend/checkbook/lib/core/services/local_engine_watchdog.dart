import 'dart:async';

/// Coordinates health monitoring, unexpected-exit detection, and bounded
/// exponential-backoff auto-restart for the local embedded API engine.
class LocalEngineWatchdog {
  LocalEngineWatchdog({
    required this._healthCheck,
    required this._restartEngine,
    this._isProcessAlive,
    this.probeInterval = const Duration(seconds: 15),
    this.initialBackoff = const Duration(seconds: 1),
    this.maxBackoff = const Duration(seconds: 30),
    this.failuresBeforeRestart = 2,
    this.maxRecoveryAttempts = 5,
    Future<void> Function(Duration)? delay,
    this._log,
  }) : _delay = delay ?? Future<void>.delayed;

  final Future<bool> Function() _healthCheck;
  final Future<bool> Function() _restartEngine;
  final bool Function()? _isProcessAlive;
  final Duration probeInterval;
  final Duration initialBackoff;
  final Duration maxBackoff;
  final int failuresBeforeRestart;
  final int maxRecoveryAttempts;
  final Future<void> Function(Duration) _delay;
  final void Function(String message)? _log;

  Timer? _timer;
  bool _running = false;
  bool _probeInFlight = false;
  Future<bool>? _recoveryInFlight;
  int _consecutiveHealthFailures = 0;
  int _consecutiveRestartFailures = 0;

  bool get isWatching => _running;
  int get consecutiveHealthFailures => _consecutiveHealthFailures;
  int get consecutiveRestartFailures => _consecutiveRestartFailures;

  void start() {
    if (_running) return;
    _running = true;
    _consecutiveHealthFailures = 0;
    _consecutiveRestartFailures = 0;
    _timer?.cancel();
    _timer = Timer.periodic(probeInterval, (_) {
      unawaited(runProbeOnce());
    });
  }

  void stop() {
    _running = false;
    _timer?.cancel();
    _timer = null;
    _consecutiveHealthFailures = 0;
  }

  /// Computes bounded exponential backoff for retry attempt [failureCount] (1-based).
  Duration computeBackoff(int failureCount) {
    if (failureCount <= 1) return initialBackoff;
    final shift = (failureCount - 1).clamp(0, 10);
    final rawMs = initialBackoff.inMilliseconds * (1 << shift);
    final cappedMs = rawMs.clamp(
      initialBackoff.inMilliseconds,
      maxBackoff.inMilliseconds,
    );
    return Duration(milliseconds: cappedMs);
  }

  /// Called when the supervised backend process exits unexpectedly.
  void notifyProcessExited(int exitCode) {
    if (!_running) return;
    _log?.call(
      'LocalEngineWatchdog: backend process exited unexpectedly (code $exitCode); scheduling recovery.',
    );
    _consecutiveHealthFailures = failuresBeforeRestart;
    unawaited(recoverIfNeeded());
  }

  /// Runs a single health check cycle (also exposed for deterministic unit tests).
  Future<void> runProbeOnce() async {
    if (!_running || _probeInFlight || _recoveryInFlight != null) return;
    _probeInFlight = true;
    try {
      final alive = _isProcessAlive?.call() ?? true;
      if (!alive) {
        _consecutiveHealthFailures = failuresBeforeRestart;
        await recoverIfNeeded();
        return;
      }

      final healthy = await _healthCheck();
      if (healthy) {
        _consecutiveHealthFailures = 0;
        _consecutiveRestartFailures = 0;
        return;
      }

      _consecutiveHealthFailures++;
      if (_consecutiveHealthFailures >= failuresBeforeRestart) {
        _log?.call(
          'LocalEngineWatchdog: $_consecutiveHealthFailures consecutive health failures; triggering recovery.',
        );
        await recoverIfNeeded();
      }
    } finally {
      _probeInFlight = false;
    }
  }

  /// Ensures the local backend is healthy, coalescing concurrent callers into
  /// a single bounded-backoff restart attempt.
  Future<bool> recoverIfNeeded() {
    final existing = _recoveryInFlight;
    if (existing != null) {
      return existing;
    }
    final future = _recoverInternal();
    _recoveryInFlight = future;
    return future.whenComplete(() {
      if (identical(_recoveryInFlight, future)) {
        _recoveryInFlight = null;
      }
    });
  }

  Future<bool> _recoverInternal() async {
    if (!_running) {
      return false;
    }

    // Fast path: check if the process is alive and already healthy before restarting.
    final alive = _isProcessAlive?.call() ?? true;
    if (alive && await _healthCheck()) {
      _consecutiveHealthFailures = 0;
      _consecutiveRestartFailures = 0;
      return true;
    }

    if (_consecutiveRestartFailures >= maxRecoveryAttempts) {
      _log?.call(
        'LocalEngineWatchdog: reached max recovery attempts ($maxRecoveryAttempts); waiting for manual/next cycle.',
      );
      return false;
    }

    if (_consecutiveRestartFailures > 0) {
      final wait = computeBackoff(_consecutiveRestartFailures);
      _log?.call(
        'LocalEngineWatchdog: backing off ${wait.inMilliseconds}ms before restart attempt.',
      );
      await _delay(wait);
      if (!_running) return false;
    }

    try {
      final restarted = await _restartEngine();
      if (restarted) {
        _consecutiveHealthFailures = 0;
        _consecutiveRestartFailures = 0;
        return true;
      }
    } catch (e) {
      _log?.call('LocalEngineWatchdog: restart attempt failed: $e');
    }

    _consecutiveRestartFailures++;
    return false;
  }
}
