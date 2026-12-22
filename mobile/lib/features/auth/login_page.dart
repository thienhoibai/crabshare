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
import 'demo_accounts.dart';
import 'terms_sheet.dart';

/// Đăng nhập bằng Email/Mật khẩu (`POST /api/auth/login`).
class LoginPage extends ConsumerStatefulWidget {
  const LoginPage({super.key});

  @override
  ConsumerState<LoginPage> createState() => _LoginPageState();
}

class _LoginPageState extends ConsumerState<LoginPage> {
  final _formKey = GlobalKey<FormState>();
  final _email = TextEditingController();
  final _password = TextEditingController();
  bool _busy = false;
  bool _obscure = true;
  String? _error;

  @override
  void dispose() {
    _email.dispose();
    _password.dispose();
    super.dispose();
  }

  Future<void> _submit() async {
    if (_busy || !_formKey.currentState!.validate()) return;
    setState(() {
      _busy = true;
      _error = null;
    });
    try {
      final (token, user) = await ref
          .read(authRepositoryProvider)
          .login(_email.text.trim(), _password.text);
      if (!mounted) return;
      await ref.read(sessionProvider.notifier).signIn(token, user);
    } catch (e) {
      if (mounted) setState(() => _error = apiErrorMessage(e));
    } finally {
      if (mounted) setState(() => _busy = false);
    }
  }

  @override
  Widget build(BuildContext context) {
    final resetSuccess =
        GoRouterState.of(context).uri.queryParameters['reset'] == '1';
    final text = Theme.of(context).textTheme;

    return AuthShell(
      mode: 'login',
      mascotSpeech:
          'Chào bạn! Đăng nhập để theo dõi nhật ký nuôi, chi phí và kết quả quyết toán từng lô.',
      child: Form(
        key: _formKey,
        child: Column(
          crossAxisAlignment: CrossAxisAlignment.stretch,
          children: [
            Text('Chào mừng trở lại', style: text.headlineMedium),
            const SizedBox(height: 6),
            if (resetSuccess) ...[
              Container(
                padding: const EdgeInsets.all(12),
                margin: const EdgeInsets.only(bottom: 12),
                decoration: BoxDecoration(
                  color: AppColors.success.withValues(alpha: 0.12),
                  borderRadius: BorderRadius.circular(12),
                ),
                child: const Text(
                  'Đã đặt lại mật khẩu thành công. Vui lòng đăng nhập bằng mật khẩu mới.',
                  style: TextStyle(
                    color: AppColors.success,
                    fontWeight: FontWeight.w600,
                    fontSize: 13,
                  ),
                ),
              ),
            ],
            const Text('Email', style: TextStyle(fontWeight: FontWeight.w600)),
            const SizedBox(height: 6),
            TextFormField(
              controller: _email,
              keyboardType: TextInputType.emailAddress,
              autofillHints: const [AutofillHints.email],
              decoration: const InputDecoration(
                hintText: 'Nhập địa chỉ email',
                fillColor: Color(0xFFFFFDF9),
                prefixIcon: Icon(Icons.mail_outline_rounded),
              ),
              validator: (v) =>
                  isValidEmail(v ?? '') ? null : 'Nhập địa chỉ email hợp lệ',
            ),
            const SizedBox(height: 12),
            Row(
              mainAxisAlignment: MainAxisAlignment.spaceBetween,
              children: [
                const Text(
                  'Mật khẩu',
                  style: TextStyle(fontWeight: FontWeight.w600),
                ),
                TextButton(
                  style: TextButton.styleFrom(
                    minimumSize: const Size(0, 32),
                    padding: const EdgeInsets.symmetric(horizontal: 6),
                  ),
                  onPressed: () {
                    final email = _email.text.trim();
                    context.push(
                      email.isEmpty
                          ? Routes.forgotPassword
                          : '${Routes.forgotPassword}?email=${Uri.encodeQueryComponent(email)}',
                    );
                  },
                  child: const Text('Quên mật khẩu?'),
                ),
              ],
            ),
            TextFormField(
              controller: _password,
              obscureText: _obscure,
              autofillHints: const [AutofillHints.password],
              onFieldSubmitted: (_) => _submit(),
              decoration: InputDecoration(
                hintText: 'Nhập mật khẩu',
                fillColor: const Color(0xFFFFFDF9),
                prefixIcon: const Icon(Icons.lock_outline_rounded),
                suffixIcon: IconButton(
                  icon: Icon(
                    _obscure
                        ? Icons.visibility_outlined
                        : Icons.visibility_off_outlined,
                  ),
                  onPressed: () => setState(() => _obscure = !_obscure),
                ),
              ),
              validator: (v) => (v == null || v.length < 8)
                  ? 'Mật khẩu tối thiểu 8 ký tự'
                  : null,
            ),
            if (_error != null) ...[
              const SizedBox(height: 12),
              Text(
                _error!,
                style: const TextStyle(
                  color: AppColors.danger,
                  fontWeight: FontWeight.w600,
                ),
              ),
            ],
            const SizedBox(height: 18),
            BrandPillButton(
              label: _busy ? 'Đang đăng nhập…' : 'Đăng nhập',
              busy: _busy,
              onPressed: _submit,
            ),
            const SizedBox(height: 12),
            Wrap(
              alignment: WrapAlignment.center,
              crossAxisAlignment: WrapCrossAlignment.center,
              children: [
                const Text(
                  'Bằng việc tiếp tục, bạn đồng ý với ',
                  style: TextStyle(fontSize: 12.5, color: AppColors.inkMuted),
                ),
                GestureDetector(
                  onTap: () => showTermsAgreementSheet(context),
                  child: const Text(
                    'Điều khoản sử dụng.',
                    style: TextStyle(
                      fontSize: 12.5,
                      color: AppColors.accentText,
                      fontWeight: FontWeight.w700,
                      decoration: TextDecoration.underline,
                    ),
                  ),
                ),
              ],
            ),
            if (showDemoAccounts) ...[
              const SizedBox(height: 18),
              const Divider(color: AppColors.authEdge),
              const SizedBox(height: 8),
              Text(
                'Tài khoản mẫu (chế độ phát triển · MK: $demoPassword)',
                style: text.bodySmall,
              ),
              const SizedBox(height: 8),
              Wrap(
                spacing: 8,
                runSpacing: 8,
                children: [
                  for (final a in demoAccounts)
                    ActionChip(
                      label: Text(a.label),
                      backgroundColor: Colors.white,
                      side: const BorderSide(color: AppColors.authEdge),
                      onPressed: _busy
                          ? null
                          : () {
                              _email.text = a.email;
                              _password.text = demoPassword;
                              _submit();
                            },
                    ),
                ],
              ),
            ],
          ],
        ),
      ),
    );
  }
}
