import 'api_url_resolver.dart';

bool isAndroidEmulatorDevice() => false;

AppTargetPlatform resolveNativeOrDefaultPlatform() => currentAppTargetPlatform();
