import 'dart:convert';
import 'dart:typed_data';

import 'package:flutter/foundation.dart' show kIsWeb;
import 'package:material_ui/material_ui.dart';

import '../../app/theme/theme.dart';
import 'file_save.dart';
import 'list_pdf_helper.dart';

typedef ExportSaveCallback = Future<Uri?> Function({
  required List<int> bytes,
  required String fileName,
  required String mimeType,
  String? dialogTitle,
});

/// Structured dataset for universal PDF, Excel (.xls), and Word (.doc) export.
class TabularExportData {
  const TabularExportData({
    required this.fileBaseName,
    required this.title,
    this.companyName,
    this.subtitle,
    required this.headers,
    required this.rows,
    this.footerRow,
    this.numericColumns,
  });

  final String fileBaseName;
  final String title;
  final String? companyName;
  final String? subtitle;
  final List<String> headers;
  final List<List<String>> rows;
  final List<String>? footerRow;
  final List<bool>? numericColumns;
}

enum _ReportExportAction { pdf, excel, word }

/// Pure Dart helper generating PDF, Excel (.xls), and Word (.doc) exports
/// with company header, subtitle/date range, and bold Grand Total footer row.
class TabularExportHelper {
  const TabularExportHelper._();

  static String escapeHtml(String input) {
    return input
        .replaceAll('&', '&amp;')
        .replaceAll('<', '&lt;')
        .replaceAll('>', '&gt;')
        .replaceAll('"', '&quot;')
        .replaceAll("'", '&#39;');
  }

  static String sanitizeFileBaseName(String raw) {
    final cleaned = raw
        .trim()
        .replaceAll(RegExp(r'[^a-zA-Z0-9_\-]+'), '_')
        .replaceAll(RegExp(r'_+'), '_')
        .replaceAll(RegExp(r'^_|_$'), '');
    return cleaned.isEmpty ? 'Report' : cleaned;
  }

  static List<String> _padRow(List<String> row, int length) {
    if (row.length == length) return row;
    if (row.length > length) return row.sublist(0, length);
    return [...row, ...List<String>.filled(length - row.length, '')];
  }

  static String _alignStyle(int colIdx, List<bool>? numericColumns) {
    if (numericColumns != null &&
        colIdx < numericColumns.length &&
        numericColumns[colIdx]) {
      return 'text-align:right;';
    }
    return 'text-align:left;';
  }

  /// Encodes HTML into UTF-8 bytes with BOM so Excel & Word detect UTF-8 cleanly.
  static Uint8List encodeUtf8WithBom(String html) {
    final body = utf8.encode(html);
    return Uint8List.fromList(<int>[0xEF, 0xBB, 0xBF, ...body]);
  }

