import 'dart:typed_data';

import 'package:pdf/pdf.dart';
import 'package:pdf/widgets.dart' as pw;
import 'package:printing/printing.dart';

/// Normalizes currency symbols to ASCII `Rs.` so standard PDF fonts never drop `₹`.
String sanitizePdfText(String text) {
  return text.replaceAll('\u20b9 ', 'Rs. ').replaceAll('\u20b9', 'Rs. ');
}

List<String> _padRow(List<String> row, int length) {
  if (row.length == length) return row;
  if (row.length > length) return row.sublist(0, length);
  return [...row, ...List<String>.filled(length - row.length, '')];
}

/// Builds a clean A4 summary PDF for multi-selected list records or tabular reports.
Future<Uint8List> buildSummaryTablePdf({
  required String title,
  String? companyName,
  String? subtitle,
  required List<String> headers,
  required List<List<String>> rows,
  List<String>? footerRow,
  List<bool>? numericColumns,
}) async {
  final doc = pw.Document();
  final colCount = headers.length;
  final sanitizedHeaders = [for (final h in headers) sanitizePdfText(h)];
  final sanitizedRows = [
    for (final r in rows)
      [for (final cell in _padRow(r, colCount)) sanitizePdfText(cell)],
  ];
  final sanitizedFooter = footerRow != null && footerRow.isNotEmpty
      ? [
          for (final cell in _padRow(footerRow, colCount))
            sanitizePdfText(cell),
        ]
      : null;

  pw.Alignment cellAlignment(int colIdx) {
    if (numericColumns != null &&
        colIdx < numericColumns.length &&
        numericColumns[colIdx]) {
      return pw.Alignment.centerRight;
    }
    return pw.Alignment.centerLeft;
  }

  pw.TextAlign cellTextAlign(int colIdx) {
    if (numericColumns != null &&
        colIdx < numericColumns.length &&
        numericColumns[colIdx]) {
      return pw.TextAlign.right;
    }
    return pw.TextAlign.left;
  }

  doc.addPage(
    pw.MultiPage(
      pageFormat: PdfPageFormat.a4,
      margin: const pw.EdgeInsets.all(24),
      build: (context) => [
        if (companyName != null && companyName.trim().isNotEmpty)
          pw.Text(
            sanitizePdfText(companyName.trim()),
            style: pw.TextStyle(
              fontSize: 11,
              fontWeight: pw.FontWeight.bold,
              color: PdfColors.grey700,
            ),
          ),
        pw.SizedBox(height: 4),
        pw.Row(
          mainAxisAlignment: pw.MainAxisAlignment.spaceBetween,
          crossAxisAlignment: pw.CrossAxisAlignment.end,
          children: [
            pw.Expanded(
              child: pw.Text(
                sanitizePdfText(title),
                style: pw.TextStyle(
                  fontSize: 16,
                  fontWeight: pw.FontWeight.bold,
                ),
              ),
            ),
            pw.Text(
              'Rows: ${rows.length}',
              style: const pw.TextStyle(
                fontSize: 10,
                color: PdfColors.grey700,
              ),
            ),
          ],
        ),
        if (subtitle != null && subtitle.trim().isNotEmpty) ...[
          pw.SizedBox(height: 2),
          pw.Text(
            sanitizePdfText(subtitle.trim()),
            style: const pw.TextStyle(
              fontSize: 9.5,
              color: PdfColors.grey700,
            ),
          ),
        ],
        pw.Divider(),
        pw.SizedBox(height: 6),
        if (colCount > 0)
          pw.Table(
            border: pw.TableBorder.all(color: PdfColors.grey300, width: 0.5),
            defaultVerticalAlignment: pw.TableCellVerticalAlignment.middle,
            children: [
              pw.TableRow(
                repeat: true,
                decoration: const pw.BoxDecoration(
                  color: PdfColor.fromInt(0xFF1E3A8A),
                ),
                children: [
                  for (var c = 0; c < colCount; c++)
                    pw.Container(
                      alignment: cellAlignment(c),
                      padding: const pw.EdgeInsets.symmetric(
                        horizontal: 6,
                        vertical: 5,
                      ),
                      child: pw.Text(
                        sanitizedHeaders[c],
                        textAlign: cellTextAlign(c),
                        style: pw.TextStyle(
                          fontSize: 8.5,
                          fontWeight: pw.FontWeight.bold,
                          color: PdfColors.white,
                        ),
                      ),
                    ),
                ],
              ),
              for (var rIdx = 0; rIdx < sanitizedRows.length; rIdx++)
                pw.TableRow(
                  decoration: rIdx.isOdd
                      ? const pw.BoxDecoration(
                          color: PdfColor.fromInt(0xFFF8FAFC),
                        )
                      : null,
                  children: [
                    for (var c = 0; c < colCount; c++)
                      pw.Container(
                        alignment: cellAlignment(c),
                        padding: const pw.EdgeInsets.symmetric(
                          horizontal: 6,
                          vertical: 4,
                        ),
                        child: pw.Text(
                          sanitizedRows[rIdx][c],
                          textAlign: cellTextAlign(c),
                          style: const pw.TextStyle(fontSize: 8.5),
                        ),
                      ),
                  ],
                ),
              if (sanitizedFooter != null)
                pw.TableRow(
                  decoration: const pw.BoxDecoration(
                    color: PdfColor.fromInt(0xFFE2E8F0),
                  ),
                  children: [
                    for (var c = 0; c < colCount; c++)
                      pw.Container(
                        alignment: cellAlignment(c),
                        padding: const pw.EdgeInsets.symmetric(
                          horizontal: 6,
                          vertical: 5,
                        ),
                        child: pw.Text(
                          sanitizedFooter[c],
                          textAlign: cellTextAlign(c),
                          style: pw.TextStyle(
                            fontSize: 9,
                            fontWeight: pw.FontWeight.bold,
                            color: const PdfColor.fromInt(0xFF0F172A),
                          ),
                        ),
                      ),
                  ],
                ),
            ],
          ),
      ],
    ),
  );
  return doc.save();
}

Future<void> printSummaryTablePdf({
  required String fileName,
  required String title,
  String? companyName,
  String? subtitle,
  required List<String> headers,
  required List<List<String>> rows,
  List<String>? footerRow,
  List<bool>? numericColumns,
}) async {
  final bytes = await buildSummaryTablePdf(
    title: title,
    companyName: companyName,
    subtitle: subtitle,
    headers: headers,
    rows: rows,
    footerRow: footerRow,
    numericColumns: numericColumns,
  );
  await Printing.layoutPdf(
    name: fileName,
    onLayout: (_) async => bytes,
  );
}

Future<void> shareSummaryTablePdf({
  required String fileName,
  required String title,
  String? companyName,
  String? subtitle,
  required List<String> headers,
  required List<List<String>> rows,
  List<String>? footerRow,
  List<bool>? numericColumns,
}) async {
  final bytes = await buildSummaryTablePdf(
    title: title,
    companyName: companyName,
    subtitle: subtitle,
    headers: headers,
    rows: rows,
    footerRow: footerRow,
    numericColumns: numericColumns,
  );
  await Printing.sharePdf(
    bytes: bytes,
    filename: fileName,
  );
}
