import 'dart:io';
import 'api_url_resolver.dart';

bool isAndroidEmulatorDevice() {
  if (!Platform.isAndroid) return false;
  try {
    if (Platform.environment.containsKey('ANDROID_EMULATOR')) {
      return true;
    }
    return File('/dev/qemu_pipe').existsSync() ||
        File('/dev/goldfish_pipe').existsSync() ||
        File('/system/lib/libc_malloc_debug_qemu.so').existsSync();
  } catch (_) {
    return false;
  }
}

AppTargetPlatform resolveNativeOrDefaultPlatform() {
  if (Platform.isAndroid) return AppTargetPlatform.android;
  if (Platform.isWindows) return AppTargetPlatform.windows;
  if (Platform.isMacOS) return AppTargetPlatform.macos;
  if (Platform.isLinux) return AppTargetPlatform.linux;
  if (Platform.isIOS) return AppTargetPlatform.ios;
  return currentAppTargetPlatform();
}
