import 'package:checkbook/core/auth/session_signal.dart';
import 'package:flutter_riverpod/flutter_riverpod.dart';
import 'package:flutter_test/flutter_test.dart';

void main() {
  test('SessionExpiredSignal increments cleanly via ProviderContainer', () {
    final container = ProviderContainer();
    addTearDown(container.dispose);

    final events = <int>[];
    container.listen<int>(
      sessionExpiredSignalProvider,
      (_, next) => events.add(next),
      fireImmediately: true,
    );

    expect(container.read(sessionExpiredSignalProvider), 0);
    container.read(sessionExpiredSignalProvider.notifier).notifyExpired();
    expect(container.read(sessionExpiredSignalProvider), 1);
    container.read(sessionExpiredSignalProvider.notifier).notifyExpired();
    expect(container.read(sessionExpiredSignalProvider), 2);
    expect(events, [0, 1, 2]);
  });
}
