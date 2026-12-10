import 'package:dio/dio.dart';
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
import 'role_welcome_picker.dart';
import 'terms_sheet.dart';

/// Đăng ký 2 bước đồng bộ Web `RegisterPage.tsx` (`origin/develop` PR #315 / #328):
/// 1) Chọn vai trò trên `RoleWelcomePicker` (Khách hàng mua sỉ / Nhà đầu tư cá nhân / Chủ trại nuôi)
/// 2) Nhập thông tin hoặc Google Sign-In 1 chạm, bắt buộc mở đọc `TermsSheet` trước khi tick đồng ý.
class RegisterPage extends ConsumerStatefulWidget {
  const RegisterPage({super.key});

  @override
  ConsumerState<RegisterPage> createState() => _RegisterPageState();
}

class _RegisterPageState extends ConsumerState<RegisterPage> {
  final _formKey = GlobalKey<FormState>();
  final _name = TextEditingController();
  final _phone = TextEditingController();
  final _email = TextEditingController();
  final _password = TextEditingController();
  final _phoneFocus = FocusNode();

  WelcomeRole? _selectedRole;
  bool _obscure = true;
  bool _termsRead = false;
  bool _termsAccepted = false;
  bool _busy = false;
  String? _phoneTakenValue;
  String? _error;

  @override
  void dispose() {
    _name.dispose();
    _phone.dispose();
    _email.dispose();
    _password.dispose();
    _phoneFocus.dispose();
    super.dispose();
  }

  Future<void> _openTerms() async {
    final agreed = await showTermsAgreementSheet(context);
    if (!mounted) return;
    setState(() {
      _termsRead = true;
      if (agreed == true) _termsAccepted = true;
    });
  }