  /// Generates clean UTF-8 Excel-compatible HTML/Spreadsheet table (.xls).
  static String buildExcelHtml({
    required String title,
    String? companyName,
    String? subtitle,
    required List<String> headers,
    required List<List<String>> rows,
    List<String>? footerRow,
    List<bool>? numericColumns,
  }) {
    final colCount = headers.length;
    final buf = StringBuffer()
      ..writeln('<!DOCTYPE html>')
      ..writeln(
        '<html xmlns:o="urn:schemas-microsoft-com:office:office" '
        'xmlns:x="urn:schemas-microsoft-com:office:excel" '
        'xmlns="http://www.w3.org/TR/REC-html40">',
      )
      ..writeln('<head>')
      ..writeln('<meta charset="utf-8" />')
      ..writeln(
        '<meta http-equiv="Content-Type" content="text/html; charset=utf-8" />',
      )
      ..writeln('<title>${escapeHtml(title)}</title>')
      ..writeln('<style>')
      ..writeln(
        'body{font-family:Calibri,Arial,sans-serif;font-size:11pt;color:#0f172a;}',
      )
      ..writeln(
        'table{border-collapse:collapse;width:100%;margin-top:8px;}',
      )
      ..writeln(
        'th{background:#1e3a8a;color:#ffffff;font-weight:700;border:1px solid #1e3a8a;padding:6px 8px;}',
      )
      ..writeln(
        'td{border:1px solid #cbd5e1;padding:5px 8px;}',
      )
      ..writeln('tr.odd td{background:#f8fafc;}')
      ..writeln(
        'tfoot td{background:#e2e8f0;font-weight:700;border-top:2px solid #1e3a8a;color:#0f172a;}',
      )
      ..writeln('</style>')
      ..writeln('</head>')
      ..writeln('<body>');

    if (companyName != null && companyName.trim().isNotEmpty) {
      buf.writeln(
        '<div style="font-size:13pt;font-weight:700;color:#1e3a8a;">'
        '${escapeHtml(companyName.trim())}</div>',
      );
    }
    buf.writeln(
      '<div style="font-size:12pt;font-weight:700;margin-top:2px;">'
      '${escapeHtml(title)}</div>',
    );
    if (subtitle != null && subtitle.trim().isNotEmpty) {
      buf.writeln(
        '<div style="font-size:10pt;color:#475569;margin-bottom:6px;">'
        '${escapeHtml(subtitle.trim())}</div>',
      );
    }

    buf.writeln('<table>');
    buf.writeln('<thead><tr>');
    for (var c = 0; c < colCount; c++) {
      buf.writeln(
        '<th style="${_alignStyle(c, numericColumns)}">${escapeHtml(headers[c])}</th>',
      );
    }
    buf.writeln('</tr></thead>');

    buf.writeln('<tbody>');
    for (var rIdx = 0; rIdx < rows.length; rIdx++) {
      final padded = _padRow(rows[rIdx], colCount);
      buf.writeln(rIdx.isOdd ? '<tr class="odd">' : '<tr>');
      for (var c = 0; c < colCount; c++) {
        buf.writeln(
          '<td style="${_alignStyle(c, numericColumns)}">${escapeHtml(padded[c])}</td>',
        );
      }
      buf.writeln('</tr>');
    }
    buf.writeln('</tbody>');

    if (footerRow != null && footerRow.isNotEmpty) {
      final paddedFooter = _padRow(footerRow, colCount);
      buf.writeln('<tfoot><tr>');
      for (var c = 0; c < colCount; c++) {
        buf.writeln(
          '<td style="${_alignStyle(c, numericColumns)}">'
          '${escapeHtml(paddedFooter[c])}</td>',
        );
      }
      buf.writeln('</tr></tfoot>');
    }

    buf
      ..writeln('</table>')
      ..writeln('</body>')
      ..writeln('</html>');
    return buf.toString();
  }

