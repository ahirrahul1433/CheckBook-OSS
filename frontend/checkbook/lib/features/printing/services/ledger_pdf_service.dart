import 'dart:typed_data';
import 'package:pdf/pdf.dart';
import 'package:pdf/widgets.dart' as pw;
import '../../reports/domain/report_models.dart';

Future<Uint8List> buildLedgerPdf({
  required AccountLedgerStatementDto statement,
  required String companyName,
  DateTime? fromDate,
  DateTime? toDate,
}) async {
  final doc = pw.Document();
  final fromStr = fromDate?.toIso8601String().split('T').first ?? 'Start';
  final toStr = toDate?.toIso8601String().split('T').first ?? 'Current';

  doc.addPage(
    pw.MultiPage(
      pageFormat: PdfPageFormat.a4,
      margin: const pw.EdgeInsets.all(28),
      build: (ctx) => [
        pw.Text(
          companyName,
          style: pw.TextStyle(fontSize: 16, fontWeight: pw.FontWeight.bold),
        ),
        pw.SizedBox(height: 2),
        pw.Text(
          'Account Ledger Statement ($fromStr to $toStr)',
          style: pw.TextStyle(
            fontSize: 11,
            fontWeight: pw.FontWeight.bold,
            color: PdfColors.blue900,
          ),
        ),
        pw.SizedBox(height: 8),
        pw.Container(
          width: double.infinity,
          padding: const pw.EdgeInsets.all(8),
          decoration: pw.BoxDecoration(
            border: pw.Border.all(color: PdfColors.grey400),
            color: PdfColors.grey100,
          ),
          child: pw.Row(
            mainAxisAlignment: pw.MainAxisAlignment.spaceBetween,
            children: [
              pw.Column(
                crossAxisAlignment: pw.CrossAxisAlignment.start,
                children: [
                  pw.Text(
                    statement.accountName,
                    style: pw.TextStyle(
                        fontSize: 11, fontWeight: pw.FontWeight.bold),
                  ),
                  pw.Text(
                    '${statement.accountGroup}${statement.city != null && statement.city!.isNotEmpty ? ' · ${statement.city}' : ''}',
                    style: const pw.TextStyle(fontSize: 9),
                  ),
                ],
              ),
              pw.Column(
                crossAxisAlignment: pw.CrossAxisAlignment.end,
                children: [
                  pw.Text(
                    'Opening: INR ${statement.openingBalance.toStringAsFixed(2)} ${statement.openingType}',
                    style: const pw.TextStyle(fontSize: 9.5),
                  ),
                  pw.Text(
                    'Closing: INR ${statement.closingBalance.toStringAsFixed(2)} ${statement.closingType}',
                    style: pw.TextStyle(
                        fontSize: 10, fontWeight: pw.FontWeight.bold),
                  ),
                ],
              ),
            ],
          ),
        ),
        pw.SizedBox(height: 10),
        pw.TableHelper.fromTextArray(
          headerStyle:
              pw.TextStyle(fontSize: 9, fontWeight: pw.FontWeight.bold),
          cellStyle: const pw.TextStyle(fontSize: 8.5),
          headerDecoration: const pw.BoxDecoration(color: PdfColors.grey200),
          border: pw.TableBorder.all(color: PdfColors.grey400, width: 0.6),
          headers: const [
            'Date',
            'Voucher No',
            'Type',
            'Particulars',
            'Debit',
            'Credit',
            'Running Balance',
          ],
          data: statement.transactions.map((t) {
            return [
              t.date.toLocal().toIso8601String().split('T').first,
              t.voucherNo,
              t.voucherType,
              t.particulars,
              t.debit > 0 ? t.debit.toStringAsFixed(2) : '-',
              t.credit > 0 ? t.credit.toStringAsFixed(2) : '-',
              '${t.runningBalance.toStringAsFixed(2)} ${t.runningType}',
            ];
          }).toList(),
        ),
      ],
    ),
  );

  return doc.save();
}

