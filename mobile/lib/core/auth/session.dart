import 'dart:convert';

import 'package:flutter_riverpod/flutter_riverpod.dart';
import 'package:flutter_secure_storage/flutter_secure_storage.dart';

/// Vai trò — trùng với backend (Common/Auth/Roles.cs).
abstract final class Roles {
  static const investor = 'Investor';
  static const customer = 'Customer';
  static const operatorMember = 'OperatorMember';
  static const platformAdmin = 'PlatformAdmin';
  static const evidenceReviewer = 'EvidenceReviewer';
  static const qcInspector = 'QcInspector';
}

class AppUser {
  const AppUser({
    required this.userId,
    required this.email,
    required this.fullName,
    required this.roles,
    this.operatorId,
    this.phone,
    this.customerProfileRequired = false,
    this.operatorOnboardingPending = false,
  });

  final int userId;
  final String email;
  final String fullName;
  final List<String> roles;
  final int? operatorId;
  final String? phone;
  final bool customerProfileRequired;
  final bool operatorOnboardingPending;

  bool get isOperator => roles.contains(Roles.operatorMember);
  bool get isInvestor => roles.contains(Roles.investor);
  bool get isQc => roles.contains(Roles.qcInspector);
  bool get isCustomer => roles.contains(Roles.customer);

  AppUser copyWith({
    int? userId,
    String? email,
    String? fullName,
    List<String>? roles,
    int? operatorId,
    String? phone,
    bool? customerProfileRequired,
    bool? operatorOnboardingPending,
  }) => AppUser(
    userId: userId ?? this.userId,
    email: email ?? this.email,
    fullName: fullName ?? this.fullName,
    roles: roles ?? this.roles,
    operatorId: operatorId ?? this.operatorId,
    phone: phone ?? this.phone,
    customerProfileRequired:
        customerProfileRequired ?? this.customerProfileRequired,
    operatorOnboardingPending:
        operatorOnboardingPending ?? this.operatorOnboardingPending,
  );

  factory AppUser.fromJson(Map<String, dynamic> json) => AppUser(
    userId: (json['userId'] as num).toInt(),
    email: json['email'] as String,
    fullName: json['fullName'] as String,
    roles: (json['roles'] as List).cast<String>(),
    operatorId: (json['operatorId'] as num?)?.toInt(),
    phone: json['phone'] as String?,
    customerProfileRequired: json['customerProfileRequired'] as bool? ?? false,
    operatorOnboardingPending:
        json['operatorOnboardingPending'] as bool? ?? false,
  );

  Map<String, dynamic> toJson() => {
    'userId': userId,
    'email': email,
    'fullName': fullName,
    'roles': roles,
    'operatorId': operatorId,
    'phone': phone,
    'customerProfileRequired': customerProfileRequired,
    'operatorOnboardingPending': operatorOnboardingPending,
  };
}

class SessionState {
  const SessionState({this.token, this.user});
  final String? token;
  final AppUser? user;
  bool get isSignedIn => token != null && user != null;
}

/// Phiên đăng nhập. Token lưu trong secure storage (Keychain/Keystore) để mở lại app không phải đăng nhập.
class SessionController extends Notifier<SessionState> {
  SessionController([this._initial = const SessionState()]);

  static const _storage = FlutterSecureStorage();
  static const _key = 'crabshare.session';
  final SessionState _initial;

  @override
  SessionState build() => _initial;

  /// Đọc phiên đã lưu, gọi một lần trong main() trước runApp.
  static Future<SessionState> restore() async {
    try {
      final raw = await _storage.read(key: _key);
      if (raw == null) return const SessionState();
      final json = jsonDecode(raw) as Map<String, dynamic>;
      return SessionState(
        token: json['token'] as String?,
        user: AppUser.fromJson(json['user'] as Map<String, dynamic>),
      );
    } catch (_) {
      return const SessionState();
    }
  }

  Future<void> signIn(String token, AppUser user) async {
    if (ref.mounted) state = SessionState(token: token, user: user);
    try {
      await _storage.write(
        key: _key,
        value: jsonEncode({'token': token, 'user': user.toJson()}),
      );
    } catch (_) {
      /* Bỏ qua lỗi Web Crypto khi mở Flutter Web qua HTTP LAN không phải HTTPS. */
    }
  }

  Future<void> updateUser(AppUser user) async {
    final token = state.token;
    if (token == null) return;
    await signIn(token, user);
  }

  Future<void> signOut() async {
    state = const SessionState();
    try {
      await _storage.delete(key: _key);
    } catch (_) {
      /* Bỏ qua lỗi Web Crypto trên trình duyệt HTTP LAN. */
    }
  }
}

final sessionProvider = NotifierProvider<SessionController, SessionState>(
  SessionController.new,
);
