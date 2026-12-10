/// Bộ quy tắc kiểm tra hợp lệ đồng bộ 100% giữa Web (`origin/develop`) và Backend `AuthValidation`.
library;

/// Chuẩn hoá số điện thoại Việt Nam (loại bỏ khoảng trắng, dấu chấm, ngoặc, gạch ngang).
String normalizeVnPhone(String raw) =>
    raw.trim().replaceAll(RegExp(r'[\s().\-]'), '');

final _vnPhoneRe = RegExp(r'^(?:0|\+84)[1-9][0-9]{8,9}$');
final _emailRe = RegExp(r'^[^\s@]+@[^\s@]+\.[^\s@]{2,}$');
final _accountNoRe = RegExp(r'^[0-9]{4,30}$');

bool isValidVnPhone(String raw) => _vnPhoneRe.hasMatch(normalizeVnPhone(raw));

bool isValidEmail(String raw) {
  final value = raw.trim();
  return value.isNotEmpty && value.length <= 254 && _emailRe.hasMatch(value);
}

bool isValidAccountNo(String raw) => _accountNoRe.hasMatch(raw.trim());

/// Kiểm tra MST / mã định danh theo loại hình đối tác (TT 90/2026/TT-BTC):
/// - `Company`: 10 chữ số
/// - `Household` / `Individual`: 12 chữ số định danh cá nhân
bool isValidTaxCode(String raw, {required String partyType}) {
  final trimmed = raw.trim();
  final len = partyType == 'Company' ? 10 : 12;
  return RegExp('^\\d{$len}\$').hasMatch(trimmed);
}

/// 30 mã ngân hàng NAPAS / VietQR được Backend & Web hỗ trợ.
const List<({String code, String name})> vnBanks = [
  (code: 'VCB', name: 'Vietcombank'),
  (code: 'BIDV', name: 'BIDV'),
  (code: 'ICB', name: 'VietinBank'),
  (code: 'VBA', name: 'Agribank'),
  (code: 'TCB', name: 'Techcombank'),
  (code: 'MB', name: 'MB Bank'),
  (code: 'ACB', name: 'ACB'),
  (code: 'VPB', name: 'VPBank'),
  (code: 'TPB', name: 'TPBank'),
  (code: 'STB', name: 'Sacombank'),
  (code: 'HDB', name: 'HDBank'),
  (code: 'VIB', name: 'VIB'),
  (code: 'SHB', name: 'SHB'),
  (code: 'OCB', name: 'OCB'),
  (code: 'MSB', name: 'MSB'),
  (code: 'LPB', name: 'LPBank'),
  (code: 'SEAB', name: 'SeABank'),
  (code: 'EIB', name: 'Eximbank'),
  (code: 'NAB', name: 'Nam A Bank'),
  (code: 'BAB', name: 'Bac A Bank'),
  (code: 'ABB', name: 'ABBank'),
  (code: 'VAB', name: 'VietABank'),
  (code: 'BVB', name: 'BVBank'),
  (code: 'KLB', name: 'KienlongBank'),
  (code: 'PGB', name: 'PGBank'),
  (code: 'SCB', name: 'SCB'),
  (code: 'NCB', name: 'NCB'),
  (code: 'CAKE', name: 'CAKE by VPBank'),
  (code: 'UBANK', name: 'Ubank by VPBank'),
  (code: 'TIMO', name: 'Timo'),
];

const Map<String, String> _bankAliases = {
  'CTG': 'ICB',
  'VIETINBANK': 'ICB',
  'AGRIBANK': 'VBA',
  'MBBANK': 'MB',
};

String normalizeBankCode(String raw) {
  final upper = raw.trim().toUpperCase();
  return _bankAliases[upper] ?? upper;
}

bool isSupportedBankCode(String raw) {
  final code = normalizeBankCode(raw);
  return vnBanks.any((b) => b.code == code);
}
