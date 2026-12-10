import 'package:dio/dio.dart';
import 'package:flutter_riverpod/flutter_riverpod.dart';

import '../api/api_client.dart';
import '../validation/vn_validators.dart';
import 'session.dart';

/// Kết quả gọi `POST /api/auth/google` — hỗ trợ đăng nhập trực tiếp hoặc chọn vai trò 2 bước (PR #328).
class GoogleAuthResult {
  const GoogleAuthResult({
    this.token,
    this.user,
    this.requiresRoleSelection = false,
    this.pendingToken,
    this.email,
    this.fullName,
  });

  final String? token;
  final AppUser? user;
  final bool requiresRoleSelection;
  final String? pendingToken;
  final String? email;
  final String? fullName;

  bool get isSignedIn => !requiresRoleSelection && token != null && user != null;
}

/// Gọi API Features/Auth của backend (`origin/develop` PR #328).
class AuthRepository {
  AuthRepository(this._dio);
  final Dio _dio;

  Future<(String token, AppUser user)> login(
    String email,
    String password,
  ) async {
    final res = await _dio.post<Map<String, dynamic>>(
      '/api/auth/login',
      data: {'email': email.trim(), 'password': password},
    );
    final body = res.data!;
    return (
      body['accessToken'] as String,
      AppUser.fromJson(body['user'] as Map<String, dynamic>),
    );
  }

  Future<(String token, AppUser user)> register({
    required String email,
    required String password,
    required String fullName,
    required String phone,
    required String role, // Customer | Investor | Operator
    String partyType = 'Individual',
  }) async {
    final normalizedPhone = normalizeVnPhone(phone);
    final res = await _dio.post<Map<String, dynamic>>(
      '/api/auth/register',
      data: {
        'email': email.trim(),
        'password': password,
        'fullName': fullName.trim(),
        'phone': normalizedPhone,
        'role': role,
        'partyType': partyType,
      },
    );
    final body = res.data!;
    return (
      body['accessToken'] as String,
      AppUser.fromJson(body['user'] as Map<String, dynamic>),
    );
  }

  /// Bước 1 Google Sign-In: trả ngay phiên nếu tài khoản đã tồn tại (hoặc đã truyền `role`),
  /// ngược lại trả `requiresRoleSelection = true` kèm `pendingToken`.
  Future<GoogleAuthResult> googleLogin({
    required String idToken,
    String? role,
  }) async {
    final res = await _dio.post<Map<String, dynamic>>(
      '/api/auth/google',
      data: {
        'idToken': idToken,
        if (role != null && role.isNotEmpty) 'role': role,
      },
    );
    final body = res.data!;
    final requiresRole = body['requiresRoleSelection'] as bool? ?? false;
    final token = body['accessToken'] as String?;
    final userMap = body['user'] as Map<String, dynamic>?;
    return GoogleAuthResult(
      token: token,
      user: userMap == null ? null : AppUser.fromJson(userMap),
      requiresRoleSelection: requiresRole || token == null || userMap == null,
      pendingToken: body['pendingToken'] as String? ?? body['signupToken'] as String?,
      email: body['email'] as String?,
      fullName: body['fullName'] as String?,
    );
  }

  /// Bước 2 Google Signup khi email chưa có tài khoản.
  Future<(String token, AppUser user)> googleComplete({
    required String pendingToken,
    required String role,
  }) async {
    final res = await _dio.post<Map<String, dynamic>>(
      '/api/auth/google/complete',
      data: {'pendingToken': pendingToken, 'role': role},
    );
    final body = res.data!;
    return (
      body['accessToken'] as String,
      AppUser.fromJson(body['user'] as Map<String, dynamic>),
    );
  }

  Future<String> forgotPassword(String email) async {
    final res = await _dio.post<Map<String, dynamic>>(
      '/api/auth/forgot-password',
      data: {'email': email.trim()},
    );
    return res.data?['message'] as String? ??
        'Nếu email tồn tại, chúng tôi đã gửi hướng dẫn đặt lại mật khẩu.';
  }

  Future<String> verifyResetToken(String token) async {
    final res = await _dio.get<Map<String, dynamic>>(
      '/api/auth/reset-password/verify',
      queryParameters: {'token': token.trim()},
    );
    return res.data?['maskedEmail'] as String? ?? '';
  }

  Future<void> resetPassword({
    required String token,
    required String newPassword,
  }) async {
    await _dio.post<void>(
      '/api/auth/reset-password',
      data: {'token': token.trim(), 'newPassword': newPassword},
    );
  }

  Future<AppUser> fetchMe() async {
    final res = await _dio.get<Map<String, dynamic>>('/api/auth/me');
    return AppUser.fromJson(res.data!);
  }

  /// Làm mới JWT khi người dùng vừa được cấp thêm vai trò (vd: tạo hồ sơ hộ nuôi).
  Future<(String token, AppUser user)> refreshSession() async {
    final res = await _dio.post<Map<String, dynamic>>('/api/auth/refresh');
    final body = res.data!;
    return (
      body['accessToken'] as String,
      AppUser.fromJson(body['user'] as Map<String, dynamic>),
    );
  }
}

final authRepositoryProvider = Provider(
  (ref) => AuthRepository(ref.watch(dioProvider)),
);