  Future<void> _googleQuickRegister() async {
    final role = _selectedRole;
    if (role == null || _busy) return;
    final tokenCtrl = TextEditingController();
    final ok = await showModalBottomSheet<bool>(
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
              'Đăng ký nhanh bằng Google',
              style: Theme.of(ctx).textTheme.titleLarge,
            ),
            const SizedBox(height: 6),
            Text(
              'Vai trò đã chọn: ${role.label}. Đăng ký nhanh bằng Google cũng áp dụng Điều khoản sử dụng.',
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
              label: 'Tạo tài khoản với Google',
              onPressed: () => Navigator.of(ctx).pop(true),
            ),
          ],
        ),
      ),
    );
    final idToken = tokenCtrl.text.trim();
    tokenCtrl.dispose();
    if (ok != true || idToken.isEmpty || !mounted) return;

    setState(() {
      _busy = true;
      _error = null;
    });
    try {
      final apiRole = role == WelcomeRole.investor ? 'Investor' : 'Customer';
      final res = await ref
          .read(authRepositoryProvider)
          .googleLogin(idToken: idToken, role: apiRole);
      if (!mounted) return;
      if (res.isSignedIn) {
        await ref.read(sessionProvider.notifier).signIn(res.token!, res.user!);
        if (!mounted) return;
        context.go(
          role == WelcomeRole.operator
              ? Routes.operatorRegister
              : Routes.profileSetup,
        );
      } else {
        setState(() => _error = 'Tài khoản Google chưa hoàn tất đăng ký.');
      }
    } catch (e) {
      if (mounted) setState(() => _error = apiErrorMessage(e));
    } finally {
      if (mounted) setState(() => _busy = false);
    }
  }

  Future<void> _submit() async {
    final role = _selectedRole;
    if (_busy || role == null) return;
    setState(() => _error = null);
    if (!_formKey.currentState!.validate()) return;
    if (!_termsAccepted) {
      setState(
        () => _error =
            'Bấm vào Điều khoản sử dụng để mở xem trước khi đánh dấu đồng ý.',
      );
      return;
    }

    setState(() => _busy = true);
    final phone = normalizeVnPhone(_phone.text);
    final apiRole = role == WelcomeRole.investor ? 'Investor' : 'Customer';
    try {
      final (token, user) = await ref
          .read(authRepositoryProvider)
          .register(
            email: _email.text.trim(),
            password: _password.text,
            fullName: _name.text.trim(),
            phone: phone,
            role: apiRole,
          );
      if (!mounted) return;
      await ref.read(sessionProvider.notifier).signIn(token, user);
      if (!mounted) return;
      if (role == WelcomeRole.operator) {
        context.go(Routes.operatorRegister);
      } else {
        context.go(Routes.profileSetup);
      }
    } on DioException catch (e) {
      if (!mounted) return;
      final data = e.response?.data;
      final isPhoneTaken =
          e.response?.statusCode == 409 &&
          data is Map &&
          (data['code'] == 'auth.phone_taken' ||
              (data['detail']?.toString().contains('ux_app_user_phone') ??
                  false));
      if (isPhoneTaken) {
        setState(() {
          _phoneTakenValue = _phone.text.trim();
          _error = 'Số điện thoại này đã được dùng cho một tài khoản khác.';
        });
        _formKey.currentState?.validate();
        _phoneFocus.requestFocus();
      } else {
        setState(() => _error = apiErrorMessage(e));
      }
    } finally {
      if (mounted) setState(() => _busy = false);
    }
  }

  @override
  Widget build(BuildContext context) {
    final text = Theme.of(context).textTheme;
    final role = _selectedRole;

    return AuthShell(
      mode: 'register',
      mascotSpeech: role?.speech ?? 'Cùng tham gia CrabShare nhé!',
      child: role == null
          ? Column(
              crossAxisAlignment: CrossAxisAlignment.stretch,
              children: [
                Text('Đăng ký', style: text.headlineMedium),
                const SizedBox(height: 6),
                RoleWelcomePicker(
                  subtitle: 'Bạn muốn tham gia CrabShare với vai trò nào?',
                  onSelect: (picked) => setState(() {
                    _selectedRole = picked;
                    _error = null;
                  }),
                ),
                const SizedBox(height: 4),
                Row(
                  mainAxisAlignment: MainAxisAlignment.center,
                  children: [
                    Text('Đã có tài khoản? ', style: text.bodySmall),
                    TextButton(
                      onPressed: () => context.go(Routes.login),
                      child: const Text('Đăng nhập'),
                    ),
                  ],
                ),
              ],
            )
          : Form(
              key: _formKey,
              child: Column(
                crossAxisAlignment: CrossAxisAlignment.stretch,
                children: [
                  Text(role.formHeading, style: text.headlineMedium),
                  const SizedBox(height: 10),
                  // Thanh vai trò đã chọn + Đổi vai trò (.auth-role-chip)
                  Container(
                    padding: const EdgeInsets.symmetric(
                      horizontal: 12,
                      vertical: 8,
                    ),
                    decoration: BoxDecoration(
                      color: const Color(0xFFF5ECE0),
                      borderRadius: BorderRadius.circular(14),
                      border: Border.all(color: const Color(0xFFDFD3C3)),
                    ),
                    child: Row(
                      children: [
                        Icon(role.icon, size: 18, color: role.iconColor),
                        const SizedBox(width: 8),
                        Expanded(
                          child: Text(
                            role.label,
                            style: const TextStyle(
                              fontWeight: FontWeight.w700,
                              color: AppColors.ink,
                            ),
                          ),
                        ),
                        TextButton(
                          style: TextButton.styleFrom(
                            minimumSize: const Size(0, 32),
                            padding: const EdgeInsets.symmetric(horizontal: 8),
                          ),
                          onPressed: _busy
                              ? null
                              : () => setState(() {
                                    _selectedRole = null;
                                    _error = null;
                                  }),
                          child: const Text('Đổi vai trò'),
                        ),
                      ],
                    ),
                  ),
                  const SizedBox(height: 12),
                  OutlinedButton.icon(
                    style: OutlinedButton.styleFrom(
                      backgroundColor: Colors.white,
                      side: const BorderSide(color: AppColors.authEdge),
                      minimumSize: const Size.fromHeight(46),
                    ),
                    onPressed: _busy ? null : _googleQuickRegister,
                    icon: const Icon(Icons.g_mobiledata_rounded, size: 26),
                    label: const Text('Đăng ký nhanh với Google'),
                  ),
                  const SizedBox(height: 12),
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
                  const SizedBox(height: 12),
                  TextFormField(
                    controller: _name,
                    textCapitalization: TextCapitalization.words,
                    decoration: const InputDecoration(
                      labelText: 'Họ và tên *',
                      fillColor: Color(0xFFFFFDF9),
                    ),
                    validator: (v) => (v == null || v.trim().length < 2)
                        ? 'Nhập họ và tên đầy đủ'
                        : null,
                  ),
                  const SizedBox(height: 12),
                  TextFormField(
                    controller: _phone,
                    focusNode: _phoneFocus,
                    maxLength: 15,
                    keyboardType: TextInputType.phone,
                    decoration: const InputDecoration(
                      labelText: 'Số điện thoại *',
                      hintText: '0901234567 hoặc +84901234567',
                      counterText: '',
                      fillColor: Color(0xFFFFFDF9),
                    ),
                    onChanged: (_) {
                      if (_phoneTakenValue != null) {
                        setState(() => _phoneTakenValue = null);
                      }
                    },
                    validator: (v) {
                      final trimmed = (v ?? '').trim();
                      if (_phoneTakenValue != null &&
                          trimmed == _phoneTakenValue) {
                        return 'Số điện thoại này đã được dùng cho một tài khoản khác.';
                      }
                      if (trimmed.isEmpty) return 'Nhập số điện thoại';
                      if (!isValidVnPhone(trimmed)) {
                        return 'Số điện thoại Việt Nam chưa hợp lệ (vd: 0901234567).';
                      }
                      return null;
                    },
                  ),
                  const SizedBox(height: 12),
                  TextFormField(
                    controller: _email,
                    keyboardType: TextInputType.emailAddress,
                    decoration: const InputDecoration(
                      labelText: 'Email *',
                      fillColor: Color(0xFFFFFDF9),
                    ),
                    validator: (v) => isValidEmail(v ?? '')
                        ? null
                        : 'Nhập địa chỉ email hợp lệ (có tên miền đầy đủ)',
                  ),
                  const SizedBox(height: 12),
                  TextFormField(
                    controller: _password,
                    obscureText: _obscure,
                    decoration: InputDecoration(
                      labelText: 'Mật khẩu *',
                      helperText: 'Từ 8 đến 100 ký tự',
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
                    validator: (v) {
                      if (v == null || v.length < 8) {
                        return 'Mật khẩu tối thiểu 8 ký tự';
                      }
                      if (v.length > 100) return 'Mật khẩu tối đa 100 ký tự';
                      return null;
                    },
                  ),
                  const SizedBox(height: 12),
                  // Điều khoản sử dụng: bắt buộc mở xem trước khi tick đồng ý (như Web)
                  InkWell(
                    borderRadius: BorderRadius.circular(14),
                    onTap: _termsRead ? null : _openTerms,
                    child: Container(
                      padding: const EdgeInsets.all(12),
                      decoration: BoxDecoration(
                        color: const Color(0xFFFFFDF9),
                        borderRadius: BorderRadius.circular(14),
                        border: Border.all(
                          color: _termsAccepted
                              ? AppColors.accent
                              : AppColors.authEdge,
                        ),
                      ),
                      child: Row(
                        crossAxisAlignment: CrossAxisAlignment.start,
                        children: [
                          Checkbox(
                            value: _termsAccepted,
                            onChanged: _termsRead
                                ? (v) => setState(
                                    () => _termsAccepted = v ?? false,
                                  )
                                : (_) => _openTerms(),
                          ),
                          Expanded(
                            child: Column(
                              crossAxisAlignment: CrossAxisAlignment.start,
                              children: [
                                GestureDetector(
                                  onTap: _openTerms,
                                  child: const Text(
                                    'Tôi đã đọc và đồng ý Điều khoản sử dụng CrabShare',
                                    style: TextStyle(
                                      fontWeight: FontWeight.w700,
                                      color: AppColors.accentText,
                                      decoration: TextDecoration.underline,
                                    ),
                                  ),
                                ),
                                const SizedBox(height: 4),
                                Text(
                                  _termsRead
                                      ? 'Đã mở xem điều khoản.'
                                      : 'Bấm vào điều khoản sử dụng để mở xem trước khi đánh dấu đồng ý (đăng ký nhanh bằng Google cũng áp dụng điều khoản này).',
                                  style: text.bodySmall,
                                ),
                              ],
                            ),
                          ),
                        ],
                      ),
                    ),
                  ),
                  if (_error != null) ...[
                    const SizedBox(height: 10),
                    Text(
                      _error!,
                      style: const TextStyle(
                        color: AppColors.danger,
                        fontWeight: FontWeight.w600,
                      ),
                    ),
                  ],
                  const SizedBox(height: 16),
                  BrandPillButton(
                    label: _busy ? 'Đang tạo tài khoản…' : 'Tạo tài khoản',
                    busy: _busy,
                    onPressed: _submit,
                  ),
                ],
              ),
            ),
    );
  }
}
