import 'dart:typed_data';
import 'package:file_picker/file_picker.dart';

/// Saves binary export data via native Save As dialog on desktop or browser
/// download on Web. Returns the saved [Uri] when saved, or `null` if cancelled.
Future<Uri?> saveExportedFile({
  required List<int> bytes,
  required String fileName,
  required String mimeType,
  String? dialogTitle,
}) {
  return FilePicker.saveFile(
    fileName: fileName,
    bytes: Uint8List.fromList(bytes),
    mimeType: mimeType,
    dialogTitle: dialogTitle ?? 'Save $fileName',
  );
}
