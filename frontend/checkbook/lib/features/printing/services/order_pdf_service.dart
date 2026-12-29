import 'dart:typed_data';
import 'package:pdf/pdf.dart';
import 'package:pdf/widgets.dart' as pw;
import '../../orders/domain/order_models.dart';
import '../../parties/domain/party_models.dart';

String _orderDocTitle(String orderType) => switch (orderType) {
      'Quotation' => 'QUOTATION',
      'SalesOrder' => 'SALES ORDER',
      'DeliveryChallan' => 'DELIVERY CHALLAN',
      'PurchaseOrder' => 'PURCHASE ORDER',
      'GRN' => 'GOODS RECEIPT NOTE (GRN)',
      _ => orderType.toUpperCase(),
    };

Future<Uint8List> buildOrderPdf({
  required TradeOrderDto order,
  required String companyName,
  String? companyGstin,
  String? companyAddress,
  PartyDto? party,
}) async {
  final doc = pw.Document();
  final dateStr = order.orderDate.toIso8601String().split('T').first;
  final validStr = order.validUntilDate?.toIso8601String().split('T').first;
  final title = _orderDocTitle(order.orderType);

  doc.addPage(
    pw.MultiPage(
      pageFormat: PdfPageFormat.a4,
      margin: const pw.EdgeInsets.all(24),
      build: (ctx) => [
        pw.Row(
          mainAxisAlignment: pw.MainAxisAlignment.spaceBetween,
          crossAxisAlignment: pw.CrossAxisAlignment.start,
          children: [
            pw.Expanded(
              child: pw.Column(
                crossAxisAlignment: pw.CrossAxisAlignment.start,
                children: [
                  pw.Text(
                    companyName,
                    style: pw.TextStyle(
                      fontSize: 16,
                      fontWeight: pw.FontWeight.bold,
                    ),
                  ),
                  if (companyAddress != null && companyAddress.trim().isNotEmpty)
                    pw.Text(companyAddress.trim(),
                        style: const pw.TextStyle(fontSize: 9)),
                  if (companyGstin != null && companyGstin.trim().isNotEmpty)
                    pw.Text('GSTIN: ${companyGstin.trim()}',
                        style: pw.TextStyle(
                            fontSize: 9, fontWeight: pw.FontWeight.bold)),
                ],
              ),
            ),
            pw.Column(
              crossAxisAlignment: pw.CrossAxisAlignment.end,
              children: [
                pw.Text(
                  title,
                  style: pw.TextStyle(
                    fontSize: 14,
                    fontWeight: pw.FontWeight.bold,
                    color: PdfColors.blue900,
                  ),
                ),
                pw.SizedBox(height: 4),
                pw.Text('Order No: ${order.orderNo}',
                    style: pw.TextStyle(
                        fontSize: 10, fontWeight: pw.FontWeight.bold)),
                pw.Text('Date: $dateStr',
                    style: const pw.TextStyle(fontSize: 9.5)),
                if (validStr != null)
                  pw.Text('Valid Until: $validStr',
                      style: const pw.TextStyle(fontSize: 9.5)),
                pw.Text('Status: ${order.status}',
                    style: const pw.TextStyle(fontSize: 9.5)),
              ],
            ),
          ],
        ),
        pw.Divider(height: 16),
        pw.Container(
          padding: const pw.EdgeInsets.all(8),
          decoration: pw.BoxDecoration(
            color: PdfColors.grey100,
            border: pw.Border.all(color: PdfColors.grey400),
          ),
          child: pw.Column(
            crossAxisAlignment: pw.CrossAxisAlignment.start,
            children: [
              pw.Text('Party: ${order.partyName}',
                  style: pw.TextStyle(
                      fontSize: 10, fontWeight: pw.FontWeight.bold)),
              if (party != null && party.address.trim().isNotEmpty)
                pw.Text(party.address.trim(),
                    style: const pw.TextStyle(fontSize: 9)),
              if (party != null && party.gstin.trim().isNotEmpty)
                pw.Text('GSTIN: ${party.gstin.trim()}',
                    style: const pw.TextStyle(fontSize: 9)),
              if (party != null && party.mobileNo.trim().isNotEmpty)
                pw.Text('Mobile: ${party.mobileNo.trim()}',
                    style: const pw.TextStyle(fontSize: 9)),
            ],
          ),
        ),
        pw.SizedBox(height: 12),
        pw.TableHelper.fromTextArray(
          headerStyle:
              pw.TextStyle(fontSize: 8.5, fontWeight: pw.FontWeight.bold),
          cellStyle: const pw.TextStyle(fontSize: 8.5),
          headerDecoration: const pw.BoxDecoration(color: PdfColors.grey200),
          border: pw.TableBorder.all(color: PdfColors.grey400, width: 0.5),
          headers: const [
            '#',
            'Product',
            'HSN',
            'Qty',
            'Free',
            'Rate',
            'Disc',
            'GST%',
            'Tax',
            'Total',
          ],
          data: List.generate(order.items.length, (i) {
            final it = order.items[i];
            return [
              '${i + 1}',
              it.productName,
              it.hsnCode.isEmpty ? '-' : it.hsnCode,
              it.quantity.toStringAsFixed(2),
              it.freeQuantity.toStringAsFixed(0),
              it.rate.toStringAsFixed(2),
              it.discount.toStringAsFixed(2),
              '${it.gstPercent.toStringAsFixed(0)}%',
              it.taxAmount.toStringAsFixed(2),
              it.lineTotal.toStringAsFixed(2),
            ];
          }),
        ),
        pw.SizedBox(height: 14),
        pw.Row(
          crossAxisAlignment: pw.CrossAxisAlignment.start,
          children: [
            pw.Expanded(
              flex: 3,
              child: order.notes.trim().isNotEmpty
                  ? pw.Text('Notes: ${order.notes.trim()}',
                      style: const pw.TextStyle(fontSize: 9))
                  : pw.SizedBox.shrink(),
            ),
            pw.SizedBox(width: 16),
            pw.Expanded(
              flex: 2,
              child: pw.Container(
                padding: const pw.EdgeInsets.all(8),
                decoration: pw.BoxDecoration(
                  border: pw.Border.all(color: PdfColors.grey500),
                ),
                child: pw.Column(
                  children: [
                    _summaryRow('Gross Amount', order.grossAmount),
                    if (order.discountAmount > 0)
                      _summaryRow('Discount', -order.discountAmount),
                    _summaryRow('GST / Tax', order.taxAmount),
                    pw.Divider(height: 8),
                    _summaryRow('Net Amount', order.netAmount, bold: true),
                  ],
                ),
              ),
            ),
          ],
        ),
        pw.SizedBox(height: 28),
        pw.Align(
          alignment: pw.Alignment.centerRight,
          child: pw.Column(
            crossAxisAlignment: pw.CrossAxisAlignment.end,
            children: [
              pw.Text('For $companyName',
                  style: pw.TextStyle(
                      fontSize: 9.5, fontWeight: pw.FontWeight.bold)),
              pw.SizedBox(height: 20),
              pw.Text('Authorised Signatory',
                  style: const pw.TextStyle(fontSize: 9)),
            ],
          ),
        ),
      ],
    ),
  );

  return doc.save();
}

pw.Widget _summaryRow(String label, double value, {bool bold = false}) {
  final style = pw.TextStyle(
    fontSize: bold ? 10 : 9,
    fontWeight: bold ? pw.FontWeight.bold : pw.FontWeight.normal,
  );
  return pw.Padding(
    padding: const pw.EdgeInsets.symmetric(vertical: 2),
    child: pw.Row(
      mainAxisAlignment: pw.MainAxisAlignment.spaceBetween,
      children: [
        pw.Text(label, style: style),
        pw.Text('INR ${value.toStringAsFixed(2)}', style: style),
      ],
    ),
  );
}