  /// Generates clean Microsoft Word-compatible HTML document (.doc).
  static String buildWordHtml({
    required String title,
    String? companyName,
    String? subtitle,
    required List<String> headers,
    required List<List<String>> rows,
    List<String>? footerRow,
    List<bool>? numericColumns,
  }) {
    final colCount = headers.length;
    final buf = StringBuffer()
      ..writeln('<!DOCTYPE html>')
      ..writeln(
        '<html xmlns:o="urn:schemas-microsoft-com:office:office" '
        'xmlns:w="urn:schemas-microsoft-com:office:word" '
        'xmlns="http://www.w3.org/TR/REC-html40">',
      )
      ..writeln('<head>')
      ..writeln('<meta charset="utf-8" />')
      ..writeln(
        '<meta http-equiv="Content-Type" content="text/html; charset=utf-8" />',
      )
      ..writeln('<title>${escapeHtml(title)}</title>')
      ..writeln('<style>')
      ..writeln('@page{size:A4;margin:14mm;}')
      ..writeln(
        'body{font-family:"Segoe UI",Arial,sans-serif;font-size:10pt;color:#0f172a;}',
      )
      ..writeln(
        '.header{border-bottom:2px solid #1e3a8a;padding-bottom:6px;margin-bottom:10px;}',
      )
      ..writeln(
        '.company{font-size:12pt;font-weight:700;color:#1e3a8a;}',
      )
      ..writeln(
        '.title{font-size:14pt;font-weight:700;margin-top:2px;}',
      )
      ..writeln(
        '.subtitle{font-size:9.5pt;color:#475569;margin-top:2px;}',
      )
      ..writeln(
        'table{border-collapse:collapse;width:100%;margin-top:6px;}',
      )
      ..writeln(
        'th{background:#1e3a8a;color:#ffffff;font-weight:700;border:1px solid #1e3a8a;padding:6px 8px;font-size:9.5pt;}',
      )
      ..writeln(
        'td{border:1px solid #94a3b8;padding:5px 8px;font-size:9.5pt;}',
      )
      ..writeln('tr.odd td{background:#f8fafc;}')
      ..writeln(
        'tfoot td{background:#e2e8f0;font-weight:700;border-top:2px solid #1e3a8a;font-size:10pt;}',
      )
      ..writeln('</style>')
      ..writeln('</head>')
      ..writeln('<body>')
      ..writeln('<div class="header">');

    if (companyName != null && companyName.trim().isNotEmpty) {
      buf.writeln(
        '<div class="company">${escapeHtml(companyName.trim())}</div>',
      );
    }
    buf.writeln('<div class="title">${escapeHtml(title)}</div>');
    if (subtitle != null && subtitle.trim().isNotEmpty) {
      buf.writeln(
        '<div class="subtitle">${escapeHtml(subtitle.trim())}</div>',
      );
    }
    buf.writeln('</div>');

    buf.writeln('<table>');
    buf.writeln('<thead><tr>');
    for (var c = 0; c < colCount; c++) {
      buf.writeln(
        '<th style="${_alignStyle(c, numericColumns)}">${escapeHtml(headers[c])}</th>',
      );
    }
    buf.writeln('</tr></thead>');

    buf.writeln('<tbody>');
    for (var rIdx = 0; rIdx < rows.length; rIdx++) {
      final padded = _padRow(rows[rIdx], colCount);
      buf.writeln(rIdx.isOdd ? '<tr class="odd">' : '<tr>');
      for (var c = 0; c < colCount; c++) {
        buf.writeln(
          '<td style="${_alignStyle(c, numericColumns)}">${escapeHtml(padded[c])}</td>',
        );
      }
      buf.writeln('</tr>');
    }
    buf.writeln('</tbody>');

    if (footerRow != null && footerRow.isNotEmpty) {
      final paddedFooter = _padRow(footerRow, colCount);
      buf.writeln('<tfoot><tr>');
      for (var c = 0; c < colCount; c++) {
        buf.writeln(
          '<td style="${_alignStyle(c, numericColumns)}">'
          '${escapeHtml(paddedFooter[c])}</td>',
        );
      }
      buf.writeln('</tr></tfoot>');
    }

    buf
      ..writeln('</table>')
      ..writeln('</body>')
      ..writeln('</html>');
    return buf.toString();
  }

  static Future<void> printPdf(TabularExportData data) {
    final base = sanitizeFileBaseName(data.fileBaseName);
    return printSummaryTablePdf(
      fileName: '$base.pdf',
      title: data.title,
      companyName: data.companyName,
      subtitle: data.subtitle,
      headers: data.headers,
      rows: data.rows,
      footerRow: data.footerRow,
      numericColumns: data.numericColumns,
    );
  }

  static Future<void> exportExcel(
    BuildContext context,
    TabularExportData data, {
    ExportSaveCallback? saveFile,
  }) async {
    final base = sanitizeFileBaseName(data.fileBaseName);
    final fileName = '$base.xls';
    final html = buildExcelHtml(
      title: data.title,
      companyName: data.companyName,
      subtitle: data.subtitle,
      headers: data.headers,
      rows: data.rows,
      footerRow: data.footerRow,
      numericColumns: data.numericColumns,
    );
    final bytes = encodeUtf8WithBom(html);
    final saver = saveFile ?? saveExportedFile;
    final savedUri = await saver(
      bytes: bytes,
      fileName: fileName,
      mimeType: 'application/vnd.ms-excel',
      dialogTitle: 'Export Excel ($fileName)',
    );
    if (!context.mounted) return;
    _showExportFeedback(context, fileName: fileName, savedUri: savedUri);
  }

