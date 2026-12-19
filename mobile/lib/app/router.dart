import 'package:flutter_riverpod/flutter_riverpod.dart';
import 'package:go_router/go_router.dart';
import 'package:material_ui/material_ui.dart';

import '../core/auth/session.dart';
import '../features/account/party_profile_page.dart';
import '../features/account/payout_account_page.dart';
import '../features/account/sites_page.dart';
import '../features/auth/forgot_password_page.dart';
import '../features/auth/login_page.dart';
import '../features/auth/profile_setup_page.dart';
import '../features/auth/register_page.dart';
import '../features/auth/terms_sheet.dart';
import '../features/common/grading_standards_page.dart';
import '../features/common/unsupported_role_page.dart';
import '../features/customer/customer_routes.dart';
import '../features/investor/investor_routes.dart';
import '../features/onboarding/onboarding_page.dart';
import '../features/operator/operator_routes.dart';
import '../features/operator/profile/operator_profile_page.dart';
import '../features/qc/qc_routes.dart';
import '../features/trace/trace_routes.dart';
import 'routes.dart';

/// Trang chủ theo vai trò. Người có nhiều vai vào khu ưu tiên trước rồi đổi khu ở tab Tài khoản.
String homeFor(AppUser user) {
  if (user.isOperator) return Routes.operatorToday;
  if (user.isQc) return Routes.qcTasks;
  if (user.isInvestor) return Routes.investorHome;
  if (user.isCustomer) return Routes.customerOrders;
  return Routes.unsupported;
}

/// Các khu mà một người dùng vào được: (nhãn, đường dẫn trang chủ của khu).
/// Tuân thủ tách cổng cứng trên Web `nav.ts`: OperatorMember và Investor không dùng chung cổng.
List<(String, String)> areasFor(AppUser user) => [
  if (user.isOperator) ('Người nuôi', Routes.operatorToday),
  if (user.isQc) ('Nhân viên kiểm phẩm', Routes.qcTasks),
  if (user.isInvestor && !user.isOperator) ('Nhà đầu tư', Routes.investorHome),
  if (user.isCustomer) ('Khách hàng', Routes.customerOrders),
];

/// Giữ mã phiên trên link QR (`?ref=`) khi máy chưa đăng nhập, rồi mở lại đúng màn xác minh.
String? redirectForUri(SessionState session, Uri uri) {
  final path = uri.path;
  final refCode = uri.queryParameters['ref'];
  String keepRef(String location) {
    if (refCode == null || refCode.isEmpty) return location;
    final separator = location.contains('?') ? '&' : '?';
    return '$location${separator}ref=${Uri.encodeQueryComponent(refCode)}';
  }

  if (path == Routes.kyc) {
    if (!session.isSignedIn) return keepRef('${Routes.login}?next=kyc');
    return null;
  }
  if (path == Routes.login &&
      uri.queryParameters['next'] == 'kyc' &&
      session.isSignedIn) {
    return keepRef(Routes.kyc);
  }
  return redirectFor(session, path);
}

/// Quy tắc chuyển trang, tách riêng để viết unit test (`test/router_redirect_test.dart`).
String? redirectFor(SessionState session, String location) {
  final isPublic =
      location == Routes.onboarding ||
      location == Routes.login ||
      location == Routes.register ||
      location == Routes.forgotPassword ||
      location == Routes.resetPassword ||
      location == Routes.terms ||
      location == Routes.standards ||
      location == Routes.scan ||
      location.startsWith('/trace/');
  final user = session.user;
  if (!session.isSignedIn || user == null) {
    return isPublic ? null : Routes.onboarding;
  }
  if (location == Routes.onboarding ||
      location == Routes.login ||
      location == Routes.register ||
      location == Routes.forgotPassword ||
      location == Routes.resetPassword) {
    if (user.operatorOnboardingPending) return Routes.operatorRegister;
    return user.isCustomer && user.customerProfileRequired
        ? Routes.profileSetup
        : homeFor(user);
  }
  if (user.operatorOnboardingPending &&
      location != Routes.operatorRegister &&
      !location.startsWith('/account/') &&
      location != Routes.standards &&
      location != Routes.terms) {
    return Routes.operatorRegister;
  }
  if (user.isCustomer &&
      user.customerProfileRequired &&
      location != Routes.profileSetup &&
      location != Routes.operatorRegister &&
      !location.startsWith('/account/') &&
      !location.startsWith('/trace/') &&
      location != Routes.standards &&
      location != Routes.terms) {
    return Routes.profileSetup;
  }
  if (location.startsWith('/o/') && !user.isOperator) return homeFor(user);
  if (location.startsWith('/q/') && !user.isQc) return homeFor(user);
  if (location.startsWith('/i/') && (!user.isInvestor || user.isOperator)) {
    return homeFor(user);
  }
  // Màn một đơn dùng chung: nhà đầu tư mở đơn bao tiêu của mình ở đó.
  final ownOrder = user.isInvestor &&
      (location.startsWith('${Routes.customerOrders}/') || location.startsWith('/c/claims/'));
  if (location.startsWith('/c/') && !user.isCustomer && !ownOrder) return homeFor(user);
  if (location == Routes.payoutAccount &&
      !user.isInvestor &&
      !user.isOperator) {
    return homeFor(user);
  }
  return null;
}

final routerProvider = Provider<GoRouter>((ref) {
  final refresh = ValueNotifier(0);
  ref.listen(sessionProvider, (previous, next) => refresh.value++);
  ref.onDispose(refresh.dispose);

  return GoRouter(
    initialLocation: Routes.onboarding,
    refreshListenable: refresh,
    redirect: (context, state) =>
        redirectForUri(ref.read(sessionProvider), state.uri),
    routes: [
      GoRoute(
        path: Routes.onboarding,
        builder: (context, state) => const OnboardingPage(),
      ),
      GoRoute(
        path: Routes.login,
        builder: (context, state) => const LoginPage(),
      ),
      GoRoute(
        path: Routes.register,
        builder: (context, state) => const RegisterPage(),
      ),
      GoRoute(
        path: Routes.forgotPassword,
        builder: (context, state) => ForgotPasswordPage(
          initialEmail: state.uri.queryParameters['email'] ?? '',
          initialToken: state.uri.queryParameters['token'] ?? '',
        ),
      ),
      GoRoute(
        path: Routes.resetPassword,
        builder: (context, state) => ForgotPasswordPage(
          initialEmail: state.uri.queryParameters['email'] ?? '',
          initialToken: state.uri.queryParameters['token'] ?? '',
        ),
      ),
      GoRoute(
        path: Routes.terms,
        builder: (context, state) => const TermsPage(),
      ),
      GoRoute(
        path: Routes.standards,
        builder: (context, state) => const GradingStandardsPage(),
      ),
      GoRoute(
        path: Routes.profileSetup,
        builder: (context, state) => const ProfileSetupPage(),
      ),
      GoRoute(
        path: Routes.unsupported,
        builder: (context, state) => const UnsupportedRolePage(),
      ),
      GoRoute(
        path: Routes.payoutAccount,
        builder: (context, state) => const PayoutAccountPage(),
      ),
      GoRoute(
        path: Routes.partyProfile,
        builder: (context, state) => const PartyProfilePage(),
      ),
      GoRoute(
        path: Routes.sites,
        builder: (context, state) => const SitesPage(),
      ),
      GoRoute(
        path: Routes.operatorRegister,
        builder: (context, state) => const OperatorProfilePage(),
      ),
      ...traceRoutes(),
      ...investorRoutes(),
      ...operatorRoutes(),
      ...qcRoutes(),
      ...customerRoutes(),
    ],
  );
});
