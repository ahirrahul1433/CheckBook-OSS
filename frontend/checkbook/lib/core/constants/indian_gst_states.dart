/// Canonical Indian GST State & Union Territory codes mirroring
/// `src/CheckBook.Application/GST/Constants/GSTConstants.cs`.
class IndianGstState {
  const IndianGstState({
    required this.code,
    required this.name,
    this.isHistorical = false,
    this.notes = '',
  });

  final String code;
  final String name;
  final bool isHistorical;
  final String notes;

  String get displayLabel => '$code - $name';

  String get dropdownLabel =>
      isHistorical ? '$code - $name (Historical)' : '$code - $name';

  @override
  bool operator ==(Object other) =>
      identical(this, other) ||
      other is IndianGstState &&
          runtimeType == other.runtimeType &&
          code == other.code;

  @override
  int get hashCode => code.hashCode;
}

const List<IndianGstState> indianGstStates = <IndianGstState>[
  IndianGstState(code: '01', name: 'Jammu and Kashmir'),
  IndianGstState(code: '02', name: 'Himachal Pradesh'),
  IndianGstState(code: '03', name: 'Punjab'),
  IndianGstState(code: '04', name: 'Chandigarh'),
  IndianGstState(code: '05', name: 'Uttarakhand'),
  IndianGstState(code: '06', name: 'Haryana'),
  IndianGstState(code: '07', name: 'Delhi'),
  IndianGstState(code: '08', name: 'Rajasthan'),
  IndianGstState(code: '09', name: 'Uttar Pradesh'),
  IndianGstState(code: '10', name: 'Bihar'),
  IndianGstState(code: '11', name: 'Sikkim'),
  IndianGstState(code: '12', name: 'Arunachal Pradesh'),
  IndianGstState(code: '13', name: 'Nagaland'),
  IndianGstState(code: '14', name: 'Manipur'),
  IndianGstState(code: '15', name: 'Mizoram'),
  IndianGstState(code: '16', name: 'Tripura'),
  IndianGstState(code: '17', name: 'Meghalaya'),
  IndianGstState(code: '18', name: 'Assam'),
  IndianGstState(code: '19', name: 'West Bengal'),
  IndianGstState(code: '20', name: 'Jharkhand'),
  IndianGstState(code: '21', name: 'Odisha'),
  IndianGstState(code: '22', name: 'Chhattisgarh'),
  IndianGstState(code: '23', name: 'Madhya Pradesh'),
  IndianGstState(code: '24', name: 'Gujarat'),
  IndianGstState(
    code: '25',
    name: 'Daman and Diu',
    isHistorical: true,
    notes:
        'Historical: Merged into 26 (Dadra and Nagar Haveli and Daman and Diu)',
  ),
  IndianGstState(
    code: '26',
    name: 'Dadra and Nagar Haveli and Daman and Diu',
    notes: 'Current merged UT code',
  ),
  IndianGstState(code: '27', name: 'Maharashtra'),
  IndianGstState(
    code: '28',
    name: 'Andhra Pradesh (Old)',
    isHistorical: true,
    notes: 'Historical: Pre-split AP',
  ),
  IndianGstState(code: '29', name: 'Karnataka'),
  IndianGstState(code: '30', name: 'Goa'),
  IndianGstState(code: '31', name: 'Lakshadweep'),
  IndianGstState(code: '32', name: 'Kerala'),
  IndianGstState(code: '33', name: 'Tamil Nadu'),
  IndianGstState(code: '34', name: 'Puducherry'),
  IndianGstState(code: '35', name: 'Andaman and Nicobar Islands'),
  IndianGstState(code: '36', name: 'Telangana'),
  IndianGstState(
    code: '37',
    name: 'Andhra Pradesh (New)',
    notes: 'Current AP after split',
  ),
  IndianGstState(
    code: '38',
    name: 'Ladakh',
    notes: 'Separated from J&K (01)',
  ),
  IndianGstState(code: '97', name: 'Other Territory'),
];

final Map<String, IndianGstState> _statesByCode = <String, IndianGstState>{
  for (final s in indianGstStates) s.code: s,
};

const Map<String, String> _stateNameAliases = <String, String>{
  'andhra pradesh': '37',
  'jammu & kashmir': '01',
  'j&k': '01',
  'orissa': '21',
  'pondicherry': '34',
  'uttaranchal': '05',
  'chattisgarh': '22',
  'new delhi': '07',
  'delhi ncr': '07',
  'daman & diu': '26',
  'dadra & nagar haveli': '26',
  'andaman & nicobar': '35',
  'andaman & nicobar islands': '35',
};

IndianGstState? _findByCode(String? raw) {
  if (raw == null) return null;
  var cleaned = raw.trim();
  if (cleaned.isEmpty) return null;
  if (RegExp(r'^\d$').hasMatch(cleaned)) {
    cleaned = cleaned.padLeft(2, '0');
  }
  return _statesByCode[cleaned];
}

/// Resolves an [IndianGstState] from [stateCode], [gstin] prefix, or [stateName].
/// Also heals legacy records where a 2-digit code (e.g. `'24'`) was stored in
/// `state` while `stateCode` remained blank.
IndianGstState? resolveIndianGstState({
  String? stateCode,
  String? stateName,
  String? gstin,
}) {
  final byCode = _findByCode(stateCode);
  if (byCode != null) return byCode;

  if (gstin != null) {
    final g = gstin.trim().toUpperCase();
    if (g.length >= 2) {
      final byGstin = _findByCode(g.substring(0, 2));
      if (byGstin != null) return byGstin;
    }
  }

  if (stateName != null) {
    final raw = stateName.trim();
    if (raw.isNotEmpty) {
      final asCode = _findByCode(raw);
      if (asCode != null) return asCode;

      final labelCodeMatch = RegExp(r'^(\d{1,2})\s*[-–—]\s*').firstMatch(raw);
      if (labelCodeMatch != null) {
        final fromLabel = _findByCode(labelCodeMatch.group(1));
        if (fromLabel != null) return fromLabel;
      }

      final lower = raw.toLowerCase();
      for (final s in indianGstStates) {
        if (s.name.toLowerCase() == lower) return s;
      }

      final aliasCode = _stateNameAliases[lower];
      if (aliasCode != null) return _statesByCode[aliasCode];

      for (final s in indianGstStates) {
        if (!s.isHistorical && s.name.toLowerCase().startsWith(lower)) {
          return s;
        }
      }
      for (final s in indianGstStates) {
        if (s.name.toLowerCase().startsWith(lower)) {
          return s;
        }
      }
    }
  }

  return null;
}
