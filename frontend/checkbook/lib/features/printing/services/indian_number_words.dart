const List<String> _ones = [
  '',
  'One',
  'Two',
  'Three',
  'Four',
  'Five',
  'Six',
  'Seven',
  'Eight',
  'Nine',
  'Ten',
  'Eleven',
  'Twelve',
  'Thirteen',
  'Fourteen',
  'Fifteen',
  'Sixteen',
  'Seventeen',
  'Eighteen',
  'Nineteen',
];

const List<String> _tens = [
  '',
  '',
  'Twenty',
  'Thirty',
  'Forty',
  'Fifty',
  'Sixty',
  'Seventy',
  'Eighty',
  'Ninety',
];

String _twoDigits(int n) {
  if (n < 20) return _ones[n];
  final t = _tens[n ~/ 10];
  final o = _ones[n % 10];
  return o.isEmpty ? t : '$t $o';
}

String _threeDigits(int n) {
  if (n == 0) return '';
  if (n < 100) return _twoDigits(n);
  final h = '${_ones[n ~/ 100]} Hundred';
  final rem = n % 100;
  return rem == 0 ? h : '$h ${_twoDigits(rem)}';
}

String _intToIndianWords(int n) {
  if (n == 0) return 'Zero';
  final parts = <String>[];

  final crore = n ~/ 10000000;
  var rem = n % 10000000;
  if (crore > 0) {
    parts.add('${_intToIndianWords(crore)} Crore');
  }

  final lakh = rem ~/ 100000;
  rem = rem % 100000;
  if (lakh > 0) {
    parts.add('${_twoDigits(lakh)} Lakh');
  }

  final thousand = rem ~/ 1000;
  rem = rem % 1000;
  if (thousand > 0) {
    parts.add('${_twoDigits(thousand)} Thousand');
  }

  if (rem > 0) {
    parts.add(_threeDigits(rem));
  }

  return parts.join(' ');
}

/// Converts a numeric INR [amount] into Indian Rupees words
/// (e.g. `Rupees Twelve Thousand Five Hundred Only`).
String amountToIndianWords(double amount) {
  final absVal = amount.abs();
  final totalPaise = (absVal * 100).round();
  final rupees = totalPaise ~/ 100;
  final paise = totalPaise % 100;

  final rupeeWords = _intToIndianWords(rupees);
  if (paise == 0) {
    return 'Rupees $rupeeWords Only';
  }
  final paiseWords = _twoDigits(paise);
  return 'Rupees $rupeeWords and Paise $paiseWords Only';
}
