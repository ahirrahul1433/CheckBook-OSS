import 'package:checkbook/core/utils/api_date.dart';
import 'package:checkbook/features/sales/domain/invoice_models.dart';
import 'package:checkbook/features/vouchers/domain/voucher_models.dart';
import 'package:flutter_test/flutter_test.dart';

void main() {
  group('v1.4.4-A IST-safe API Date Serialization', () {
    test('formatApiDate formats yyyy-MM-dd without UTC -1 day shift', () {
      expect(formatApiDate(DateTime(2026, 12, 6)), '2026-12-06');
      expect(formatApiDate(DateTime(2026, 12, 6, 23, 59, 59)), '2026-12-06');
      expect(formatApiDate(DateTime(2026, 4, 1)), '2026-04-01');
    });

    test('formatApiDateUtcMidnight preserves calendar day as UTC midnight ISO', () {
      expect(
        formatApiDateUtcMidnight(DateTime(2026, 12, 6)),
        '2026-12-06T00:00:00.000Z',
      );
    });

    test('InvoiceCreateDto and VoucherCreateUpdateDto serialize calendar dates cleanly', () {
      final inv = InvoiceCreateDto(
        financialYearId: 1,
        invoiceType: 'Sales',
        invoiceDate: DateTime(2026, 12, 6),
        dueDate: DateTime(2026, 12, 20),
        partyId: 1,
        items: [
          InvoiceItemCreateDto(
            productId: 1,
            quantity: 1,
            rate: 100,
            gstPercent: 18,
            amount: 118,
            mfgDate: DateTime(2026, 12, 1),
            expiryDate: DateTime(2027, 12, 1),
          ),
        ],
      );
      final invJson = inv.toJson();
      expect(invJson['invoiceDate'], '2026-12-06T00:00:00.000Z');
      expect(invJson['dueDate'], '2026-12-20T00:00:00.000Z');
      final itemJson = (invJson['items'] as List).first as Map<String, dynamic>;
      expect(itemJson['mfgDate'], '2026-12-01T00:00:00.000Z');
      expect(itemJson['expiryDate'], '2027-12-01T00:00:00.000Z');

      final voucher = VoucherCreateUpdateDto(
        financialYearId: 1,
        voucherDate: DateTime(2026, 12, 6),
        voucherType: 'Receipt',
        instrumentDate: DateTime(2026, 12, 7),
        lines: const [
          VoucherLineDto(accountId: 1, debit: 100, credit: 0),
          VoucherLineDto(accountId: 2, debit: 0, credit: 100),
        ],
      );
      final vJson = voucher.toJson();
      expect(vJson['voucherDate'], '2026-12-06T00:00:00.000Z');
      expect(vJson['instrumentDate'], '2026-12-07T00:00:00.000Z');
    });
  });
}
