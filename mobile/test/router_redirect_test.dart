import 'package:crabshare_mobile/app/router.dart';
import 'package:crabshare_mobile/app/routes.dart';
import 'package:crabshare_mobile/core/auth/session.dart';
import 'package:flutter_test/flutter_test.dart';

SessionState _as(List<String> roles) => SessionState(
      token: 't',
      user: AppUser(userId: 1, email: 'a@b.c', fullName: 'Test', roles: roles),
    );

void main() {
  const guest = SessionState();

  test('khách chưa đăng nhập chỉ vào được trang công khai', () {
    expect(redirectFor(guest, Routes.onboarding), isNull);
    expect(redirectFor(guest, Routes.scan), isNull);
    expect(redirectFor(guest, Routes.trace('TR2611ABCD')), isNull);
    expect(redirectFor(guest, Routes.investorHome), Routes.onboarding);
    expect(redirectFor(guest, Routes.operatorToday), Routes.onboarding);
    expect(redirectFor(guest, Routes.qcTasks), Routes.onboarding);
    expect(redirectFor(guest, Routes.customerOrders), Routes.onboarding);
    expect(redirectFor(guest, Routes.payoutAccount), Routes.onboarding);
  });

  test('đăng nhập xong về trang chủ theo vai trò', () {
    expect(redirectFor(_as([Roles.operatorMember]), Routes.login), Routes.operatorToday);
    expect(redirectFor(_as([Roles.qcInspector]), Routes.login), Routes.qcTasks);
    expect(redirectFor(_as([Roles.investor, Roles.customer]), Routes.login), Routes.investorHome);
    expect(redirectFor(_as([Roles.customer]), Routes.login), Routes.customerOrders);
    expect(redirectFor(_as([Roles.platformAdmin]), Routes.login), Routes.unsupported);
  });

  test('không vào được khu vực của vai khác', () {
    expect(redirectFor(_as([Roles.investor]), Routes.operatorToday), Routes.investorHome);
    expect(redirectFor(_as([Roles.operatorMember]), Routes.investorHome), Routes.operatorToday);
    expect(redirectFor(_as([Roles.customer]), Routes.qcTasks), Routes.customerOrders);
    expect(redirectFor(_as([Roles.qcInspector]), Routes.customerOrders), Routes.qcTasks);
    expect(redirectFor(_as([Roles.investor]), Routes.batch('CS-2610-01')), isNull);
    expect(redirectFor(_as([Roles.investor]), Routes.payoutAccount), isNull);
    expect(redirectFor(_as([Roles.operatorMember]), Routes.payoutAccount), isNull);
    expect(redirectFor(_as([Roles.customer]), Routes.payoutAccount), Routes.customerOrders);
  });

  test('người có nhiều vai vào được từng khu của mình', () {
    final both = _as([Roles.investor, Roles.customer]);
    expect(redirectFor(both, Routes.customerOrders), isNull);
    // Nhà đầu tư mở được một đơn bao tiêu của mình, nhưng không vào danh sách đơn của khu khách hàng.
    expect(redirectFor(_as([Roles.investor]), Routes.customerOrder('OD1')), isNull);
    expect(redirectFor(_as([Roles.investor]), Routes.customerOrders), Routes.investorHome);
    expect(redirectFor(both, Routes.investorHome), isNull);
    expect(areasFor(both.user!).map((a) => a.$2), [Routes.investorHome, Routes.customerOrders]);
  });

  test('mã QR xác minh giữ ref qua đăng nhập rồi mở đúng màn', () {
    final link = Uri.parse('crabshare://app/i/kyc?ref=a1b2c3d4e5f6&next=kyc');
    expect(redirectForUri(guest, link), '${Routes.login}?next=kyc&ref=a1b2c3d4e5f6');
    expect(
      redirectForUri(_as([Roles.investor]), Uri.parse('/login?next=kyc&ref=a1b2c3d4e5f6')),
      '${Routes.kyc}?ref=a1b2c3d4e5f6',
    );
    expect(redirectForUri(_as([Roles.investor]), link), isNull);
    expect(
      redirectForUri(_as([Roles.customer]), Uri.parse('/login?next=kyc&ref=a1b2c3d4e5f6')),
      '${Routes.kyc}?ref=a1b2c3d4e5f6',
    );
  });
}
