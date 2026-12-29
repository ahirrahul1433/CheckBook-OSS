import 'package:flutter/services.dart';
import 'package:material_ui/material_ui.dart';
import 'package:url_launcher/url_launcher.dart';
import 'inr_format.dart';

String formatIndianWhatsAppPhone(String rawPhone) {
  var digits = rawPhone.replaceAll(RegExp(r'\D'), '');
  if (digits.length == 11 && digits.startsWith('0')) {
    digits = digits.substring(1);
  }
  if (digits.length == 10) {
    return '91$digits';
  }
  if (digits.length >= 11) {
    return digits;
  }
  return '';
}

String buildInvoiceWhatsAppMessage({
  required String companyName,
  required String invoiceNo,
  required DateTime invoiceDate,
  required double netAmount,
  double? previousBalance,
  String? companyUpiId,
}) {
  final dateStr = invoiceDate.toIso8601String().split('T').first;
  final buf = StringBuffer()
    ..writeln('*$companyName*')
    ..writeln('Invoice No: *$invoiceNo*')
    ..writeln('Date: $dateStr')
    ..writeln('Bill Amount: *${formatInr(netAmount)}*');

  if (previousBalance != null) {
    final totalPayable = previousBalance + netAmount;
    buf
      ..writeln(previousBalance >= 0
          ? 'Previous Balance: ₹${previousBalance.toStringAsFixed(2)}'
          : 'Previous Advance: ₹${previousBalance.abs().toStringAsFixed(2)}')
      ..writeln('Total Payable: *₹${totalPayable.toStringAsFixed(2)}*');
  }

  if (companyUpiId != null && companyUpiId.trim().isNotEmpty) {
    buf.writeln('Pay via UPI: ${companyUpiId.trim()}');
  }
  buf.write('Thank you for your business!');
  return buf.toString();
}

String buildPaymentReminderWhatsAppMessage({
  required String companyName,
  required String partyName,
  required double outstandingAmount,
  String? companyUpiId,
}) {
  final buf = StringBuffer()
    ..writeln('Dear *$partyName*,')
    ..writeln(
        'Gentle payment reminder from *$companyName*.')
    ..writeln(
        'Your current outstanding balance is *${formatInr(outstandingAmount)}*.');
  if (companyUpiId != null && companyUpiId.trim().isNotEmpty) {
    buf.writeln('You can pay conveniently via UPI: ${companyUpiId.trim()}');
  }
  buf.write('Please share payment confirmation once done. Thank you!');
  return buf.toString();
}

Uri buildWhatsAppShareUri({
  required String phone,
  required String message,
}) {
  final formatted = formatIndianWhatsAppPhone(phone);
  final encoded = Uri.encodeComponent(message);
  if (formatted.isEmpty) {
    return Uri.parse('https://wa.me/?text=$encoded');
  }
  return Uri.parse('https://wa.me/$formatted?text=$encoded');
}

Future<void> launchWhatsAppShare(
  BuildContext context, {
  required String phone,
  required String message,
}) async {
  final formatted = formatIndianWhatsAppPhone(phone);
  final uri = buildWhatsAppShareUri(phone: phone, message: message);

  bool launched = false;
  if (formatted.isNotEmpty) {
    try {
      launched = await launchUrl(uri, mode: LaunchMode.externalApplication);
    } catch (_) {
      launched = false;
    }
  }

  if (!launched) {
    await Clipboard.setData(ClipboardData(text: message));
    if (!context.mounted) return;
    ScaffoldMessenger.of(context).showSnackBar(
      SnackBar(
        content: Text(
          formatted.isEmpty
              ? 'No valid mobile number saved — message copied to clipboard.'
              : 'Could not open WhatsApp — message copied to clipboard.',
        ),
      ),
    );
  }
}
