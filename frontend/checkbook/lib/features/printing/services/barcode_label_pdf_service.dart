import 'dart:typed_data';
import 'package:pdf/pdf.dart';
import 'package:pdf/widgets.dart' as pw;
import '../../inventory/domain/inventory_models.dart';

/// Builds a clean A4 sticker-sheet PDF of Code128 product barcode labels.
/// Arranges labels in a 3-column x 8-row grid (24 labels per page).
Future<Uint8List> buildBarcodeLabelsPdf({
  required ProductDto product,
  int labelCount = 24,
  String? companyName,
}) async {
  final doc = pw.Document();
  final count = labelCount < 1 ? 1 : labelCount;
  final rawBarcode = product.barcode.trim().isNotEmpty
      ? product.barcode.trim()
      : (product.productCode.trim().isNotEmpty
          ? product.productCode.trim()
          : 'PRD-${product.id}');
  final safeBarcode = rawBarcode.replaceAll(RegExp(r'[^\x20-\x7E]'), '');
  final barcodeData = safeBarcode.isEmpty ? 'PRD-${product.id}' : safeBarcode;

  const cols = 3;
  const rowsPerPage = 8;
  const perPage = cols * rowsPerPage;

  for (int pageStart = 0; pageStart < count; pageStart += perPage) {
    final pageCount = (count - pageStart).clamp(0, perPage);
    final rows = <pw.Widget>[];

    for (int r = 0; r < rowsPerPage; r++) {
      final rowStart = r * cols;
      if (rowStart >= pageCount) break;

      final rowCells = <pw.Widget>[];
      for (int c = 0; c < cols; c++) {
        final idxInPage = rowStart + c;
        if (idxInPage < pageCount) {
          rowCells.add(
            pw.Expanded(
              child: _buildLabelCell(
                product: product,
                barcodeData: barcodeData,
                companyName: companyName,
              ),
            ),
          );
        } else {
          rowCells.add(pw.Expanded(child: pw.SizedBox()));
        }
        if (c < cols - 1) {
          rowCells.add(pw.SizedBox(width: 8));
        }
      }

      rows.add(
        pw.Padding(
          padding: const pw.EdgeInsets.only(bottom: 8),
          child: pw.Row(
            crossAxisAlignment: pw.CrossAxisAlignment.start,
            children: rowCells,
          ),
        ),
      );
    }

    doc.addPage(
      pw.Page(
        pageFormat: PdfPageFormat.a4,
        margin: const pw.EdgeInsets.all(18),
        build: (ctx) => pw.Column(
          crossAxisAlignment: pw.CrossAxisAlignment.stretch,
          children: rows,
        ),
      ),
    );
  }

  return doc.save();
}

pw.Widget _buildLabelCell({
  required ProductDto product,
  required String barcodeData,
  String? companyName,
}) {
  return pw.Container(
    height: 92,
    padding: const pw.EdgeInsets.symmetric(horizontal: 8, vertical: 6),
    decoration: pw.BoxDecoration(
      border: pw.Border.all(color: PdfColors.grey400, width: 0.7),
      borderRadius: const pw.BorderRadius.all(pw.Radius.circular(4)),
    ),
    child: pw.Column(
      crossAxisAlignment: pw.CrossAxisAlignment.stretch,
      mainAxisAlignment: pw.MainAxisAlignment.spaceBetween,
      children: [
        pw.Column(
          crossAxisAlignment: pw.CrossAxisAlignment.start,
          children: [
            if (companyName != null && companyName.trim().isNotEmpty)
              pw.Text(
                companyName.trim(),
                maxLines: 1,
                style: const pw.TextStyle(
                  fontSize: 6.5,
                  color: PdfColors.grey700,
                ),
              ),
            pw.Text(
              product.productName,
              maxLines: 1,
              style: pw.TextStyle(
                fontSize: 8.5,
                fontWeight: pw.FontWeight.bold,
              ),
            ),
          ],
        ),
        pw.Center(
          child: pw.BarcodeWidget(
            barcode: pw.Barcode.code128(),
            data: barcodeData,
            width: 140,
            height: 28,
            drawText: true,
            textStyle: const pw.TextStyle(fontSize: 6.5),
          ),
        ),
        pw.Row(
          mainAxisAlignment: pw.MainAxisAlignment.spaceBetween,
          children: [
            pw.Text(
              'Code: ${product.productCode.isEmpty ? barcodeData : product.productCode}',
              style: const pw.TextStyle(
                fontSize: 7,
                color: PdfColors.grey800,
              ),
            ),
            pw.Text(
              product.mrp > 0
                  ? 'MRP Rs.${product.mrp.toStringAsFixed(0)} | Rate Rs.${product.salePrice.toStringAsFixed(0)}'
                  : 'Rate Rs.${product.salePrice.toStringAsFixed(2)}',
              style: pw.TextStyle(
                fontSize: 7.5,
                fontWeight: pw.FontWeight.bold,
              ),
            ),
          ],
        ),
      ],
    ),
  );
}
