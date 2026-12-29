import 'package:checkbook/features/reports/domain/report_models.dart';
import 'package:flutter_test/flutter_test.dart';

void main() {
  group('v1.6-G1 Gstr2bReconciliationRowDto', () {
    test('fromJson preserves backward compatibility when documentType and matchNote are omitted', () {
      final row = Gstr2bReconciliationRowDto.fromJson({
        'status': 'Matched',
        'supplierGstin': '24AAACA1234A1Z5',
        'supplierName': 'Alpha Suppliers',
        'invoiceNo': 'PUR-001',
        'gstr2bInvoiceNo': 'PUR-001',
        'invoiceDate': '2026-07-10',
        'booksInvoiceId': 101,
        'booksTaxable': 10000,
        'booksCgst': 900,
        'booksSgst': 900,
        'booksIgst': 0,
        'booksTotalTax': 1800,
        'gstr2bTaxable': 10000,
        'gstr2bCgst': 900,
        'gstr2bSgst': 900,
        'gstr2bIgst': 0,
        'gstr2bTotalTax': 1800,
        'taxableDifference': 0,
        'taxDifference': 0,
        'imsAction': 'Pending',
      });

      expect(row.documentType, 'B2B');
      expect(row.matchNote, isNull);
      expect(row.status, 'Matched');
      expect(row.booksTotalTax, 1800.0);
    });

    test('fromJson parses CDNR documentType and matchNote and preserves them on copyWith', () {
      final row = Gstr2bReconciliationRowDto.fromJson({
        'status': 'Matched',
        'supplierGstin': '24AAACB5678B1Z2',
        'supplierName': 'Beta Distributors',
        'invoiceNo': 'PR-001',
        'gstr2bInvoiceNo': 'CN-2026-01',
        'booksInvoiceId': 102,
        'booksTaxable': -2000,
        'booksCgst': -180,
        'booksSgst': -180,
        'booksIgst': 0,
        'booksTotalTax': -360,
        'gstr2bTaxable': -2000,
        'gstr2bCgst': -180,
        'gstr2bSgst': -180,
        'gstr2bIgst': 0,
        'gstr2bTotalTax': -360,
        'taxableDifference': 0,
        'taxDifference': 0,
        'imsAction': 'Pending',
        'documentType': 'CDNR',
        'matchNote': 'Matched by GSTIN + Amount (Inv No differs)',
      });

      expect(row.documentType, 'CDNR');
      expect(row.matchNote, 'Matched by GSTIN + Amount (Inv No differs)');

      final updated = row.copyWith(imsAction: 'Accepted');
      expect(updated.imsAction, 'Accepted');
      expect(updated.documentType, 'CDNR');
      expect(updated.matchNote, 'Matched by GSTIN + Amount (Inv No differs)');
    });
  });
}