  static Future<void> exportWord(
    BuildContext context,
    TabularExportData data, {
    ExportSaveCallback? saveFile,
  }) async {
    final base = sanitizeFileBaseName(data.fileBaseName);
    final fileName = '$base.doc';
    final html = buildWordHtml(
      title: data.title,
      companyName: data.companyName,
      subtitle: data.subtitle,
      headers: data.headers,
      rows: data.rows,
      footerRow: data.footerRow,
      numericColumns: data.numericColumns,
    );
    final bytes = encodeUtf8WithBom(html);
    final saver = saveFile ?? saveExportedFile;
    final savedUri = await saver(
      bytes: bytes,
      fileName: fileName,
      mimeType: 'application/msword',
      dialogTitle: 'Export Word ($fileName)',
    );
    if (!context.mounted) return;
    _showExportFeedback(context, fileName: fileName, savedUri: savedUri);
  }

  static void _showExportFeedback(
    BuildContext context, {
    required String fileName,
    required Uri? savedUri,
  }) {
    final messenger = ScaffoldMessenger.maybeOf(context);
    if (messenger == null) return;
    if (savedUri != null || kIsWeb) {
      messenger.showSnackBar(
        SnackBar(
          backgroundColor: AppTheme.statusSuccess,
          content: Text('Exported $fileName'),
        ),
      );
    } else {
      messenger.showSnackBar(
        const SnackBar(content: Text('Export cancelled.')),
      );
    }
  }
}

/// Compact single-button dropdown menu (`Print / Export`) offering
/// Print / PDF, Export Excel (.xls), and Export Word (.doc).
class ReportExportMenu extends StatelessWidget {
  const ReportExportMenu({
    super.key,
    this.data,
    this.dataBuilder,
    this.onBuildData,
    this.onCustomPrintPdf,
    this.enabled = true,
    this.label = 'Print / Export',
  }) : assert(
         data != null || dataBuilder != null || onBuildData != null,
         'Either data, dataBuilder, or onBuildData must be provided.',
       );

  final TabularExportData? data;
  final TabularExportData Function()? dataBuilder;
  final TabularExportData Function()? onBuildData;
  final Future<void> Function()? onCustomPrintPdf;
  final bool enabled;
  final String label;

  TabularExportData _resolveData() =>
      (dataBuilder ?? onBuildData)?.call() ?? data!;

  @override
  Widget build(BuildContext context) {
    final theme = Theme.of(context);
    final isDark = theme.brightness == Brightness.dark;
    final borderColor = isDark
        ? AppTheme.darkBorder
        : theme.colorScheme.outlineVariant.withValues(alpha: 0.9);
    final fgColor = enabled
        ? theme.colorScheme.onSurface
        : theme.colorScheme.onSurfaceVariant.withValues(alpha: 0.45);

    return PopupMenuButton<_ReportExportAction>(
      enabled: enabled,
      tooltip: 'Print PDF, Export Excel (.xls), or Export Word (.doc)',
      onSelected: (action) async {
        try {
          final resolved = _resolveData();
          switch (action) {
            case _ReportExportAction.pdf:
              if (onCustomPrintPdf != null) {
                await onCustomPrintPdf!();
              } else {
                await TabularExportHelper.printPdf(resolved);
              }
              break;
            case _ReportExportAction.excel:
              await TabularExportHelper.exportExcel(context, resolved);
              break;
            case _ReportExportAction.word:
              await TabularExportHelper.exportWord(context, resolved);
              break;
          }
        } catch (e) {
          if (context.mounted) {
            ScaffoldMessenger.maybeOf(context)?.showSnackBar(
              SnackBar(
                backgroundColor: AppTheme.statusError,
                content: Text('Export failed: $e'),
              ),
            );
          }
        }
      },
      itemBuilder: (ctx) => const [
        PopupMenuItem(
          value: _ReportExportAction.pdf,
          child: Row(
            mainAxisSize: MainAxisSize.min,
            children: [
              Icon(Icons.print_outlined, size: 17),
              SizedBox(width: 8),
              Text('Print / PDF'),
            ],
          ),
        ),
        PopupMenuItem(
          value: _ReportExportAction.excel,
          child: Row(
            mainAxisSize: MainAxisSize.min,
            children: [
              Icon(Icons.table_chart_outlined, size: 17),
              SizedBox(width: 8),
              Text('Export Excel (.xls)'),
            ],
          ),
        ),
        PopupMenuItem(
          value: _ReportExportAction.word,
          child: Row(
            mainAxisSize: MainAxisSize.min,
            children: [
              Icon(Icons.description_outlined, size: 17),
              SizedBox(width: 8),
              Text('Export Word (.doc)'),
            ],
          ),
        ),
      ],
      child: Container(
        height: 33,
        padding: const EdgeInsets.symmetric(horizontal: 10),
        decoration: BoxDecoration(
          color: isDark
              ? theme.colorScheme.surfaceContainerHigh
              : theme.colorScheme.surface,
          borderRadius: BorderRadius.circular(AppTheme.radiusButton),
          border: Border.all(
            color: enabled ? borderColor : borderColor.withValues(alpha: 0.45),
          ),
        ),
        child: Row(
          mainAxisSize: MainAxisSize.min,
          children: [
            Icon(Icons.print_outlined, size: 16, color: fgColor),
            const SizedBox(width: 6),
            Text(
              label,
              style: TextStyle(
                fontSize: 12.5,
                fontWeight: FontWeight.w600,
                color: fgColor,
              ),
            ),
            const SizedBox(width: 2),
            Icon(Icons.arrow_drop_down, size: 18, color: fgColor),
          ],
        ),
      ),
    );
  }
}

