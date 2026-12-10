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
import 'role_welcome_picker.dart';
import 'terms_sheet.dart';

/// Đăng nhập bằng Email/Mật khẩu hoặc Google ID Token (`POST /api/auth/login`, `/api/auth/google`, `/api/auth/google/complete`).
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

  // Trạng thái Google 2 bước khi email Google chưa có tài khoản trên hệ thống.
  GoogleAuthResult? _pendingGoogle;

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

  Future<void> _googleSignInSheet() async {
    final tokenCtrl = TextEditingController();
    final result = await showModalBottomSheet<bool>(
      context: context,
      isScrollControlled: true,
      useSafeArea: true,
      builder: (ctx) => Padding(
        padding: EdgeInsets.fromLTRB(
          20,
          18,
          20,
          20 + MediaQuery.viewInsetsOf(ctx).bottom,
        ),
        child: Column(
          mainAxisSize: MainAxisSize.min,
          crossAxisAlignment: CrossAxisAlignment.stretch,
          children: [
            Text(
              'Tiếp tục với Google',
              style: Theme.of(ctx).textTheme.titleLarge,
            ),
            const SizedBox(height: 6),
            Text(
              'Dán Google ID Token để đăng nhập (nếu là email Google mới, bạn sẽ được chọn vai trò ở bước kế tiếp).',
              style: Theme.of(ctx).textTheme.bodySmall,
            ),
            const SizedBox(height: 12),
            TextField(
              controller: tokenCtrl,
              minLines: 2,
              maxLines: 3,
              decoration: const InputDecoration(
                labelText: 'Google ID Token',
                hintText: 'eyJhbGciOiJSUzI1NiIs...',
              ),
            ),
            const SizedBox(height: 14),
            BrandPillButton(
              label: 'Xác thực Google',
              onPressed: () => Navigator.of(ctx).pop(true),
            ),
          ],
        ),
      ),
    );
    final idToken = tokenCtrl.text.trim();
    tokenCtrl.dispose();
    if (result != true || idToken.isEmpty || !mounted) return;

    setState(() {
      _busy = true;
      _error = null;
    });
    try {
      final authRes = await ref
          .read(authRepositoryProvider)
          .googleLogin(idToken: idToken);
      if (!mounted) return;
      if (authRes.isSignedIn) {
        await ref
            .read(sessionProvider.notifier)
            .signIn(authRes.token!, authRes.user!);
      } else if (authRes.requiresRoleSelection &&
          (authRes.pendingToken?.isNotEmpty ?? false)) {
        setState(() => _pendingGoogle = authRes);
      } else {
        setState(
          () => _error = 'Không lấy được phiên xác thực Google từ máy chủ.',
        );
      }
    } catch (e) {
      if (mounted) setState(() => _error = apiErrorMessage(e));
    } finally {
      if (mounted) setState(() => _busy = false);
    }
  }

  Future<void> _completeGoogleRole(WelcomeRole role) async {
    final pending = _pendingGoogle;
    if (_busy || pending == null || (pending.pendingToken ?? '').isEmpty) return;
    setState(() {
      _busy = true;
      _error = null;
    });
    try {
      final apiRole = role == WelcomeRole.investor ? 'Investor' : 'Customer';
      final (token, user) = await ref
          .read(authRepositoryProvider)
          .googleComplete(
            pendingToken: pending.pendingToken!,
            role: apiRole,
          );
      if (!mounted) return;
      await ref.read(sessionProvider.notifier).signIn(token, user);
      if (!mounted) return;
      if (role == WelcomeRole.operator) {
        context.go(Routes.operatorRegister);
      }
    } catch (e) {
      if (mounted) {
        setState(() {
          _error = apiErrorMessage(e);
          if (_error!.contains('pending_google_token') ||
              _error!.contains('hết hạn')) {
            _pendingGoogle = null;
          }
        });
      }
    } finally {
      if (mounted) setState(() => _busy = false);
    }
  }

  @override
  Widget build(BuildContext context) {
    final resetSuccess =
        GoRouterState.of(context).uri.queryParameters['reset'] == '1';
    final text = Theme.of(context).textTheme;

    if (_pendingGoogle != null) {
      final pending = _pendingGoogle!;
      return AuthShell(
        mode: 'register',
        showModeSwitch: false,
        mascotSpeech:
            'Email Google mới! Chọn vai trò để hoàn tất tạo tài khoản nhé.',
        child: Column(
          crossAxisAlignment: CrossAxisAlignment.stretch,
          children: [
            Text('Chào mừng đến CrabShare', style: text.headlineSmall),
            const SizedBox(height: 10),
            Container(
              padding: const EdgeInsets.all(12),
              decoration: BoxDecoration(
                color: const Color(0xFFF5ECE0),
                borderRadius: BorderRadius.circular(14),
                border: Border.all(color: AppColors.authEdge),
              ),
              child: Row(
                children: [
                  const Icon(
                    Icons.account_circle_outlined,
                    color: AppColors.accentText,
                  ),
                  const SizedBox(width: 10),
                  Expanded(
                    child: Column(
                      crossAxisAlignment: CrossAxisAlignment.start,
                      children: [
                        Text(
                          pending.fullName ?? 'Tài khoản Google',
                          style: const TextStyle(fontWeight: FontWeight.w700),
                        ),
                        if (pending.email != null)
                          Text(
                            pending.email!,
                            style: const TextStyle(
                              fontSize: 12.5,
                              color: AppColors.inkMuted,
                            ),
                          ),
                      ],
                    ),
                  ),
                  TextButton(
                    onPressed: _busy
                        ? null
                        : () => setState(() {
                              _pendingGoogle = null;
                              _error = null;
                            }),
                    child: const Text('Đổi tài khoản'),
                  ),
                ],
              ),
            ),
            const SizedBox(height: 14),
            RoleWelcomePicker(
              subtitle:
                  'Email Google này chưa có tài khoản. Bạn tham gia CrabShare với vai trò nào?',
              disabled: _busy,
              onSelect: _completeGoogleRole,
            ),
            if (_busy) ...[
              const SizedBox(height: 8),
              const Center(child: CircularProgressIndicator()),
            ],
            if (_error != null) ...[
              const SizedBox(height: 8),
              Text(
                _error!,
                style: const TextStyle(
                  color: AppColors.danger,
                  fontWeight: FontWeight.w600,
                ),
              ),
            ],
          ],
        ),
      );
    }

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
            OutlinedButton.icon(
              style: OutlinedButton.styleFrom(
                backgroundColor: const Color(0xFFFFFFFF),
                side: const BorderSide(color: AppColors.authEdge),
                minimumSize: const Size.fromHeight(48),
              ),
              onPressed: _busy ? null : _googleSignInSheet,
              icon: const Icon(Icons.g_mobiledata_rounded, size: 26),
              label: const Text('Tiếp tục với Google'),
            ),
            const SizedBox(height: 14),
            Row(
              children: [
                const Expanded(child: Divider(color: AppColors.authEdge)),
                Padding(
                  padding: const EdgeInsets.symmetric(horizontal: 12),
                  child: Text('hoặc', style: text.bodySmall),
                ),
                const Expanded(child: Divider(color: AppColors.authEdge)),
              ],
            ),
            const SizedBox(height: 14),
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
