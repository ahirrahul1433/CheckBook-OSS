import 'dart:typed_data';
import 'package:pdf/pdf.dart';
import 'package:pdf/widgets.dart' as pw;
import '../../reports/domain/report_models.dart';

Future<Uint8List> buildAgeingPdf({
  required String companyName,
  required OutstandingAgeingReportDto report,
  String? areaLabel,
}) async {
  final doc = pw.Document();
  final asOfStr = report.asOfDate.toIso8601String().split('T').first;
  final typeLabel =
      report.type == 'Supplier' ? 'Suppliers (Payable)' : 'Customers (Receivable)';

  doc.addPage(
    pw.MultiPage(
      pageFormat: PdfPageFormat.a4.landscape,
      margin: const pw.EdgeInsets.all(24),
      build: (ctx) => [
        pw.Row(
          mainAxisAlignment: pw.MainAxisAlignment.spaceBetween,
          crossAxisAlignment: pw.CrossAxisAlignment.start,
          children: [
            pw.Column(
              crossAxisAlignment: pw.CrossAxisAlignment.start,
              children: [
                pw.Text(
                  companyName,
                  style: pw.TextStyle(
                      fontSize: 15, fontWeight: pw.FontWeight.bold),
                ),
                pw.SizedBox(height: 2),
                pw.Text(
                  'Bill-by-Bill Outstanding Ageing Report - $typeLabel',
                  style: pw.TextStyle(
                    fontSize: 11,
                    fontWeight: pw.FontWeight.bold,
                    color: PdfColors.blue900,
                  ),
                ),
              ],
            ),
            pw.Column(
              crossAxisAlignment: pw.CrossAxisAlignment.end,
              children: [
                pw.Text('As Of: $asOfStr',
                    style: pw.TextStyle(
                        fontSize: 9.5, fontWeight: pw.FontWeight.bold)),
                pw.Text('Area / Route: ${areaLabel ?? 'All Areas'}',
                    style: const pw.TextStyle(fontSize: 9)),
              ],
            ),
          ],
        ),
        pw.SizedBox(height: 12),
        pw.Row(
          children: [
            _summaryBox('Total Outstanding', report.totalOutstanding,
                PdfColors.blue900),
            pw.SizedBox(width: 8),
            _summaryBox('0 - 30 Days', report.total0To30, PdfColors.green800),
            pw.SizedBox(width: 8),
            _summaryBox('31 - 60 Days', report.total31To60, PdfColors.amber800),
            pw.SizedBox(width: 8),
            _summaryBox('61 - 90 Days', report.total61To90, PdfColors.orange900),
            pw.SizedBox(width: 8),
            _summaryBox('90+ Days Overdue', report.total90Plus, PdfColors.red900),
          ],
        ),
        pw.SizedBox(height: 14),
        if (report.parties.isEmpty)
          pw.Text('No outstanding bills found for this filter.',
              style: const pw.TextStyle(fontSize: 9.5, color: PdfColors.grey700))
        else ...[
          pw.Text(
            'Party-wise Ageing Summary (${report.parties.length} Parties)',
            style: pw.TextStyle(fontSize: 10.5, fontWeight: pw.FontWeight.bold),
          ),
          pw.SizedBox(height: 6),
          pw.TableHelper.fromTextArray(
            headerStyle:
                pw.TextStyle(fontSize: 8.5, fontWeight: pw.FontWeight.bold),
            cellStyle: const pw.TextStyle(fontSize: 8.5),
            headerDecoration: const pw.BoxDecoration(color: PdfColors.grey200),
            border: pw.TableBorder.all(color: PdfColors.grey400, width: 0.6),
            headers: const [
              '#',
              'Party Name',
              'Area',
              'Mobile',
              '0-30 Days',
              '31-60 Days',
              '61-90 Days',
              '90+ Days',
              'Total',
              'Max Age',
            ],
            data: List.generate(report.parties.length, (i) {
              final p = report.parties[i];
              return [
                '${i + 1}',
                p.partyName,
                p.area.isEmpty ? '-' : p.area,
                p.mobileNo.isEmpty ? '-' : p.mobileNo,
                p.bucket0To30.toStringAsFixed(2),
                p.bucket31To60.toStringAsFixed(2),
                p.bucket61To90.toStringAsFixed(2),
                p.bucket90Plus.toStringAsFixed(2),
                p.totalOutstanding.toStringAsFixed(2),
                '${p.oldestBillDays}d',
              ];
            }),
          ),
          pw.SizedBox(height: 16),
          pw.Text(
            'Bill-by-Bill Breakdown',
            style: pw.TextStyle(fontSize: 10.5, fontWeight: pw.FontWeight.bold),
          ),
          pw.SizedBox(height: 6),
          pw.TableHelper.fromTextArray(
            headerStyle:
                pw.TextStyle(fontSize: 8, fontWeight: pw.FontWeight.bold),
            cellStyle: const pw.TextStyle(fontSize: 8),
            headerDecoration: const pw.BoxDecoration(color: PdfColors.grey200),
            border: pw.TableBorder.all(color: PdfColors.grey400, width: 0.5),
            headers: const [
              'Party Name',
              'Invoice No',
              'Invoice Date',
              'Age (Days)',
              'Bucket',
              'Bill Total',
              'Allocated',
              'Balance',
            ],
            data: [
              for (final p in report.parties)
                for (final b in p.bills)
                  [
                    p.partyName,
                    b.invoiceNo,
                    b.invoiceDate.toLocal().toIso8601String().split('T').first,
                    '${b.ageDays}',
                    b.bucket,
                    b.totalAmount.toStringAsFixed(2),
                    b.allocatedAmount.toStringAsFixed(2),
                    b.outstandingAmount.toStringAsFixed(2),
                  ],
            ],
          ),
        ],
      ],
    ),
  );

  return doc.save();
}

pw.Widget _summaryBox(String label, double value, PdfColor accent) {
  return pw.Expanded(
    child: pw.Container(
      padding: const pw.EdgeInsets.all(8),
      decoration: pw.BoxDecoration(
        border: pw.Border.all(color: accent, width: 0.8),
        borderRadius: const pw.BorderRadius.all(pw.Radius.circular(4)),
      ),
      child: pw.Column(
        crossAxisAlignment: pw.CrossAxisAlignment.start,
        children: [
          pw.Text(label,
              style: pw.TextStyle(
                  fontSize: 8, color: accent, fontWeight: pw.FontWeight.bold)),
          pw.SizedBox(height: 2),
          pw.Text('Rs. ${value.toStringAsFixed(2)}',
              style: pw.TextStyle(
                  fontSize: 10.5, fontWeight: pw.FontWeight.bold)),
        ],
      ),
    ),
  );
}
