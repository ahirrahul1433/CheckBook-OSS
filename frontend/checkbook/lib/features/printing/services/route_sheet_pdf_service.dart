import 'dart:typed_data';
import 'package:pdf/pdf.dart';
import 'package:pdf/widgets.dart' as pw;
import '../../reports/domain/report_models.dart';

Future<Uint8List> buildRouteSheetPdf({
  required String companyName,
  required String areaLabel,
  required DateTime fromDate,
  required DateTime toDate,
  required RouteSheetDto sheet,
}) async {
  final doc = pw.Document();
  final fromStr = fromDate.toIso8601String().split('T').first;
  final toStr = toDate.toIso8601String().split('T').first;
  final totalReceivable = sheet.collectionRows
      .fold<double>(0, (sum, r) => sum + r.totalReceivable);

  doc.addPage(
    pw.MultiPage(
      pageFormat: PdfPageFormat.a4,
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
                  'Area / Route Dispatch & Collection Sheet',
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
                pw.Text('Area / Route: $areaLabel',
                    style: pw.TextStyle(
                        fontSize: 9.5, fontWeight: pw.FontWeight.bold)),
                pw.Text('Period: $fromStr to $toStr',
                    style: const pw.TextStyle(fontSize: 9)),
              ],
            ),
          ],
        ),
        pw.SizedBox(height: 12),

        // 1. Van Loading / Dispatch Summary
        pw.Text(
          '1. Van Loading / Dispatch Summary (${sheet.loadingItems.length} Products)',
          style: pw.TextStyle(fontSize: 10.5, fontWeight: pw.FontWeight.bold),
        ),
        pw.SizedBox(height: 6),
        if (sheet.loadingItems.isEmpty)
          pw.Text('No sales dispatch items for the selected area and period.',
              style: const pw.TextStyle(fontSize: 9, color: PdfColors.grey700))
        else
          pw.TableHelper.fromTextArray(
            headerStyle:
                pw.TextStyle(fontSize: 8.5, fontWeight: pw.FontWeight.bold),
            cellStyle: const pw.TextStyle(fontSize: 8.5),
            headerDecoration: const pw.BoxDecoration(color: PdfColors.grey200),
            border: pw.TableBorder.all(color: PdfColors.grey400, width: 0.6),
            headers: const [
              '#',
              'Product',
              'Unit',
              'Boxes',
              'Loose PCS',
              'Total Qty',
              'Free Qty',
            ],
            data: List.generate(sheet.loadingItems.length, (i) {
              final item = sheet.loadingItems[i];
              return [
                '${i + 1}',
                item.productName,
                item.unit,
                '${item.totalBoxes}',
                item.remainingPcs.toStringAsFixed(0),
                item.totalQty.toStringAsFixed(2),
                item.totalFreeQty.toStringAsFixed(2),
              ];
            }),
          ),
        pw.SizedBox(height: 16),

        // 2. Route Collection / Recovery Sheet
        pw.Text(
          '2. Route Collection / Recovery Sheet (${sheet.collectionRows.length} Parties · Total Receivable: INR ${totalReceivable.toStringAsFixed(2)})',
          style: pw.TextStyle(fontSize: 10.5, fontWeight: pw.FontWeight.bold),
        ),
        pw.SizedBox(height: 6),
        if (sheet.collectionRows.isEmpty)
          pw.Text('No party balances or sales for the selected area.',
              style: const pw.TextStyle(fontSize: 9, color: PdfColors.grey700))
        else
          pw.TableHelper.fromTextArray(
            headerStyle:
                pw.TextStyle(fontSize: 8, fontWeight: pw.FontWeight.bold),
            cellStyle: const pw.TextStyle(fontSize: 8),
            headerDecoration: const pw.BoxDecoration(color: PdfColors.grey200),
            border: pw.TableBorder.all(color: PdfColors.grey400, width: 0.6),
            headers: const [
              '#',
              'Party Name',
              'Area / City',
              'Mobile',
              'Prev Bal',
              'Period Bill',
              'Total Recv.',
              'Cash / Chq Collected',
              'Signature',
            ],
            data: List.generate(sheet.collectionRows.length, (i) {
              final r = sheet.collectionRows[i];
              final areaCity = [
                if (r.area.isNotEmpty) r.area,
                if (r.city != null && r.city!.isNotEmpty) r.city!,
              ].join(', ');
              return [
                '${i + 1}',
                r.partyName,
                areaCity.isEmpty ? '-' : areaCity,
                r.mobileNo.isEmpty ? '-' : r.mobileNo,
                r.previousBalance.toStringAsFixed(2),
                r.periodSales.toStringAsFixed(2),
                r.totalReceivable.toStringAsFixed(2),
                '',
                '',
              ];
            }),
          ),
      ],
    ),
  );

  return doc.save();
}