/// Builds a `https://wa.me/91<10-digit-mobile>?text=...` URI for sharing
/// an account ledger balance summary via WhatsApp. Returns `null` if [mobileNo]
/// does not contain at least 10 digits.
Uri? buildWhatsAppLedgerUri({
  required String? mobileNo,
  required String companyName,
  required String partyName,
  required double closingBalance,
  required String closingType,
  DateTime? fromDate,
  DateTime? toDate,
}) {
  if (mobileNo == null || mobileNo.trim().isEmpty) return null;
  final digits = mobileNo.replaceAll(RegExp(r'\D'), '');
  if (digits.length < 10) return null;
  final tenDigits = digits.substring(digits.length - 10);

  final fromStr = fromDate?.toIso8601String().split('T').first ?? 'Start';
  final toStr = toDate?.toIso8601String().split('T').first ?? 'Current';
  final message =
      'Hello $partyName,\nLedger Statement from $companyName ($fromStr to $toStr):\nClosing Balance: Rs. ${closingBalance.toStringAsFixed(2)} $closingType';

  return Uri.https(
    'wa.me',
    '/91$tenDigits',
    {'text': message},
  );
}

class RouteCollectionRow {
  final String partyName;
  final String city;
  final String mobileNo;
  final double outstandingAmount;

  const RouteCollectionRow({
    required this.partyName,
    required this.city,
    required this.mobileNo,
    required this.outstandingAmount,
  });
}

Future<Uint8List> buildRouteCollectionSheetPdf({
  required String companyName,
  required String routeCity,
  required List<RouteCollectionRow> rows,
  DateTime? asOfDate,
}) async {
  final doc = pw.Document();
  final dateStr = (asOfDate ?? DateTime.now()).toIso8601String().split('T').first;
  final totalOutstanding =
      rows.fold<double>(0, (sum, r) => sum + r.outstandingAmount);

  doc.addPage(
    pw.MultiPage(
      pageFormat: PdfPageFormat.a4,
      margin: const pw.EdgeInsets.all(26),
      build: (context) => [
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
                      fontSize: 14, fontWeight: pw.FontWeight.bold),
                ),
                pw.SizedBox(height: 2),
                pw.Text(
                  'ROUTE / CITY COLLECTION SHEET',
                  style: pw.TextStyle(
                      fontSize: 11, fontWeight: pw.FontWeight.bold),
                ),
              ],
            ),
            pw.Column(
              crossAxisAlignment: pw.CrossAxisAlignment.end,
              children: [
                pw.Text('Route / City: $routeCity',
                    style: pw.TextStyle(
                        fontSize: 10, fontWeight: pw.FontWeight.bold)),
                pw.Text('Date: $dateStr',
                    style: const pw.TextStyle(fontSize: 9.5)),
              ],
            ),
          ],
        ),
        pw.SizedBox(height: 12),
        pw.TableHelper.fromTextArray(
          headerStyle: pw.TextStyle(
            fontSize: 9,
            fontWeight: pw.FontWeight.bold,
          ),
          cellStyle: const pw.TextStyle(fontSize: 9),
          headerDecoration: const pw.BoxDecoration(color: PdfColors.grey200),
          border: pw.TableBorder.all(color: PdfColors.grey400, width: 0.6),
          columnWidths: {
            0: const pw.FixedColumnWidth(24),
            1: const pw.FlexColumnWidth(3),
            2: const pw.FlexColumnWidth(1.5),
            3: const pw.FlexColumnWidth(1.8),
            4: const pw.FlexColumnWidth(1.8),
            5: const pw.FlexColumnWidth(1.6),
            6: const pw.FlexColumnWidth(1.6),
          },
          headers: const [
            '#',
            'Party Name',
            'City',
            'Mobile',
            'Outstanding',
            'Received',
            'Sign',
          ],
          data: List.generate(rows.length, (i) {
            final r = rows[i];
            return [
              '${i + 1}',
              r.partyName,
              r.city.isEmpty ? '-' : r.city,
              r.mobileNo.isEmpty ? '-' : r.mobileNo,
              r.outstandingAmount.toStringAsFixed(2),
              '',
              '',
            ];
          }),
        ),
        pw.SizedBox(height: 10),
        pw.Align(
          alignment: pw.Alignment.centerRight,
          child: pw.Text(
            'Total Outstanding (${rows.length} parties): INR ${totalOutstanding.toStringAsFixed(2)}',
            style: pw.TextStyle(fontSize: 10, fontWeight: pw.FontWeight.bold),
          ),
        ),
      ],
    ),
  );

  return doc.save();
}
