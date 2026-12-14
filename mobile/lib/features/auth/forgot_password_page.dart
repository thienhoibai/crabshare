import 'dart:async';

import 'package:flutter_riverpod/flutter_riverpod.dart';
import 'package:go_router/go_router.dart';
import 'package:material_ui/material_ui.dart';

import '../../app/routes.dart';
import '../../app/theme/app_theme.dart';
import '../../core/api/api_client.dart';
import '../../core/auth/auth_repository.dart';
import '../../core/auth/session.dart';
import '../../core/validation/vn_validators.dart';
import '../../shared/widgets/app_ui.dart';
import 'auth_shell.dart';

/// Màn Quên mật khẩu & Đặt lại mật khẩu đồng bộ Web `ForgotPasswordPage` / `ResetPasswordPage`.
class ForgotPasswordPage extends ConsumerStatefulWidget {
  const ForgotPasswordPage({
    super.key,
    this.initialEmail = '',
    this.initialToken = '',
  });

  final String initialEmail;
  final String initialToken;

  @override
  ConsumerState<ForgotPasswordPage> createState() => _ForgotPasswordPageState();
}

class _ForgotPasswordPageState extends ConsumerState<ForgotPasswordPage> {
  final _emailCtrl = TextEditingController();
  final _tokenCtrl = TextEditingController();
  final _newPassCtrl = TextEditingController();
  final _confirmCtrl = TextEditingController();

  bool _resetMode = false;
  bool _busy = false;
  bool _obscure = true;
  int _cooldown = 0;
  Timer? _timer;
  String? _maskedEmail;
  String? _message;
  String? _error;

  @override
  void initState() {
    super.initState();
    _emailCtrl.text = widget.initialEmail;
    if (widget.initialToken.isNotEmpty) {
      _tokenCtrl.text = widget.initialToken;
      _resetMode = true;
      _verifyToken();
    }
  }

  @override
  void dispose() {
    _timer?.cancel();
    _emailCtrl.dispose();
    _tokenCtrl.dispose();
    _newPassCtrl.dispose();
    _confirmCtrl.dispose();
    super.dispose();
  }

  void _startCooldown() {
    _timer?.cancel();
    setState(() => _cooldown = 60);
    _timer = Timer.periodic(const Duration(seconds: 1), (t) {
      if (!mounted) {
        t.cancel();
        return;
      }
      if (_cooldown <= 1) {
        t.cancel();
        setState(() => _cooldown = 0);
      } else {
        setState(() => _cooldown--);
      }
    });
  }

  Future<void> _sendResetLink() async {
    if (_busy || _cooldown > 0) return;
    final email = _emailCtrl.text.trim();
    if (!isValidEmail(email)) {
      setState(() => _error = 'Nhập địa chỉ email hợp lệ.');
      return;
    }
    setState(() {
      _busy = true;
      _error = null;
      _message = null;
    });
    try {
      final msg = await ref.read(authRepositoryProvider).forgotPassword(email);
      if (!mounted) return;
      _startCooldown();
      setState(() => _message = msg);
    } catch (e) {
      if (mounted) setState(() => _error = apiErrorMessage(e));
    } finally {
      if (mounted) setState(() => _busy = false);
    }
  }

  Future<void> _verifyToken() async {
    final token = _tokenCtrl.text.trim();
    if (token.isEmpty || _busy) return;
    setState(() {
      _busy = true;
      _error = null;
    });
    try {
      final masked = await ref
          .read(authRepositoryProvider)
          .verifyResetToken(token);
      if (!mounted) return;
      setState(() => _maskedEmail = masked);
    } catch (e) {
      if (mounted) setState(() => _error = apiErrorMessage(e));
    } finally {
      if (mounted) setState(() => _busy = false);
    }
  }

  Future<void> _submitReset() async {
    if (_busy) return;
    final token = _tokenCtrl.text.trim();
    final pass = _newPassCtrl.text;
    final confirm = _confirmCtrl.text;
    if (token.isEmpty) {
      setState(() => _error = 'Nhập mã khôi phục từ email.');
      return;
    }
    if (pass.length < 8 || pass.length > 100) {
      setState(() => _error = 'Mật khẩu mới cần từ 8 đến 100 ký tự.');
      return;
    }
    if (pass != confirm) {
      setState(() => _error = 'Mật khẩu xác nhận không khớp.');
      return;
    }
    setState(() {
      _busy = true;
      _error = null;
    });
    try {
      await ref
          .read(authRepositoryProvider)
          .resetPassword(token: token, newPassword: pass);
      await ref.read(sessionProvider.notifier).signOut();
      if (!mounted) return;
      context.go('${Routes.login}?reset=1');
    } catch (e) {
      if (mounted) setState(() => _error = apiErrorMessage(e));
    } finally {
      if (mounted) setState(() => _busy = false);
    }
  }

