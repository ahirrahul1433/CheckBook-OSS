import 'package:flutter_riverpod/flutter_riverpod.dart';

class SessionExpiredSignal extends Notifier<int> {
  @override
  int build() => 0;

  void notifyExpired() => state++;
}

final sessionExpiredSignalProvider =
    NotifierProvider<SessionExpiredSignal, int>(SessionExpiredSignal.new);