/// Key/value metric item rendered inside [ReportGrandTotalBar].
class ReportTotalMetric {
  const ReportTotalMetric({
    required this.label,
    required this.value,
    this.color,
    this.emphasized = false,
  });

  final String label;
  final String value;
  final Color? color;
  final bool emphasized;
}

/// Shaded bold Grand Total footer bar placed at the bottom of tabular report cards.
class ReportGrandTotalBar extends StatelessWidget {
  const ReportGrandTotalBar({
    super.key,
    required this.title,
    required this.metrics,
  });

  final String title;
  final List<ReportTotalMetric> metrics;

  @override
  Widget build(BuildContext context) {
    final theme = Theme.of(context);
    final isDark = theme.brightness == Brightness.dark;
    return Container(
      width: double.infinity,
      padding: const EdgeInsets.symmetric(horizontal: 16, vertical: 10),
      decoration: BoxDecoration(
        color: isDark ? const Color(0xFF1E293B) : const Color(0xFFEFF4FF),
        borderRadius: const BorderRadius.vertical(
          bottom: Radius.circular(AppTheme.radiusCard),
        ),
        border: Border(
          top: BorderSide(
            color: isDark ? AppTheme.darkBorder : AppTheme.borderColor,
            width: 1.2,
          ),
        ),
      ),
      child: Wrap(
        spacing: 18,
        runSpacing: 6,
        alignment: WrapAlignment.spaceBetween,
        crossAxisAlignment: WrapCrossAlignment.center,
        children: [
          Text(
            title,
            style: TextStyle(
              fontWeight: FontWeight.w800,
              fontSize: 13,
              color: theme.colorScheme.onSurface,
            ),
          ),
          Wrap(
            spacing: 16,
            runSpacing: 6,
            crossAxisAlignment: WrapCrossAlignment.center,
            children: [
              for (final m in metrics)
                Row(
                  mainAxisSize: MainAxisSize.min,
                  children: [
                    Text(
                      '${m.label}: ',
                      style: TextStyle(
                        fontSize: 12,
                        fontWeight: FontWeight.w600,
                        color: theme.colorScheme.onSurfaceVariant,
                      ),
                    ),
                    Text(
                      m.value,
                      style: TextStyle(
                        fontSize: m.emphasized ? 14 : 13,
                        fontWeight: FontWeight.w800,
                        color: m.color ??
                            (m.emphasized
                                ? theme.colorScheme.primary
                                : theme.colorScheme.onSurface),
                      ),
                    ),
                  ],
                ),
            ],
          ),
        ],
      ),
    );
  }
}
