import 'package:dio/dio.dart';
import 'package:flutter_riverpod/flutter_riverpod.dart';

import '../api/api_client.dart';
import '../validation/vn_validators.dart';
import 'session.dart';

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