  @override
  Widget build(BuildContext context) {
    final text = Theme.of(context).textTheme;
    return AuthShell(
      mode: 'login',
      showModeSwitch: false,
      mascotSpeech: _resetMode
          ? 'Nhập mã khôi phục và đặt mật khẩu mới an toàn nhé.'
          : 'Nhập email đăng ký để nhận liên kết khôi phục mật khẩu (hiệu lực 30 phút).',
      child: Column(
        crossAxisAlignment: CrossAxisAlignment.stretch,
        children: [
          Row(
            children: [
              IconButton(
                onPressed: () => context.go(Routes.login),
                icon: const Icon(Icons.arrow_back_rounded),
              ),
              Expanded(
                child: Text(
                  _resetMode ? 'Đặt lại mật khẩu' : 'Quên mật khẩu',
                  style: text.headlineSmall,
                ),
              ),
            ],
          ),
          const SizedBox(height: 8),
          SegmentedButton<bool>(
            segments: const [
              ButtonSegment(value: false, label: Text('Gửi liên kết')),
              ButtonSegment(value: true, label: Text('Đã có mã')),
            ],
            selected: {_resetMode},
            onSelectionChanged: (s) => setState(() {
              _resetMode = s.first;
              _error = null;
            }),
          ),
          const SizedBox(height: 16),
          if (!_resetMode) ...[
            TextField(
              controller: _emailCtrl,
              keyboardType: TextInputType.emailAddress,
              decoration: const InputDecoration(
                labelText: 'Email tài khoản',
                fillColor: Color(0xFFFFFDF9),
              ),
            ),
            if (_message != null) ...[
              const SizedBox(height: 12),
              Container(
                padding: const EdgeInsets.all(12),
                decoration: BoxDecoration(
                  color: AppColors.success.withValues(alpha: 0.12),
                  borderRadius: BorderRadius.circular(12),
                ),
                child: Text(
                  _message!,
                  style: const TextStyle(
                    color: AppColors.success,
                    fontWeight: FontWeight.w600,
                    fontSize: 13,
                  ),
                ),
              ),
            ],
            if (_error != null) ...[
              const SizedBox(height: 10),
              Text(_error!, style: const TextStyle(color: AppColors.danger)),
            ],
            const SizedBox(height: 16),
            BrandPillButton(
              label: _cooldown > 0
                  ? 'Gửi lại sau ${_cooldown}s'
                  : 'Gửi liên kết khôi phục',
              busy: _busy,
              onPressed: _cooldown > 0 ? null : _sendResetLink,
            ),
          ] else ...[
            if (_maskedEmail != null && _maskedEmail!.isNotEmpty) ...[
              Text(
                'Đặt mật khẩu mới cho tài khoản $_maskedEmail.',
                style: const TextStyle(
                  fontWeight: FontWeight.w600,
                  color: AppColors.ink,
                ),
              ),
              const SizedBox(height: 10),
            ],
            TextField(
              controller: _tokenCtrl,
              decoration: InputDecoration(
                labelText: 'Mã token khôi phục',
                fillColor: const Color(0xFFFFFDF9),
                suffixIcon: TextButton(
                  onPressed: _busy ? null : _verifyToken,
                  child: const Text('Kiểm tra'),
                ),
              ),
            ),
            const SizedBox(height: 12),
            TextField(
              controller: _newPassCtrl,
              obscureText: _obscure,
              decoration: InputDecoration(
                labelText: 'Mật khẩu mới (8–100 ký tự)',
                fillColor: const Color(0xFFFFFDF9),
                suffixIcon: IconButton(
                  icon: Icon(
                    _obscure
                        ? Icons.visibility_outlined
                        : Icons.visibility_off_outlined,
                  ),
                  onPressed: () => setState(() => _obscure = !_obscure),
                ),
              ),
            ),
            const SizedBox(height: 12),
            TextField(
              controller: _confirmCtrl,
              obscureText: _obscure,
              decoration: const InputDecoration(
                labelText: 'Xác nhận mật khẩu mới',
                fillColor: Color(0xFFFFFDF9),
              ),
            ),
            if (_error != null) ...[
              const SizedBox(height: 10),
              Text(_error!, style: const TextStyle(color: AppColors.danger)),
            ],
            const SizedBox(height: 16),
            BrandPillButton(
              label: 'Xác nhận đặt lại mật khẩu',
              busy: _busy,
              onPressed: _submitReset,
            ),
          ],
        ],
      ),
    );
  }
}
